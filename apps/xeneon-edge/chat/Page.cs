using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Windows.Devices.Display.Core;

namespace EdgeChat;

record HostState(string? status, string? monitor, int page, int X, int Y, int Width, int Height,
    bool fullScreen, DateTimeOffset updated)
{
    public bool Active(DateTimeOffset now, Rectangle monitorBounds)
    {
        var lag = (now - updated).TotalSeconds;
        return status == "running" && monitor == "XENEON EDGE" && fullScreen && page == 2 &&
               lag is >= -1 and <= 5 && monitorBounds == new Rectangle(X, Y, Width, Height);
    }
}

sealed class Page
{
    static readonly string Folder = Path.Combine(Program.Local, "XeneonPage56", "Dashboard");
    static readonly string Host = Path.Combine(Folder, "Run", "XeneonDashboard.exe");
    static readonly string State = Path.Combine(Folder, "dashboard-state.json");
    [DllImport("user32.dll")] static extern bool IsIconic(nint hwnd);
    [DllImport("user32.dll")] internal static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")] static extern nint WindowFromPoint(Point point);
    [DllImport("user32.dll")] static extern nint GetAncestor(nint hwnd,uint flags);
    [DllImport("user32.dll")] static extern bool SetWindowPos(nint hwnd,nint after,int x,int y,int w,int h,uint flags);
    [DllImport("user32.dll")] static extern int GetWindowLongW(nint hwnd, int index);
    public static bool IsTopmost(nint hwnd)=>(GetWindowLongW(hwnd,-20) & 8)!=0;
    static nint At(Point point)=>GetAncestor(WindowFromPoint(point),2);
    public static bool InFront(nint window,Rectangle work)=>
        At(new Point(work.Left+45,work.Top+35))==window && At(new Point(work.Right-45,work.Bottom-35))==window;
    public static bool RaiseBoard(nint window)=>SetWindowPos(window,-1,0,0,0,0,0x0013|0x0200);
    nint hostWindow;
    public void CheckBoard(nint window)
    {
        // Restore only our board, never the host, and never fight an unrelated foreground window.
        if(hostWindow==0 || !IsWindowVisible(window) || !HostPresent || Edge.IsEmpty || Suppressed)return;
        var work=Work;
        var top=At(new Point(work.Left+45,work.Top+35));
        if(top==hostWindow || (top==window && !IsTopmost(window)))RaiseBoard(window);
    }
    [DllImport("user32.dll")] static extern bool GetWindowRect(nint hwnd, out WinRect r);
    [StructLayout(LayoutKind.Sequential)] struct WinRect {public int Left,Top,Right,Bottom;}
    public Rectangle Edge { get; private set; }
    public int Current { get; private set; }
    public bool HostPresent { get; private set; }
    public bool Suppressed { get; set; }
    public Rectangle Work => Content(Edge);
    public static Rectangle Content(Rectangle edge)
    {
        // The dashboard owns its 12.6vh navigation rail, including the page selector.
        int rail = (int)Math.Ceiling(edge.Height * .126) + 1;
        return new Rectangle(edge.Left + rail, edge.Top, edge.Width - rail, edge.Height);
    }

    public void Locate()
    {
        Edge = Rectangle.Empty;
        try {
            using var manager = DisplayManager.Create(DisplayManagerOptions.None);
            var state = manager.TryReadCurrentStateForAllTargets().State;
            if(state == null) return;
            var paths = manager.GetCurrentTargets()
                .Where(x=> x.IsConnected && x.TryGetMonitor()?.DisplayName == "XENEON EDGE")
                .Select(t=>state.GetPathForTarget(t)).Where(p=>p?.View?.Paths.Count == 1).ToList();
            if(paths.Count != 1 || paths[0].SourceResolution is not {} size ||
               size.Width != 2560 || size.Height != 720) return;
            var matches = Screen.AllScreens.Where(s=>s.Bounds.Width==size.Width && s.Bounds.Height==size.Height).ToArray();
            if(matches.Length == 1 && !matches[0].Primary) Edge = matches[0].Bounds;
        } catch { /* No guessed coordinates or primary screen fallback. */ }
    }

    bool HostVisible(Rectangle bounds)
    {
        var owners = Process.GetProcessesByName("XeneonDashboard");
        try {
            if(owners.Length!=1 || !string.Equals(owners[0].MainModule?.FileName, Host, StringComparison.OrdinalIgnoreCase)) return false;
            var hwnd=owners[0].MainWindowHandle;
            hostWindow=hwnd;
            return hwnd!=0 && !IsIconic(hwnd) && IsWindowVisible(hwnd) && GetWindowRect(hwnd,out var r) &&
                Rectangle.FromLTRB(r.Left,r.Top,r.Right,r.Bottom)==bounds;
        } catch { return false; }
        finally { foreach(var p in owners)p.Dispose(); }
    }

    DateTime stamp;
    HostState? last;
    long probe;
    public bool ShouldShow()
    {
        try {
            var modified=File.GetLastWriteTimeUtc(State);
            if(stamp!=modified || last==null){
                using var file = new FileStream(State,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
                if(file.Length>1024*1024)return false;
                if(file.Length==0)throw new IOException();
                last=JsonSerializer.Deserialize<HostState>(file);
                stamp=modified;
                Current=last?.page??0;
                if(Current!=2) Suppressed=false;
                probe=0;
            }
            if(Edge.IsEmpty) return false;
            if(Environment.TickCount64>=probe){
                HostPresent=HostVisible(Edge);
                probe=Environment.TickCount64+850;
            }
            return !Suppressed && HostPresent && last?.Active(DateTimeOffset.Now,Edge)==true;
        } catch(Exception e) when(e is IOException or JsonException or UnauthorizedAccessException) {
            // Concurrent WriteAllText rewrites the whole file. Retain only a very recent sample.
            return !Suppressed && HostPresent && last?.Active(DateTimeOffset.Now,Edge)==true &&
                   (DateTimeOffset.Now-last.updated).TotalMilliseconds<2200;
        }
    }
}
