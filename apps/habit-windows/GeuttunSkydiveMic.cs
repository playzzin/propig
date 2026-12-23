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

    // One verified click on the microphone and never a second one.
    // Results: 18 sent, 19 the target changed, 20 the hand or pointer is not free (nothing
    // was sent in either case), 21 Windows took no click, 22 only a part of it.
    internal static int SingleMicClick(Point target, MicPointer hand, Func<bool> same, int patience = 1200,
        Func<bool>? readyAtTarget = null)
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
            // Let the input panel see the pointer before testing the hovered icon.
            if (borrowed && readyAtTarget != null) hand.Wait(24);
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
            // A late move, menu or mouse capture can change the recipient even though the icon is visible.
            if (readyAtTarget != null && (!readyAtTarget() || hand.Held() || hand.Read() != target)) return 19;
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

    // A physical key has no WPF window. Pin the foreground to the original window and
    // its process. A foreground Skydive bar can yield focus when we dismiss it, but
    // only if no user input intervened. Never activate the window behind the bar.
    internal readonly record struct MiraBoxFocus(nint Window, uint Owner, uint? Input)
    {
        internal static MiraBoxFocus Read()
        {
            var front = GetForegroundWindow();
            if (front == 0 || !IsWindowEnabled(front) || !IsWindowVisible(front) || IsIconic(front) ||
                GetWindowThreadProcessId(front, out var owner) == 0 || owner == 0) return default;
            var info = new LastInputInfo { Size = (uint)Marshal.SizeOf<LastInputInfo>() };
            if (!GetLastInputInfo(ref info) || GetForegroundWindow() != front) return default;
            return new(front, owner, info.Tick);
        }

        internal bool Matches(MiraBoxFocus now, SkydiveWindow idle, bool dismissed)
        {
            if (Window == 0 || Owner == 0 || now.Window == 0 || now.Owner == 0 ||
                Input == null || now.Input != Input) return false;
            if (Window == idle.Bar)
                return Owner == idle.ProcessId && (dismissed
                    ? now.Owner != idle.ProcessId && now.Window != Window : now == this);
            return Owner != idle.ProcessId && now == this;
        }
    }

    // One instance per direct press. The physical route is only constructed by the
    // verified MiraBox helper. A device never borrows the deck's foreground rights.
    internal sealed class DeckMicDelivery(nint source = 0, MiraBoxFocus? hardware = null)
    {
        private bool claimed;
        private nint passiveForeground;
        internal const int NoActivate = 0x08000000; // WS_EX_NOACTIVATE

        // The official floating bar can accept pointer input while intentionally leaving
        // keyboard focus on the deck. Pin that foreground window for this press. The actual
        // pointer recipient must still be the verified, fully visible idle microphone.
        internal bool Route(nint bar, int style, nint foreground, bool sourceValid)
        {
            if (bar == 0 || foreground == 0) return false;
            if ((style & NoActivate) == 0) return passiveForeground == 0 && foreground == bar;
            if (foreground != bar && (foreground != source || !sourceValid)) return false;
            if (passiveForeground == 0) passiveForeground = foreground;
            return foreground == passiveForeground;
        }

        internal bool Route(nint bar)
        {
            if (hardware is { } surface)
            {
                var now = MiraBoxFocus.Read();
                return now.Window != 0 && (now.Window == bar ||
                    now.Window == surface.Window && now.Owner == surface.Owner);
            }
            var front = GetForegroundWindow();
            bool valid = source != 0 && front == source && IsWindowVisible(source) && IsWindowEnabled(source) &&
                !IsIconic(source) && GetWindowThreadProcessId(source, out var owner) != 0 && owner == Environment.ProcessId;
            return Route(bar, GetWindowLongW(bar, -20), front, valid);
        }

        internal MicTap Tap(SkydiveWindow w, Func<bool> current) => TapSkydive(w, current, this);

        // The floating bar can ignore Windows input even with a verified hit. For an
        // idle resident host, require an unobstructed idle microphone, not a send or
        // consent control. Never issue another command after an uncertain result.
        internal MicTap RequestIdle(SkydiveWindow w, Func<bool> current)
        {
            if (w is not { State: SkydiveState.Open, ProcessId: not 0, Taskbar: not 0, Bar: not 0 } ||
                w.Handle != w.Bar || w.Taskbar == w.Bar) return MicTap.NotReady;
            var dpi = SetThreadDpiAwarenessContext(-4);
            try
            {
                if (w != ReadSkydive()) return MicTap.NotReady;
                if (IdleSite(w) is not { } site)
                {
                    if (MicPoint(w) is { } point && current()) StepBehind(point, w.Bar);
                    return MicTap.NotReady;
                }
                if (!IdleMicShape(SampleMic(site))) return MicTap.NotReady;
                if (DesktopWidgetLayer.IsInputInProgress() || Held()) return MicTap.InUse;
                if (!Route(w.Bar)) return MicTap.FocusLost;
                if (!current() || w != ReadSkydive() || IdleSite(w) != site || !IdleMicShape(SampleMic(site)))
                    return MicTap.NotReady;
                if (DesktopWidgetLayer.IsInputInProgress() || Held()) return MicTap.InUse;
                if (!Route(w.Bar)) return MicTap.FocusLost;
                bool dismissed = false;
                bool AtSource()
                {
                    if (DesktopWidgetLayer.IsInputInProgress() || Held()) return false;
                    if (hardware is { } surface) return surface.Matches(MiraBoxFocus.Read(), w, dismissed);
                    return source != 0 && GetForegroundWindow() == source &&
                        IsWindowEnabled(source) && IsWindowVisible(source) && !IsIconic(source) &&
                        GetWindowThreadProcessId(source, out var pid) != 0 && pid == Environment.ProcessId;
                }
                bool CloseEmpty()
                {
                    if (IdleSite(w) != site || !IdleMicShape(SampleMic(site)) || !current() || !AtSource())
                        return false;
                    dismissed = CloseSkydiveInput(w);
                    return dismissed;
                }
                return StartFromEmptyBar(w, current, AtSource, ReadSkydive, CloseEmpty,
                    closed => ActivateSkydive(closed, direct: true), Thread.Sleep);
            }
            catch (Exception e) when (e is Win32Exception or ExternalException or ArgumentException)
            { return MicTap.Failed; }
            finally { if (dpi != 0) SetThreadDpiAwarenessContext(dpi); }
        }

        // Restoring the taskbar while a text bar is open only dismisses it. First use the
        // existing empty-bar close, not a toggle. Require its acknowledgement and the
        // same, still minimized resident host before issuing the only start command.
        internal static MicTap StartFromEmptyBar(SkydiveWindow idle, Func<bool> current, Func<bool> atDeck,
            Func<SkydiveWindow> read, Func<bool> closeEmpty, Func<SkydiveWindow, bool?> start, Action<int> wait)
        {
            if (idle is not { State: SkydiveState.Open, Bar: not 0, ProcessId: not 0, Taskbar: not 0 } ||
                idle.Bar != idle.Handle || idle.Bar == idle.Taskbar || !current() || read() != idle)
                return MicTap.NotReady;
            if (!atDeck()) return MicTap.FocusLost;
            if (!closeEmpty()) return MicTap.Failed;
            var resident = new SkydiveWindow(SkydiveState.Closed, 0, idle.ProcessId, idle.Taskbar);
            int quiet = 0;
            for (int i = 0; i < 16; i++)
            {
                wait(50);
                var next = read();
                if (next == idle && quiet == 0) continue;
                // An unreadable, replaced, reappearing or already active session ends
                // this hand-off. No app launch, mouse input or second restore.
                if (next != resident) return MicTap.Failed;
                if (++quiet < 3) continue;
                if (!current() || read() != resident) return MicTap.Failed;
                if (!atDeck()) return MicTap.FocusLost;
                return start(resident) == false ? MicTap.Failed : MicTap.Sent;
            }
            return MicTap.Failed;
        }

        internal MicTap? Prepare(Func<bool> current, Func<bool> busy, Func<bool> focused,
            Func<bool> activate, Action<int> wait)
        {
            if (busy()) return MicTap.InUse;
            if (!current()) return MicTap.NotReady;
            if (!focused())
            {
                if (claimed) return MicTap.FocusLost;
                claimed = true;
                if (!activate()) return MicTap.FocusLost;
                for (int i = 0; i < 12 && !focused(); i++) wait(15);
                if (!focused()) return MicTap.FocusLost;
            }
            claimed = true;
            return busy() ? MicTap.InUse : null;
        }

        // A down and up sent in the same input batch need not leave a pressed frame on the
        // custom surface. Give it a short press. Always lift, even on interruption. A partial
        // send is handled by SingleMicClick's release-only cleanup, never another down.
        internal static uint Click(Func<bool> down, Func<bool> up, Action<int> wait)
        {
            if (!down()) return 0;
            bool lifted;
            try { wait(45); }
            finally { lifted = up(); }
            return lifted ? 2u : 1u;
        }
    }

    private static bool Held() =>
        new[] { 1, 2, 4, 5, 6, 0x10, 0x11, 0x12, 0x5b, 0x5c }.Any(key => GetAsyncKeyState(key) < 0);

    private static bool TapMic(SkydiveWindow w, MicSite site, Func<bool> current, Action<int>? stage, int patience,
        DeckMicDelivery? deck = null)
    {
        bool directDeck = deck != null;
        int size = Marshal.SizeOf<MicInput>();
        if (size != (IntPtr.Size == 8 ? 40 : 28)) return false;
        stage?.Invoke(20);
        bool swapped = GetSystemMetrics(23) != 0;
        MicInput down = new() { Mouse = new() { Flags = swapped ? 8u : 2u } };
        MicInput up = new() { Mouse = new() { Flags = swapped ? 16u : 4u } };
        static Point? Read() => GetPhysicalCursorPos(out var point) ? point : null;
        static bool Place(Point pt) => SetPhysicalCursorPos(pt.X, pt.Y);
        static uint Rest()
        {
            var last = new LastInputInfo { Size = (uint)Marshal.SizeOf<LastInputInfo>() };
            return GetLastInputInfo(ref last) ? unchecked((uint)Environment.TickCount - last.Tick) : 0;
        }
        bool Routed() => deck?.Route(w.Bar) == true && !DesktopWidgetLayer.IsInputInProgress() &&
            WindowFromPoint(site.Location) == site.Child && GetSystemMetrics(23) == (swapped ? 1 : 0);
        bool Same() => current() && (!directDeck || Routed()) && w == ReadSkydive() && IdleSite(w) == site &&
            IdleMicShape(SampleMic(site)) && WindowFromPoint(site.Location) == site.Child &&
            GetSystemMetrics(23) == (swapped ? 1 : 0);
        uint Pair()
        {
            // From here on the click may have reached the app, whatever happens next.
            stage?.Invoke(22);
            var count = directDeck
                ? DeckMicDelivery.Click(() => SendInput(1, [down], size) == 1, () => SendInput(1, [up], size) == 1, Thread.Sleep)
                : SendInput(2, [down, up], size);
            if (count == 2) Thread.Sleep(45);
            return count;
        }
        var result = SingleMicClick(site.Location, new(Read, Place, Held, Rest, Thread.Sleep, Pair,
            () => SendInput(1, [up], size)), Same, patience, directDeck ? Routed : null);
        stage?.Invoke(result);
        return result == 18;
    }

    // One attempt for a press of the deck or device key. Anything but a verified idle microphone is NotReady.
    internal static MicTap TapSkydive(SkydiveWindow w, Func<bool> current) => TapSkydive(w, current, null);

    private static MicTap TapSkydive(SkydiveWindow w, Func<bool> current, DeckMicDelivery? deck)
    {
        int stage = 19;
        var dpi = SetThreadDpiAwarenessContext(-4);
        try
        {
            if (w != ReadSkydive()) return MicTap.NotReady;
            if (IdleSite(w) is { } site)
            {
                if (!IdleMicShape(SampleMic(site))) return MicTap.NotReady;
                if (deck != null)
                {
                    bool ActivateBar()
                    {
                        // Never activate a non-activating surface, or take focus from a different app.
                        if ((GetWindowLongW(w.Bar, -20) & DeckMicDelivery.NoActivate) != 0) return false;
                        var foreground = GetForegroundWindow();
                        if (foreground == w.Bar) return true;
                        if (foreground == 0 || GetWindowThreadProcessId(foreground, out var owner) == 0 ||
                            owner != Environment.ProcessId || w != ReadSkydive() || IdleSite(w) != site ||
                            GetForegroundWindow() != foreground) return false;
                        return FocusWorkspace(w.Bar);
                    }
                    var blocked = deck.Prepare(current, () => DesktopWidgetLayer.IsInputInProgress(),
                        () => deck.Route(w.Bar), ActivateBar, Thread.Sleep);
                    if (blocked != null) return blocked.Value;
                }
                TapMic(w, site, current, value => stage = value, patience: 1200, deck: deck);
            }
            else if (MicPoint(w) is { } spot && current()) StepBehind(spot, w.Bar);
        }
        catch (Exception e) when (e is Win32Exception or ExternalException or ArgumentException)
        { /* The last stage tells whether anything was sent. */ }
        finally { if (dpi != 0) SetThreadDpiAwarenessContext(dpi); }
        return MicResult(stage);
    }

    internal static MicTap MicResult(int stage) => stage switch
    {
        18 => MicTap.Sent,
        20 => MicTap.InUse,
        21 or 22 => MicTap.Failed,
        _ => MicTap.NotReady
    };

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

    private static Rectangle? InputPanel(SkydiveWindow w)
    {
        if (!GetWindowRect(w.Bar, out var frame)) return null;
        var overlays = new List<Rectangle>();
        bool complete = EnumWindows((h, _) =>
        {
            if (h == w.Taskbar || h == w.Bar || !IsWindowVisible(h)) return true;
            GetWindowThreadProcessId(h, out var owner);
            if (owner != w.ProcessId || SkyClass(h) != "OpenAI.Skydive.Overlay") return true;
            if (!GetWindowRect(h, out var r)) return false;
            overlays.Add(r.Area);
            return true;
        }, 0);
        return complete ? InputPanel(overlays, frame.Area, GetDpiForWindow(w.Bar) / 96d) : null;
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
