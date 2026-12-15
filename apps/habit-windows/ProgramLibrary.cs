using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ProPig.Habits;

// The launcher and deck share this account directory. Renaming, moving or copying a
// program should not break a star or force a new revision of either layout.
internal sealed class ProgramLibrary(QuickLauncherStore owner)
{
    private readonly WidgetSettingsFile<HashSet<string>> favorites =
        new(Path.Combine(Path.GetDirectoryName(owner.FilePath)!, "favorites.json"));

    internal HashSet<string> Read() => favorites.ReadOrUpdate(() => []);
    internal HashSet<string> Set(string id, bool value) => favorites.ReadOrUpdate(() => [], saved =>
    {
        if (value) saved.Add(id);
        else saved.Remove(id);
    });

    internal static bool StorageError(Exception error) =>
        error is IOException or UnauthorizedAccessException or JsonException;

    internal static string? Identity(GeuttunDeckKey? key)
    {
        if (key == null) return null;
        var target = key.Target;
        switch (key.Action)
        {
            case "app" or "folder" or "file":
                if (!GeuttunDeckDropTargets.IsLocalShape(target)) return null;
                target = Path.TrimEndingDirectorySeparator(target).ToUpperInvariant();
                break;
            case "web":
                if (!Uri.TryCreate(target, UriKind.Absolute, out var uri)) return null;
                target = uri.AbsoluteUri;
                break;
            case GeuttunDeckActions.LauncherGroup:
                break;
            default: return null;
        }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key.Action + "\n" + target)));
    }

    internal static List<DeckMatch> Index(LauncherState state)
    {
        var entries = new List<DeckMatch>();
        foreach (var group in state.Groups.OrderBy(g => QuickLauncherStore.SlotOf(state, g.Id)))
        {
            int slot = QuickLauncherStore.SlotOf(state, group.Id);
            var digest=LauncherWorkspace.Signature(group);
            if (group.Items.Count>1 || group.Workspace!=null)
            {
                string type=group.Workspace==null?"실행 그룹":"작업 환경";
                var key=new GeuttunDeckKey(group.Name,GeuttunDeckActions.LauncherGroup,
                    state.ActiveProfileId+"/"+group.Id,"#143234",GeuttunDeckStore.IconIds.First());
                entries.Add(new() { PageId=group.Id,PageName=group.Name,Slot=slot,Key=key,Title=group.Name,
                    Detail=type+" · "+group.Items.Count+"개",SearchText=group.Name+" "+type,
                    LauncherRevision=state.Revision,GroupSignature=digest });
            }
            for (int i=0;i<group.Items.Count;i++)
            {
                var item=group.Items[i];
                var action = GeuttunDeckActions.Find(item.Action)?.Name ?? "바로가기";
                var key = ProgramTransfer.ItemKey(item.Title, item);
                entries.Add(new()
                {
                    PageId = group.Id, PageName = group.Name, Slot = slot, Key = key,
                    LauncherRevision=state.Revision, Member=i, GroupSignature=digest,
                    Title = group.Items.Count == 1 && group.Workspace==null ? group.Name : item.Title,
                    Detail = group.Name == item.Title ? action : $"{group.Name}  ·  {action}",
                    SearchText = $"{group.Name} {item.Title} {action}"
                });
            }
        }
        DeckMatch.Annotate(entries,state.ActiveProfileId,state.Profiles.FirstOrDefault(p=>p.Id==state.ActiveProfileId)?.Name??"기본");
        return entries;
    }

    // Run only on a worker. No probing of URLs, UNC paths, mapped or removable drives.
    internal static HashSet<string> CheckPaths(IEnumerable<DeckMatch> entries, CancellationToken stop)
    {
        HashSet<string> missing = [], checkedIds = [];
        foreach (var row in entries)
        {
            if (stop.IsCancellationRequested) break;
            if (row.Key is not { Action: "app" or "folder" or "file" } key ||
                row.ProgramId is not { } id || !checkedIds.Add(id)) continue;
            try
            {
                if (new DriveInfo(key.Target[..3]).DriveType == DriveType.Fixed &&
                    !GeuttunDeckLauncher.CanUseTarget(key.Action, key.Target)) missing.Add(id);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            { missing.Add(id); }
        }
        return missing;
    }
}

internal sealed partial class DeckMatch
{
    internal string? ProgramId { get; set; }
    internal bool Duplicate { get; set; }
    internal bool Missing { get; set; }
    internal bool Favorite { get; set; }
    public bool CanStar => ProgramId != null;
    public string StarIcon => Favorite ? "★" : "☆";
    public string StarLabel => Favorite ? $"{Title} 즐겨찾기 해제 (Ctrl+D)" : $"{Title} 즐겨찾기 추가 (Ctrl+D)";
    public string? Notice => Warning ?? (Missing ? "경로 확인" : Duplicate ? "중복" : null);
}
