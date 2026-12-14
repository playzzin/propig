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
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using ProPig.Habits;

internal static class WidgetInteractionChecks
{
    internal static void Run()
    {
        var profile = Directory.CreateTempSubdirectory("propig-interaction-check-");
        try
        {
            File.WriteAllText(Path.Combine(profile.FullName, "widget.json"), """
                { "GuestWidgets": ["clock", "system", "market"], "DesktopWidgets": {
                  "Clock": { "Width": 410, "Height": 300, "ScalePercent": 85,
                    "Window": { "AlwaysOnTop": true, "OpacityPercent": 85 } },
                  "System": { "Width": 350, "Height": 300, "Window": { "LockPosition": true } }
                } }
                """);
            foreach (var phase in new[] { "exercise", "restore" })
                DesktopLayerChecks.RunOnFixtureDesktop($"--widget-interactions-isolated {phase} \"{profile.FullName}\"");
        }
        finally { DeleteProfile(profile); }
    }

    // Requires the package's desktop-pages artifact under WidgetWeb next to this executable.
    internal static void RunWebViewProbe()
    {
        var todo = Path.Combine(AppContext.BaseDirectory, "WidgetWeb", "propig", "desktop", "todo");
        Check(File.Exists(todo + ".html") || File.Exists(Path.Combine(todo, "index.html")),
            "Stage the package's desktop-pages artifact under WidgetWeb next to WidgetChecks.");
        var profile = Directory.CreateTempSubdirectory("propig-webview-input-check-");
        try
        {
            var arguments = $"--widget-interactions-isolated webview \"{profile.FullName}\"";
            if (DesktopLayerChecks.CanUseInteractiveWebViewFixture)
                DesktopLayerChecks.RunOnInteractiveFixtureDesktop(arguments);
            else DesktopLayerChecks.RunOnFixtureDesktop(arguments);
        }
        finally { DeleteProfile(profile); }
    }

    internal static void DeleteProfile(DirectoryInfo profile)
    {
        if (profile.Parent is not { } parent || !Path.TrimEndingDirectorySeparator(parent.FullName).Equals(
                Path.TrimEndingDirectorySeparator(Path.GetTempPath()), StringComparison.OrdinalIgnoreCase) ||
            !new[] { "propig-interaction-check-", "propig-webview-input-check-", "propig-quick-tools-" }
                .Any(prefix => profile.Name.StartsWith(prefix, StringComparison.Ordinal)))
            throw new IOException("Unexpected widget test profile.");
        // The WebView2 browser can release its profile handles after the host has exited.
        for (var attempt = 0; ; attempt++)
        {
            profile.Refresh();
            if (!profile.Exists) return;
            if (profile.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new IOException("Unexpected widget test profile link.");
            try { profile.Delete(recursive: true); break; }
            // A file still being released can also report access denied until its last handle closes.
            catch (Exception error) when (error is IOException or UnauthorizedAccessException && attempt < 50) { Thread.Sleep(100); }
        }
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
        var allowedDesktop = DesktopLayerChecks.OnFixtureDesktop() ||
            phase == "webview" && DesktopLayerChecks.CanUseInteractiveWebViewFixture;
        Check(allowedDesktop && phase is "exercise" or "restore" or "webview",
            "Run on an isolated desktop or opt into the disposable interactive WebView fixture.");
        using var offline = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { ExclusiveAddressUse = true };
        offline.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        var proxy = "http://" + offline.LocalEndPoint;
        HttpClient.DefaultProxy = new WebProxy(proxy);
        Environment.SetEnvironmentVariable("WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS", "--disable-background-networking --proxy-server=" + proxy);
        Environment.SetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER", Path.Combine(profile, "WidgetBrowser"));

        Exception? failure = null;
        var ui = new Thread(() =>
        {
            try
            {
                HabitApp.EnablePerMonitorDpi();
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                app.Resources.MergedDictionaries.Add(new() { Source = new Uri("pack://application:,,,/ProPig.Habits;component/HabitTheme.xaml") });
                // WM_HOTKEY handling and collision behavior use a fixture key while the installed app owns F11.
                WidgetVisibilityHotkey FixtureHotkey(Action toggle) => new(toggle, key: 0x87);
                using var blocker = phase == "restore" ? FixtureHotkey(() => { }) : null;
                var controller = new HabitApp(profile, createVisibilityHotkey: FixtureHotkey, widgetCatalog: LegacyWidgetFixtures.Catalog);
                controller.Attach(app, startup: phase != "exercise");
                app.Startup += (_, _) => app.Dispatcher.InvokeAsync(async () =>
                {
                    try
                    {
                        if (phase == "webview") await CheckWebView(app, controller, profile);
                        else await CheckSession(app, controller, phase, profile);
                    }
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

    private static async Task CheckWebView(Application app, HabitApp controller, string profile)
    {
        for (var attempt = 0; !controller.SessionRestored && attempt < 100; attempt++) await Task.Delay(50);
        Check(controller.SessionRestored, "The offline probe session must start.");
        var todo = new ProPigWindow("Legacy WebView widget interaction fixture", 330, 420, "이전 할 일");
        todo.UseWidgetFrame();
        todo.AddWidgetMenu(WidgetEntry.ForSurface(DesktopSurface.Todo), () => { }, _ => { }, () => { }, () => { }, _ => { }, () => [], () => { });
        using var browser = new DesktopWorkspace(new FirebaseHabits(profile), null, DesktopSurface.Todo, () => { }, () => Task.CompletedTask);
        todo.Content = browser;
        todo.Show();
        WebView2? view = null;
        CoreWebView2? core = null;
        for (var attempt = 0; attempt < 160; attempt++)
        {
            todo.UpdateLayout();
            view = Visuals<WebView2>(todo).SingleOrDefault();
            core = view?.CoreWebView2;
            if (core != null && await core.ExecuteScriptAsync("document.body?.innerText.includes('게스트 · 이 PC에 저장')") == "true") break;
            await Task.Delay(100);
        }
        Check(core != null && view is { IsVisible: true } && new Uri(core.Source).AbsolutePath == "/propig/desktop/todo" &&
            await core.ExecuteScriptAsync("document.body.innerText.includes('게스트 · 이 PC에 저장')") == "true",
            "The real packaged Todo UI must load offline.");

        var widget = new DesktopWidgetPlacement { Window = new(AlwaysOnTop: true, Backdrop: WidgetBackdrop.Mica, DimOnHover: true) };
        todo.ApplyPresentation(widget);
        var mica = todo.HasWidgetBackdrop;
        if (mica) Check(MicaActive(), "The baseline native Mica attribute and WebView background must agree.");
        var content = await core!.ExecuteScriptAsync("""
            (() => {
                const button = document.querySelector('input[aria-label="할 일 제목"]');
                const bounds = button.getBoundingClientRect();
                window.fixturePointerDown = 0;
                button.addEventListener('pointerdown', () => window.fixturePointerDown++, true);
                button.addEventListener('click', event => { event.preventDefault(); event.stopImmediatePropagation(); }, true);
                return { x: bounds.x + bounds.width / 2, y: bounds.y + bounds.height / 2, scale: window.devicePixelRatio };
            })()
            """);
        using var payload = JsonDocument.Parse(content);
        var position = payload.RootElement;
        var scale = position.GetProperty("scale").GetDouble() / VisualTreeHelper.GetDpi(view!).DpiScaleX;
        var point = view!.PointToScreen(new Point(position.GetProperty("x").GetDouble() * scale, position.GetProperty("y").GetDouble() * scale));
        var bounds = ProPigWindow.WidgetScreenBounds(todo);
        var webPixels = new Rect(view.PointToScreen(new Point()), view.PointToScreen(new Point(view.ActualWidth, view.ActualHeight)));
        using var behind = new HwndSource(new("Todo underlying fixture")
        {
            WindowStyle = unchecked((int)0x90000000), PositionX = (int)bounds.X, PositionY = (int)bounds.Y,
            Width = (int)bounds.Width, Height = (int)bounds.Height
        });
        Check(SetWindowPos(behind.Handle, 0, 0, 0, 0, 0, 0x13), "Could not position the window behind the real Todo.");
        var baselineCompositeColors = 0;
        await Rendered("baseline");
        widget.Window = widget.Window with { ClickThrough = true };
        todo.ApplyPresentation(widget);
        Check(GetAncestor(NativeHit(point), 2) == behind.Handle && PassesClicks(todo), "The real WebView2 area must pass hits to the lower HWND.");
        await Rendered("click-through");
        todo.SetHoverDim(true);
        Check(Alpha(todo) == 166 && !todo.HasWidgetBackdrop, "Hover must dim the web widget's native window.");
        const string computedAppearance = "[getComputedStyle(document.body).fontFamily, getComputedStyle(document.body).color, getComputedStyle(document.body).backgroundColor, document.documentElement.dataset.geuttunAccent ?? null]";
        var beforeAppearance = await core.ExecuteScriptAsync(computedAppearance);
        var handle = Handle(todo);
        controller.ThemeResources.Apply(WidgetTheme.NeonGlass, "sky", WidgetThemeChecks.FixtureFont);
        await Idle(app);
        Check(todo.FontFamily.Source.StartsWith(WidgetThemeChecks.FixtureFont + ",", StringComparison.OrdinalIgnoreCase) &&
            controller.ThemeResources.EffectiveAccent == "sky" &&
            await core.ExecuteScriptAsync(computedAppearance) == beforeAppearance &&
            Handle(todo) == handle && Alpha(todo) == 166 && PassesClicks(todo),
            "Live Windows appearance must update the WebView host chrome and preserve web CSS and layered hit testing.");
        Console.WriteLine("PASS packaged WebView2 changes host appearance while keeping the document's computed font and colors.");
        await Rendered("hover");
        Check(Alpha(todo) == 166, "The native dim must remain active during the WebView frame capture.");
        widget.Window = widget.Window with { ClickThrough = false };
        todo.ApplyPresentation(widget);
        // The WebView check exercises the composition transition; the resident native checks exercise pointer tracking.
        todo.SetHoverDim(false);
        Check(Alpha(todo) == 255 && todo.HasWidgetBackdrop == mica && (!mica || MicaActive()),
            "Leaving hover must restore the original opacity, native Mica and the transparent WebView background.");
        var transitionColors = new List<int>();
        for (var sample = 0; sample < 6; sample++)
        {
            transitionColors.Add(WindowFrameColors());
            await Task.Delay(16);
        }
        if (baselineCompositeColors > 10) Check(transitionColors.All(colors => colors > 10), "Hover restoration produced a blank native window sample.");
        Console.WriteLine($"Native WebView-area color counts during hover restoration: {string.Join(", ", transitionColors)}.");
        await Rendered("restored");

        widget.Window = widget.Window with { ClickThrough = true };
        todo.ApplyPresentation(widget);
        todo.IsEditingLayout = true;
        Check(SetWindowPos(Handle(todo), -1, 0, 0, 0, 0, 0x13), "Could not keep the isolated legacy widget above the probe HWND.");
        await Idle(app);
        point = view.PointToScreen(new Point(position.GetProperty("x").GetDouble() * scale, position.GetProperty("y").GetDouble() * scale));
        var target = NativeHit(point);
        Check(todo.IsEditingLayout && !PassesClicks(todo) && target != Handle(todo) && GetAncestor(target, 2) == Handle(todo),
            $"Editing must restore native hit testing to the actual browser child (hit {target}, root {GetAncestor(target, 2)}, host {Handle(todo)}).");
        var mouse = new NativePoint((int)point.X, (int)point.Y);
        Check(ScreenToClient(target, ref mouse), "Could not translate the browser input point.");
        var coordinates = (nint)((mouse.X & 0xffff) | (mouse.Y << 16));
        Check(PostMessage(target, 0x0200, 0, coordinates) && PostMessage(target, 0x0201, 1, coordinates) && PostMessage(target, 0x0202, 0, coordinates),
            "Could not post mouse messages to the actual browser child.");
        for (var attempt = 0; attempt < 20 && await core.ExecuteScriptAsync("window.fixturePointerDown") == "0"; attempt++)
            await Task.Delay(50);
        Check(await core.ExecuteScriptAsync("window.fixturePointerDown") != "0", "The native mouse message must reach the browser DOM while editing.");
        todo.IsEditingLayout = false;
        Check(!todo.IsEditingLayout && PassesClicks(todo), "Canceling edit must restore click-through on the actual web widget.");
        Console.WriteLine($"PASS real WebView2 Todo frame captures and native clicks reached the DOM during edit. Mica available/restored: {mica}.");

        bool MicaActive() => DwmGetWindowAttribute(Handle(todo), 38, out var value, sizeof(int)) == 0 && value == 2 &&
            view!.DefaultBackgroundColor == System.Drawing.Color.Transparent;

        async Task Rendered(string phase)
        {
            Check(view.IsVisible && todo.IsVisible && await core.ExecuteScriptAsync("document.body.innerText.includes('게스트 · 이 PC에 저장')") == "true",
                "The packaged Todo must remain exposed in the visible WebView: " + phase);
            using var preview = new MemoryStream();
            await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, preview);
            preview.Position = 0;
            var bitmap = new FormatConvertedBitmap(BitmapFrame.Create(preview, BitmapCreateOptions.None, BitmapCacheOption.OnLoad), PixelFormats.Bgra32, null, 0);
            var pixels = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4];
            bitmap.CopyPixels(pixels, bitmap.PixelWidth * 4, 0);
            var colors = new HashSet<int>();
            for (var i = 0; i < pixels.Length; i += 4 * 23)
                colors.Add(pixels[i] | pixels[i + 1] << 8 | pixels[i + 2] << 16);
            Check(bitmap.PixelWidth > 100 && bitmap.PixelHeight > 100 && colors.Count > 10, "The renderer returned a blank Todo frame: " + phase);
            var composite = WindowFrameColors();
            if (phase == "baseline") baselineCompositeColors = composite;
            if (baselineCompositeColors > 10) Check(composite > 10, "The full-window capture lost the browser pixels: " + phase);
            Console.WriteLine($"PASS WebView2 {phase}: {bitmap.PixelWidth}x{bitmap.PixelHeight}, {colors.Count} sampled RGB colors, {composite} WebView-area colors in the full-window sample.");
        }

        int WindowFrameColors()
        {
            using var frame = new System.Drawing.Bitmap((int)bounds.Width, (int)bounds.Height);
            using var graphics = System.Drawing.Graphics.FromImage(frame);
            var dc = graphics.GetHdc();
            try { if (!PrintWindow(Handle(todo), dc, 2)) return 0; } // PW_RENDERFULLCONTENT
            finally { graphics.ReleaseHdc(dc); }
            var colors = new HashSet<int>();
            for (var y = Math.Max(0, (int)(webPixels.Top - bounds.Top) + 6); y < Math.Min(frame.Height, webPixels.Bottom - bounds.Top); y += 7)
                for (var x = Math.Max(0, (int)(webPixels.Left - bounds.Left) + 6); x < Math.Min(frame.Width, webPixels.Right - bounds.Left); x += 7)
                    colors.Add(frame.GetPixel(x, y).ToArgb());
            return colors.Count;
        }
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
        var market = Widget(app, "market");
        await Idle(app);
        Check(saved.Window is { ClickThrough: false, DimOnHover: false, AlwaysOnTop: true, OpacityPercent: 85 } &&
            saved.ScalePercent == 85 && PassesClicks(clock) == false && Alpha(clock) == 217 && system.IsLayoutLocked,
            $"Legacy settings must keep opacity, scale, pin and lock with both new options off. Saved: {saved.Window}, scale {saved.ScalePercent}, native alpha {Alpha(clock)}, pass through {PassesClicks(clock)}, locked {system.IsLayoutLocked}, contrast {SystemParameters.HighContrast}/{clock.ChromeAppearance.HighContrast}.");
        Point? fixtureCursor = null;
        using var tracker = new WidgetHoverTracker(() => fixtureCursor);
        tracker.Track(clock);
        Check(!tracker.IsSampling, "The default widget must not start cursor sampling.");

        await EnableOptions("clock");
        await EnableOptions("system");
        await EnableOptions("market");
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
        fixtureCursor = client;
        tracker.UpdateAt(client);
        Check(Alpha(clock) == 140 && GetAncestor(NativeHit(client), 2) == behind.Handle,
            "Hover must dim relative to saved opacity while click-through remains active.");
        controller.ThemeResources.Apply(WidgetTheme.Calm, "sky", WidgetThemeChecks.FixtureFont);
        await Idle(app);
        Check(controller.ThemeResources.EffectiveAccent == "sky" && Alpha(clock) == 140 && PassesClicks(clock) &&
            GetAncestor(NativeHit(client), 2) == behind.Handle && clock.Topmost,
            $"Appearance changes must preserve hover dim, native hit pass-through and pin (accent {controller.ThemeResources.EffectiveAccent}, alpha {Alpha(clock)}, pass-through {PassesClicks(clock)}, pin {clock.Topmost}).");
        fixtureCursor = null;
        tracker.UpdateAt(new(bounds.Left - 20, bounds.Top - 20));
        Check(Alpha(clock) == 217, "Leaving the widget must restore the saved opacity.");
        tracker.UpdateAt(client);
        SendMessage(Handle(clock), 0x007E, 0, 0); // WM_DISPLAYCHANGE
        await Idle(app);
        Check(Alpha(clock) == 217, "A display change must clear the temporary dim.");

        controller.ActivatePanel("main");
        await Idle(app);
        Click(Visuals<Button>(manager).Single(button => Equals(button.Content, "배치 편집")));
        Check(clock.IsEditingLayout && system.IsEditingLayout && market.IsEditingLayout && !PassesClicks(clock) &&
            !PassesClicks(system) && !PassesClicks(market) && GetAncestor(NativeHit(client), 2) == Handle(clock),
            "Management edit must recover native pointer input even if all widgets pass clicks through.");
        var original = clock.WidgetBounds;
        var receiver = FindWindowEx(-3, 0, null, "ProPig.WidgetVisibilityHotkey");
        Check(receiver != 0, "The shortcut receiver must exist during layout editing.");
        var clockHandle = Handle(clock);
        SetCapture(clockHandle);
        try
        {
            Check(GetCapture() == clockHandle, "The fixture must hold a native widget capture while moving the draft.");
            clock.Left += 25;
            SendMessage(receiver, 0x0312, 1, 0);
            Check(clock.IsVisible && system.IsVisible && market.IsVisible && clock.IsEditingLayout && GetCapture() == clockHandle,
                "The group shortcut must leave the edited windows and drag capture in place.");
            Check(!controller.GroupVisibilityAction().Enabled, "The corresponding tray action must be disabled during editing.");
        }
        finally { ReleaseCapture(); }
        manager.Close();
        Check(clock.WidgetBounds == original && !clock.IsEditingLayout && PassesClicks(clock) && PassesClicks(system) && PassesClicks(market),
            "Closing the manager must cancel the draft and restore every click-through preference.");

        controller.ActivatePanel("main");
        ProPigWindow.WidgetSettingsCommand.Execute(null, clock);
        await Idle(app);
        var ownedSettings = Settings(app);
        Check(ReferenceEquals(ownedSettings.Owner, clock), "The group visibility fixture must include settings owned by a widget.");
        market.Hide();
        clock.SetWidgetCollapsed(true);
        system.WindowState = WindowState.Minimized;
        await Idle(app);
        var storedBounds = clock.WidgetBounds;
        controller.ThemeResources.Apply(WidgetTheme.NeonGlass, "rose", WidgetThemeChecks.FixtureFont);
        await Idle(app);
        Check(clock.IsWidgetCollapsed && clock.WidgetBounds == storedBounds && clock.Topmost && PassesClicks(clock) &&
            system.WindowState == WindowState.Minimized && controller.ThemeResources.EffectiveAccent == "rose",
            $"Appearance must preserve folded and minimized windows (clock folded {clock.IsWidgetCollapsed}, bounds {storedBounds} to {clock.WidgetBounds}, pin {clock.Topmost}, pass-through {PassesClicks(clock)}, system {system.WindowState}, accent {controller.ThemeResources.EffectiveAccent}).");
        var foreground = GetFocus();
        var login = Visuals<Button>(manager).Single(button => Equals(button.Content, "ProPig Google 로그인"));
        Check(controller.GroupVisibilityAction().Enabled && controller.GroupVisibilityAction().Label.Contains(WidgetVisibilityHotkey.Shortcut) &&
            !controller.GroupVisibilityAction().Label.Contains("사용 중"), "The default shortcut must register and appear in the tray label.");
        SendMessage(receiver, 0x0312, 1, 0);
        Check(!clock.IsVisible && !system.IsVisible && !market.IsVisible && manager.IsVisible && login.IsVisible && ownedSettings.IsVisible && !tracker.IsSampling,
            "The hotkey must hide only visible desktop widgets, stop cursor sampling and leave main and settings windows visible.");
        SendMessage(receiver, 0x0312, 1, 0);
        Check(clock.IsVisible && clock.IsWidgetCollapsed && clock.WidgetBounds == storedBounds && PassesClicks(clock) &&
            system.IsVisible && system.WindowState == WindowState.Minimized && system.IsLayoutLocked && !market.IsVisible && GetFocus() == foreground,
            $"Restoring the group must preserve masking, position, fold, minimize, lock and focus. Clock {clock.IsVisible}/{clock.IsWidgetCollapsed}/{clock.WidgetBounds == storedBounds}/{PassesClicks(clock)}, system {system.IsVisible}/{system.WindowState}/{system.IsLayoutLocked}, market {market.IsVisible}, focus {GetFocus() == foreground}.");

        controller.ToggleWidgetVisibility();
        system.RequestClose();
        await Idle(app);
        controller.EditWidgetsFromTray();
        await Idle(app);
        Check(clock.IsVisible && clock.IsEditingLayout && !PassesClicks(clock) && !app.Windows.OfType<Window>().Contains(system) && !market.IsVisible,
            $"Editing from a hidden group must recover only its remaining windows. Clock {clock.IsVisible}/{clock.IsEditingLayout}/{PassesClicks(clock)}, system in session {app.Windows.OfType<Window>().Contains(system)}, market {market.IsVisible}.");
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
    private static string Title(string id) => $"그뚠뎃 {WidgetEntry.ById(id)!.WindowName} 위젯";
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
    [DllImport("user32.dll")] private static extern nint GetCapture();
    [DllImport("user32.dll")] private static extern nint SetCapture(nint window);
    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(nint hwnd, int index);
    [DllImport("user32.dll")] private static extern bool GetLayeredWindowAttributes(nint hwnd, out uint color, out byte alpha, out uint flags);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint SendMessage(nint hwnd, uint message, nint w, nint l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint FindWindowEx(nint parent, nint after, string? className, string title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint CreateWindowEx(int extendedStyle, string className,
        string text, int style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint data);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(nint window);
    [DllImport("user32.dll")] private static extern bool ScreenToClient(nint window, ref NativePoint point);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool PostMessage(nint window, uint message, nint w, nint l);
    [DllImport("user32.dll")] private static extern bool PrintWindow(nint window, nint dc, uint flags);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint window, int attribute, out int value, int size);
}
