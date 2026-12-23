using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using ProPig.Habits;

internal static class WindowsControlChecks
{
    private const string Firestore = "http://127.0.0.1:8191";
    private const string Auth = "http://127.0.0.1:19174";
    private const string DefaultProject = "demo-propig-devices";

    internal static void Run(string root)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            HabitApp.EnablePerMonitorDpi();
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.Resources.MergedDictionaries.Add(new() { Source = new("pack://application:,,,/ProPig.Habits;component/HabitTheme.xaml") });
            app.Startup += async (_, _) =>
            {
                try { await Exercise(app, root); }
                catch (Exception error) { failure = error; }
                finally { app.Shutdown(); }
            };
            app.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        if (!thread.Join(TimeSpan.FromMinutes(3))) throw new TimeoutException("Windows request fixture timed out.");
        if (failure != null) throw new InvalidOperationException("Windows request fixture failed.", failure);
    }

    private static async Task Exercise(Application app, string root)
    {
        HttpClient.DefaultProxy = new WebProxy("http://127.0.0.1:1");
        var settings = JsonNode.Parse(File.ReadAllText(Path.Combine(root, "session.fixture.json")))!.AsObject();
        var uid = (string)settings["uid"]!;
        var refresh = (string)settings["refresh"]!;
        var id = Guid.ParseExact((string)settings["device"]!, "N");
        // The browser round trip shares the web app's local demo project; only demo-* projects are accepted.
        var project = (string?)settings["project"] ?? DefaultProject;
        if (!System.Text.RegularExpressions.Regex.IsMatch(project, "^demo-[a-z0-9-]{1,40}$"))
            throw new InvalidOperationException("Fixture project must be a demo-* emulator project.");
        // The launcher test uses a local Firestore mock user, never an Auth account.
        var launcher = (string?)settings["launcherMock"] is { Length: > 0 };
        if (launcher && (!DesktopLayerChecks.OnFixtureDesktop() || project != "demo-propig-launcher" ||
            uid != "fixture-launcher" || !Path.GetFileName(root).StartsWith("geuttun-launcher-", StringComparison.Ordinal) ||
            !string.Equals(Path.GetDirectoryName(Path.GetFullPath(root)), Path.TrimEndingDirectorySeparator(Path.GetTempPath()),
                StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("An isolated launcher desktop and synthetic profile are required.");
        var catalog = launcher ? DesktopWidgetCatalog.Windows : LegacyWidgetFixtures.Catalog;
        var widget = launcher ? WidgetEntry.QuickLauncher.Id : "calendar";
        var database = "projects/" + project + "/databases/pppp";
        var profile = Path.Combine(root, "profile");
        Directory.CreateDirectory(profile);
        using var wire = new Wire();
        using var http = new HttpClient(wire) { Timeout = TimeSpan.FromSeconds(10) };
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        var cancel = deadline.Token;

        string? detached = null, replacement = null;
        HabitApp? controller = null;
        controller = new HabitApp(profile,
            runWindowsControls: async (_, guard, run, ct) =>
            {
                var token = await Get<FirebaseHabits>(controller!, "firebase").WidgetTokenAsync(null, guard, ct);
                try { await run(new WindowsControlRest(http, Firestore, database, token, guard, ct)); }
                catch (Exception error) { Console.Error.WriteLine(error); throw; }
            },
            refreshResponse: (token, ct) => launcher
                ? Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(JsonSerializer.Serialize(new
                    {
                        user_id = uid, id_token = (string)settings["launcherMock"]!, refresh_token = token, expires_in = "3600",
                    })),
                })
                : http.PostAsync(Auth + "/securetoken.googleapis.com/v1/token?key=demo-key",
                    new FormUrlEncodedContent(new Dictionary<string, string> { ["grant_type"] = "refresh_token", ["refresh_token"] = token }), ct),
            readControlMonitors: () => ProPigWindow.WidgetMonitors(identifyDisplays: true)
                .Where(screen => detached != DeviceRegistry.MonitorId(screen.Device))
                .Select(screen => replacement == DeviceRegistry.MonitorId(screen.Device)
                    ? screen with { StableId = "fixture-replacement-monitor" } : screen).ToArray(),
            // The script triggers each flush, so timer callbacks must not mix in additional reads.
            deviceRegistryClock: new DeviceRegistryChecks.ManualClock(), widgetCatalog: catalog);
        var firebase = Get<FirebaseHabits>(controller, "firebase");
        var store = Get<WidgetLayoutStore>(controller, "layoutStore");
        var first = !File.Exists(Path.Combine(profile, "widget-state.json"));
        Set(controller, "choices", store.Preferences(choices =>
        {
            choices.PcDevices[uid] = new PcDeviceLink { Id = id, Alias = (string?)settings["alias"] };
            if (first) { choices.Theme = WidgetTheme.Minimal; choices.AccentId = "rose"; }
        }));
        if (first) store.ReadOrUpdate(layout => layout.SetOpen(widget, uid, true));
        await SignIn();
        typeof(HabitApp).GetProperty("SessionRestored", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(controller, true);
        Invoke(controller, "RestoreWindowsControlScope");
        OpenSavedWindows();
        if (launcher)
        {
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Check(Find(widget) is { IsVisible: true, HasLauncherDock: true }, "Native launcher opened on fixture desktop.");
        }
        var registry = (DeviceRegistry)typeof(HabitApp).GetProperty("Devices", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(controller)!;
        RunPlanning();
        var sequence = int.Parse((string)settings["sequence"]!, System.Globalization.CultureInfo.InvariantCulture);
        Output("ready-" + sequence, Snapshot(registry));

        while (true)
        {
            var commandFile = Path.Combine(root, "command-" + sequence + ".json");
            while (!File.Exists(commandFile)) await Task.Delay(30, cancel);
            var command = JsonNode.Parse(await File.ReadAllTextAsync(commandFile, cancel))!.AsObject();
            var mode = (string)command["mode"]!;
            if (mode == "stop")
            {
                Output("result-" + sequence, Snapshot(registry));
                break;
            }
            wire.Offline = mode == "offline";
            wire.LoseResult = mode == "lose";
            wire.DropBeforeResult = mode == "before-commit";
            wire.AfterResult = mode == "relogin" ? SignIn : null;
            detached = (string?)command["detached"];
            replacement = (string?)command["replacement"];
            wire.ReadCalls = wire.WidgetLists = wire.DisplayLists = 0;
            if (mode == "repair-drift")
            {
                var report = Get<WindowsControlReport>(controller, "lastWindowsControlReport");
                // Backdate the full report without changing the emulator's request timestamps.
                var elapsed = 30 * 60 * Stopwatch.Frequency;
                Set(controller, "lastWindowsControlReport", report with { ReconciledAt = report.ReconciledAt - elapsed });
            }
            if (mode == "edit")
            {
                var window = Find(widget)!;
                window.Left += 49;
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            }
            await registry.FlushAsync();
            if (mode is not ("offline" or "before-commit" or "lose" or "relogin") && registry.LastError != null)
                throw new IOException(registry.LastError);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Output("result-" + sequence, Snapshot(registry));
            sequence++;
        }

        Set(controller, "exiting", true);
        foreach (var window in app.Windows.OfType<Window>().ToArray()) window.Close();

        async Task SignIn()
        {
            firebase.SignOut();
            var plain = JsonSerializer.SerializeToUtf8Bytes(new Session(uid, refresh));
            try
            {
                File.WriteAllBytes(Path.Combine(profile, "session.bin"),
                    ProtectedData.Protect(plain, null, DataProtectionScope.CurrentUser));
            }
            finally { CryptographicOperations.ZeroMemory(plain); }
            Check(await firebase.RestoreAsync() && firebase.Uid == uid, "Synthetic Windows Auth session restored.");
        }

        void OpenSavedWindows()
        {
            foreach (var entry in catalog.ToRestore(store.ReadOrUpdate(), uid).ToArray())
                Invoke(controller, "OpenManagedWidget", entry, true, false);
        }

        ProPigWindow? Find(string id) => Get<Dictionary<DesktopSurface, Window>>(controller, "desktopWidgets")
            .GetValueOrDefault(WidgetEntry.ById(id)!.Surface!.Value) as ProPigWindow;

        object Snapshot(DeviceRegistry registry)
        {
            var layout = store.ReadOrUpdate();
            var window = Find(widget);
            var placement = layout.FindPlacement(uid, widget);
            var pixels = window == null ? Rect.Empty : ProPigWindow.WidgetScreenBounds(window);
            var alpha = window == null ? null : Alpha(window);
            return new
            {
                controller = registry.LastError,
                reads = new { calls = wire.ReadCalls, widgetLists = wire.WidgetLists, displayLists = wire.DisplayLists },
                pending = layout.ControlState(uid)?.Pending?.RequestId,
                deviceTheme = layout.ControlState(uid)?.DeviceTheme,
                accountTheme = layout.ControlState(uid)?.AccountTheme,
                calendarOpen = !launcher && window != null, topmost = window?.Topmost, locked = window?.IsLayoutLocked, dark = window?.ChromeAppearance.IsDark,
                launcherOpen = window is { HasLauncherDock: true, IsVisible: true }, zoom = window?.LauncherZoom,
                dpi = window == null ? (double?)null : VisualTreeHelper.GetDpi(window).DpiScaleX,
                dropHint = launcher && window != null && Get<bool>(Get<QuickLauncherView>(controller, "searchLauncher"), "showDropHint"),
                pixels = pixels.IsEmpty ? null : new double[] { pixels.X, pixels.Y, pixels.Width, pixels.Height },
                opacity = placement?.Window.OpacityPercent, alpha,
                accent = (window?.TryFindResource("HabitMint") as SolidColorBrush)?.Color.ToString(),
                theme = placement?.ControlTheme, copy = placement?.Width == null ? null : DeviceRegistry.Copy(widget, placement),
            };
        }

        void Output(string name, object value)
        {
            var path = Path.Combine(root, name + ".json");
            File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(value));
            File.Move(path + ".tmp", path, overwrite: true);
        }
    }

    // Fixture only: get the host's real scope, window and existing 60-second registration scheduler.
    private static T Get<T>(object value, string field) =>
        (T)value.GetType().GetField(field, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(value)!;
    private static void Set(object value, string field, object content) =>
        value.GetType().GetField(field, BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(value, content);
    private static void Invoke(object value, string method, params object[] args) =>
        value.GetType().GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(value, args);

    private static byte? Alpha(Window window) => GetLayeredWindowAttributes(new WindowInteropHelper(window).Handle, out _, out var alpha, out _)
        ? alpha : null;

    [DllImport("user32.dll")]
    private static extern bool GetLayeredWindowAttributes(nint hwnd, out uint key, out byte alpha, out uint flags);

    internal static void RunPlanning()
    {
        var displays = ControlDisplay.Collect("fixture", [
            new(1, @"\\.\DISPLAY1", new(0, 0, 1920, 1080), new(0, 36, 1920, 1044), 1, true),
            new(2, @"\\.\DISPLAY2", new(-1920, 0, 1920, 1080), new(-1880, 0, 1880, 1040), 1.25, false),
            new(3, @"\\.\DISPLAY3", new(0, -1200, 1920, 1200), new(0, -1200, 1920, 1160), 1.5, false),
        ]);
        var layout = new DesktopLayout();
        const string owner = "fixture";
        layout.SetOpen("clock", owner, true);
        var current = layout.Placement("clock");
        current.Width = 360; current.Height = 300;
        current.MonitorAnchor = new(@"\\.\DISPLAY1", 40, 50);
        var copy = DeviceRegistry.Copy("clock", current);
        var device = new ControlDocument("pc", "", "", new() { ["createdAt"] = "2026-01-01T00:00:00Z" });
        var copies = new Dictionary<string, ControlDocument> { ["clock"] = new("clock", "", "", WindowsControlPlanning.CopyFields(copy, 1)) };
        WindowsControlPlan Build(JsonObject changes, IReadOnlyList<ControlDisplay> screenSet) =>
            WindowsControlPlanning.Build(new("id", "", "", new()
            {
                ["target"] = "widget", ["widgetId"] = "clock", ["baseVersion"] = 1, ["changes"] = changes,
            }), device, copies, layout, owner, screenSet, false, true, catalog: LegacyWidgetFixtures.Catalog);
        var moved = Build(new() { ["monitor"] = "DISPLAY2", ["x"] = 140, ["y"] = 80, ["opacity"] = 25 }, displays);
        var bounds = moved.Placements["clock"];
        Check(bounds.Left == -1364 && bounds.Top == 80 && bounds.Width == 360 && bounds.Window.OpacityPercent == 25,
            "125% monitor work-area DIPs map to -1705,100 physical pixels.");
        var absolute = Build(new() { ["monitor"] = null, ["x"] = -1705, ["y"] = 100, ["width"] = 450, ["height"] = 375 }, displays);
        Check(absolute.Placements["clock"].ControlAbsolute == new ControlAbsolute(-1705, 100, 450, 375), "Null monitor retains primary-DPI absolute coordinates.");
        Reject(() => Build(new() { ["opacity"] = 25, ["monitor"] = "DISPLAY2" }, [displays[0], displays[2]]), "invalid");
        Reject(() => Build(new() { ["opacity"] = 25, ["items"] = new JsonArray("fixture-unknown-item") }, displays), "invalid");
        Check(current.Window.OpacityPercent == 100 && DeviceRegistry.Copy("clock", current).Monitor == "DISPLAY1",
            "A bad field leaves the original local placement intact.");
        // Presets saved while habit stats/manage/manual were separate windows place the one habit tracker window.
        ControlDocument Row(string type, double x) => new(type, "", "", new()
        {
            ["type"] = type, ["monitorSlot"] = 0, ["options"] = new JsonObject(),
            ["rect"] = new JsonObject { ["x"] = x, ["y"] = 0.1, ["width"] = 0.3, ["height"] = 0.4 },
        });
        WindowsControlPlan ApplyPreset(params ControlDocument[] rows) => BuildPreset(LegacyWidgetFixtures.Catalog, rows);
        WindowsControlPlan BuildPreset(DesktopWidgetCatalog catalog, params ControlDocument[] rows) =>
            WindowsControlPlanning.Build(new("preset", "", "", new()
            {
                ["target"] = "device", ["baseVersion"] = 0, ["changes"] = new JsonObject
                {
                    ["presetId"] = "preset-1", ["presetGeneration"] = "generation-0001", ["presetVersion"] = 1,
                },
            }), device, copies, layout, owner, displays, false, true, rows, catalog);
        var currentCatalog = DesktopWidgetCatalog.Windows;
        Reject(() => BuildPreset(currentCatalog, Row("clock", 0.1)), "unsupported");
        var two = BuildPreset(currentCatalog, Row("clock", 0.1), Row("quick-launcher", 0.3), Row("geuttun-xl", 0.5));
        Check(two.Placements.Count == 2 && two.Open!.Order().SequenceEqual(["geuttun-xl", "quick-launcher"]) &&
            !two.Versions.ContainsKey("clock") &&
            two.Placements["quick-launcher"].Width == ProPigWindow.LauncherBaseSize().Width,
            "A mixed preset only touches the two installed windows and fits the native launcher.");
        var today = Row("habit", 0.1);
        today.Fields["options"] = new JsonObject { ["items"] = new JsonArray("progress", "habit-completed"),
            ["locked"] = true, ["opacity"] = 75 };
        var legacyHabit = ApplyPreset(Row("habit-stats", 0.5), today);
        Check(legacyHabit.Open is ["habit-daily"] && legacyHabit.Placements.Keys.Single() == "habit-daily" &&
            legacyHabit.Placements["habit-daily"].Left == ApplyPreset(Row("habit-daily", 0.1)).Placements["habit-daily"].Left &&
            legacyHabit.Placements["habit-daily"].Window is { LockPosition: true, OpacityPercent: 75 } &&
            legacyHabit.Placements["habit-daily"].IsVisible("metadata"),
            "A preset with former habit windows places the habit tracker once.");
        var ownHabit = ApplyPreset(today, Row("habit-daily", 0.5));
        Check(ownHabit.Open is ["habit-daily"] &&
            ownHabit.Placements["habit-daily"].Left == ApplyPreset(Row("habit-daily", 0.5)).Placements["habit-daily"].Left &&
            !ownHabit.Placements["habit-daily"].Window.LockPosition,
            "The habit tracker's own preset row wins over a former habit window.");
        Reject(() => ApplyPreset(Row("habit-daily", 0.1), Row("habit-daily", 0.5)), "invalid");

        var habitPlacement = new DesktopWidgetPlacement { Width = 400, Height = 500 };
        layout.SetOpen("habit-daily", owner, true);
        layout.SetRemotePlacement(owner, "habit-daily", habitPlacement);
        foreach (var id in new[] { "habit", "habit-daily" })
            copies[id] = new(id, "", "", WindowsControlPlanning.CopyFields(DeviceRegistry.Copy(id, habitPlacement), 1));
        WindowsControlPlan WidgetPlan(string id, DesktopWidgetCatalog? catalog = null) => WindowsControlPlanning.Build(new("id", "", "", new()
        {
            ["target"] = "widget", ["widgetId"] = id, ["baseVersion"] = 1, ["changes"] = new JsonObject { ["opacity"] = 75 },
        }), device, copies, layout, owner, displays, false, true, catalog: catalog ?? LegacyWidgetFixtures.Catalog);
        Reject(() => WidgetPlan("clock", currentCatalog), "unsupported");
        Reject(() => WidgetPlan("habit"), "conflict");
        Reject(() => WidgetPlan("bucket"), "unsupported");
        Check(WidgetPlan("habit-daily").Placements["habit-daily"].Window.OpacityPercent == 75 &&
            habitPlacement.Window.OpacityPercent == 100, "An obsolete copy cannot modify the current tracker at the same version.");
        var retiredCopy = DeviceRegistry.Copy("bucket", habitPlacement);
        copies["bucket"] = new("bucket", "", "", WindowsControlPlanning.CopyFields(retiredCopy, 4));
        var retiredPreset = ApplyPreset(Row("bucket", 0.1), Row("habit-daily", 0.5), Row("clock", 0.2));
        Check(retiredPreset.Open!.ToHashSet().SetEquals(["clock", "habit-daily"]) &&
            !retiredPreset.Placements.ContainsKey("bucket") && retiredPreset.Versions["bucket"] == 4 &&
            retiredPreset.Versions["habit"] == 1,
            "A mixed preset keeps its current widgets and atomically removes versioned old copies.");
        Reject(() => ApplyPreset(Row("bucket", 0.1)), "unsupported");
        Console.WriteLine("PASS Windows mixed DPI, absolute coordinates, removed display, retired widget requests and legacy presets.");

        var launcher = WidgetEntry.QuickLauncher.Id;
        var compact = new DesktopLayout();
        compact.SetOpen(launcher, owner, true);
        var original = compact.Placement(launcher);
        original.Width = 44;
        original.Height = 187;
        original.MonitorAnchor = new(@"\\.\DISPLAY1", 20, 20);
        var launcherCopies = new Dictionary<string, ControlDocument>
        {
            [launcher] = new(launcher, "", "", WindowsControlPlanning.CopyFields(DeviceRegistry.Copy(launcher, original), 1)),
        };
        DesktopWidgetPlacement PlaceLauncher(JsonObject changes) =>
            WindowsControlPlanning.Build(new("move", "", "", new()
            {
                ["target"] = "widget", ["widgetId"] = launcher, ["baseVersion"] = 1, ["changes"] = changes,
            }), device, launcherCopies, compact, owner, displays, false, true).Placements[launcher];
        var left = PlaceLauncher(new() { ["monitor"] = "DISPLAY2", ["x"] = 140, ["y"] = 80 });
        Check(left.Left == -1364 && left.Top == 80 && left.Width == 44 && left.Height == 187.2,
            "Launcher move to the 125% screen is -1705,100 and 55 x 234 pixels.");
        var above = PlaceLauncher(new() { ["monitor"] = "DISPLAY3", ["x"] = 20, ["y"] = 20 });
        Check(above.Left == 20 && above.Top == -780 && above.Width == 44 && above.Height == 280 / 1.5,
            "Launcher on the upper 150% screen rounds half pixels to even.");
        var virtualDesktop = PlaceLauncher(new()
            { ["monitor"] = null, ["x"] = -1705, ["y"] = 100, ["width"] = 55, ["height"] = 234 });
        Check(virtualDesktop.ControlAbsolute == new ControlAbsolute(-1705, 100, 55, 234),
            "Launcher absolute placement uses primary DIP across the 125% boundary.");
        Reject(() => PlaceLauncher(new() { ["monitor"] = "DISPLAY99" }), "invalid");
        Console.WriteLine("PASS launcher placement on synthetic 100/125/150% monitors and missing monitor.");
    }

    private static void Reject(Action action, string reason)
    {
        try { action(); }
        catch (ControlRejected problem) when (problem.Reason == reason) { return; }
        throw new InvalidOperationException("Expected rejection: " + reason);
    }

    private static void Check(bool result, string detail)
    {
        if (!result) throw new InvalidOperationException(detail);
    }

    private sealed class Wire() : DelegatingHandler(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false })
    {
        internal bool Offline, LoseResult, DropBeforeResult;
        internal int ReadCalls, WidgetLists, DisplayLists;
        internal Func<Task>? AfterResult;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            if (request.RequestUri is not { Scheme: "http", Host: "127.0.0.1", Port: 8191 or 19174 })
                throw new InvalidOperationException("Only isolated fixture endpoints are allowed.");
            var path = request.RequestUri.AbsolutePath;
            if (request.Method == HttpMethod.Get)
            {
                ReadCalls++;
                if (path.EndsWith("/widgets", StringComparison.Ordinal)) WidgetLists++;
                if (path.EndsWith("/displays", StringComparison.Ordinal)) DisplayLists++;
            }
            else if (path.EndsWith(":runQuery", StringComparison.Ordinal) || path.EndsWith(":batchGet", StringComparison.Ordinal))
                ReadCalls++;
            if (Offline) throw new HttpRequestException("fixture offline");
            var apply = path.EndsWith(":commit", StringComparison.Ordinal) && request.Content != null &&
                (await request.Content.ReadAsStringAsync(cancel)).Contains("\"stringValue\":\"applied\"", StringComparison.Ordinal);
            if (apply && DropBeforeResult) throw new HttpRequestException("fixture broke the connection before committing");
            var result = await base.SendAsync(request, cancel);
            if (apply && result.IsSuccessStatusCode)
            {
                if (AfterResult is { } relogin)
                {
                    AfterResult = null;
                    await relogin();
                }
                if (LoseResult)
                {
                    LoseResult = false;
                    result.Dispose();
                    throw new HttpRequestException("fixture lost an accepted response");
                }
            }
            return result;
        }
    }
}
