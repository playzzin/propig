using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text.Json.Nodes;

namespace ProPig.Habits;

internal sealed record WindowsControlSnapshot(string Account, string DeviceId, string? CreatedAt,
    string WidgetSignature, string DisplaySignature);

internal sealed record WindowsControlReport(WindowsControlSnapshot Snapshot, long ReconciledAt);

/// <summary>Shares the registration scheduler. A device never publishes an ordinary copy over its saved result.</summary>
internal sealed class WindowsControls(WindowsControlRest rest, DeviceUpload job, Func<DesktopLayout> layout,
    Action<Action<DesktopLayout>> save, Func<ControlDisplay[]> screens, Func<bool> editing,
    Func<bool> canReplace, Action<WindowsControlPlan?> show, ControlTheme? legacyTheme, WindowsControlReport? previousReport,
    DesktopWidgetCatalog catalog)
{
    private readonly string user = rest.User(job.Account);
    private string Device => user + "/devices/" + job.DeviceId;
    private const string Widgets = "/widgets";
    private const string Displays = "/displays";
    private const string Requests = "/changeRequests/";
    private const string Slots = "/changeSlots/";
    private static readonly TimeSpan ReconcileInterval = TimeSpan.FromMinutes(30);

    private WindowsControlState? Local => layout().ControlState(job.Account);
    private WindowsControlReport? lastReport = previousReport;

    internal async Task<WindowsControlReport?> Run()
    {
        for (var attempt = 0; ; attempt++)
        {
            try { await Sync(); return lastReport; }
            catch (ControlRequestException error) when (error.MayBeRace && attempt < 2) { rest.CheckSession(); }
        }
    }

    private async Task Sync()
    {
        if (Local?.Pending is { } pending)
        {
            await Finish(pending);
            if (Local?.Pending != null) return;
        }

        var device = await rest.Read(Device);
        if (device == null)
        {
            await Report(null, [], [], []);
            device = await rest.Read(Device) ?? throw new IOException("Device registration was interrupted.");
        }
        var account = await rest.Read(user + "/geuttunSettings/theme");
        var open = await rest.OpenRequests(Device);
        var migrateTheme = !open.Any(request => request.Text("target") == "device") &&
            device.Number("settingsVersion") == 0 && device.Text("theme") == null && device.Text("accent") == null;
        Mirror(device, account, migrateTheme ? legacyTheme : null);

        var applying = Ordered(open, "applying").ToArray();
        foreach (var request in applying)
        {
            await Process(request.Id);
            if (Local?.Pending != null) return;
        }

        if (applying.Length != 0)
        {
            device = await rest.Read(Device) ?? throw new IOException("Device was removed.");
            open = await rest.OpenRequests(Device);
        }
        if (await TryHeartbeat(device, open)) return;
        var copies = await rest.List(Device + Widgets);
        var displays = await rest.List(Device + Displays);
        await Report(device, copies, displays, open);
        foreach (var request in Ordered(open, "pending"))
        {
            await Process(request.Id);
            if (Local?.Pending != null) return;
        }
    }

    private static IOrderedEnumerable<ControlDocument> Ordered(IEnumerable<ControlDocument> requests, string status) =>
        requests.Where(row => row.Text("status") == status)
            .OrderBy(row => DateTimeOffset.TryParse(row.Text("requestedAt"), CultureInfo.InvariantCulture, out var time) ? time : DateTimeOffset.MinValue)
            .ThenBy(row => row.Id, StringComparer.Ordinal);

    private void Mirror(ControlDocument device, ControlDocument? account, ControlTheme? initialTheme)
    {
        var deviceTheme = ControlTheme.From(device.Fields);
        var accountTheme = ControlTheme.From(account?.Fields);
        if (Local is { } local && local.DeviceId == job.DeviceId && local.CreatedAt == device.Text("createdAt") &&
            local.DeviceTheme == deviceTheme && local.AccountTheme == accountTheme) return;
        Store(state =>
        {
            if (state.DeviceId == null) state.PendingDeviceTheme ??= initialTheme;
            state.DeviceId = job.DeviceId;
            state.CreatedAt = device.Text("createdAt");
            state.DeviceTheme = deviceTheme;
            state.AccountTheme = accountTheme;
        });
        show(null);
    }

    private async Task<bool> TryHeartbeat(ControlDocument device, IReadOnlyList<ControlDocument> requests)
    {
        var report = lastReport;
        // Cloud copies can disappear without a corresponding change to the device's counts.
        if (report == null || job.WidgetsChanged || requests.Count != 0 ||
            Stopwatch.GetElapsedTime(report.ReconciledAt) >= ReconcileInterval) return false;
        var current = layout();
        if (current.ControlState(job.Account)?.PendingDeviceTheme != null) return false;
        var widgets = LocalWidgets(current);
        var displays = screens();
        if (device.Number("widgetCount") != widgets.Length || device.Number("displayCount") != displays.Length ||
            report.Snapshot != ReportSignature(device, widgets, displays)) return false;

        var fields = DeviceFields();
        await rest.Commit([WindowsControlRest.Write(Device, fields, device, ["lastSeenAt"], fields.Select(row => row.Key).ToArray())]);
        return true;
    }

    private JsonObject DeviceFields() => new()
    {
        ["schemaVersion"] = 1, ["kind"] = "windows", ["reportedName"] = job.Report.Name,
        ["appVersion"] = job.Report.AppVersion, ["osVersion"] = job.Report.OsVersion,
        ["capabilities"] = WindowsControlRest.Strings(job.Report.Capabilities.Append("widget-theme").Distinct()),
    };

    private DeviceWidgetCopy[] LocalWidgets(DesktopLayout current) =>
        DeviceRegistry.ReadWidgets(current, job.Account, catalog).Take(64).ToArray();

    private WindowsControlSnapshot ReportSignature(ControlDocument device, DeviceWidgetCopy[] widgets, ControlDisplay[] displays) => new(
        job.Account, job.DeviceId, device.Text("createdAt"),
        string.Join('\n', widgets.OrderBy(widget => widget.Id, StringComparer.Ordinal)
            .Select(widget => widget.Id + ":" + WindowsControlPlanning.CopyFields(widget, 0).ToJsonString())),
        string.Join('\n', displays.Select(display => display.Id + ":" + display.Fields().ToJsonString())));

    private async Task Report(ControlDocument? device, IReadOnlyList<ControlDocument> copies,
        IReadOnlyList<ControlDocument> displays, IReadOnlyList<ControlDocument> requests)
    {
        var live = LocalWidgets(layout());
        var screensNow = screens();
        var fields = DeviceFields();
        fields["widgetCount"] = live.Length;
        fields["displayCount"] = screensNow.Length;
        var byId = copies.ToDictionary(copy => copy.Id);
        var writes = new List<JsonObject>();
        var applying = requests.Where(row => row.Text("status") == "applying").ToArray();
        if (applying.Any(row => row.Text("target") == "device")) return;
        var deferred = requests.Select(request => request.Text("widgetId")).OfType<string>().ToHashSet();
        var clock = new List<string> { "lastSeenAt" };
        var localTheme = Local?.PendingDeviceTheme;
        var mask = fields.Select(field => field.Key).ToList();
        if (localTheme != null && !requests.Any(request => request.Text("target") == "device" && request.Text("status") == "applying")
            && localTheme != ControlTheme.From(device?.Fields))
        {
            fields["settingsVersion"] = (device?.Number("settingsVersion") ?? 0) + 1;
            foreach (var (key, value) in localTheme.ToFields()) fields[key] = value?.DeepClone();
            mask.AddRange(["theme", "accent", "settingsVersion"]);
        }
        if (device == null) clock.Add("createdAt");

        bool InFlight(string id) => applying.Any(row => row.Text("widgetId") == id);
        var deletions = copies.Where(copy => catalog.OwnsCopy(copy.Id) && live.All(widget => widget.Id != copy.Id) && !InFlight(copy.Id)).ToArray();
        if (deletions.Length != 0) clock.Add("widgetSyncAt");
        fields["widgetCount"] = live.Length + copies.Count(copy => InFlight(copy.Id) && live.All(item => item.Id != copy.Id));
        writes.Add(WindowsControlRest.Write(Device, fields, device, clock.ToArray(), device == null ? null : mask.ToArray()));
        foreach (var widget in live)
        {
            if (InFlight(widget.Id)) continue;
            var previous = byId.GetValueOrDefault(widget.Id);
            if (previous != null && WindowsControlPlanning.SameFields(previous, widget) &&
                (previous.Number("schemaVersion") == 2 || deferred.Contains(widget.Id))) continue;
            writes.Add(WindowsControlRest.Write(Device + Widgets + "/" + widget.Id,
                WindowsControlPlanning.CopyFields(widget, (previous?.Number("version") ?? 0) + 1), previous, ["updatedAt"]));
        }
        writes.AddRange(deletions.Select(WindowsControlRest.Delete));

        var oldDisplays = displays.ToDictionary(display => display.Id);
        foreach (var screen in screensNow)
        {
            var previous = oldDisplays.GetValueOrDefault(screen.Id);
            var next = screen.Fields();
            if (previous != null && next.All(key => JsonNode.DeepEquals(key.Value, previous.Fields[key.Key]))) continue;
            writes.Add(WindowsControlRest.Write(Device + Displays + "/" + screen.Id, next, previous, ["updatedAt"]));
        }
        writes.AddRange(displays.Where(row => screensNow.All(screen => screen.Id != row.Id)).Select(WindowsControlRest.Delete));
        if (writes.Count > 500) throw new InvalidDataException("Too many device changes to report together.");
        await rest.Commit(writes);
        // A request can defer writes. Reconcile the copies on the first idle pass after it resolves.
        lastReport = device != null && requests.Count == 0
            ? new(ReportSignature(device, live, screensNow), Stopwatch.GetTimestamp())
            : null;
        if (localTheme != null)
        {
            Store(state =>
            {
                state.DeviceTheme = localTheme;
                if (state.PendingDeviceTheme == localTheme) state.PendingDeviceTheme = null;
            });
            show(null);
        }
    }

    private async Task Process(string id)
    {
        var request = await Current(id);
        if (request == null) return;
        if (request.Text("status") == "pending")
        {
            if (!await Claim(id)) return;
            request = await Current(id);
        }
        if (request?.Text("status") != "applying") return;

        WindowsControlPlan plan;
        try
        {
            var device = await rest.Read(Device) ?? throw new ControlRejected("conflict");
            var copies = (await rest.List(Device + Widgets)).ToDictionary(copy => copy.Id);
            IReadOnlyList<ControlDocument>? rows = null;
            if (request.Text("target") == "device" && request.Fields["changes"] is JsonObject changes &&
                WindowsControlPlanning.Preset(changes, out _) is { } preset)
                rows = await ReadPreset(preset);
            plan = WindowsControlPlanning.Build(request, device, copies, layout(), job.Account, screens(), editing(),
                rows == null || canReplace(), rows, catalog);
        }
        catch (ControlRejected error)
        {
            await Reject(id, error.Reason);
            return;
        }

        Store(state =>
        {
            if (state.Pending != null) throw new IOException("Another desktop result is awaiting confirmation.");
            state.DeviceId = job.DeviceId;
            state.Pending = plan;
        });
        await Finish(plan);
    }

    private async Task<bool> Claim(string id)
    {
        var tx = await rest.Begin();
        var committed = false;
        try
        {
            var request = await Current(id, tx);
            if (request?.Text("status") != "pending") return request?.Text("status") == "applying";
            var expired = DateTimeOffset.TryParse(request.Text("requestedAt"), CultureInfo.InvariantCulture, out var time)
                && rest.ServerNow - time >= TimeSpan.FromDays(7);
            var fields = new JsonObject { ["status"] = expired ? "expired" : "applying" };
            if (expired) fields["reason"] = "expired";
            await rest.Commit([WindowsControlRest.Write(request.Path, fields, request, [expired ? "resolvedAt" : "startedAt"],
                expired ? ["status", "reason"] : ["status"])], tx);
            committed = true;
            return !expired;
        }
        finally
        {
            if (!committed) await AbandonTransaction(tx);
        }
    }

    private async Task<ControlDocument?> Current(string id, string? transaction = null)
    {
        var request = await rest.Read(Device + Requests + id, transaction);
        if (request == null || request.Number("schemaVersion") != 2 ||
            request.Text("status") is not ("pending" or "applying")) return null;
        var slotId = request.Text("target") switch
        {
            "device" => "device",
            "widget" when DeviceRegistry.ValidId(request.Text("widgetId") ?? "") => "widget-" + request.Text("widgetId"),
            _ => null,
        };
        if (slotId == null) return null;
        var slot = await rest.Read(Device + Slots + slotId, transaction);
        return slot?.Text("requestId") == request.Id && slot.Text("target") == request.Text("target") &&
            slot.Text("widgetId") == request.Text("widgetId") ? request : null;
    }

    private async Task<IReadOnlyList<ControlDocument>> ReadPreset(ControlPreset preset, string? transaction = null)
    {
        var path = user + "/geuttunPresets/" + preset.Id;
        var parent = await rest.Read(path, transaction);
        if (parent == null || parent.Text("generation") != preset.Generation || parent.Number("version") != preset.Version ||
            parent.Number("widgetCount") is < 0 or > 32) throw new ControlRejected("conflict");
        var ids = Enumerable.Range(0, (int)parent.Number("widgetCount")).Select(index =>
            path + Widgets + "/" + index.ToString(CultureInfo.InvariantCulture)).ToArray();
        var entries = transaction == null ? (await rest.List(path + Widgets)).ToDictionary(row => row.Path)
            : await rest.ReadMany(ids, transaction);
        var rows = new List<ControlDocument>();
        foreach (var id in ids)
        {
            if (!entries.TryGetValue(id, out var row) ||
                row.Number("presetVersion") != preset.Version) throw new ControlRejected("conflict");
            rows.Add(row);
        }
        return rows;
    }

    private async Task Finish(WindowsControlPlan plan)
    {
        var device = await rest.Read(Device);
        var response = await rest.Read(Device + Requests + plan.RequestId);
        if (Local?.DeviceId != job.DeviceId || device?.Text("createdAt") != plan.CreatedAt || response == null)
        {
            Forget(plan);
            return;
        }
        if (response.Text("status") == "applied" && response.Number("appliedVersion") == plan.BaseVersion + 1)
        {
            Accept(plan, ControlTheme.From(device.Fields));
            return;
        }
        if (response.Text("status") != "applying")
        {
            Forget(plan);
            return;
        }

        var tx = await rest.Begin();
        var committed = false;
        try
        {
            device = await rest.Read(Device, tx);
            var request = await Current(plan.RequestId, tx);
            if (device?.Text("createdAt") != plan.CreatedAt || request?.Text("status") != "applying")
                throw new ControlRejected("conflict");
            if (request.Number("baseVersion") != plan.BaseVersion ||
                WidgetEntry.IsLegacyHabitId(plan.WidgetId) || plan.Placements.Keys.Any(WidgetEntry.IsLegacyHabitId) ||
                GeuttunDeckRoutes.IsLegacy(plan.WidgetId) || plan.Placements.Keys.Any(GeuttunDeckRoutes.IsLegacy))
                throw new ControlRejected("conflict");
            if (plan.Versions.Keys.Any(id => !catalog.OwnsCopy(id)) || WidgetEntry.IsRetiredWidgetId(plan.WidgetId) ||
                plan.Placements.Keys.Any(WidgetEntry.IsRetiredWidgetId) || plan.Open?.Any(WidgetEntry.IsRetiredWidgetId) == true)
                throw new ControlRejected("unsupported");
            if (plan.WidgetId == null && device.Number("settingsVersion") != plan.BaseVersion)
                throw new ControlRejected("conflict");
            if (plan.Preset != null) await ReadPreset(plan.Preset, tx);
            var writes = await ResultWrites(plan, device, request, tx);
            // Do this after the last remote read so locally saved edits and display changes preempt the commit.
            var latest = layout();
            if (plan.LocalBefore.Any(row => row.Value != WindowsControlPlanning.LocalFingerprint(latest, job.Account, row.Key)))
                throw new ControlRejected("conflict");
            if (plan.WidgetId == null && latest.ControlState(job.Account)?.PendingDeviceTheme != null)
                throw new ControlRejected("conflict");
            if (plan.DisplaySignature != null && plan.DisplaySignature != WindowsControlPlanning.DisplaySignature(screens()))
                throw new ControlRejected("invalid");
            if (editing() || plan.Open != null && !canReplace()) throw new ControlRejected("locked");
            await rest.Commit(writes, tx);
            committed = true;
        }
        catch (ControlRejected error)
        {
            await AbandonTransaction(tx);
            committed = true; // Already rolled back; keep the journal until the rejection is acknowledged.
            await Reject(plan.RequestId, error.Reason, plan.CreatedAt);
            Forget(plan);
            return;
        }
        finally
        {
            if (!committed) await AbandonTransaction(tx);
        }
        Accept(plan, plan.DeviceTheme);
    }

    private async Task<List<JsonObject>> ResultWrites(WindowsControlPlan plan, ControlDocument device, ControlDocument request, string tx)
    {
        var writes = new List<JsonObject>();
        var widgetBase = Device + Widgets + "/";
        var copies = await rest.ReadMany(plan.Versions.Keys.Select(id => widgetBase + id).ToArray(), tx);
        bool delete = false;
        foreach (var (id, version) in plan.Versions)
        {
            var previous = copies.GetValueOrDefault(widgetBase + id);
            if (previous?.Number("version") != version) throw new ControlRejected("conflict");
            if (plan.Placements.TryGetValue(id, out var placement))
            {
                var fields = WindowsControlPlanning.CopyFields(DeviceRegistry.Copy(id, placement), (version ?? 0) + 1);
                writes.Add(WindowsControlRest.Write(widgetBase + id, fields, previous, ["updatedAt"]));
            }
            else if (previous != null)
            {
                delete = true;
                writes.Add(WindowsControlRest.Delete(previous));
            }
        }
        if (plan.WidgetId == null)
        {
            var fields = (plan.DeviceTheme ?? new()).ToFields();
            fields["settingsVersion"] = plan.BaseVersion + 1;
            var mask = new List<string> { "theme", "accent", "settingsVersion" };
            if (plan.SetsPreset)
            {
                mask.AddRange(["presetId", "presetGeneration", "presetVersion"]);
                if (plan.Preset is { } preset)
                {
                    fields["presetId"] = preset.Id;
                    fields["presetGeneration"] = preset.Generation;
                    fields["presetVersion"] = preset.Version;
                }
            }
            if (plan.Open != null)
            {
                fields["widgetCount"] = plan.Open.Length;
                mask.Add("widgetCount");
            }
            writes.Add(WindowsControlRest.Write(Device, fields, device, delete ? ["lastSeenAt", "widgetSyncAt"] : ["lastSeenAt"], mask.ToArray()));
        }
        writes.Add(WindowsControlRest.Write(request.Path,
            new JsonObject { ["status"] = "applied", ["appliedVersion"] = plan.BaseVersion + 1 },
            request, ["resolvedAt"], ["status", "appliedVersion"]));
        return writes;
    }

    private async Task AbandonTransaction(string tx)
    {
        try { await rest.Rollback(tx); }
        catch (HttpRequestException) { }
        catch (OperationCanceledException) { }
    }

    private async Task Reject(string id, string reason, string? createdAt = null)
    {
        if (createdAt != null && (await rest.Read(Device))?.Text("createdAt") != createdAt) return;
        var request = await Current(id);
        if (request?.Text("status") != "applying") return;
        await rest.Commit([WindowsControlRest.Write(request.Path, new JsonObject { ["status"] = "rejected", ["reason"] = reason },
            request, ["resolvedAt"], ["status", "reason"])]);
    }

    private void Accept(WindowsControlPlan plan, ControlTheme? deviceTheme)
    {
        // A result may arrive just as a user starts editing again. Let the next pass project it
        // after the local transaction finishes, rather than releasing the journal to copy sync.
        if (editing() || plan.Open != null && !canReplace()) return;
        WindowsControlPlan? projected = null;
        save(current =>
        {
            rest.CheckSession();
            var state = current.ControlState(job.Account, true)!;
            if (state.Pending?.RequestId != plan.RequestId) return;
            var matching = plan.LocalBefore.Where(row =>
                catalog.OwnsCopy(row.Key) && WidgetEntry.ById(row.Key)?.Id == row.Key &&
                row.Value == WindowsControlPlanning.LocalFingerprint(current, job.Account, row.Key)).Select(row => row.Key).ToHashSet();
            var changed = plan.Placements.Where(row => matching.Contains(row.Key)).ToDictionary();
            foreach (var (id, placement) in changed) current.SetRemotePlacement(job.Account, id, placement);
            if (plan.Open != null)
            {
                var open = plan.Open.ToHashSet();
                foreach (var id in matching) current.SetOpen(id, job.Account, open.Contains(id));
            }
            if (plan.WidgetId == null && deviceTheme != null) state.DeviceTheme = deviceTheme;
            state.Pending = null;
            projected = plan with { Placements = changed, LocalBefore = plan.LocalBefore.Where(row => matching.Contains(row.Key)).ToDictionary() };
        });
        rest.CheckSession();
        if (projected != null) show(projected);
    }

    private void Forget(WindowsControlPlan plan) => Store(state =>
    {
        if (state.Pending?.RequestId == plan.RequestId) state.Pending = null;
    });

    private void Store(Action<WindowsControlState> change) => save(current =>
    {
        rest.CheckSession();
        change(current.ControlState(job.Account, true)!);
    });
}
