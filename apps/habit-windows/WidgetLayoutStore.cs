using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;

namespace ProPig.Habits;

internal sealed record WidgetMonitorAnchor(string? Device, double? X, double? Y,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? StableId = null)
{
    internal bool IsValid => !string.IsNullOrEmpty(Device) && X is double x && double.IsFinite(x) && Y is double y && double.IsFinite(y);

    internal WidgetMonitor? Match(IReadOnlyList<WidgetMonitor> screens)
    {
        // Windows can reuse the same DISPLAY number for a different panel after a KVM switch.
        if (StableId is { Length: 32 } id && id.All(char.IsAsciiHexDigit) && screens.Any(s => s.StableId != null))
            return screens.FirstOrDefault(s => string.Equals(s.StableId, id, StringComparison.OrdinalIgnoreCase));
        return screens.FirstOrDefault(s => s.Device == Device);
    }

    internal bool WaitingForHome(string? observedDevice, IReadOnlyList<WidgetMonitor> screens)
    {
        var home = Match(screens);
        // Some USB docks expose the DISPLAY number before the interface ID.
        // Keep the last identified display while that scan is incomplete.
        if (home == null || StableId is { Length: 32 } && home.StableId == null) return true;
        // A restored window may already be on its original panel under the new name.
        return home.Device != Device && home.Device != observedDevice;
    }
}

internal sealed record WidgetMonitor(nint Handle, string Device, Rect Pixels, Rect WorkPixels, double Scale, bool Primary,
    string? StableId = null)
{
    internal Rect Work => new(WorkPixels.Left / Scale, WorkPixels.Top / Scale, WorkPixels.Width / Scale, WorkPixels.Height / Scale);

    internal static (WidgetMonitor Monitor, Point Position)? Restore(DesktopWidgetPlacement placement, IReadOnlyList<WidgetMonitor> monitors)
    {
        if (placement.MonitorAnchor is { IsValid: true } anchor)
        {
            var target = anchor.Match(monitors);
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

    // Older habit IDs restore through the single habit tracker window.
    internal void MergeLegacyHabitWindows()
    {
        foreach (var saved in OpenWidgets?.Values ?? Enumerable.Empty<HashSet<string>>())
            if (saved?.RemoveWhere(WidgetEntry.IsLegacyHabitId) > 0) saved.Add(WidgetEntry.HabitTracker.Id);
        if (GuestWidgets?.Remove(WidgetEntry.LegacyTodayHabitId) == true) GuestWidgets.Add(WidgetEntry.HabitTracker.Id);
    }
}

internal enum MemoWindowChange { OpenNew, OpenExisting, ConfirmAccountCopy, Close }

internal sealed class DesktopLayout : WidgetSelection
{
    public Dictionary<string, DesktopWidgetPlacement> Placements { get; set; } = new();
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, Dictionary<string, DesktopWidgetPlacement>>? RemotePlacements { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, WindowsControlState>? RemoteControls { get; set; }
    internal string? PlacementOwner { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool CombinedClockLayout { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool OfferStarterLayout { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    // Migration source for the earlier candidate. Older v1 desktop builds can rewrite it.
    public JsonElement? SavedLayouts { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PresetSwitchId { get; set; }
    // Account profile -> note ID -> whether this editor still needs the new-note route.
    public Dictionary<string, Dictionary<string, bool>> OpenMemos { get; set; } = new();

    internal IEnumerable<MemoWindowTarget> MemosToRestore(string? uid)
    {
        var legacy = (uid == null ? [] : OpenWidgets?.GetValueOrDefault(uid) ?? []).OfType<string>()
            .Select(MemoWindowTarget.Parse).OfType<MemoWindowTarget>();
        var current = (OpenMemos?.GetValueOrDefault(PublicWidgetView.AccountProfileName(uid)) ?? [])
            .Where(pair => MemoWindowTarget.IsValidId(pair.Key)).Select(pair => new MemoWindowTarget(pair.Key, pair.Value));
        foreach (var group in current.Concat(legacy).GroupBy(note => note.Id))
            yield return new(group.Key, group.All(note => note.Creation));
    }

    internal void ChangeMemo(string? uid, string id, MemoWindowChange change)
    {
        if (!MemoWindowTarget.IsValidId(id)) return;
        var profile = PublicWidgetView.AccountProfileName(uid);
        OpenMemos ??= new();
        var notes = OpenMemos.GetValueOrDefault(profile);
        // Move older open-widget keys with this note under the same atomic layout update.
        var legacy = uid == null ? null : OpenWidgets?.GetValueOrDefault(uid);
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

    internal void MergeLegacyHabitLayout()
    {
        MergeLegacyHabitWindows();
        var trackerId = WidgetEntry.HabitTracker.Id;
        var hasSharedTracker = WidgetEntry.HasConfiguredHabitPlacement(Placements.GetValueOrDefault(trackerId));
        // A legacy account row must not create an override for the shared tracker. An existing override can fill its
        // own missing geometry without changing which scope wins.
        if (RemotePlacements != null)
        {
            foreach (var owned in RemotePlacements.Values)
                if (!hasSharedTracker || WidgetEntry.HasConfiguredHabitPlacement(owned.GetValueOrDefault(trackerId)))
                    WidgetEntry.MergeLegacyHabitPlacements(owned);
        }
        WidgetEntry.MergeLegacyHabitPlacements(Placements);
    }

    internal void MigrateDecks()
    {
        GeuttunDeckRoutes.Migrate(GuestWidgets);
        if (OpenWidgets != null)
            foreach (var open in OpenWidgets.Values) GeuttunDeckRoutes.Migrate(open);
        GeuttunDeckRoutes.Migrate(Placements);
        if (RemotePlacements != null)
            foreach (var owned in RemotePlacements.Values) GeuttunDeckRoutes.Migrate(owned);
    }

    internal void MergeLegacyClockLayout()
    {
        OpenCurrentWidget(GuestWidgets);
        foreach (var saved in OpenWidgets?.Values ?? Enumerable.Empty<HashSet<string>>())
            OpenCurrentWidget(saved);
        if (CombinedClockLayout) return;

        CombineClockPlacement(Placements);
        if (RemotePlacements != null)
            foreach (var owned in RemotePlacements.Values) CombineClockPlacement(owned);
        CombinedClockLayout = true;

        static void OpenCurrentWidget(HashSet<string>? saved)
        {
            if (saved?.Remove(WidgetEntry.LegacyCalendarId) == true) saved.Add("clock");
        }
    }

    internal bool RemoveRetiredWindows()
    {
        var changed = GuestWidgets.RemoveWhere(WidgetEntry.IsRemovedWidgetId) != 0;
        foreach (var saved in OpenWidgets.Values)
            changed |= saved?.RemoveWhere(WidgetEntry.IsRemovedWidgetId) > 0;
        foreach (var placements in new[] { Placements }.Concat(RemotePlacements?.Values ?? Enumerable.Empty<Dictionary<string, DesktopWidgetPlacement>>()))
            foreach (var id in placements.Keys.Where(WidgetEntry.IsRemovedWidgetId).ToArray())
                changed |= placements.Remove(id);
        return changed;
    }

    private static void CombineClockPlacement(Dictionary<string, DesktopWidgetPlacement> items)
    {
        var calendar = items.GetValueOrDefault(WidgetEntry.LegacyCalendarId);
        if (items.GetValueOrDefault("clock") is not { } clock)
        {
            if (calendar != null)
            {
                items["clock"] = JsonSerializer.SerializeToElement(calendar).Deserialize<DesktopWidgetPlacement>()!;
                items["clock"].CalendarExpanded = true;
            }
            return;
        }
        if (calendar != null)
        {
            clock.CalendarExpanded = true;
            foreach (var part in new[] { "weekends", "adjacent-dates" })
                if (!calendar.IsVisible(part)) clock.SetVisible(part, false);
        }

        if (clock.Window?.LockPosition == true || clock.ControlAbsolute != null ||
            clock.Width is not double width || clock.Height is not double height) return;
        // The old size buttons made windows just tall enough for the forecast. Keep custom bounds.
        (double Width, double Height)[] previousSizes = [(400, 282), (560, 292), (712, 304)];
        var preset = Array.FindIndex(previousSizes, size => Math.Abs(size.Width - width) <= 1 && Math.Abs(size.Height - height) <= 1);
        if (preset >= 0 && calendar != null) clock.Height = WidgetPresentation.CalendarHeights[preset];
    }

    internal DesktopWidgetPlacement Placement(string id)
    {
        var placement = FindPlacement(id);
        if (placement == null)
            Placements[id] = placement = id == "quick-launcher"
                ? new() { Window = new(AlwaysOnTop: true, HideFromTaskbar: true) } : new();
        return placement;
    }

    internal DesktopWidgetPlacement? FindPlacement(string id) => FindPlacement(PlacementOwner, id);

    internal DesktopWidgetPlacement? FindPlacement(string? uid, string id) =>
        (uid == null ? null : RemotePlacements?.GetValueOrDefault(PublicWidgetView.AccountProfileName(uid))?.GetValueOrDefault(id))
        ?? Placements.GetValueOrDefault(id);

    internal void SetRemotePlacement(string uid, string id, DesktopWidgetPlacement placement)
    {
        RemotePlacements ??= new();
        var profile = PublicWidgetView.AccountProfileName(uid);
        if (!RemotePlacements.TryGetValue(profile, out var owned)) RemotePlacements[profile] = owned = new();
        owned[id] = placement;
    }

    internal WindowsControlState? ControlState(string uid, bool create = false)
    {
        var profile = PublicWidgetView.AccountProfileName(uid);
        var controls = RemoteControls?.GetValueOrDefault(profile);
        if (controls != null || !create) return controls;
        RemoteControls ??= new();
        return RemoteControls[profile] = new();
    }

    internal static DesktopLayout FromLegacy(Choices old)
    {
        var layout = new DesktopLayout { GuestWidgets = old.GuestWidgets ?? new(), OpenWidgets = old.OpenWidgets ?? new() };
        layout.Placements[WidgetEntry.LegacyTodayHabitId] = new()
        {
            Left = old.Left, Top = old.Top, Width = old.Width, Height = old.Height
        };
        foreach (var entry in WidgetEntry.All)
        {
            if (entry.Surface is DesktopSurface surface && old.DesktopWidgets?.GetValueOrDefault(surface) is { } placement)
                layout.Placements[entry.Id] = placement;
        }
        // Retain retired geometry when importing a pre-layout-store file. These keys are never restored.
        if (old.DesktopWidgets?.GetValueOrDefault(DesktopSurface.GeuttunN4) is {} retired)
            layout.Placements.TryAdd("geuttun-n4", retired);
        if (old.DesktopWidgets?.GetValueOrDefault(DesktopSurface.MiraBoxN4) is {} oldRetired)
            layout.Placements.TryAdd("mirabox-n4", oldRetired);
        if (old.DesktopWidgets?.GetValueOrDefault(DesktopSurface.Calendar) is { } calendar)
            layout.Placements[WidgetEntry.LegacyCalendarId] = calendar;
        foreach (var pair in GeuttunDeckRoutes.Legacy)
            if (old.DesktopWidgets?.GetValueOrDefault(pair.OldSurface) is { } placement)
                layout.Placements.TryAdd(pair.Current, placement);
        return layout;
    }
}

internal sealed class DesktopWidgetState
{
    public int Version { get; set; } = 1;
    public Choices Preferences { get; set; } = new();
    public Dictionary<string, DesktopLayout> Layouts { get; set; } = new();
}

internal sealed partial class WidgetLayoutStore
{
    internal string? PlacementOwner { get; set; }
    private readonly WidgetSettingsFile<DesktopWidgetState> state;
    private readonly WidgetSettingsFile<DesktopLayout> previousLayout;
    private readonly WidgetSettingsFile<Choices> previousChoices;
    private readonly string identity;

    internal WidgetLayoutStore(string dataDirectory, string? applicationId)
    {
        identity = applicationId ?? "unpackaged";
        state = new(Path.Combine(dataDirectory, "widget-state.json"));
        previousChoices = new(Path.Combine(dataDirectory, "widget.json"));
        previousLayout = new(Path.Combine(dataDirectory, "WidgetLayouts", identity + ".json"));
        presetFile = new(Path.Combine(dataDirectory, "WidgetPresets", identity + ".json"));
    }

    private DesktopWidgetState Import()
    {
        var fresh = !previousChoices.Exists && !previousLayout.Exists;
        var document = new DesktopWidgetState { Preferences = previousChoices.ReadOrUpdate(() => new(), replaceInvalid: true) };
        if (fresh) document.Layouts[identity] = new() { OfferStarterLayout = true };
        return document;
    }

    private static void CheckVersion(DesktopWidgetState document)
    {
        if (document.Version != 1 || document.Preferences == null || document.Layouts == null)
            throw new InvalidDataException("지원하지 않는 위젯 설정 형식입니다.");
        var settings = document.Preferences;
        settings.Habits ??= new();
        settings.PcDevices ??= new();
        settings.DesktopWidgets ??= new();
        settings.OpenWidgets ??= new();
        settings.GuestWidgets ??= new();
    }

    internal Choices Preferences(Action<Choices>? change = null)
    {
        var document = state.ReadOrUpdate(Import, change == null ? null : value =>
        {
            CheckVersion(value);
            change(value.Preferences);
        }, persistNew: true);
        CheckVersion(document);
        return document.Preferences;
    }

    internal DesktopLayout ReadOrUpdate(Action<DesktopLayout>? change = null, Action<DesktopLayout>? afterWrite = null)
    {
        if (change == null)
        {
            var existing = state.ReadOrUpdate(Import);
            CheckVersion(existing);
            if (existing.Layouts.TryGetValue(identity, out var stored))
            {
                stored.PlacementOwner = PlacementOwner;
                stored.MergeLegacyHabitLayout();
                stored.MergeLegacyClockLayout();
                stored.MigrateDecks();
                if (!stored.RemoveRetiredWindows()) return stored;
            }
        }
        var document = state.ReadOrUpdate(Import, value =>
        {
            CheckVersion(value);
            if (!value.Layouts.TryGetValue(identity, out var layout))
                value.Layouts[identity] = layout = previousLayout.ReadOrUpdate(() => DesktopLayout.FromLegacy(value.Preferences), replaceInvalid: true);
            layout.PlacementOwner = PlacementOwner;
            layout.MergeLegacyHabitLayout();
            layout.MergeLegacyClockLayout();
            layout.MigrateDecks();
            layout.RemoveRetiredWindows();
            change?.Invoke(layout);
            if (layout.OfferStarterLayout && (layout.GuestWidgets.Count != 0 || layout.OpenWidgets.Count != 0 || layout.OpenMemos.Count != 0))
                layout.OfferStarterLayout = false;
        }, afterWrite: afterWrite == null ? null : value => afterWrite(value.Layouts[identity]));
        return document.Layouts[identity];
    }
}
