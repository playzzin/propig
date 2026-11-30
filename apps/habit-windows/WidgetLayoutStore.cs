using System.IO;
using System.Text.Json;

namespace ProPig.Habits;

internal class WidgetSelection
{
    public HashSet<string> GuestWidgets { get; set; } = new();
    public Dictionary<string, HashSet<string>> OpenWidgets { get; set; } = new();
}

internal sealed class DesktopLayout : WidgetSelection
{
    public Dictionary<string, DesktopWidgetPlacement> Placements { get; set; } = new();

    internal DesktopWidgetPlacement Placement(string id)
    {
        if (!Placements.TryGetValue(id, out var placement))
            Placements[id] = placement = new();
        return placement;
    }

    internal static DesktopLayout FromLegacy(Choices old)
    {
        var layout = new DesktopLayout { GuestWidgets = old.GuestWidgets ?? new(), OpenWidgets = old.OpenWidgets ?? new() };
        layout.Placements["habit"] = new()
        {
            Left = old.Left, Top = old.Top, Width = old.Width, Height = old.Height
        };
        foreach (var entry in WidgetEntry.All)
        {
            if (entry.Surface is DesktopSurface surface && old.DesktopWidgets?.GetValueOrDefault(surface) is { } placement)
                layout.Placements[entry.Id] = placement;
        }
        return layout;
    }
}

internal sealed class WidgetLayoutStore
{
    private readonly WidgetSettingsFile<DesktopLayout> file;
    private readonly WidgetSettingsFile<Choices> legacy;

    internal WidgetLayoutStore(string dataDirectory, string? applicationId)
    {
        file = new(Path.Combine(dataDirectory, "WidgetLayouts", (applicationId ?? "unpackaged") + ".json"));
        legacy = new(Path.Combine(dataDirectory, "widget.json"));
    }

    // Merge just the requested change into the latest layout, including across Windows sessions.
    internal DesktopLayout ReadOrUpdate(Action<DesktopLayout>? change = null) => file.ReadOrUpdate(ImportLegacy, change, persistNew: true);

    private DesktopLayout ImportLegacy()
    {
        try { return DesktopLayout.FromLegacy(legacy.ReadOrUpdate(() => new())); }
        catch (JsonException) { return new(); }
    }
}
