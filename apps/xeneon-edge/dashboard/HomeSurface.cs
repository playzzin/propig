using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace XeneonDashboard;

// The signed-in browser owns the HA session. No cookie access, debugger connection
// or password prompt inside the dashboard. Claim ONLY the window we just created.
sealed class HomeSurface(Form owner,Uri origin,Action changed,bool console) : IDisposable
{
    static readonly string Browser=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        "Google","Chrome","Application","chrome.exe");
    readonly string mark="XeneonSensors-"+Guid.NewGuid().ToString("N");
    nint window;
    bool wanted,opening,disposed,history,curtains;
    Rectangle? clipped;
    Uri Target=>new(origin,curtains?"/home-sensors/curtains":console&&!history?"/home-sensors/console":"/home-sensors/ten");
    // Skydive can see the primary monitor only. These are ordinary user-facing
    // pages, separate from the owned sensor panel and its lifecycle.
    public bool OpenOnPrimary(string page){
        var path=page switch{
            "house"=>"/home-sensors/ten",
            "television"=>"/geuttun-tv/edge",
            "tuya"=>"/config/integrations/dashboard/add?domain=tuya",
            "covers"=>"/config/integrations/integration/tuya",
            _=>null
        };
        if(path==null||!File.Exists(Browser)||Screen.PrimaryScreen is not {} screen)return false;
        var b=screen.WorkingArea;
        int w=Math.Min(b.Width,1580),h=Math.Min(b.Height,960);
        var start=new ProcessStartInfo(Browser){UseShellExecute=false};
        start.ArgumentList.Add("--app="+new Uri(origin,path).AbsoluteUri);
        start.ArgumentList.Add($"--window-position={b.X+(b.Width-w)/2},{b.Y+(b.Height-h)/2}");
        start.ArgumentList.Add($"--window-size={w},{h}");
        using var p=Process.Start(start);
        return p!=null;
    }
    string? error;
    long launched;
    public string State=>opening?"opening":Bound?(!wanted?"hidden":"attached"):error??"closed";
    public bool CompactApplied=>Bound&&clipped.HasValue;
    bool Bound=>window!=0&&owner.IsHandleCreated&&GetProp(window,mark)==owner.Handle;
    Rectangle Surface(){
        var b=owner.RectangleToScreen(owner.ClientRectangle);
        int X(double f)=>b.Left+(int)Math.Round(b.Height*f/100);
        int Y(double f)=>b.Top+(int)Math.Round(b.Height*f/100);
        return Rectangle.FromLTRB(X(16),Y(16),history?b.Right-(int)Math.Round(b.Height*.034):X(132),Y(97));
    }
    // Restrict the inset to our own dedicated, signed-in compact panel at native scale.
    // The detailed dashboard, login, error and any other windows keep their chrome.
    bool Compact(Rectangle b){
        if(!console||history||owner.DeviceDpi!=96||b.Width is <815 or >851)return false;
        var title=new StringBuilder(256);
        return GetWindowText(window,title,title.Capacity)>0&&
               title.ToString().StartsWith("우리 집 센서",StringComparison.Ordinal)&&title.ToString().Contains("Home Assistant");
    }
    void RestoreFrame(){
        if(clipped.HasValue&&Bound)SetWindowRgn(window,0,true);
        clipped=null;
    }
    public void Fit()
    {
        if(!wanted||!Bound||!owner.Visible||owner.WindowState!=FormWindowState.Normal)return;
        var b=Surface();
        if(Compact(b)){
            var area=new Rectangle(8,87,b.Width,b.Height);
            b=new Rectangle(b.Left-area.X,b.Top-area.Y,b.Width+16,b.Height+area.Y+8);
            if(clipped!=area){
                var region=CreateRoundRectRgn(area.Left,area.Top,area.Right+1,area.Bottom+1,40,40);
                if(region!=0){
                    if(SetWindowRgn(window,region,true)!=0)clipped=area;
                    else DeleteObject(region);
                }
            }
        }else RestoreFrame();
        if(GetWindowRect(window,out var r)&&Rectangle.FromLTRB(r.Left,r.Top,r.Right,r.Bottom)==b&&IsWindowVisible(window))return;
        SetWindowPos(window,0,b.X,b.Y,b.Width,b.Height,0x10|0x40|0x200|0x4000);
    }
    public void Show(){
        if(disposed)return;
        wanted=true;
        if(Bound){ShowWindowAsync(window,4);Fit();return;}
        if(!opening)Open();
    }
    public void Hide(){
        wanted=false;
        if(Bound)ShowWindowAsync(window,0);
    }
    public void Retry(){
        if(opening||disposed||Environment.TickCount64-launched<3000)return;
        CloseWindow();
        Show();
    }
    public bool SetHistory(bool enabled,bool showCurtains=false){
        if(opening||disposed)return false;
        bool navigate=console||curtains||showCurtains;
        history=enabled;
        curtains=enabled&&showCurtains;
        if(navigate){CloseWindow();Show();}
        else Fit();
        return true;
    }
    void CloseWindow(){
        if(Bound){
            RestoreFrame();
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
        var tag="EdgeHome-"+Guid.NewGuid().ToString("N");
        var file=Path.Combine(Path.GetTempPath(),tag+".html");
        try{
            // A random local title distinguishes this app window even when other
            // Chrome windows already show the exact same Home Assistant dashboard.
            File.WriteAllText(file,$"""
                <!doctype html><html lang="ko"><meta charset="utf-8"><title>{tag}</title>
                <meta name="referrer" content="no-referrer">
                <meta http-equiv="refresh" content="2;url={Target.AbsoluteUri}">
                <body style="background:#101c26;color:#a5ebda;display:grid;place-content:center;height:90vh;font:600 24px Malgun Gothic">우리 집 센서를 연결하고 있어요.</body>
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
                clipped=null;
                SetWindowLongPtr(window,-8,owner.Handle);
                if(!wanted)Hide();else Fit();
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
    [DllImport("user32")] static extern nint GetWindow(nint h,int cmd);
    [DllImport("user32")] static extern bool GetWindowRect(nint h,out Rect rect);
    [DllImport("user32")] static extern int SetWindowRgn(nint h,nint region,bool redraw);
    [DllImport("gdi32")] static extern nint CreateRoundRectRgn(int left,int top,int right,int bottom,int width,int height);
    [DllImport("gdi32")] static extern bool DeleteObject(nint handle);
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
