using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using ProPig.Habits;

// 그뚠 device registry: guests upload nothing, layout bursts are debounced, heartbeats and offline retries,
// and the Firestore commit never carries tokens, file paths, key URLs, serial numbers or memo text.
internal static class DeviceRegistryChecks
{
    private const string Database = "projects/demo-propig-devices/databases/pppp";

    internal sealed class ManualClock : TimeProvider
    {
        private readonly List<ManualTimer> timers = [];
        internal DateTimeOffset Now = new(2026, 12, 2, 0, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new ManualTimer(this, callback, state, Now + dueTime);
            timers.Add(timer);
            return timer;
        }
        internal void Advance(TimeSpan by)
        {
            Now += by;
            foreach (var timer in timers.Where(timer => !timer.Disposed && timer.Due <= Now).ToArray())
            {
                timer.Disposed = true;
                timer.Callback(timer.State);
            }
        }
        internal int Active => timers.Count(timer => !timer.Disposed);

        private sealed class ManualTimer(ManualClock owner, TimerCallback callback, object? state, DateTimeOffset due) : ITimer
        {
            internal TimerCallback Callback => callback;
            internal object? State => state;
            internal DateTimeOffset Due { get; private set; } = due;
            internal bool Disposed;
            public bool Change(TimeSpan dueTime, TimeSpan period) { Due = owner.Now + dueTime; return !Disposed; }
            public void Dispose() => Disposed = true;
            public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
        }
    }

    private static void Check(bool condition, string description)
    {
        if (!condition) throw new InvalidOperationException(description);
    }

    internal static async Task Run()
    {
        await CheckScheduling();
        CheckPayloadSafety();
        CheckCommitShape();
        Console.WriteLine("PASS device registry: guest stays local, debounced widget copies, heartbeat, offline retry and allow-listed fields.");
    }

    private static DesktopLayout Layout(string uid, params (string Id, double X)[] widgets)
    {
        var layout = new DesktopLayout();
        foreach (var (id, x) in widgets)
        {
            layout.SetOpen(id, uid, true);
            var placement = layout.Placement(id);
            placement.MonitorAnchor = new(@"\\.\DISPLAY2", x, 40);
            placement.Width = 320;
            placement.Height = 200;
            placement.Window = new(AlwaysOnTop: id == "system", LockPosition: true, OpacityPercent: 85);
        }
        return layout;
    }

    private static async Task CheckScheduling()
    {
        var clock = new ManualClock();
        string? account = null;
        var uploads = new List<DeviceUpload>();
        var offline = false;
        var layout = Layout("member", ("geuttun-xl", 10));
        var registry = new DeviceRegistry(() => account, uid => "0123456789abcdef0123456789abcdef",
            _ => new DeviceReport("TEST-PC", "1.4.4.0", "Windows 10.0.26100", DeviceRegistry.Capabilities),
            uid => DeviceRegistry.ReadWidgets(layout, uid),
            (job, _) =>
            {
                if (offline) throw new HttpRequestException("offline");
                uploads.Add(job);
                return Task.CompletedTask;
            }, CancellationToken.None, clock);

        // Guests never upload, even after layout changes and heartbeats.
        registry.LayoutChanged();
        Check(clock.Active == 0 && !registry.DebouncePending, "A guest layout change must not schedule an upload.");
        await registry.Tick();
        await registry.FlushAsync();
        clock.Advance(TimeSpan.FromMinutes(5));
        await registry.Tick();
        Check(uploads.Count == 0, "A guest must not upload a device or widget copy.");

        // First signed-in tick registers the device with its current widgets.
        account = "member";
        await registry.Tick();
        Check(uploads is [{ WidgetsChanged: true, Widgets.Count: 1 }] && uploads[0].Account == "member", "Sign-in registers the device with its widget copies.");
        await registry.Tick();
        Check(uploads.Count == 1, "A heartbeat is not repeated inside its interval.");

        // A burst of layout changes is uploaded once after the quiet period.
        for (var i = 0; i < 4; i++)
        {
            registry.LayoutChanged();
            clock.Advance(TimeSpan.FromSeconds(1));
            await registry.Tick(); // The pending debounce owns the next upload.
        }
        Check(uploads.Count == 1 && registry.DebouncePending, "Layout changes wait for the debounce period.");
        layout = Layout("member", ("geuttun-xl", 10), ("quick-launcher", 400));
        clock.Advance(DeviceRegistry.Debounce);
        await Task.Yield();
        Check(uploads.Count == 2 && uploads[1] is { WidgetsChanged: true, Widgets.Count: 2 } && !registry.DebouncePending,
            "One upload carries the latest widget copies after the burst.");

        // Heartbeat after the interval refreshes lastSeenAt only.
        clock.Advance(DeviceRegistry.Heartbeat);
        await registry.Tick();
        Check(uploads.Count == 3 && uploads[2] is { WidgetsChanged: false, Widgets.Count: 2 },
            "The heartbeat carries the current copies but does not ask to rewrite them.");

        // Offline: the change stays pending and is sent on the next connected tick.
        offline = true;
        registry.LayoutChanged();
        clock.Advance(DeviceRegistry.Debounce);
        await Task.Yield();
        Check(uploads.Count == 3 && registry.LastError != null, "An offline upload reports the failure.");
        await registry.Tick();
        Check(uploads.Count == 3, "Retries wait for the connection.");
        offline = false;
        await registry.Tick();
        Check(uploads.Count == 4 && uploads[3] is { WidgetsChanged: true, Widgets.Count: 2 } && registry.LastError == null,
            "The pending widget copy is uploaded once the PC is online again.");

        // Signing out stops uploads; another account gets its own full report.
        account = null;
        registry.LayoutChanged();
        clock.Advance(DeviceRegistry.Heartbeat);
        await registry.Tick();
        Check(uploads.Count == 4, "Signing out stops device uploads.");
        account = "second";
        layout = Layout("second", ("quick-launcher", 0), ("todo-planner", 90));
        await registry.Tick();
        Check(uploads.Count == 5 && uploads[4] is { Account: "second", WidgetsChanged: true, Widgets: [{ Id: "quick-launcher" }] },
            "Another account receives only its own current widget copies.");
    }

    private static void CheckPayloadSafety()
    {
        const string secretPath = @"C:\Users\fixture\Secret Projects\plan.txt";
        const string secretUrl = "https://private.example/key-target";
        var link = new PcDeviceLink
        {
            Alias = secretUrl, Share = true, TrustedViews = ["ai-panel"],
            CustomDock = [new PcDockCustom("custom-1", "도구", "app", secretPath)],
            ManualGemini = new("antigravity", "MANUAL", 10, 20, null, null, 1),
        };
        var report = DeviceRegistry.ReadReport(link);
        Check(report.Name == (DeviceRegistry.SafeText(Environment.MachineName, 64) ?? "Windows PC"),
            "An alias that looks like a URL falls back to the computer name.");
        Check(DeviceRegistry.ReadReport(new PcDeviceLink { Alias = "  거실 PC " }).Name == "거실 PC", "The PR #119 alias is the device name.");
        Check(DeviceRegistry.SafeText(@"\\server\share", 64) == null && DeviceRegistry.SafeText("D:/work", 64) == null,
            "UNC and drive paths are never sent as text.");

        var layout = Layout("member", ("clock", 12.345), ("memo-workspace", 0), ("todo-planner", 42));
        layout.ChangeMemo("member", "note-secret-id", MemoWindowChange.OpenExisting);
        layout.Placement("todo-planner").HiddenParts = ["progress"];
        var widgets = DeviceRegistry.ReadWidgets(layout, "member", LegacyWidgetFixtures.Catalog);
        Check(widgets.All(widget => widget.Monitor == "DISPLAY2"), "Only the display name of a monitor is uploaded.");
        Check(widgets.Single(widget => widget.Id == "memo-workspace").Items.SequenceEqual(["metadata"]) &&
            widgets.Single(widget => widget.Id == "todo-planner").Items.SequenceEqual(["summary"]),
            "Display items list visible parts by key.");
        Check(widgets.Single(widget => widget.Id == "clock").X == 12.3, "Positions are rounded DIPs.");

        var job = new DeviceUpload("member", "0123456789abcdef0123456789abcdef", report, widgets, true);
        var body = DeviceCommit.Build(Database, job, deviceExists: false, null).ToJsonString();
        foreach (var forbidden in new[] { "token", "Token", "refresh", "path\"", "filePath", "url", "Url", "serial", "Serial",
            "memoBody", "note-secret-id", "Secret Projects", "private.example", secretPath.Replace(@"\", @"\\"), @"\\\\.\\", "alias", "TrustedViews", "antigravity" })
        {
            Check(!body.Contains(forbidden, StringComparison.Ordinal), $"The device commit must not contain '{forbidden}'.");
        }
        using var parsed = JsonDocument.Parse(body);
        var allowedDevice = new[] { "schemaVersion", "kind", "reportedName", "appVersion", "osVersion", "capabilities", "widgetCount" };
        var allowedWidget = new[] { "schemaVersion", "kind", "monitor", "x", "y", "width", "height", "layer", "locked", "opacity", "scale", "items", "themeOverride", "version" };
        foreach (var write in parsed.RootElement.GetProperty("writes").EnumerateArray())
        {
            var update = write.GetProperty("update");
            var keys = update.GetProperty("fields").EnumerateObject().Select(field => field.Name).ToArray();
            var allowed = update.GetProperty("name").GetString()!.Contains("/widgets/", StringComparison.Ordinal) ? allowedWidget : allowedDevice;
            Check(keys.All(allowed.Contains), "Every uploaded field is on the allow-list: " + string.Join(',', keys.Except(allowed)));
        }
    }

    private static void CheckCommitShape()
    {
        var report = new DeviceReport("TEST-PC", "1.4.4.0", "Windows 10.0.26100", DeviceRegistry.Capabilities);
        var clock = DeviceRegistry.Copy("clock", Layout("member", ("clock", 10)).Placement("clock"));
        var system = DeviceRegistry.Copy("system", Layout("member", ("system", 30)).Placement("system"));
        var created = DeviceCommit.Build(Database, new("member", "0123456789abcdef0123456789abcdef", report, [clock, system], true), false, null);
        var writes = created["writes"]!.AsArray();
        Check(writes.Count == 3 && writes[0]!["currentDocument"]!["exists"]!.GetValue<bool>() == false &&
            writes[0]!["updateTransforms"]!.AsArray().Count == 2, "A new device sets createdAt and lastSeenAt from the server.");
        Check(writes[2]!["update"]!["fields"]!["layer"]!["stringValue"]!.GetValue<string>() == "topmost", "Always-on-top maps to the topmost layer.");

        var remote = new Dictionary<string, DeviceCommit.RemoteWidget>
        {
            ["clock"] = new(clock.Fingerprint, 3), ["system"] = new(system.Fingerprint, 1), ["bucket"] = new("old", 2),
        };
        var pair = DeviceRegistry.ReadWidgets(Layout("member", ("geuttun-xl", 0), ("clock", 50), ("quick-launcher", 120)), "member");
        var live = new DeviceUpload("member", "0123456789abcdef0123456789abcdef", report, pair, true);
        Check(pair.Select(row => row.Id).Order().SequenceEqual(["geuttun-xl", "quick-launcher"]) &&
            DeviceCommit.Build(Database, live, true, remote)["writes"]!.AsArray().All(write => write!["delete"] == null),
            "The new app syncs only the installed pair and does not delete retired widget data.");
        var moved = system with { X = 90 };
        var updated = DeviceCommit.Build(Database, new("member", "0123456789abcdef0123456789abcdef", report, [clock, moved], true), true, remote, LegacyWidgetFixtures.Catalog);
        var updates = updated["writes"]!.AsArray();
        var mask = updates[0]!["updateMask"]!["fieldPaths"]!.AsArray().Select(path => path!.GetValue<string>()).ToArray();
        Check(!mask.Contains("displayName") && !mask.Contains("createdAt") && updates[0]!["updateTransforms"]!.AsArray().Count == 1,
            "A known device keeps the web display name and its creation time.");
        Check(updates.Count == 3 && updates[1]!["update"]!["name"]!.GetValue<string>().EndsWith("/widgets/system", StringComparison.Ordinal) &&
            updates[1]!["update"]!["fields"]!["version"]!["integerValue"]!.GetValue<string>() == "2",
            "Only the changed widget is rewritten with the next version.");
        Check(updates[2]!["delete"]!.GetValue<string>().EndsWith("/widgets/bucket", StringComparison.Ordinal), "Closed widgets are pruned.");
        var heartbeatJob = new DeviceUpload("member", "0123456789abcdef0123456789abcdef", report, [clock, system], false);
        var heartbeat = DeviceCommit.Build(Database, heartbeatJob, true, null);
        Check(heartbeat["writes"]!.AsArray().Count == 1 &&
            !heartbeat["writes"]![0]!["update"]!["fields"]!.AsObject().ContainsKey("widgetCount"),
            "A heartbeat leaves widget copies and the count untouched.");
        // Removed on the web while the app kept running: the next heartbeat registers again with every current widget.
        var restored = DeviceCommit.Build(Database, heartbeatJob, false, new Dictionary<string, DeviceCommit.RemoteWidget>());
        var restoredWrites = restored["writes"]!.AsArray();
        Check(DeviceCommit.SyncsWidgets(heartbeatJob, deviceExists: false) && !DeviceCommit.SyncsWidgets(heartbeatJob, deviceExists: true),
            "A missing device document forces a widget sync.");
        Check(restoredWrites.Count == 3 && restoredWrites[0]!["update"]!["fields"]!["widgetCount"]!["integerValue"]!.GetValue<string>() == "2" &&
            restoredWrites[0]!["updateTransforms"]!.AsArray().Count == 2 &&
            restoredWrites.Skip(1).All(write => write!["currentDocument"]!["exists"]!.GetValue<bool>() == false),
            "A heartbeat that finds no device document restores the device with all current widget copies.");

        Check(DeviceRegistry.MonitorId(@"\\.\DISPLAY12") == "DISPLAY12" && DeviceRegistry.MonitorId(@"\\?\C:\x") == "Cx" &&
            DeviceRegistry.MonitorId(null) == null, "Monitor identifiers are reduced to safe characters.");
    }

    /// <summary>
    /// Drives DeviceRegistry and the real REST uploader against a local Firestore emulator only:
    /// register, remove the entry the way the web does, then a plain heartbeat must restore the device and its widgets.
    /// </summary>
    internal static async Task RunEmulator(string host, string project)
    {
        if (!System.Text.RegularExpressions.Regex.IsMatch(host, @"^(127\.0\.0\.1|localhost):\d+$") || !project.StartsWith("demo-", StringComparison.Ordinal))
            throw new InvalidOperationException("Use a localhost emulator and a demo- project only.");
        var origin = "http://" + host;
        var database = $"projects/{project}/databases/pppp";
        var account = "registry-live-" + Guid.NewGuid().ToString("N")[..12];
        var deviceId = Guid.NewGuid().ToString("N");
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        var bearer = MockToken(account, project);
        var layout = Layout(account, ("clock", 10), ("system", 400));
        var clock = new ManualClock();
        var registry = new DeviceRegistry(() => account, _ => deviceId,
            _ => new DeviceReport("EMULATOR-PC", "1.4.4.0", "Windows 10.0.26100", DeviceRegistry.Capabilities),
            uid => DeviceRegistry.ReadWidgets(layout, uid, LegacyWidgetFixtures.Catalog),
            (job, cancel) => FirebaseHabits.WriteDeviceAsync(http, origin, database, bearer, job, () => true, cancel),
            CancellationToken.None, clock);
        var devicePath = $"{origin}/v1/{database}/documents/users/{account}/devices/{deviceId}";

        async Task<(bool Device, string[] Widgets)> Read(string token)
        {
            using var deviceRequest = new HttpRequestMessage(HttpMethod.Get, devicePath);
            deviceRequest.Headers.Authorization = new("Bearer", token);
            using var deviceResponse = await http.SendAsync(deviceRequest);
            if (deviceResponse.StatusCode == System.Net.HttpStatusCode.Forbidden) throw new UnauthorizedAccessException();
            using var listRequest = new HttpRequestMessage(HttpMethod.Get, devicePath + "/widgets");
            listRequest.Headers.Authorization = new("Bearer", token);
            using var listResponse = await http.SendAsync(listRequest);
            listResponse.EnsureSuccessStatusCode();
            using var list = JsonDocument.Parse(await listResponse.Content.ReadAsStringAsync());
            var ids = list.RootElement.TryGetProperty("documents", out var documents)
                ? documents.EnumerateArray().Select(item => item.GetProperty("name").GetString()![(item.GetProperty("name").GetString()!.LastIndexOf('/') + 1)..]).Order().ToArray()
                : [];
            return (deviceResponse.IsSuccessStatusCode, ids);
        }

        await registry.Tick();
        var registered = await Read(bearer);
        Check(registry.LastError == null && registered.Device && registered.Widgets.SequenceEqual(["clock", "system"]),
            "The live registry registers the device with its widget copies: " + registry.LastError);

        // The web removes the entry: children first, then the device (src/lib/geuttunDevices.ts removeDevice).
        foreach (var path in registered.Widgets.Select(id => $"{devicePath}/widgets/{id}").Append(devicePath))
        {
            using var delete = new HttpRequestMessage(HttpMethod.Delete, path);
            delete.Headers.Authorization = new("Bearer", bearer);
            (await http.SendAsync(delete)).EnsureSuccessStatusCode();
        }
        Check(await Read(bearer) is { Device: false, Widgets.Length: 0 }, "The web removal leaves nothing behind.");

        // No layout change on the PC. The next heartbeat finds no device document and restores everything.
        clock.Advance(DeviceRegistry.Heartbeat);
        await registry.Tick();
        var restored = await Read(bearer);
        Check(registry.LastError == null && restored.Device && restored.Widgets.SequenceEqual(["clock", "system"]),
            "A heartbeat after the web removal restores the device together with its current widgets.");

        var foreign = false;
        try { await Read(MockToken("registry-intruder", project)); } catch (UnauthorizedAccessException) { foreign = true; }
        Check(foreign, "Another account cannot read the device.");
        Console.WriteLine("PASS live emulator: register, web removal, heartbeat restores the device and both widget copies, other account denied.");
    }

    // The Firestore emulator accepts unsigned tokens. Never used outside the emulator check.
    private static string MockToken(string uid, string project)
    {
        static string Encode(object value) => Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(value)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        return Encode(new { alg = "none", typ = "JWT" }) + "." + Encode(new Dictionary<string, object>
        {
            ["iss"] = "https://securetoken.google.com/" + project, ["aud"] = project, ["sub"] = uid, ["user_id"] = uid,
            ["iat"] = now, ["exp"] = now + 3600, ["auth_time"] = now, ["firebase"] = new { sign_in_provider = "custom", identities = new { } },
        }) + ".";
    }

    /// <summary>Writes two real commits for scripts/verify-device-registry-emulator.mjs to replay against the rules.</summary>
    internal static void WritePayload(string file)
    {
        const string account = "fixture-account", deviceId = "fedcba9876543210fedcba9876543210";
        var report = DeviceRegistry.ReadReport(new PcDeviceLink { Alias = "그뚠 테스트 PC" });
        var first = DeviceRegistry.ReadWidgets(Layout(account, ("clock", 10), ("system", 400)), account, LegacyWidgetFixtures.Catalog);
        var second = DeviceRegistry.ReadWidgets(Layout(account, ("clock", 50), ("memo-workspace", 0)), account, LegacyWidgetFixtures.Catalog);
        var reduced = DeviceRegistry.ReadWidgets(Layout(account, ("clock", 70)), account, LegacyWidgetFixtures.Catalog);
        var remote = first.ToDictionary(widget => widget.Id, widget => new DeviceCommit.RemoteWidget(widget.Fingerprint, 1));
        var payload = new JsonObject
        {
            ["account"] = account,
            ["deviceId"] = deviceId,
            ["commits"] = new JsonArray(
                DeviceCommit.Build(Database, new(account, deviceId, report, first, true), false, null),
                DeviceCommit.Build(Database, new(account, deviceId, report, first, false), true, null),
                DeviceCommit.Build(Database, new(account, deviceId, report, second, true), true, remote, LegacyWidgetFixtures.Catalog)),
            ["expectedWidgets"] = new JsonArray(second.Select(widget => (JsonNode)widget.Id).ToArray()),
            // After the web removes the entry, the PC registers again with fewer widgets.
            ["reregister"] = DeviceCommit.Build(Database, new(account, deviceId, report, reduced, true), false, null),
            // Same, but from a plain heartbeat (no local layout change) while the app kept running.
            ["heartbeatAfterRemoval"] = DeviceCommit.Build(Database, new(account, deviceId, report, reduced, false), false, null),
            ["reregisterWidgets"] = new JsonArray(reduced.Select(widget => (JsonNode)widget.Id).ToArray()),
        };
        File.WriteAllText(file, payload.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine("Wrote device registry commits to " + file);
    }
}
