using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using ProPig.Habits;

internal static class WidgetInteractionChecks
{
    internal static void Run()
    {
        var profile = Directory.CreateTempSubdirectory("propig-interaction-check-");
        try
        {
            File.WriteAllText(Path.Combine(profile.FullName, "widget.json"), """
                { "GuestWidgets": ["clock", "system", "dock"], "DesktopWidgets": {
                  "Clock": { "Width": 410, "Height": 300, "ScalePercent": 85,
                    "Window": { "AlwaysOnTop": true, "OpacityPercent": 85 } },
                  "System": { "Width": 350, "Height": 300, "Window": { "LockPosition": true } }
                } }
                """);
            foreach (var phase in new[] { "exercise", "restore" })
                DesktopLayerChecks.RunOnFixtureDesktop($"--widget-interactions-isolated {phase} \"{profile.FullName}\"");
        }
        finally { profile.Delete(recursive: true); }
    }

    private static async Task CheckHostedInputAndFullscreen(Application app)
    {
        var monitor = ProPigWindow.WidgetMonitors().First(screen => screen.Primary);
        using var cover = new HwndSource(new HwndSourceParameters("Full-screen fixture") { WindowStyle = unchecked((int)0x90000000) });
        using var layer = new DesktopWidgetLayer(() => cover.Handle, () => 0);
        var bounds = monitor.Pixels;
        void SizeCover(int width) => Check(SetWindowPos(cover.Handle, 0, (int)bounds.X, (int)bounds.Y,
            width, (int)bounds.Height, 0x10), "Could not size the native cover.");
        SizeCover((int)bounds.Width - 1);

        var host = new HostedButton();
        var probe = new ProPigWindow("Hosted input fixture", 360, 300) { ShowActivated = false, Content = host };
        try
        {
            probe.UseWidgetFrame();
            probe.AddWidgetMenu(WidgetEntry.ById("clock")!, () => { }, _ => { }, () => { }, () => { }, _ => { }, () => [], () => { });
            probe.PlaceOnWidgetMonitor(monitor, new Rect(monitor.Work.Left + 60, monitor.Work.Top + 60, 360, 300));
            var placement = new DesktopWidgetPlacement { Window = new(AlwaysOnTop: true, OpacityPercent: 85, DimOnHover: true) };
            probe.ApplyPresentation(placement);
            layer.Track(probe);
            probe.Show();
            await Idle(app);
            SizeCover((int)bounds.Width - 1);
            var point = host.PointToScreen(new Point(30, 30));
            Check(NativeHit(point) == host.Handle, "The interactive probe must hit its real hosted child HWND.");
            placement.Window = placement.Window with { ClickThrough = true };
            probe.ApplyPresentation(placement);
            Check(GetAncestor(NativeHit(point), 2) == cover.Handle,
                $"Click-through must bypass the hosted child HWND as well as WPF content. Hit {NativeHit(point)}, root {GetAncestor(NativeHit(point), 2)}, cover {cover.Handle}, child {host.Handle}, manager {Handle(app.MainWindow)}.");

            using var hover = new WidgetHoverTracker();
            hover.Track(probe);
            hover.UpdateAt(point);
            Check(Alpha(probe) == 140, "The pinned click-through window must dim while exposed.");
            SizeCover((int)bounds.Width);
            await WaitFor(() => !Pinned(probe), "An active full-screen cover must demote the click-through pin.");
            hover.UpdateAt(point);
            Check(Alpha(probe) == 217 && PassesClicks(probe) && probe.Topmost,
                "The obscured widget must restore opacity while retaining its saved input and pin preferences.");
            probe.Hide();
            probe.Show();
            await Idle(app);
            Check(!Pinned(probe) && PassesClicks(probe), "Showing a widget under full-screen cover must keep it behind the app.");
            SizeCover((int)bounds.Width - 1);
            await WaitFor(() => Pinned(probe) && PassesClicks(probe), "Leaving full screen must restore the pin without blocking pointer input.");
        }
        finally { probe.Close(); }

        static bool Pinned(Window window) => (GetWindowLong(Handle(window), -20) & 8) != 0;
        static async Task WaitFor(Func<bool> condition, string message)
        {
            for (var attempt = 0; !condition() && attempt < 60; attempt++) await Task.Delay(50);
            Check(condition(), message);
        }
    }

    private sealed class HostedButton : HwndHost
    {
        protected override HandleRef BuildWindowCore(HandleRef parent)
        {
            var hwnd = CreateWindowEx(0, "BUTTON", "Fixture child", 0x50000000, 0, 0, 100, 100, parent.Handle, 0, 0, 0);
            Check(hwnd != 0, "Could not create a hosted native button.");
            return new HandleRef(this, hwnd);
        }

        protected override void DestroyWindowCore(HandleRef hwnd) => DestroyWindow(hwnd.Handle);
    }

    internal static void RunIsolated(string phase, string profile)
    {
        Check(DesktopLayerChecks.OnFixtureDesktop() && phase is "exercise" or "restore", "Run the fixture on an isolated desktop.");
        using var offline = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { ExclusiveAddressUse = true };
        offline.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        var proxy = "http://" + offline.LocalEndPoint;
        HttpClient.DefaultProxy = new WebProxy(proxy);
        Environment.SetEnvironmentVariable("WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS", "--disable-background-networking --proxy-server=" + proxy);

        Exception? failure = null;
        var ui = new Thread(() =>
        {
            try
            {
                HabitApp.EnablePerMonitorDpi();
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                app.Resources.MergedDictionaries.Add(new() { Source = new Uri("pack://application:,,,/ProPig.Habits;component/HabitTheme.xaml") });
                using var blocker = phase == "restore" ? new WidgetVisibilityHotkey(() => { }) : null;
                var controller = new HabitApp(profile);
                controller.Attach(app, startup: phase == "restore");
                app.Startup += (_, _) => app.Dispatcher.InvokeAsync(async () =>
                {
                    try { await CheckSession(app, controller, phase, profile); }
                    catch (Exception error) { failure = error; }
                    finally { app.Shutdown(); }
                }, DispatcherPriority.ApplicationIdle);
                app.Run();
            }
            catch (Exception error) { failure = error; }
        });
        ui.SetApartmentState(ApartmentState.STA);
        ui.Start();
        ui.Join();
        if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private static async Task CheckSession(Application app, HabitApp controller, string phase, string profile)
    {
        for (var attempt = 0; !controller.SessionRestored && attempt < 100; attempt++) await Task.Delay(50);
        Check(controller.SessionRestored, "The widget session must restore offline.");
        var clock = Widget(app, "clock");
        var store = new WidgetLayoutStore(profile, null);
        var saved = store.ReadOrUpdate().Placement("clock");
        if (phase == "restore")
        {
            Check(clock.IsVisible && Alpha(clock) == 217 && PassesClicks(clock) && saved.Window is
                { ClickThrough: true, DimOnHover: true, AlwaysOnTop: true, OpacityPercent: 85 },
                "Offline restart must restore the open widget and its stored options after a group hide.");
            Check(!app.Windows.OfType<ProPigWindow>().Any(window => window.Title == Title("system")),
                "A widget explicitly closed during group hide must stay closed after restart.");
            var collision = controller.GroupVisibilityAction();
            Check(collision.Enabled && collision.Label.Contains("사용 중"), "Registration collision must leave the tray action available.");
            controller.ToggleWidgetVisibility();
            Check(!clock.IsVisible && controller.GroupVisibilityAction().Enabled, "The tray callback must hide the widget while the shortcut conflicts.");
            controller.ToggleWidgetVisibility();
            Check(clock.IsVisible && PassesClicks(clock), "The tray callback must recover the widget while the shortcut conflicts.");
            Console.WriteLine("PASS cold offline restart restores options and open widgets; a real hotkey conflict leaves tray recovery available.");
            return;
        }

        var manager = app.MainWindow;
        var system = Widget(app, "system");
        var dock = Widget(app, "dock");
        await Idle(app);
        Check(saved.Window is { ClickThrough: false, DimOnHover: false, AlwaysOnTop: true, OpacityPercent: 85 } &&
            saved.ScalePercent == 85 && PassesClicks(clock) == false && Alpha(clock) == 217 && system.IsLayoutLocked,
            $"Legacy settings must keep opacity, scale, pin and lock with both new options off. Saved: {saved.Window}, scale {saved.ScalePercent}, native alpha {Alpha(clock)}, pass through {PassesClicks(clock)}, locked {system.IsLayoutLocked}, contrast {SystemParameters.HighContrast}/{clock.ChromeAppearance.HighContrast}.");
        using var tracker = new WidgetHoverTracker();
        tracker.Track(clock);
        Check(!tracker.IsSampling, "The default widget must not start cursor sampling.");

        await EnableOptions("clock");
        await EnableOptions("system");
        await EnableOptions("dock");
        var bounds = ProPigWindow.WidgetScreenBounds(clock);
        using var behind = new HwndSource(new("Mouse target fixture")
        {
            WindowStyle = unchecked((int)0x90000000), PositionX = (int)bounds.X, PositionY = (int)bounds.Y,
            Width = (int)bounds.Width, Height = (int)bounds.Height
        });
        Check(SetWindowPos(behind.Handle, 0, 0, 0, 0, 0, 0x13), "The underlying fixture must be positioned behind the pin.");
        int clicks = 0;
        behind.AddHook((nint _, int message, nint w, nint l, ref bool handled) =>
        {
            if (message == 0x0201) clicks++;
            return 0;
        });
        var caption = new Point(bounds.Left + bounds.Width / 2, bounds.Top + 12);
        var client = new Point(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2);
        foreach (var point in new[] { caption, client })
        {
            var target = NativeHit(point);
            Check(GetAncestor(target, 2) == behind.Handle, "Click-through must bypass the actual caption and client HWNDs.");
            SendMessage(target, 0x0201, 0, 0);
            SendMessage(target, 0x0202, 0, 0);
        }
        Check(clicks == 2 && PassesClicks(clock), "Click messages at both tested points must reach the lower window.");

        Check(tracker.IsSampling, "Only an opted-in visible widget must start cursor sampling.");
        tracker.UpdateAt(client);
        Check(Alpha(clock) == 140 && GetAncestor(NativeHit(client), 2) == behind.Handle,
            "Hover must dim relative to saved opacity while click-through remains active.");
        tracker.UpdateAt(new(bounds.Left - 20, bounds.Top - 20));
        Check(Alpha(clock) == 217, "Leaving the widget must restore the saved opacity.");
        tracker.UpdateAt(client);
        SendMessage(Handle(clock), 0x007E, 0, 0); // WM_DISPLAYCHANGE
        await Idle(app);
        Check(Alpha(clock) == 217, "A display change must clear the temporary dim.");

        controller.ActivatePanel("main");
        await Idle(app);
        Click(Visuals<Button>(manager).Single(button => Equals(button.Content, "배치 편집")));
        Check(clock.IsEditingLayout && system.IsEditingLayout && dock.IsEditingLayout && !PassesClicks(clock) &&
            !PassesClicks(system) && !PassesClicks(dock) && GetAncestor(NativeHit(client), 2) == Handle(clock),
            "Management edit must recover native pointer input even if all widgets pass clicks through.");
        var original = clock.WidgetBounds;
        clock.Left += 25;
        manager.Close();
        Check(clock.WidgetBounds == original && !clock.IsEditingLayout && PassesClicks(clock) && PassesClicks(system) && PassesClicks(dock),
            "Closing the manager must cancel the draft and restore every click-through preference.");

        controller.ActivatePanel("main");
        ProPigWindow.WidgetSettingsCommand.Execute(null, clock);
        await Idle(app);
        var ownedSettings = Settings(app);
        Check(ReferenceEquals(ownedSettings.Owner, clock), "The group visibility fixture must include settings owned by a widget.");
        dock.Hide();
        clock.SetWidgetCollapsed(true);
        system.WindowState = WindowState.Minimized;
        var storedBounds = clock.WidgetBounds;
        var foreground = GetFocus();
        var login = Visuals<Button>(manager).Single(button => Equals(button.Content, "ProPig Google 로그인"));
        var receiver = FindWindowEx(-3, 0, null, "ProPig.WidgetVisibilityHotkey");
        Check(receiver != 0 && controller.GroupVisibilityAction().Label.Contains(WidgetVisibilityHotkey.Shortcut) &&
            !controller.GroupVisibilityAction().Label.Contains("사용 중"), "The default shortcut must register and appear in the tray label.");
        SendMessage(receiver, 0x0312, 1, 0);
        Check(!clock.IsVisible && !system.IsVisible && !dock.IsVisible && manager.IsVisible && login.IsVisible && ownedSettings.IsVisible && !tracker.IsSampling,
            "The hotkey must hide only visible desktop widgets, stop cursor sampling and leave main and settings windows visible.");
        SendMessage(receiver, 0x0312, 1, 0);
        Check(clock.IsVisible && clock.IsWidgetCollapsed && clock.WidgetBounds == storedBounds && PassesClicks(clock) &&
            system.IsVisible && system.WindowState == WindowState.Minimized && system.IsLayoutLocked && !dock.IsVisible && GetFocus() == foreground,
            $"Restoring the group must preserve masking, position, fold, minimize, lock and focus. Clock {clock.IsVisible}/{clock.IsWidgetCollapsed}/{clock.WidgetBounds == storedBounds}/{PassesClicks(clock)}, system {system.IsVisible}/{system.WindowState}/{system.IsLayoutLocked}, dock {dock.IsVisible}, focus {GetFocus() == foreground}.");

        controller.ToggleWidgetVisibility();
        system.RequestClose();
        await Idle(app);
        controller.EditWidgetsFromTray();
        await Idle(app);
        Check(clock.IsVisible && clock.IsEditingLayout && !PassesClicks(clock) && !app.Windows.OfType<Window>().Contains(system) && !dock.IsVisible,
            $"Editing from a hidden group must recover only its remaining windows. Clock {clock.IsVisible}/{clock.IsEditingLayout}/{PassesClicks(clock)}, system in session {app.Windows.OfType<Window>().Contains(system)}, dock {dock.IsVisible}.");
        Click(Visuals<Button>(manager).Single(button => Equals(button.Content, "배치 완료")));
        Check(!clock.IsEditingLayout && PassesClicks(clock), "Committing edit must restore click-through.");
        saved = store.ReadOrUpdate().Placement("clock");
        Check(saved.Window is { DimOnHover: true, ClickThrough: true, OpacityPercent: 85 } && saved.MonitorAnchor is { IsValid: true },
            "Both controls must persist locally alongside legacy opacity and monitor placement.");
        Check(!JsonSerializer.Serialize(DeviceRegistry.Copy("clock", saved)).Contains("ClickThrough", StringComparison.OrdinalIgnoreCase) &&
            !JsonSerializer.Serialize(DeviceRegistry.Copy("clock", saved)).Contains("DimOnHover", StringComparison.OrdinalIgnoreCase),
            "The device snapshot must keep its existing allow-list.");
        controller.ToggleWidgetVisibility();
        ownedSettings.Close();
        manager.Hide();
        await CheckHostedInputAndFullscreen(app);
        Console.WriteLine("PASS native click-through, hover opacity, edit rollback, group hotkey, focus and local serialization.");

        async Task EnableOptions(string id)
        {
            controller.ActivatePanel("settings/" + id);
            await Idle(app);
            var settings = Settings(app);
            Visuals<TabItem>(settings).Single(tab => Equals(tab.Header, "창 동작")).IsSelected = true;
            settings.UpdateLayout();
            foreach (var label in new[] { "클릭 통과", "마우스를 올리면 흐리게 표시" })
            {
                var box = Visuals<CheckBox>(settings).Single(control => Equals(control.Content, label));
                box.IsChecked = true;
                Click(box);
            }
            settings.Close();
        }
    }

    private static async Task Idle(Application app) => await app.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
    private static ProPigWindow Settings(Application app) => app.Windows.OfType<ProPigWindow>().Single(window => window.SurfaceName == "위젯 설정");
    private static ProPigWindow Widget(Application app, string id) => app.Windows.OfType<ProPigWindow>().Single(window => window.Title == Title(id));
    private static string Title(string id) => $"그뚠뎃 {WidgetEntry.ById(id)!.Label} 위젯";
    private static void Click(ButtonBase button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, button));
    private static nint Handle(Window window) => new WindowInteropHelper(window).Handle;
    private static nint NativeHit(Point point) => WindowFromPoint(new((int)point.X, (int)point.Y));
    private static bool PassesClicks(Window window) => (GetWindowLong(Handle(window), -20) & 0x80020) == 0x80020;
    private static int Alpha(Window window) => GetLayeredWindowAttributes(Handle(window), out _, out var alpha, out _) ? alpha : 255;

    private static IEnumerable<T> Visuals<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T typed) yield return typed;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (var child in Visuals<T>(VisualTreeHelper.GetChild(root, i))) yield return child;
    }

    private static void Check(bool condition, string description)
    {
        if (!condition) throw new InvalidOperationException(description);
    }

    [StructLayout(LayoutKind.Sequential)] private readonly record struct NativePoint(int X, int Y);
    [DllImport("user32.dll")] private static extern nint WindowFromPoint(NativePoint point);
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint window, uint flags);
    [DllImport("user32.dll")] private static extern nint GetFocus();
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(nint hwnd, int index);
    [DllImport("user32.dll")] private static extern bool GetLayeredWindowAttributes(nint hwnd, out uint color, out byte alpha, out uint flags);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint SendMessage(nint hwnd, uint message, nint w, nint l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint FindWindowEx(nint parent, nint after, string? className, string title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint CreateWindowEx(int extendedStyle, string className,
        string text, int style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint data);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(nint window);
}
