using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ProPig.Habits;

internal enum GeuttunDeckKind { XL }

// Hold and Double run another action on a long or double press. Steps belong to a "sequence" key only.
internal sealed record GeuttunDeckKey(string Title, string Action, string Target, string Color, string Icon, string? Image = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] GeuttunDeckStep? Hold = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] GeuttunDeckStep? Double = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] GeuttunDeckSteps? Steps = null)
{
    [JsonConstructor]
    private GeuttunDeckKey() : this(null!, null!, null!, null!, null!) { }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ButtonLocked { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DeckLook? Look { get; init; }

    [JsonIgnore]
    public string? Image
    {
        // A non-string still represents a saved but unreadable image; the view can show its built-in icon.
        get => StoredImage == null ? null : StoredImage.Text ?? string.Empty;
        init => StoredImage = GeuttunDeckStoredArtwork.FromText(value);
    }

    [JsonPropertyName(nameof(Image))]
    public GeuttunDeckStoredArtwork? StoredImage { get; init; } = GeuttunDeckStoredArtwork.FromText(Image);
    internal bool HasValidArtwork => StoredImage == null || GeuttunDeckArtwork.IsThumbnail(StoredImage.Text);
}
internal sealed record GeuttunDeckSlotChange(int Slot, GeuttunDeckKey? Expected, GeuttunDeckKey? Value);
// Image: a JPEG stored inline (base64) and drawn once across the whole 8x4 key area. Dim: 0-0.8 dark veil for contrast.
internal sealed record GeuttunDeckBackground(string Image, double Dim);
internal sealed record GeuttunDeckPage(string Id, string Name, Dictionary<int, GeuttunDeckKey> Keys,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] GeuttunDeckBackground? Background = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] GeuttunDeckGroup? Group = null)
{
    internal bool IsGroup => Group != null;
    // Projection only. A bit represents a previous-version binding omitted
    // from Keys. Never serialize it or suggest that slot for a new shortcut.
    internal ulong Unavailable { get; set; }
    internal bool IsReserved(int slot) => (Unavailable & (1UL << slot)) != 0 && !Keys.ContainsKey(slot);
}
internal sealed record GeuttunDeckState(int Version, string ActivePageId, List<GeuttunDeckPage> Pages)
{
    public int Version { get; set; } = Version;
    public string ActivePageId { get; set; } = ActivePageId;
    public List<GeuttunDeckPage> Pages { get; set; } = Pages;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ActiveProfileId { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<GeuttunDeckProfile>? Profiles { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SelectedMonitorId { get; set; }
    // True pauses switching profiles by the focused app. Older apps keep it as an unknown field.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? AutoProfilesPaused { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool AutoProfilesLocked { get; set; }
    [JsonIgnore] internal bool SwitchingBlocked => AutoProfilesLocked || AutoProfilesPaused == true;
    // The profile an app switch left, restored when an unconnected app comes to the front. Any other profile
    // change clears it, so a choice the user makes becomes the new place to return to.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? AutoProfileReturnId { get; set; }
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtraFields { get; set; }
}

internal sealed partial class GeuttunDeckStore
{
    internal const int MaxPages = 16;
    internal const int PageNameLimit = 32;
    internal static IReadOnlyList<string> IconIds { get; } =
        Array.AsReadOnly<string>(["grid", "clock", "star", "folder", "globe", "app", "music", "note", "arrow", "chart"]);
    internal static IReadOnlyDictionary<string, string> WidgetTargets { get; } = WidgetEntry.Listed
        .Where(entry => entry == WidgetEntry.QuickLauncher).ToDictionary(entry => entry.Id, entry => entry.Label, StringComparer.Ordinal);
    internal static IReadOnlyDictionary<string, string> KnownWidgetTargets { get; } = WidgetEntry.All
        .Where(entry => entry.Id is "system" or "clock" or "usage" or "calculator" or "memo-workspace" or
            "todo-planner" or "market" or "habit-daily" or "bookmarks" or "sticky-notes" or "quick-launcher")
        .ToDictionary(entry => entry.Id, entry => entry.Label, StringComparer.Ordinal);

    private const string Changed = "페이지나 키가 변경되었습니다. 현재 배치에서 다시 선택해 주세요.";
    private readonly WidgetSettingsFile<GeuttunDeckState> file;
    private readonly GeuttunDeckSnapshots snapshots;
    private readonly string? account;
    private GeuttunDeckState? displayed;

    private readonly DesktopWidgetCatalog catalog;
    internal bool CompactCatalog => catalog.Compact;
    internal GeuttunDeckStore(string directory, string? account, GeuttunDeckKind kind, TimeProvider? snapshotTime = null,
        DesktopWidgetCatalog? widgetCatalog = null)
    {
        catalog = widgetCatalog ?? DesktopWidgetCatalog.Windows;
        this.account = account;
        LinkedLauncher = new(directory,account);
        legacyPause = new(ReadLegacyPause);
        Model = catalog.Deck;
        FilePath = PathFor(directory, account, kind);
        file = new(FilePath, profileByteLimit: MaxFileBytes, readOptions: ReadOptions);
        history = GeuttunDeckHistory.For(FilePath);
        snapshots = new(FilePath, snapshotTime ?? TimeProvider.System);
    }

    internal GeuttunDeckModel Model { get; }
    internal QuickLauncherStore LinkedLauncher { get; }
    internal Func<string, string?, nint, string>? OpenWidgetOnMonitor { get; init; }
    internal Action? OpenSavedLayouts { get; init; }
    internal Func<GeuttunDeckHotkey, Func<bool>, string>? SendHotkey { get; init; }
    // Toggles the default speaker ("speaker") or microphone ("mic") mute and reports the result.
    internal Func<string, Func<bool>, string>? ToggleAudio { get; init; }
    // Sends one playback or volume key (GeuttunDeckMedia.All) and reports the result.
    internal Func<string, Func<bool>, string>? ControlMedia { get; init; }
    internal int Capacity => displayed == null ? Model.Capacity : GeuttunDeckGrid.For(displayed).Capacity;
    internal string FilePath { get; }
    internal static string PathFor(string directory, string? account, GeuttunDeckKind kind) =>
        Path.Combine(directory, "GeuttunDecks", PublicWidgetView.AccountProfileName(account),
            GeuttunDeckModel.For(kind).FileName);

    internal GeuttunDeckState Read() => displayed = Load();

    // Created under the file mutex, scoped to this deck. A small profile
    // can continue sharing the default metadata and skip the image table.
    private JsonSerializerOptions? artworkReader;
    private JsonSerializerOptions? ReadOptions(long length)
    {
        if (length < 16 * 1024) return null;
        return artworkReader ??= new JsonSerializerOptions
        {
            Converters = { new GeuttunDeckStoredArtwork.Converter(reuseText: true) }
        };
    }

    private int ValidatedVersion(Stream stream)
    {
        if (stream.Length is < 1 or > MaxFileBytes) throw InvalidProfiles();
        var layout = JsonSerializer.Deserialize<GeuttunDeckState>(stream) ?? throw InvalidProfiles();
        ValidateProfiles(layout);
        return layout.Version;
    }

    private GeuttunDeckState Load(Action<GeuttunDeckState>? change = null, Func<bool>? shouldWrite = null,
        Action<GeuttunDeckState>? afterWrite = null, bool replayingHistory = false, bool snapshotWhileEditing = true,
        bool keepProfileHistory = false, bool forceSnapshot = false, bool notifyRouting = false, bool switchingProfile = false,
        bool destructive = false, List<ReservedDeckKey>? historyKeys = null, Action<FileStream>? observeSource = null)
    {
        using (history.Enter())
        {
            // The settings reader checks MaxFileBytes on the actual open handle before parsing.
            var beforeRead = change != null && history.Profile != null ? ReadHistoryRevision() : null;
            string? profile = null;
            var reserved = historyKeys ?? [];
            Action? protect = null;
            List<ProtectedKey>? locked = null;
            void Inspect(GeuttunDeckState state)
            {
                ValidateProfiles(state);
                // History restores complete keys, including gestures hidden by the current catalog.
                // Compare like for like on both sides of the edit.
                if (change != null) locked = LockedButtons(state);
                ProjectInstalledKeys(state, change == null ? historyKeys : reserved);
            }
            void Update(GeuttunDeckState state)
            {
                profile = ActiveProfile(state);
                var oldVersion = state.Version;
                var oldGrid = GeuttunDeckGrid.For(state);
                var oldPin = GeuttunDeckGrid.Pinned(state);
                // Do not attach new edits to a journal for different bytes, even on a coarse clock.
                // An app switch keeps the undo list of the profile it leaves: replays still require that profile.
                if (history.Profile != null && ((!keepProfileHistory && history.Profile != profile) || beforeRead == null ||
                    beforeRead != history.Revision || !HistoryFileMatches()))
                {
                    if (replayingHistory) throw StaleHistory();
                    history.Clear();
                }

                // Unknown images on this PC can survive an unrelated edit. Newly introduced images,
                // including keys in pasted groups, must pass the same bounded checks as registration.
                var prior = PageKeys(LayoutPages(state)).Select(key => key.StoredImage)
                    .OfType<GeuttunDeckStoredArtwork>().ToHashSet<GeuttunDeckStoredArtwork>(ReferenceEqualityComparer.Instance);
                change!(state);
                if (!replayingHistory)
                {
                    HashSet<GeuttunDeckStoredArtwork>? byValue = null;
                    foreach (var key in PageKeys(LayoutPages(state)))
                        if (key.StoredImage is {} art && !prior.Contains(art) && !key.HasValidArtwork &&
                            !(byValue ??= prior.ToHashSet()).Contains(art)) throw InvalidKeyArtwork();
                }
                // Keep an old binding for older builds on a page switch, rename or unrelated edit.
                // If the owner populated that slot, the new key takes its place.
                foreach (var key in reserved)
                    if (key.Unchanged) key.Keys[key.Slot] = key.Original;
                CheckLockedButtons(locked, state);
                MarkExtensions(state);
                ValidateProfiles(state);
                bool sameProfile = ActiveProfile(state) == profile;
                bool layoutChanged = sameProfile &&
                    (oldGrid != GeuttunDeckGrid.For(state) || oldPin != GeuttunDeckGrid.Pinned(state));
                protect = () =>
                {
                    snapshots.ProtectUpgrade(oldVersion, state.Version, ValidatedVersion);
                    // Moving between profiles changes no layout, so it needs no copy.
                    if (!switchingProfile)
                        snapshots.BeforeWrite(snapshotWhileEditing, forceSnapshot || !sameProfile, layoutChanged, destructive);
                    // A replay must still match the original bytes after validation and backup.
                    if (replayingHistory && !HistoryFileMatches())
                        throw StaleHistory();
                };
            }
            void Written(GeuttunDeckState state)
            {
                ProjectInstalledKeys(state, null);
                if (!keepProfileHistory && ActiveProfile(state) != profile) history.Clear();
                afterWrite?.Invoke(state);
                if (history.Profile == null) return;
                var revision = ReadHistoryRevision();
                var fingerprint = revision == null ? null : ReadFileFingerprint();
                if (fingerprint == null || ReadHistoryRevision() != revision) history.Clear();
                else (history.Revision, history.Fingerprint) = (revision, fingerprint);
            }
            var result = file.ReadOrUpdate(Model.Defaults, change == null ? null : Update,
                inspect: Inspect, afterWrite: Written, shouldWrite: shouldWrite, observeSource: observeSource,
                beforeReplace: () => protect?.Invoke());
            if (reserved.Count > 0) ProjectInstalledKeys(result, null);
            if (result.AutoProfilesPaused == null && legacyPause.Value) result.AutoProfilesPaused = true;
            if (profile != null && (notifyRouting || ActiveProfile(result) != profile))
                RoutingChanged?.Invoke(FilePath, RoutingOnly(result), ActiveProfile(result) != profile, keepProfileHistory);
            return result;
        }
    }

    internal bool TakeSnapshotWarning() => snapshots.TakeWarning();
    internal DateTimeOffset BackupNow()
    {
        DateTimeOffset stamp = default;
        file.ReadOrUpdate(() => throw new InvalidOperationException("버튼을 먼저 저장하면 백업할 수 있어요."),
            inspect: saved => { ValidateProfiles(saved); stamp = snapshots.SaveNow(); });
        return stamp;
    }
    internal void OpenBackupFolder() => snapshots.OpenFolder();

    private static bool ValidName(string? name) => name is { Length: <= PageNameLimit } && GeuttunDeckTargets.ValidLabel(name);
    private static InvalidDataException InvalidKeyArtwork() => new("키 그림을 읽을 수 없습니다. 지원하는 PNG 또는 GIF를 선택해 주세요.");

    private bool ValidKey(GeuttunDeckKey? key, bool stored = false, bool verifyArtwork = true)
    {
        if (key == null || !GeuttunDeckTargets.ValidLabel(key.Title) || !IconIds.Contains(key.Icon) ||
            key.Color is not { Length: 7 } || key.Color[0] != '#' || !key.Color.Skip(1).All(char.IsAsciiHexDigit) ||
            verifyArtwork && !key.HasValidArtwork || key.Target == null) return false;
        if (key.Hold != null && !ValidStep(key.Hold, delay: false, stored) ||
            key.Double != null && !ValidStep(key.Double, delay: false, stored)) return false;
        if (key.Action == "sequence")
            return key.Target.Length == 0 && key.Steps is { Count: >= 1 and <= GeuttunDeckSteps.MaxSteps } &&
                key.Steps.All(step => ValidStep(step, delay: true, stored));
        return key.Steps == null && ValidActionForStorage(key.Action, key.Target, stored);
    }

    private bool ValidActionForStorage(string action, string target, bool stored) =>
        (stored || action != "widget" || catalog.Includes(WidgetEntry.ById(target))) &&
        (ValidAction(action, target) || stored && action == "hotkey" && GeuttunDeckHotkey.WasLockShortcut(target));

    private bool ValidStep(GeuttunDeckStep? step, bool delay, bool stored) => step is { Action: not null, Target: not null } &&
        GeuttunDeckKeyLogic.StepAction(step.Action) && ValidActionForStorage(step.Action, step.Target, stored) &&
        (delay ? step.Delay is >= 0 and <= GeuttunDeckSteps.MaxDelay : step.Delay == 0);

    // The file keeps only complete actions, as every earlier version reads them; the panel saves unfinished ones as none
    // (GeuttunDeckKeyLogic.ForStorage).
    internal static bool ValidAction(string action, string target) => GeuttunDeckActions.Find(action)?.Accepts(target) == true;

    private static GeuttunDeckPage Page(GeuttunDeckState state, string pageId) =>
        state.Pages.FirstOrDefault(page => page.Id == pageId) ?? throw new InvalidOperationException(Changed);

    private static void CheckSlot(GeuttunDeckState state, int slot)
    {
        if (slot < 0 || slot >= GeuttunDeckGrid.For(state).Capacity) throw new ArgumentOutOfRangeException(nameof(slot), "현재 배열에 없는 키입니다.");
    }

    internal GeuttunDeckState SetKey(string pageId, int slot, GeuttunDeckKey? key) =>
        SetKeyCore(pageId, slot, key, null, false);
    internal GeuttunDeckState SetKey(string pageId, int slot, GeuttunDeckKey? key, GeuttunDeckKey? expectedKey) =>
        SetKeyCore(pageId, slot, key, expectedKey, true);

    private GeuttunDeckState SetKeyCore(string pageId, int slot, GeuttunDeckKey? key, GeuttunDeckKey? expected, bool compare)
    {
        List<ReservedDeckKey> reserved = [];
        return EditLayout(state =>
        {
            CheckSlot(state, slot);
            var page = Page(state, pageId);
            CheckWritableSlot(page, slot);
            var keys = page.Keys;
            var existing = keys.GetValueOrDefault(slot);
            if (compare && existing != expected) throw new InvalidOperationException(Changed);
            WriteSlot(state, keys, slot, existing, key, restoring: false);
            // This explicit, compared, single-slot replacement is undoable. A
            // batch, an automatic pick and a move must never take a retired slot.
            if (compare && expected == null && key != null && existing == null)
                reserved.RemoveAll(r => r.Slot == slot && r.Keys == keys && r.Visible == null);
            return KeyEditLabel(existing, keys.GetValueOrDefault(slot));
        }, protectedSlots: reserved, destructive: key == null);
    }

    internal GeuttunDeckState ApplySlotChanges(string profileId, string pageId, IReadOnlyList<GeuttunDeckSlotChange> changes,
        bool restoring = false, GeuttunDeckBatchKind kind = GeuttunDeckBatchKind.Edit, string? label = null, object? editGroup = null,
        IReadOnlyList<GeuttunDeckPage>? addedGroups = null)
    {
        if (changes.Count == 0 || changes.Count > GeuttunDeckGrid.Maximum || changes.Select(c => c.Slot).Distinct().Count() != changes.Count)
            throw new ArgumentException("등록할 키 위치를 다시 선택해 주세요.");
        List<ReservedDeckKey> reserved = [];
        return EditLayout(state =>
        {
            foreach (var change in changes) CheckSlot(state, change.Slot);
            if (ActiveProfile(state) != profileId || state.ActivePageId != pageId) throw new InvalidOperationException(Changed);
            var page = Page(state, pageId);
            var keys = page.Keys;
            if (changes.Any(c => keys.GetValueOrDefault(c.Slot) != c.Expected)) throw new InvalidOperationException(Changed);
            foreach (var change in changes) CheckWritableSlot(page, change.Slot);
            if (restoring && changes is [var left, var right] && left.Expected == right.Value && right.Expected == left.Value)
                SwapReservations(reserved, page, left.Slot, page, right.Slot);
            if (addedGroups != null)
            {
                if (addedGroups.Any(group => !group.IsGroup || state.Pages.Any(page => page.Id == group.Id)))
                    throw InvalidGroup();
                state.Pages.AddRange(addedGroups.Select(group => group with { Keys = new(group.Keys) }));
            }
            // WidgetSettingsFile writes only after the entire update and its schema validation succeed.
            foreach (var change in changes) WriteSlot(state, keys, change.Slot, change.Expected, change.Value, restoring);
            // A selection batch names what the user asked for, even when some keys were already equal.
            return label ?? BatchLabel(kind, changes, keys);
        }, registration: kind is GeuttunDeckBatchKind.Registration or GeuttunDeckBatchKind.Paste, editGroup: editGroup,
            protectedSlots: reserved, forceSnapshot: !restoring && changes.Count(c => c.Expected != null && c.Value != c.Expected) > 1,
            destructive: !restoring && changes.Count(c => c.Expected != null) > changes.Count(c => c.Value != null));
    }

    private void WriteSlot(GeuttunDeckState state, Dictionary<int, GeuttunDeckKey> keys, int slot, GeuttunDeckKey? existing,
        GeuttunDeckKey? key, bool restoring)
    {
        if (key == null) { keys.Remove(slot); return; }
        if (existing?.StoredImage?.OtherJson != null && key.Image == existing.Image && key.StoredImage?.OtherJson == null)
            key = key with { StoredImage = existing.StoredImage };
        // Moves can reuse original images from another slot of the same validated layout. Load verifies
        // that this never introduces unreadable artwork from a new source.
        if (!ValidKey(key, stored: restoring || key == existing, verifyArtwork: !restoring && key.StoredImage != existing?.StoredImage))
            throw new ArgumentException("키 이름, 아이콘, 색상과 동작 대상을 확인해 주세요.");
        // New local targets, including long/double press and sequence steps, must exist on this PC.
        var known = existing?.Actions().Select(step => (step.Action, step.Target)).ToHashSet() ?? [];
        if (!restoring && key.Actions().Any(step => GeuttunDeckActions.Find(step.Action)?.LocalPath == true &&
                step.Target.Length != 0 && !known.Contains((step.Action, step.Target)) && !GeuttunDeckLauncher.CanUseTarget(step.Action, step.Target)))
            throw new ArgumentException("이 PC에서 열 수 있는 앱, 파일 또는 폴더를 선택해 주세요.");
        key = key with { Title = key.Title.Trim(), Color = key.Color.ToUpperInvariant() };
        if (key == existing) return;
        if (GeuttunDeckActions.Find(key.Action)?.FileVersion >= 2 || key.HasExtensions() ||
            key.Action == "app" && Path.GetExtension(key.Target).Equals(".lnk", StringComparison.OrdinalIgnoreCase))
            PrepareProfiles(state);
        RememberGroupAppearance(state, existing, key);
        keys[slot] = key;
    }

    internal GeuttunDeckState SwapKeys(string pageId, int from, int to) => SwapCore(pageId, from, to, null, null, false);
    internal GeuttunDeckState SwapKeys(string pageId, int from, int to, GeuttunDeckKey? expectedFrom, GeuttunDeckKey? expectedTo) =>
        SwapCore(pageId, from, to, expectedFrom, expectedTo, true);

    private GeuttunDeckState SwapCore(string pageId, int from, int to, GeuttunDeckKey? expectedFrom, GeuttunDeckKey? expectedTo, bool compare)
    {
        List<ReservedDeckKey> reserved = [];
        return EditLayout(state =>
        {
            CheckSlot(state, from);
            CheckSlot(state, to);
            var page = Page(state, pageId);
            CheckWritableSlot(page, from);
            CheckWritableSlot(page, to);
            var keys = page.Keys;
            var a = keys.GetValueOrDefault(from);
            var b = keys.GetValueOrDefault(to);
            if (compare && (a != expectedFrom || b != expectedTo)) throw new InvalidOperationException(Changed);
            if (a != b)
            {
                SwapReservations(reserved, page, from, page, to);
                keys.Remove(from);
                keys.Remove(to);
                if (a != null) keys[to] = a;
                if (b != null) keys[from] = b;
            }
            return "키 자리 바꾸기";
        }, protectedSlots: reserved);
    }

    internal GeuttunDeckState SelectPage(string pageId) => displayed = Load(state =>
    {
        var page = Page(state, pageId);
        if (page.IsGroup) throw InvalidGroup();
        state.ActivePageId = page.Id;
    }, snapshotWhileEditing: false);

    internal sealed record PageEdit(string Profile, GeuttunDeckHistory.Layout Layout, GeuttunDeckHistory.FileRevision? Revision);

    internal PageEdit BeginPageEdit(GeuttunDeckState visible) =>
        new(ActiveProfile(visible), GeuttunDeckHistory.Layout.Capture(visible, null, []), ReadHistoryRevision());

    private void RequirePageEdit(GeuttunDeckState state, PageEdit? expected)
    {
        if (expected != null && (ActiveProfile(state) != expected.Profile || state.ActivePageId != expected.Layout.ActivePageId ||
            ReadHistoryRevision() != expected.Revision || !expected.Layout.Matches(state)))
            throw new InvalidOperationException("다른 창에서 배치가 변경됐어요. 최신 페이지를 확인한 뒤 다시 시도해 주세요.");
    }

    internal GeuttunDeckState AddPage(string name, PageEdit? expected = null) => EditLayout(state =>
    {
        RequirePageEdit(state, expected);
        if (VisiblePages(state).Count >= MaxPages) throw new InvalidOperationException($"페이지는 {MaxPages}개까지 만들 수 있습니다.");
        var page = new GeuttunDeckPage(Guid.NewGuid().ToString("N"), CheckedName(name), new());
        state.Pages.Add(page);
        state.ActivePageId = page.Id;
        return "페이지 추가";
    });

    internal GeuttunDeckState RenamePage(string pageId, string name, PageEdit? expected = null) => EditLayout(state =>
    {
        RequirePageEdit(state, expected);
        var page = Page(state, pageId);
        state.Pages[state.Pages.IndexOf(page)] = page with { Name = CheckedName(name) };
        return $"‘{page.Name}’ 페이지 이름 변경";
    });

    internal const double MaxBackgroundDim = 0.8;

    // expected guards against a change made meanwhile by another view or process.
    internal GeuttunDeckState SetPageBackground(string pageId, GeuttunDeckBackground? expected, GeuttunDeckBackground? value) => EditLayout(state =>
    {
        var page = Page(state, pageId);
        if (page.Background != expected) throw new InvalidOperationException(Changed);
        if (value != null && !ValidBackground(value)) throw new InvalidDataException("배경 그림을 저장할 수 없습니다. 다른 그림을 선택해 주세요.");
        state.Pages[state.Pages.IndexOf(page)] = page with { Background = value };
        return value == null ? $"‘{page.Name}’ 배경 지우기" : expected?.Image == value.Image ? $"‘{page.Name}’ 배경 밝기 변경" : $"‘{page.Name}’ 배경 설정";
    });

    private static bool ValidBackground(GeuttunDeckBackground? background) => background is { } value &&
        double.IsFinite(value.Dim) && value.Dim is >= 0 and <= MaxBackgroundDim && GeuttunDeckArtwork.IsBackground(value.Image);

    private static string CheckedName(string name) => ValidName(name) ? name.Trim() :
        throw new ArgumentException($"페이지 이름은 1~{PageNameLimit}자로 입력해 주세요.");

    internal GeuttunDeckState RemovePage(string pageId, PageEdit? expected = null) => EditLayout(state =>
    {
        RequirePageEdit(state, expected);
        var page = Page(state, pageId);
        var visible = VisiblePages(state);
        if (page.IsGroup) throw InvalidGroup();
        if (visible.Count == 1) throw new InvalidOperationException("덱에 페이지가 하나 이상 필요합니다.");
        var index = visible.IndexOf(page);
        state.Pages.Remove(page);
        foreach (var remaining in state.Pages)
            foreach (var (slot, key) in remaining.Keys.Where(k => k.Value.PageLinks().Contains(pageId)).ToArray())
                remaining.Keys[slot] = key.WithoutPage(pageId);
        if (state.ActivePageId == pageId) state.ActivePageId = VisiblePages(state)[Math.Min(index, visible.Count - 2)].Id;
        return "페이지 삭제";
    }, destructive: true);

    internal GeuttunDeckState SetMonitor(string? id)
    {
        if (!ValidMonitor(id)) throw new ArgumentException("모니터를 다시 선택해 주세요.");
        bool write = false;
        return displayed = Load(s => { write = s.SelectedMonitorId != id; if (write) { PrepareProfiles(s); s.SelectedMonitorId = id; } },
            () => write, snapshotWhileEditing: false);
    }

    private static bool ValidMonitor(string? id) => id == null || id.Length == 32 && id.All(char.IsAsciiHexDigit);
}
