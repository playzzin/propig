using System.Diagnostics;
using System.Net;
using System.Text.Json;

namespace XeneonDashboard;

// Personal addresses and artwork live beside the installation, never in the app bundle.
sealed class SmartHome : IDisposable
{
    readonly Action<string> send;
    readonly HomeSurface? sensors;
    readonly string tvDir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"HomeAssistant-9950X","GeuttunTV");
    readonly string? art;
    bool active,clock,disposed,sendArt;
    long lastCommand;
    string TvExe=>Path.Combine(tvDir,"Run","GeuttunTV.exe");
    record Config(string? Origin,bool EnableTV);
    record TvInfo(bool open,bool ready,string? status,string? volume,bool? muted,DateTimeOffset updated);
    readonly bool tvEnabled;
    public object Status=>new { active,clock,view=sensors?.State??"unconfigured",tv=tvEnabled };
    public SmartHome(Form owner,Action<string> send)
    {
        this.send=send;
        string path=Path.Combine(Program.DataFolder,"smart-home.json");
        if(!File.Exists(path))return;
        try {
            var config=JsonSerializer.Deserialize<Config>(File.ReadAllText(path));
            if(config==null||!ValidOrigin(config.Origin,out var origin))return;
            sensors=new HomeSurface(owner,new Uri(origin!,"/home-sensors/ten"),Refresh);
            tvEnabled=config.EnableTV&&File.Exists(TvExe);
            string file=Path.Combine(Program.DataFolder,"smart-home.png");
            if(new FileInfo(file) is {Exists:true, Length: >0 and < 600000})
                art="data:image/png;base64,"+Convert.ToBase64String(File.ReadAllBytes(file));
        } catch(Exception e)when(e is IOException or UnauthorizedAccessException or JsonException) { }
    }
    static bool ValidOrigin(string? input,out Uri? uri)
    {
        if(!Uri.TryCreate(input,UriKind.Absolute,out uri)||uri.Scheme is not ("http" or "https")||
           uri.UserInfo!=""||uri.PathAndQuery!="/"||uri.Fragment!=""||!IPAddress.TryParse(uri.Host,out var ip))return false;
        return ip.GetAddressBytes() is [10,_,_,_] or [192,168,_,_] or [172,>=16 and <=31,_,_];
    }
    public void Activate(bool enabled)
    {
        if(disposed)return;
        if(!enabled){active=false;sensors?.Hide();return;}
        if(active)return;
        active=true;sendArt=true;
        if(sensors==null)clock=true;
        if(!clock)sensors?.Show();
        Refresh();
    }
    public void Refresh()
    {
        if(!active||disposed)return;
        if(!clock)sensors?.Fit();
        TvInfo? data=null;
        if(tvEnabled){
            try{
                var d=JsonSerializer.Deserialize<TvInfo>(File.ReadAllText(Path.Combine(tvDir,"display.json")));
                if(d is {open:true,ready:true}&&(DateTimeOffset.Now-d.updated).TotalSeconds is >=-2 and <15)data=d;
            }catch(Exception e)when(e is IOException or UnauthorizedAccessException or JsonException){}
        }
        send(JsonSerializer.Serialize(new {type="iot",clock,configured=sensors!=null,
            state=sensors?.State,art=sendArt?art:null,tvEnabled,tv=data}));
        sendArt=false;
    }
    public void Message(string command)
    {
        if(!active||disposed)return;
        if(command=="iot:clock"){clock=true;sensors?.Hide();Refresh();return;}
        if(command=="iot:panel"){clock=false;sensors?.Show();Refresh();return;}
        if(clock)return;
        if(command=="iot:refresh"){sensors?.Retry();Refresh();return;}
        if(!tvEnabled||command is not ("iot:remote" or "iot:ytmusic" or "iot:netflix" or "iot:quieter" or "iot:louder" or "iot:mute" or "iot:play"))return;
        var now=Environment.TickCount64;
        if(now-lastCommand<450)return;
        lastCommand=now;
        try{
            var start=new ProcessStartInfo(TvExe){UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(TvExe)!};
            if(command=="iot:remote")start.ArgumentList.Add("--show");
            else{start.ArgumentList.Add("--key");start.ArgumentList.Add(command[4..]);}
            using var p=Process.Start(start);
            Notice(p==null?"리모컨을 열 수 없어요.":command=="iot:remote"?"데스크톱에서 TV 리모컨을 열었어요.":"시청용 TV 리모컨에 요청을 보냈어요.");
        }catch(Exception e)when(e is System.ComponentModel.Win32Exception or IOException or InvalidOperationException){
            Notice("TV 리모컨 실행 파일을 확인해 주세요.");
        }
    }
    void Notice(string notice)=>send(JsonSerializer.Serialize(new{type="notice",notice}));
    public void Leave(){clock=false;Activate(false);}
    public void Dispose(){if(disposed)return;disposed=true;sensors?.Dispose();}
}
