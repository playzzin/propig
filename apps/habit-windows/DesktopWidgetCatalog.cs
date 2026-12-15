namespace ProPig.Habits;

// Only the installed catalog grants access to a window. WidgetEntry.All also describes old
// records that still have to round-trip through layouts, backups and account cleanup.
internal sealed class DesktopWidgetCatalog
{
    internal static DesktopWidgetCatalog Windows { get; } = new(
        [WidgetEntry.ForSurface(DesktopSurface.GeuttunXL), WidgetEntry.QuickLauncher]);

    private readonly HashSet<WidgetEntry> entries;
    internal IReadOnlyList<WidgetEntry> Listed { get; }
    internal GeuttunDeckModel Deck { get; }
    internal bool HasRecords => Includes(WidgetEntry.DetachedMemo);
    internal bool Compact => Listed.Count == 2 && Includes(WidgetEntry.QuickLauncher) &&
        Includes(WidgetEntry.ForSurface(DesktopSurface.GeuttunXL));

    internal DesktopWidgetCatalog(IEnumerable<WidgetEntry> registered, GeuttunDeckModel? deck = null)
    {
        Deck = deck ?? GeuttunXL.Model;
        var ordered = registered.Distinct().ToArray();
        entries = ordered.ToHashSet();
        Listed = ordered.Where(entry => !entry.OpensInMainWindow && entry != WidgetEntry.DetachedMemo).ToArray();
    }

    internal bool Includes(WidgetEntry? entry) => entry != null && entries.Contains(entry.Canonical);
    // A missing local window does not mean that a copy owned by another build was deleted.
    internal bool OwnsCopy(string id) => !Compact || Listed.Any(entry => entry.Id == id);
    internal bool CanOpen(WidgetEntry entry, string? uid) => Includes(entry) && entry.CanOpen(uid);

    // Ignore retired windows in a mixed preset. Never close both apps for an old preset
    // that doesn't describe either one. An empty "previous" preset is intentional.
    internal bool Supports(WidgetLayoutPreset preset) => preset.Windows != null &&
        (preset.Windows.Count == 0 && preset.Name == WidgetLayoutPreset.PreviousName ||
         Listed.Any(entry => preset.Windows.ContainsKey(entry.Id)));

    internal IEnumerable<WidgetEntry> ToRestore(WidgetSelection choices, string? uid)
    {
        var saved = uid == null ? choices.GuestWidgets : choices.OpenWidgets.GetValueOrDefault(uid);
        return Listed.Where(entry => entry.CanOpen(uid) && saved?.Contains(entry.Id) == true);
    }

    internal bool Accepts(string id)
    {
        if (id is "main" or PcWidgetWindows.StartScreen) return true;
        if (id.StartsWith("geuttun-xl/", StringComparison.Ordinal)) return PcWidgetWindows.ParseTarget(["propig-widgets:" + id]) == id;
        if (id.StartsWith("dock/", StringComparison.Ordinal)) return Includes(WidgetEntry.ById("usage"));
        return Includes(PcWidgetWindows.SettingsEntry(id) ?? WidgetEntry.ById(id));
    }
}
