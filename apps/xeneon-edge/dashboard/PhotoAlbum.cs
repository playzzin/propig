using System.Text.Json;
using System.Text.Encodings.Web;

namespace XeneonDashboard;

internal sealed class PhotoAlbum:IDisposable
{
    // Keep the configured path local. WebView2 receives labels and can only
    // select an index from the list supplied by this host.
    sealed record AlbumSettings(string selected,string wallpapers);
    readonly string? wallpapers;
    readonly string settings;
    readonly Action<string> send;
    readonly PhotoRoll roll;
    readonly SemaphoreSlim worker=new(1,1);
    CancellationTokenSource? session;
    string key="*",shape="",state="";
    int total,loops,animated,skipped,shown,serial,frames;
    bool paused;
    PhotoSource[] sources=[];
    static readonly JsonSerializerOptions messageOptions=new(){Encoder=JavaScriptEncoder.UnsafeRelaxedJsonEscaping};
    public object Status=>new {state,total,loops,animated,skipped,shape,shown,paused,frames,
        provider=key==PhotoRoll.GoogleKey?"google-drive":"onedrive"};
    public PhotoAlbum(string folder,Action<string> post)
    {
        send=post;
        settings=Path.Combine(folder,"album-source.json");
        var root=Environment.GetEnvironmentVariable("OneDriveConsumer")??Environment.GetEnvironmentVariable("OneDrive")
            ??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"OneDrive");
        try{
            if(File.Exists(settings)){
                var value=JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(settings));
                if(value.ValueKind==JsonValueKind.String)key=value.GetString()??"*";
                else if(value.ValueKind==JsonValueKind.Object&&value.Deserialize<AlbumSettings>() is {} saved){
                    key=saved.selected??PhotoRoll.GoogleKey;
                    var path=Path.TrimEndingDirectorySeparator(saved.wallpapers??"");
                    // Keep the option present even while Drive is starting up.
                    wallpapers=Path.IsPathFullyQualified(path)&&char.IsAsciiLetter(path[0])&&path[1]==':'&&
                        string.Equals(Path.GetFileName(path),"Wallpapers",StringComparison.OrdinalIgnoreCase)?path:"";
                }
            }
        }catch(Exception e)when(e is IOException or UnauthorizedAccessException or JsonException){}
        roll=new PhotoRoll(Path.Combine(root,"Pictures"),wallpapers,Path.Combine(folder,"Wallpapers-Motion"));
    }
    public void Activate(bool active)
    {
        session?.Cancel();session?.Dispose();session=null;
        if(!active)return;
        session=new CancellationTokenSource();
        shown=animated=0;paused=false;state="opening";shape="";
    }
    public void Dispose()=>Activate(false);

    public void Message(string text)
    {
        if(session is null)return;
        string cmd=text[6..];
        if(cmd=="pause"||cmd=="play"){paused=cmd=="pause";return;}
        if(cmd.StartsWith("shown:")){
            var parts=cmd.Split(':');
            if(parts.Length==3&&int.TryParse(parts[1],out int id)&&id==serial
              &&int.TryParse(parts[2],out int n)&&n>=0&&n<=3){
                shown=n;state=n>0?"ready":"empty";
            }
            return;
        }
        if(cmd.StartsWith("pick:")&&int.TryParse(cmd.AsSpan(5),out int pick)&&pick>=0&&pick<sources.Length){
            key=sources[pick].Key;
            var json=wallpapers==null?JsonSerializer.Serialize(key):JsonSerializer.Serialize(new AlbumSettings(key,wallpapers));
            try{File.WriteAllText(settings,json);}catch(Exception e)when(e is IOException or UnauthorizedAccessException){}
            cmd="open";
        }
        if(cmd is "open" or "next" or "prev" or "check" or "warm" or "retry")
            Request(cmd,session.Token);
    }
    async void Request(string cmd,CancellationToken stop)
    {
        bool scan=cmd is "open" or "retry" or "check";
        string requested=key;
        try{
            await worker.WaitAsync(stop);
            try{
                stop.ThrowIfCancellationRequested();
                if(requested!=key)return;
                if(scan){
                    var options=await Task.Run(()=>roll.Sources(),stop);
                    stop.ThrowIfCancellationRequested();
                    sources=options;
                    int index=Array.FindIndex(sources,s=>s.Key==requested);
                    if(index<0){index=0;requested=key=sources[0].Key;}
                    var src=sources[index];
                    bool changed=await Task.Run(()=>roll.Scan(src,stop,cmd=="retry"||state=="empty"),stop);
                    stop.ThrowIfCancellationRequested();
                    if(key!=requested)return;
                    total=roll.Total;loops=roll.Loops;
                    send(JsonSerializer.Serialize(new{type="album",action="sources",index,total,
                        googleIndex=Array.FindIndex(sources,s=>s.Key==PhotoRoll.GoogleKey),
                        labels=sources.Select(s=>s.Label).ToArray()}));
                    if(cmd=="check"&&!changed)return;
                }
                var preview=cmd=="warm";
                if(!preview)state="loading";
                int step=cmd=="prev"?-1:cmd is "next" or "warm"?1:0;
                var frame=await Task.Run(()=>roll.Frame(step,stop,preview),stop);
                stop.ThrowIfCancellationRequested();
                if(preview||key!=requested)return;
                skipped=roll.Skipped;
                animated=frame.Pictures.Count(url=>url.StartsWith("data:image/webp;",StringComparison.Ordinal));
                shape=frame.Shape;state="sent";serial++;frames++;
                var error=roll.Available?(total>0?"cloud":"empty"):"folder";
                send(JsonSerializer.Serialize(new{type="album",action="frame",serial,shape,pictures=frame.Pictures,error},messageOptions));
            }finally{worker.Release();}
        }catch(OperationCanceledException)when(stop.IsCancellationRequested){}
        catch(Exception){
            if(!stop.IsCancellationRequested&&cmd!="warm"){
                state="error";shown=0;
                send(JsonSerializer.Serialize(new{type="album",action="frame",serial=++serial,
                    shape="empty",pictures=Array.Empty<string>(),error="cloud"}));
            }
        }
    }
}
