using System.Text.Json;
using System.Text.Json.Serialization;

namespace ProPig.Habits;

internal sealed record WidgetPresetPlacement(
    [property: JsonRequired] double Left, [property: JsonRequired] double Top,
    [property: JsonRequired] double Width, [property: JsonRequired] double Height,
    WidgetMonitorAnchor? MonitorAnchor, int ScalePercent = 100)
{
    internal bool HasFiniteNumbers => double.IsFinite(Left) && double.IsFinite(Top) &&
        double.IsFinite(Width) && double.IsFinite(Height) &&
        (MonitorAnchor?.X is not double x || double.IsFinite(x)) &&
        (MonitorAnchor?.Y is not double y || double.IsFinite(y));
    internal bool IsValid => HasFiniteNumbers && Width > 0 && Height > 0;

    internal void ApplyTo(DesktopWidgetPlacement placement)
    {
        placement.Left = Left;
        placement.Top = Top;
        placement.Width = Width;
        placement.Height = Height;
        placement.MonitorAnchor = MonitorAnchor;
        placement.ScalePercent = WidgetPresentation.ValidScale(ScalePercent);
    }
}

internal sealed record WidgetLayoutPreset(string Name, Dictionary<string, WidgetPresetPlacement> Windows)
{
    internal const int MaxNameLength = 48;
    internal const string PreviousName = "전환 전 배치";
    internal static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;

    internal static bool ValidName(string? name) => name is { Length: > 0 and <= MaxNameLength } &&
        name == name.Trim() && !name.Any(char.IsControl);

    internal bool CanApply(string? uid) => Windows is { Count: > 0 } && Windows.All(pair =>
        WidgetEntry.ById(pair.Key)?.CanOpen(uid) == true && pair.Value is { IsValid: true });

    // Keep the optional payload separate from active placement deserialization.
    internal static List<WidgetLayoutPreset> Read(DesktopLayout layout, string? uid)
    {
        if (layout.SavedLayouts is not { ValueKind: JsonValueKind.Object } profiles ||
            !profiles.TryGetProperty(PublicWidgetView.AccountProfileName(uid), out var items) ||
            items.ValueKind != JsonValueKind.Array) return [];

        var presets = new List<WidgetLayoutPreset>();
        var names = new HashSet<string>(Names);
        foreach (var item in items.EnumerateArray())
        {
            try
            {
                if (item.Deserialize<WidgetLayoutPreset>() is { } preset &&
                    preset.Windows?.Values.Any(window => window is { HasFiniteNumbers: false }) != true &&
                    ValidName(preset.Name) && names.Add(preset.Name))
                    presets.Add(preset);
            }
            catch (JsonException) { /* An unreadable entry cannot be applied. */ }
        }
        return presets;
    }

    internal static void Write(DesktopLayout layout, string? uid, List<WidgetLayoutPreset> presets)
    {
        var profiles = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        if (layout.SavedLayouts is { ValueKind: JsonValueKind.Object } stored)
            foreach (var profile in stored.EnumerateObject()) profiles[profile.Name] = profile.Value;
        var key = PublicWidgetView.AccountProfileName(uid);
        if (presets.Count == 0) profiles.Remove(key);
        else profiles[key] = JsonSerializer.SerializeToElement(presets);
        layout.SavedLayouts = profiles.Count == 0 ? null : JsonSerializer.SerializeToElement(profiles);
    }
}
