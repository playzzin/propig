using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using System.Text.Json;
using Microsoft.Win32;
namespace EdgeChat;

sealed partial class Shell:Form
{
    readonly Page page=new();
    readonly Inbox inbox=new();
    readonly System.Windows.Forms.Timer timer=new(){Interval=130};
    readonly NotifyIcon tray=new(){Text="Edge Chat · 제논엣지 2번",Icon=SystemIcons.Application};
    readonly WebView2 board=new(){Dock=DockStyle.Fill,DefaultBackgroundColor=Color.FromArgb(9,15,23)};
    readonly bool fixture;
    readonly string webDir;
    Options options;
    List<Notice> notices=[];
    int request;
    string? lastLaunch;
    long launchAt;
    bool ready, revealing, reading, paused, starting, locked, exiting;
    long revealUntil, nextPoll,nextReport,nextFind,nextAttempt,nextLayer;
    protected override bool ShowWithoutActivation=>true;
    public Shell(bool fixture=false)
    {
        this.fixture=fixture;
        options=fixture?new Options():Options.Load();
        webDir=fixture?Path.Combine(Path.GetTempPath(),"edge-chat-check-"+Guid.NewGuid().ToString("N")):Path.Combine(Program.Data,"Browser");
        Text="Edge Chat · XENEON EDGE";
        StartPosition=FormStartPosition.Manual;
        FormBorderStyle=FormBorderStyle.None;
        ShowInTaskbar=false; AutoScaleMode=AutoScaleMode.None;
        BackColor=board.DefaultBackgroundColor;
        Controls.Add(board);
        DpiChanged+=(_,e)=>{if(board.CoreWebView2!=null)board.ZoomFactor=96d/e.DeviceDpiNew;};
        var menu=new ContextMenuStrip();
        menu.Items.Add("채팅 다시 표시",null,(_,_)=>{paused=false;page.Suppressed=false;});
        menu.Items.Add("기존 2페이지 사용",null,(_,_)=>{paused=true;LeavePage();});
        menu.Items.Add("Edge Chat 종료",null,(_,_)=>Close());
        tray.ContextMenuStrip=menu;
        tray.DoubleClick+=(_,_)=>{paused=false;page.Suppressed=false;};
        timer.Tick+=(_,_)=>TickPage();
        FormClosed+=(_,_)=>{
            exiting=true;timer.Stop();tray.Visible=false;
            SystemEvents.SessionSwitch-=SessionChanged;
            if(!fixture)Program.Status("status",new{status="stopped"});
            Application.ExitThread();
        };
    }

    public void Start()
    {
        var unused=Handle;
        page.Locate();
        if(!page.Edge.IsEmpty)Bounds=page.Work;
        tray.Visible=true;
        SystemEvents.SessionSwitch+=SessionChanged;
        timer.Start();
        BeginInvoke((Action)TickPage);
    }
    void SessionChanged(object sender,SessionSwitchEventArgs e)
    {
        if(exiting || !IsHandleCreated)return;
        if(e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.SessionUnlock)
            BeginInvoke((Action)(()=>{locked=e.Reason==SessionSwitchReason.SessionLock;if(locked)LeavePage();}));
    }
    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        if(m.Msg==0x7e && !fixture && !exiting && IsHandleCreated){
            LeavePage();BeginInvoke((Action)(()=>{page.Locate();TickPage();}));
        }
    }
    protected override void Dispose(bool disposing)
    {
        if(disposing){timer.Dispose();tray.Dispose();}
        base.Dispose(disposing);
    }

    void TickPage()
    {
        if(exiting)return;
        long now=Environment.TickCount64;
        if(now>=nextFind){
            if(page.Edge.IsEmpty)page.Locate();
            nextFind=now+4000;
        }
        bool active=page.ShouldShow() && !paused && !locked;
        if(!active && Visible)LeavePage();
        if(!ready && !starting && now>=nextAttempt && !page.Edge.IsEmpty)InitBoard();
        if(active && ready && !Visible){
            Bounds=page.Work;
            Show();
            nextLayer=0;
            Home();
        }
        if(active && Visible && now>=nextLayer){
            page.CheckBoard(Handle);
            nextLayer=now+360;
        }
        if(now>=nextPoll || revealing && now>revealUntil){
            if(revealing && now>revealUntil)Mask();
            nextPoll=now+(Visible?1500:6000);
            if(ready && !locked && !paused && (Visible || options.Enabled))RefreshFeed();
        }
        if(now>=nextReport){
            nextReport=now+2500;
            Program.Status("status",new{version=typeof(Shell).Assembly.GetName().Version!.ToString(3),page=page.Current,host=page.HostPresent,
                onSurface=Visible && Page.InFront(Handle,page.Work),
                monitor=!page.Edge.IsEmpty,visible=Visible && Page.IsWindowVisible(Handle),ready,notifications=inbox.Source,
                total=notices.Count,masked=!revealing,width=ClientSize.Width,height=ClientSize.Height,at=DateTimeOffset.Now});
        }
    }
    void LeavePage()
    {
        if(Visible)Hide();
        if(IsHandleCreated && Page.IsTopmost(Handle))TopMost=false;
        Home();
    }

    void Mask()
    {
        revealing=false;request++;
        notices=notices.Select(x=>x with {title="",body=""}).ToList();
        Post(new{type="mask"});
    }
    void Home()
    {
        Mask();
        Post(new{type="home"});
        if(Visible)RefreshFeed();
    }
    void Post(object obj)
    {
        if(!ready||board.IsDisposed)return;
        try{board.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(obj));}
        catch{ready=false;nextAttempt=Environment.TickCount64+1500;}
    }
    void Tip(string text)=>Post(new{type="tip",text});

    internal async void InitBoard()
    {
        starting=true;ready=false;
        try{
            var env=await CoreWebView2Environment.CreateAsync(null,Path.Combine(webDir,"Board"));
            if(exiting)return;
            await board.EnsureCoreWebView2Async(env);
            board.ZoomFactor=96d/DeviceDpi;
            var core=board.CoreWebView2;
            core.Settings.AreDefaultContextMenusEnabled=false;
            core.Settings.AreDevToolsEnabled=false;
            core.Settings.AreHostObjectsAllowed=false;
            core.Settings.IsZoomControlEnabled=false;
            core.Settings.IsStatusBarEnabled=false;
            core.Settings.IsSwipeNavigationEnabled=false;
            core.Settings.AreBrowserAcceleratorKeysEnabled=false;
            core.NewWindowRequested+=(_,e)=>e.Handled=true;
            core.NavigationStarting+=(_,e)=>{
                if(ready||!(e.Uri=="about:blank"||e.Uri.StartsWith("data:text/html",StringComparison.OrdinalIgnoreCase)))e.Cancel=true;
            };
            core.WebMessageReceived+=Receive;
            core.ProcessFailed+=(_,_)=>{if(!fixture){LeavePage();Close();}};
            core.NavigateToString(Program.Document("Board.html"));
        }catch{nextAttempt=Environment.TickCount64+4500;}
        finally{starting=false;if(!ready)nextAttempt=Environment.TickCount64+5000;}
    }
    void ListApps()
    {
        var apps=options.Ordered().Select(id=>Services.Get(id)!).Select(s=>new{
            id=s.Id,name=s.Name,label=s.Label
        }).ToArray();
        Post(new{type="apps",apps,enabled=options.Enabled});
    }

    async void RefreshFeed()
    {
        if(reading)return;
        var stamp=request;
        reading=true;
        try{
            var list=await inbox.Read(options.Enabled,revealing && Visible && !locked);
            if(stamp!=request || !ready || locked || exiting)return;
            notices=list;
            if(!Visible)return;
            Post(new{type="feed",list,revealing,source=inbox.Source,enabled=options.Enabled});
        }catch{Tip("알림을 다시 읽는 중입니다.");}
        finally{reading=false;if(stamp!=request)nextPoll=0;}
    }

    async void Receive(object? sender,CoreWebView2WebMessageReceivedEventArgs e)
    {
        if(e.Source!="about:blank" || sender!=board.CoreWebView2 || exiting)return;
        try{
            using var msg=JsonDocument.Parse(e.WebMessageAsJson);
            var node=msg.RootElement;
            string Get(string prop)=>node.TryGetProperty(prop,out var v)?v.GetString()??"":"";
            var action=Get("action");
            if(action=="ready"){ready=true;nextPoll=0;ListApps();return;}
            if(!ready||!Visible||locked||paused||(!fixture && !page.ShouldShow()))return;
            switch(action){
                case "home":Home();ListApps();break;
                case "deck":page.Suppressed=true;LeavePage();break;
                case "mask":Mask();RefreshFeed();break;
                case "reveal":
                    if(!options.Enabled)return;
                    request++;revealing=true;revealUntil=Environment.TickCount64+45000;
                    RefreshFeed();break;
                case "clear":
                    inbox.Dismiss(DateTimeOffset.Now);Mask();RefreshFeed();break;
                case "order":
                    var ids=Get("text").Split(',');
                    if(!Options.ValidOrder(ids))return;
                    options=options with{Order=ids};if(!fixture)options.Save();
                    ListApps();Home();break;
                case "switchBell":
                    if(fixture)return;
                    bool enable=!options.Enabled;
                    if(enable && !await Inbox.Ask()){Tip("Windows의 알림 접근 권한을 확인해 주세요.");return;}
                    options=options with{Enabled=enable};options.Save();
                    Mask();notices.Clear();ListApps();RefreshFeed();break;
                case "open":
                    var service=Services.Get(Get("id"));
                    if(service==null)return;
                    var handle=Get("handle");
                    if(handle.Length>0 && !notices.Any(n=>n.app==service.Id && n.handle==handle))return;
                    var now=Environment.TickCount64;
                    if(lastLaunch==service.Id && now-launchAt<1300)return;
                    Mask();
                    lastLaunch=service.Id;launchAt=now;
                    if(!service.Launch(fixture?CaptureLaunch:Services.Open))Tip(service.Name+"을 열지 못했어요. 앱 설치 상태를 확인해 주세요.");
                    break;
            }
        }catch{Tip("요청을 처리하지 못했어요. 다시 시도해 주세요.");}
    }
}
