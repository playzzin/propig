using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace ProPig.Habits;

// 그뚠 account device registry: users/{uid}/devices/{deviceId} and its widgets/{widgetId} copies.
// The local widget-state.json stays the source of truth. This uploads a read-only copy for the web.
// See docs/geuttun-3device-widget-plan.md for the schema and firestore.rules for validation.

internal sealed record DeviceReport(string Name, string AppVersion, string OsVersion, string[] Capabilities);

internal sealed record DeviceWidgetCopy(string Id, string Kind, string? Monitor, double X, double Y, double Width, double Height,
    bool Topmost, bool Locked, int Opacity, int Scale, string[] Items, ControlTheme? Theme = null)
{
    // Compared against the remote copy so unchanged widgets are not rewritten and their version stays put.
    internal string Fingerprint => string.Join('|', Kind, Monitor ?? "", Round(X), Round(Y), Round(Width), Round(Height),
        Topmost, Locked, Opacity, Scale, string.Join(',', Items));

    internal static double Round(double value) => Math.Round(value, 1, MidpointRounding.AwayFromZero);
}

/// <summary>
/// One report. Widgets always holds the current local copies. WidgetsChanged asks the uploader to sync them;
/// the uploader also syncs them whenever the device document is missing (first report, or removed on the web),
/// so a device entry never reappears without its widgets.
/// </summary>
internal sealed record DeviceUpload(string Account, string DeviceId, DeviceReport Report, IReadOnlyList<DeviceWidgetCopy> Widgets,
    bool WidgetsChanged);

internal sealed class DeviceRegistry
{
    internal static readonly TimeSpan Debounce = TimeSpan.FromSeconds(3);
    // The web shows a device as connected for two minutes after its last report.
    internal static readonly TimeSpan Heartbeat = TimeSpan.FromSeconds(60);
    internal static readonly string[] Capabilities = ["widget-layout", "pc-share"];

    private readonly Func<string?> account;
    private readonly Func<string, string> deviceId;
    private readonly Func<string, DeviceReport> report;
    private readonly Func<string, IReadOnlyList<DeviceWidgetCopy>> widgets;
    private readonly Func<DeviceUpload, CancellationToken, Task> upload;
    private readonly TimeProvider clock;
    private readonly Action<Action> post;
    private readonly CancellationToken lifetime;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly HashSet<string> layoutChanged = [];
    private readonly object sync = new();
    private ITimer? debounce;
    private (string Account, int Generation, DateTimeOffset At)? lastSent;
    private readonly Func<int> generation;

    internal DeviceRegistry(Func<string?> account, Func<string, string> deviceId, Func<string, DeviceReport> report,
        Func<string, IReadOnlyList<DeviceWidgetCopy>> widgets, Func<DeviceUpload, CancellationToken, Task> upload,
        CancellationToken lifetime, TimeProvider? clock = null, Action<Action>? post = null, Func<int>? generation = null)
    {
        this.account = account;
        this.deviceId = deviceId;
        this.report = report;
        this.widgets = widgets;
        this.upload = upload;
        this.lifetime = lifetime;
        this.clock = clock ?? TimeProvider.System;
        this.post = post ?? (action => action());
        this.generation = generation ?? (() => 0);
    }

    internal string? LastError { get; private set; }
    internal bool DebouncePending { get { lock (sync) return debounce != null; } }

    /// <summary>Call after the local layout file is saved. Bursts are uploaded once, after a quiet period.</summary>
    internal void LayoutChanged()
    {
        var current = account();
        if (current == null) return; // Guests keep their layout on this PC only.
        lock (sync)
        {
            layoutChanged.Add(current);
            debounce?.Dispose();
            debounce = clock.CreateTimer(_ => post(() =>
            {
                lock (sync) { debounce?.Dispose(); debounce = null; }
                _ = FlushAsync();
            }), null, Debounce, Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>Call periodically. Sends the heartbeat and retries an upload that failed while offline.</summary>
    internal Task Tick()
    {
        var current = account();
        if (current == null || DebouncePending) return Task.CompletedTask;
        bool pendingLayout;
        lock (sync) pendingLayout = layoutChanged.Contains(current);
        if (!pendingLayout && lastSent is { } sent && sent.Account == current && sent.Generation == generation() &&
            clock.GetUtcNow() - sent.At < Heartbeat)
            return Task.CompletedTask;
        return FlushAsync();
    }

    internal async Task FlushAsync()
    {
        try { await gate.WaitAsync(lifetime); }
        catch (OperationCanceledException) { return; }
        try
        {
            var current = account();
            if (current == null) return;
            var epoch = generation();
            bool Current() => account() == current && generation() == epoch;
            bool includeWidgets;
            lock (sync)
            {
                // The first report after start or an account switch also refreshes the widget copies.
                includeWidgets = layoutChanged.Remove(current) || lastSent?.Account != current || lastSent?.Generation != epoch;
            }
            DeviceUpload job;
            try
            {
                job = new DeviceUpload(current, deviceId(current), report(current), widgets(current), includeWidgets);
            }
            catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or JsonException)
            {
                if (includeWidgets) lock (sync) layoutChanged.Add(current);
                LastError = "기기 정보를 읽지 못했습니다.";
                return;
            }
            try
            {
                await upload(job, lifetime);
                if (Current())
                {
                    lastSent = (current, epoch, clock.GetUtcNow());
                    LastError = null;
                }
            }
            catch (Exception error) when (!lifetime.IsCancellationRequested && error is HttpRequestException or IOException or
                InvalidOperationException or InvalidDataException or UnauthorizedAccessException or JsonException or OperationCanceledException)
            {
                // Offline or signed out mid-request. Keep the layout pending; the next tick retries.
                if (Current())
                {
                    if (includeWidgets) lock (sync) layoutChanged.Add(current);
                    LastError = "웹에 기기 정보를 보내지 못했습니다. 다시 연결되면 보냅니다.";
                }
            }
        }
        finally { gate.Release(); }
    }

    // ---- Local layout -> widget copies -------------------------------------------------------

    internal static IReadOnlyList<DeviceWidgetCopy> ReadWidgets(DesktopLayout layout, string uid, DesktopWidgetCatalog? catalog = null) =>
        (catalog ?? DesktopWidgetCatalog.Windows).ToRestore(layout, uid)
            .Select(entry => (Entry: entry, Placement: layout.FindPlacement(uid, entry.Id)))
            .Where(row => row.Placement is { Width: > 0, Height: > 0 } && ValidId(row.Entry.Id))
            .Select(row => Copy(row.Entry.Id, row.Placement!))
            .ToArray();

    internal static DeviceWidgetCopy Copy(string id, DesktopWidgetPlacement placement)
    {
        var absolute = placement.ControlAbsolute;
        var anchored = absolute == null && placement.MonitorAnchor is { IsValid: true };
        var options = placement.Window ?? new();
        return new DeviceWidgetCopy(id, id,
            anchored ? MonitorId(placement.MonitorAnchor!.Device) : null,
            DeviceWidgetCopy.Round(absolute?.X ?? (anchored ? placement.MonitorAnchor!.X!.Value : placement.Left ?? 0)),
            DeviceWidgetCopy.Round(absolute?.Y ?? (anchored ? placement.MonitorAnchor!.Y!.Value : placement.Top ?? 0)),
            DeviceWidgetCopy.Round(absolute?.Width ?? placement.Width!.Value), DeviceWidgetCopy.Round(absolute?.Height ?? placement.Height!.Value),
            options.AlwaysOnTop, options.LockPosition, Math.Clamp(options.OpacityPercent, 10, 100), WidgetPresentation.ValidScale(placement.ScalePercent),
            WidgetPresentation.Parts(id).Where(part => placement.IsVisible(part.Key)).Select(part => part.Key).Where(ValidToken).ToArray(), placement.ControlTheme);
    }

    /// <summary>Windows reports monitors as \\.\DISPLAY1. Only the display name leaves the PC.</summary>
    internal static string? MonitorId(string? device)
    {
        if (string.IsNullOrEmpty(device)) return null;
        var name = device.StartsWith(@"\\.\", StringComparison.Ordinal) ? device[4..] : device;
        name = new string(name.Where(ch => char.IsAsciiLetterOrDigit(ch) || ch is '_' or '.' or '-').ToArray());
        return name.Length is > 0 and <= 64 ? name : null;
    }

    internal static bool ValidId(string id) => Regex.IsMatch(id, "^[a-z0-9][a-z0-9-]{0,63}$");
    internal static bool ValidToken(string value) => Regex.IsMatch(value, "^[a-z0-9][a-z0-9._-]{0,63}$");

    private static readonly Regex UnsafeText = new(@"[A-Za-z][A-Za-z0-9+.-]*://|[A-Za-z]:[\\/]|\\\\", RegexOptions.CultureInvariant);

    /// <summary>Same limits as validDeviceText in firestore.rules.</summary>
    internal static string? SafeText(string? value, int max)
    {
        var text = value == null ? "" : new string(value.Where(ch => !char.IsControl(ch)).ToArray()).Trim();
        if (text.Length > max) text = text[..max].TrimEnd();
        return text.Length == 0 || UnsafeText.IsMatch(text) ? null : text;
    }

    internal static DeviceReport ReadReport(PcDeviceLink? link)
    {
        // PR #119 alias first, then the Windows computer name.
        var name = SafeText(link?.Alias, 64) ?? SafeText(Environment.MachineName, 64) ?? "Windows PC";
        return new DeviceReport(name, AppVersion(), SafeText($"Windows {Environment.OSVersion.Version}", 64) ?? "Windows", Capabilities);
    }

    private static string AppVersion()
    {
        try
        {
            var version = Windows.ApplicationModel.Package.Current.Id.Version;
            return $"{version.Major}.{version.Minor}.{version.Build}.{version.Revision}";
        }
        catch (InvalidOperationException) { } // Unpackaged development build.
        catch (System.Runtime.InteropServices.COMException) { }
        var assembly = typeof(DeviceRegistry).Assembly.GetName().Version;
        return assembly == null ? "dev" : $"{assembly.Major}.{assembly.Minor}.{assembly.Build}.{Math.Max(0, assembly.Revision)}-dev";
    }
}

/// <summary>Builds the Firestore REST :commit body. Pure so the checks can inspect and replay it.</summary>
internal static class DeviceCommit
{
    internal sealed record RemoteWidget(string Fingerprint, long Version);

    /// <summary>Widget copies are synced when the device asked for it or when the device document is missing.</summary>
    internal static bool SyncsWidgets(DeviceUpload job, bool deviceExists) => job.WidgetsChanged || !deviceExists;

    internal static JsonObject Build(string databasePath, DeviceUpload job, bool deviceExists,
        IReadOnlyDictionary<string, RemoteWidget>? remoteWidgets, DesktopWidgetCatalog? catalog = null)
    {
        catalog ??= DesktopWidgetCatalog.Windows;
        var syncWidgets = SyncsWidgets(job, deviceExists);
        var devicePath = $"{databasePath}/documents/users/{job.Account}/devices/{job.DeviceId}";
        var fields = new JsonObject
        {
            ["schemaVersion"] = Integer(1),
            ["kind"] = String("windows"),
            ["reportedName"] = String(job.Report.Name),
            ["appVersion"] = String(job.Report.AppVersion),
            ["osVersion"] = String(job.Report.OsVersion),
            ["capabilities"] = Array(job.Report.Capabilities),
        };
        if (syncWidgets) fields["widgetCount"] = Integer(job.Widgets.Count);
        var deviceWrite = new JsonObject { ["update"] = new JsonObject { ["name"] = devicePath, ["fields"] = fields } };
        var transforms = new JsonArray { ServerTime("lastSeenAt") };
        if (deviceExists)
        {
            // displayName and createdAt belong to the web and the first report. Leave them untouched.
            deviceWrite["updateMask"] = new JsonObject { ["fieldPaths"] = new JsonArray(fields.Select(field => (JsonNode)field.Key).ToArray()) };
            deviceWrite["currentDocument"] = new JsonObject { ["exists"] = true };
        }
        else
        {
            transforms.Add(ServerTime("createdAt"));
            deviceWrite["currentDocument"] = new JsonObject { ["exists"] = false };
        }
        deviceWrite["updateTransforms"] = transforms;
        var writes = new JsonArray { deviceWrite };

        if (syncWidgets)
        {
            var remote = remoteWidgets ?? new Dictionary<string, RemoteWidget>();
            foreach (var widget in job.Widgets)
            {
                var previous = remote.GetValueOrDefault(widget.Id);
                if (previous?.Fingerprint == widget.Fingerprint) continue;
                writes.Add(new JsonObject
                {
                    ["update"] = new JsonObject { ["name"] = $"{devicePath}/widgets/{widget.Id}", ["fields"] = WidgetFields(widget, (previous?.Version ?? 0) + 1) },
                    ["currentDocument"] = new JsonObject { ["exists"] = previous != null },
                    ["updateTransforms"] = new JsonArray { ServerTime("updatedAt") },
                });
            }
            foreach (var stale in remote.Keys.Where(catalog.OwnsCopy).Except(job.Widgets.Select(widget => widget.Id)).Order(StringComparer.Ordinal))
                writes.Add(new JsonObject { ["delete"] = $"{devicePath}/widgets/{stale}" });
        }
        return new JsonObject { ["writes"] = writes };
    }

    internal static JsonObject WidgetFields(DeviceWidgetCopy widget, long version) => new()
    {
        ["schemaVersion"] = Integer(1),
        ["kind"] = String(widget.Kind),
        ["monitor"] = widget.Monitor == null ? new JsonObject { ["nullValue"] = null } : String(widget.Monitor),
        ["x"] = Double(widget.X),
        ["y"] = Double(widget.Y),
        ["width"] = Double(widget.Width),
        ["height"] = Double(widget.Height),
        ["layer"] = String(widget.Topmost ? "topmost" : "desktop"),
        ["locked"] = new JsonObject { ["booleanValue"] = widget.Locked },
        ["opacity"] = Integer(widget.Opacity),
        ["scale"] = Integer(widget.Scale),
        ["items"] = Array(widget.Items),
        ["themeOverride"] = new JsonObject { ["mapValue"] = new JsonObject { ["fields"] = new JsonObject() } },
        ["version"] = Integer(version),
    };

    /// <summary>Reads a remote widget copy back into the same fingerprint used for local copies.</summary>
    internal static (string Id, RemoteWidget Widget)? ReadRemote(JsonElement document)
    {
        if (!document.TryGetProperty("name", out var name) || name.GetString() is not { } path || !document.TryGetProperty("fields", out var fields))
            return null;
        string Text(string key) => fields.TryGetProperty(key, out var value) && value.TryGetProperty("stringValue", out var text) ? text.GetString() ?? "" : "";
        double Number(string key) => !fields.TryGetProperty(key, out var value) ? 0 :
            value.TryGetProperty("doubleValue", out var number) ? number.GetDouble() :
            value.TryGetProperty("integerValue", out number) && double.TryParse(number.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0;
        bool Flag(string key) => fields.TryGetProperty(key, out var value) && value.TryGetProperty("booleanValue", out var flag) && flag.GetBoolean();
        var items = fields.TryGetProperty("items", out var list) && list.TryGetProperty("arrayValue", out var array) && array.TryGetProperty("values", out var values)
            ? values.EnumerateArray().Select(item => item.TryGetProperty("stringValue", out var text) ? text.GetString() ?? "" : "").ToArray() : [];
        var id = path[(path.LastIndexOf('/') + 1)..];
        var copy = new DeviceWidgetCopy(id, Text("kind"), Text("monitor") is { Length: > 0 } monitor ? monitor : null, Number("x"), Number("y"),
            Number("width"), Number("height"), Text("layer") == "topmost", Flag("locked"), (int)Number("opacity"), (int)Number("scale"), items);
        return (id, new RemoteWidget(copy.Fingerprint, (long)Number("version")));
    }

    private static JsonObject String(string value) => new() { ["stringValue"] = value };
    private static JsonObject Integer(long value) => new() { ["integerValue"] = value.ToString(CultureInfo.InvariantCulture) };
    private static JsonObject Double(double value) => new() { ["doubleValue"] = value };
    private static JsonObject Array(IEnumerable<string> values) => new()
    {
        ["arrayValue"] = new JsonObject { ["values"] = new JsonArray(values.Select(value => (JsonNode)String(value)).ToArray()) }
    };
    private static JsonObject ServerTime(string field) => new() { ["fieldPath"] = field, ["setToServerValue"] = "REQUEST_TIME" };
}
