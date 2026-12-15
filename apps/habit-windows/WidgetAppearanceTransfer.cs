namespace ProPig.Habits;

internal sealed record WidgetAppearanceRecipient(string Id, string Name, bool IsOpen);
internal sealed record WidgetAppearanceUndo(string Message, bool Retry = false);
internal sealed record WidgetAppearanceResult(string Message, Func<WidgetAppearanceUndo>? Undo = null);
internal sealed record WidgetAppearanceTransfer(Func<IReadOnlyList<WidgetAppearanceRecipient>> List,
    Func<IReadOnlyCollection<string>, WidgetAppearanceResult> Apply);

internal static class WidgetAppearanceCopy
{
    internal readonly record struct Change(WidgetWindowOptions Before, WidgetWindowOptions After);

    internal static Dictionary<string, Change> Apply(DesktopLayout layout, string sourceId, IEnumerable<string> requested)
    {
        var source = layout.Placement(sourceId).Window;
        var changes = new Dictionary<string, Change>(StringComparer.Ordinal);
        foreach (var id in requested.Distinct(StringComparer.Ordinal).Where(id => id != sourceId))
        {
            var target = layout.Placement(id);
            var before = target.Window;
            var after = ProPigWindow.WithIdleDim(ProPigWindow.WithOpacity(before, Math.Clamp(source.OpacityPercent, 10, 100)),
                source.DimWhenIdle) with { ClearWhenActive = source.ClearWhenActive };
            if (before == after) continue;
            changes[id] = new(before, after);
            target.Window = after;
        }
        return changes;
    }

    internal static List<string> Undo(DesktopLayout layout, IReadOnlyDictionary<string, Change> changes, IReadOnlySet<string> eligible)
    {
        List<string> restored = [];
        foreach (var (id, change) in changes)
        {
            if (!eligible.Contains(id) || layout.FindPlacement(id) is not { } placement) continue;
            var current = placement.Window;
            // A later user edit to any copied field wins. Other current fields are never rolled back.
            if (current.OpacityPercent != change.After.OpacityPercent || current.ClearWhenActive != change.After.ClearWhenActive ||
                current.DimWhenIdle != change.After.DimWhenIdle || current.Backdrop != change.After.Backdrop ||
                change.Before.DimOnHover != change.After.DimOnHover && current.DimOnHover != change.After.DimOnHover) continue;
            placement.Window = current with { OpacityPercent = change.Before.OpacityPercent,
                DimWhenIdle = change.Before.DimWhenIdle,
                DimOnHover = change.Before.DimOnHover == change.After.DimOnHover ? current.DimOnHover : change.Before.DimOnHover,
                ClearWhenActive = change.Before.ClearWhenActive, Backdrop = change.Before.Backdrop };
            restored.Add(id);
        }
        return restored;
    }
}
