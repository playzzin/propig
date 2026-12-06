using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace ProPig.Habits;

// Explorer raises the desktop icon host for Show Desktop. Use independent
// top-level HWNDs so WebView2 input, taskbar icons and per-monitor DPI still work.
internal sealed class DesktopWidgetLayer : IDisposable
{
    private const int Style = -16, ExtendedStyle = -20;
    private const uint MinimizeBox = 0x20000, Caption = 0x00c00000, TopmostStyle = 0x8;
    private const uint Next = 2, Previous = 3, Owner = 4, RootOwner = 3, ForegroundChanged = 3;
    private const uint ObjectShown = 0x8002, ObjectHidden = 0x8003, ObjectStateChanged = 0x800a, ObjectLocationChanged = 0x800b;
    private const int WindowPositionChanged = 0x0047, ExtendedFrameBounds = 9, Cloaked = 14;
    private const uint GuiInteraction = 0x02 | 0x04 | 0x08 | 0x10; // Move/resize, menu, system menu, popup menu.
    // SWP_NOSIZE | SWP_NOMOVE | SWP_NOACTIVATE | SWP_NOOWNERZORDER | SWP_NOSENDCHANGING
    private const uint PlaceFlags = 0x1 | 0x2 | 0x10 | 0x200 | 0x400;

    private readonly List<Window> windows = new();
    private readonly Dictionary<Window, nint> handles = new();
    private readonly HashSet<nint> clearedMinimizeBoxes = new();
    private readonly List<nint> desktopWindows = new();
    private readonly HashSet<nint> watchedWindows = new();
    private readonly NotifyWindowEvent foregroundChanged;
    private readonly NotifyWindowEvent foregroundWindowChanged;
    private readonly Func<nint> foregroundWindow;
    private readonly Func<nint> iconHostWindow;
    private readonly Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
    private readonly uint widgetThread = GetCurrentThreadId();
    private static readonly uint TaskbarCreated = RegisterWindowMessage("TaskbarCreated");
    private readonly DispatcherTimer delayed = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(250) };
    private DispatcherOperation? pending;
    private nint foregroundHook;
    private nint foregroundWindowHook, fullScreenMonitor;
    private uint watchedThread, watchedProcess;

    internal DesktopWidgetLayer(Func<nint>? foregroundWindow = null, Func<nint>? iconHostWindow = null)
    {
        this.foregroundWindow = foregroundWindow ?? GetForegroundWindow;
        this.iconHostWindow = iconHostWindow ?? FindIconHost;
        foregroundChanged = (_, _, _, _, _, _, _) => QueueArrange();
        foregroundWindowChanged = (_, eventId, hwnd, objectId, child, _, _) =>
        {
            if (eventId is ObjectShown or ObjectHidden or ObjectStateChanged or ObjectLocationChanged &&
                objectId == 0 && child == 0 && watchedWindows.Contains(hwnd)) QueueArrange();
        };
        delayed.Tick += (_, _) => { delayed.Stop(); Arrange(); };
    }

    internal void Track(Window window)
    {
        if (windows.Contains(window)) return;
        windows.Add(window);
        if (windows.Count == 1)
        {
            // Out-of-context notification, delivered on this dispatcher thread.
            foregroundHook = SetWinEventHook(ForegroundChanged, ForegroundChanged, 0, foregroundChanged, 0, 0, 0);
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged += DisplayChanged;
        }
        window.SourceInitialized += Attach;
        window.Loaded += Loaded;
        window.IsVisibleChanged += VisibilityChanged;
        window.StateChanged += WindowChanged;
        window.Activated += Activated;
        window.Deactivated += WindowChanged;
        window.Closed += Closed;
        Attach(window, EventArgs.Empty);
    }

    private void Attach(object? sender, EventArgs args)
    {
        var window = (Window)sender!;
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == 0 || !handles.TryAdd(window, hwnd)) return;
        HwndSource.FromHwnd(hwnd)?.AddHook(ShellMessage);
        ConfigureMinimizeBox(hwnd, desktop: true);
        Arrange();
    }

    private nint ShellMessage(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == TaskbarCreated || message is 0x007e or 0x001a ||
            message == WindowPositionChanged && fullScreenMonitor != 0) QueueArrange();
        return 0;
    }

    private void DisplayChanged(object? sender, EventArgs args) => dispatcher.BeginInvoke(new Action(QueueArrange));

    private void Loaded(object sender, RoutedEventArgs args) => Arrange();

    private void VisibilityChanged(object sender, DependencyPropertyChangedEventArgs args) => QueueArrange();

    private void Activated(object? sender, EventArgs args)
    {
        var window = (Window)sender!;
        windows.Remove(window);
        windows.Add(window);
        QueueArrange();
    }

    private void WindowChanged(object? sender, EventArgs args) => QueueArrange();

    private void QueueArrange()
    {
        if (windows.Count != 0 && pending?.Status != DispatcherOperationStatus.Pending)
            pending = dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(Arrange));
    }

    private void Closed(object? sender, EventArgs args)
    {
        var window = (Window)sender!;
        window.SourceInitialized -= Attach;
        window.Loaded -= Loaded;
        window.IsVisibleChanged -= VisibilityChanged;
        window.StateChanged -= WindowChanged;
        window.Activated -= Activated;
        window.Deactivated -= WindowChanged;
        window.Closed -= Closed;
        windows.Remove(window);
        if (handles.Remove(window, out var hwnd))
        {
            // Closed may arrive after native destruction; only touch a still
            // connected WPF source (also used when disposing live windows).
            if (HwndSource.FromHwnd(hwnd) is { IsDisposed: false })
            {
                HwndSource.FromHwnd(hwnd)?.RemoveHook(ShellMessage);
                ConfigureMinimizeBox(hwnd, desktop: false);
            }
            clearedMinimizeBoxes.Remove(hwnd);
        }
        if (windows.Count != 0) return;
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= DisplayChanged;
        delayed.Stop();
        pending?.Abort();
        if (foregroundHook != 0) UnhookWinEvent(foregroundHook);
        foregroundHook = 0;
        InspectForeground(0, 0, 0, 0);
        fullScreenMonitor = 0;
    }

    public void Dispose()
    {
        foreach (var window in windows.ToArray()) Closed(window, EventArgs.Empty);
    }

    private void ConfigureMinimizeBox(nint hwnd, bool desktop)
    {
        var style = GetWindowLong(hwnd, Style);
        if (desktop && (style & MinimizeBox) != 0)
        {
            // Explorer's Show Desktop otherwise explicitly minimizes WPF windows.
            // The app's titlebar still minimizes with SystemCommands.MinimizeWindow.
            if (SetWindowLong(hwnd, Style, style & ~MinimizeBox) != 0) clearedMinimizeBoxes.Add(hwnd);
        }
        else if (!desktop && clearedMinimizeBoxes.Remove(hwnd))
            SetWindowLong(hwnd, Style, style | MinimizeBox);
    }

    private void Arrange()
    {
        var iconHost = iconHostWindow();
        // Keep the selected widget and its owned settings window in the normal
        // foreground order while the user is working with either one.
        var foreground = foregroundWindow();
        var selected = GetAncestor(foreground, RootOwner);
        var foregroundThread = GetWindowThreadProcessId(foreground, out var process);
        var shell = GetShellWindow();
        GetWindowThreadProcessId(shell, out var shellProcess);
        var external = foregroundThread != 0 && selected != iconHost && selected != GetDesktopWindow() &&
            selected != shell && (shell == 0 || process != shellProcess) && !handles.ContainsValue(selected);
        var (fullScreen, monitor) = InspectForeground(external ? foreground : 0, foregroundThread, process, shellProcess);
        fullScreenMonitor = monitor;
        var desktopBelowFullScreen = fullScreen == 0 || iconHost != 0 && IsAbove(fullScreen, iconHost);
        var fullScreenIsTopmost = fullScreen != 0 && IsTopmost(fullScreen);
        var belowFullScreen = fullScreenIsTopmost ? -2 : fullScreen; // HWND_NOTOPMOST or behind an ordinary HWND.

        desktopWindows.Clear();
        foreach (var window in windows)
        {
            if (!handles.TryGetValue(window, out var hwnd)) continue;
            if (!window.IsVisible || window.WindowState == WindowState.Minimized) continue;
            var covered = fullScreenMonitor != 0 && MonitorFromWindow(hwnd, 0) == fullScreenMonitor;
            if (covered)
            {
                // Yield before ordinary desktop placement. WPF Topmost still records the preference.
                if ((IsTopmost(hwnd) || !fullScreenIsTopmost && IsAbove(hwnd, fullScreen)) &&
                    !Place(hwnd, belowFullScreen, yieldingToFullScreen: true)) return;
                // Explorer can be absent or temporarily above the full-screen app.
                if (!desktopBelowFullScreen) continue;
            }
            else if (window.Topmost)
            {
                // Explorer can move a pinned HWND into its ordinary band during a foreground switch.
                // A deferred restoration must not block suppression on a different monitor.
                if (!IsTopmost(hwnd)) Place(hwnd, -1); // HWND_TOPMOST
                continue;
            }
            if (iconHost != 0 && hwnd != selected) desktopWindows.Add(hwnd);
        }
        if (desktopWindows.Count == 0) return;

        var above = GetWindow(iconHost, Previous);
        var next = above;
        var index = 0;
        while (index < desktopWindows.Count && next == desktopWindows[index])
        {
            next = GetWindow(next, Previous);
            index++;
        }
        if (index == desktopWindows.Count) return;

        // Only position our HWNDs. Pick the first foreign window above the icon
        // host as our upper bound and keep a stable order inside our own group.
        for (var i = 0; i < desktopWindows.Count && desktopWindows.Contains(above); i++)
            above = GetWindow(above, Previous);
        if (above != 0 && IsTopmost(above))
            above = 0; // HWND_TOP in the ordinary window band.
        for (var i = desktopWindows.Count - 1; i >= 0; i--)
        {
            var hwnd = desktopWindows[i];
            if ((above == 0 || GetWindow(above, Next) != hwnd) && !Place(hwnd, above)) return;
            above = hwnd;
        }

        bool Place(nint hwnd, nint above, bool yieldingToFullScreen = false)
        {
            if (foregroundWindow() != foreground) { QueueArrange(); return false; }
            if (InputBlocksPlacement(foregroundThread, process, selected, yieldingToFullScreen)) { delayed.Start(); return false; }
            return SetWindowPos(hwnd, above, 0, 0, 0, 0, PlaceFlags);
        }
    }

    private bool InputBlocksPlacement(uint thread, uint process, nint selected, bool yieldingToFullScreen)
    {
        var hasGuiInput = TryReadGuiThreadInfo(thread, out var foreground) && HasGuiInput(foreground);
        // A game can keep capture indefinitely. A no-activate move behind it can
        // yield without interrupting its capture, menus or a widget's own drag.
        var externalCapture = yieldingToFullScreen && hasGuiInput && foreground.Capture != 0 &&
            (foreground.Flags & GuiInteraction) == 0 && OwnsExternalCapture(foreground.Capture);
        if (!externalCapture && (hasGuiInput || IsMouseButtonDown())) return true;
        return thread != widgetThread && TryReadGuiThreadInfo(widgetThread, out var widget) &&
            ((widget.Flags & GuiInteraction) != 0 || widget.Capture != 0 && (!externalCapture || widget.Capture != foreground.Capture));

        bool OwnsExternalCapture(nint capture)
        {
            var owner = GetAncestor(capture, RootOwner);
            if (owner == selected) return true;
            if (handles.ContainsValue(owner)) return false;
            return GetWindowThreadProcessId(capture, out var captureProcess) != 0 && captureProcess == process;
        }
    }

    private (nint Window, nint Monitor) InspectForeground(nint foreground, uint thread, uint process, uint shellProcess)
    {
        watchedWindows.Clear();
        var scopeThread = thread;
        var scopeProcess = process;
        nint fullScreen = 0, monitor = 0;
        // A small owned dialog can take focus while its owner still covers the monitor.
        for (var hwnd = foreground; hwnd != 0; hwnd = GetWindow(hwnd, Owner))
        {
            if (hwnd != foreground)
            {
                var ownerThread = GetWindowThreadProcessId(hwnd, out var ownerProcess);
                if (ownerThread == 0 || shellProcess != 0 && ownerProcess == shellProcess) break;
                if (ownerThread != thread) scopeThread = 0;
                if (ownerProcess != process) scopeProcess = 0;
            }
            watchedWindows.Add(hwnd);
            if (fullScreen == 0 && (monitor = FindFullScreenMonitor(hwnd)) != 0) fullScreen = hwnd;
        }

        if (watchedWindows.Count != 0 && foregroundWindowHook != 0 && scopeThread == watchedThread && scopeProcess == watchedProcess)
            return (fullScreen, monitor);
        if (foregroundWindowHook != 0) UnhookWinEvent(foregroundWindowHook);
        watchedThread = scopeThread;
        watchedProcess = scopeProcess;
        // Watch one thread unless the current owner chain spans threads or processes.
        foregroundWindowHook = watchedWindows.Count == 0 ? 0 : SetWinEventHook(ObjectShown, ObjectLocationChanged,
            0, foregroundWindowChanged, scopeProcess, scopeThread, 0);
        return (fullScreen, monitor);
    }

    private static nint FindFullScreenMonitor(nint hwnd)
    {
        if (!IsWindowVisible(hwnd) || IsIconic(hwnd) ||
            DwmGetWindowAttribute(hwnd, Cloaked, out int cloaked, sizeof(int)) == 0 && cloaked != 0) return 0;
        // A framed maximized window can reach the monitor's edges with an auto-hidden taskbar.
        if (IsZoomed(hwnd) && (GetWindowLong(hwnd, Style) & Caption) == Caption) return 0;
        var monitor = MonitorFromWindow(hwnd, 0);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (monitor == 0 || !GetMonitorInfo(monitor, ref info)) return 0;
        // The DWM frame excludes invisible resize borders. Both rectangles are in physical pixels.
        if (DwmGetWindowAttribute(hwnd, ExtendedFrameBounds, out NativeRect frame, Marshal.SizeOf<NativeRect>()) != 0 &&
            !GetWindowRect(hwnd, out frame)) return 0;
        return frame.Covers(info.Bounds) ? monitor : 0;
    }

    private static bool IsTopmost(nint hwnd) => (GetWindowLong(hwnd, ExtendedStyle) & TopmostStyle) != 0;

    private static bool IsAbove(nint upper, nint lower)
    {
        for (var hwnd = GetWindow(upper, Next); hwnd != 0; hwnd = GetWindow(hwnd, Next))
            if (hwnd == lower) return true;
        return false;
    }

    internal static bool IsInputInProgress(uint thread = 0) =>
        IsMouseButtonDown() || TryReadGuiThreadInfo(thread, out var info) && HasGuiInput(info);

    private static bool HasGuiInput(GuiThreadInfo info) => info.Capture != 0 || (info.Flags & GuiInteraction) != 0;

    private static bool IsMouseButtonDown()
    {
        const int left = 1, right = 2, middle = 4, x1 = 5, x2 = 6;
        return GetAsyncKeyState(left) < 0 || GetAsyncKeyState(right) < 0 || GetAsyncKeyState(middle) < 0 ||
            GetAsyncKeyState(x1) < 0 || GetAsyncKeyState(x2) < 0;
    }

    private static bool TryReadGuiThreadInfo(uint thread, out GuiThreadInfo info)
    {
        info = new GuiThreadInfo { Size = Marshal.SizeOf<GuiThreadInfo>() };
        return GetGUIThreadInfo(thread, ref info);
    }

    internal static nint FindIconHost()
    {
        var shell = GetShellWindow();
        if (shell == 0) return 0;
        if (FindWindowEx(shell, 0, "SHELLDLL_DefView", null) != 0) return shell;
        GetWindowThreadProcessId(shell, out var explorer);
        nint worker = 0;
        while ((worker = FindWindowEx(0, worker, "WorkerW", null)) != 0)
        {
            GetWindowThreadProcessId(worker, out var process);
            if (process == explorer && IsWindowVisible(worker) && FindWindowEx(worker, 0, "SHELLDLL_DefView", null) != 0)
                return worker;
        }
        return 0;
    }

    private delegate void NotifyWindowEvent(nint hook, uint eventId, nint hwnd, int objectId, int child, uint thread, uint time);
    [StructLayout(LayoutKind.Sequential)]
    private struct GuiThreadInfo
    {
        internal int Size;
        internal uint Flags;
        internal nint Active, Focus, Capture, MenuOwner, MoveSize, Caret;
        internal int CaretLeft, CaretTop, CaretRight, CaretBottom;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        internal int Left, Top, Right, Bottom;
        internal readonly bool Covers(NativeRect other) =>
            Left <= other.Left && Top <= other.Top && Right >= other.Right && Bottom >= other.Bottom;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        internal int Size;
        internal NativeRect Bounds, WorkArea;
        internal uint Flags;
    }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern bool GetGUIThreadInfo(uint thread, ref GuiThreadInfo info);
    [DllImport("user32.dll")] private static extern nint SetWinEventHook(uint min, uint max, nint module, NotifyWindowEvent callback, uint process, uint thread, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(nint hook);
    [DllImport("user32.dll")] private static extern nint GetShellWindow();
    [DllImport("user32.dll")] private static extern nint GetDesktopWindow();
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint hwnd, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint FindWindowEx(nint parent, nint after, string name, string? title);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hwnd, out uint process);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint hwnd);
    [DllImport("user32.dll")] private static extern bool IsZoomed(nint hwnd);
    [DllImport("user32.dll")] private static extern nint MonitorFromWindow(nint hwnd, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")] private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint hwnd, out NativeRect rect);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint hwnd, int attribute, out int value, int size);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint hwnd, int attribute, out NativeRect value, int size);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] private static extern nint GetWindow(nint hwnd, uint command);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern uint GetWindowLong(nint hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] private static extern uint SetWindowLong(nint hwnd, int index, uint value);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int width, int height, uint flags);
}
