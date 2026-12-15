using System.Diagnostics;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using ProPig.Habits;

internal static class DesktopLayerChecks
{
    internal static void RunSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() => { try { action(); } catch (Exception error) { failure = error; } });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join();
        if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
    }


    private const string FixtureDesktopPrefix = "ProPig.WidgetChecks.";

    internal static void Run(bool exerciseExplorer = true)
    {
        if (!exerciseExplorer && !OnFixtureDesktop())
        {
            RunOnFixtureDesktop("--desktop-layer-isolated");
            return;
        }

        Exception? failure = null;
        var ui = new Thread(() =>
        {
            try
            {
                HabitApp.EnablePerMonitorDpi();
                if (exerciseExplorer) CheckOnDesktop();
                else if (OnFixtureDesktop()) CheckFullScreen();
                else throw new InvalidOperationException("The STA fixture thread is outside its isolated desktop.");
            }
            catch (Exception error) { failure = error; }
        });
        ui.SetApartmentState(ApartmentState.STA);
        ui.Start();
        ui.Join();
        if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
    }

    internal static bool OnFixtureDesktop()
    {
        var name = new StringBuilder(128);
        return GetUserObjectInformation(GetThreadDesktop(GetCurrentThreadId()), 2, name, name.Capacity * sizeof(char), out _) &&
            name.ToString().StartsWith(FixtureDesktopPrefix, StringComparison.Ordinal);
    }

    internal static bool OnGitHubHostedRunner =>
        Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true" &&
        Environment.GetEnvironmentVariable("RUNNER_ENVIRONMENT") == "github-hosted";

    internal static bool CanUseInteractiveWebViewFixture => OnGitHubHostedRunner ||
        Environment.GetEnvironmentVariable("PROPIG_WIDGET_CHECKS_INTERACTIVE_WEBVIEW") == "1";

    internal static void RunOnInteractiveFixtureDesktop(string arguments, uint timeout = 45000)
    {
        if (!CanUseInteractiveWebViewFixture) throw new InvalidOperationException("Interactive WebView fixture was not requested.");
        RunFixtureProcess(arguments, null, timeout);
    }

    internal static void RunOnFixtureDesktop(string arguments, uint timeout = 45000)
    {
        // Start the child on the unswitched desktop before COM creates any STA HWNDs.
        var name = FixtureDesktopPrefix + Guid.NewGuid().ToString("N");
        var desktop = CreateDesktop(name, null, 0, 0, 0xcf, 0);
        if (desktop == 0) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        try { RunFixtureProcess(arguments, name, timeout); }
        finally { CloseDesktop(desktop); }
    }

    private static void RunFixtureProcess(string arguments, string? desktop, uint timeout = 45000)
    {
        var executable = Environment.ProcessPath ?? throw new InvalidOperationException("The fixture executable path is unavailable.");
        var assembly = System.IO.Path.GetExtension(Environment.GetCommandLineArgs()[0]) == ".dll" &&
            string.Equals(System.IO.Path.GetFileNameWithoutExtension(executable), "dotnet", StringComparison.OrdinalIgnoreCase)
            ? $" \"{typeof(DesktopLayerChecks).Assembly.Location}\"" : "";
        var command = new StringBuilder($"\"{executable}\"{assembly} {arguments}");
        var startup = new StartupInfo
        {
            Size = Marshal.SizeOf<StartupInfo>(), Desktop = desktop, Flags = 0x100, // STARTF_USESTDHANDLES
            Input = GetStdHandle(-10), Output = GetStdHandle(-11), Error = GetStdHandle(-12)
        };
        if (!CreateProcess(executable, command, 0, 0, true, 0x08000000, 0, null, ref startup, out var child)) // CREATE_NO_WINDOW
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        CloseHandle(child.Thread);
        try
        {
            if (WaitForSingleObject(child.Process, timeout) != 0)
            {
                TerminateProcess(child.Process, 1);
                throw new InvalidOperationException($"The desktop fixture did not finish within {timeout / 1000} seconds.");
            }
            if (!GetExitCodeProcess(child.Process, out var exitCode) || exitCode != 0)
                throw new InvalidOperationException($"The desktop fixture exited with code {exitCode}.");
        }
        finally { CloseHandle(child.Process); }
    }

    // Explicit live check only: exercises the real Explorer Show Desktop toggle.
    private static void CheckOnDesktop()
    {
        var desktop = DesktopWidgetLayer.FindIconHost();
        if (desktop == 0) throw new InvalidOperationException("Explorer's desktop icon host is unavailable.");
        var originalForeground = GetForegroundWindow();
        // Prefer a secondary work area so the installed editor and widgets can keep using the primary screen.
        var monitors = ProPigWindow.WidgetMonitors().OrderBy(monitor => monitor.Primary)
            .ThenByDescending(monitor => monitor.WorkPixels.Width).ToArray();
        var scale = 1d;
        var origin = new Point();
        void ChooseMonitor(WidgetMonitor monitor)
        {
            var area = monitor.WorkPixels;
            scale = monitor.Scale;
            origin = new Point(Math.Round(area.Left + (area.Width - 400 * scale) / 2),
                Math.Round(area.Top + (area.Height - 160 * scale) / 2));
        }
        ChooseMonitor(monitors[0]);
        Point ScreenPoint(double x, double y) => new(origin.X + Math.Round(x * scale), origin.Y + Math.Round(y * scale));

        Window Make(string name, int width) => new()
        {
            Title = "ProPig desktop check · " + name,
            Width = width, Height = 152,
            WindowStartupLocation = WindowStartupLocation.Manual,
            ShowActivated = false,
            Content = new TextBox { Text = name, Margin = new Thickness(12) }
        };

        void Place(Window window, int offset, int width)
        {
            var handle = new WindowInteropHelper(window).Handle;
            var point = ScreenPoint(offset, 0);
            if (!SetWindowPos(handle, 0, (int)point.X, (int)point.Y,
                    (int)Math.Round(width * scale), (int)Math.Round(152 * scale), 0x14))
                throw new InvalidOperationException("Could not place the fixture window in physical screen coordinates.");
        }

        using var layer = new DesktopWidgetLayer();
        var first = Make("widget", 180);
        var second = Make("second widget", 180);
        var cover = Make("ordinary window", 360);
        cover.ShowActivated = true;
        var shellType = Type.GetTypeFromProgID("Shell.Application", throwOnError: true)!;
        var shell = Activator.CreateInstance(shellType);
        bool toggled = false;
        void ToggleDesktop()
        {
            shellType.InvokeMember("ToggleDesktop", BindingFlags.InvokeMethod, null, shell, null);
            toggled = !toggled;
        }
        try
        {
            layer.Track(first);
            layer.Track(second);
            first.Show();
            second.Show();
            cover.Show();
            void PlaceWindows()
            {
                Place(first, 0, 180);
                Place(second, 180, 180);
                Place(cover, 0, 360);
            }
            PlaceWindows();
            cover.Activate();
            var firstHandle = new WindowInteropHelper(first).Handle;
            var secondHandle = new WindowInteropHelper(second).Handle;
            var coverHandle = new WindowInteropHelper(cover).Handle;
            var firstPoint = ScreenPoint(90, 90);
            var secondPoint = ScreenPoint(270, 90);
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
                DwmGetWindowAttribute(coverHandle, 14, out var cloak, sizeof(int));
                throw new InvalidOperationException($"{expectation}. Cover {ProPigWindow.WidgetScreenBounds(cover)}, native visible {IsWindowVisible(coverHandle)}, cloak {cloak}, probes {firstPoint} and {secondPoint}. Window states: {first.WindowState}, {second.WindowState}, {cover.WindowState}. " +
                    $"Test HWNDs: {firstHandle}, {secondHandle}, {coverHandle}; hit HWNDs: {RootAt(firstPoint)}, {RootAt(secondPoint)}; foreground: {GetForegroundWindow()}.");
            }

            // If Windows denies the background runner's Activate(), expose only the fixture cover for its first click.
            // All stacking assertions use the ordinary band after this temporary elevation.
            if (GetForegroundWindow() != coverHandle)
            {
                cover.Topmost = true;
                try
                {
                    foreach (var monitor in monitors)
                    {
                        ChooseMonitor(monitor);
                        PlaceWindows();
                        firstPoint = ScreenPoint(90, 90);
                        secondPoint = ScreenPoint(270, 90);
                        Pump(250);
                        if (Covered()) break;
                    }
                    Wait(Covered, "Expose the test cover for its initial click", 5);
                    Click(firstPoint, () => RootAt(firstPoint) == coverHandle);
                    Wait(() => GetForegroundWindow() == coverHandle, "Could not focus the test cover");
                }
                finally { cover.Topmost = false; }
            }
            Wait(() => Covered() && GetForegroundWindow() == coverHandle,
                "Bring the test's ordinary window to the foreground so it can cover both widgets", 15);
            Console.WriteLine("PASS ordinary foreground app covers both widgets.");

            first.Activate(); // Select a widget even when the foreground window fully covers it.
            Wait(() => GetForegroundWindow() == firstHandle && RootAt(firstPoint) == firstHandle && RootAt(secondPoint) == coverHandle,
                "Selecting a widget must raise just that widget above overlapping ordinary windows");
            Pump(2200); // A later background arrange must leave the active widget in place.
            if (first.Topmost || RootAt(firstPoint) != firstHandle)
                throw new InvalidOperationException("The active widget must stay in the ordinary foreground band.");
            Click(secondPoint, () => RootAt(secondPoint) == coverHandle);
            Wait(() => Covered() && GetForegroundWindow() == coverHandle && InDesktopBand(firstHandle, secondHandle, desktop, coverHandle),
                "Switching to another app must return the idle widget to the desktop");
            Console.WriteLine("PASS selecting a widget raises it until another window takes focus.");

            CheckCaptureAndHitTesting();
            ToggleDesktop();
            Pump(400);
            if (!BothVisible() && cover.WindowState == WindowState.Minimized &&
                first.WindowState == WindowState.Normal && second.WindowState == WindowState.Normal)
            {
                // An independently pinned window can still occupy a probe point after Show Desktop.
                // Move only our test windows and preserve their z-order.
                foreach (var monitor in monitors)
                {
                    ChooseMonitor(monitor);
                    Place(first, 0, 180);
                    Place(second, 180, 180);
                    firstPoint = ScreenPoint(90, 90);
                    secondPoint = ScreenPoint(270, 90);
                    Pump(150);
                    if (BothVisible()) break;
                }
            }
            Wait(BothVisible, "Show Desktop must reveal both interactive widget HWNDs");
            var candidates = new[] { new Point(-32, 75), new Point(395, 75), new Point(50, -50), new Point(200, 200) };
            var blank = candidates.Select(point => ScreenPoint(point.X, point.Y)).First(p => IsBlankDesktop(p, desktop));
            Click(blank, () => IsBlankDesktop(blank, desktop));
            Wait(BothVisible, "Clicking empty desktop must leave both widgets accessible");
            Console.WriteLine("PASS Show Desktop and clicking blank desktop leave both widget HWNDs accessible.");
            ToggleDesktop();
            // Clicking the desktop can leave this ordinary window minimized even after toggling.
            if (cover.WindowState == WindowState.Minimized) SystemCommands.RestoreWindow(cover);
            Place(cover, 0, 360);
            cover.Activate();
            Wait(Covered, "Returning to an ordinary app must cover both idle widgets");

            SystemCommands.MinimizeWindow(second);
            Wait(() => second.WindowState == WindowState.Minimized, "The widget's titlebar minimize command must still work");
            ToggleDesktop();
            Pump(400);
            // Restoring the cover manually after a desktop click may leave Explorer's toggle set.
            // Retry only when the ordinary cover still has the foreground, so failures to reveal the widget stay visible.
            if (GetForegroundWindow() == coverHandle && RootAt(firstPoint) == coverHandle) ToggleDesktop();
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
                    // Moving the foreground cover produces the location event that schedules a repair.
                    var coverBounds = ProPigWindow.WidgetScreenBounds(cover);
                    if (!SetWindowPos(coverHandle, 0, (int)coverBounds.Left, (int)coverBounds.Top + 1, 0, 0, 0x15))
                        throw new InvalidOperationException("Could not raise a foreground location event during capture.");
                    Pump(2200);
                    if (RootAt(secondPoint) != secondHandle || GetForegroundWindow() != coverHandle || !editor.IsKeyboardFocused)
                        throw new InvalidOperationException("An input capture must defer z-order repair and preserve editor focus.");
                }
                finally { ReleaseCapture(); }
                Wait(() => Covered() && GetForegroundWindow() == coverHandle && editor.IsKeyboardFocused &&
                    InDesktopBand(firstHandle, secondHandle, desktop, coverHandle), "Idle stacking must catch up without changing the fixture focus");
                Console.WriteLine("PASS active widget, captured input, and idle repair retain foreground and keyboard focus.");

                var overlay = Make("through-click probe", 180);
                overlay.WindowStyle = WindowStyle.None;
                overlay.AllowsTransparency = true;
                overlay.Background = System.Windows.Media.Brushes.SteelBlue;
                overlay.Topmost = true;
                try
                {
                    overlay.Show();
                    Place(overlay, 0, 180);
                    var overlayHandle = new WindowInteropHelper(overlay).Handle;
                    var caption = ScreenPoint(90, 14);
                    var body = ScreenPoint(90, 90);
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

    private static void CheckFullScreen()
    {
        const int style = -16, extendedStyle = -20, topmostStyle = 8;
        const int visiblePopup = 0x10000000 | unchecked((int)0x80000000);
        const int visibleMaximizedFrame = 0x10000000 | 0x01000000 | 0x00cf0000;
        const uint noActivate = 0x10, keepOrder = 0x4, frameChanged = 0x20;
        var monitors = ProPigWindow.WidgetMonitors();
        Assert(monitors.Count > 0, "No native monitors are available to the fixture");
        var primary = monitors.First(monitor => monitor.Primary);
        var other = monitors.FirstOrDefault(monitor => monitor != primary);
        using var desktop = new HwndSource(new HwndSourceParameters("Desktop anchor") { WindowStyle = visiblePopup });
        using var cover = new HwndSource(new HwndSourceParameters("Foreground fixture") { WindowStyle = visiblePopup });
        Position(desktop.Handle, primary.Pixels, 1);
        nint foreground = cover.Handle, iconHost = desktop.Handle;
        using var layer = new DesktopWidgetLayer(() => foreground, () => iconHost);

        var fixtures = new List<Window>();
        try
        {
            var pinned = Widget(primary, topmost: true);
            var regular = Widget(primary, topmost: false);
            var hidden = Widget(primary, topmost: true);
            var minimized = Widget(primary, topmost: true);
            var closed = Widget(primary, topmost: true);
            var neighbor = other == null ? null : Widget(other, topmost: true);
            var thread = GetCurrentThreadId();

            // Fill the monitor even with a real maximize style, as a framed window
            // can do when the taskbar auto-hides.
            SetWindowLong(cover.Handle, style, visibleMaximizedFrame);
            Position(cover.Handle, primary.Pixels, 0, frameChanged);
            Select(cover.Handle);
            Assert(IsZoomed(cover.Handle) && NativeTopmost(pinned), "A normal maximized HWND must leave the pin in place");
            Assert(IsAbove(cover.Handle, Handle(regular)), "An ordinary widget must retain desktop stacking");

            SetWindowLong(cover.Handle, style, visiblePopup);
            Position(cover.Handle, NearFullScreen(primary), 0, frameChanged);
            Pump(100);
            Assert(NativeTopmost(pinned), "A near-full-screen HWND must leave the pin in place");
            SetFocus(cover.Handle);
            SetCapture(cover.Handle);
            try
            {
                Assert(DesktopWidgetLayer.IsInputInProgress(thread) && GetCapture() == cover.Handle,
                    "The fixture must hold native input capture before entering full screen");
                Position(cover.Handle, primary.Pixels, 0);
                Wait(() => !NativeTopmost(pinned) && !NativeTopmost(hidden) && !NativeTopmost(minimized),
                    "External capture must allow full-screen suppression to finish");
                Assert(GetFocus() == cover.Handle && GetCapture() == cover.Handle,
                    "Suppressing widgets must preserve the full-screen app's input focus and capture");
            }
            finally { ReleaseCapture(); }

            Assert(IsAbove(cover.Handle, Handle(pinned)) && IsAbove(cover.Handle, Handle(regular)) &&
                pinned.Topmost && pinned.IsVisible && GetFocus() == cover.Handle,
                "Same-monitor widgets must be behind full screen without changing pin preference, visibility or focus");
            Assert(neighbor == null || NativeTopmost(neighbor), "A pin on another monitor must stay above ordinary windows");
            regular.Topmost = true;
            Wait(() => !NativeTopmost(regular), "A new pin preference must also yield during full screen");
            regular.Topmost = false;

            Position(cover.Handle, NearFullScreen(primary), 0);
            Wait(() => NativeTopmost(pinned), "The pin must be restored before staging widget capture");
            var widgetHandle = Handle(regular);
            SetFocus(widgetHandle);
            SetCapture(widgetHandle);
            try
            {
                Assert(GetCapture() == widgetHandle, "The widget fixture must hold native capture");
                var widgetFocus = GetFocus();
                Position(cover.Handle, primary.Pixels, 0);
                Pump(350);
                Assert(NativeTopmost(pinned) && GetFocus() == widgetFocus && GetCapture() == widgetHandle,
                    "A widget's own capture must defer suppression and preserve focus");
            }
            finally { ReleaseCapture(); }
            Wait(() => !NativeTopmost(pinned), "Releasing widget capture must let suppression catch up");
            Console.WriteLine("PASS framed maximize, borderless full screen, external capture and widget capture without focus changes.");

            using (var dialog = new HwndSource(new HwndSourceParameters("Owned settings fixture")
                { WindowStyle = visiblePopup, ParentWindow = cover.Handle }))
            using (var independent = new HwndSource(new HwndSourceParameters("Independent window fixture") { WindowStyle = visiblePopup }))
            {
                var dialogMonitor = (other ?? primary).Pixels;
                var bounds = new Rect(dialogMonitor.X + 240, dialogMonitor.Y + 80, 320, 200);
                Position(dialog.Handle, bounds, 0, keepOrder);
                Position(independent.Handle, bounds, 0, keepOrder);
                Assert(GetWindow(dialog.Handle, 4) == cover.Handle, "The dialog fixture must be owned by the full-screen HWND");

                Select(dialog.Handle);
                Assert(!NativeTopmost(pinned) && IsAbove(cover.Handle, Handle(pinned)),
                    "A small owned foreground dialog must keep widgets behind its full-screen owner");
                Assert(neighbor == null || NativeTopmost(neighbor), "The monitor hosting the small dialog must keep its pin");
                Select(independent.Handle);
                Wait(() => NativeTopmost(pinned), "An independent foreground window must restore the pin");
                Select(dialog.Handle);
                Wait(() => !NativeTopmost(pinned), "Returning to the owned dialog must suppress the pin again");
                Position(cover.Handle, NearFullScreen(primary), 0, keepOrder);
                Wait(() => NativeTopmost(pinned), "An owner leaving full screen must restore the pin with the dialog still in front");
                Position(cover.Handle, primary.Pixels, 0, keepOrder);
                Wait(() => !NativeTopmost(pinned), "An owner entering full screen must suppress the pin with the dialog still in front");
                Select(cover.Handle);
            }
            Console.WriteLine("PASS owned-dialog transitions, owner geometry changes, and independent foreground restoration.");

            hidden.Hide();
            minimized.WindowState = WindowState.Minimized;
            var closedHandle = Handle(closed);
            closed.Close();
            fixtures.Remove(closed);
            Wait(() => IsIconic(Handle(minimized)) && !IsWindow(closedHandle), "Fixture must minimize and close on the isolated desktop");

            if (other != null)
            {
                SetFocus(cover.Handle);
                SetCapture(cover.Handle);
                try
                {
                    Position(cover.Handle, other.Pixels, 0);
                    Wait(() => !NativeTopmost(neighbor!), "Deferred pin restoration must not block suppression on the new monitor");
                    Assert(!NativeTopmost(pinned) && GetFocus() == cover.Handle && GetCapture() == cover.Handle,
                        "The old pin's restoration must remain deferred without disturbing the external capture");
                }
                finally { ReleaseCapture(); }
                Wait(() => NativeTopmost(pinned) && !NativeTopmost(neighbor!), "Moving full screen must restore and suppress the respective monitor pins");
                Assert(IsAbove(cover.Handle, Handle(neighbor!)), "The pin on the new monitor must be behind the cover");
                MoveWidget(pinned, other);
                Wait(() => !NativeTopmost(pinned), "Moving a widget onto the full-screen monitor must suppress its pin");
                MoveWidget(pinned, primary);
                Wait(() => NativeTopmost(pinned), "Moving a widget off the full-screen monitor must restore its pin");
                Console.WriteLine($"PASS live monitor-local movement across {primary.Pixels} ({primary.Scale:P0}) and {other.Pixels} ({other.Scale:P0}).");
            }
            else Console.WriteLine("SKIP native cross-monitor movement (only one monitor is available).");

            var target = other ?? primary;
            var suppressed = neighbor ?? pinned;
            SetFocus(cover.Handle);
            SetCapture(cover.Handle);
            try
            {
                Position(cover.Handle, NearFullScreen(target), 0);
                Pump(350);
                Assert(!NativeTopmost(suppressed) && GetFocus() == cover.Handle && GetCapture() == cover.Handle,
                    "Leaving full screen during capture must defer pin restoration and preserve input focus");
            }
            finally { ReleaseCapture(); }
            Wait(() => NativeTopmost(pinned) && (neighbor == null || NativeTopmost(neighbor)), "Leaving full screen on the same HWND must restore pins");
            Assert(GetFocus() == cover.Handle && !NativeTopmost(regular), "Pin restoration must leave focus and respect a changed preference");
            Assert(!hidden.IsVisible && IsIconic(Handle(minimized)) && !IsWindow(closedHandle),
                "Leaving full screen must preserve hidden, minimized and closed widgets");
            hidden.Show();
            minimized.WindowState = WindowState.Normal;
            Wait(() => NativeTopmost(hidden) && NativeTopmost(minimized), "Reopened and restored windows must use their pin preference");

            MoveWidget(regular, primary, coverMonitor: true);
            Select(Handle(regular));
            Assert(NativeTopmost(pinned), "A tracked widget covering the monitor must not suppress other widgets");
            Select(desktop.Handle);
            Assert(NativeTopmost(pinned), "The full-monitor desktop host must not suppress widgets");

            iconHost = 0;
            Position(cover.Handle, primary.Pixels, -1);
            Select(cover.Handle);
            Wait(() => !NativeTopmost(pinned) && IsAbove(cover.Handle, Handle(pinned)),
                "A topmost full-screen cover must work while Explorer's icon host is missing");
            Position(cover.Handle, primary.Pixels, -2);
            Wait(() => IsAbove(cover.Handle, Handle(pinned)), "An ordinary full-screen cover must still be above a suppressed pin");
            Select(0);
            Wait(() => NativeTopmost(pinned), "Losing foreground full screen must restore the pin even while Explorer is unavailable");
            Console.WriteLine("PASS hidden, minimized and closed widgets, desktop and self exclusions, and full-screen placement without a shell host.");
        }
        finally
        {
            foreach (var window in fixtures) window.Close();
        }

        Window Widget(WidgetMonitor monitor, bool topmost)
        {
            var window = new Window { Width = 160, Height = 100, ShowActivated = false, ShowInTaskbar = false, Topmost = topmost };
            fixtures.Add(window);
            layer.Track(window);
            window.Show();
            MoveWidget(window, monitor);
            return window;
        }

        void Select(nint hwnd)
        {
            foreground = hwnd;
            NotifyWinEvent(3, hwnd != 0 ? hwnd : cover.Handle, 0, 0);
            Pump(100);
        }

        static nint Handle(Window window) => new WindowInteropHelper(window).Handle;
        static bool NativeTopmost(Window window) => (GetWindowLong(Handle(window), extendedStyle) & topmostStyle) != 0;

        static Rect NearFullScreen(WidgetMonitor monitor) => new(monitor.Pixels.X, monitor.Pixels.Y, monitor.Pixels.Width - 1, monitor.Pixels.Height);

        static void MoveWidget(Window window, WidgetMonitor monitor, bool coverMonitor = false)
        {
            var bounds = monitor.Pixels;
            if (!coverMonitor) bounds = new Rect(bounds.X + 40, bounds.Y + 40, 160, 100);
            else
            {
                window.WindowStyle = WindowStyle.None;
                window.ResizeMode = ResizeMode.NoResize;
            }
            Position(Handle(window), bounds, 0, keepOrder);
        }

        static void Position(nint hwnd, Rect bounds, nint after, uint extraFlags = 0) => Assert(
            SetWindowPos(hwnd, after, (int)bounds.X, (int)bounds.Y, (int)bounds.Width, (int)bounds.Height, noActivate | extraFlags),
            "Could not position the test HWND");

        static bool IsAbove(nint upper, nint lower)
        {
            for (var hwnd = GetWindow(upper, 2); hwnd != 0; hwnd = GetWindow(hwnd, 2))
                if (hwnd == lower) return true;
            return false;
        }

        static void Wait(Func<bool> condition, string expectation)
        {
            var timeout = Stopwatch.StartNew();
            while (!condition() && timeout.Elapsed < TimeSpan.FromSeconds(3)) Pump(50);
            Assert(condition(), expectation);
        }

        static void Assert(bool condition, string expectation)
        {
            if (!condition) throw new InvalidOperationException(expectation);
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
        GetAncestor(WindowFromPhysicalPoint(new NativePoint((int)point.X, (int)point.Y)), 2);

    private static bool InDesktopBand(nint first, nint second, nint desktop, nint cover)
    {
        // Other running widget processes may arrange their own HWNDs in the same band.
        bool sawFirst = false, sawSecond = false;
        for (var window = GetWindow(cover, 2); window != 0; window = GetWindow(window, 2))
        {
            if (window == desktop) return sawFirst && sawSecond;
            sawFirst |= window == first;
            sawSecond |= window == second;
        }
        return false;
    }

    private static void Click(Point point, Func<bool> allowed)
    {
        if (!GetPhysicalCursorPos(out var original)) throw new InvalidOperationException("Could not read cursor position.");
        try
        {
            int x = (int)point.X, y = (int)point.Y;
            if (!allowed() || !SetPhysicalCursorPos(x, y) || !GetPhysicalCursorPos(out var actual) || actual != new NativePoint(x, y) || !allowed())
                throw new InvalidOperationException("Test click destination changed.");
            MouseInput[] click = [new() { Mouse = new() { Flags = 2 } }, new() { Mouse = new() { Flags = 4 } }];
            if (SendInput(2, click, Marshal.SizeOf<MouseInput>()) != 2)
                throw new InvalidOperationException("Could not deliver the test click.");
            Pump(100);
        }
        finally { SetPhysicalCursorPos(original.X, original.Y); }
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
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartupInfo
    {
        internal int Size;
        internal string? Reserved, Desktop, Title;
        internal uint X, Y, Width, Height, Columns, Rows, Fill, Flags;
        internal ushort Show, ReservedSize;
        internal nint ReservedBytes, Input, Output, Error;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInfo { internal nint Process, Thread; internal uint ProcessId, ThreadId; }

    [DllImport("user32.dll")] private static extern bool GetPhysicalCursorPos(out NativePoint point);
    [DllImport("user32.dll")] private static extern bool SetPhysicalCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern uint SendInput(uint count, [In] MouseInput[] inputs, int size);
    [DllImport("user32.dll")] private static extern nint WindowFromPhysicalPoint(NativePoint point);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint window, int attribute, out int value, int size);
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint hwnd, uint flag);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern nint GetWindow(nint hwnd, uint command);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32.dll")] private static extern bool IsWindow(nint hwnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint hwnd);
    [DllImport("user32.dll")] private static extern bool IsZoomed(nint hwnd);
    [DllImport("user32.dll")] private static extern void NotifyWinEvent(uint eventId, nint hwnd, int objectId, int child);
    [DllImport("user32.dll")] private static extern nint SetFocus(nint hwnd);
    [DllImport("user32.dll")] private static extern nint GetFocus();
    [DllImport("user32.dll")] private static extern nint GetCapture();
    [DllImport("user32.dll")] private static extern nint SetCapture(nint hwnd);
    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(nint hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] private static extern int SetWindowLong(nint hwnd, int index, int value);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern nint CreateDesktop(string name, string? device, nint mode, uint flags, uint access, nint attributes);
    [DllImport("user32.dll")] private static extern nint GetThreadDesktop(uint thread);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetUserObjectInformation(nint handle, int index, StringBuilder value, int size, out int needed);
    [DllImport("user32.dll")] private static extern bool CloseDesktop(nint desktop);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll")] private static extern nint GetStdHandle(int handle);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool CreateProcess(string executable, StringBuilder command,
        nint processAttributes, nint threadAttributes, bool inheritHandles, uint flags, nint environment, string? directory, ref StartupInfo startup, out ProcessInfo process);
    [DllImport("kernel32.dll")] private static extern uint WaitForSingleObject(nint handle, uint milliseconds);
    [DllImport("kernel32.dll")] private static extern bool GetExitCodeProcess(nint process, out uint exitCode);
    [DllImport("kernel32.dll")] private static extern bool TerminateProcess(nint process, uint exitCode);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint handle);
}
