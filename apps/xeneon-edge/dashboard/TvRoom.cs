using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace XeneonDashboard;

// Keep the remote in a local-only view. The external viewer is an isolated, muted
// browser that can propose a YouTube ID. It has no route to the TV command handler.
sealed class TvRoom : Form
{
    readonly WebView2 controls=new(){Dock=DockStyle.Right,DefaultBackgroundColor=Color.FromArgb(14,25,40)};
    readonly WebView2 results=new(){Dock=DockStyle.Fill,DefaultBackgroundColor=Color.FromArgb(15,22,33)};
    readonly Panel stage=new(){Dock=DockStyle.Fill};
    TvMenuView? menu;
    string? address;
    readonly System.Windows.Forms.Timer tick=new(){Interval=2500};
    readonly Action<string> command;
    readonly Action refresh;
    readonly TvCast cast;
    TvVideo? selected;
    bool ready,polling,closing,requested;
    long lastRead,confirmUntil;
    public bool Casting {get;private set;}

    public TvRoom(string directory,Action<string> command,Action refresh)
    {
        this.command=command;this.refresh=refresh;cast=new TvCast(directory);
        Text="시청용 TV · 영상 고르기 | 그뚠뎃";
        StartPosition=FormStartPosition.Manual;
        AutoScaleMode=AutoScaleMode.None;
        BackColor=Color.FromArgb(15,22,33);
        MinimumSize=new Size(840,580);
        stage.Controls.Add(results);
        Controls.Add(stage);Controls.Add(controls);
        void FitRemote()=>controls.Width=Math.Min(ClientSize.Width/2,LogicalToDeviceUnits(448));
        var b=(Screen.PrimaryScreen??Screen.AllScreens.First()).WorkingArea;
        var size=new Size(Math.Min(b.Width,LogicalToDeviceUnits(1620)),Math.Min(b.Height,LogicalToDeviceUnits(1000)));
        Bounds=new Rectangle(b.X+(b.Width-size.Width)/2,b.Y+(b.Height-size.Height)/2,size.Width,size.Height);
        Shown+=async (_,_)=>{FitRemote();await Init();};
        tick.Tick+=(_,_)=>{if(WindowState!=FormWindowState.Minimized){refresh();_=ReadMedia();}};
        Resize+=(_,_)=>{if(WindowState==FormWindowState.Minimized)menu?.Pause();else FitRemote();};
        DpiChanged+=(_,_)=>FitRemote();
        FormClosed+=(_,_)=>{closing=true;menu?.Dispose();tick.Dispose();cast.Dispose();};
    }
    static string Resource(string name){
        using var reader=new StreamReader(typeof(TvRoom).Assembly.GetManifestResourceStream("XeneonDashboard."+name)!);
        return reader.ReadToEnd();
    }
    static void Restrict(CoreWebView2 core)
    {
        core.Settings.AreHostObjectsAllowed=false;
        core.Settings.AreDevToolsEnabled=false;
        core.Settings.AreDefaultContextMenusEnabled=false;
        core.Settings.AreBrowserAcceleratorKeysEnabled=false;
        core.Settings.IsStatusBarEnabled=false;
        core.Settings.IsPasswordAutosaveEnabled=false;
        core.Settings.IsGeneralAutofillEnabled=false;
        core.Settings.IsZoomControlEnabled=false;
        core.Settings.AreDefaultScriptDialogsEnabled=false;
        core.IsMuted=true;
        core.PermissionRequested+=(_,e)=>e.State=CoreWebView2PermissionState.Deny;
        core.DownloadStarting+=(_,e)=>e.Cancel=true;
        core.NewWindowRequested+=(_,e)=>e.Handled=true;
    }
    async Task Init()
    {
        try{
            var env=await CoreWebView2Environment.CreateAsync(null,Path.Combine(Program.DataFolder,"WebViewData"));
            if(closing)return;
            var options=env.CreateCoreWebView2ControllerOptions();
            options.ProfileName="TvSelection";options.IsInPrivateModeEnabled=true;
            await results.EnsureCoreWebView2Async(env,options);
            if(closing)return;
            await controls.EnsureCoreWebView2Async(env);
            if(closing)return;
            var browser=results.CoreWebView2;
            var remote=controls.CoreWebView2;
            Restrict(browser);Restrict(remote);
            remote.NavigationStarting+=(_,e)=>{
                if(ready||e.Uri!="about:blank"&&!e.Uri.StartsWith("data:text/html",StringComparison.OrdinalIgnoreCase))e.Cancel=true;
            };
            remote.WebMessageReceived+=(_,e)=>{
                if(closing||e.Source!="about:blank"||e.WebMessageAsJson.Length>4096)return;
                string msg;
                try{msg=e.TryGetWebMessageAsString();}catch(ArgumentException){return;}
                if(msg=="ready"){ready=true;refresh();tick.Start();_=ReadMedia();return;}
                if(ready)HandleCommand(msg);
            };
            browser.NavigationStarting+=(_,e)=>{
                if(!requested&&(e.Uri=="about:blank"||e.Uri.StartsWith("data:text/html",StringComparison.OrdinalIgnoreCase)))return;
                if(!Uri.TryCreate(e.Uri,UriKind.Absolute,out var u)||!TvVideo.YouTube(u)){e.Cancel=true;return;}
                if(TvVideo.FromLink(e.Uri) is {} item){e.Cancel=true;if(e.IsUserInitiated)SelectVideo(item);}
            };
            browser.NavigationCompleted+=(_,e)=>{
                if(requested&&!e.IsSuccess&&e.WebErrorStatus!=CoreWebView2WebErrorStatus.OperationCanceled)
                    Notice("검색 결과를 열지 못했어요. YouTube 링크도 붙여넣을 수 있어요.");
            };
            browser.WebMessageReceived+=(_,e)=>{
                if(!requested||!Uri.TryCreate(e.Source,UriKind.Absolute,out var origin)||!TvVideo.YouTube(origin))return;
                var data=e.WebMessageAsJson;
                if(data.Length>4096)return;
                try{
                    var pick=JsonSerializer.Deserialize<Pick>(data);
                    if(TvVideo.FromLink(pick?.link,pick?.title) is {} video)SelectVideo(video);
                }catch(JsonException){}
            };
            await browser.AddScriptToExecuteOnDocumentCreatedAsync(Resource("TvResults.js"));
            if(closing)return;
            browser.NavigateToString(Guide);
            remote.NavigateToString(Resource("TvRemote.html"));
        }catch(Exception){if(!closing){command("failed");Close();}}
    }
    record Pick(string? link,string? title);
    void ShowMenu(bool show)
    {
        if(show==(menu!=null))return;
        if(show){
            menu=new TvMenuView(()=>Environment.TickCount64-lastRead<8000?address:null);
            stage.Controls.Add(menu);menu.BringToFront();results.Visible=false;
            menu.Begin();
        }else{
            menu?.Dispose();menu=null;results.Visible=true;
        }
        Post(new{type="menu",show});
    }
    void SelectVideo(TvVideo? video)
    {
        selected=video;
        Post(new{type="choice",video});
        Notice(video==null?"":"‘TV에서 재생’을 누르면 현재 영상을 바꿔요.");
    }
    void HandleCommand(string message)
    {
        if(message=="menu"){ShowMenu(menu==null);return;}
        if(message=="clear"){SelectVideo(null);requested=false;results.CoreWebView2.NavigateToString(Guide);return;}
        if(message.StartsWith("key:",StringComparison.Ordinal)){
            if(message[4..] is "quieter" or "louder" or "mute" or "play" or "prev" or "next" or "youtube" or "ytmusic" or
                "netflix" or "back" or "up" or "home" or "left" or "ok" or "right" or "down")command(message[4..]);
            return;
        }
        if(message.StartsWith("play:",StringComparison.Ordinal)){
            if(selected!=null&&message[5..]==selected.id)command(message);
            return;
        }
        var fields=message.Split(':',3);
        if(fields.Length!=3)return;
        SelectVideo(null);
        if(fields[0] is "type" or "tv"){command("find:"+message);return;}
        if(fields[0]!="pick"||fields[1] is not ("youtube" or "ytmusic"))return;
        ShowMenu(false);
        if(TvVideo.FromLink(fields[2]) is {} video){SelectVideo(video);return;}
        if(fields[2].Contains("://")||MediaSearch.Parse("find:web:"+fields[1]+":"+fields[2]) is not {} search){
            Notice("검색어 또는 올바른 YouTube 영상 링크를 입력하세요.");return;
        }
        requested=true;
        results.CoreWebView2.Navigate(search.Web.AbsoluteUri);
    }
    void Post(object value)
    {
        if(ready&&!closing&&!IsDisposed&&controls.CoreWebView2 is {} web)
            try{web.PostWebMessageAsJson(JsonSerializer.Serialize(value));}
            catch(Exception e)when(e is InvalidOperationException or System.Runtime.InteropServices.COMException){}
    }
    public void Notice(string notice)=>Post(new{type="note",notice});
    public void UpdateRemote(string? status,string? level,bool? muted,string? stamp,bool busy,bool search)
    {
        double? volume=double.TryParse(level,System.Globalization.CultureInfo.InvariantCulture,out var v)&&v is >=0 and <=1?v:null;
        Post(new{type="remote",status,volume,muted,stamp,busy=busy||Casting,search,cast=cast.Installed});
    }
    async Task ReadMedia()
    {
        if(polling||Casting||closing||!cast.Installed)return;
        polling=true;
        try{
            if(Environment.TickCount64-lastRead>10000)Post(new{type="media"});
            var m=await cast.Read();
            if(Casting||closing)return;
            address=m?.host;lastRead=Environment.TickCount64;
            Post(new{type="media",m?.app,m?.state,m?.title});
            if(confirmUntil>0&&m?.matched==true&&lastRead<confirmUntil){
                Notice("선택한 영상이 TV에서 재생됐어요.");confirmUntil=0;
            }else if(confirmUntil>0&&lastRead>=confirmUntil){
                Notice("TV에서 같은 영상이 재생되는지는 확인되지 않았어요.");confirmUntil=0;
            }
        }finally{polling=false;}
    }
    public async Task Play(string id)
    {
        if(Casting||closing||selected?.id!=id)return;
        confirmUntil=0;Casting=true;refresh();Notice("시청용 TV로 보내고 있어요…");
        try{
            var reply=await cast.Read(id);
            if(closing)return;
            if(selected?.id==id)SelectVideo(null);
            if(reply?.sent==true)confirmUntil=Environment.TickCount64+30000;
            Notice(reply?.sent==true?"전송했어요. TV에서 재생을 확인하고 있어요.":"재생 여부를 확인하지 못했어요. TV를 확인해 주세요.");
        }finally{
            Casting=false;
            if(!closing){refresh();_=ReadMedia();}
        }
    }
    const string Guide="""
        <!doctype html><html lang="ko"><meta charset="utf-8">
        <style>
        body{margin:0;display:grid;place-items:center;min-height:100vh;background:radial-gradient(ellipse at 25% 19%,#184045,transparent 60%),#0b1522;
        color:#f3faff;font:clamp(15px,2.1vw,22px)/1.6 "Segoe UI","Malgun Gothic",sans-serif;letter-spacing:-.04em;word-break:keep-all}
        main{width:min(80%,660px)}svg{width:75px;color:#83eed5}h1{font-size:2.15em;line-height:1.28;margin:24px 0}
        p{color:#c0d4e5}b{color:#92f2db}aside{margin-top:32px;border-left:3px solid #5fe7cb;padding-left:20px}small{display:block;margin-top:12px;color:#a5bdd1}
        </style><main>
        <svg viewBox="0 0 58 47" fill="none" stroke="currentColor" stroke-width="3" stroke-linecap="round" stroke-linejoin="round">
        <rect x="2" y="2" width="54" height="34" rx="7"/><path d="M24 11l13 8-13 8zM18 44h22M29 37v6"/></svg>
        <h1>여기서 고르고<br>TV에서 보세요</h1>
        <p>오른쪽에서 검색한 뒤 이곳에 뜨는 영상 제목이나 사진을 선택하세요. <b>TV에서 재생</b>을 누르면 시청용 TV의 YouTube로 보냅니다.</p>
        <aside>“유튜브에서 제주 바다를 검색하고<br>첫 번째 영상을 TV에서 재생해 줘.”<small>Skydive에 이렇게 요청해 보세요.</small></aside>
        <small>넷플릭스는 TV에서 검색하고 방향키로 고르세요. 앱에 따라 일부 키는 동작하지 않을 수 있어요.</small>
        </main></html>
        """;
}
