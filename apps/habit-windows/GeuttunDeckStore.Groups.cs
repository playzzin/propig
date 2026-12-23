using System.IO;
using System.Text.Json.Serialization;

namespace ProPig.Habits;

internal sealed record GeuttunDeckGroup(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool KeepOpen = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool CustomName = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool CustomIcon = false);

internal sealed partial class GeuttunDeckStore
{
    internal const int GroupBackSlot = 0;
    internal const int MaxStoredPages = MaxPages * (1 + GeuttunDeckGrid.Maximum);
    internal const string DefaultGroupName = "새 키 폴더";

    internal static List<GeuttunDeckPage> VisiblePages(GeuttunDeckState state) =>
        state.Pages.Where(page => !page.IsGroup).ToList();

    internal static string CyclePage(GeuttunDeckState state, string from, int delta)
    {
        var pages = VisiblePages(state);
        var id = GroupOwner(state, from)?.Page.Id ?? from;
        var index = pages.FindIndex(page => page.Id == id);
        return pages[(index + delta + pages.Count) % pages.Count].Id;
    }

    internal static (GeuttunDeckPage Page, int Slot, GeuttunDeckKey Key)? GroupOwner(GeuttunDeckState state, string id)
    {
        foreach (var page in state.Pages.Where(page => !page.IsGroup))
            foreach (var (slot, key) in page.Keys)
                if (key.Action == "group" && key.Target == id) return (page, slot, key);
        return null;
    }

    private static void CheckWritableSlot(GeuttunDeckPage page, int slot)
    {
        if (page.IsGroup && slot == GroupBackSlot)
            throw new InvalidOperationException("뒤로 키는 첫 칸에 고정돼 있어요.");
    }

    internal GeuttunDeckState CreateGroup(string profileId, string pageId,
        IReadOnlyDictionary<int, GeuttunDeckKey?> expected, int? anchor = null)
    {
        if (expected.Count == 0) throw new ArgumentException("묶을 키를 선택하세요.");
        int first = anchor ?? expected.Keys.Min();
        if (!expected.ContainsKey(first)) throw new ArgumentException("키 폴더를 놓을 키를 선택하세요.");
        List<ReservedDeckKey> reserved = [];
        return EditLayout(state =>
        {
            if (ActiveProfile(state) != profileId || state.ActivePageId != pageId) throw new InvalidOperationException(Changed);
            foreach (var slot in expected.Keys) CheckSlot(state, slot);
            var page = Page(state, pageId);
            if (page.IsGroup || expected.Values.Any(key => key?.Action == "group"))
                throw new InvalidOperationException("키 폴더 안에는 또 다른 키 폴더를 넣을 수 없어요.");
            if (expected.Any(pair => page.Keys.GetValueOrDefault(pair.Key) != pair.Value))
                throw new InvalidOperationException(Changed);
            var children = expected.OrderBy(pair => pair.Key == first ? -1 : pair.Key)
                .Where(pair => pair.Value != null).Select(pair => pair.Key).ToArray();
            var capacity = GeuttunDeckGrid.For(state).Capacity;
            if (children.Length >= capacity)
                throw new InvalidOperationException($"키 폴더에는 키를 {capacity - 1}개까지 넣을 수 있어요.");

            var group = new GeuttunDeckPage(NewId(), DefaultGroupName, new(), Group: new());
            for (int i = 0; i < children.Length; i++)
                RelocateKey(page, children[i], group, i + 1, reserved);
            page.Keys[first] = new(DefaultGroupName, "group", group.Id, "#25413D", "folder");
            state.Pages.Add(group);
            return "키 폴더 만들기";
        }, registration: true, protectedSlots: reserved);
    }

    internal GeuttunDeckState OpenGroup(string profileId, string pageId, int slot, GeuttunDeckKey key) => displayed = Load(state =>
    {
        if (key.Action != "group" || state.ActivePageId != pageId || !SourceKeyMatches(state, profileId, pageId, slot, key))
            throw new InvalidOperationException(Changed);
        state.ActivePageId = Page(state, key.Target).Id;
    }, snapshotWhileEditing: false);

    internal GeuttunDeckState LeaveGroup(string profileId, string groupId) => displayed = Load(state =>
    {
        if (ActiveProfile(state) != profileId || state.ActivePageId != groupId || GroupOwner(state, groupId) is not { } owner)
            throw new InvalidOperationException(Changed);
        state.ActivePageId = owner.Page.Id;
    }, snapshotWhileEditing: false);

    internal GeuttunDeckState SetGroupKeepOpen(string profileId, string pageId, int slot, GeuttunDeckKey key, bool keepOpen) =>
        EditLayout(state =>
        {
            if (key.Action != "group" || state.ActivePageId != pageId || !SourceKeyMatches(state, profileId, pageId, slot, key))
                throw new InvalidOperationException(Changed);
            var group = Page(state, key.Target);
            state.Pages[state.Pages.IndexOf(group)] = group with { Group = group.Group! with { KeepOpen = keepOpen } };
            return "실행 후 닫기 설정";
        });

    internal GeuttunDeckState MoveIntoGroup(string profileId, string parentId, int from, GeuttunDeckKey source,
        string groupId, int to, GeuttunDeckKey? expectedTarget)
    {
        List<ReservedDeckKey> reserved = [];
        return EditLayout(state => MoveIntoGroup(state, profileId, parentId, from, source, groupId, to, expectedTarget, reserved),
            registration: true, protectedSlots: reserved);
    }

    private string MoveIntoGroup(GeuttunDeckState state, string profileId, string parentId, int from, GeuttunDeckKey source,
        string groupId, int to, GeuttunDeckKey? expectedTarget, List<ReservedDeckKey> reserved)
    {
        CheckSlot(state, from);
        CheckSlot(state, to);
        if (source.Action == "group") throw new InvalidOperationException("키 폴더 안에는 또 다른 키 폴더를 넣을 수 없어요.");
        if (state.ActivePageId != groupId || !SourceKeyMatches(state, profileId, parentId, from, source) ||
            GroupOwner(state, groupId) is not { } owner || owner.Page.Id != parentId)
            throw new InvalidOperationException(Changed);
        var group = Page(state, groupId);
        CheckWritableSlot(group, to);
        if (group.Keys.GetValueOrDefault(to) != expectedTarget) throw new InvalidOperationException(Changed);
        SwapReservations(reserved, owner.Page, from, group, to);
        if (expectedTarget == null) owner.Page.Keys.Remove(from);
        else owner.Page.Keys[from] = expectedTarget;
        group.Keys[to] = source;
        return "키를 키 폴더로 옮기기";
    }

    private static void RememberGroupAppearance(GeuttunDeckState state, GeuttunDeckKey? existing, GeuttunDeckKey key)
    {
        if (existing?.Action != "group" || key.Action != "group" || existing.Target != key.Target) return;
        var group = Page(state, key.Target);
        var appearance = group.Group!;
        var updated = appearance with
        {
            CustomName = appearance.CustomName || key.Title != existing.Title,
            CustomIcon = appearance.CustomIcon || key.Icon != existing.Icon || key.Image != existing.Image
        };
        if (updated != appearance) state.Pages[state.Pages.IndexOf(group)] = group with { Group = updated };
    }

    private static void RefreshGroups(GeuttunDeckState state)
    {
        var groups = state.Pages.Where(page => page.IsGroup).ToArray();
        if (groups.Length == 0) return;
        foreach (var group in groups)
        {
            if (GroupOwner(state, group.Id) is not { } owner)
            {
                state.Pages.Remove(group);
                if (state.ActivePageId == group.Id) state.ActivePageId = VisiblePages(state)[0].Id;
                continue;
            }
            var titles = group.Keys.OrderBy(pair => pair.Key).Select(pair => pair.Value.Title).ToArray();
            string name = group.Group!.CustomName ? owner.Key.Title :
                titles.Length == 0 ? DefaultGroupName :
                FitName(titles[0], titles.Length > 1 ? $" 외 {titles.Length - 1}개" : "", GeuttunDeckTargets.LabelLimit);
            if (owner.Key.Title != name) owner.Page.Keys[owner.Slot] = owner.Key with { Title = name };
            string pageName = FitName(name, "", PageNameLimit);
            if (group.Name != pageName) state.Pages[state.Pages.IndexOf(group)] = group with { Name = pageName };
        }
    }

    private static string FitName(string name, string suffix, int limit)
    {
        int length = Math.Min(name.Length, limit - suffix.Length);
        if (length > 0 && length < name.Length && char.IsHighSurrogate(name[length - 1])) length--;
        return name[..length].TrimEnd() + suffix;
    }

    private static void ValidateGroupLinks(IReadOnlyList<GeuttunDeckPage> pages)
    {
        var groups = pages.Where(page => page.IsGroup).Select(page => page.Id).ToHashSet(StringComparer.Ordinal);
        var visible = pages.Where(page => !page.IsGroup).Select(page => page.Id).ToHashSet(StringComparer.Ordinal);
        var owners = new HashSet<string>(StringComparer.Ordinal);
        foreach (var page in pages)
        {
            if (page.IsGroup && page.Keys.ContainsKey(GroupBackSlot)) throw InvalidGroup();
            foreach (var key in page.Keys.Values)
            {
                if (key.Action == "group" && (page.IsGroup || !groups.Contains(key.Target) || !owners.Add(key.Target)))
                    throw InvalidGroup();
                if (key.Actions().Any(step => step.Action == "page" && step.Target.Length > 0 && !visible.Contains(step.Target)))
                    throw new InvalidDataException("같은 프로필의 페이지를 키 대상으로 선택해 주세요.");
            }
        }
        if (owners.Count != groups.Count) throw InvalidGroup();
    }

    private static InvalidDataException InvalidGroup() => new("키 폴더의 연결 또는 첫 칸을 확인해 주세요.");
}
