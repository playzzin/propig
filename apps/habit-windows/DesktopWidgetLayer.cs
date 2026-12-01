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
    private const uint MinimizeBox = 0x20000, TopmostStyle = 0x8;
    private const uint Next = 2, Previous = 3, RootOwner = 3, ForegroundChanged = 3, SkipOwnProcess = 2;
    private const uint GuiInteraction = 0x02 | 0x04 | 0x08 | 0x10; // Move/resize, menu, system menu, popup menu.
    // SWP_NOSIZE | SWP_NOMOVE | SWP_NOACTIVATE | SWP_NOOWNERZORDER | SWP_NOSENDCHANGING
    private const uint PlaceFlags = 0x1 | 0x2 | 0x10 | 0x200 | 0x400;

    private readonly List<Window> windows = new();
    private readonly Dictionary<Window, nint> handles = new();
    private readonly HashSet<nint> clearedMinimizeBoxes = new();
    private readonly List<nint> desktopWindows = new();
    private readonly NotifyWindowEvent foregroundChanged;
    private readonly Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
    private static readonly uint TaskbarCreated = RegisterWindowMessage("TaskbarCreated");
    private readonly DispatcherTimer delayed = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(250) };
    private DispatcherOperation? pending;
    private nint foregroundHook;

    internal DesktopWidgetLayer()
    {
        foregroundChanged = (_, _, _, _, _, _, _) => QueueArrange();
        delayed.Tick += (_, _) => { delayed.Stop(); Arrange(); };
    }

    internal void Track(Window window)
    {
        if (windows.Contains(window)) return;
        windows.Add(window);
        if (windows.Count == 1)
        {
            // Out-of-context notification, delivered on this dispatcher thread.
            foregroundHook = SetWinEventHook(ForegroundChanged, ForegroundChanged, 0, foregroundChanged, 0, 0, SkipOwnProcess);
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged += DisplayChanged;
        }
        window.SourceInitialized += Attach;
        window.Loaded += Loaded;
        window.Activated += Activated;
        window.Deactivated += Deactivated;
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
        if (message == TaskbarCreated || message is 0x007e or 0x001a) QueueArrange();
        return 0;
    }

    private void DisplayChanged(object? sender, EventArgs args) => dispatcher.BeginInvoke(new Action(QueueArrange));

    private void Loaded(object sender, RoutedEventArgs args) => Arrange();

    private void Activated(object? sender, EventArgs args)
    {
        var window = (Window)sender!;
        windows.Remove(window);
        windows.Add(window);
        QueueArrange();
    }

    private void Deactivated(object? sender, EventArgs args) => QueueArrange();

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
        window.Activated -= Activated;
        window.Deactivated -= Deactivated;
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
        var iconHost = FindIconHost();
        // Keep the selected widget and its owned settings window in the normal
        // foreground order while the user is working with either one.
        var foreground = GetForegroundWindow();
        var selected = GetAncestor(foreground, RootOwner);
        desktopWindows.Clear();
        foreach (var window in windows)
        {
            if (!handles.TryGetValue(window, out var hwnd)) continue;
            if (!window.IsVisible || window.WindowState == WindowState.Minimized) continue;
            if (window.Topmost)
            {
                // Explorer can move a pinned HWND into its ordinary band during a foreground switch.
                if ((GetWindowLong(hwnd, ExtendedStyle) & TopmostStyle) == 0)
                    SetWindowPos(hwnd, -1, 0, 0, 0, 0, PlaceFlags);
                continue;
            }
            if (iconHost != 0 && hwnd != selected) desktopWindows.Add(hwnd);
        }
        if (desktopWindows.Count == 0) return;
        if (IsInputInProgress()) { delayed.Start(); return; }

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
        if (above != 0 && (GetWindowLong(above, ExtendedStyle) & TopmostStyle) != 0)
            above = 0; // HWND_TOP in the ordinary window band.
        for (var i = desktopWindows.Count - 1; i >= 0; i--)
        {
            var hwnd = desktopWindows[i];
            if (above == 0 || GetWindow(above, Next) != hwnd)
            {
                if (GetForegroundWindow() != foreground || IsInputInProgress()) return;
                if (!SetWindowPos(hwnd, above, 0, 0, 0, 0, PlaceFlags)) return;
            }
            above = hwnd;
        }
    }

    internal static bool IsInputInProgress()
    {
        const int left = 1, right = 2, middle = 4, x1 = 5, x2 = 6;
        if (GetAsyncKeyState(left) < 0 || GetAsyncKeyState(right) < 0 || GetAsyncKeyState(middle) < 0 ||
            GetAsyncKeyState(x1) < 0 || GetAsyncKeyState(x2) < 0) return true;
        var info = new GuiThreadInfo { Size = Marshal.SizeOf<GuiThreadInfo>() };
        return GetGUIThreadInfo(0, ref info) && (info.Capture != 0 || (info.Flags & GuiInteraction) != 0);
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
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern bool GetGUIThreadInfo(uint thread, ref GuiThreadInfo info);
    [DllImport("user32.dll")] private static extern nint SetWinEventHook(uint min, uint max, nint module, NotifyWindowEvent callback, uint process, uint thread, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(nint hook);
    [DllImport("user32.dll")] private static extern nint GetShellWindow();
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint hwnd, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint FindWindowEx(nint parent, nint after, string name, string? title);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hwnd, out uint process);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")] private static extern nint GetWindow(nint hwnd, uint command);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern uint GetWindowLong(nint hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] private static extern uint SetWindowLong(nint hwnd, int index, uint value);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int width, int height, uint flags);
}
