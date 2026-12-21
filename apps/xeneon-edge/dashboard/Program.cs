using System.Text.Json;
using Windows.Devices.Display.Core;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace XeneonDashboard;

static class Program
{
    public static readonly string DataFolder=Directory.GetParent(AppContext.BaseDirectory.TrimEnd('\\'))!.FullName;
    public static void Report(object state)
    {
        try { File.WriteAllText(Path.Combine(DataFolder,"dashboard-state.json"),JsonSerializer.Serialize(state)); }
        catch(IOException) {}
    }
    public static Screen? Target()
    {
        using var mgr=DisplayManager.Create(DisplayManagerOptions.None);
        var state=mgr.TryReadCurrentStateForAllTargets().State;
        if(state is null)return null;
        var paths=mgr.GetCurrentTargets().Where(t=>t.IsConnected&&t.TryGetMonitor()?.DisplayName=="XENEON EDGE")
            .Select(t=>state.GetPathForTarget(t)).Where(p=>p?.View?.Paths.Count==1).ToArray();
        if(paths.Length!=1||paths[0].SourceResolution is not {} size||size.Width!=2560||size.Height!=720)return null;
        var screens=Screen.AllScreens.Where(s=>s.Bounds.Width==size.Width&&s.Bounds.Height==size.Height).ToArray();
        return screens.Length==1?screens[0]:null;
    }
    public const int PageCount=10;
    public const int ActivityPage=3;
    public const int ChatPage=6;
    public static bool StartInAlbum {get;private set;}
    public static bool StartInHome {get;private set;}
    public static int Knob(int page,string text)
    {
        if(text.Length==0||!char.IsDigit(text[^1]))return page;
        if(text.Contains(" Xeneon-Next.exe result=",StringComparison.OrdinalIgnoreCase))return page%PageCount+1;
        if(text.Contains(" Xeneon-Prev.exe result=",StringComparison.OrdinalIgnoreCase))return (page+PageCount-2)%PageCount+1;
        return page;
    }
    [STAThread]
    static void Main(string[] args)
    {
        if(args is ["--roomdesk"]){ApplicationConfiguration.Initialize();RoomDesk.Run();return;}
        if(args is ["--check-layout"]){
            var check=new DeckHub(DataFolder);
            int p=1;var forward=new List<int>();var back=new List<int>();
            const string sample="2026-12-13T17:45:21 Xeneon-";
            for(int i=0;i<PageCount;i++)forward.Add(p=Knob(p,sample+"Next.exe result=0"));
            for(int i=0;i<PageCount;i++)back.Add(p=Knob(p,sample+"Prev.exe result=0"));
            if(!forward.SequenceEqual(new[]{2,3,4,5,6,7,8,9,10,1})||!back.SequenceEqual(new[]{10,9,8,7,6,5,4,3,2,1})||Knob(2,"")!=2)
                throw new InvalidOperationException("Knob routing");
            File.WriteAllText(Path.Combine(DataFolder,"check-layout.json"),JsonSerializer.Serialize(new{forward,back,panels=check.Summary()}));return;
        }
        StartInAlbum=args is ["--album"];
        StartInHome=args is ["--iot"];
        using var single=new Mutex(true,@"Local\XeneonEdgeDashboard6",out bool first);
        if(!first)return;
        ApplicationConfiguration.Initialize();
        try
        {
            using var session=new DisplaySession(args is ["--login"],()=>Target()?.Bounds);
            Application.Run(session);
        }
        catch(Exception e) {Report(new {status="error",error=e.GetType().Name,e.Message});}
    }
}

sealed class DashboardWindow:Form
{
    Rectangle area;
    Briefing? home;
    NaverPane? naver;
    PhotoAlbum? photos;
    CyPanel? cy;
    SmartHome? smartHome;
    DeckHub? hub;
    WebView2? player;
    string playerFile="";
    bool loadingMusic;
    int musicStatus;
    async void Music(){
        if(player is null||loadingMusic)return;
        if(page!=4){player.Visible=false;return;}
        loadingMusic=true;
        try{
            if(player.CoreWebView2==null){
                player.Bounds=new Rectangle((int)Math.Round(ClientSize.Height*.126),0,ClientSize.Width-(int)Math.Round(ClientSize.Height*.126),ClientSize.Height);
                player.Visible=true;player.BringToFront();
                await player.EnsureCoreWebView2Async(web.CoreWebView2.Environment);
                var c=player.CoreWebView2!;
                c.Settings.IsStatusBarEnabled=false;c.Settings.AreDefaultContextMenusEnabled=false;c.Settings.IsZoomControlEnabled=false;
                c.Settings.AreBrowserAcceleratorKeysEnabled=false;c.Settings.IsSwipeNavigationEnabled=false;
                c.NavigationStarting+=(_,e)=>{if(e.Uri!=playerFile&&e.Uri!="about:blank")e.Cancel=true;};
                c.NewWindowRequested+=(_,e)=>e.Handled=true;
                c.WebResourceResponseReceived+=(_,e)=>{
                    if(!Uri.TryCreate(e.Request.Uri,UriKind.Absolute,out var u))return;
                    if(u.IsFile&&u.LocalPath.EndsWith("index.html"))live["music-ui"]=e.Response.StatusCode;
                    if(u.Host=="127.0.0.1"&&u.Port==17832){
                      musicStatus=e.Response.StatusCode;
                      if(e.Request.Method=="POST"&&musicStatus==200)live["music-data"]=live.GetValueOrDefault("music-data")+1;
                    }
                };
                c.Navigate(playerFile);
            }
            if(!IsDisposed){player.Visible=page==4;if(page==4)player.BringToFront();}
        }catch(Exception){musicStatus=-1;}
        finally{loadingMusic=false;}
    }
    readonly Dictionary<int,long> versions=new();
    readonly System.Windows.Forms.Timer sync=new(){Interval=90};
    readonly string turn=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"MiraBoxXeneon","last-action.txt");
    FileSystemWatcher? turns;
    long lastTurn,turnCount;
    bool ready;
    string lastWay="";
    // Correlate the N4 helper signal with the page the WebView actually presents.
    sealed class Transition(long id,int from,int to,string way,long stamp)
    {
        public long Id {get;}=id;
        public int From {get;}=from;
        public int To {get;}=to;
        public string Way {get;}=way;
        public long Stamp {get;}=stamp;
        public int Shown {get;set;}
        public long? ElapsedMs {get;set;}
        internal readonly long started=Environment.TickCount64;
    }
    readonly Queue<Transition> history=new();
    int shownPage;
    long changeId;
    void Acknowledge(string token)
    {
        var parts=token.Split(':');
        if(parts.Length!=3||!long.TryParse(parts[1],out long id)||
           !int.TryParse(parts[2],out int shown)||shown<1||shown>Program.PageCount)return;
        var item=history.FirstOrDefault(c=>c.Id==id);
        if(item!=null&&item.Shown==0){
            item.Shown=shown;
            item.ElapsedMs=Environment.TickCount64-item.started;
        }
        if(id==changeId && shown==page){
            shownPage=shown;
            if(page==10&&!parked)smartHome?.Activate(true);
            // Let Edge Chat attach only after the new surface has been painted.
            Report();
        }
    }
    void Turned()
    {
        if(!ready||IsDisposed||parked)return;
        try{
            var stamp=File.GetLastWriteTimeUtc(turn).Ticks;
            if(stamp<=lastTurn)return;
            using var file=new FileStream(turn,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
            using var reader=new StreamReader(file);
            string text=reader.ReadToEnd().Trim();
            if(stamp!=File.GetLastWriteTimeUtc(turn).Ticks)return;
            int n=Program.Knob(page,text);
            if(n==page)return;
            lastTurn=stamp;
            turnCount++;lastWay=n==page%Program.PageCount+1?"next":"prev";
            Go(n,stamp-DateTime.UnixEpoch.Ticks);
        }catch(Exception e)when(e is IOException or UnauthorizedAccessException){}
    }
    void Go(int n,long stamp=0)
    {
        if(n<1||n>Program.PageCount||!ready)return;
        if(page==n){if(n==1&&naver?.Open==true)naver.Close();return;}
        naver?.Close(false);
        if(page==10)smartHome?.Leave();
        if(history.Count>=64)history.Dequeue();
        history.Enqueue(new(++changeId,page,n,stamp==0?"select":lastWay,stamp));
        page=n;shownPage=0;versions.Clear();live.Clear();
        if(page==DeckHub.WebAppsPage)hub?.Refresh(page);
        Music();
        web.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(new{type="page",page=n,id=changeId}));
        home?.Activate(n==1);
        photos?.Activate(n==7);
        cy?.Activate(n==8);
        Report();
    }
    void Pump()
    {
        if(!ready||IsDisposed)return;
        Turned();
        if(page==DeckHub.WebAppsPage && hub?.Pack(page,versions) is string data)
            web.CoreWebView2.PostWebMessageAsJson(data);
    }
    void Watch()
    {
        lastTurn=File.GetLastWriteTimeUtc(turn).Ticks;
        turns=new FileSystemWatcher(Path.GetDirectoryName(turn)!,Path.GetFileName(turn)){NotifyFilter=NotifyFilters.LastWrite|NotifyFilters.Size|NotifyFilters.FileName};
        FileSystemEventHandler handler=(_,_)=>{try{if(IsHandleCreated&&!IsDisposed)BeginInvoke((Action)Turned);}catch(InvalidOperationException){}};
        turns.Changed+=handler;turns.Created+=handler;turns.EnableRaisingEvents=true;
        sync.Tick+=(_,_)=>Pump();if(!parked)sync.Start();
    }
    readonly WebView2 web=new(){Dock=DockStyle.Fill,DefaultBackgroundColor=Color.Black};
    readonly System.Windows.Forms.Timer report=new(){Interval=2000};
    readonly Dictionary<string,int> live=new();
    int page=1;
    public DashboardWindow(Rectangle target,Action onDisplayChange)
    {
        displayChanged=onDisplayChange;
        area=target;
        Text="XENEON EDGE Dashboard";
        FormBorderStyle=FormBorderStyle.None;
        StartPosition=FormStartPosition.Manual;
        AutoScaleMode=AutoScaleMode.None;
        BackColor=Color.Black;
        Bounds=area;
        KeyPreview=true;
        KeyDown+=(_,e)=>{if(e.KeyCode==Keys.Escape){if(naver?.Open==true)naver.Close();else Close();}};
        Controls.Add(web);
        Shown+=Open;
        FormClosed+=(_,e)=>{ready=false;naver?.Dispose();cy?.Dispose();photos?.Dispose();home?.Dispose();turns?.Dispose();sync.Stop();sync.Dispose();report.Stop();report.Dispose();Program.Report(new {status="closed",reason=e.CloseReason.ToString(),updated=DateTimeOffset.Now});};
        report.Tick+=(_,_)=>{
            if(ready && !parked && page==10 && shownPage==10)smartHome?.Refresh();
            if(ready && !parked && page==1 && shownPage==1 && Visible && !IsDisposed)naver?.Poll();
            Report();
        };
    }
    void Report()
    {
        if(IsDisposed||!Visible)return;
        var b=Bounds;
        bool fullScreen=b==area&&Screen.FromControl(this).Bounds==area;
        bool railVisible=ready&&!parked&&!Disposing&&fullScreen&&WindowState==FormWindowState.Normal&&
            DisplayLayer.Check(Handle,area);
        Program.Report(new {status="running",monitor="XENEON EDGE",reconnects,page,b.X,b.Y,b.Width,b.Height,
            fullScreen,railVisible,WindowState=WindowState.ToString(),live,naver=naver?.Status,smartHome=smartHome?.Status,
            turnCount,lastWay,shownPage,history,chatPage=Program.ChatPage,pageCount=Program.PageCount,musicStatus,cy=page==8?cy?.Status:null,album=page==7?photos?.Status:null,briefing=page==1?home?.Status:null,decks=hub?.Summary(),updated=DateTimeOffset.Now});
    }
    readonly Action displayChanged;
    bool startingTemperature;
    long nextTemperature;
    async Task OpenTemperature()
    {
        if(startingTemperature||Environment.TickCount64<nextTemperature)return;
        startingTemperature=true;
        string notice;
        try { notice=await Task.Run(CpuTemperature.Start); }
        finally { startingTemperature=false;nextTemperature=Environment.TickCount64+6000; }
        if(ready&&!parked&&!IsDisposed&&page==2&&shownPage==2)
            web.CoreWebView2?.PostWebMessageAsJson(JsonSerializer.Serialize(new{type="notice",notice}));
    }
    bool parked;
    int reconnects;
    public int SelectedPage=>page;
    protected override bool ShowWithoutActivation=>true;
    public void Park()
    {
        if(parked||IsDisposed||Disposing)return;
        parked=true;
        smartHome?.Activate(false);
        naver?.Close();
        Hide();
        sync.Stop();
        if(page==1)home?.Activate(false);
        if(page==8)cy?.Activate(false);
    }
    public void Attach(Rectangle target)
    {
        if(IsDisposed||Disposing)return;
        bool wasAway=parked;
        area=target;
        if(wasAway&&WindowState!=FormWindowState.Normal)WindowState=FormWindowState.Normal;
        if(WindowState==FormWindowState.Normal&&Bounds!=area)Bounds=area;
        if(!wasAway)return;
        parked=false;
        reconnects++;
        Show();
        if(Bounds!=area)Bounds=area;
        if(ready){
            lastTurn=File.GetLastWriteTimeUtc(turn).Ticks;
            sync.Start();
            if(page==1)home?.Activate(true);
            if(page==DeckHub.WebAppsPage){versions.Clear();hub?.Refresh(page);}
            if(page==4)Music();
            if(page==7)photos?.Message("album:open");
            if(page==8)cy?.Activate(true);
            if(page==10&&shownPage==10)smartHome?.Activate(true);
        }
        Report();
    }
    protected override void WndProc(ref Message msg)
    {
        base.WndProc(ref msg);
        if((msg.Msg==0x007E||msg.Msg==0x0218)&&!IsDisposed&&!Disposing)
            displayChanged?.Invoke();
    }
    async void Open(object? sender,EventArgs args)
    {
        try
        {
            Bounds=area;
            hub=new DeckHub(Program.DataFolder);

            var env=await CoreWebView2Environment.CreateAsync(null,Path.Combine(Program.DataFolder,"WebViewData"));
            if(IsDisposed)return;
            await web.EnsureCoreWebView2Async(env);
            if(IsDisposed)return;
            var core=web.CoreWebView2;
            string music=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"Corsair","CUE5","html_widgets","com","playzzin","edgemusic");
            playerFile=new Uri(Path.Combine(music,"index.html")).AbsoluteUri;
            player=new WebView2{Visible=false,DefaultBackgroundColor=Color.Black};
            Controls.Add(player);
            core.Settings.AreBrowserAcceleratorKeysEnabled=false;
            core.Settings.IsStatusBarEnabled=false;
            core.Settings.IsZoomControlEnabled=false;
            core.Settings.IsPinchZoomEnabled=false;
            core.Settings.AreDefaultContextMenusEnabled=false;
            core.Settings.IsSwipeNavigationEnabled=false;
            core.NewWindowRequested+=(_,e)=>e.Handled=true;
            var taskWindows=new TaskWindows(
                ()=>ready&&!parked&&!IsDisposed&&Visible&&page==Program.ActivityPage&&shownPage==Program.ActivityPage,
                ()=>IsHandleCreated&&TaskWindows.GetForegroundWindow()==Handle);
            core.FrameCreated+=(_,e)=>taskWindows.Attach(e.Frame);
            core.NavigationStarting+=(_,e)=>{
                if(ready||(!e.Uri.StartsWith("data:text/html",StringComparison.OrdinalIgnoreCase)&&e.Uri!="about:blank"))e.Cancel=true;
            };
            naver=new NaverPane(this,data=>{
                if(ready&&page==1&&!IsDisposed)core.PostWebMessageAsJson(JsonSerializer.Serialize(data));
            });
            home=new Briefing(Program.DataFolder,json=>{
                if(ready && page==1 && !IsDisposed)core.PostWebMessageAsJson(json);
            }){ReadMail=MailReader.Read};
            home.InitReminders(()=>!parked&&!IsDisposed&&Visible&&Bounds==area&&Screen.FromControl(this).Bounds==area?area:null);
            photos=new PhotoAlbum(Program.DataFolder,json=>{
                if(ready&&page==7&&!IsDisposed)core.PostWebMessageAsJson(json);
            });
            cy=new CyPanel(Program.DataFolder,json=>{
                if(ready&&page==8&&!IsDisposed)core.PostWebMessageAsJson(json);
            });
            smartHome=new SmartHome(this,json=>{
                if(ready&&!parked&&page==10&&!IsDisposed)core.PostWebMessageAsJson(json);
            });
            FormClosing+=(_,_)=>smartHome.Dispose();
            core.WebMessageReceived+=(_,e)=>{
                if(!e.Source.StartsWith("data:text/html",StringComparison.OrdinalIgnoreCase)&&e.Source!="about:blank")return;
                var text=e.TryGetWebMessageAsString();
                if(text=="close")BeginInvoke((Action)Close);
                else if(text=="ready"){
                    ready=true;Watch();
                    if(Program.StartInHome&&!parked)Go(10);
                    else if(Program.StartInAlbum&&!parked)Go(7);
                    else{home.Activate(!parked);Report();}
                }
                else if(text.StartsWith("shown:"))Acknowledge(text);
                else if(int.TryParse(text,out var n))Go(n);
                else if(ready&&page==2&&shownPage==2&&!parked&&text=="cpu:temperature")_=OpenTemperature();
                else if(page==10&&shownPage==10&&!parked&&text.StartsWith("iot:",StringComparison.Ordinal))smartHome.Message(text);
                else if(page==8&&text.StartsWith("cy:"))cy.Message(text);
                else if(!parked&&page==7&&text.StartsWith("album:"))photos.Message(text);
                else if(page==1&&text=="home-layout-ok"){home.LayoutReady=true;naver.HomeReady();}
                else if(page==1&&shownPage==1&&!parked&&text.StartsWith("naver:",StringComparison.Ordinal))naver.Message(text);
                else if(page==1&&shownPage==1&&!parked&&text.StartsWith("mail:",StringComparison.Ordinal))home.MailMessage(text);
                else if(page==1&&!parked&&text.StartsWith("plan:"))home.UpdatePlanner(text);
                else if(page==1&&(text=="calendar-sync"||text.StartsWith("tasks:")||text.StartsWith("list:")||text.StartsWith("gcal:")))home.DayMessage(text);
                else if(page==DeckHub.WebAppsPage && !parked && text.StartsWith("key:") && text.Length<36)
                {
                    var parts=text.Split(':');
                    if(parts.Length==4 && int.TryParse(parts[1],out var id) && int.TryParse(parts[2],out var key)&&int.TryParse(parts[3],out var v)){
                        string notice=hub.Press(page,id,key,v);
                        if(notice!="")core.PostWebMessageAsJson(JsonSerializer.Serialize(new{type="notice",notice}));
                    }
                }
            };
            core.WebResourceResponseReceived+=(_,e)=>{
                if(!Uri.TryCreate(e.Request.Uri,UriKind.Absolute,out var u))return;


                if(u.Host!="127.0.0.1")return;
                if(u.Port is not (17835 or 17856)||e.Response.StatusCode!=200)return;
                var k=u.AbsolutePath;
                live[k]=live.GetValueOrDefault(k)+1;
            };
            using var stream=typeof(Program).Assembly.GetManifestResourceStream("XeneonDashboard.Dashboard.html")!;
            using var reader=new StreamReader(stream);
            using var homeReader=new StreamReader(typeof(Program).Assembly.GetManifestResourceStream("XeneonDashboard.Home.html")!);
            using var albumReader=new StreamReader(typeof(Program).Assembly.GetManifestResourceStream("XeneonDashboard.Album.html")!);
            using var extras=new StreamReader(typeof(Program).Assembly.GetManifestResourceStream("XeneonDashboard.Extras.html")!);
            using var smartReader=new StreamReader(typeof(Program).Assembly.GetManifestResourceStream("XeneonDashboard.SmartHome.html")!);
            using var cyReader=new StreamReader(typeof(Program).Assembly.GetManifestResourceStream("XeneonDashboard.CyBoard.html")!);
            web.NavigateToString(reader.ReadToEnd().Replace("<!-- CY -->",cyReader.ReadToEnd()).Replace("<!-- EXTRAS -->",extras.ReadToEnd()).Replace("<!-- HOME -->",homeReader.ReadToEnd()).Replace("<!-- ALBUM -->",albumReader.ReadToEnd()).Replace("<!-- SMART HOME -->",smartReader.ReadToEnd()+RoomDesk.Surface()));
            report.Start();
            Report();
        }
        catch(Exception e)
        {
            if(!IsDisposed)Close();
            Program.Report(new {status="error",error=e.GetType().Name,e.Message});
        }
    }
}
