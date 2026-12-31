using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace XeneonDashboard;

enum HomePage { Overview,History,Curtains,Vacuum,GoogleRoutines,GoogleDevices }

// The signed-in browser owns both sessions. No cookie access, debugger connection
// or password prompt inside the dashboard. Claim ONLY the window we just created.
sealed class HomeSurface(Form owner,Uri origin,Action changed,bool console,string? vacuumDevice,string? googleHomeId) : IDisposable
{
    static readonly string Browser=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        "Google","Chrome","Application","chrome.exe");
    readonly string mark="XeneonSensors-"+Guid.NewGuid().ToString("N");
    nint window;
    bool wanted,opening,disposed,fullFrame;
    string server="checking";
    HomePage page;
    public bool Expanded=>page!=HomePage.Overview;
    bool curtains=>page==HomePage.Curtains;
    Rectangle? clipped;
    Panel? viewport;
    nint originalStyle;
    bool dockFailed;
    bool Docked=>viewport is {IsDisposed:false,IsHandleCreated:true}&&GetParent(window)==viewport.Handle;
    public bool Curtains=>curtains;
    public bool FullFrame=>fullFrame;
    public bool GoogleView=>page is HomePage.GoogleRoutines or HomePage.GoogleDevices;
    public bool GoogleDevices=>page==HomePage.GoogleDevices;
    public bool GoogleRoutines=>page==HomePage.GoogleRoutines;
    public VacuumControls Robot {get;}=new(changed);
    public VacuumPhone Phone {get;}=new();
    public bool Vacuum=>page==HomePage.Vacuum||GoogleView;
    // An optional local household identifier, never a URL, command or credential.
    public bool HasGoogleHome {get;}=googleHomeId is {Length:66}&&googleHomeId.StartsWith("1-",StringComparison.Ordinal)
        &&googleHomeId.AsSpan(2).IndexOfAnyExcept("0123456789abcdef")<0;
    // Chrome already owns the HA session. Only accept an HA registry ID, never a URL from a profile.
    readonly string vacuumPath=vacuumDevice is {Length:32}&&vacuumDevice.All(char.IsAsciiHexDigit)
        ?"/config/devices/device/"+vacuumDevice:"/config/integrations/integration/ecovacs";
    Uri Target=>GoogleView
        ?new Uri($"https://home.google.com/home/{googleHomeId}/{(GoogleDevices?"devices":"automations")}")
        :new Uri(origin,Vacuum?vacuumPath:curtains?"/home-sensors/curtains":console&&!Expanded?"/home-sensors/console":"/home-sensors/ten");
    // Skydive can see the primary monitor only. These are ordinary user-facing
    // pages, separate from the owned sensor panel and its lifecycle.
    public bool OpenOnPrimary(string page){
        if(page=="google-routines"&&HasGoogleHome)return OpenOnPrimaryUrl(new Uri("https://home.google.com/home/"+googleHomeId+"/automations"));
        if(server!="online")return false;
        var path=page switch{
            "house"=>"/home-sensors/ten",
            "history"=>"/home-sensors/ten",
            "curtains"=>"/home-sensors/curtains",
            "television"=>"/geuttun-tv/edge",
            "tuya"=>"/config/integrations/dashboard/add?domain=tuya",
            "covers"=>"/config/integrations/integration/tuya",
            "ecovacs"=>"/config/integrations/dashboard/add?domain=ecovacs",
            _=>null
        };
        return path!=null&&OpenOnPrimaryUrl(new Uri(origin,path));
    }
    bool OpenOnPrimaryUrl(Uri url){
        if(!File.Exists(Browser)||Screen.PrimaryScreen is not {} screen)return false;
        var b=screen.WorkingArea;
        int w=Math.Min(b.Width,1580),h=Math.Min(b.Height,960);
        var start=new ProcessStartInfo(Browser){UseShellExecute=false};
        start.ArgumentList.Add("--app="+url.AbsoluteUri);
        start.ArgumentList.Add($"--window-position={b.X+(b.Width-w)/2},{b.Y+(b.Height-h)/2}");
        start.ArgumentList.Add($"--window-size={w},{h}");
        using var p=Process.Start(start);
        return p!=null;
    }
    string? error;
    long launched;
    public string State=>wanted&&!GoogleView&&server!="online"?server:
        opening?"opening":Bound?(!wanted?"hidden":IsWindowVisible(window)?"attached":"window"):error??"closed";
    public void Server(Uri address,string state,bool reload){
        bool replace=address!=origin||server!="online"||reload;
        origin=address;server=state;
        if(disposed||GoogleView)return;
        if(state!="online"||replace)CloseWindow();
        if(wanted&&state=="online"&&replace)Show();
    }
    public bool CompactApplied=>Bound&&clipped is {} area&&MatchesClip(area);
    public object? PanelBounds {
        get {
            if(!Bound||!wanted||!GetWindowRect(window,out var r))return null;
            var b=Surface();
            var visible=clipped is {} area&&MatchesClip(area)
                ?new Rectangle(r.Left+area.Left,r.Top+area.Top,area.Width,area.Height)
                :Rectangle.FromLTRB(r.Left,r.Top,r.Right,r.Bottom);
            if(curtains&&CompactApplied)b.Height=CurtainHeight(b);
            var p=owner.PointToClient(visible.Location);
            // A region can be reported as a solid rectangle by a window capture.
            // Check who actually owns the header, content and lower touch targets.
            var host=owner.RectangleToScreen(owner.ClientRectangle);
            bool HostAt(int x,int y)=>DisplayLayer.ReceivesInput(owner.Handle,host.X+x,host.Y+y)&&
                !DisplayLayer.Within(window,host.X+x,host.Y+y);
            bool PanelAt(int x)=>DisplayLayer.Within(window,visible.Left+x,visible.Top+visible.Height/2);
            return new {p.X,p.Y,visible.Width,visible.Height,aligned=visible==b,
                chromeInset=clipped?.Top,renderTop=ContentInsets()?.Top,docked=Docked,
                header=HostAt(155,55)&&HostAt(795,55)&&HostAt(920,55)&&HostAt(2020,55)&&HostAt(Phone.Visible?1950:2440,55),
                vacuumBar=GoogleRoutines?(bool?)(HostAt(435,165)&&HostAt(1020,165)&&HostAt(1580,165)):null,
                content=PanelAt(visible.Width/4)&&PanelAt(3*visible.Width/4),
                bottom=DisplayLayer.Within(window,visible.Right-60,visible.Bottom-52),
                footer=curtains&&CompactApplied?(bool?)(HostAt(720,612)&&HostAt(1930,612)):null};
        }
    }
    bool Bound=>window!=0&&owner.IsHandleCreated&&GetProp(window,mark)==owner.Handle;
    Rectangle Surface(){
        var b=owner.RectangleToScreen(owner.ClientRectangle);
        int X(double f)=>b.Left+(int)Math.Round(b.Height*f/100);
        int Y(double f)=>b.Top+(int)Math.Round(b.Height*f/100);
        int right=b.Right-(int)Math.Round(b.Height*.034)-(Phone.Visible?454:0);
        return Rectangle.FromLTRB(X(16),Y(GoogleRoutines?34:16),Expanded?right:X(132),Y(97));
    }
    // Only our signed-in panel has known insets. Login, errors and the history
    // editor retain the normal browser frame. The user can also reveal it directly.
    bool Compact(Rectangle b){
        if(fullFrame||!console||Expanded&&!curtains||owner.DeviceDpi!=96)return false;
        if(curtains?b.Width is <2400 or >2440:b.Width is <815 or >851)return false;
        var title=new StringBuilder(256);
        return GetWindowText(window,title,title.Capacity)>0&&
               title.ToString().StartsWith("우리 집 센서",StringComparison.Ordinal)&&title.ToString().Contains("Home Assistant");
    }
    bool MatchesClip(Rectangle area)=>Docked&&viewport!.Visible&&viewport.ClientSize==area.Size;
    // Keep HA's 1px outer border and 8px grid gap outside the two dark cards.
    static int CurtainHeight(Rectangle b)=>(b.Width-8)/6-2;
    public void ToggleFrame(){
        if(!curtains||opening||!Bound)return;
        fullFrame=!fullFrame;
        Fit();
    }
    void RestoreFrame(){
        if(viewport!=null){
            if(Bound&&Docked){
                ShowWindowAsync(window,0);
                SetParent(window,0);
                SetWindowLongPtr(window,-16,originalStyle);
                SetWindowLongPtr(window,-8,owner.Handle);
                SetWindowPos(window,0,0,0,0,0,0x1|0x2|0x10|0x20|0x200|0x4000);
            }
            viewport.Dispose();
            viewport=null;
        }
        clipped=null;
    }
    // A top-level Chrome app can repaint outside a custom region. Use a real
    // parent with the exact card bounds, so its title bar can never cover the
    // dashboard's header. Only the tagged window created by Open is eligible.
    bool PlaceInside(Rectangle bounds,Rectangle area,Size fullSize){
        if(dockFailed||!Bound)return false;
        if(viewport==null){
            if(!AreDpiAwarenessContextsEqual(GetWindowDpiAwarenessContext(window),GetWindowDpiAwarenessContext(owner.Handle))){
                dockFailed=true;return false;
            }
            viewport=new Panel{Visible=false,TabStop=false,BackColor=Color.FromArgb(13,25,38)};
            owner.Controls.Add(viewport);
            var parent=viewport.Handle;
            originalStyle=GetWindowLongPtr(window,-16);
            const long popup=0x80000000L,child=0x40000000L;
            if(originalStyle==0||(originalStyle.ToInt64()&child)!=0){
                dockFailed=true;RestoreFrame();return false;
            }
            SetWindowLongPtr(window,-8,0);
            SetWindowLongPtr(window,-16,(nint)((originalStyle.ToInt64()&~popup)|child));
            SetParent(window,parent);
            if(!Docked){
                SetWindowLongPtr(window,-16,originalStyle);
                SetWindowLongPtr(window,-8,owner.Handle);
                dockFailed=true;RestoreFrame();return false;
            }
        }
        var place=new Rectangle(owner.PointToClient(bounds.Location),area.Size);
        if(viewport.Bounds!=place){
            viewport.Bounds=place;
            using var path=new System.Drawing.Drawing2D.GraphicsPath();
            void Card(int left,int end){
                const int size=40;
                int right=end-size,bottom=place.Height-size;
                path.StartFigure();
                path.AddArc(left,0,size,size,180,90);path.AddArc(right,0,size,size,270,90);
                path.AddArc(right,bottom,size,size,0,90);path.AddArc(left,bottom,size,size,90,90);
                path.CloseFigure();
            }
            if(curtains){
                Card(0,place.Width/2-7);
                Card((place.Width+1)/2+7,place.Width);
            }else Card(0,place.Width);
            viewport.Region=new Region(path);
        }
        if(!viewport.Visible){viewport.BringToFront();viewport.Show();}
        var expected=new Rectangle(bounds.Left-area.Left,bounds.Top-area.Top,fullSize.Width,fullSize.Height);
        if(clipped==area&&GetWindowRect(window,out var r)&&Rectangle.FromLTRB(r.Left,r.Top,r.Right,r.Bottom)==expected&&IsWindowVisible(window))return true;
        if(!SetWindowPos(window,0,-area.Left,-area.Top,fullSize.Width,fullSize.Height,0x10|0x20|0x40|0x200|0x4000))return false;
        clipped=area;
        return true;
    }
    // Chromium app windows can gain or lose a notification strip without a
    // DPI change. Measure only the visible renderer owned by this panel.
    Padding? ContentInsets(){
        if(!Bound||!GetWindowRect(window,out var outer))return null;
        Padding? result=null;
        EnumChildWindows(window,(h,_)=>{
            var cls=new StringBuilder(96);
            if(!IsWindowVisible(h)||GetClassName(h,cls,cls.Capacity)==0||
               cls.ToString()!="Chrome_RenderWidgetHostHWND"||!GetWindowRect(h,out var inner))return true;
            int offset=inner.Top-outer.Top;
            if(offset is <20 or >180||inner.Right-inner.Left<outer.Right-outer.Left-40||
               inner.Bottom-inner.Top<350)return true;
            var insets=new Padding(inner.Left-outer.Left,offset,outer.Right-inner.Right,outer.Bottom-inner.Bottom);
            if(insets.Left is <0 or >20||insets.Right is <0 or >20||insets.Bottom is <0 or >20)return true;
            result=insets;
            return false;
        },0);
        return result;
    }
    public void Fit()
    {
        if(owner.IsHandleCreated)Phone.Check(owner.Handle);
        if(!Bound){RestoreFrame();return;}
        if(!wanted||!owner.Visible||owner.WindowState!=FormWindowState.Normal)return;
        var b=Surface();
        if(!Compact(b)){
            RestoreFrame();
            Position(b);
            return;
        }
        // Measure all four frame edges again after docking. The child frame can
        // be several pixels wider than the app frame. Both HA toolbars are 56px.
        var insets=ContentInsets()??new Padding(11,31,11,11);
        int side=curtains?6:3,rail=curtains?256:0;
        int top=insets.Top+56+(curtains?3:2);
        var area=new Rectangle(insets.Left+rail+side,top,b.Width,curtains?CurtainHeight(b):b.Height);
        // A few extra pixels leave room for the card border and subpixel rounding
        // without requesting a scrollbar or moving any of the nine touch targets.
        if(PlaceInside(b,area,new Size(area.Right+insets.Right+side,area.Top+b.Height+insets.Bottom+8)))return;
        // An unmasked window must never overlap a navigation target.
        RestoreFrame();
        Position(b);
    }
    bool Position(Rectangle b){
        if(GetWindowRect(window,out var r)&&Rectangle.FromLTRB(r.Left,r.Top,r.Right,r.Bottom)==b&&IsWindowVisible(window))return true;
        return SetWindowPos(window,0,b.X,b.Y,b.Width,b.Height,0x10|0x40|0x200|0x4000);
    }
    public void Show(){
        if(disposed)return;
        wanted=true;
        if(!GoogleView&&server!="online")return;
        if(Bound){ShowWindowAsync(window,4);Fit();BindRobot();return;}
        if(!opening)Open();
    }
    void BindRobot(){
        if(!GoogleRoutines||!wanted||!Bound)return;
        var h=window;
        var parent=owner.Handle;
        Robot.Attach(h,Target.AbsoluteUri,()=>GetProp(h,mark)==parent&&GetWindow(h,4)==parent&&IsWindowVisible(h));
    }
    public void Hide(){
        Phone.Restore();
        Robot.Detach();
        wanted=false;
        viewport?.Hide();
        if(Bound)ShowWindowAsync(window,0);
    }
    public void OverviewHidden(){
        Hide();
        if(page==HomePage.Overview)return;
        page=HomePage.Overview;
        fullFrame=false;
        CloseWindow();
    }
    public void Retry(){
        if(opening||disposed||Environment.TickCount64-launched<3000)return;
        CloseWindow();
        Show();
    }
    public void Navigate(HomePage next){
        if(opening||disposed||page==next)return;
        if(!HasGoogleHome&&next is HomePage.GoogleRoutines or HomePage.GoogleDevices)return;
        // Overview and sensor history can share a document on a non-console setup.
        bool navigate=console||curtains||Vacuum||next is not (HomePage.Overview or HomePage.History);
        page=next;
        fullFrame=false;
        if(navigate){CloseWindow();Show();}
        else Fit();
    }
    void CloseWindow(){
        Phone.Restore();
        Robot.Detach();
        RestoreFrame();
        if(Bound){
            RemoveProp(window,mark);
            SetWindowLongPtr(window,-8,0);
            PostMessage(window,0x0010,0,0);
        }
        window=0;
    }
    bool Match(nint handle,string tag){
        var text=new StringBuilder(512);
        if(!IsWindowVisible(handle)||GetClassName(handle,text,text.Capacity)==0||text.ToString()!="Chrome_WidgetWin_1")return false;
        if(GetWindowText(handle,text,text.Capacity)==0||!text.ToString().StartsWith(tag,StringComparison.Ordinal))return false;
        if(GetWindow(handle,4)!=0||GetWindowThreadProcessId(handle,out int id)==0)return false;
        try{
            using var process=Process.GetProcessById(id);
            return string.Equals(process.MainModule?.FileName,Browser,StringComparison.OrdinalIgnoreCase);
        }catch(Exception e)when(e is InvalidOperationException or ArgumentException or System.ComponentModel.Win32Exception){return false;}
    }
    async void Open(){
        if(!File.Exists(Browser)){error="browser";return;}
        opening=true;error=null;launched=Environment.TickCount64;
        var target=Target;
        var tag="EdgeHome-"+Guid.NewGuid().ToString("N");
        var file=Path.Combine(Path.GetTempPath(),tag+".html");
        try{
            // A random local title distinguishes this app window even when other
            // Chrome windows already show the exact same Home Assistant dashboard.
            File.WriteAllText(file,$"""
                <!doctype html><html lang="ko"><meta charset="utf-8"><title>{tag}</title>
                <meta name="referrer" content="no-referrer">
                <meta http-equiv="refresh" content="2;url={target.AbsoluteUri}">
                <body style="background:#101c26;color:#a5ebda;display:grid;place-content:center;height:90vh;font:600 24px Malgun Gothic">{(GoogleView?"Google Home을 열고 있어요.":"우리 집 센서를 연결하고 있어요.")}</body>
                """);
            var box=Surface();
            var launch=new ProcessStartInfo(Browser){UseShellExecute=false};
            launch.ArgumentList.Add("--app="+new Uri(file).AbsoluteUri);
            launch.ArgumentList.Add($"--window-size={box.Width},{box.Height}");
            launch.ArgumentList.Add($"--window-position={box.Left},{box.Top}");
            using var process=Process.Start(launch);
            for(int n=0;n<120;n++){
                await Task.Delay(80);
                if(disposed||owner.IsDisposed)return;
                nint found=0;
                EnumWindows((h,_)=>{if(!Match(h,tag))return true;found=h;return false;},0);
                if(found==0)continue;
                if(!SetProp(found,mark,owner.Handle)){error="window";return;}
                window=found;
                dockFailed=false;
                clipped=null;
                SetWindowLongPtr(window,-8,owner.Handle);
                if(!GoogleView&&(server!="online"||Target!=target)){CloseWindow();return;}
                if(!wanted)Hide();else {Fit();BindRobot();}
                return;
            }
            error="window";
        }catch(Exception e)when(e is System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException or InvalidOperationException){
            error="browser";
        }finally{
            opening=false;
            if(!disposed&&!owner.IsDisposed)changed();
            await Task.Delay(2500);
            try{File.Delete(file);}catch(Exception e)when(e is IOException or UnauthorizedAccessException){}
        }
    }
    public void Dispose(){disposed=true;wanted=false;CloseWindow();}
    delegate bool Visit(nint h,nint p);
    [StructLayout(LayoutKind.Sequential)] struct Rect {public int Left,Top,Right,Bottom;}
    [DllImport("user32")] static extern bool EnumWindows(Visit visit,nint p);
    [DllImport("user32")] static extern bool EnumChildWindows(nint parent,Visit visit,nint p);
    [DllImport("user32")] static extern nint GetWindow(nint h,int cmd);
    [DllImport("user32")] static extern bool GetWindowRect(nint h,out Rect rect);
    [DllImport("user32")] static extern nint SetParent(nint child,nint parent);
    [DllImport("user32")] static extern nint GetParent(nint window);
    [DllImport("user32")] static extern nint GetWindowLongPtr(nint window,int index);
    [DllImport("user32")] static extern nint GetWindowDpiAwarenessContext(nint window);
    [DllImport("user32")] static extern bool AreDpiAwarenessContextsEqual(nint first,nint second);
    [DllImport("user32")] static extern bool IsWindowVisible(nint h);
    [DllImport("user32")] static extern bool ShowWindowAsync(nint h,int cmd);
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(nint h,out int pid);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern int GetClassName(nint h,StringBuilder text,int count);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern int GetWindowText(nint h,StringBuilder text,int count);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern bool SetProp(nint h,string name,nint value);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern nint GetProp(nint h,string name);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern nint RemoveProp(nint h,string name);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern nint SetWindowLongPtr(nint h,int index,nint value);
    [DllImport("user32")] static extern bool SetWindowPos(nint h,nint after,int x,int y,int w,int height,uint flags);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern bool PostMessage(nint h,uint msg,nint w,nint l);
}
