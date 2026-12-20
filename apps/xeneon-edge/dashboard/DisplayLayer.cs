using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace XeneonDashboard;

// The dashboard can be at the correct coordinates while iCUE owns every touch.
// The left navigation rail belongs to the host even when Edge Chat covers page 6.
static class DisplayLayer
{
    [DllImport("user32.dll")] static extern nint WindowFromPoint(Point point);
    [DllImport("user32.dll")] static extern bool IsChild(nint parent,nint child);
    [DllImport("user32.dll")] static extern nint GetAncestor(nint window, uint flags);
    [DllImport("user32.dll")] static extern bool GetWindowRect(nint window, out Rect rect);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(nint window, out int pid);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetClassName(nint window, StringBuilder text, int size);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetWindowText(nint window, StringBuilder text, int size);
    [DllImport("user32.dll")] static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
    [StructLayout(LayoutKind.Sequential)] struct Rect { public int Left, Top, Right, Bottom; }

    static nint At(int x, int y) => GetAncestor(WindowFromPoint(new Point(x, y)), 2); // GA_ROOT
    public static bool ReceivesInput(nint window,int x,int y)=>window!=0&&At(x,y)==window;
    public static bool Within(nint parent,int x,int y){
        nint target=WindowFromPoint(new Point(x,y));
        return parent!=0&&(parent==target||IsChild(parent,target));
    }

    static bool IsWidget(nint window)
    {
        var text = new StringBuilder(128);
        if (GetClassName(window, text, text.Capacity) == 0 ||
            !Regex.IsMatch(text.ToString(), @"^Qt[0-9]+QWindowToolSaveBits$")) return false;
        if (GetWindowText(window, text, text.Capacity) == 0 || text.ToString() != "iCUE") return false;
        if (GetWindowThreadProcessId(window, out int pid) == 0) return false;
        try
        {
            using var process = Process.GetProcessById(pid);
            var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                "Corsair", "Corsair iCUE5 Software", "iCUE.exe");
            return string.Equals(process.MainModule?.FileName, path, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception)
        {
            return false; // Exited or inaccessible. Leave it alone.
        }
    }

    public static bool Check(nint dashboard, Rectangle area) => CheckRail(dashboard, area, IsWidget);

    internal static bool CheckRail(nint dashboard, Rectangle area, Func<nint, bool> isWidget)
    {
        if (dashboard == 0 || area.Width != 2560 || area.Height != 720) return false;
        // Centers of buttons 1 and 10, clear of the close button and taskbar.
        int x = area.Left + 44, top = area.Top + 40, bottom = area.Bottom - 108;
        var first = At(x, top);
        var last = At(x, bottom);
        if (first == 0 || first != last) return false;
        if (first == dashboard) return true;
        if (!GetWindowRect(first, out var r) || Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom) != area ||
            !isWidget(first)) return false;

        // Put only the exact full-screen widget behind this window. No focus
        // change, permanent topmost host, or wait for the other UI thread.
        const uint NoSize = 1, NoMove = 2, NoActivate = 0x10, NoOwnerZOrder = 0x200, AsyncWindowPos = 0x4000;
        if (!SetWindowPos(first, dashboard, 0, 0, 0, 0, NoSize | NoMove | NoActivate | NoOwnerZOrder | AsyncWindowPos))
            return false;
        return At(x, top) == dashboard && At(x, bottom) == dashboard;
    }
}
