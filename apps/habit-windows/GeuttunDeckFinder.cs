namespace ProPig.Habits;

// The index lives only while the finder is open. Other profiles are loaded only on request. No paths, URLs or arguments in the search text.
internal sealed partial class DeckMatch
{
    internal required string PageId { get; init; }
    internal required string PageName { get; init; }
    internal string? ParentId { get; init; }
    internal int? Slot { get; init; }
    internal GeuttunDeckKey? Key { get; init; }
    internal required string SearchText { get; set; }
    public required string Title { get; init; }
    public required string Detail { get; set; }
    public string? Warning { get; init; }
    public bool Hidden { get; init; }
    public bool CanEdit => Key != null && !Hidden;
    public bool NeedsReview => Notice != null;
    public bool NeedsRepair => Missing || Warning is "실행 그룹 연결 끊김" or "프로필 연결 끊김";
    public bool Linked => !Launcher && Key?.Action == GeuttunDeckActions.LauncherGroup && !NeedsReview;
    public string? Badge => Notice switch
    {
        "실행 그룹 연결 끊김" or "프로필 연결 끊김" => "연결 끊김",
        "실행 그룹 확인 필요" => "확인 필요",
        "경로 확인" => "경로 복구",
        "중복" => Launcher ? "같은 프로필" : "같은 페이지",
        null => Linked ? "연결됨" : null,
        "현재 배열 밖" or "동작 미설정" => Notice,
        _ => "동작 확인"
    };
    public string Location => ShelfEntry is { } item ? item.Image ? "이미지" : "문구" :
        Slot is int slot ? $"{slot + 1:00}" : "페이지";
    public string Accessible => $"{Title} · {Detail}" + (Slot is int ? $" · {Location}번 키" : "") +
        (Linked ? " · 런처 연결됨" : Notice == null ? "" : $" · {Notice}") + (Favorite ? " · 즐겨찾기" : "") + (Destination.Length>0?" · "+Destination:"");

    private const string Consonants = "ㄱㄲㄴㄷㄸㄹㅁㅂㅃㅅㅆㅇㅈㅉㅊㅋㅌㅍㅎ";
    private static string Initials(string value) => string.Create(value.Length, value, (chars, text) =>
    {
        for (int i = 0; i < text.Length; i++)
            chars[i] = text[i] is >= '가' and <= '힣' ? Consonants[(text[i] - '가') / 588] : text[i];
    });
    private static string Fold(string value) => string.Concat(value.Where(c => !char.IsWhiteSpace(c))).ToUpperInvariant();
    private string? foldedTitle, foldedDetail, initials;

    internal int Score(string[] terms)
    {
        int score = 0;
        foreach (var term in terms)
        {
            if (term.StartsWith('#') && int.TryParse(term.AsSpan(1), out var number))
            {
                if (Slot == null || Slot + 1 != number) return -1;
                continue;
            }
            foldedTitle ??= Fold(Title);
            if (foldedTitle == term) continue;
            if (foldedTitle.StartsWith(term, StringComparison.Ordinal)) score += 1;
            else if (foldedTitle.Contains(term, StringComparison.Ordinal)) score += 2;
            else if ((initials ??= Initials(foldedTitle)).Contains(term, StringComparison.Ordinal)) score += 3;
            else if ((foldedDetail ??= Fold(SearchText + " " + Warning) + " " + Initials(Fold(SearchText))).Contains(term, StringComparison.Ordinal)) score += 5;
            else return -1;
        }
        return score;
    }

    internal static IEnumerable<DeckMatch> Filter(IEnumerable<DeckMatch> source, string input)
    {
        var terms = input.ToUpperInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (terms.Length == 0) return source;
        return source.Select(row => (row, score: row.Score(terms))).Where(item => item.score >= 0)
            .OrderBy(item => item.score).ThenBy(item => item.row.Key?.Action == "group").Select(item => item.row);
    }

    internal static List<DeckMatch> Index(GeuttunDeckState state, Func<GeuttunDeckKey, bool> missingProfile,
        IReadOnlyDictionary<string, LauncherGroupChoice> links, bool linksAvailable, bool showNames)
    {
        var result = new List<DeckMatch>();
        var capacity = GeuttunDeckGrid.For(state).Capacity;
        var folders = state.Pages.Where(page => page.IsGroup).ToDictionary(page => page.Id);
        var pages = GeuttunDeckStore.VisiblePages(state);
        var current = GeuttunDeckStore.GroupOwner(state, state.ActivePageId)?.Page.Id ?? state.ActivePageId;
        foreach (var (page, n) in pages.Select((page, i) => (page, i + 1)).OrderByDescending(pair => pair.page.Id == current))
        {
            var caption = showNames ? page.Name : $"페이지 {n}";
            result.Add(new() { PageId = page.Id, PageName = page.Name, Title = caption, SearchText = "페이지",
                Detail = $"{n}페이지  ·  등록된 키 {page.Keys.Count}개" });
            AddKeys(page, caption);
        }
        return result;

        void AddKeys(GeuttunDeckPage page, string path, string? parent = null, bool parentHidden = false)
        {
            foreach (var (slot, key) in page.Keys.OrderBy(pair => pair.Key))
            {
                var hidden = parentHidden || slot >= capacity;
                var title = key.Title;
                var warning = key.Action == "none" ? "동작 미설정" : key.KeyWarning();
                if (missingProfile(key)) warning = "프로필 연결 끊김";
                if (key.Action == "launcher-group")
                {
                    if (links.TryGetValue(key.Target, out var group)) title = group.Name;
                    else warning = linksAvailable ? "실행 그룹 연결 끊김" : "실행 그룹 확인 필요";
                }
                var action = GeuttunDeckActions.Find(key.Action)?.Name ?? "동작 없음";
                result.Add(new() { PageId = page.Id, PageName = page.Name, ParentId = parent, Key = key, Slot = slot,
                    Title = title, Detail = $"{path}  ·  {action}", SearchText = $"{path} {key.Title} {action}",
                    Hidden = hidden, Warning = hidden ? "현재 배열 밖" : warning });
                if (parent == null && key.Action == "group" && folders.TryGetValue(key.Target, out var groupPage))
                    AddKeys(groupPage, $"{path} › {title}", page.Id, hidden);
            }
        }
    }
}

internal sealed partial class GeuttunDeckStore
{
    // Validate the exact source and target under the normal layout lock, including a moved or removed folder.
    // This is navigation only. It never dispatches a command and never rewrites a key.
    internal GeuttunDeckState Locate(string profile, string from, DeckMatch match)
    {
        var write = from != match.PageId;
        return displayed = Load(layout =>
        {
            if (ActiveProfile(layout) != profile || layout.ActivePageId != from || match.Hidden ||
                layout.Pages.FirstOrDefault(p => p.Id == match.PageId) is not { } target ||
                target.Name != match.PageName || target.IsGroup != (match.ParentId != null) ||
                match.Slot is int slot && (match.Key == null || !SourceKeyMatches(layout, profile, target.Id, slot, match.Key)))
                throw new InvalidOperationException(Changed);
            if (target.IsGroup && (GroupOwner(layout, target.Id) is not { } owner || owner.Page.Id != match.ParentId ||
                owner.Slot >= GeuttunDeckGrid.For(layout).Capacity)) throw new InvalidOperationException(Changed);
            layout.ActivePageId = target.Id;
        }, shouldWrite: () => write, snapshotWhileEditing: false);
    }
}
