using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using ProPig.Habits;

// 그뚠 device registry: guests upload nothing, layout bursts are debounced, heartbeats and offline retries,
// and the Firestore commit never carries tokens, file paths, key URLs, serial numbers or memo text.
internal static class DeviceRegistryChecks
{
    private const string Database = "projects/demo-propig-devices/databases/pppp";

    private sealed class ManualClock : TimeProvider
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
        var layout = Layout("member", ("clock", 10));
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
        Check(uploads is [{ Widgets.Count: 1 }] && uploads[0].Account == "member", "Sign-in registers the device with its widget copies.");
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
        layout = Layout("member", ("clock", 10), ("system", 400));
        clock.Advance(DeviceRegistry.Debounce);
        await Task.Yield();
        Check(uploads.Count == 2 && uploads[1].Widgets?.Count == 2 && !registry.DebouncePending,
            "One upload carries the latest widget copies after the burst.");

        // Heartbeat after the interval refreshes lastSeenAt only.
        clock.Advance(DeviceRegistry.Heartbeat);
        await registry.Tick();
        Check(uploads.Count == 3 && uploads[2].Widgets == null, "The heartbeat refreshes the device without rewriting widgets.");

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
        Check(uploads.Count == 4 && uploads[3].Widgets?.Count == 2 && registry.LastError == null,
            "The pending widget copy is uploaded once the PC is online again.");

        // Signing out stops uploads; another account gets its own full report.
        account = null;
        registry.LayoutChanged();
        clock.Advance(DeviceRegistry.Heartbeat);
        await registry.Tick();
        Check(uploads.Count == 4, "Signing out stops device uploads.");
        account = "second";
        layout = Layout("second", ("todo", 0));
        await registry.Tick();
        Check(uploads.Count == 5 && uploads[4] is { Account: "second", Widgets: [{ Id: "todo" }] },
            "Another account receives only its own widget copies.");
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

        var layout = Layout("member", ("clock", 12.345), ("memo", 0));
        layout.ChangeMemo("member", "note-secret-id", MemoWindowChange.OpenExisting);
        layout.Placement("memo").HiddenParts = ["memo-body"];
        var widgets = DeviceRegistry.ReadWidgets(layout, "member");
        Check(widgets.All(widget => widget.Monitor == "DISPLAY2"), "Only the display name of a monitor is uploaded.");
        Check(widgets.Single(widget => widget.Id == "memo").Items.SequenceEqual(["memo-checklist", "memo-pin"]),
            "Display items list visible parts by key.");
        Check(widgets.Single(widget => widget.Id == "clock").X == 12.3, "Positions are rounded DIPs.");

        var job = new DeviceUpload("member", "0123456789abcdef0123456789abcdef", report, widgets);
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
        var created = DeviceCommit.Build(Database, new("member", "0123456789abcdef0123456789abcdef", report, [clock, system]), false, null);
        var writes = created["writes"]!.AsArray();
        Check(writes.Count == 3 && writes[0]!["currentDocument"]!["exists"]!.GetValue<bool>() == false &&
            writes[0]!["updateTransforms"]!.AsArray().Count == 2, "A new device sets createdAt and lastSeenAt from the server.");
        Check(writes[2]!["update"]!["fields"]!["layer"]!["stringValue"]!.GetValue<string>() == "topmost", "Always-on-top maps to the topmost layer.");

        var remote = new Dictionary<string, DeviceCommit.RemoteWidget>
        {
            ["clock"] = new(clock.Fingerprint, 3), ["system"] = new(system.Fingerprint, 1), ["bucket"] = new("old", 2),
        };
        var moved = system with { X = 90 };
        var updated = DeviceCommit.Build(Database, new("member", "0123456789abcdef0123456789abcdef", report, [clock, moved]), true, remote);
        var updates = updated["writes"]!.AsArray();
        var mask = updates[0]!["updateMask"]!["fieldPaths"]!.AsArray().Select(path => path!.GetValue<string>()).ToArray();
        Check(!mask.Contains("displayName") && !mask.Contains("createdAt") && updates[0]!["updateTransforms"]!.AsArray().Count == 1,
            "A known device keeps the web display name and its creation time.");
        Check(updates.Count == 3 && updates[1]!["update"]!["name"]!.GetValue<string>().EndsWith("/widgets/system", StringComparison.Ordinal) &&
            updates[1]!["update"]!["fields"]!["version"]!["integerValue"]!.GetValue<string>() == "2",
            "Only the changed widget is rewritten with the next version.");
        Check(updates[2]!["delete"]!.GetValue<string>().EndsWith("/widgets/bucket", StringComparison.Ordinal), "Closed widgets are pruned.");
        var heartbeat = DeviceCommit.Build(Database, new("member", "0123456789abcdef0123456789abcdef", report, null), true, null);
        Check(heartbeat["writes"]!.AsArray().Count == 1 &&
            !heartbeat["writes"]![0]!["update"]!["fields"]!.AsObject().ContainsKey("widgetCount"),
            "A heartbeat leaves widget copies and the count untouched.");

        Check(DeviceRegistry.MonitorId(@"\\.\DISPLAY12") == "DISPLAY12" && DeviceRegistry.MonitorId(@"\\?\C:\x") == "Cx" &&
            DeviceRegistry.MonitorId(null) == null, "Monitor identifiers are reduced to safe characters.");
    }

    /// <summary>Writes two real commits for scripts/verify-device-registry-emulator.mjs to replay against the rules.</summary>
    internal static void WritePayload(string file)
    {
        const string account = "fixture-account", deviceId = "fedcba9876543210fedcba9876543210";
        var report = DeviceRegistry.ReadReport(new PcDeviceLink { Alias = "그뚠 테스트 PC" });
        var first = DeviceRegistry.ReadWidgets(Layout(account, ("clock", 10), ("system", 400)), account);
        var second = DeviceRegistry.ReadWidgets(Layout(account, ("clock", 50), ("memo", 0)), account);
        var reduced = DeviceRegistry.ReadWidgets(Layout(account, ("clock", 70)), account);
        var remote = first.ToDictionary(widget => widget.Id, widget => new DeviceCommit.RemoteWidget(widget.Fingerprint, 1));
        var payload = new JsonObject
        {
            ["account"] = account,
            ["deviceId"] = deviceId,
            ["commits"] = new JsonArray(
                DeviceCommit.Build(Database, new(account, deviceId, report, first), false, null),
                DeviceCommit.Build(Database, new(account, deviceId, report, null), true, null),
                DeviceCommit.Build(Database, new(account, deviceId, report, second), true, remote)),
            ["expectedWidgets"] = new JsonArray(second.Select(widget => (JsonNode)widget.Id).ToArray()),
            // After the web removes the entry, the PC registers again with fewer widgets.
            ["reregister"] = DeviceCommit.Build(Database, new(account, deviceId, report, reduced), false, null),
            ["reregisterWidgets"] = new JsonArray(reduced.Select(widget => (JsonNode)widget.Id).ToArray()),
        };
        File.WriteAllText(file, payload.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine("Wrote device registry commits to " + file);
    }
}
