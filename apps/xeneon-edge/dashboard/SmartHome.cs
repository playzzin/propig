using System.Diagnostics;
using System.Net;
using System.Text.Json;

namespace XeneonDashboard;

// Personal addresses, the optional paired TV driver and artwork stay on this PC.
sealed class SmartHome : IDisposable
{
    readonly Action<string> send;
    readonly Form dashboard;
    RoomMap? map;
    readonly bool desktop,startInControls;
    readonly HomeEndpoint? endpoint;
    readonly string? household;
    Uri? boundOrigin;
    string Server=>endpoint?.State??"unconfigured";
    bool mapped,sendPlan;
    readonly HomeSurface? sensors;
    readonly string tvDir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"HomeAssistant-9950X","GeuttunTV");
    readonly string? art,qr;
    readonly bool tvEnabled,console,curtains;
    bool active,clock,disposed,sendArt,busy=false;
    bool history=>sensors?.Expanded??false;
    string? lastKey;
    long lastCommand,powerRequested;
    string TvExe=>Path.Combine(tvDir,"Run","GeuttunTV.exe");
    // Activate the registered app identity. Never run a replaceable desktop shortcut
    // or bind to a version-specific WindowsApps installation path.
    const string SkydiveId=@"shell:AppsFolder\OpenAI.Codex_2p2nqsd0c76g0!Skydive";
    static readonly string SkydiveAlias=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Microsoft","WindowsApps","openai-skydive-taskbar.exe");
    static readonly string VoicePanel=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "HomeAssistant-9950X","PC-Power","VoiceWake","Run","GeuttunVoice.exe");
    long lastLaunch;
    record Config(string? Origin,bool EnableTV,bool Console=false,bool Curtains=false,string? SearchAdapter=null,string? VacuumDevice=null,
        string? GoogleHomeId=null,string? DiscoveryId=null,bool StartInControls=false);
    readonly Purifier water=new(Program.DataFolder);
    VacuumMonitor vacuum=new(Program.DataFolder,null,null);
    CancellationTokenSource? vacuumRead,quick;
    long nextVacuum;
    string? pending;
    bool VisibleHome=>active&&!disposed&&!clock&&dashboard.Visible&&dashboard.WindowState==FormWindowState.Normal;
    readonly string? searchAdapter;
    readonly CancellationTokenSource lifetime=new();
    CancellationTokenSource? waterRead;
    string waterState="waiting";
    long nextWater,lastSearch;
    bool searching=false;
    TvRoom? room;
    bool RemoteVisible=>active&&!clock&&!history||room is {IsDisposed:false,WindowState:not FormWindowState.Minimized};
    bool Transmitting=>searching||room?.Casting==true;
    record TvInfo(bool open,bool ready,string? status,string? volume,bool? muted,DateTimeOffset updated);
    TvInfo? latest;
    bool tvChecking=false;
#if LOCAL_TV
    GeuttunTV.Home? driver;
    long nextPoll,lastReconnect;
    int missedReads;
    const bool CanPower=true;
    // A newly discovered sensor server cannot inherit a TV command pairing.
    bool TvRoute=>Server=="online"&&boundOrigin==new Uri(GeuttunTV.Home.Base);
#else
    const bool CanPower=false;
    bool TvRoute=>true;
#endif
    public object Status=>new { active,clock,mapped,floor=map!=null,server=Server,view=sensors?.State??"unconfigured",console,compact=sensors?.CompactApplied??false,
        panel=sensors?.PanelBounds,curtainView=sensors?.Curtains??false,googleView=sensors?.GoogleView??false,
        googleDevices=sensors?.GoogleDevices??false,robot=sensors?.Robot.Status,vacuum=vacuum.Status,history,tv=tvEnabled,integrated=tvEnabled&&CanPower,
        vacuumPhone=sensors?.Phone.Visible??false,phoneCheck=sensors?.Phone.Hint,phoneTouch=sensors?.Phone.ReceivesTouch??false,
        purifier=water.Enabled?waterState:null,waterPc=water.IsDesktop,waterUpdated=water.Last?.observed,search=searchAdapter!=null,
        tvRoute=tvEnabled&&TvRoute,tvChecking,tvState=Fresh(latest)?latest!.status:null };
    public SmartHome(Form owner,Action<string> send,bool desktop=false)
    {
        this.desktop=desktop;
        this.send=send;dashboard=owner;
        string path=Path.Combine(Program.DataFolder,"smart-home.json");
        if(!File.Exists(path))return;
        try {
            var config=JsonSerializer.Deserialize<Config>(File.ReadAllText(path));
            if(config==null||!ValidOrigin(config.Origin,out var origin))return;
            console=config.Console;
            curtains=config.Curtains;
            startInControls=!desktop&&config.StartInControls;
            endpoint=new HomeEndpoint(origin!,config.DiscoveryId);
            sensors=new HomeSurface(owner,origin!,Refresh,console,config.VacuumDevice,config.GoogleHomeId);
            household=sensors.HasGoogleHome?config.GoogleHomeId:null;
            Bind(origin!);
            mapped=map!=null&&!startInControls;
            tvEnabled=config.EnableTV&&File.Exists(TvExe);
            if(tvEnabled&&CanPower&&!string.IsNullOrWhiteSpace(config.SearchAdapter))searchAdapter=config.SearchAdapter;
            art=Artwork(Path.Combine(Program.DataFolder,"smart-home.png"));
            if(tvEnabled)qr=Artwork(Path.Combine(tvDir,"Galaxy-TV.png"));
        } catch(Exception e)when(e is IOException or UnauthorizedAccessException or JsonException) { }
    }
    static string? Artwork(string file)=>new FileInfo(file) is {Exists:true,Length:>0 and <600000}
        ?"data:image/png;base64,"+Convert.ToBase64String(File.ReadAllBytes(file)):null;
    static bool ValidOrigin(string? input,out Uri? uri)
    {
        if(!Uri.TryCreate(input,UriKind.Absolute,out uri)||uri.Scheme is not ("http" or "https")||
           uri.UserInfo!=""||uri.PathAndQuery!="/"||uri.Fragment!=""||!IPAddress.TryParse(uri.Host,out var ip))return false;
        return ip.GetAddressBytes() is [10,_,_,_] or [192,168,_,_] or [172,>=16 and <=31,_,_];
    }
    void Bind(Uri origin){
        if(origin==boundOrigin)return;
        // Recreate origin-bound readers. Never transfer a grant to another address.
        boundOrigin=origin;
        vacuumRead?.Cancel();
        vacuum.Dispose();
        vacuum=new(Program.DataFolder,origin,household);
        nextVacuum=0;
        map?.Dispose();
        map=RoomMap.Load(Program.DataFolder,origin);
        sendPlan=true;
        if(map==null)mapped=false;
    }
    void Probe(bool retry=false){
        if(endpoint==null||sensors==null)return;
        _=endpoint.Poll(retry,(origin,state)=>{
            if(disposed)return;
            Bind(origin);
            sensors.Server(origin,state,retry);
            if(active&&!clock)Refresh();
        },lifetime.Token);
    }
    public void Activate(bool enabled)
    {
        if(disposed)return;
        if(!enabled){
            map?.Stop();
            StopVacuum();
            active=false;powerRequested=0;sensors?.Hide();waterRead?.Cancel();
#if LOCAL_TV
            if(!busy&&!RemoteVisible)ReleaseDriver();
#endif
            return;
        }
        if(active)return;
        active=true;sendArt=sendPlan=true;
        if(sensors==null)clock=true;
        if(!clock&&!mapped&&!desktop)sensors?.Show();
        Refresh();
    }
    static bool Fresh(TvInfo? info)=>info is {open:true,ready:true}&&(DateTimeOffset.Now-info.updated).TotalSeconds is >=-2 and <15;
    public void Refresh()
    {
        if(disposed)return;
        if(active&&!clock&&!mapped&&!desktop)sensors?.Fit();
        if(tvEnabled&&RemoteVisible){
            TvInfo? reported=null;
            try{
                reported=JsonSerializer.Deserialize<TvInfo>(File.ReadAllText(Path.Combine(tvDir,"display.json")));
            }catch(Exception e)when(e is IOException or UnauthorizedAccessException or JsonException){}
            if(Fresh(reported)&&(latest==null||reported!.updated>latest.updated))latest=reported;
            if(!Fresh(latest))latest=null;
#if LOCAL_TV
            // Reuse the companion's readings. Poll only while the remote is visible and standalone.
            if(!Fresh(reported)&&!busy&&!Transmitting&&Environment.TickCount64>=nextPoll)_=Operate(null);
#endif
        }
        var shown=Fresh(latest)&&TvRoute?latest:null;
        room?.UpdateRemote(shown?.status,shown?.volume,shown?.muted,shown?.updated.ToLocalTime().ToString("HH:mm:ss"),
            Transmitting||busy,searchAdapter!=null);
        if(!active)return;
        if(VisibleHome)Probe();
        if(VisibleHome&&mapped&&Server=="online")map?.Poll(false,Refresh);
        if(!clock&&!history&&!desktop&&water.Enabled&&waterRead==null&&Environment.TickCount64>=nextWater)_=CheckWater("poll");
        if(VisibleHome&&Server=="online"&&sensors is {HasGoogleHome:true}&&(!history||sensors.GoogleRoutines)&&
           vacuum.Enabled&&vacuumRead==null&&Environment.TickCount64>=nextVacuum)_=CheckVacuum(false);
        var shared=desktop&&mapped&&waterRead==null?water.LatestShared(DateTimeOffset.Now):null;
        send(JsonSerializer.Serialize(new {type="iot",clock,server=Server,configured=sensors!=null,console,history,curtains,
            mapped,plan=sendPlan?map?.Plan:null,floor=mapped?map?.Status:null,voicePanel=mapped&&File.Exists(VoicePanel),
            water=water.Enabled?new {state=shared!=null?"shared":waterState,pc=water.IsDesktop,sample=shared??water.Last,reading=waterRead!=null}:null,
            search=searchAdapter!=null,searching=Transmitting,watch=tvEnabled&&CanPower,
            googleHome=sensors?.HasGoogleHome??false,googleView=sensors?.GoogleView??false,googleDevices=sensors?.GoogleDevices??false,robot=sensors?.Robot.Status,
            vacuum=vacuum.Status,pending,
            vacuumPhone=sensors?.Phone.Visible??false,phoneCheck=sensors?.Phone.Hint,
            curtainView=sensors?.Curtains??false,vacuumView=sensors?.Vacuum??false,fullFrame=sensors?.FullFrame??false,compact=sensors?.CompactApplied??false,
            state=sensors?.State,art=sendArt?art:null,qr=sendArt?qr:null,tvEnabled,tvRoute=TvRoute,tvChecking,
            skydive=File.Exists(SkydiveAlias),canPower=tvEnabled&&CanPower,tv=shown}));
        sendArt=sendPlan=false;
    }
    public void Message(string command)
    {
        if(!active||disposed)return;
        if(command=="iot:clock"){StopVacuum();powerRequested=0;map?.Stop();clock=true;sensors?.Hide();waterRead?.Cancel();Refresh();return;}
        if(command=="iot:panel"){clock=false;sendPlan=true;if(!mapped)sensors?.Show();Refresh();return;}
        if(clock)return;
        if(command=="iot:map"&&map!=null&&sensors!=null){
            if(sensors.State=="opening"||quick!=null)return;
            powerRequested=0;mapped=sendPlan=true;sensors.Hide();
            if(sensors.Expanded)sensors.OverviewHidden();
            Refresh();return;
        }
        if(mapped&&command=="iot:map-link"){
            if(Server!="online")Probe(true);
            else map?.Poll(true,Refresh);
            Refresh();return;
        }
        if(mapped&&command=="iot:roomdesk"&&!desktop){RoomDesk.Open();return;}
        if(mapped&&command=="iot:voice-panel"){
            if(!VisibleHome||!File.Exists(VoicePanel)||Environment.TickCount64-lastLaunch<1000)return;
            lastLaunch=Environment.TickCount64;
            try{
                // The panel starts with the local microphone off. Only the user can enable it there.
                using var app=Process.Start(new ProcessStartInfo(VoicePanel){UseShellExecute=false});
            }catch(Exception e)when(e is System.ComponentModel.Win32Exception or IOException or InvalidOperationException){
                Notice("PC 음성 대기 창을 열지 못했어요.");
            }
            return;
        }
        if(mapped&&desktop&&command is "iot:house" or "iot:curtains" or "iot:google-routines" or "iot:history"){
            try{
                if(command!="iot:google-routines"&&Server!="online")Notice("센서 서버 연결을 먼저 확인해 주세요.");
                else if(sensors?.OpenOnPrimary(command[4..])!=true)Notice("연결된 브라우저를 확인해 주세요.");
            }catch(Exception e)when(e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException){
                Notice("PC에서 연결 창을 열 수 없어요.");
            }
            return;
        }
        if(mapped&&!desktop&&command is "iot:classic" or "iot:history" or "iot:curtains" or
            "iot:google-routines" or "iot:quick-start" or "iot:quick-pause" or "iot:quick-dock"){
            mapped=false;map?.Stop();
            if(command=="iot:classic"){sensors?.Show();Refresh();return;}
        }
        if(command=="iot:frame"||command=="iot:records"){
            if(sensors is {Curtains:true}&&sensors.FullFrame==(command=="iot:frame")){
                sensors.ToggleFrame();Refresh();
            }
            return;
        }
        if(command=="iot:refresh"){
            CancelShortcut();
            if(sensors is {GoogleView:true})sensors.Retry();
            else if(sensors is {State:not "opening"})Probe(true);
            Refresh();return;
        }
        if(command=="iot:vacuum-link"){
            if(Server!="online"){Notice("센서 서버에 다시 연결한 뒤 시도해 주세요.");return;}
            if(VisibleHome&&!history&&sensors is {HasGoogleHome:true}&&vacuum.Enabled&&vacuumRead==null){
                _=CheckVacuum(true);Refresh();
            }
            return;
        }
        if(command=="iot:quick-cancel"){CancelShortcut();Refresh();return;}
        if(command is "iot:quick-start" or "iot:quick-pause" or "iot:quick-dock"){
            if(VisibleHome&&sensors is {HasGoogleHome:true,Expanded:false,State:not "opening"}&&quick==null)
                _=Shortcut(sensors,"iot:x1-"+command[10..]);
            return;
        }
        if(command=="iot:x1-phone"){
            if(sensors is {GoogleRoutines:true}&&dashboard.Visible&&dashboard.WindowState==FormWindowState.Normal)
                _=ToggleVacuumPhone(sensors);
            return;
        }
        if(command is "iot:x1-start" or "iot:x1-pause" or "iot:x1-dock"){
            if(quick==null&&sensors is {GoogleRoutines:true,State:"attached"}&&VisibleHome)
                sensors.Robot.Press(command);
            return;
        }
        HomePage? destination=command switch{
            "iot:history"=>history?HomePage.Overview:HomePage.History,
            "iot:curtains" when !history&&curtains=>HomePage.Curtains,
            "iot:vacuum" when !history=>HomePage.Vacuum,
            "iot:google-routines" when !history||sensors is {GoogleView:true}=>HomePage.GoogleRoutines,
            "iot:google-devices" when !history||sensors is {GoogleView:true}=>HomePage.GoogleDevices,
            _=>null
        };
        if(destination.HasValue&&sensors!=null){
            CancelShortcut();
            powerRequested=0;
            sensors.Navigate(destination.Value);
            Refresh();return;
        }
        if(history&&!(command=="iot:curtain-status"&&sensors is {Curtains:true,CompactApplied:true}))return;
        if(!command.StartsWith("iot:",StringComparison.Ordinal))return;
        string key=command[4..];
        if(key=="watch"&&tvEnabled&&CanPower){
            if(room==null){
                var next=new TvRoom(tvDir,RoomCommand,Refresh);
                room=next;
                next.FormClosed+=(_,_)=>{
                    room=null;
#if LOCAL_TV
                    if(!RemoteVisible&&!busy)ReleaseDriver();
#endif
                };
                // The chat overlay identifies the XENEON host via its unowned main window.
                next.Show(dashboard);
            }else{
                if(room.WindowState==FormWindowState.Minimized)room.WindowState=FormWindowState.Normal;
                room.Activate();
            }
            return;
        }
        if(key is "water-open" or "water-controls" or "water-stats" or "water-poll" or "water-client"){
            if(water.Enabled&&waterRead==null&&(key!="water-client"||water.IsDesktop)){_=CheckWater(key[6..]);Refresh();}
            return;
        }
        if(key=="curtain-status"){
            if(!history)return;
            key="covers";
        }
        var now=Environment.TickCount64;
        if(key is "house" or "television" or "tuya" or "covers" or "skydive" or "phone" or "ecovacs"){
            if(now-lastLaunch<1500||sensors==null||key=="television"&&!tvEnabled)return;
            lastLaunch=now;
            try{
                if(key is "skydive" or "phone"){
                    if(key=="skydive"&&!File.Exists(SkydiveAlias)){Notice("ChatGPT 설치와 Skydive 앱 실행 별칭을 확인하세요.");return;}
                    var start=key=="phone"?new ProcessStartInfo("ms-phone:"){UseShellExecute=true}:
                        new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe")){UseShellExecute=false};
                    if(key=="skydive")start.ArgumentList.Add(SkydiveId);
                    using var p=Process.Start(start);
                    Notice(key=="phone"?"PC에서 휴대폰과 연결을 확인하세요.":"공식 Skydive를 열도록 요청했어요. 듣기 상태를 확인하세요.");
                }else if(Server!="online")Notice("센서 서버에 다시 연결한 뒤 시도해 주세요.");
                else if(!sensors.OpenOnPrimary(key))Notice("PC에서 Chrome 연결을 확인하세요.");
            }catch(Exception e)when(e is System.ComponentModel.Win32Exception or IOException or InvalidOperationException or UnauthorizedAccessException){
                Notice("PC에서 앱 설치와 연결 상태를 확인해 주세요.");
            }
            return;
        }
        TvCommand(key);
    }
    void CancelShortcut(){
        quick?.Cancel();
        pending=null;
    }
    void StopVacuum(){
        CancelShortcut();
        vacuumRead?.Cancel();
    }
    // Only an explicit, trusted main-card tap can start this bounded operation.
    // Reopening the page, polling, reconnecting and attaching Chrome never replay it.
    async Task Shortcut(HomeSurface surface,string command){
        using var request=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        request.CancelAfter(7500);
        quick=request;
        pending=command;
        powerRequested=0;
        surface.Navigate(HomePage.GoogleRoutines);
        Refresh();
        try{
            while(VisibleHome&&surface.GoogleRoutines&&surface.State is "opening" or "attached"){
                request.Token.ThrowIfCancellationRequested();
                if(surface.Robot.Failed)break;
                if(surface.State=="attached"&&surface.Robot.CanPress){
                    pending=null;
                    surface.Robot.Press(command,request.Token);
                    return;
                }
                await Task.Delay(90,request.Token);
            }
        }catch(OperationCanceledException){}
        finally{
            pending=null;
            quick=null;
            if(!disposed&&active)Refresh();
        }
    }
    async Task CheckVacuum(bool show){
        if(vacuumRead!=null)return;
        using var request=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        vacuumRead=request;
        try{
            await vacuum.Update(show,request.Token);
        }finally{
            if(vacuumRead==request){
                vacuumRead=null;
                nextVacuum=Environment.TickCount64+(request.IsCancellationRequested?0:vacuum.Interval);
                if(!disposed&&active&&!clock)Refresh();
            }
        }
    }
    async Task ToggleVacuumPhone(HomeSurface surface){
        await surface.Phone.Toggle(dashboard.RectangleToScreen(dashboard.ClientRectangle));
        if(!disposed&&active)Refresh();
    }
    void RoomCommand(string key){
        if(room==null||disposed)return;
        if(key=="failed"){Notice("영상 창을 열 수 없어요. WebView2를 확인해 주세요.");return;}
        if(key.StartsWith("play:",StringComparison.Ordinal)){
            if(Fresh(latest)&&latest?.status=="on"&&!busy&&!Transmitting)_=room.Play(key[5..]);
            else{room.Notice("TV 연결 상태를 확인한 뒤 다시 눌러 주세요.");Refresh();}
            return;
        }
        TvCommand(key);
    }
    void TvCommand(string key)
    {
        var now=Environment.TickCount64;
        if(key.StartsWith("find:",StringComparison.Ordinal)){
            var search=MediaSearch.Parse(key);
            if(search==null){Notice("검색어를 100자 안으로 입력하세요.");return;}
            if(Transmitting||now-lastSearch<850)return;
            lastSearch=now;
            if(search.Destination=="web"){
                try{search.OpenWeb();}
                catch(Exception){Notice("기본 브라우저를 확인해 주세요.");}
                return;
            }
#if LOCAL_TV
            if(TvRoute&&searchAdapter!=null&&Fresh(latest)&&latest?.status=="on"&&!busy)_=SearchTv(search);
            else Notice("TV 연결을 확인하거나 PC 검색을 사용하세요.");
#endif
            return;
        }
        if(!tvEnabled)return;
        if(key=="cancel"){powerRequested=0;return;}
        if(key=="remote"){OpenCompanion(null);return;}
#if LOCAL_TV
        if(key=="tv-check"){
            if(!VisibleHome||history||!TvRoute||busy||Transmitting||now-lastReconnect<1500)return;
            if(Fresh(latest)&&latest!.status is "on" or "cast")return;
            lastReconnect=now;powerRequested=0;missedReads=0;
            ReleaseDriver();
            _=Operate(null);Refresh();return;
        }
#endif
        if(key is not ("back" or "up" or "home" or "left" or "ok" or "right" or "prev" or "down" or "next" or
            "quieter" or "mute" or "louder" or "play" or "youtube" or "ytmusic" or "netflix" or "power" or "confirm-power"))return;
        if(!TvRoute){powerRequested=0;Notice("TV가 연결된 서버 주소를 확인해 주세요.");return;}
        if(!Fresh(latest)){Notice("TV 상태를 다시 확인해 주세요.");Refresh();return;}
        bool volume=key is "quieter" or "louder" or "mute";
        if(key is "power" or "confirm-power"){
            if(!CanPower||latest!.status is not ("on" or "off" or "unknown"))return;
            if(key=="power"){powerRequested=now;return;}
            if(powerRequested==0||now-powerRequested>12000){Notice("전원 변경을 다시 확인해 주세요.");return;}
            key="power";
        }else if(latest!.status!="on"&&!(volume&&latest.status=="cast"))return;
        powerRequested=0;
        if(busy||Transmitting){Notice("TV 응답을 기다리고 있어요.");return;}
        if(key==lastKey&&now-lastCommand<(key is "mute" or "play" or "power" or "youtube" or "ytmusic" or "netflix"?850:145))return;
        lastKey=key;lastCommand=now;
#if LOCAL_TV
        _=Operate(key);
#else
        OpenCompanion(key);
#endif
    }
    async Task CheckWater(string mode)
    {
        using var request=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        waterRead=request;
        try{
            var result=await water.Update(mode,request.Token);
            if(request.IsCancellationRequested)return;
            waterState=result;
            if(mode!="poll"&&water.IsDesktop)Notice(result switch{
                "live"=>"PC에서 정수기 상태를 확인했어요.","boot"=>"정수기 전용 Android를 시작하고 있어요.",
                "open"=>"PC의 SK 앱에서 로그인과 정수기 선택을 확인하세요.",
                "stalled"=>"정수기 전용 Android가 응답하지 않아요. 창을 닫고 다시 열어 주세요.",
                "setup"=>"Google Play에서 SK인텔릭스 서비스를 설치하세요.",
                "detail"=>"PC의 정수기 화면을 확인하세요.","loading"=>"정수기 상태를 불러와요.",
                _=>"PC의 정수기 연결을 확인하세요."});
            else if(mode!="poll")Notice(result switch{
                "live"=>"정수기 상태를 확인했어요.","locked"=>"갤럭시 잠금을 풀어 주세요.",
                "open"=>"SK인텔릭스 서비스에서 IoT → 정수기 → 상태표시를 열어 주세요.",
                "detail"=>"갤럭시에서 정수기 화면을 확인하세요.","loading"=>"정수기 상태를 불러와요.",
                _=>"갤럭시 연결을 확인해 주세요."});
        }finally{
            waterRead=null;
            nextWater=Environment.TickCount64+(request.IsCancellationRequested?0:waterState switch{
                "loading"=>2000,"boot"=>5000,"setup" or "open" when water.IsDesktop=>10000,_=>25000});
            if(active&&!disposed&&!clock&&!history)Refresh();
        }
    }
#if LOCAL_TV
    async Task SearchTv(MediaSearch search)
    {
        searching=true;Refresh();
        try{
            bool accepted=await search.Send(searchAdapter!,lifetime.Token);
            if(!disposed)Notice(accepted?search.Destination=="tv"?"TV에 검색을 요청했어요. 결과가 없으면 PC 검색을 이용하세요.":
                "열린 TV 검색창에 입력을 요청했어요.":"TV 연결을 확인해 주세요.");
        }catch(Exception){if(!disposed)Notice("TV 검색 연결을 확인하거나 PC 검색을 이용하세요.");}
        finally{searching=false;Refresh();}
    }
    void ReleaseDriver(){driver?.Dispose();driver=null;}
    async Task Operate(string? key)
    {
        busy=true;
        tvChecking=key==null;
        bool connected=false;
        try{
            driver??=new GeuttunTV.Home();
            var (state,sent)=await driver.Run(key);
            if(disposed)return;
            connected=state.status is "on" or "cast";
            latest=new(true,true,state.status,state.volume,state.muted,DateTimeOffset.Now);
            if(key!=null)Notice(!sent?"TV 변경을 확인하지 못했어요.":key is "quieter" or "louder" or "mute"?"음량 변경을 확인했어요.":"시청용 TV에 전송했어요.");
        }catch(Exception){if(!disposed&&key!=null)Notice("시청용 TV 연결을 확인해 주세요.");}
        finally{
            busy=tvChecking=false;
            // Failed Cast readers keep a stale socket or their own long cooldown.
            // Reopen only for a fresh status read. A key is never queued or replayed.
            if(key=="power")missedReads=1;
            else if(connected)missedReads=0;
            else if(key==null)missedReads=Math.Min(4,missedReads+1);
            if(!connected||disposed||!RemoteVisible)ReleaseDriver();
            nextPoll=Environment.TickCount64+(missedReads is >=1 and <=3?1800:4500);
            if(!disposed&&RemoteVisible)Refresh();
        }
    }
#endif
    void OpenCompanion(string? key)
    {
        if(key=="power")return;
        try{
            var start=new ProcessStartInfo(TvExe){UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(TvExe)!};
            if(key==null)start.ArgumentList.Add("--show");
            else{start.ArgumentList.Add("--key");start.ArgumentList.Add(key);}
            using var p=Process.Start(start);
            Notice(p==null?"리모컨을 열 수 없어요.":key==null?"데스크톱에서 TV 리모컨을 열었어요.":"시청용 TV 리모컨에 요청을 보냈어요.");
        }catch(Exception e)when(e is System.ComponentModel.Win32Exception or IOException or InvalidOperationException){
            Notice("TV 리모컨 실행 파일을 확인해 주세요.");
        }
    }
    void Notice(string notice){
        if(active&&!clock&&!history)send(JsonSerializer.Serialize(new{type="notice",notice}));
        if(notice.Contains("TV")||notice.Contains("음량")||notice.Contains("검색"))room?.Notice(notice);
    }
    public void Leave(){clock=false;Activate(false);if(map!=null){mapped=!startInControls;sensors?.OverviewHidden();}}
    public void Dispose(){if(disposed)return;room?.Close();Activate(false);disposed=true;lifetime.Cancel();lifetime.Dispose();endpoint?.Dispose();map?.Dispose();vacuum.Dispose();sensors?.Dispose();}
}
