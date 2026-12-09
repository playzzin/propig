using System.IO;
using System.Text.Json;

namespace ProPig.Habits;

internal enum GeuttunDeckKind { XL, N4 }

internal sealed record GeuttunDeckKey(string Title, string Action, string Target, string Color, string Icon, string? Image = null);
internal sealed record GeuttunDeckPage(string Id, string Name, Dictionary<int, GeuttunDeckKey> Keys);
internal sealed record GeuttunDeckState(int Version, string ActivePageId, List<GeuttunDeckPage> Pages)
{
    public string ActivePageId { get; set; } = ActivePageId;
}

internal sealed class GeuttunDeckStore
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
    internal int Capacity => Model.Capacity;
    internal string FilePath { get; }
    internal static string PathFor(string directory, string? account, GeuttunDeckKind kind) =>
        Path.Combine(directory, "GeuttunDecks", PublicWidgetView.AccountProfileName(account),
            GeuttunDeckModel.For(kind).FileName);

    internal GeuttunDeckState Read() => displayed = Load();

    private GeuttunDeckState Load(Action<GeuttunDeckState>? change = null)
    {
        var info = new FileInfo(FilePath);
        if (info.Exists && info.Length > 40 * 1024 * 1024)
            throw new InvalidDataException("덱 설정 파일이 너무 큽니다.");
        return file.ReadOrUpdate(Model.Defaults, change, inspect: Validate);
    }

    private void Validate(GeuttunDeckState state)
    {
        if (state.Version != 1) throw new InvalidDataException("이 버전에서 열 수 없는 덱 설정입니다.");
        if (state.Pages is not { Count: >= 1 and <= MaxPages }) throw new InvalidDataException("덱 페이지 목록을 확인해 주세요.");
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var page in state.Pages)
        {
            if (page is null || page.Id is not { Length: >= 1 and <= 64 } ||
                !page.Id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_') || !ids.Add(page.Id) ||
                !ValidName(page.Name) || page.Keys == null || page.Keys.Count > Capacity ||
                page.Keys.Any(pair => pair.Key < 0 || pair.Key >= Capacity || !ValidKey(pair.Value)))
                throw new InvalidDataException("덱의 페이지 또는 키 설정을 읽을 수 없습니다.");
        }
        if (!ids.Contains(state.ActivePageId)) throw new InvalidDataException("열려 있던 덱 페이지를 찾을 수 없습니다.");
    }

    private static bool ValidName(string? name) => name is { Length: <= PageNameLimit } && GeuttunDeckTargets.ValidLabel(name);
    private static bool ValidKey(GeuttunDeckKey? key)
    {
        if (key == null || !GeuttunDeckTargets.ValidLabel(key.Title) || !IconIds.Contains(key.Icon) ||
            key.Color is not { Length: 7 } || key.Color[0] != '#' || !key.Color.Skip(1).All(char.IsAsciiHexDigit) ||
            key.Image != null && !GeuttunDeckArtwork.IsThumbnail(key.Image) || key.Target == null) return false;
        return key.Action switch
        {
            "widget" => WidgetEntry.CurrentId(key.Target) is { } widget && WidgetTargets.ContainsKey(widget),
            "web" => GeuttunDeckTargets.CanAdd("web", key.Target),
            "app" => LocalPathShape(key.Target) && Path.GetExtension(key.Target).Equals(".exe", StringComparison.OrdinalIgnoreCase),
            "folder" => LocalPathShape(key.Target),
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
        if (key != null)
        {
            if (!ValidKey(key)) throw new ArgumentException("키 이름, 아이콘, 색상과 동작 대상을 확인해 주세요.");
            key = key with { Title = key.Title.Trim(), Color = key.Color.ToUpperInvariant() };
        }
        return displayed = Load(state =>
        {
            var keys = Page(state, pageId).Keys;
            var existing = keys.GetValueOrDefault(slot);
            if (compare && existing != expected) throw new InvalidOperationException(Changed);
            if (key == null) { keys.Remove(slot); return; }
            if (key.Action is "app" or "folder" && (existing?.Action != key.Action || existing.Target != key.Target) &&
                !GeuttunDeckTargets.CanAdd(key.Action, key.Target))
                throw new ArgumentException("이 PC에서 열 수 있는 앱 또는 폴더를 선택해 주세요.");
            keys[slot] = key;
        });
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
        if (state.ActivePageId == pageId) state.ActivePageId = state.Pages[Math.Min(index, state.Pages.Count - 1)].Id;
    });

    internal string Run(string pageId, int slot, Func<bool> current, Action<string> openWidget) =>
        Run(pageId, slot, current, openWidget, displayed?.Pages.FirstOrDefault(page => page.Id == pageId)?.Keys.GetValueOrDefault(slot));

    internal string Run(string pageId, int slot, Func<bool> current, Action<string> openWidget, GeuttunDeckKey? expectedKey)
    {
        if (!current() || slot < 0 || slot >= Capacity || expectedKey == null) return Changed;
        bool Matches(GeuttunDeckState state) => state.ActivePageId == pageId &&
            Page(state, pageId).Keys.GetValueOrDefault(slot) == expectedKey;
        bool StillCurrent() => current() && Matches(Load());
        try
        {
            if (expectedKey.Action is "next-page" or "previous-page")
            {
                displayed = Load(state =>
                {
                    if (!current() || !Matches(state)) throw new InvalidOperationException(Changed);
                    var delta = expectedKey.Action == "next-page" ? 1 : -1;
                    var next = (state.Pages.FindIndex(page => page.Id == pageId) + delta + state.Pages.Count) % state.Pages.Count;
                    state.ActivePageId = state.Pages[next].Id;
                });
                return Page(displayed, displayed.ActivePageId).Name;
            }
            if (!StillCurrent()) return Changed;
            if (expectedKey.Action == "widget")
            {
                if (WidgetEntry.ById(expectedKey.Target)?.CanOpen(account) != true) return "이 위젯을 열려면 그뚠뎃에 로그인해 주세요.";
                openWidget(expectedKey.Target);
                return "";
            }
            return GeuttunDeckTargets.Launch(expectedKey.Action, expectedKey.Target, StillCurrent);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            return error is InvalidOperationException { Message: Changed } ? Changed : "저장된 키를 읽거나 실행할 수 없습니다.";
        }
    }
}
