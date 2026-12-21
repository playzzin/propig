using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;

namespace ProPig.Habits;

internal sealed record ControlTheme(string? Theme = null, string? Accent = null)
{
    internal static ControlTheme From(JsonObject? map) => new(
        WindowsControlRest.GetText(map?["theme"]), WindowsControlRest.GetText(map?["accent"]));

    internal static ControlTheme ParseChange(ControlTheme before, JsonObject changes)
    {
        var next = new ControlTheme(
            changes.ContainsKey("theme") ? Read("theme", id => WidgetThemes.Parse(id) != null) : before.Theme,
            changes.ContainsKey("accent") ? Read("accent", WidgetAppearance.IsKnownAccent) : before.Accent);
        if (WidgetThemes.Parse(next.Theme) is { } theme && next.Accent is { } accent &&
            !WidgetAppearance.CommonAccentIds(theme).Contains(accent))
            throw new ControlRejected("invalid");
        return next;

        string? Read(string key, Func<string, bool> valid)
        {
            if (changes[key] == null) return null;
            var value = WindowsControlRest.GetText(changes[key]);
            return value != null && valid(value) ? value : throw new ControlRejected("invalid");
        }
    }

    internal JsonObject ToFields()
    {
        var fields = new JsonObject();
        if (Theme != null) fields["theme"] = Theme;
        if (Accent != null) fields["accent"] = Accent;
        return fields;
    }

    internal static (WidgetTheme Theme, string? Accent) Resolve(params ControlTheme?[] layers)
    {
        var theme = layers.Select(layer => WidgetThemes.Parse(layer?.Theme)).FirstOrDefault(value => value.HasValue)
            ?? WidgetAppearance.DefaultTheme;
        var accents = WidgetAppearance.CommonAccentIds(theme);
        return (theme, layers.Select(layer => layer?.Accent)
            .FirstOrDefault(accent => accent != null && accents.Contains(accent)));
    }
}

internal sealed record ControlPreset(string Id, string Generation, long Version);
internal sealed record ControlAbsolute(double X, double Y, double Width, double Height);
internal sealed record ControlDisplay(string Id, string Name, WidgetMonitor Monitor)
{
    internal static ControlDisplay[] Collect(string deviceId, IEnumerable<WidgetMonitor> monitors) =>
        monitors.Where(monitor => DeviceRegistry.MonitorId(monitor.Device) != null && monitor.Scale is >= 0.5 and <= 8)
            .Select(monitor => new ControlDisplay(
                Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(deviceId + "/" + (monitor.StableId ?? monitor.Device))))[..32],
                DeviceRegistry.MonitorId(monitor.Device)!, monitor))
            .OrderByDescending(screen => screen.Monitor.Primary)
            .ThenBy(screen => screen.Monitor.Pixels.X).ThenBy(screen => screen.Monitor.Pixels.Y)
            .ThenBy(screen => screen.Id, StringComparer.Ordinal).Take(16).ToArray();

    internal JsonObject Fields() => new()
    {
        ["schemaVersion"] = 1, ["name"] = Name, ["primary"] = Monitor.Primary,
        ["bounds"] = Pixels(Monitor.Pixels), ["workArea"] = Pixels(Monitor.WorkPixels), ["scale"] = Monitor.Scale,
    };

    private static JsonObject Pixels(Rect rect) => new()
    {
        ["x"] = (int)rect.X, ["y"] = (int)rect.Y, ["width"] = (int)rect.Width, ["height"] = (int)rect.Height,
    };
}

internal sealed record WindowsControlPlan(string RequestId, string CreatedAt, string? WidgetId, long BaseVersion,
    Dictionary<string, DesktopWidgetPlacement> Placements, Dictionary<string, string?> LocalBefore,
    Dictionary<string, long?> Versions, string[]? Open, ControlTheme? DeviceTheme, bool SetsPreset, ControlPreset? Preset,
    string? DisplaySignature);

internal sealed class WindowsControlState
{
    public string? DeviceId { get; set; }
    public string? CreatedAt { get; set; }
    public ControlTheme? DeviceTheme { get; set; }
    public ControlTheme? PendingDeviceTheme { get; set; }
    public ControlTheme? AccountTheme { get; set; }
    public WindowsControlPlan? Pending { get; set; }
}

internal sealed class ControlRejected(string reason) : Exception(reason)
{
    internal string Reason => Message;
}

internal static class WindowsControlPlanning
{
    private static readonly string[] Geometry = ["monitor", "x", "y", "width", "height"];
    private static readonly string[] Options = ["layer", "locked", "opacity", "scale", "items", "themeOverride"];
    private static readonly string[] Device = ["theme", "accent", "presetId", "presetGeneration", "presetVersion"];

    internal static bool IsGeometry(JsonObject changes) => Geometry.Any(changes.ContainsKey);

    internal static string? LocalFingerprint(DesktopLayout layout, string uid, string id)
    {
        var open = layout.OpenWidgets.GetValueOrDefault(uid)?.Contains(id) == true;
        var placement = layout.FindPlacement(uid, id);
        return open || placement != null ? JsonSerializer.Serialize(new { open, placement }) : null;
    }

    internal static string DisplaySignature(IEnumerable<ControlDisplay> displays) =>
        string.Join("|", displays.Select(display => display.Fields().ToJsonString()));

    internal static WindowsControlPlan Build(ControlDocument request, ControlDocument device,
        IReadOnlyDictionary<string, ControlDocument> copies, DesktopLayout layout, string uid, IReadOnlyList<ControlDisplay> displays,
        bool editing, bool canReplace, IReadOnlyList<ControlDocument>? presetRows = null,
        DesktopWidgetCatalog? catalog = null)
    {
        catalog ??= DesktopWidgetCatalog.Windows;
        var changes = request.Fields["changes"] as JsonObject ?? throw new ControlRejected("invalid");
        if (changes.Count == 0) throw new ControlRejected("invalid");
        var baseVersion = request.Number("baseVersion");
        var createdAt = device.Text("createdAt") ?? throw new InvalidDataException("Missing device creation time.");
        var placements = new Dictionary<string, DesktopWidgetPlacement>(StringComparer.Ordinal);
        var before = new Dictionary<string, string?>(StringComparer.Ordinal);
        var versions = new Dictionary<string, long?>(StringComparer.Ordinal);
        string[]? open = null;
        string? displaySignature = null;
        ControlTheme? theme = null;
        ControlPreset? preset = null;
        var setsPreset = false;
        var widgetId = request.Text("widgetId");

        if (request.Text("target") == "widget")
        {
            // The request slot and version belong to the retired copy. Firestore acknowledges only that ID.
            if (WidgetEntry.IsLegacyHabitId(widgetId) || GeuttunDeckRoutes.IsLegacy(widgetId)) throw new ControlRejected("conflict");
            if (WidgetEntry.IsRetiredWidgetId(widgetId) || widgetId != null && !catalog.OwnsCopy(widgetId)) throw new ControlRejected("unsupported");
            if (widgetId == null || WidgetEntry.ById(widgetId) is not { } entry ||
                !copies.TryGetValue(widgetId, out var copy) ||
                layout.OpenWidgets.GetValueOrDefault(uid)?.Contains(widgetId) != true ||
                layout.FindPlacement(uid, widgetId) is not { } current)
                throw new ControlRejected("invalid");
            Keys(changes, Geometry.Concat(Options));
            if (copy.Number("version") != baseVersion || !SameLocalCopy(copy, current, widgetId))
                throw new ControlRejected("conflict");
            if (editing || current.Window.LockPosition && IsGeometry(changes))
                throw new ControlRejected("locked");
            var next = Clone(current);
            ApplyWidgetOptions(widgetId, next, changes);
            if (IsGeometry(changes))
            {
                ApplyGeometry(next, entry, changes, DeviceRegistry.Copy(widgetId, current), displays);
                displaySignature = DisplaySignature(displays);
            }
            Add(widgetId, next);
        }
        else
        {
            if (request.Text("target") != "device") throw new ControlRejected("unsupported");
            Keys(changes, Device);
            if (device.Number("settingsVersion") != baseVersion || layout.ControlState(uid)?.PendingDeviceTheme != null)
                throw new ControlRejected("conflict");
            if (editing) throw new ControlRejected("locked");
            theme = ControlTheme.ParseChange(ControlTheme.From(device.Fields), changes);
            preset = Preset(changes, out setsPreset);
            if (preset != null)
            {
                if (presetRows == null) throw new ControlRejected("conflict");
                if (!canReplace) throw new ControlRejected("locked");
                if (displays.Count == 0) throw new ControlRejected("invalid");
                displaySignature = DisplaySignature(displays);
                // Prefer current windows to their former standalone entries.
                foreach (var row in presetRows.OrderBy(row => row.Text("type") switch
                {
                    WidgetEntry.LegacyTodayHabitId or WidgetEntry.LegacyCalendarId => 1,
                    var type when GeuttunDeckRoutes.IsLegacy(type) => 1,
                    var type when WidgetEntry.IsLegacyHabitId(type) => 2,
                    _ => 0,
                }))
                {
                    var type = row.Text("type");
                    if (WidgetEntry.IsRetiredWidgetId(type) && type != WidgetEntry.LegacyCalendarId || GeuttunDeckRoutes.IsRetired(type)) continue;
                    if (type == null || WidgetEntry.ById(type) is not { } entry || !entry.CanOpen(uid))
                        throw new ControlRejected("unsupported");
                    if (!catalog.Includes(entry)) continue;
                    var id = entry.Id;
                    if (placements.ContainsKey(id))
                    {
                        if (type != id) continue;
                        throw new ControlRejected("invalid");
                    }
                    var current = layout.FindPlacement(uid, id);
                    if (current?.Window.LockPosition == true && layout.OpenWidgets.GetValueOrDefault(uid)?.Contains(id) == true)
                        throw new ControlRejected("locked");
                    var next = current == null ? new DesktopWidgetPlacement() : Clone(current);
                    var opts = row.Fields["options"] as JsonObject ?? new();
                    Keys(opts, Options);
                    // A saved preset holds a complete override, unlike the patch in a widget request.
                    if (opts.ContainsKey("themeOverride")) next.ControlTheme = null;
                    if ((type == WidgetEntry.LegacyTodayHabitId || GeuttunDeckRoutes.IsLegacy(type)) && opts.ContainsKey("items"))
                    {
                        // Retired views used different display items. Keep their shared layout options.
                        opts = (JsonObject)opts.DeepClone();
                        opts.Remove("items");
                    }
                    if (type == WidgetEntry.LegacyCalendarId && opts["items"] is JsonArray)
                    {
                        // A standalone calendar preset did not describe clock and weather visibility.
                        opts = (JsonObject)opts.DeepClone();
                        var items = (JsonArray)opts["items"]!;
                        foreach (var part in new[] { "date", "weather", "forecast" }) items.Add(part);
                    }
                    ApplyWidgetOptions(id, next, opts);
                    var slot = row.Number("monitorSlot");
                    if (slot is < 0 or >= 8) throw new ControlRejected("invalid");
                    var display = displays[slot < displays.Count ? (int)slot : 0];
                    var rect = row.Fields["rect"] as JsonObject ?? throw new ControlRejected("invalid");
                    var work = display.Monitor.Work;
                    Place(next, entry, display, new Rect(
                        work.X + Number(rect["x"], 0, 1) * work.Width,
                        work.Y + Number(rect["y"], 0, 1) * work.Height,
                        Number(rect["width"], double.Epsilon, 1) * work.Width,
                        Number(rect["height"], double.Epsilon, 1) * work.Height), false, displays[0].Monitor.Scale);
                    Add(id, next);
                }

                if (placements.Count == 0 && presetRows.Count > 0)
                    throw new ControlRejected("unsupported");

                // A pending preset can resume before the next ordinary device report.
                foreach (var id in copies.Keys.Where(catalog.OwnsCopy).Where(id => WidgetEntry.IsRetiredWidgetId(id) || WidgetEntry.IsLegacyHabitId(id) || GeuttunDeckRoutes.IsLegacy(id)))
                    Track(id);
                open = placements.Keys.ToArray();
                foreach (var old in catalog.ToRestore(layout, uid).Where(entry => !placements.ContainsKey(entry.Id)))
                {
                    if (layout.FindPlacement(uid, old.Id)?.Window.LockPosition == true) throw new ControlRejected("locked");
                    Track(old.Id);
                }
                foreach (var id in before.Keys)
                    if (WidgetEntry.ById(id)?.Id == id && layout.OpenWidgets.GetValueOrDefault(uid)?.Contains(id) == true &&
                        !MatchesLocalCopy(id))
                        throw new ControlRejected("conflict");
            }
        }
        return new(request.Id, createdAt, widgetId, baseVersion, placements, before, versions, open, theme,
            setsPreset, preset, displaySignature);

        bool MatchesLocalCopy(string id) =>
            copies.TryGetValue(id, out var copy) && layout.FindPlacement(uid, id) is { } placement &&
            SameLocalCopy(copy, placement, id);

        void Track(string id)
        {
            before[id] = LocalFingerprint(layout, uid, id);
            versions[id] = copies.TryGetValue(id, out var previous) ? previous.Number("version") : null;
        }

        void Add(string id, DesktopWidgetPlacement placement)
        {
            placements.Add(id, placement);
            Track(id);
        }
    }

    internal static ControlPreset? Preset(JsonObject changes, out bool setsPreset)
    {
        setsPreset = changes.ContainsKey("presetId");
        if (changes.ContainsKey("presetGeneration") != setsPreset || changes.ContainsKey("presetVersion") != setsPreset)
            throw new ControlRejected("invalid");
        if (!setsPreset || changes["presetId"] == null && changes["presetGeneration"] == null && changes["presetVersion"] == null)
            return null;
        var id = WindowsControlRest.GetText(changes["presetId"]);
        var generation = WindowsControlRest.GetText(changes["presetGeneration"]);
        var version = WindowsControlRest.GetLong(changes["presetVersion"]);
        if (!SafeId(id) || !SafeId(generation) || version is not > 0) throw new ControlRejected("invalid");
        return new(id!, generation!, version.Value);
    }

    private static bool SafeId(string? id) => id is { Length: > 0 and <= 64 } &&
        id.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_');

    internal static bool SameLocalCopy(ControlDocument doc, DesktopWidgetPlacement placement, string id) =>
        SameFields(doc, DeviceRegistry.Copy(id, placement));

    internal static bool SameFields(ControlDocument doc, DeviceWidgetCopy copy)
    {
        var fields = CopyFields(copy, doc.Number("version"));
        foreach (var (key, expected) in fields)
        {
            if (key == "schemaVersion") continue;
            if (key == "themeOverride" && doc.Fields[key] == null && expected is JsonObject { Count: 0 }) continue;
            if (!JsonNode.DeepEquals(doc.Fields[key], expected)) return false;
        }
        return true;
    }

    internal static JsonObject CopyFields(DeviceWidgetCopy copy, long version) => new()
    {
        ["schemaVersion"] = 2, ["kind"] = copy.Kind, ["monitor"] = copy.Monitor,
        ["x"] = copy.X, ["y"] = copy.Y, ["width"] = copy.Width, ["height"] = copy.Height,
        ["layer"] = copy.Topmost ? "topmost" : "desktop", ["locked"] = copy.Locked,
        ["opacity"] = copy.Opacity, ["scale"] = copy.Scale, ["items"] = WindowsControlRest.Strings(copy.Items),
        ["themeOverride"] = copy.Theme?.ToFields() ?? new JsonObject(), ["version"] = version,
    };

    private static DesktopWidgetPlacement Clone(DesktopWidgetPlacement placement) =>
        JsonSerializer.Deserialize<DesktopWidgetPlacement>(JsonSerializer.SerializeToUtf8Bytes(placement))!;

    private static void Keys(JsonObject changes, IEnumerable<string> supported)
    {
        if (changes.Any(field => !supported.Contains(field.Key))) throw new ControlRejected("unsupported");
    }

    private static void ApplyWidgetOptions(string id, DesktopWidgetPlacement next, JsonObject changes)
    {
        if (changes.ContainsKey("layer"))
            next.Window = next.Window with { AlwaysOnTop = WindowsControlRest.GetText(changes["layer"]) switch
            {
                "desktop" => false, "topmost" => true, _ => throw new ControlRejected("invalid"),
            }};
        if (changes.ContainsKey("locked"))
            next.Window = next.Window with { LockPosition = changes["locked"]?.GetValueKind() switch
            {
                JsonValueKind.True => true, JsonValueKind.False => false, _ => throw new ControlRejected("invalid"),
            }};
        if (changes.ContainsKey("opacity"))
            next.Window = next.Window with { OpacityPercent = (int)Integer(changes["opacity"], 10, 100) };
        if (changes.ContainsKey("scale"))
            next.ScalePercent = (int)Integer(changes["scale"], 25, 400);
        if (changes.ContainsKey("items"))
        {
            var parts = WidgetPresentation.Parts(id).Select(part => part.Key).ToHashSet();
            if (changes["items"] is not JsonArray items) throw new ControlRejected("invalid");
            var visible = new HashSet<string>(StringComparer.Ordinal);
            foreach (var value in items)
            {
                var part = WindowsControlRest.GetText(value);
                if (part == null || !parts.Contains(part) || !visible.Add(part)) throw new ControlRejected("invalid");
            }
            foreach (var key in parts)
            {
                if (id == "system") WidgetPresentation.SetCustomSystemPart(next, key, visible.Contains(key));
                else next.SetVisible(key, visible.Contains(key));
            }
        }
        if (changes.ContainsKey("themeOverride"))
        {
            if (changes["themeOverride"] == null) next.ControlTheme = null;
            else
            {
                var choice = changes["themeOverride"] as JsonObject ?? throw new ControlRejected("invalid");
                if (choice.Count == 0 || choice.Any(field => field.Key is not ("theme" or "accent")))
                    throw new ControlRejected("invalid");
                next.ControlTheme = ControlTheme.ParseChange(next.ControlTheme ?? new(), choice);
            }
        }
    }

    private static void ApplyGeometry(DesktopWidgetPlacement placement, WidgetEntry entry, JsonObject changes,
        DeviceWidgetCopy copy, IReadOnlyList<ControlDisplay> displays)
    {
        if (displays.Count == 0) throw new ControlRejected("invalid");
        var monitorName = changes.ContainsKey("monitor") ? WindowsControlRest.GetText(changes["monitor"]) : copy.Monitor;
        if (changes["monitor"] != null && monitorName == null) throw new ControlRejected("invalid");
        var x = Coordinate("x", copy.X, -100000, 100000);
        var y = Coordinate("y", copy.Y, -100000, 100000);
        var width = Coordinate("width", copy.Width, double.Epsilon, 20000);
        var height = Coordinate("height", copy.Height, double.Epsilon, 20000);
        var primaryScale = displays[0].Monitor.Scale;
        if (monitorName == null)
        {
            var pixels = new Rect(x * primaryScale, y * primaryScale, width * primaryScale, height * primaryScale);
            var center = new Point(pixels.X + pixels.Width / 2, pixels.Y + pixels.Height / 2);
            var target = displays.FirstOrDefault(screen => screen.Monitor.Pixels.Contains(center)) ?? displays[0];
            var scale = target.Monitor.Scale;
            Place(placement, entry, target, new Rect(pixels.X / scale, pixels.Y / scale, pixels.Width / scale, pixels.Height / scale), true, primaryScale);
        }
        else
        {
            var target = displays.FirstOrDefault(screen => screen.Name == monitorName) ?? throw new ControlRejected("invalid");
            var work = target.Monitor.Work;
            Place(placement, entry, target, new Rect(work.X + x, work.Y + y, width, height), false, primaryScale);
        }

        double Coordinate(string key, double previous, double min, double max) =>
            changes.ContainsKey(key) ? Number(changes[key], min, max) : previous;
    }

    private static void Place(DesktopWidgetPlacement placement, WidgetEntry entry, ControlDisplay target,
        Rect raw, bool absolute, double primaryScale)
    {
        var work = target.Monitor.Work;
        // The native launcher is intentionally narrower than the standard widget frame.
        var minimum = entry.Surface == DesktopSurface.QuickLauncher
            ? ProPigWindow.LauncherBaseSize(.5) : new Size(240, 230);
        var size = WidgetPresentation.FitSize(entry, new Size(Math.Max(minimum.Width, raw.Width), Math.Max(minimum.Height, raw.Height)), work.Size);
        if (size.Width < minimum.Width || size.Height < minimum.Height) throw new ControlRejected("invalid");
        var fitted = WidgetMonitor.Fit(work, new Rect(raw.Location, size));
        // Store the geometry SetWindowPos can realize, so a restart's first DPI event does not
        // look like an intervening local edit while an acknowledged result is in the journal.
        var rect = new Rect(PixelDip(fitted.X), PixelDip(fitted.Y), PixelDip(fitted.Width), PixelDip(fitted.Height));
        placement.Left = rect.Left;
        placement.Top = rect.Top;
        placement.Width = rect.Width;
        placement.Height = rect.Height;
        // On restart the launcher can otherwise mistake a pixel-rounded rectangle for
        // a different historic profile or button count with nearly the same aspect.
        if (entry.Surface == DesktopSurface.QuickLauncher && placement.LauncherSizing?.For(rect.Width, rect.Height) == null)
            placement.LauncherSizing = new(rect.Width, rect.Height, ProPigWindow.LauncherPresetScale(rect.Size));
        placement.MonitorAnchor = new(target.Monitor.Device, rect.Left - work.Left, rect.Top - work.Top);
        var ratio = target.Monitor.Scale / primaryScale;
        placement.ControlAbsolute = absolute ? new(rect.Left * ratio, rect.Top * ratio, rect.Width * ratio, rect.Height * ratio) : null;

        double PixelDip(double value) => Math.Round(value * target.Monitor.Scale) / target.Monitor.Scale;
    }

    private static long Integer(JsonNode? data, int min, int max) =>
        WindowsControlRest.GetLong(data) is long number && number >= min && number <= max ? number : throw new ControlRejected("invalid");

    private static double Number(JsonNode? data, double min, double max) =>
        data is JsonValue { } node && node.GetValueKind() == JsonValueKind.Number &&
        double.TryParse(node.ToJsonString(), System.Globalization.CultureInfo.InvariantCulture, out var number) &&
        double.IsFinite(number) && number >= min && number <= max ? number : throw new ControlRejected("invalid");
}
