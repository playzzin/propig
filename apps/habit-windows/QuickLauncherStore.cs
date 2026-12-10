using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ProPig.Habits;

internal sealed record LauncherItem(string Title, string Action, string Target);
internal sealed record LauncherGroup(string Id, string Name, List<LauncherItem> Items);
internal sealed record LauncherState(int Version, long Revision, List<LauncherGroup> Groups)
{
    public long Revision { get; set; } = Revision;
    [JsonIgnore] internal string? SourcePath { get; set; }
}

internal sealed class QuickLauncherStore
{
    internal const int MaxGroups = 24, MaxItems = 8;
    private const int MaxFileBytes = 4 * 1024 * 1024;
    private const string Stale = "빠른 실행 목록이 바뀌었습니다. 다시 선택해 주세요.";
    private readonly WidgetSettingsFile<LauncherState> file;
    internal string FilePath { get; }

    internal QuickLauncherStore(string root, string? uid)
    {
        FilePath = PathFor(root, uid);
        file = new(FilePath);
    }

    internal static string PathFor(string root, string? uid) => Path.Combine(Path.GetFullPath(root), "QuickLauncher",
        PublicWidgetView.AccountProfileName(uid), "groups.json");

    internal LauncherState Read() => Access();
    private LauncherState Access(long? expected = null, Func<List<LauncherGroup>, bool>? edit = null)
    {
        var info = new FileInfo(FilePath);
        if (info.Exists && info.Length > MaxFileBytes) throw new InvalidDataException("빠른 실행 파일이 너무 큽니다.");
        bool changed = false;
        void Apply(LauncherState state)
        {
            if (state.Revision != expected) throw new InvalidOperationException(Stale);
            changed = edit!(state.Groups);
            if (!changed) return;
            if (state.Revision == long.MaxValue) throw new InvalidDataException("빠른 실행의 저장 버전을 갱신할 수 없습니다.");
            state.Revision++;
            Validate(state);
        }
        try
        {
            var state = file.ReadOrUpdate(() => new(1, 0, []), edit == null ? null : Apply,
                inspect: Validate, shouldWrite: () => changed);
            state.SourcePath = FilePath;
            return state;
        }
        catch (JsonException error) { throw new InvalidDataException("빠른 실행 파일의 형식을 읽을 수 없습니다.", error); }
    }

    private static void Validate(LauncherState state)
    {
        if (state.Version != 1 || state.Revision < 0 || state.Groups is not { Count: <= MaxGroups })
            throw new InvalidDataException("빠른 실행 파일의 형식과 버전을 확인해 주세요.");
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in state.Groups)
        {
            if (group == null || !Guid.TryParseExact(group.Id, "N", out _) || !ids.Add(group.Id) ||
                !GeuttunDeckTargets.ValidLabel(group.Name) || group.Items is not { Count: <= MaxItems } ||
                group.Items.Any(item => !ValidShape(item)))
                throw new InvalidDataException("빠른 실행 그룹이나 항목의 형식을 확인해 주세요.");
        }
    }

    private static bool ValidShape(LauncherItem? item)
    {
        if (item == null || !GeuttunDeckTargets.ValidLabel(item.Title) || item.Target == null) return false;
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
        var local = WindowsLaunchTarget.ResolveDeckPath(path);
        if (local == null || !local.IsQuickLauncherTarget()) throw InvalidTarget();
        var label = local.Shortcut != null || local.InternetAddress != null || local.DeckAction == "app"
            ? Path.GetFileNameWithoutExtension(path) : Path.GetFileName(path);
        if (label.Length == 0) label = path[..1] + " 드라이브";
        return new(ShortName(label), local.DeckAction, local.InternetAddress ?? path);
    }

    private static ArgumentException InvalidTarget() =>
        new("이 PC의 앱·폴더·문서 또는 로그인 정보가 없는 HTTP(S) 주소를 선택해 주세요.");

    private static string ShortName(string text, string suffix = "")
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
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(item.Target));
        return item with { Title = item.Title.Trim(), Target = target };
    }

    private static bool SameTarget(LauncherItem left, LauncherItem right) => left.Action == right.Action &&
        string.Equals(left.Target, right.Target, left.Action == "web" ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);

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

    internal LauncherState Add(long revision, string? groupId, string? newName, IReadOnlyList<LauncherItem> items)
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
                Find(groups, groupId).Items.AddRange(added);
                return added.Count != 0;
            }
            if (groups.Count >= MaxGroups) throw new ArgumentException($"그룹은 {MaxGroups}개까지 만들 수 있습니다.");
            name ??= ShortName(added[0].Title, added.Count == 1 ? "" : $" 외 {added.Count - 1}개");
            groups.Add(new(Guid.NewGuid().ToString("N"), name, added));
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
            group.Items.RemoveAt(index);
        }
        return true;
    });

    internal LauncherState Merge(long revision, string fromGroup, string toGroup) => Access(revision, groups =>
    {
        var from = Find(groups, fromGroup);
        var to = Find(groups, toGroup);
        if (from.Id == to.Id) return false;
        to.Items.AddRange(NewItems(from.Items, to.Items));
        groups.Remove(from);
        return true;
    });
}
