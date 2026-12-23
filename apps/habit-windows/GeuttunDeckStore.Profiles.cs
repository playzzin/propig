using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ProPig.Habits;

// Only inactive profiles store page payloads here. The active profile uses the existing
// top-level ActivePageId and Pages so every editor and launch check reads the same data.
// Apps: lower-case program file names ("code.exe") whose windows switch the XL to this profile.
internal sealed record GeuttunDeckProfile(string Id, string Name,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ActivePageId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] List<GeuttunDeckPage>? Pages = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string[]? Apps = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] GeuttunDeckGrid? Grid = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool PinNext = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? LauncherProfileId = null);

internal sealed partial class GeuttunDeckStore
{
    internal const int MaxProfiles = 12;
    internal const int ProfileNameLimit = PageNameLimit;
    private const string OriginalProfile = "default";
    private const string DefaultProfileName = "기본 프로필";
    private const string MissingProfile = "프로필이 변경되었습니다. 목록에서 다시 선택해 주세요.";
    private const int MaxFileBytes = 40 * 1024 * 1024;

    internal string ActiveProfile(GeuttunDeckState state)
    {
        return state.ActiveProfileId ?? OriginalProfile;
    }

    internal IReadOnlyList<(string Id, string Name)> Profiles(GeuttunDeckState state)
    {
        return state.Profiles is {} profiles ? profiles.Select(p => (p.Id, p.Name)).ToArray() : [(OriginalProfile, DefaultProfileName)];
    }

    private static string ProfileName(string name) => ValidName(name) ? name.Trim()
        : throw new ArgumentException($"프로필 이름은 1~{ProfileNameLimit}자로 입력해 주세요.");

    private static string NewId() => Guid.NewGuid().ToString("N");
    private static int ProfileIndex(GeuttunDeckState state, string id)
    {
        var index = state.Profiles!.FindIndex(p => p.Id == id);
        return index >= 0 ? index : throw new InvalidOperationException(MissingProfile);
    }

    // Versions above 2 carry fields older apps would drop on rewrite, so those apps refuse the file instead.
    // 3 adds backgrounds and 4 adds key logic. Two shipped branches used 5 independently for groups
    // and animated icons. Only 6 guarantees an older reader cannot misinterpret a layout combining both.
    internal const int BackgroundVersion = 3;
    internal const int ExtendedVersion = 4;
    internal const int GroupVersion = 5;
    internal const int AnimatedIconVersion = GroupVersion;
    internal const int GroupsAndAnimationVersion = 6;
    internal const int NativeLauncherVersion = 7;
    internal const int GridVersion = 8;
    internal const int LinkedGroupVersion = 9;
    internal const int ProfileAndMediaVersion = 10;

    internal const int TimeVersion = 11;
    internal const int ShelfVersion = 12;
    private static bool KnownVersion(int version) => version is 2 or BackgroundVersion or ExtendedVersion or GroupVersion or GroupsAndAnimationVersion or NativeLauncherVersion or GridVersion or LinkedGroupVersion or ProfileAndMediaVersion or TimeVersion or ShelfVersion;

    private static bool HasNativeLauncherKey(GeuttunDeckKey key) =>
        (key.Action, key.Target) == ("widget", "quick-launcher") ||
        key.Hold is { Action: "widget", Target: "quick-launcher" } || key.Double is { Action: "widget", Target: "quick-launcher" } ||
        key.Steps?.Any(step => step is { Action: "widget", Target: "quick-launcher" }) == true;

    private static IEnumerable<GeuttunDeckPage> LayoutPages(GeuttunDeckState state) =>
        (state.Pages ?? []).Concat(state.Profiles?.SelectMany(profile => profile?.Pages ?? []) ?? []).Where(page => page != null);

    private static IEnumerable<GeuttunDeckKey> PageKeys(IEnumerable<GeuttunDeckPage> pages) =>
        pages.Where(page => page?.Keys != null).SelectMany(page => page.Keys.Values).Where(key => key != null);

    // The file version its actions need, 0 when there are none. Versions 1 and 2 are decided by PrepareProfiles.
    private static int ActionVersion(IEnumerable<GeuttunDeckPage> pages) => PageKeys(pages).SelectMany(key => key.Actions())
        .Select(step => GeuttunDeckActions.Find(step?.Action)?.FileVersion ?? 0).DefaultIfEmpty().Max();

    internal bool UsesLauncherGroup(string target) =>
        UsesAnyLauncherGroup(new HashSet<string>(StringComparer.Ordinal) { target });

    internal bool UsesAnyLauncherGroup(IReadOnlySet<string> targets, IReadOnlySet<string>? profiles = null) =>
        LauncherLinkNotice(targets, profiles) != null;

    // Read inactive layouts and keep the originals of partially supported keys.
    // Do not switch the active page or alter the editor's snapshot.
    internal string? LauncherLinkNotice(IReadOnlySet<string>? targets = null,
        IReadOnlySet<string>? profiles = null, string? removingProfile = null)
    {
        List<ReservedDeckKey> reserved = [];
        var state = Load(historyKeys: reserved);
        var prefix = removingProfile == null ? null : removingProfile + "/";
        bool PointsToLauncher(GeuttunDeckKey key) => key.Actions().Any(action =>
            action is { Action: "launcher-group", Target: { } target } &&
            (targets?.Contains(target) == true || prefix != null && target.StartsWith(prefix, StringComparison.Ordinal)));
        foreach (var (id, name) in Profiles(state))
        {
            var profile = state.Profiles?.FirstOrDefault(p => p.Id == id);
            if (profile?.LauncherProfileId is { } partner && (partner == removingProfile || profiles?.Contains(partner) == true))
                return $"그뚠뎃 ‘{name}’과 연결돼 있어요.\n같이 바꿀 런처 프로필 → 연결 안 함";
            if (prefix == null && targets is not { Count: > 0 }) continue;
            var pages = id == ActiveProfile(state) ? state.Pages : profile?.Pages ?? [];
            foreach (var page in pages)
            {
                string Location(int slot) =>
                    $"그뚠뎃 ‘{name}’의 ‘{page.Name}’ {slot + 1}번 키와 연결돼 있어요.\n키 편집에서 연결을 먼저 바꿔 주세요.";
                foreach (var (slot, key) in page.Keys)
                    if (PointsToLauncher(key)) return Location(slot);
                foreach (var hidden in reserved)
                    if (hidden.Keys == page.Keys && PointsToLauncher(hidden.Original)) return Location(hidden.Slot);
            }
        }
        return null;
    }

    internal static bool HasAnimatedIcons(IEnumerable<GeuttunDeckPage> pages) =>
        PageKeys(pages).Any(key => GeuttunDeckArtwork.IsAnimatedIcon(key.Image));

    private static void MarkExtensions(GeuttunDeckState state)
    {
        var pages = LayoutPages(state).ToArray();
        var groups = pages.Any(page => page.IsGroup);
        var animation = HasAnimatedIcons(pages);
        var keyLogic = state.Profiles?.Any(profile => profile?.Apps != null) == true ||
            pages.Any(page => page.Keys?.Values.Any(key => key != null && key.HasExtensions()) == true);
        var actions = ActionVersion(pages);
        var version = actions >= LinkedGroupVersion ? actions :
            // Older readers ignore Grid and PinNext. Only stored slots outside 8×4 require v8.
            GeuttunDeckGrid.Expanded(pages) ? GridVersion :
            PageKeys(pages).Any(HasNativeLauncherKey) ? NativeLauncherVersion :
            groups && animation ? GroupsAndAnimationVersion : groups ? GroupVersion : animation ? AnimatedIconVersion :
            keyLogic ? ExtendedVersion : pages.Any(page => page.Background != null) ? BackgroundVersion : 2;
        // Keep the original version floor when damaged art prevents identifying every feature it carried.
        if (state.Version > version && PageKeys(pages).Any(key => !key.HasValidArtwork))
            version = state.Version;
        if (version > 2) PrepareProfiles(state);
        if (version > 2 || state.Version > 2) state.Version = version;
    }

    private static void PrepareProfiles(GeuttunDeckState state)
    {
        if (state.Version >= 2) return;
        state.Version = 2;
        state.ActiveProfileId = OriginalProfile;
        state.Profiles = [new(OriginalProfile, DefaultProfileName)];
    }

    private static void Activate(GeuttunDeckState state, int index)
    {
        var profiles = state.Profiles!;
        var next = profiles[index];
        if (state.ActiveProfileId == next.Id) return;
        var old = ProfileIndex(state, state.ActiveProfileId!);
        profiles[old] = profiles[old] with {ActivePageId = state.ActivePageId, Pages = state.Pages};
        state.ActivePageId = next.ActivePageId!;
        state.Pages = next.Pages!;
        profiles[index] = next with {ActivePageId = null, Pages = null};
        state.ActiveProfileId = next.Id;
        state.AutoProfileReturnId = null;
    }

    internal GeuttunDeckState SelectWorkspacePage(WorkspaceDeck target)
    {
        bool changed=false;
        return displayed=Load(state=>
        {
            if(ActiveProfile(state)!=target.Profile)
            {
                if(state.AutoProfilesLocked) throw new InvalidOperationException("프로필 잠금을 먼저 풀어 주세요.");
                PrepareProfiles(state);
                Activate(state,ProfileIndex(state,target.Profile));
                changed=true;
            }
            if(!state.Pages.Any(p=>p.Id==target.Page && !p.IsGroup)) throw new InvalidOperationException(Changed);
            changed|=state.ActivePageId!=target.Page;
            state.ActivePageId=target.Page;
        },()=>changed,snapshotWhileEditing:false,switchingProfile:true);
    }

    internal GeuttunDeckState SelectProfile(string id)
    {
        bool changed = false;
        return displayed = Load(state =>
        {
            if (id == ActiveProfile(state)) return;
            PrepareProfiles(state);
            Activate(state, ProfileIndex(state, id));
            changed = true;
        }, () => changed, snapshotWhileEditing: false, switchingProfile: true);
    }

    // Switch for the app in front. returnProfile is where an unconnected app goes back to (null after returning).
    internal GeuttunDeckState SelectProfileForApp(string id, string? returnProfile)
    {
        bool changed = false;
        return displayed = Load(state =>
        {
            if (id == ActiveProfile(state) || state.SwitchingBlocked) return;
            PrepareProfiles(state);
            Activate(state, ProfileIndex(state, id));
            state.AutoProfileReturnId = returnProfile;
            changed = true;
        }, () => changed, snapshotWhileEditing: false, keepProfileHistory: true, switchingProfile: true);
    }

    internal void InspectImport(GeuttunDeckTransferData data)
    {
        _ = ProfileName(data.Name);
        GeuttunDeckGrid.Validate(data.Grid);
        ValidatePages(data.Pages, data.ActivePageId, new(StringComparer.Ordinal));
    }

    internal GeuttunDeckState AddImportedProfile(string name, IReadOnlyList<GeuttunDeckPage> pages, string activePageId,
        GeuttunDeckGrid? grid = null, bool pinNext = false)
    {
        var title = ProfileName(name);
        if (pages is not {Count: >= 1 and <= MaxStoredPages}) throw new InvalidDataException("가져올 프로필의 페이지 수를 확인해 주세요.");
        var (newPages, selected) = CopyPages(pages.ToList(), activePageId);
        return displayed = Load(state =>
        {
            PrepareProfiles(state);
            InsertProfile(state, title, selected, newPages, grid, pinNext);
        });
    }

    internal IReadOnlyList<GeuttunDeckSnapshot> ListSnapshots() => ListSnapshots(includeInactiveProfiles: false);

    internal IReadOnlyList<GeuttunDeckSnapshot> ListSnapshots(bool includeInactiveProfiles, bool includeDaily = false)
    {
        var choices = new List<GeuttunDeckSnapshot>();
        var points = includeDaily ? snapshots.History() : snapshots.Dates().Select(stamp => new BackupPoint(stamp));
        foreach (var point in points)
        {
            try
            {
                choices.AddRange(ReadSnapshot(point.Stamp, point.Day).Select(layout => layout.Description with { Day = point.Day })
                    .Where(profile => includeInactiveProfiles || profile.IsActive));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
            {
                // Rotation may remove a snapshot while the menu is opening.
            }
        }
        return choices;
    }

    internal IReadOnlyList<GeuttunDeckSnapshot> DescribeSnapshot(DateTimeOffset savedAt) =>
        ReadSnapshot(savedAt).Select(profile => profile.Description).ToArray();

    internal GeuttunDeckState RestoreSnapshot(GeuttunDeckSnapshot snapshot) => RestoreSnapshot(snapshot, profileId: null);

    internal GeuttunDeckState RestoreSnapshot(GeuttunDeckSnapshot snapshot, string? profileId)
    {
        const string changed = "선택한 배치 백업이 바뀌었습니다. 목록을 다시 열어 주세요.";
        var layout = ReadSnapshot(snapshot.SavedAt, snapshot.Day).FirstOrDefault(profile => profileId == null
            ? profile.Description.IsActive : profile.Description.ProfileId == profileId);
        if (layout == null) throw new InvalidOperationException(changed);
        bool previewedLayout = (profileId == null && snapshot.IsActive) || snapshot.ProfileId == layout.Description.ProfileId;
        if (previewedLayout && layout.Description != (snapshot with { Day = null })) throw new InvalidOperationException(changed);
        return AddImportedProfile(snapshot.RestoredName, TransferPages(layout.Pages, out _), layout.ActivePageId, layout.Grid, layout.PinNext);
    }

    private sealed record SnapshotLayout(GeuttunDeckSnapshot Description, List<GeuttunDeckPage> Pages, string ActivePageId,
        GeuttunDeckGrid? Grid = null, bool PinNext = false);

    private static SnapshotLayout DescribeLayout(DateTimeOffset stamp, string id, string name, bool isActive,
        List<GeuttunDeckPage> pages, string activePageId) =>
        new(new(stamp, name, pages.Count, pages.Sum(page => page.Keys.Count)) { ProfileId = id, IsActive = isActive },
            pages, activePageId);

    private IReadOnlyList<SnapshotLayout> ReadSnapshot(DateTimeOffset stamp, DateOnly? day = null)
    {
        using var stream = snapshots.Open(stamp, day);
        if (stream.Length > MaxFileBytes) throw new InvalidDataException("그뚠뎃 배치 백업 파일이 너무 큽니다.");
        using var document = JsonDocument.Parse(stream);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty(nameof(GeuttunDeckState.Version), out var versionElement) ||
            versionElement.ValueKind != JsonValueKind.Number || !versionElement.TryGetInt32(out var version))
            throw InvalidProfiles();
        if (version == 1)
        {
            var saved = root.Deserialize<GeuttunDeckState>() ?? throw InvalidProfiles();
            ValidateProfiles(saved);
            return [DescribeLayout(stamp, OriginalProfile, DefaultProfileName, true, saved.Pages, saved.ActivePageId)];
        }
        if (!KnownVersion(version) || !root.TryGetProperty(nameof(GeuttunDeckState.Profiles), out var rows) ||
            rows.ValueKind != JsonValueKind.Array || rows.GetArrayLength() is < 1 or > MaxProfiles)
            throw InvalidProfiles();

        // A malformed payload or duplicate ID only makes that profile unavailable for restore.
        var activeId = SnapshotString(root, nameof(GeuttunDeckState.ActiveProfileId));
        var profiles = rows.EnumerateArray().Where(row => row.ValueKind == JsonValueKind.Object)
            .Select(row => (Id: SnapshotString(row, nameof(GeuttunDeckProfile.Id)), Row: row))
            .Where(profile => ValidId(profile.Id))
            .GroupBy(profile => profile.Id!, StringComparer.Ordinal);
        var layouts = new List<SnapshotLayout>();
        foreach (var matches in profiles)
        {
            if (matches.Count() != 1) continue;
            var row = matches.First().Row;
            var name = SnapshotString(row, nameof(GeuttunDeckProfile.Name));
            if (!ValidName(name)) continue;
            bool isActive = matches.Key == activeId;
            if (isActive && (HasSnapshotValue(row, nameof(GeuttunDeckProfile.Pages)) ||
                HasSnapshotValue(row, nameof(GeuttunDeckProfile.ActivePageId)))) continue;
            var payload = isActive ? root : row;
            var selected = SnapshotString(payload, nameof(GeuttunDeckProfile.ActivePageId));
            if (selected == null || !payload.TryGetProperty(nameof(GeuttunDeckProfile.Pages), out var pagesElement)) continue;
            try
            {
                var pages = pagesElement.Deserialize<List<GeuttunDeckPage>>() ?? throw InvalidProfiles();
                ValidatePages(pages, selected, new(StringComparer.Ordinal), verifyArtwork: false);
                var grid = row.TryGetProperty(nameof(GeuttunDeckProfile.Grid), out var cell) ? cell.Deserialize<GeuttunDeckGrid?>() : null;
                GeuttunDeckGrid.Validate(grid);
                var pin = row.TryGetProperty(nameof(GeuttunDeckProfile.PinNext),out var flag) && flag.ValueKind == JsonValueKind.True;
                if (version < GridVersion && GeuttunDeckGrid.Expanded(pages)) continue;
                if (ActionVersion(pages) is >= LinkedGroupVersion and var needed && version < needed) continue;
                layouts.Add(DescribeLayout(stamp, matches.Key, name!, isActive, pages, selected) with { Grid = grid, PinNext = pin });
            }
            catch (Exception error) when (error is JsonException or InvalidDataException)
            {
                // Other profiles can still be recovered from this copy.
            }
        }
        return layouts;
    }

    private static string? SnapshotString(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static bool HasSnapshotValue(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind != JsonValueKind.Null;

    internal static List<GeuttunDeckPage> TransferPages(IReadOnlyList<GeuttunDeckPage> pages, out int omittedImages)
    {
        omittedImages = 0;
        var result = new List<GeuttunDeckPage>(pages.Count);
        foreach (var page in pages)
        {
            Dictionary<int, GeuttunDeckKey>? repaired = null;
            foreach (var (slot, key) in page.Keys)
            {
                if (key.HasValidArtwork) continue;
                repaired ??= new(page.Keys);
                repaired[slot] = key with { Image = null };
                omittedImages++;
            }
            result.Add(repaired == null ? page : page with { Keys = repaired });
        }
        return result;
    }

    private (List<GeuttunDeckPage> Pages, string Selected) CopyPages(List<GeuttunDeckPage> from, string activePage, bool verifyArtwork = true)
    {
        ValidatePages(from, activePage, new(StringComparer.Ordinal), verifyArtwork);
        var ids = from.ToDictionary(page => page.Id, _ => NewId(), StringComparer.Ordinal);
        var copied = from.Select(page => page with
        {
            Id = ids[page.Id],
            Keys = page.Keys.ToDictionary(pair => pair.Key, pair => pair.Value.MapPageLinks(id => ids[id]))
        }).ToList();
        return (copied, ids[activePage]);
    }

    private static void InsertProfile(GeuttunDeckState state, string title, string activePage, List<GeuttunDeckPage> pages,
        GeuttunDeckGrid? grid = null, bool pinNext = false)
    {
        var profiles = state.Profiles!;
        if (profiles.Count >= MaxProfiles) throw new InvalidOperationException($"프로필은 {MaxProfiles}개까지 만들 수 있습니다.");
        profiles.Add(new(NewId(), title, activePage, pages, Grid: grid, PinNext: pinNext));
        Activate(state, profiles.Count - 1);
    }

    internal GeuttunDeckState AddProfile(string name)
    {
        var title = ProfileName(name);
        return displayed = Load(state =>
        {
            PrepareProfiles(state);
            string id = NewId();
            InsertProfile(state, title, id, [new(id, "페이지 1", new())]);
        });
    }

    internal GeuttunDeckState RenameProfile(string id, string name)
    {
        var title = ProfileName(name);
        return displayed = Load(state =>
        {
            PrepareProfiles(state);
            var index = ProfileIndex(state, id);
            state.Profiles![index] = state.Profiles[index] with {Name = title};
        });
    }

    internal GeuttunDeckState RemoveProfile(string id) =>
        OrganizeProfiles(new HashSet<string> { id }, null, ProfileRevision);

    // Validate both versions before any mutation, including inactive pages. Unknown versions,
    // mixed schemas and malformed profiles are left on disk for recovery.
    private void ValidateProfiles(GeuttunDeckState state)
    {
        if (!ValidMonitor(state.SelectedMonitorId)) throw InvalidProfiles();
        if (ActionVersion(LayoutPages(state)) is >= LinkedGroupVersion and var needed && state.Version < needed) throw InvalidProfiles();
        if (state.Version < GridVersion && GeuttunDeckGrid.Expanded(LayoutPages(state))) throw InvalidProfiles();
        if (state.Version < NativeLauncherVersion && PageKeys(LayoutPages(state)).Any(HasNativeLauncherKey))
            throw InvalidProfiles();
        var pageIds = new HashSet<string>(StringComparer.Ordinal);
        if (state.Version < GroupVersion &&
            (state.Pages?.Any(page => page?.IsGroup == true) == true ||
             state.Profiles?.Any(profile => profile?.Pages?.Any(page => page?.IsGroup == true) == true) == true))
            throw InvalidGroup();
        if (state.Version == 1)
        {
            if (state.Profiles != null || state.ActiveProfileId != null) throw InvalidProfiles();
            ValidatePages(state.Pages, state.ActivePageId, pageIds, verifyArtwork: false);
            return;
        }
        if (!KnownVersion(state.Version))
            throw new InvalidDataException("이 버전에서 열 수 없는 덱 설정입니다.");
        if (state.Profiles is not {Count: >= 1 and <= MaxProfiles}) throw InvalidProfiles();
        ValidatePages(state.Pages, state.ActivePageId, pageIds, verifyArtwork: false);
        bool active = false;
        var profileIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var profile in state.Profiles)
        {
            if (profile == null || !ValidId(profile.Id) || !profileIds.Add(profile.Id) || !ValidName(profile.Name)) throw InvalidProfiles();
            GeuttunDeckGrid.Validate(profile.Grid);
            if (profile.Id == state.ActiveProfileId)
            {
                if (profile.Pages != null || profile.ActivePageId != null) throw InvalidProfiles();
                active = true;
            }
            else ValidatePages(profile.Pages, profile.ActivePageId, pageIds, verifyArtwork: false);
        }
        if (!active) throw InvalidProfiles();
        ValidateProfileApps(state);
    }

    internal static bool ValidId(string? id) => id is {Length: >= 1 and <= 64} &&
        id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    private static InvalidDataException InvalidProfiles() => new("덱의 프로필 목록을 읽을 수 없습니다.");

    private void ValidatePages(List<GeuttunDeckPage>? pages, string? activePage, HashSet<string> ids, bool verifyArtwork = true)
    {
        if (pages is not {Count: >= 1 and <= MaxStoredPages} ||
            pages.Count(page => page is { IsGroup: false }) is < 1 or > MaxPages)
            throw new InvalidDataException("덱 페이지 목록을 확인해 주세요.");
        bool active = false;
        foreach (var page in pages)
        {
            if (page is null || !ValidId(page.Id) || !ids.Add(page.Id) || !ValidName(page.Name) ||
                page.Background != null && !ValidBackground(page.Background) ||
                page.Keys == null || page.Keys.Count > GeuttunDeckGrid.Maximum ||
                page.Keys.Any(pair => pair.Key < 0 || pair.Key >= GeuttunDeckGrid.Maximum || !ValidKey(pair.Value, stored: true, verifyArtwork: verifyArtwork)))
                throw new InvalidDataException("덱의 페이지 또는 키 설정을 읽을 수 없습니다.");
            active |= page.Id == activePage;
        }
        if (!active) throw new InvalidDataException("열려 있던 덱 페이지를 찾을 수 없습니다.");
        ValidateGroupLinks(pages);
    }
}
