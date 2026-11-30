using System.Diagnostics;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using ProPig.Habits;

internal static class DesktopLayerChecks
{
    // Explicit interactive test only. Exercise Explorer's real Show Desktop
    // toggle, hit-test the actual HWNDs, and restore the desktop in finally.
    internal static void Run(bool exerciseExplorer = true)
    {
        Exception? failure = null;
        var ui = new Thread(() =>
        {
            try { CheckOnDesktop(exerciseExplorer); }
            catch (Exception error) { failure = error; }
        });
        ui.SetApartmentState(ApartmentState.STA);
        ui.Start();
        ui.Join();
        if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private static void CheckOnDesktop(bool exerciseExplorer)
    {
        var desktop = DesktopWidgetLayer.FindIconHost();
        if (desktop == 0) throw new InvalidOperationException("Explorer's desktop icon host is unavailable.");
        var originalForeground = GetForegroundWindow();
        var area = SystemParameters.WorkArea;
        Window Make(string name, int offset, int width) => new()
        {
            Title = "ProPig desktop check · " + name,
            Left = area.Left + (area.Width - 400) / 2 + offset,
            Top = area.Top + (area.Height - 160) / 2,
            Width = width, Height = 152,
            WindowStartupLocation = WindowStartupLocation.Manual,
            ShowActivated = false,
            Content = new TextBox { Text = name, Margin = new Thickness(12) }
        };

        using var layer = new DesktopWidgetLayer();
        var first = Make("widget", 0, 180);
        var second = Make("second widget", 180, 180);
        var cover = Make("ordinary window", 0, 360);
        cover.ShowActivated = true;
        var shellType = exerciseExplorer ? Type.GetTypeFromProgID("Shell.Application", throwOnError: true) : null;
        var shell = shellType == null ? null : Activator.CreateInstance(shellType);
        bool toggled = false;
        void ToggleDesktop()
        {
            shellType!.InvokeMember("ToggleDesktop", BindingFlags.InvokeMethod, null, shell, null);
            toggled = !toggled;
        }
        try
        {
            layer.Track(first);
            layer.Track(second);
            first.Show();
            second.Show();
            cover.Show();
            cover.Activate();
            var firstHandle = new WindowInteropHelper(first).Handle;
            var secondHandle = new WindowInteropHelper(second).Handle;
            var coverHandle = new WindowInteropHelper(cover).Handle;
            var firstPoint = first.PointToScreen(new Point(90, 90));
            var secondPoint = second.PointToScreen(new Point(90, 90));
            bool Covered() => RootAt(firstPoint) == coverHandle && RootAt(secondPoint) == coverHandle;
            bool BothVisible() => RootAt(firstPoint) == firstHandle && RootAt(secondPoint) == secondHandle;
            void Wait(Func<bool> condition, string expectation, int seconds = 5)
            {
                var limit = Stopwatch.StartNew();
                do
                {
                    Pump(100);
                    if (condition()) return;
                } while (limit.Elapsed < TimeSpan.FromSeconds(seconds));
                throw new InvalidOperationException($"{expectation}. Window states: {first.WindowState}, {second.WindowState}, {cover.WindowState}. " +
                    $"Test HWNDs: {firstHandle}, {secondHandle}, {coverHandle}; hit HWNDs: {RootAt(firstPoint)}, {RootAt(secondPoint)}; foreground: {GetForegroundWindow()}.");
            }

            Wait(Covered, "Bring the test's ordinary window to the foreground so it can cover both widgets", 15);
            // Foreground activation by a background test runner can be denied.
            // Only click if the point is verifiably inside this test's own window.
            if (exerciseExplorer && GetForegroundWindow() != coverHandle) Click(firstPoint, () => RootAt(firstPoint) == coverHandle);
            Wait(() => GetForegroundWindow() == coverHandle, "Could not focus the test cover");
            Console.WriteLine("PASS ordinary foreground app covers both widgets.");

            first.Activate(); // Select a widget even when the foreground window fully covers it.
            Wait(() => GetForegroundWindow() == firstHandle && RootAt(firstPoint) == firstHandle && RootAt(secondPoint) == coverHandle,
                "Selecting a widget must raise just that widget above overlapping ordinary windows");
            Pump(2200); // A later background arrange must leave the active widget in place.
            if (first.Topmost || RootAt(firstPoint) != firstHandle)
                throw new InvalidOperationException("The active widget must stay in the ordinary foreground band.");
            if (exerciseExplorer) Click(secondPoint, () => RootAt(secondPoint) == coverHandle);
            else cover.Activate();
            Wait(() => Covered() && GetForegroundWindow() == coverHandle && IsImmediatelyAboveDesktop(firstHandle, secondHandle, desktop),
                "Switching to another app must return the idle widget to the desktop");
            Console.WriteLine("PASS selecting a widget raises it until another window takes focus.");

            if (!exerciseExplorer)
            {
                CheckCaptureAndHitTesting();
                return;
            }
            ToggleDesktop();
            Wait(BothVisible, "Show Desktop must reveal both interactive widget HWNDs");
            var candidates = new[] { new Point(-32, 75), new Point(395, 75), new Point(50, -50), new Point(200, 200) };
            var blank = candidates.Select(first.PointToScreen).First(p => IsBlankDesktop(p, desktop));
            Click(blank, () => IsBlankDesktop(blank, desktop));
            Wait(BothVisible, "Clicking empty desktop must leave both widgets accessible");
            Console.WriteLine("PASS Show Desktop and clicking blank desktop leave both widget HWNDs accessible.");
            ToggleDesktop();
            // Clicking the desktop can leave this ordinary window minimized even after toggling.
            if (cover.WindowState == WindowState.Minimized) SystemCommands.RestoreWindow(cover);
            cover.Activate();
            Wait(Covered, "Returning to an ordinary app must cover both idle widgets");

            SystemCommands.MinimizeWindow(second);
            Wait(() => second.WindowState == WindowState.Minimized, "The widget's titlebar minimize command must still work");
            ToggleDesktop();
            Wait(() => RootAt(firstPoint) == firstHandle, "An open widget must return on the next Show Desktop");
            if (second.WindowState != WindowState.Minimized)
                throw new InvalidOperationException("A deliberately minimized widget was reopened.");
            second.Close();
            Wait(() => !IsWindow(secondHandle), "A closed widget must release its window");
            Console.WriteLine("PASS foreground activation, idle desktop stacking, deliberate titlebar minimize, close and repeat Show Desktop.");

            void CheckCaptureAndHitTesting()
            {
                var editor = (TextBox)cover.Content;
                if (!editor.Focus()) throw new InvalidOperationException("Could not focus the fixture editor.");
                SetCapture(coverHandle);
                try
                {
                    if (!DesktopWidgetLayer.IsInputInProgress() || !SetWindowPos(secondHandle, 0, 0, 0, 0, 0, 0x13))
                        throw new InvalidOperationException("Could not stage a z-order repair during fixture capture.");
                    Pump(2200);
                    if (RootAt(secondPoint) != secondHandle || GetForegroundWindow() != coverHandle || !editor.IsKeyboardFocused)
                        throw new InvalidOperationException("An input capture must defer z-order repair and preserve editor focus.");
                }
                finally { ReleaseCapture(); }
                Wait(() => Covered() && GetForegroundWindow() == coverHandle && editor.IsKeyboardFocused &&
                    IsImmediatelyAboveDesktop(firstHandle, secondHandle, desktop), "Idle stacking must catch up without changing the fixture focus");
                Console.WriteLine("PASS active widget, captured input, and idle repair retain foreground and keyboard focus.");

                var overlay = Make("through-click probe", 0, 180);
                overlay.WindowStyle = WindowStyle.None;
                overlay.AllowsTransparency = true;
                overlay.Background = System.Windows.Media.Brushes.SteelBlue;
                overlay.Topmost = true;
                try
                {
                    overlay.Show();
                    var overlayHandle = new WindowInteropHelper(overlay).Handle;
                    var caption = overlay.PointToScreen(new Point(90, 14));
                    var body = overlay.PointToScreen(new Point(90, 90));
                    if (RootAt(caption) != overlayHandle || RootAt(body) != overlayHandle)
                        throw new InvalidOperationException("Fixture overlay must receive both caption and client hit tests.");
                    const int extendedStyle = -20, transparent = 0x20;
                    SetWindowLong(overlayHandle, extendedStyle, GetWindowLong(overlayHandle, extendedStyle) | transparent);
                    if (RootAt(caption) != coverHandle || RootAt(body) != coverHandle)
                        throw new InvalidOperationException("A click-through style must bypass the whole fixture, including its caption.");
                    Console.WriteLine("PASS click-through overlay sends both client and caption hits to the window behind it.");
                }
                finally { overlay.Close(); }
            }
        }
        finally
        {
            try
            {
                if (toggled) { ToggleDesktop(); Pump(450); }
            }
            finally
            {
                if (shell != null) Marshal.FinalReleaseComObject(shell);
                cover.Close();
                if (second.IsLoaded) second.Close();
                first.Close();
                if (IsWindow(originalForeground) && !IsIconic(originalForeground))
                    SetForegroundWindow(originalForeground);
            }
        }
    }

    private static bool IsBlankDesktop(Point point, nint desktop)
    {
        if (RootAt(point) != desktop) return false;
        // A click must never hit a desktop icon, other app or user's widget.
        var type = AutomationElement.FromPoint(point).Current.ControlType;
        return type == ControlType.List || type == ControlType.Pane || type == ControlType.Window;
    }

    private static nint RootAt(Point point) =>
        GetAncestor(WindowFromPoint(new NativePoint((int)point.X, (int)point.Y)), 2);

    private static bool IsImmediatelyAboveDesktop(nint first, nint second, nint desktop)
    {
        const uint previous = 3;
        var lower = GetWindow(desktop, previous);
        var upper = GetWindow(lower, previous);
        return (lower == first && upper == second) || (lower == second && upper == first);
    }

    private static void Click(Point point, Func<bool> allowed)
    {
        if (!GetCursorPos(out var original)) throw new InvalidOperationException("Could not read cursor position.");
        try
        {
            int x = (int)point.X, y = (int)point.Y;
            if (!allowed() || !SetCursorPos(x, y) || !GetCursorPos(out var actual) || actual != new NativePoint(x, y) || !allowed())
                throw new InvalidOperationException("Test click destination changed.");
            MouseInput[] click = [new() { Mouse = new() { Flags = 2 } }, new() { Mouse = new() { Flags = 4 } }];
            if (SendInput(2, click, Marshal.SizeOf<MouseInput>()) != 2)
                throw new InvalidOperationException("Could not deliver the test click.");
            Pump(100);
        }
        finally { SetCursorPos(original.X, original.Y); }
    }

    private static void Pump(int milliseconds)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(milliseconds) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct NativePoint(int X, int Y);
    [StructLayout(LayoutKind.Sequential)]
    private struct MouseEvent
    {
        internal int X, Y;
        internal uint Data, Flags, Time;
        internal nuint Extra;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput { internal uint Type; internal MouseEvent Mouse; }

    [DllImport("user32.dll")] private static extern bool GetCursorPos(out NativePoint point);
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern uint SendInput(uint count, [In] MouseInput[] inputs, int size);
    [DllImport("user32.dll")] private static extern nint WindowFromPoint(NativePoint point);
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint hwnd, uint flag);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern nint GetWindow(nint hwnd, uint command);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32.dll")] private static extern bool IsWindow(nint hwnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint hwnd);
    [DllImport("user32.dll")] private static extern nint SetCapture(nint hwnd);
    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(nint hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] private static extern int SetWindowLong(nint hwnd, int index, int value);
}
