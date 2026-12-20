using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace XeneonDashboard;

// A user-opened ECOVACS HOME window can sit alongside the Google controls.
// Never capture the screen, send clicks to the phone, or move Phone Link itself.
sealed class VacuumPhone
{
    const string Host="YourPhoneAppProxyHost";
    const uint Place=0x4000|0x0200|0x0010; // asynchronous, preserve ownership and focus
    nint handle;
    int pid;
    Rectangle original,placed,slot;
    bool placing;
    int obscured;
    public bool Visible=>handle!=0;
    public string? Hint {get;private set;}
    Point Center=>new(placed.Left+placed.Width/2,placed.Top+placed.Height/2);
    public bool ReceivesTouch=>Visible&&!placing&&DisplayLayer.Within(handle,Center.X,Center.Y);

    static bool App(nint h,int id){
        if(h==0||GetWindowThreadProcessId(h,out var actual)==0||actual!=id||!IsWindowVisible(h))return false;
        var title=new StringBuilder(100);
        return GetWindowText(h,title,title.Capacity)>0&&title.ToString()=="ECOVACS HOME";
    }
    static bool Installed(Process process){
        var path=process.MainModule?.FileName;
        if(path==null||Path.GetFileName(path)!=Host+".exe")return false;
        var folder=Directory.GetParent(path);
        return folder?.Parent?.FullName==Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"WindowsApps")
            &&folder.Name.StartsWith("Microsoft.YourPhone_",StringComparison.OrdinalIgnoreCase)
            &&folder.Name.EndsWith("__8wekyb3d8bbwe",StringComparison.OrdinalIgnoreCase);
    }
    static Rectangle Bounds(nint h)=>GetWindowRect(h,out var r)
        ?Rectangle.FromLTRB(r.Left,r.Top,r.Right,r.Bottom):Rectangle.Empty;
    static bool Move(nint h,Rectangle bounds)=>SetWindowPos(h,0,bounds.X,bounds.Y,bounds.Width,bounds.Height,Place);

    public async Task Toggle(Rectangle screen){
        if(placing)return;
        if(Visible){Restore();return;}
        Hint=null;
        (nint h,int id)? found=null;
        foreach(var app in Process.GetProcessesByName(Host)){
            using(app)try{
                if(!App(app.MainWindowHandle,app.Id)||!Installed(app))continue;
                if(found!=null){Hint="multiple";return;}
                found=(app.MainWindowHandle,app.Id);
            }catch(Exception e)when(e is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException){}
        }
        if(found is not {} target){
            Hint="open";
            try{using var launch=Process.Start(new ProcessStartInfo("ms-phone:"){UseShellExecute=true});}
            catch(Exception e)when(e is InvalidOperationException or System.ComponentModel.Win32Exception){Hint="unavailable";}
            return;
        }
        if(IsZoomed(target.h)||IsIconic(target.h)){Hint="restore";return;}
        original=Bounds(target.h);
        if(original.IsEmpty||!App(target.h,target.id)){Hint="restore";return;}
        int height=screen.Height-16,width=Math.Min(420,(int)Math.Round(height*(double)original.Width/original.Height));
        slot=new Rectangle(screen.Right-454,screen.Top,454,screen.Height);
        var destination=new Rectangle(slot.X+(slot.Width-width)/2,slot.Top+8,width,height);
        if(!Move(target.h,destination)){Hint="restore";return;}
        handle=target.h;pid=target.id;placing=true;obscured=0;
        SetForegroundWindow(handle);
        try{
            await Task.Delay(400);
            if(handle!=target.h||!App(handle,pid)){Restore();return;}
            placed=Bounds(handle);
            if(!slot.Contains(placed)||placed.Height<400){
                Restore();Hint="size";return;
            }
        }finally{placing=false;}
    }
    public void Check(nint dashboard){
        if(!Visible||placing)return;
        // Leave any new placement chosen by the owner alone.
        if(!App(handle,pid)||IsIconic(handle)||Bounds(handle)!=placed){handle=0;Hint=null;return;}
        if(ReceivesTouch){obscured=0;Hint=null;return;}
        // Reorder only when our own full-screen dashboard obscures the app.
        // Never claim always-on-top or raise it over an unrelated window.
        if(!DisplayLayer.ReceivesInput(dashboard,Center.X,Center.Y)||++obscured>3){Hint="covered";return;}
        var above=GetWindow(dashboard,3); // GW_HWNDPREV
        if(above!=handle)SetWindowPos(handle,above,0,0,0,0,Place|0x1|0x2);
    }
    public void Restore(){
        if(handle!=0&&App(handle,pid)&&!IsIconic(handle)&&(placing||Bounds(handle)==placed))
            Move(handle,original);
        handle=0;Hint=null;
    }

    [StructLayout(LayoutKind.Sequential)] struct Rect {public int Left,Top,Right,Bottom;}
    [DllImport("user32")] static extern bool GetWindowRect(nint window,out Rect rect);
    [DllImport("user32")] static extern bool IsIconic(nint window);
    [DllImport("user32")] static extern bool SetForegroundWindow(nint window);
    [DllImport("user32")] static extern nint GetWindow(nint window,uint cmd);
    [DllImport("user32")] static extern bool IsZoomed(nint window);
    [DllImport("user32")] static extern bool IsWindowVisible(nint window);
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(nint window,out int pid);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern int GetWindowText(nint window,StringBuilder title,int capacity);
    [DllImport("user32")] static extern bool SetWindowPos(nint window,nint after,int x,int y,int w,int h,uint flags);
}
