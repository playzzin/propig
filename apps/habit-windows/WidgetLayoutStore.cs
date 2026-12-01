using System.IO;
using System.Text.Json;
using System.Windows;

namespace ProPig.Habits;

internal sealed record WidgetMonitorAnchor(string? Device, double? X, double? Y)
{
    internal bool IsValid => !string.IsNullOrEmpty(Device) && X is double x && double.IsFinite(x) && Y is double y && double.IsFinite(y);
}

internal sealed record WidgetMonitor(nint Handle, string Device, Rect Pixels, Rect WorkPixels, double Scale, bool Primary)
{
    internal Rect Work => new(WorkPixels.Left / Scale, WorkPixels.Top / Scale, WorkPixels.Width / Scale, WorkPixels.Height / Scale);

    internal static (WidgetMonitor Monitor, Point Position)? Restore(DesktopWidgetPlacement placement, IReadOnlyList<WidgetMonitor> monitors)
    {
        if (placement.MonitorAnchor is { IsValid: true } anchor)
        {
            var target = monitors.FirstOrDefault(monitor => monitor.Device == anchor.Device);
            if (target == null) return null;
            var work = target.Work;
            return (target, new Point(work.Left + anchor.X!.Value, work.Top + anchor.Y!.Value));
        }

        if (placement.Left is not double left || placement.Top is not double top ||
            !double.IsFinite(left) || !double.IsFinite(top)) return null;
        // Older files stored absolute WPF DIPs with no originating monitor.
        // Test each screen in its own scale. A primary match breaks ambiguous ties.
        var legacy = monitors.OrderByDescending(monitor => monitor.Primary).FirstOrDefault(monitor =>
            monitor.Pixels.Contains(new Point(left * monitor.Scale, top * monitor.Scale)) &&
            left * monitor.Scale < monitor.Pixels.Right && top * monitor.Scale < monitor.Pixels.Bottom);
        return legacy == null ? null : (legacy, new Point(left, top));
    }

    internal static Rect Fit(Rect work, Rect bounds) => new(
        Math.Clamp(bounds.Left, work.Left, Math.Max(work.Left, work.Right - bounds.Width)),
        Math.Clamp(bounds.Top, work.Top, Math.Max(work.Top, work.Bottom - bounds.Height)),
        bounds.Width, bounds.Height);
}

internal class WidgetSelection
{
    public HashSet<string> GuestWidgets { get; set; } = new();
    public Dictionary<string, HashSet<string>> OpenWidgets { get; set; } = new();

    internal void SetOpen(string key, string? uid, bool open)
    {
        var saved = GuestWidgets;
        if (uid != null && (!OpenWidgets.TryGetValue(uid, out saved) || saved == null))
        {
            if (!open) return;
            OpenWidgets[uid] = saved = new();
        }
        if (open) saved.Add(key);
        else saved.Remove(key);
    }
}

internal enum MemoWindowChange { OpenNew, OpenExisting, ConfirmAccountCopy, Close }

internal sealed class DesktopLayout : WidgetSelection
{
    public Dictionary<string, DesktopWidgetPlacement> Placements { get; set; } = new();
    // Account profile -> note ID -> whether this editor still needs the new-note route.
    public Dictionary<string, Dictionary<string, bool>> OpenMemos { get; set; } = new();

    internal IEnumerable<MemoWindowTarget> MemosToRestore(string? uid)
    {
        if (uid == null) yield break;
        var legacy = (OpenWidgets?.GetValueOrDefault(uid) ?? []).OfType<string>()
            .Select(MemoWindowTarget.Parse).OfType<MemoWindowTarget>();
        var current = (OpenMemos?.GetValueOrDefault(PublicWidgetView.AccountProfileName(uid)) ?? [])
            .Where(pair => MemoWindowTarget.IsValidId(pair.Key)).Select(pair => new MemoWindowTarget(pair.Key, pair.Value));
        foreach (var group in current.Concat(legacy).GroupBy(note => note.Id))
            yield return new(group.Key, group.All(note => note.Creation));
    }

    internal void ChangeMemo(string uid, string id, MemoWindowChange change)
    {
        if (!MemoWindowTarget.IsValidId(id)) return;
        var profile = PublicWidgetView.AccountProfileName(uid);
        OpenMemos ??= new();
        var notes = OpenMemos.GetValueOrDefault(profile);
        // Move older open-widget keys with this note under the same atomic layout update.
        var legacy = OpenWidgets?.GetValueOrDefault(uid);
        var wasExisting = legacy?.Remove(new MemoWindowTarget(id, false).RestoreKey) == true;
        var wasNew = legacy?.Remove(new MemoWindowTarget(id, true).RestoreKey) == true;
        if (change == MemoWindowChange.Close)
        {
            if (notes?.Remove(id) == true && notes.Count == 0) OpenMemos.Remove(profile);
            return;
        }
        if (change == MemoWindowChange.ConfirmAccountCopy && notes?.ContainsKey(id) != true && !wasExisting && !wasNew)
            return; // A different session already closed this window.
        if (notes == null) OpenMemos[profile] = notes = new();
        notes[id] = change == MemoWindowChange.OpenNew && !wasExisting && notes.GetValueOrDefault(id, true);
    }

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
