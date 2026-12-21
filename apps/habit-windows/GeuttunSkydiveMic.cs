using System.ComponentModel;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;

namespace ProPig.Habits;

// The Windows Skydive bar is a custom surface with no accessible microphone
// InvokePattern. Only recognize the idle mic on its own visible input surface.
// Never target a saved screen position, input text or permission dialogs.
internal partial class WindowsLaunchMonitor
{
    [DllImport("user32.dll")] private static extern bool IsWindowEnabled(nint window);
    [DllImport("user32.dll")] private static extern nint WindowFromPoint(Point point);
    [DllImport("user32.dll")] private static extern bool GetPhysicalCursorPos(out Point position);
    [DllImport("user32.dll")] private static extern bool SetPhysicalCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] private static extern uint SendInput(uint count, [In] MicInput[] input, int size);

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseData
    {
        public int X, Y;
        public uint Data, Flags, Time;
        public nuint Extra;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MicInput
    {
        public uint Type;
        public MouseData Mouse;
    }

    // Never follow a failed touch with a click. A fresh, explicit voice request
    // may send one mouse pair only. Keep user motion and partial sends distinct.
    internal static int SingleMicClick(Point target, Func<Point?> read, Func<Point, bool> place,
        Func<bool> same, Func<uint> pair, Action release)
    {
        if (read() is not { } origin || !same() || read() != origin) return 19;
        bool moved = origin != target;
        if (moved && !place(target)) return 20;
        try
        {
            if (read() != target || !same() || read() != target) return 19;
            uint count = pair();
            if (count == 1)
            {
                // Release the existing button only. Never send another down.
                release();
                return 22;
            }
            return count == 2 ? 18 : 21;
        }
        finally
        {
            // Do not take back the cursor if the user moved it.
            if (moved && read() == target) place(origin);
        }
    }

    private static bool TapMic(SkydiveWindow w, MicSite site, Func<bool> current, Action<int>? stage)
    {
        stage?.Invoke(20);
        var last = new LastInputInfo { Size = (uint)Marshal.SizeOf<LastInputInfo>() };
        if (!GetLastInputInfo(ref last) || unchecked((uint)Environment.TickCount - last.Tick) < 300)
            return false;
        int size = Marshal.SizeOf<MicInput>();
        if (size != (IntPtr.Size == 8 ? 40 : 28)) return false;
        bool swapped = GetSystemMetrics(23) != 0;
        MicInput down = new() { Mouse = new() { Flags = swapped ? 8u : 2u } };
        MicInput up = new() { Mouse = new() { Flags = swapped ? 16u : 4u } };
        static Point? Read() => GetPhysicalCursorPos(out var point) ? point : null;
        static bool Place(Point pt) => SetPhysicalCursorPos(pt.X, pt.Y);
        bool Same() => current() && w == ReadSkydive() && IdleSite(w) == site &&
            IdleMicShape(SampleMic(site)) && WindowFromPoint(site.Location) == site.Child &&
            GetSystemMetrics(23) == (swapped ? 1 : 0) &&
            !new[] { 1, 2, 4, 5, 6, 0x10, 0x11, 0x12, 0x5b, 0x5c }.Any(key => GetAsyncKeyState(key) < 0);
        uint Pair()
        {
            var count = SendInput(2, [down, up], size);
            if (count == 2) Thread.Sleep(45);
            return count;
        }
        var result = SingleMicClick(site.Location, Read, Place, Same, Pair, () => SendInput(1, [up], size));
        stage?.Invoke(result);
        return result == 18;
    }

    private static string SkyClass(nint h)
    {
        var type = new StringBuilder(96);
        return GetClassName(h, type, type.Capacity) > 0 ? type.ToString() : "";
    }

    private static bool SingleOverlay(SkydiveWindow w, out Rectangle overlay)
    {
        Rectangle found = default;
        bool clear = EnumWindows((h, _) =>
        {
            if (h == w.Taskbar || h == w.Bar || !IsWindowVisible(h)) return true;
            GetWindowThreadProcessId(h, out var owner);
            if (owner != w.ProcessId) return true;
            if (!found.IsEmpty || SkyClass(h) != "OpenAI.Skydive.Overlay" ||
                !GetWindowRect(h, out var r)) return false;
            found = r.Area;
            return true;
        }, 0);
        overlay = found;
        return clear;
    }

    private readonly record struct MicSite(nint Child, Point Location, int Radius);

    private static MicSite? IdleSite(SkydiveWindow w)
    {
        if (w is not { State: SkydiveState.Open, Bar: not 0, ProcessId: not 0 } ||
            w.Bar != w.Handle || w.Bar == w.Taskbar || !IsWindowEnabled(w.Bar) ||
            !IsWindowVisible(w.Bar) || IsIconic(w.Bar) || SkyClass(w.Bar) != "WinUIDesktopWin32WindowClass" ||
            !GetWindowRect(w.Bar, out var frame) || !SingleOverlay(w, out var panel)) return null;
        GetWindowThreadProcessId(w.Bar, out uint owner);
        if (owner != w.ProcessId || SkydiveOwner(owner) != true) return null;
        double scale = GetDpiForWindow(w.Bar) / 96d;
        if (scale is < 1 or > 3) return null;
        int Dip(int n) => (int)Math.Round(n * scale);
        if (!frame.Area.Contains(panel) || Math.Abs(panel.Width - Dip(285)) > 3 ||
            Math.Abs(panel.Height - Dip(81)) > 3) return null;
        var pt = new Point(panel.Right - Dip(41), panel.Top + panel.Height / 2);
        int radius = Dip(10);
        var hit = WindowFromPoint(pt);
        if (hit == 0 || GetAncestor(hit, 2) != w.Bar || !IsWindowEnabled(hit) ||
            SkyClass(hit) != "Microsoft.UI.Content.DesktopChildSiteBridge") return null;
        GetWindowThreadProcessId(hit, out uint childPid);
        if (childPid != owner) return null;
        foreach (int dx in new[] { -radius, radius })
            foreach (int dy in new[] { -radius, radius })
                if (WindowFromPoint(new(pt.X + dx, pt.Y + dy)) != hit) return null;
        return new(hit, pt, radius);
    }

    private static int[,] SampleMic(MicSite site)
    {
        // Only the icon, never the typed command or the rest of the bar.
        int r = site.Radius;
        using var icon = new Bitmap(2 * r, 2 * r);
        using (var graphics = Graphics.FromImage(icon))
            graphics.CopyFromScreen(site.Location.X - r, site.Location.Y - r, 0, 0, icon.Size);
        var sample = new int[2 * r, 2 * r];
        for (int y = 0; y < 2 * r; y++)
            for (int x = 0; x < 2 * r; x++)
            {
                var c = icon.GetPixel(x, y);
                sample[y, x] = (c.R + 2 * c.G + c.B) / 4;
            }
        return sample;
    }

    // Match the empty capsule, outer U and stem. Refuse a send arrow, a
    // recording waveform, a stop square, text, a partially covered control
    // or an unknown theme. Pixels are never persisted or sent to a service.
    internal static bool IdleMicShape(int[,] s)
    {
        int n = s.GetLength(0);
        if (n != s.GetLength(1) || n is < 20 or > 60) return false;
        int bg = (s[0, 0] + s[0, n - 1] + s[n - 1, 0] + s[n - 1, n - 1]) / 4;
        int high = s.Cast<int>().Max();
        if (high - bg < 72) return false;
        int threshold = bg + (high - bg) * 42 / 100;
        int left = n, right = -1, top = n, bottom = -1, ink = 0;
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                if (s[y, x] < threshold) continue;
                left = Math.Min(left, x);
                top = Math.Min(top, y);
                right = Math.Max(right, x);
                bottom = Math.Max(bottom, y);
                ink++;
            }
        int width = right - left + 1, height = bottom - top + 1;
        if (width < .39 * n || width > .62 * n || height < .60 * n || height > .82 * n ||
            Math.Abs(left + right + 1 - n) > n * .2 || Math.Abs(top + bottom + 1 - n) > n * .2 ||
            (double)ink / (width * height) is < .18 or > .52) return false;

        bool Mark(double x1, double x2, double y1, double y2)
        {
            for (int y = top; y <= bottom; y++)
                for (int x = left; x <= right; x++)
                {
                    double u = (x - left + .5) / width, v = (y - top + .5) / height;
                    if (u >= x1 && u <= x2 && v >= y1 && v <= y2 && s[y, x] >= threshold) return true;
                }
            return false;
        }
        return Mark(.35, .65, 0, .16) && Mark(.17, .4, .21, .46) && Mark(.6, .83, .21, .46) &&
            !Mark(.42, .58, .22, .43) && !Mark(0, .15, 0, .44) && !Mark(.85, 1, 0, .44) &&
            Mark(0, .17, .49, .77) && Mark(.83, 1, .49, .77) && Mark(.36, .64, .7, .88) &&
            Mark(.38, .62, .9, 1) && !Mark(0, .28, .86, 1) && !Mark(.72, 1, .86, 1);
    }

    // The same checks run for the read-only capability diagnostic. Only
    // the private response to a fresh local wake word can authorize one press.
    internal static bool SkydiveMic(SkydiveWindow w, Func<bool>? voiceGesture = null, Func<bool>? current = null,
        Action<int>? stage = null)
    {
        var dpi = SetThreadDpiAwarenessContext(-4);
        try
        {
            if (w != ReadSkydive() || IdleSite(w) is not { } site || !IdleMicShape(SampleMic(site)))
                return false;
            if (voiceGesture == null) return true;
            if (!voiceGesture()) return false;
            stage?.Invoke(19);
            if (w != ReadSkydive() || IdleSite(w) != site || !IdleMicShape(SampleMic(site))) return false;
            return current != null && TapMic(w, site, current, stage);
        }
        catch (Exception e) when (e is Win32Exception or ExternalException or ArgumentException) { return false; }
        finally { if (dpi != 0) SetThreadDpiAwarenessContext(dpi); }
    }
}
