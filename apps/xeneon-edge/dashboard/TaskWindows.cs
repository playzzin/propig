using Microsoft.Web.WebView2.Core;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Windows.ApplicationModel;

namespace XeneonDashboard;

// Only the AI activity WebView may request an app switch. The loopback web
// service has no window-control endpoint. Never accept paths, URLs or HWNDs.
internal sealed class TaskWindows(Func<bool> onPage,Func<bool> foreground)
{
    private const string Source="http://127.0.0.1:17835/activity";
    private static readonly string[] Providers=["codex","claude","gemini"];
    private static readonly string Ide=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Programs","Antigravity IDE","Antigravity IDE.exe");
    private sealed record Target(string App,nint Window,int Pid,long Start,string Caption);
    private sealed record Request(string? Action,string? App,string? Project,string? Title,string? Choice,string? ChatKey);
    private static readonly JsonSerializerOptions Json=new(JsonSerializerDefaults.Web){MaxDepth=3};
    private readonly Dictionary<string,Target> choices=new();
    private long expires;
    private bool busy;

    internal void Attach(CoreWebView2Frame frame)
    {
        frame.WebMessageReceived+=async (_,e)=>{
            if(!onPage()||e.Source!=Source)return;
            try{
                string raw=e.WebMessageAsJson;
                if(raw.Length>768)return;
                var req=JsonSerializer.Deserialize<Request>(raw,Json);
                if(req==null)return;
                if(req.Action=="probe"){
                    var windows=Find();
                    frame.PostWebMessageAsJson(JsonSerializer.Serialize(new {type="windows",apps=Providers.Select(app=>new {
                        app,count=windows.Count(w=>w.App==app),canOpen=app=="gemini"?InstalledIde():InstalledPackage(app)!=null,
                        active=windows.Any(w=>w.App==app&&GetForegroundWindow()==w.Window)
                    })}));
                    return;
                }
                if(busy||req.Action is not ("focus" or "open" or "choose" or "conversation")||
                   req.App==null||!Providers.Contains(req.App))return;
                if(!foreground()){
                    frame.PostWebMessageAsJson("""{"type":"result","status":"inactive"}""");
                    return;
                }
                busy=true;
                try{
                    var result=await Select(req,req.App);
                    if(onPage())frame.PostWebMessageAsJson(JsonSerializer.Serialize(result));
                }finally{busy=false;}
            }catch(Exception ex) when(ex is JsonException or InvalidOperationException or ArgumentException or
                IOException or System.ComponentModel.Win32Exception or COMException or UnauthorizedAccessException or NotSupportedException){
                try{if(onPage())frame.PostWebMessageAsJson("""{"type":"result","status":"failed"}""");}catch(Exception){}
            }
        };
    }

    private async Task<object> Select(Request req,string app)
    {
        object Reply(string status)=>new {type="result",app,status};
        if(req.Action=="conversation"){
            choices.Clear();
            var link=await ConversationLinks.Resolve(app,req.ChatKey);
            if(link==null)return Reply("expired");
            if(!onPage()||!foreground())return Reply("inactive");
            // Route to the registered package even if an unrelated window of
            // that app is already in front. Never accept a URI from the frame.
            string family=app=="codex"?"OpenAI.Codex_2p2nqsd0c76g0":"Claude_pzs8sxrjxfjjc";
            var options=new Windows.System.LauncherOptions{TargetApplicationPackageFamilyName=family};
            if(!await Windows.System.Launcher.LaunchUriAsync(link,options))return Reply("missing");
            // Activation is a handoff, not proof that the renderer showed a specific chat.
            return Reply("routed");
        }
        var windows=Find().Where(w=>w.App==app).ToArray();
        Target? target=null;
        if(req.Action=="choose"){
            if(Environment.TickCount64>expires||!choices.Remove(req.Choice??"",out var chosen)||chosen.App!=app)
                return Reply("changed");
            target=windows.FirstOrDefault(w=>w.Window==chosen.Window&&w.Pid==chosen.Pid&&w.Start==chosen.Start);
            if(target==null)return Reply("changed");
        }
        choices.Clear();
        if(windows.Length==0){
            if(req.Action!="open")return Reply("changed");
            if(!await Launch(app))return Reply("missing");
            for(int i=0;i<36&&onPage();i++){
                await Task.Delay(250);
                windows=Find().Where(w=>w.App==app).ToArray();
                if(windows.Length!=0)break;
            }
            if(!onPage()||windows.Length==0)return Reply("unconfirmed");
            if(windows.Any(w=>w.Window==GetForegroundWindow()))return Reply("focused");
        }
        if(target==null&&windows.Length==1)target=windows[0];
        if(target==null){
            bool Match(Target w,string? label)=>label is {Length:>=2 and <=96}&&!label.EndsWith('…')&&
                w.Caption.Split([" - "," — "," · "," | "],StringSplitOptions.TrimEntries)
                    .Contains(label,StringComparer.OrdinalIgnoreCase);
            foreach(string? label in new[]{req.Title,req.Project}){
                var hits=windows.Where(w=>Match(w,label)).ToList();
                if(hits.Count==1){target=hits[0];break;}
            }
            if(target==null){
                // Only return short-lived opaque choices and match flags.
                expires=Environment.TickCount64+30_000;
                var options=windows.Take(16).Select((w,index)=>{
                    string key=Guid.NewGuid().ToString("N");
                    choices.Add(key,w);
                    return new {key,index=index+1,project=Match(w,req.Project),title=Match(w,req.Title),minimized=IsIconic(w.Window)};
                }).ToArray();
                return new {type="choices",app,options};
            }
        }
        if(GetForegroundWindow()==target.Window)return Reply("focused");
        if(!onPage()||!foreground()||!Owned(target))return Reply("changed");
        if(IsIconic(target.Window))ShowWindowAsync(target.Window,9); // SW_RESTORE
        SetForegroundWindow(target.Window);
        for(int i=0;i<10;i++){
            await Task.Delay(70);
            if(GetForegroundWindow()==target.Window&&Owned(target)&&!IsIconic(target.Window))return Reply("focused");
        }
        return Reply("unconfirmed");
    }

    private static bool InstalledIde()
    {
        if(!File.Exists(Ide)||new FileInfo(Ide).LinkTarget!=null||Directory.GetParent(Ide)?.LinkTarget!=null)return false;
        var info=FileVersionInfo.GetVersionInfo(Ide);
        return info is {ProductName:"Antigravity IDE",CompanyName:"Google LLC"};
    }
    private static AppInfo? InstalledPackage(string app)
    {
        try{
            return app switch {
                "codex"=>AppInfo.GetFromAppUserModelId("OpenAI.Codex_2p2nqsd0c76g0!App"),
                "claude"=>AppInfo.GetFromAppUserModelId("Claude_pzs8sxrjxfjjc!Claude"),
                _=>null
            };
        }catch(Exception ex)when(ex is COMException or ArgumentException or InvalidOperationException or UnauthorizedAccessException){return null;}
    }

    private static async Task<bool> Launch(string app)
    {
        // Explicit "앱 열기" only. Launch installed apps with no arguments.
        if(app=="gemini"&&InstalledIde()){
            using var launched=Process.Start(new ProcessStartInfo(Ide){UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(Ide)!});
            return launched!=null;
        }
        if(InstalledPackage(app) is not AppInfo info)return false;
        var entries=await info.Package.GetAppListEntriesAsync();
        var match=entries.FirstOrDefault(e=>e.AppUserModelId==info.AppUserModelId);
        return match!=null&&await match.LaunchAsync();
    }

    private static bool Owned(Target w)=>IsWindowVisible(w.Window)&&
        GetWindowThreadProcessId(w.Window,out int pid)!=0&&pid==w.Pid;

    private static List<Target> Find()
    {
        var results=new List<Target>();
        using var current=Process.GetCurrentProcess();
        var known=new Dictionary<int,(string App,long Start)>();
        foreach(string name in new[]{"ChatGPT","Codex","Claude","Antigravity","Antigravity IDE"}){
            foreach(var p in Process.GetProcessesByName(name)){
                using(p)try{
                    if(p.SessionId!=current.SessionId||p.MainWindowHandle==0||p.MainModule?.FileName is not string exe)continue;
                    var v=FileVersionInfo.GetVersionInfo(exe);
                    string? app=name switch {
                        "Codex" or "ChatGPT" when v.ProductName=="Codex"&&v.CompanyName?.StartsWith("OpenAI",StringComparison.OrdinalIgnoreCase)==true=>"codex",
                        "Claude" when v.ProductName=="Claude"&&v.CompanyName?.StartsWith("Anthropic",StringComparison.OrdinalIgnoreCase)==true=>"claude",
                        "Antigravity" or "Antigravity IDE" when v.ProductName is "Antigravity" or "Antigravity IDE"&&v.CompanyName=="Google LLC"=>"gemini",
                        _=>null
                    };
                    if(app!=null)known[p.Id]=(app,p.StartTime.Ticks);
                }catch(Exception ex)when(ex is InvalidOperationException or ArgumentException or System.ComponentModel.Win32Exception or
                    IOException or UnauthorizedAccessException or NotSupportedException){}
            }
        }
        EnumWindows((hwnd,_)=>{
            GetWindowThreadProcessId(hwnd,out int pid);
            if(!known.TryGetValue(pid,out var entry)||!IsWindowVisible(hwnd)||GetWindow(hwnd,4)!=0)return true;
            var title=new StringBuilder(256);
            if(GetWindowText(hwnd,title,title.Capacity)>0)
                results.Add(new(entry.App,hwnd,pid,entry.Start,title.ToString()));
            return true;
        },0);
        return results;
    }

    private delegate bool WindowVisitor(nint window,nint unused);
    [DllImport("user32")]private static extern bool EnumWindows(WindowVisitor callback,nint unused);
    [DllImport("user32")]private static extern nint GetWindow(nint window,int command);
    [DllImport("user32")]private static extern bool IsWindowVisible(nint window);
    [DllImport("user32")]private static extern uint GetWindowThreadProcessId(nint window,out int pid);
    [DllImport("user32",CharSet=CharSet.Unicode)]private static extern int GetWindowText(nint window,StringBuilder title,int count);
    [DllImport("user32")]private static extern bool IsIconic(nint window);
    [DllImport("user32")]private static extern bool ShowWindowAsync(nint window,int command);
    [DllImport("user32")]private static extern bool SetForegroundWindow(nint window);
    [DllImport("user32")]internal static extern nint GetForegroundWindow();
}
