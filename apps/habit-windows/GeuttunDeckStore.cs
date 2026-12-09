using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ProPig.Habits;

internal enum GeuttunDeckKind { XL }

internal sealed record GeuttunDeckKey(string Title, string Action, string Target, string Color, string Icon, string? Image = null);
internal sealed record GeuttunDeckSlotChange(int Slot, GeuttunDeckKey? Expected, GeuttunDeckKey? Value);
internal sealed record GeuttunDeckPage(string Id, string Name, Dictionary<int, GeuttunDeckKey> Keys);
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
        .Where(entry => entry.Id is "system" or "clock" or "usage" or "calculator" or "memo-workspace" or
            "todo-planner" or "market" or "habit-daily" or "bookmarks")
        .ToDictionary(entry => entry.Id, entry => entry.Label, StringComparer.Ordinal);

    private const string Changed = "페이지나 키가 변경되었습니다. 현재 배치에서 다시 선택해 주세요.";
    private readonly WidgetSettingsFile<GeuttunDeckState> file;
    private readonly string? account;
    private GeuttunDeckState? displayed;

    internal GeuttunDeckStore(string directory, string? account, GeuttunDeckKind kind)
    {
        this.account = account;
        Model = GeuttunDeckModel.For(kind);
        FilePath = PathFor(directory, account, kind);
        file = new(FilePath);
    }

    internal GeuttunDeckModel Model { get; }
    internal Func<string, string?, nint, string>? OpenWidgetOnMonitor { get; init; }
    internal Action? OpenSavedLayouts { get; init; }
    internal Func<GeuttunDeckHotkey, Func<bool>, string>? SendHotkey { get; init; }
    internal int Capacity => Model.Capacity;
    internal string FilePath { get; }
    internal static string PathFor(string directory, string? account, GeuttunDeckKind kind) =>
        Path.Combine(directory, "GeuttunDecks", PublicWidgetView.AccountProfileName(account),
            GeuttunDeckModel.For(kind).FileName);

    internal GeuttunDeckState Read() => displayed = Load();

    private GeuttunDeckState Load(Action<GeuttunDeckState>? change = null, Func<bool>? shouldWrite = null)
    {
        var info = new FileInfo(FilePath);
        if (info.Exists && info.Length > MaxFileBytes)
            throw new InvalidDataException("덱 설정 파일이 너무 큽니다.");
        void Update(GeuttunDeckState state)
        {
            change!(state);
            ValidateProfiles(state);
            if (state.Version == 2 && (shouldWrite == null || shouldWrite()))
            {
                using var counter = new SizeCounter();
                JsonSerializer.Serialize(counter, state);
            }
        }
        return file.ReadOrUpdate(Model.Defaults, change == null ? null : Update, inspect: ValidateProfiles, shouldWrite: shouldWrite);
    }

    private static bool ValidName(string? name) => name is { Length: <= PageNameLimit } && GeuttunDeckTargets.ValidLabel(name);
    private bool ValidKey(GeuttunDeckKey? key)
    {
        if (key == null || !GeuttunDeckTargets.ValidLabel(key.Title) || !IconIds.Contains(key.Icon) ||
            key.Color is not { Length: 7 } || key.Color[0] != '#' || !key.Color.Skip(1).All(char.IsAsciiHexDigit) ||
            key.Image != null && !GeuttunDeckArtwork.IsThumbnail(key.Image) || key.Target == null) return false;
        return key.Action switch
        {
            "widget" => WidgetEntry.CurrentId(key.Target) is { } widget && WidgetTargets.ContainsKey(widget),
            "web" => GeuttunDeckTargets.CanAdd("web", key.Target),
            "app" => LocalPathShape(key.Target) && (Path.GetExtension(key.Target).Equals(".exe", StringComparison.OrdinalIgnoreCase) ||
                Path.GetExtension(key.Target).Equals(".lnk", StringComparison.OrdinalIgnoreCase)),
            "none" or "layouts" => key.Target.Length == 0,
            "hotkey" => GeuttunDeckHotkey.Named(key.Target) != null,
            "file" => GeuttunDeckDropTargets.IsFileShape(key.Target),
            "reveal" => GeuttunDeckDropTargets.IsLocalShape(key.Target) && Path.GetFileName(key.Target).Length > 0,
            "folder" => LocalPathShape(key.Target),
            "page" => ValidId(key.Target),
            "next-page" or "previous-page" => key.Target.Length == 0,
            _ => false
        };
    }

    private static bool LocalPathShape(string path) => path.Length is >= 3 and <= 2048 &&
        char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] is '\\' or '/' &&
        !path.AsSpan(2).Contains(':') && !path.Any(char.IsControl);

    private static GeuttunDeckPage Page(GeuttunDeckState state, string pageId) =>
        state.Pages.FirstOrDefault(page => page.Id == pageId) ?? throw new InvalidOperationException(Changed);

    private void CheckSlot(int slot)
    {
        if (slot < 0 || slot >= Capacity) throw new ArgumentOutOfRangeException(nameof(slot), "이 덱에 없는 키입니다.");
    }

    internal GeuttunDeckState SetKey(string pageId, int slot, GeuttunDeckKey? key) =>
        SetKeyCore(pageId, slot, key, null, false);
    internal GeuttunDeckState SetKey(string pageId, int slot, GeuttunDeckKey? key, GeuttunDeckKey? expectedKey) =>
        SetKeyCore(pageId, slot, key, expectedKey, true);

    private GeuttunDeckState SetKeyCore(string pageId, int slot, GeuttunDeckKey? key, GeuttunDeckKey? expected, bool compare)
    {
        CheckSlot(slot);
        return displayed = Load(state =>
        {
            var keys = Page(state, pageId).Keys;
            var existing = keys.GetValueOrDefault(slot);
            if (compare && existing != expected) throw new InvalidOperationException(Changed);
            WriteSlot(state, keys, slot, existing, key, restoring: false);
        });
    }

    internal GeuttunDeckState ApplySlotChanges(string profileId, string pageId, IReadOnlyList<GeuttunDeckSlotChange> changes, bool restoring = false)
    {
        if (changes.Count == 0 || changes.Count > Capacity || changes.Select(c => c.Slot).Distinct().Count() != changes.Count)
            throw new ArgumentException("등록할 키 위치를 다시 선택해 주세요.");
        foreach (var change in changes) CheckSlot(change.Slot);
        return displayed = Load(state =>
        {
            if (ActiveProfile(state) != profileId || state.ActivePageId != pageId) throw new InvalidOperationException(Changed);
            var keys = Page(state, pageId).Keys;
            if (changes.Any(c => keys.GetValueOrDefault(c.Slot) != c.Expected)) throw new InvalidOperationException(Changed);
            // WidgetSettingsFile writes only after the entire update and its schema validation succeed.
            foreach (var change in changes) WriteSlot(state, keys, change.Slot, change.Expected, change.Value, restoring);
        });
    }

    private void WriteSlot(GeuttunDeckState state, Dictionary<int, GeuttunDeckKey> keys, int slot, GeuttunDeckKey? existing,
        GeuttunDeckKey? key, bool restoring)
    {
        if (key == null) { keys.Remove(slot); return; }
        if (!ValidKey(key)) throw new ArgumentException("키 이름, 아이콘, 색상과 동작 대상을 확인해 주세요.");
        if (!restoring && (key.Action is "app" or "folder" or "file" or "reveal") && (existing?.Action != key.Action || existing.Target != key.Target) &&
            !GeuttunDeckLauncher.CanUseTarget(key.Action, key.Target))
            throw new ArgumentException("이 PC에서 열 수 있는 앱, 파일 또는 폴더를 선택해 주세요.");
        if (key.Action is "hotkey" or "page" or "none" or "layouts" or "file" or "reveal" ||
            key.Action == "app" && Path.GetExtension(key.Target).Equals(".lnk", StringComparison.OrdinalIgnoreCase))
            PrepareProfiles(state);
        keys[slot] = key with {Title = key.Title.Trim(), Color = key.Color.ToUpperInvariant()};
    }

    internal GeuttunDeckState SwapKeys(string pageId, int from, int to) => SwapCore(pageId, from, to, null, null, false);
    internal GeuttunDeckState SwapKeys(string pageId, int from, int to, GeuttunDeckKey? expectedFrom, GeuttunDeckKey? expectedTo) =>
        SwapCore(pageId, from, to, expectedFrom, expectedTo, true);

    private GeuttunDeckState SwapCore(string pageId, int from, int to, GeuttunDeckKey? expectedFrom, GeuttunDeckKey? expectedTo, bool compare)
    {
        CheckSlot(from);
        CheckSlot(to);
        return displayed = Load(state =>
        {
            var keys = Page(state, pageId).Keys;
            var a = keys.GetValueOrDefault(from);
            var b = keys.GetValueOrDefault(to);
            if (compare && (a != expectedFrom || b != expectedTo)) throw new InvalidOperationException(Changed);
            keys.Remove(from);
            keys.Remove(to);
            if (a != null) keys[to] = a;
            if (b != null) keys[from] = b;
        });
    }

    internal GeuttunDeckState SelectPage(string pageId) => displayed = Load(state => state.ActivePageId = Page(state, pageId).Id);

    internal GeuttunDeckState AddPage(string name) => displayed = Load(state =>
    {
        if (state.Pages.Count >= MaxPages) throw new InvalidOperationException($"페이지는 {MaxPages}개까지 만들 수 있습니다.");
        var page = new GeuttunDeckPage(Guid.NewGuid().ToString("N"), CheckedName(name), new());
        state.Pages.Add(page);
        state.ActivePageId = page.Id;
    });

    internal GeuttunDeckState RenamePage(string pageId, string name) => displayed = Load(state =>
    {
        var page = Page(state, pageId);
        state.Pages[state.Pages.IndexOf(page)] = page with { Name = CheckedName(name) };
    });

    private static string CheckedName(string name) => ValidName(name) ? name.Trim() :
        throw new ArgumentException($"페이지 이름은 1~{PageNameLimit}자로 입력해 주세요.");

    internal GeuttunDeckState RemovePage(string pageId) => displayed = Load(state =>
    {
        var index = state.Pages.IndexOf(Page(state, pageId));
        if (state.Pages.Count == 1) throw new InvalidOperationException("덱에 페이지가 하나 이상 필요합니다.");
        state.Pages.RemoveAt(index);
        foreach (var remaining in state.Pages)
            foreach (var (slot, key) in remaining.Keys.Where(k => k.Value.Action == "page" && k.Value.Target == pageId).ToArray())
                remaining.Keys[slot] = key with { Action = "none", Target = "" };
        if (state.ActivePageId == pageId) state.ActivePageId = state.Pages[Math.Min(index, state.Pages.Count - 1)].Id;
    });

    internal GeuttunDeckState SetMonitor(string? id)
    {
        if (!ValidMonitor(id)) throw new ArgumentException("모니터를 다시 선택해 주세요.");
        bool write = false;
        return displayed = Load(s => { write = s.SelectedMonitorId != id; if (write) { PrepareProfiles(s); s.SelectedMonitorId = id; } }, () => write);
    }

    private static bool ValidMonitor(string? id) => id == null || id.Length == 32 && id.All(char.IsAsciiHexDigit);
}
