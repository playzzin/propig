using System.Text.Json;
using System.Net;
namespace XeneonDashboard;

// The host, not the web surface, gets public forecast data. No calendars are sent over HTTP.
sealed partial class Briefing:IDisposable
{
    static readonly HttpClient Client=new(new HttpClientHandler{
        AutomaticDecompression=DecompressionMethods.All,AllowAutoRedirect=false,UseCookies=false
    }) {Timeout=TimeSpan.FromSeconds(10),MaxResponseContentBufferSize=256*1024};
    const string Forecast="https://api.open-meteo.com/v1/forecast?"+DisplayProfile.Location+"&current=temperature_2m,apparent_temperature,weather_code,is_day,relative_humidity_2m,wind_speed_10m&hourly=precipitation_probability,temperature_2m,weather_code&daily=temperature_2m_max,temperature_2m_min,sunrise,sunset,weather_code,precipitation_probability_max&timezone=Asia%2FSeoul&forecast_days=7";
    const string Particle="https://air-quality-api.open-meteo.com/v1/air-quality?"+DisplayProfile.Location+"&current=pm10,pm2_5&timezone=Asia%2FSeoul&forecast_days=1";
    readonly string dir;
    readonly Action<string> send;
    readonly CancellationTokenSource stop=new();
    readonly System.Windows.Forms.Timer poll=new(){Interval=10000};
    readonly System.Windows.Forms.Timer audio=new(){Interval=55};
    readonly Spectrum bands=new();
    bool enabled,fetching,disposed;
    DateTimeOffset next=DateTimeOffset.MinValue;
    long lastBands;
    JsonElement? calendar,weather,air;
    static readonly JsonSerializerOptions input=new(){MaxDepth=20};
    public Briefing(string root, Action<string> post)
    {
        dir=Path.Combine(root,"Briefing");
        Directory.CreateDirectory(dir);
        send=post;board=new HomeBoard(dir);
        ReadTodo();StartCloud();weather=Cache(DisplayProfile.CachePrefix+"-sky.json");air=Cache(DisplayProfile.CachePrefix+"-particles.json");
        poll.Tick+=(_,_)=>{Refresh();RefreshMail();};
        audio.Tick+=(_,_)=>{
            if(!enabled)return;
            var data=bands.Current;
            if(data is null||data.stamp==lastBands)return;
            lastBands=data.stamp;
            send(JsonSerializer.Serialize(new{type="spectrum",levels=data.levels}));
        };
    }
    public object Status=>new{
        homeVersion="1.10.0",mail=MailState,layoutReady=LayoutReady,plannerReady=!board.Blocked,forecast=When(weather),particles=When(air),
        calendar=calendar.HasValue,lastSync=SyncStamp(),sync=SyncState,tasks=TaskState,lastTaskSync=todo.lastSync,analyser=bands.Available,frames=bands.Frames
    };
    static string? When(JsonElement? data){
        try{return data?.GetProperty("current").GetProperty("time").GetString();}catch{return null;}
    }
    JsonElement? Cache(string file)
    {
        try{
            string path=Path.Combine(dir,file);
            if(new FileInfo(path).Length>1024*1024)return null;
            var data=JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(path),input);
            return data.ValueKind==JsonValueKind.Object?data:null;
        }catch{return null;}
    }
    async Task<JsonElement?> Fetch(string url,string name,JsonElement? previous)
    {
        try{
            string json=await Client.GetStringAsync(url,stop.Token);
            var current=JsonSerializer.Deserialize<JsonElement>(json,input);
            if(When(current)==null||disposed)return previous;
            if(name==DisplayProfile.CachePrefix+"-sky.json" && (!current.TryGetProperty("hourly",out _)||!current.TryGetProperty("daily",out _)))return previous;
            try{
                string dest=Path.Combine(dir,name);
                File.WriteAllText(dest+".tmp",json); File.Move(dest+".tmp",dest,true);
            }catch(IOException){}catch(UnauthorizedAccessException){}
            return current;
        }catch{return previous;}
    }
    DateTime lastCalendar;
    bool ReadCalendar(){
        var write=File.GetLastWriteTimeUtc(Path.Combine(dir,"calendar.json"));
        if(write==lastCalendar)return false;
        var updated=Cache("calendar.json");
        if(updated is not {} val||!val.TryGetProperty("events",out var events)||events.ValueKind!=JsonValueKind.Array)return false;
        lastCalendar=write;calendar=updated;CalendarChanged();return true;
    }
    void Publish(){
        if(!disposed&&enabled)send(JsonSerializer.Serialize(new{type="brief",board=board.Data,blocked=board.Blocked,receipt,refusal,weather,air,calendar,todo=ListView(),mail=MailView(),state=SyncState}));
    }
    async void Refresh()
    {
        if(!enabled||disposed)return;
        bands.EnsureOutput();
        if(ReadCalendar())Publish();
        if(fetching||DateTimeOffset.UtcNow<next)return;
        fetching=true;
        try{
            var w=Fetch(Forecast,DisplayProfile.CachePrefix+"-sky.json",weather);
            var a=Fetch(Particle,DisplayProfile.CachePrefix+"-particles.json",air);
            await Task.WhenAll(w,a);if(disposed)return;
            weather=w.Result;air=a.Result;
            next=DateTimeOffset.UtcNow.AddMinutes(weather.HasValue&&air.HasValue?15:3);
            Publish();
        }finally{fetching=false;}
    }
    public void Activate(bool on)
    {
        enabled=on;
        if(!on){PauseMail();poll.Stop();audio.Stop();bands.Stop();return;}
        ReadCalendar();Publish();Refresh();RefreshMail();
        if(todo.lastSync is not {} last||DateTimeOffset.Now-last>TimeSpan.FromMinutes(1))Soon(0);
        poll.Start();audio.Start();
    }
    public void Dispose(){
        if(disposed)return;
        disposed=true;enabled=false;PauseMail();StopReminders();StopCloud();stop.Cancel();
        poll.Dispose();audio.Dispose();bands.Stop();stop.Dispose();
    }
}
