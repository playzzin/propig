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

    // The pointer as the single click uses it. The checks put a simulated hand here.
    // Rest is the time since the last input of any kind, in milliseconds.
    internal sealed record MicPointer(Func<Point?> Read, Func<Point, bool> Place, Func<bool> Held, Func<uint> Rest,
        Action<int> Wait, Func<uint> Click, Action Release);

    // One verified click on the microphone and never a second one. The pointer is borrowed for well under a
    // tenth of a second. Results: 18 sent, 19 the target changed, 20 the hand or pointer is not free (nothing
    // was sent in either case), 21 Windows took no click, 22 only a part of it.
    internal static int SingleMicClick(Point target, MicPointer hand, Func<bool> same, int patience = 1200)
    {
        // Let the user's own click or drag finish. A mouse that never quite rests must not block the key, so
        // after about a second only a held button or modifier key does.
        for (int waited = 0; hand.Held() || waited < patience && hand.Rest() < 100; waited += 15)
        {
            if (waited >= patience + 300) return 20;
            hand.Wait(15);
        }
        if (!same() || hand.Read() is not { } origin) return 19;
        bool borrowed = origin != target, confined = false;
        if (borrowed && !hand.Place(target)) return 20;
        int dx = 0, dy = 0; // what the user's hand adds meanwhile
        try
        {
            // Check everything once more with the pointer in place. This takes a few frames, so a moving
            // hand can carry the pointer away. Put it back immediately before the click.
            if (!same()) return 19;
            for (int i = 0; ; i++)
            {
                if (hand.Held()) return 20;
                if (hand.Read() is not { } now) return 19;
                if (now == target) break;
                // A large relocation is a different contact (pen, touch, KVM). Do not pull it back.
                if (Math.Abs(now.X - target.X) > 400 || Math.Abs(now.Y - target.Y) > 400) return 20;
                confined = i == 3; // a game or another app keeps the pointer inside its window
                if (confined) return 20;
                dx += now.X - target.X;
                dy += now.Y - target.Y;
                if (!hand.Place(target)) return 20;
            }
            uint count = hand.Click();
            if (count == 1)
            {
                // Release the existing button only. Never send another down.
                hand.Release();
                return 22;
            }
            return count == 2 ? 18 : 21;
        }
        finally
        {
            // Give the pointer back where the user's own movement would have taken it. After a jump (touch,
            // pen, remote control) it already is where it belongs.
            if (borrowed && confined) hand.Place(origin);
            else if (borrowed && hand.Read() is { } after)
            {
                dx += after.X - target.X;
                dy += after.Y - target.Y;
                if (Math.Abs(dx) <= 400 && Math.Abs(dy) <= 400) hand.Place(new(origin.X + dx, origin.Y + dy));
            }
        }
    }

    // Only the voice companion still clicks. The official app does not receive it while it runs with UI access;
    // see GeuttunDeckSkydive.Press.cs for what the keys do instead.
    private static bool TapMic(SkydiveWindow w, MicSite site, Func<bool> current, Action<int>? stage, int patience)
    {
        int size = Marshal.SizeOf<MicInput>();
        if (size != (IntPtr.Size == 8 ? 40 : 28)) return false;
        stage?.Invoke(20);
        bool swapped = GetSystemMetrics(23) != 0;
        MicInput down = new() { Mouse = new() { Flags = swapped ? 8u : 2u } };
        MicInput up = new() { Mouse = new() { Flags = swapped ? 16u : 4u } };
        static bool Place(Point pt) => SetPhysicalCursorPos(pt.X, pt.Y);
        static bool Held() =>
            new[] { 1, 2, 4, 5, 6, 0x10, 0x11, 0x12, 0x5b, 0x5c }.Any(key => GetAsyncKeyState(key) < 0);
        bool Same() => current() && w == ReadSkydive() && IdleSite(w) == site &&
            IdleMicShape(SampleMic(site)) && WindowFromPoint(site.Location) == site.Child &&
            GetSystemMetrics(23) == (swapped ? 1 : 0);
        uint Pair()
        {
            // From here on the click may have reached the app, whatever happens next.
            stage?.Invoke(22);
            var count = SendInput(2, [down, up], size);
            if (count == 2) Thread.Sleep(45);
            return count;
        }
        var result = SingleMicClick(site.Location, new(PhysicalPointer, Place, Held, SinceInput, Thread.Sleep, Pair,
            () => SendInput(1, [up], size)), Same, patience);
        stage?.Invoke(result);
        return result == 18;
    }

    // Someone who sees a bar that does not listen reaches for its microphone. If the bar were put away at that
    // moment, the click would hit whatever lies behind it. A pointer that only rests there means nothing.
    // rest: the time since the last input of any kind. The pointer has not moved since then either.
    internal sealed class ReachingHand(Func<Point?> read, Func<uint> rest, Func<long> clock)
    {
        internal const int Pause = 700;
        private readonly object gate = new();
        private Point? last;
        private long moved;

        internal bool Over(Rectangle bar)
        {
            if (read() is not { } now) return false;
            lock (gate)
            {
                if (now != last) (last, moved) = (now, clock() - rest());
                return bar.Contains(now) && clock() - moved < Pause;
            }
        }
    }

    private static readonly ReachingHand Hand = new(PhysicalPointer, SinceInput, () => Environment.TickCount64);
    private static Point? PhysicalPointer() => GetPhysicalCursorPos(out var point) ? point : null;
    private static uint SinceInput()
    {
        var last = new LastInputInfo { Size = (uint)Marshal.SizeOf<LastInputInfo>() };
        return GetLastInputInfo(ref last) ? unchecked((uint)Environment.TickCount - last.Tick) : 0;
    }

    // The open bar shows its idle microphone. Only such a bar may be put away for a new start: nobody is typing,
    // talking or being asked something there, nor about to click it. Looking changes nothing in the official app.
    internal static bool SkydiveIdle(SkydiveWindow w)
    {
        bool idle = SkydiveMic(w);
        var dpi = SetThreadDpiAwarenessContext(-4);
        try
        {
            if (idle) return InputPanel(w) is { } panel && !Hand.Over(panel);
            if (IdleSite(w) == null && MicPoint(w) is { } spot) StepBehind(spot, w.Bar);
            return false;
        }
        finally { if (dpi != 0) SetThreadDpiAwarenessContext(dpi); }
    }

    // The place of the microphone, whatever lies over it at the moment.
    private static Point? MicPoint(SkydiveWindow w)
    {
        if (w is not { State: SkydiveState.Open, Bar: not 0 } || InputPanel(w) is not { } panel) return null;
        return new(panel.Right - (int)Math.Round(41 * GetDpiForWindow(w.Bar) / 96d), panel.Top + panel.Height / 2);
    }

    // One of our own windows can lie over the microphone, for example a deck that was called to the pointer: it
    // is topmost like the official bar and was clicked last. Put it right behind the bar, where it stays
    // visible. Nothing is activated, moved or hidden, and the windows of other programs are left alone.
    internal static bool StepBehind(Point spot, nint bar)
    {
        var cover = GetAncestor(WindowFromPoint(spot), 2);
        const int topmost = 8;
        // Behind a bar that is an ordinary window the deck would lose its own place on top of the others.
        if (cover == 0 || cover == bar || (GetWindowLongW(bar, -20) & topmost) == 0) return false;
        GetWindowThreadProcessId(cover, out uint owner);
        const uint noSize = 1, noMove = 2, noActivate = 0x10, async = 0x4000;
        return owner == (uint)Environment.ProcessId && SetWindowPos(cover, bar, 0, 0, 0, 0, noSize | noMove | noActivate | async);
    }

    private static string SkyClass(nint h)
    {
        var type = new StringBuilder(96);
        return GetClassName(h, type, type.Capacity) > 0 ? type.ToString() : "";
    }

    private static Rectangle? InputPanel(SkydiveWindow w) => GetWindowRect(w.Bar, out var bar) && Overlays(w) is { } overlays
        ? InputPanel(overlays, bar.Area, GetDpiForWindow(w.Bar) / 96d) : null;

    // null: one of them went away while Windows listed them.
    private static List<Rectangle>? Overlays(SkydiveWindow w)
    {
        var overlays = new List<Rectangle>();
        return EnumWindows((h, _) =>
        {
            if (h == w.Taskbar || h == w.Bar || !IsWindowVisible(h)) return true;
            GetWindowThreadProcessId(h, out var owner);
            if (owner != w.ProcessId || SkyClass(h) != "OpenAI.Skydive.Overlay") return true;
            if (!GetWindowRect(h, out var r)) return false;
            overlays.Add(r.Area);
            return true;
        }, 0) ? overlays : null;
    }

    // The one overlay that has the size of the input panel and lies on the bar. Others can be left over from the
    // last session. Whether the microphone is free and idle is seen at its place, not from these windows.
    internal static Rectangle? InputPanel(IReadOnlyList<Rectangle> overlays, Rectangle bar, double scale)
    {
        if (scale is < 1 or > 3) return null;
        var panels = overlays.Where(area => bar.Contains(area) && Math.Abs(area.Width - Math.Round(285 * scale)) <= 3 &&
            Math.Abs(area.Height - Math.Round(81 * scale)) <= 3).Take(2).ToArray();
        return panels.Length == 1 ? panels[0] : null;
    }

    private readonly record struct MicSite(nint Child, Point Location, int Radius);

    private static MicSite? IdleSite(SkydiveWindow w)
    {
        if (w is not { State: SkydiveState.Open, Bar: not 0, ProcessId: not 0 } ||
            w.Bar != w.Handle || w.Bar == w.Taskbar || !IsWindowEnabled(w.Bar) ||
            !IsWindowVisible(w.Bar) || IsIconic(w.Bar) || SkyClass(w.Bar) != "WinUIDesktopWin32WindowClass" ||
            InputPanel(w) is not { } panel) return null;
        GetWindowThreadProcessId(w.Bar, out uint owner);
        if (owner != w.ProcessId || SkydiveOwner(owner) != true) return null;
        double scale = GetDpiForWindow(w.Bar) / 96d;
        int Dip(int n) => (int)Math.Round(n * scale);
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
        // This is a translucent panel. Over a white page even the dark panel can be
        // brighter than mid-grey while the mic stays white. Measure the strokes against
        // the background, and refuse ambiguous (both dark and bright) marks.
        int low = 255, high = 0;
        foreach (int value in s)
        {
            low = Math.Min(low, value);
            high = Math.Max(high, value);
        }
        int lighter = high - bg, darker = bg - low;
        int contrast = Math.Max(lighter, darker);
        if (contrast < 72 || Math.Min(lighter, darker) >= contrast * .42) return false;
        int direction = lighter > darker ? 1 : -1;
        int threshold = contrast * 42 / 100;
        bool Stroke(int x, int y) => direction * (s[y, x] - bg) >= threshold;
        int left = n, right = -1, top = n, bottom = -1, ink = 0;
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                if (!Stroke(x, y)) continue;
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
                    if (u >= x1 && u <= x2 && v >= y1 && v <= y2 && Stroke(x, y)) return true;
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
            // The companion waits for this answer, so it gets less patience than a pressed key.
            return current != null && TapMic(w, site, current, stage, patience: 300);
        }
        catch (Exception e) when (e is Win32Exception or ExternalException or ArgumentException) { return false; }
        finally { if (dpi != 0) SetThreadDpiAwarenessContext(dpi); }
    }
}
