using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;

namespace ProPig.Habits;

internal sealed record WidgetPresetRect(double X, double Y, double Width, double Height)
{
    internal bool IsValid => X is >= 0 and <= 1 && Y is >= 0 and <= 1 && Width is > 0 and <= 1 && Height is > 0 and <= 1;
}

internal sealed record WidgetPresetDisplay(int MonitorSlot, WidgetPresetRect Rect, double WorkWidth, double WorkHeight,
    double Scale, int MonitorCount, string? StableId)
{
    private const int PortableSlots = 8;
    internal bool HasFiniteNumbers => Rect != null && double.IsFinite(Rect.X) && double.IsFinite(Rect.Y) &&
        double.IsFinite(Rect.Width) && double.IsFinite(Rect.Height) && double.IsFinite(WorkWidth) &&
        double.IsFinite(WorkHeight) && double.IsFinite(Scale);
    internal bool IsValid => MonitorSlot is >= 0 and < PortableSlots && MonitorSlot < MonitorCount && Rect is { IsValid: true } &&
        WorkWidth > 0 && WorkHeight > 0 && Scale > 0 && HasFiniteNumbers;

    internal static WidgetMonitor[] Order(IEnumerable<WidgetMonitor> monitors) => monitors.OrderByDescending(monitor => monitor.Primary)
        .ThenBy(monitor => monitor.Pixels.Left).ThenBy(monitor => monitor.Pixels.Top)
        .ThenBy(monitor => monitor.StableId ?? monitor.Device, StringComparer.Ordinal).ToArray();

    internal static WidgetPresetDisplay? Capture(Rect bounds, WidgetMonitorAnchor? anchor, WidgetMonitor[] ordered)
    {
        if (anchor is not { IsValid: true }) return null;
        var slot = Array.FindIndex(ordered, monitor => monitor.Device == anchor.Device);
        if (slot is < 0 or >= PortableSlots) return null;
        var monitor = ordered[slot];
        var work = monitor.WorkPixels;
        var width = Math.Min(bounds.Width * monitor.Scale / work.Width, 1);
        var height = Math.Min(bounds.Height * monitor.Scale / work.Height, 1);
        // Fit only the portable rectangle. The local DIP bounds and anchor are kept verbatim.
        var rect = new WidgetPresetRect(Math.Clamp(anchor.X!.Value * monitor.Scale / work.Width, 0, 1 - width),
            Math.Clamp(anchor.Y!.Value * monitor.Scale / work.Height, 0, 1 - height), width, height);
        return new(slot, rect, work.Width, work.Height, monitor.Scale, ordered.Length, monitor.StableId);
    }
}

internal sealed record WidgetPresetPlacement(
    [property: JsonRequired] double Left, [property: JsonRequired] double Top,
    [property: JsonRequired] double Width, [property: JsonRequired] double Height,
    WidgetMonitorAnchor? MonitorAnchor, int ScalePercent = 100, WidgetPresetDisplay? Display = null)
{
    internal bool HasFiniteNumbers => double.IsFinite(Left) && double.IsFinite(Top) &&
        double.IsFinite(Width) && double.IsFinite(Height) &&
        (MonitorAnchor?.X is not double x || double.IsFinite(x)) &&
        (MonitorAnchor?.Y is not double y || double.IsFinite(y)) && Display?.HasFiniteNumbers != false;
    internal bool IsValid => HasFiniteNumbers && Width > 0 && Height > 0;

    internal void ApplyTo(DesktopWidgetPlacement placement, WidgetMonitor[]? ordered = null)
    {
        placement.ControlAbsolute = null;
        placement.Left = Left;
        placement.Top = Top;
        placement.Width = Width;
        placement.Height = Height;
        placement.MonitorAnchor = MonitorAnchor;
        placement.ScalePercent = WidgetPresentation.ValidScale(ScalePercent);
        if (ordered is not { Length: > 0 }) return;

        if (Display is not { IsValid: true } display)
        {
            // Earlier candidates had only local geometry. Prefer it, then use the saved DIP offset on slot zero.
            if (WidgetMonitor.Restore(placement, ordered) != null) return;
            var primary = ordered[0];
            SetTarget(primary, MonitorAnchor is { IsValid: true } anchor ? anchor.X!.Value : Left,
                MonitorAnchor is { IsValid: true } fallback ? fallback.Y!.Value : Top, Width, Height);
            return;
        }

        var same = display.StableId == null
            ? ordered.FirstOrDefault(monitor => monitor.Device == MonitorAnchor?.Device)
            : ordered.FirstOrDefault(monitor => monitor.StableId == display.StableId)
                ?? ordered.FirstOrDefault(monitor => monitor.StableId == null && monitor.Device == MonitorAnchor?.Device);
        var target = same ?? (display.StableId == null && display.MonitorCount == ordered.Length
            ? ordered[display.MonitorSlot] : ordered[0]);
        if (same != null && MonitorAnchor is { IsValid: true } exact && target.Device == exact.Device &&
            display.WorkWidth == target.WorkPixels.Width && display.WorkHeight == target.WorkPixels.Height && display.Scale == target.Scale)
            return;

        var work = target.Work;
        SetTarget(target, display.Rect.X * work.Width, display.Rect.Y * work.Height,
            display.Rect.Width * work.Width, display.Rect.Height * work.Height);

        void SetTarget(WidgetMonitor monitor, double x, double y, double width, double height)
        {
            var workArea = monitor.Work;
            // Resolve independent of the focused window and other widgets in the current layout.
            var bounds = WidgetMonitor.Fit(workArea, new Rect(workArea.Left + x, workArea.Top + y,
                Math.Min(width, workArea.Width), Math.Min(height, workArea.Height)));
            placement.Left = bounds.Left;
            placement.Top = bounds.Top;
            placement.Width = bounds.Width;
            placement.Height = bounds.Height;
            placement.MonitorAnchor = new(monitor.Device, bounds.Left - workArea.Left, bounds.Top - workArea.Top);
        }
    }
}

internal sealed record WidgetLayoutPreset(string Name, Dictionary<string, WidgetPresetPlacement> Windows)
{
    internal const int MaxNameLength = 48;
    internal const string PreviousName = "전환 전 배치";
    internal static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;

    internal static bool ValidName(string? name) => name is { Length: > 0 and <= MaxNameLength } &&
        name == name.Trim() && !name.Any(char.IsControl);

    private static bool CanApplyWindow(string id) => !WidgetEntry.IsRetiredWidgetId(id) && !GeuttunDeckRoutes.IsRetired(id) && !WidgetEntry.IsLegacyHabitId(id);

    internal bool CanApply(string? uid, DesktopWidgetCatalog? catalog = null)
    {
        if (Windows == null) return false;
        var windows = Windows.Where(pair => CanApplyWindow(pair.Key) &&
            (catalog == null || WidgetEntry.ById(pair.Key) is not { } known || catalog.Includes(known))).ToArray();
        return (windows.Length > 0 || Name == PreviousName && Windows.Count == 0) && windows.All(pair =>
            WidgetEntry.ById(pair.Key)?.CanOpen(uid) == true && pair.Value is { IsValid: true });
    }

    // Keep the optional payload separate from active placement deserialization.
    internal static List<WidgetLayoutPreset> Read(JsonElement? payload, string profile)
    {
        if (payload is not { ValueKind: JsonValueKind.Object } profiles ||
            !profiles.TryGetProperty(profile, out var items) ||
            items.ValueKind != JsonValueKind.Array) return [];

        var presets = new List<WidgetLayoutPreset>();
        var names = new HashSet<string>(Names);
        foreach (var item in items.EnumerateArray())
        {
            try
            {
                if (item.Deserialize<WidgetLayoutPreset>() is { } preset &&
                    preset.Windows?.Any(row => !WidgetEntry.IsRetiredWidgetId(row.Key) && !GeuttunDeckRoutes.IsRetired(row.Key) && row.Value is { HasFiniteNumbers: false }) != true &&
                    ValidName(preset.Name) && names.Add(preset.Name))
                {
                    // Preserve the old keys for older builds and apply the current window IDs.
                    WidgetEntry.MergeLegacyHabitWindows(preset.Windows, window => window.IsValid);
                    GeuttunDeckRoutes.Migrate(preset.Windows);
                    if (preset.Windows?.GetValueOrDefault(WidgetEntry.LegacyCalendarId) is { IsValid: true } calendar)
                        preset.Windows.TryAdd("clock", calendar);
                    if (preset.Windows != null)
                    {
                        var hadWindows = preset.Windows.Count > 0;
                        foreach (var id in preset.Windows.Keys.Where(WidgetEntry.IsRemovedWidgetId).ToArray())
                            preset.Windows.Remove(id);
                        if (hadWindows && preset.Windows.Count == 0 && preset.Name != PreviousName) continue;
                    }
                    presets.Add(preset);
                }
            }
            catch (JsonException) { /* An unreadable entry cannot be applied. */ }
        }
        return presets;
    }

    internal static JsonElement? Write(JsonElement? payload, string profile, List<WidgetLayoutPreset> presets)
    {
        var profiles = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        if (payload is { ValueKind: JsonValueKind.Object } stored)
            foreach (var item in stored.EnumerateObject()) profiles[item.Name] = item.Value;
        if (presets.Count == 0) profiles.Remove(profile);
        else profiles[profile] = JsonSerializer.SerializeToElement(presets);
        return profiles.Count == 0 ? null : JsonSerializer.SerializeToElement(profiles);
    }
}
