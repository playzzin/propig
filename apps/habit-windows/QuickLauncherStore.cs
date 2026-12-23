using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ProPig.Habits;

internal sealed record LauncherAppearance(string Theme = "system", string Mascot = QuickLauncherSkins.DefaultMascot, string Tint = "neutral",
    bool Folded = false, bool KnobEnabled = false, bool ReuseApps = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] LauncherKnobKeys? KnobKeys = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool ShowNames = false)
{
    // Old settings enabled the wheel and three global shortcuts together.
    // Preserve that behavior until the owner changes either control.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? WheelSelection { get; init; }
    internal bool UseWheel => WheelSelection ?? KnobEnabled;
}
internal sealed record LauncherItem(string Title, string Action, string Target)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Icon { get; init; }
    // Optional embedded XL artwork. Older launcher versions preserve it as extension data.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public GeuttunDeckStoredArtwork? DeckImage { get; init; }
    internal GeuttunDeckStoredArtwork? ValidImage =>
        GeuttunDeckArtwork.IsThumbnail(DeckImage?.Text) ? DeckImage : null;
    // Preserve extensions across unrelated edits. The visible launch target defines runtime identity.
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; init; }
    public bool Equals(LauncherItem? other) => other != null && Title == other.Title && Action == other.Action &&
        Target == other.Target && Icon == other.Icon && DeckImage == other.DeckImage;
    public override int GetHashCode() => HashCode.Combine(Title, Action, Target, Icon, DeckImage);
}
internal sealed record LauncherGroup(string Id, string Name, List<LauncherItem> Items)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool ButtonLocked { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? Slot { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public LauncherWorkspace? Workspace { get; init; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; init; }
}
internal sealed record LauncherState(int Version, long Revision, List<LauncherGroup> Groups)
{
    public long Revision { get; set; } = Revision;
    [JsonIgnore] internal string? SourcePath { get; set; }
    [JsonIgnore] internal QuickLauncherStore.EditProof? SourceProof { get; init; }
    [JsonIgnore] internal string ActiveProfileId { get; init; } = QuickLauncherStore.DefaultProfileId;
    [JsonIgnore] internal IReadOnlyList<LauncherProfile> Profiles { get; init; } = [];
    [JsonIgnore] internal bool AppSwitchPaused { get; init; }
    [JsonIgnore] internal string? ManualProfileId { get; init; }
    internal string? ProfileFor(string exe) => AppSwitchPaused ? null :
        Profiles.FirstOrDefault(p => p.Apps.Contains(exe, StringComparer.OrdinalIgnoreCase))?.Id ?? ManualProfileId;
    [JsonIgnore] internal string Layout { get; init; } = QuickLauncherStore.DefaultLayout;
    [JsonIgnore] internal string? ProfileMascot { get; init; }
    [JsonIgnore] internal int ButtonCount { get; init; } = QuickLauncherStore.DefaultButtonCount;
}

internal sealed partial class QuickLauncherStore
{
    internal const int MaxGroups = 24, MaxItems = 8;
    private const int MaxFileBytes = 32 * 1024 * 1024;
    private const string Stale = "빠른 실행 목록이 바뀌었습니다. 다시 선택해 주세요.";
    private readonly WidgetSettingsFile<ProfilesFile> file;
    private readonly GeuttunDeckSnapshots snapshots;
    internal string FilePath { get; }

    private readonly Lazy<GeuttunDeckStore> linkedDeck;
    internal GeuttunDeckStore LinkedDeck => linkedDeck.Value;

    internal QuickLauncherStore(string root, string? uid, TimeProvider? snapshotTime = null)
    {
        linkedDeck = new(() => new(root, uid, GeuttunDeckKind.XL));
        FilePath = PathFor(root, uid);
        file = new(FilePath, profileByteLimit: MaxFileBytes);
        snapshots = new(FilePath, snapshotTime ?? TimeProvider.System);
    }

    internal static string PathFor(string root, string? uid) => Path.Combine(Path.GetFullPath(root), "QuickLauncher",
        PublicWidgetView.AccountProfileName(uid), "groups.json");

    internal LauncherState Read() => ProfilesAccess();
    private const string WorkspaceConflict = "저장한 창 배치와 맞지 않아요. ‘작업 환경 · 화면 변경’에서 대상을 확인해 주세요.";

    private LauncherState Access(long revision, Func<List<LauncherGroup>,bool> edit, bool destructive = false,
        EditProof? expected = null, Action? verifyDeck = null, bool forceBackup = false) =>
        ProfilesAccess(revision, doc =>
        {
            var groups = Active(doc).Groups;
            // A merge must not silently discard the source's placement. Slot moves
            // keep the group ID. An explicit delete has its own confirmation.
            var bound = groups.Where(g => g.Workspace?.Bound(g) == true).Select(g => g.Id).ToArray();
            if (!edit(groups)) return false;
            foreach (var id in bound)
            {
                var current = groups.FirstOrDefault(g => g.Id == id);
                if (current == null ? !destructive : current.Workspace?.Bound(current) != true)
                    throw new InvalidOperationException(WorkspaceConflict);
            }
            return true;
        }, forceBackup: forceBackup, expected: expected, verifyDeck: verifyDeck, destructive: destructive);

    private static void ValidateGroups(List<LauncherGroup> groups, bool requireSlots)
    {
        if (groups == null || groups.Count > MaxGroups) throw new InvalidDataException("빠른 실행 그룹 수를 확인해 주세요.");
        var slots = new HashSet<int>();
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in groups)
        {
            if (group == null || !Guid.TryParseExact(group.Id, "N", out _) || !ids.Add(group.Id) ||
                !GeuttunDeckTargets.ValidLabel(group.Name) || group.Items is not { Count: <= MaxItems } ||
                group.Items.Any(item => !ValidShape(item)) || group.Workspace is { Valid:false } ||
                (requireSlots && (group.Slot is not int slot || (uint)slot >= MaxGroups || !slots.Add(slot))))
                throw new InvalidDataException("빠른 실행 그룹이나 항목의 형식을 확인해 주세요.");
        }
    }

    private static bool ValidShape(LauncherItem? item)
    {
        if (item == null || !GeuttunDeckTargets.ValidLabel(item.Title) || item.Target == null) return false;
        if (item.Icon != null && (item.Action != "web" || !GeuttunDeckStore.IconIds.Contains(item.Icon))) return false;
        if (item.Action == "web") return GeuttunDeckDropTargets.Web(item.Target) != null;
        if (!GeuttunDeckDropTargets.IsLocalShape(item.Target)) return false;
        var ext = Path.GetExtension(item.Target);
        return item.Action switch
        {
            "app" => (ext.Equals(".exe", StringComparison.OrdinalIgnoreCase) && !WindowsLaunchTarget.IsLauncherInterpreter(item.Target)) ||
                ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase),
            "folder" => true,
            "file" => GeuttunDeckDropTargets.IsFileShape(item.Target),
            _ => false
        };
    }

    internal static LauncherItem FromEntry(GeuttunDeckDropData.Entry entry)
    {
        if (entry?.Value is not { Length: > 0 and <= 4096 } value || value.Any(char.IsControl))
            throw InvalidTarget();
        if (!entry.IsPath)
        {
            value = value.Trim();
            if (GeuttunDeckDropTargets.Web(value) is {} web)
                return new(ShortName(web.IdnHost), "web", web.AbsoluteUri);
            if (value.Length >= 2 && value[0] == '"' && value[^1] == '"') value = value[1..^1];
        }
        if (!GeuttunDeckDropTargets.IsLocalShape(value)) throw InvalidTarget();
        var path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(value));
        var local = WindowsLaunchTarget.ResolveRegistrationPath(path);
        if (local == null || !local.IsQuickLauncherTarget()) throw InvalidTarget();
        var label = local.Shortcut != null || local.InternetAddress != null || local.DeckAction == "app"
            ? Path.GetFileNameWithoutExtension(path) : Path.GetFileName(path);
        if (label.Length == 0) label = path[..1] + " 드라이브";
        return new(ShortName(label), local.DeckAction, local.InternetAddress ?? path);
    }

    private static ArgumentException InvalidTarget() =>
        new("이 PC의 앱·폴더·문서 또는 로그인 정보가 없는 HTTP(S) 주소를 선택해 주세요.");

    internal static string ShortName(string text, string suffix = "")
    {
        var name = new StringBuilder();
        var elements = StringInfo.GetTextElementEnumerator(text);
        while (elements.MoveNext())
        {
            var element = elements.GetTextElement();
            if (name.Length + element.Length + suffix.Length > GeuttunDeckTargets.LabelLimit) break;
            if (element.EnumerateRunes().Any(rune => Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or
                UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator)) continue;
            name.Append(element);
        }
        var result = name.ToString().Trim();
        return (result.Length == 0 ? "바로가기" : result) + suffix;
    }

    private static string Name(string name) => GeuttunDeckTargets.ValidLabel(name)
        ? name.Trim() : throw new ArgumentException($"그룹 이름은 1~{GeuttunDeckTargets.LabelLimit}자로 입력해 주세요.");

    private static LauncherGroup Find(List<LauncherGroup> groups, string id) =>
        groups.FirstOrDefault(group => group.Id == id) ?? throw new InvalidOperationException(Stale);

    private static LauncherItem Normalize(LauncherItem item)
    {
        if (!ValidShape(item)) throw InvalidTarget();
        var target = item.Action == "web" ? GeuttunDeckDropTargets.Web(item.Target)!.AbsoluteUri :
            LocalTarget(item.Target);
        return item with { Title = item.Title.Trim(), Target = target };
    }

    internal static string LocalTarget(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    internal static bool SameTarget(LauncherItem left, LauncherItem right)
    {
        if (left.Action != right.Action) return false;
        if (left.Action != "web") return GeuttunDeckDropTargets.IsLocalShape(left.Target) &&
            GeuttunDeckDropTargets.IsLocalShape(right.Target) &&
            string.Equals(LocalTarget(left.Target), LocalTarget(right.Target), StringComparison.OrdinalIgnoreCase);
        // Use the same URL form as Normalize. Path, query and fragment remain case-sensitive.
        return GeuttunDeckDropTargets.Web(left.Target) is { } url &&
            url.AbsoluteUri == GeuttunDeckDropTargets.Web(right.Target)?.AbsoluteUri;
    }

    private static List<LauncherItem> NewItems(IEnumerable<LauncherItem> candidates, List<LauncherItem> existing)
    {
        var added = new List<LauncherItem>();
        foreach (var item in candidates)
        {
            if (existing.Any(old => SameTarget(old, item)) || added.Any(old => SameTarget(old, item))) continue;
            if (existing.Count + added.Count >= MaxItems) throw new ArgumentException($"한 그룹에는 {MaxItems}개까지 담을 수 있습니다.");
            added.Add(item);
        }
        return added;
    }

    internal LauncherState Add(long revision, string? groupId, string? newName, IReadOnlyList<LauncherItem> items) =>
        AddAtCore(revision, groupId, newName, items, null, false);

    internal LauncherState AddSeparately(long revision, IReadOnlyList<LauncherItem> items, int? startSlot = null)
    {
        if (items == null || items.Count is < 1 or > MaxGroups) throw new ArgumentException("추가할 항목 수를 확인해 주세요.");
        var candidates = new List<LauncherItem>();
        foreach (var raw in items)
        {
            var item = Normalize(raw);
            if (!candidates.Any(existing => SameTarget(existing, item))) candidates.Add(item);
        }
        if (Read().Revision != revision) throw new InvalidOperationException(Stale);
        foreach (var item in candidates)
            if (item.Action != "web" && QuickLauncherRunner.Resolve(item) == null) throw InvalidTarget();
        return Access(revision, groups =>
        {
            if (groups.Count + candidates.Count > MaxGroups)
                throw new ArgumentException($"바로가기는 {MaxGroups}개까지 만들 수 있습니다.");
            int[] slots;
            if (startSlot is { } first)
            {
                VerifySlot(first);
                RequireEmpty(groups, first);
                // Follow the same display order as XL. Never wrap to an earlier page or move a neighbour.
                var used = groups.Select(g => g.Slot!.Value).ToHashSet();
                slots = Enumerable.Range(first, MaxGroups - first).Where(i => !used.Contains(i)).Take(candidates.Count).ToArray();
                if (slots.Length < candidates.Count)
                    throw new ArgumentException($"{first + 1}번부터 빈칸이 {slots.Length}개예요. 더 앞쪽 빈칸에 놓아 주세요.");
            }
            else slots = FreeInOrder(groups, candidates.Count);
            for (int i = 0; i < candidates.Count; i++)
                groups.Add(new(Guid.NewGuid().ToString("N"), candidates[i].Title, [candidates[i]]) { Slot = slots[i] });
            SortGroups(groups);
            return candidates.Count != 0;
        });
    }

    internal LauncherState Insert(long revision, string neighbor, bool after, IReadOnlyList<LauncherItem> items)
    {
        if (string.IsNullOrEmpty(neighbor)) throw new InvalidOperationException(Stale);
        return AddAtCore(revision, null, null, items, neighbor, after);
    }

    internal LauncherState AddAt(long revision, int slot, string? name, IReadOnlyList<LauncherItem> items)
    {
        VerifySlot(slot);
        return AddAtCore(revision, null, name, items, null, false, slot);
    }

    private LauncherState AddAtCore(long revision, string? groupId, string? newName, IReadOnlyList<LauncherItem> items, string? neighbor, bool after, int? slot = null)
    {
        if (items == null || items.Count > GeuttunDeckDropData.Limit || (items.Count == 0 && (groupId != null || newName == null)))
            throw new ArgumentException("추가할 항목을 선택해 주세요.");
        var name = newName == null ? null : Name(newName);
        var candidates = items.Select(Normalize).ToArray();
        // Resolve new local targets outside the write lock. The commit checks the revision again.
        var before = Read();
        if (before.Revision != revision) throw new InvalidOperationException(Stale);
        var original = groupId == null ? null : Find(before.Groups, groupId);
        var added = NewItems(candidates, original?.Items ?? []);
        foreach (var item in added)
            if (item.Action != "web" && QuickLauncherRunner.Resolve(item) == null) throw InvalidTarget();
        return Access(revision, groups =>
        {
            if (groupId != null)
            {
                var destination = Find(groups, groupId);
                if (destination.Workspace is { } plan && added.Count > 0)
                {
                    if (!plan.Bound(destination)) throw new InvalidOperationException(WorkspaceConflict);
                    // New shortcuts have no captured position yet. Keep existing
                    // seats and focus paired with the same items.
                    var seats = new WorkspaceSeat?[plan.Seats.Length + added.Count];
                    plan.Seats.CopyTo(seats, 0);
                    groups[groups.IndexOf(destination)] = destination with { Workspace = plan with { Seats = seats } };
                }
                destination.Items.AddRange(added);
                return added.Count != 0;
            }
            if (groups.Count >= MaxGroups) throw new ArgumentException($"그룹은 {MaxGroups}개까지 만들 수 있습니다.");
            name ??= ShortName(added[0].Title, added.Count == 1 ? "" : $" 외 {added.Count - 1}개");
            var group = new LauncherGroup(Guid.NewGuid().ToString("N"), name, added);
            if (neighbor == null)
            {
                var destination = slot ?? FreeInOrder(groups, 1)[0];
                RequireEmpty(groups, destination);
                group.Slot = destination;
                groups.Add(group);
                SortGroups(groups);
            }
            else PlaceBeside(groups, Find(groups, neighbor), group, after);
            return true;
        });
    }

    internal LauncherState Rename(long revision, string groupId, string name)
    {
        var title = Name(name);
        return Access(revision, groups =>
        {
            var group = Find(groups, groupId);
            if (group.Name == title) return false;
            groups[groups.IndexOf(group)] = group with { Name = title };
            return true;
        });
    }

    internal LauncherState Remove(long revision, string groupId, int? itemIndex = null) => Access(revision, groups =>
    {
        var group = Find(groups, groupId);
        if (itemIndex is not int index) groups.Remove(group);
        else
        {
            if ((uint)index >= (uint)group.Items.Count) throw new InvalidOperationException(Stale);
            if (group.Workspace is { } plan)
            {
                if (!plan.Bound(group)) throw new InvalidOperationException(WorkspaceConflict);
                if (group.Items.Count == 1)
                    throw new InvalidOperationException("작업 환경에는 항목이 하나 이상 필요해요. 모두 지우려면 ‘칸 비우기’를 선택해 주세요.");
                var seats = plan.Seats.Where((_, i) => i != index).ToArray();
                int focus = plan.Focus == index ? -1 : plan.Focus > index ? plan.Focus - 1 : plan.Focus;
                groups[groups.IndexOf(group)] = group with { Workspace = plan with { Seats = seats, Focus = focus } };
            }
            group.Items.RemoveAt(index);
        }
        return true;
    }, destructive:true);

    // Only the clear notice holds the original group. Restore its ID so that XL links work again.
    internal LauncherState RestoreCleared(long revision, string profile, LauncherGroup group) => ProfilesAccess(revision, doc =>
    {
        var active = Active(doc);
        if (active.Id != profile || group.Slot is not int slot || active.Groups.Any(g => g.Id == group.Id))
            throw new InvalidOperationException(Stale);
        RequireEmpty(active.Groups, slot);
        active.Groups.Add(group);
        SortGroups(active.Groups);
        return true;
    });

    internal LauncherState Merge(long revision, string fromGroup, string toGroup)
    {
        var snapshot = Read();
        if (snapshot.Revision != revision) throw new InvalidOperationException(Stale);
        var verifyDeck = fromGroup == toGroup ? null :
            ProtectDeckLinks(new HashSet<string>(StringComparer.Ordinal) { snapshot.ActiveProfileId + "/" + fromGroup });
        return Access(revision, groups =>
        {
            var from = Find(groups, fromGroup);
            var to = Find(groups, toGroup);
            if (from.Id == to.Id) return false;
            if (from.Workspace != null || to.Workspace != null)
                throw new InvalidOperationException("작업 환경은 다른 그룹과 합칠 수 없어요. 빈칸으로 옮겨 주세요.");
            to.Items.AddRange(NewItems(from.Items, to.Items));
            groups.Remove(from);
            return true;
        }, destructive: true, expected: snapshot.SourceProof, verifyDeck: verifyDeck);
    }

    internal LauncherState Reorder(long revision, string sourceId, string targetId, bool after) => Access(revision, groups =>
    {
        var source = Find(groups, sourceId);
        var target = Find(groups, targetId);
        var from = groups.IndexOf(source);
        var to = groups.IndexOf(target) + (after ? 1 : 0);
        if (from < to) to--;
        if (from == to) return false;
        var positions = groups.Select(g => g.Slot).ToArray();
        groups.RemoveAt(from);
        groups.Insert(to, source);
        for (int i = 0; i < groups.Count; i++) groups[i].Slot = positions[i];
        return true;
    });

    internal LauncherState Ungroup(long revision, string id) => Access(revision, groups =>
    {
        var group = Find(groups, id);
        if (group.Items.Count < 2) return false;
        if (group.Workspace != null) throw new InvalidOperationException("창 배치가 있는 작업 환경은 그룹을 풀 수 없어요.");
        if (groups.Count - 1 + group.Items.Count > MaxGroups)
            throw new ArgumentException($"그룹을 풀면 {MaxGroups}개를 넘습니다. 먼저 다른 그룹을 정리해 주세요.");
        var first = group with { Name = group.Items[0].Title, Items = [group.Items[0]] };
        groups[groups.IndexOf(group)] = first;
        var previous = first;
        foreach (var item in group.Items.Skip(1))
        {
            var single = new LauncherGroup(Guid.NewGuid().ToString("N"), item.Title, [item]);
            PlaceBeside(groups, previous, single, true);
            previous = single;
        }
        return true;
    });

    internal LauncherState EditItem(long revision, string id, int index, LauncherItem item, bool repairMatches = false,
        bool renameButton = false)
    {
        var replacement = Normalize(item);
        var before = Read();
        if (before.Revision != revision) throw new InvalidOperationException(Stale);
        var row = Find(before.Groups, id);
        if ((uint)index >= (uint)row.Items.Count) throw new InvalidOperationException(Stale);
        if (row.Items.Where((_, i) => i != index).Any(other => SameTarget(other, replacement)))
            throw new ArgumentException("이 그룹에는 같은 대상이 이미 있습니다.");
        var previous = row.Items[index];
        if (row.Workspace is { } plan && (!plan.Bound(row) ||
            plan.Seats[index] is { } seat && seat.TargetKey != LauncherWorkspace.Key(replacement)))
            throw new InvalidOperationException(WorkspaceConflict);
        // A title-only repair can keep a disconnected drive's stored path. A new path must resolve
        // under the same rules as a drop; launching independently revalidates every shortcut and target.
        if (!SameTarget(previous, replacement) && replacement.Action != "web" && QuickLauncherRunner.Resolve(replacement) == null)
            throw InvalidTarget();
        return Access(revision, groups =>
        {
            var focus = Find(groups, id);
            if (focus.Items.ElementAtOrDefault(index) != previous) throw new InvalidOperationException(Stale);
            if (repairMatches && previous.Action is "app" or "file" or "folder" &&
                replacement.Action == previous.Action && !SameTarget(previous, replacement))
            {
                foreach (var other in groups.Where(g => g.Id != id && g.Workspace == null))
                {
                    int at = other.Items.FindIndex(i => SameTarget(i, previous));
                    if (at < 0) continue;
                    if (other.Items.Any(i => SameTarget(i, replacement)))
                        throw new ArgumentException("다른 그룹에 새 경로가 이미 있어요. 이 항목만 변경해 주세요.");
                    other.Items[at] = other.Items[at] with { Target = replacement.Target };
                }
            }
            bool rename = renameButton && focus.Items.Count == 1 && focus.Workspace == null && focus.Name != replacement.Title;
            if (previous == replacement && !rename) return false;
            focus.Items[index] = replacement;
            if (rename) groups[groups.IndexOf(focus)] = focus with { Name = replacement.Title };
            return true;
        }, forceBackup: repairMatches);
    }

    internal static string AppearancePathFor(string root, string? uid) =>
        Path.Combine(Path.GetDirectoryName(PathFor(root, uid))!, "appearance.json");

    private string AppearancePath => Path.Combine(Path.GetDirectoryName(FilePath)!, "appearance.json");

    private sealed class AppearanceFile
    {
        public int Version { get; set; } = 1;
        public LauncherAppearance? Value { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<string>? ConfirmedGroups { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public Dictionary<string, int>? PageStarts { get; set; }
        [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }
    }

    internal LauncherAppearance ReadAppearance() => ReadAppearance(null);
    internal LauncherAppearance ReadAppearance(Dictionary<string, int>? remembered)
    {
        var saved = AccessAppearance();
        if (remembered != null && saved.PageStarts is { Count: <= MaxProfiles } starts)
            foreach (var (id, slot) in starts)
                if ((id == DefaultProfileId || Guid.TryParseExact(id, "N", out _)) && slot is > 0 and < MaxGroups)
                    remembered.TryAdd(id, slot);
        return CompatibleAppearance(saved.Value) ?? new();
    }

    // View state belongs to the local appearance, never the shared button definitions.
    // Keep the first logical slot so a different number of rows can still reveal it.
    internal void SavePageStart(LauncherState current, int slot)
    {
        if (slot is < 0 or >= MaxGroups) throw new ArgumentOutOfRangeException(nameof(slot));
        var id = current.ActiveProfileId;
        string[]? full = null;
        HashSet<string>? expired = null;
        bool Save(AppearanceFile saved)
        {
            if ((saved.PageStarts?.GetValueOrDefault(id) ?? 0) == slot) return false;
            var starts = saved.PageStarts ??= new();
            if (slot != 0 && starts.Count >= MaxProfiles && !starts.ContainsKey(id))
            {
                if (expired == null)
                {
                    full = starts.Keys.ToArray();
                    return false;
                }
                foreach (var stale in expired) starts.Remove(stale);
                if (starts.Count >= MaxProfiles) throw new InvalidOperationException(Stale);
            }
            if (slot == 0) starts.Remove(id);
            else starts[id] = slot;
            if (starts.Count == 0) saved.PageStarts = null;
            return true;
        }
        AccessAppearance(Save);
        if (full == null) return;
        // An older window can be missing newly created profiles. Only reclaim space
        // at capacity, with a fresh profile list and without nesting the file locks.
        var latest = Read();
        if (latest.Revision != current.Revision || latest.ActiveProfileId != id)
            throw new InvalidOperationException(Stale);
        expired = full.Except(latest.Profiles.Select(profile => profile.Id)).ToHashSet();
        AccessAppearance(Save);
    }

    internal LauncherAppearance SaveAppearance(LauncherAppearance value)
    {
        var compatible = CompatibleAppearance(value);
        return Appearance(ValidAppearance(compatible) ? compatible : throw new ArgumentException("지원되는 테마, 캐릭터, 강조색을 선택해 주세요."));
    }

    internal bool ReadFolded() => ReadAppearance().Folded;
    internal void SaveFolded(bool folded) => Appearance(null, folded);

    private static LauncherAppearance? CompatibleAppearance(LauncherAppearance? value) => value?.Mascot is
        "tabby" or "angora" or "croc" or "croc_lie" or "dino" or "pig" or "star" ? value with { Mascot = QuickLauncherSkins.DefaultMascot } : value;

    private static bool ValidAppearance(LauncherAppearance? value) => value != null && QuickLauncherSkins.Valid(value);

    private LauncherAppearance Appearance(LauncherAppearance? change, bool? folded = null)
    {
        var saved = AccessAppearance(state =>
        {
            var previous = state.Value ?? new();
            var next = (change ?? previous) with { Folded = folded ?? previous.Folded };
            if (CompatibleAppearance(previous) == CompatibleAppearance(next)) return false;
            state.Value = next;
            return true;
        });
        return CompatibleAppearance(saved.Value) ?? new();
    }

    private AppearanceFile AccessAppearance(Func<AppearanceFile, bool>? update = null)
    {
        var path = AppearancePath;
        var info = new FileInfo(path);
        if (info.Exists && info.Length > 8192) throw new InvalidDataException("빠른 실행 모양 설정 파일이 너무 큽니다.");
        var file = new WidgetSettingsFile<AppearanceFile>(path, profileByteLimit: 8192);
        var changed = false;
        try
        {
            return file.ReadOrUpdate(() => new(), update == null ? null : state => changed = update(state),
                inspect: state =>
                {
                    if (state.Version != 1 || state.Value != null && !ValidAppearance(CompatibleAppearance(state.Value)))
                        throw new InvalidDataException("빠른 실행 모양 설정의 형식과 버전을 확인해 주세요.");
                }, shouldWrite: () => changed);
        }
        catch (JsonException error) { throw new InvalidDataException("빠른 실행 모양 설정을 읽을 수 없습니다.", error); }
    }

}
