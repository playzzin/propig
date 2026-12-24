using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ProPig.Habits;

internal sealed record LauncherProfile(string Id, string Name)
{
    internal string Layout { get; init; } = QuickLauncherStore.DefaultLayout;
    internal string? Mascot { get; init; }
    internal int GroupCount { get; init; }
    internal LauncherItem? PreviewItem { get; init; }
    internal IReadOnlyList<string> Apps { get; init; } = [];
}

internal sealed partial class QuickLauncherStore
{
    internal const int MaxProfiles = 12, MinButtonCount = 1, MaxButtonCount = 12, DefaultButtonCount = 4;
    internal const string DefaultProfileId = "default", DefaultLayout = "vertical";

    // Separate the persisted envelope from the view. In v2 a group's items are stored exactly
    // once, inside their profile. The view still exposes the active profile via state.Groups.
    private sealed class ProfilesFile
    {
        [JsonRequired] public int Version { get; set; }
        [JsonRequired] public long Revision { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<LauncherGroup>? Groups { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? ActiveProfileId { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<ProfileData>? Profiles { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool AppSwitchPaused { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? ManualProfileId { get; set; }
        [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }
    }
    private sealed class ProfileData
    {
        [JsonRequired] public string Id { get; set; } = null!;
        [JsonRequired] public string Name { get; set; } = null!;
        [JsonRequired] public string Layout { get; set; } = null!;
        [JsonRequired] public int ButtonCount { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Mascot { get; set; }
        [JsonRequired] public List<LauncherGroup> Groups { get; set; } = null!;
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<string>? LinkedApps { get; set; }
        [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }
    }

    private static ProfileData NewProfile(string id, string name, List<LauncherGroup>? groups = null) => new()
    { Id = id, Name = name, Layout = DefaultLayout, ButtonCount = DefaultButtonCount, Groups = groups ?? [],
        Mascot = id == DefaultProfileId ? null : QuickLauncherSkins.DefaultMascot };

    private static InvalidDataException BadProfiles() => new("런처 프로필 파일의 형식이나 저장된 배치를 확인해 주세요.");
    private static bool KnownMascot(string mascot) => QuickLauncherSkins.Mascots.Any(c => c.Id == mascot);
    private static bool KnownLayout(string layout) => layout is "vertical" or "horizontal" or "honeycomb" or "square" or "radial";
    private static ProfileData Profile(ProfilesFile data, string id) =>
        data.Profiles!.FirstOrDefault(p => p.Id == id) ?? throw new InvalidOperationException(Stale);
    private static ProfileData Active(ProfilesFile data) => Profile(data, data.ActiveProfileId!);

    private static void Prepare(ProfilesFile data)
    {
        if (data.Revision < 0) throw BadProfiles();
        if (data.Version == 1)
        {
            if (data.Groups == null || data.Profiles != null || data.ActiveProfileId != null) throw BadProfiles();
            ValidateGroups(data.Groups, false);
            for (int i = 0; i < data.Groups.Count; i++)
            {
                if (data.Groups[i].Slot != null) throw BadProfiles(); // no published v1 writer knew physical slots
                data.Groups[i].Slot = i;
            }
            data.Profiles = [NewProfile(DefaultProfileId, "기본", data.Groups)];
            data.ActiveProfileId = DefaultProfileId;
            data.Groups = null;
            // Keep Version 1 in the detached read result. Only a confirmed edit promotes the on-disk file.
            return;
        }
        ValidateProfiles(data);
        foreach (var p in data.Profiles!) SortGroups(p.Groups);
    }

    private static void ValidateProfiles(ProfilesFile data)
    {
        if (data.Version != 2 || data.Revision < 0 || data.Groups != null || data.Profiles is not { Count: > 0 and <= MaxProfiles })
            throw BadProfiles();
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var apps = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in data.Profiles)
        {
            if (p == null || p.Id != DefaultProfileId && !Guid.TryParseExact(p.Id, "N", out _) || !ids.Add(p.Id) ||
                !GeuttunDeckTargets.ValidLabel(p.Name) || !names.Add(p.Name.Trim()) ||
                !KnownLayout(p.Layout) || p.ButtonCount is < MinButtonCount or > MaxButtonCount ||
                p.Mascot != null && (p.Id == DefaultProfileId || !KnownMascot(p.Mascot))) throw BadProfiles();
            ValidateGroups(p.Groups, true);
            if (p.LinkedApps != null && (p.LinkedApps.Count > GeuttunDeckStore.MaxProfileApps ||
                p.LinkedApps.Any(app => app == null || GeuttunDeckStore.AppName(app) != app || !apps.Add(app)))) throw BadProfiles();
        }
        if (!data.Profiles.Any(p => p.Id == data.ActiveProfileId)) throw BadProfiles();
        if (data.ManualProfileId != null && !data.Profiles.Any(p => p.Id == data.ManualProfileId)) data.ManualProfileId = null;
    }

    private LauncherState ProfilesAccess(long? revision = null, Func<ProfilesFile,bool>? edit = null,
        string? readProfile = null, Action<LauncherGroupChoice>? collect = null, bool switchingProfile = false, bool forceBackup = false,
        Action<ProfilesFile>? inspect = null, EditProof? expected = null, Action? verifyDeck = null, bool destructive = false)
    {
        var info = new FileInfo(FilePath);
        if (info.Exists && info.Length > MaxFileBytes) throw new InvalidDataException("빠른 실행 파일이 너무 큽니다.");
        bool changed = false;
        Action? protect = null;
        WindowsLaunchTarget.FileIdentity? source = null;
        void Apply(ProfilesFile data)
        {
            if (revision != data.Revision) throw new InvalidOperationException(Stale);
            if (expected != null && expected != Proof(data, source)) throw new HistoryConflict();
            if (recording is { } request && ReferenceEquals(this, request.Owner)) request.Capture(data);
            int previous = data.Version;
            var before = Active(data);
            var priorCount = before.Groups.Sum(g=>g.Items.Count);
            var layout = (before.Id, before.Layout, before.ButtonCount);
            var protectedGroups = LockedButtons(data);
            if (!(changed = edit!(data))) return;
            CheckLockedButtons(protectedGroups,data);
            if (data.Revision == long.MaxValue) throw new InvalidDataException("빠른 실행의 저장 버전을 갱신할 수 없습니다.");
            data.Version = 2;
            data.Revision++;
            ValidateProfiles(data);
            var after = Active(data);
            bool sameProfile = layout.Id == after.Id;
            bool force = forceBackup || !sameProfile || priorCount - after.Groups.Sum(g=>g.Items.Count) > 1;
            bool layoutChanged = sameProfile && (layout.Layout != after.Layout || layout.ButtonCount != after.ButtonCount);
            protect = () =>
            {
                verifyDeck?.Invoke();
                snapshots.ProtectUpgrade(previous, data.Version, input => ReadBackupFile(input).Version);
                // Moving between profiles changes no buttons, so it needs no copy.
                if (!switchingProfile) snapshots.BeforeWrite(whileEditing: true, force, layoutChanged, destructive);
                verifyDeck?.Invoke();
            };
        }
        try
        {
            // A restored backup can have the same revision as the visible profile.
            // Associate this result with the exact file that supplied its rows.
            EditProof? written = null;
            var saved = file.ReadOrUpdate(() => new() { Version = 2, ActiveProfileId = DefaultProfileId,
                    Profiles = [NewProfile(DefaultProfileId, "기본")] },
                edit == null ? null : Apply, inspect: Prepare, shouldWrite: () => changed,
                afterWrite: data => written = Proof(data, WindowsLaunchTarget.ReadFileIdentity(FilePath)),
                observeSource: stream => source = WindowsLaunchTarget.ReadFileIdentity(stream.SafeFileHandle),
                beforeReplace: () => protect?.Invoke());
            if (changed) GroupsChanged?.Invoke(FilePath);
            inspect?.Invoke(saved);
            if (collect != null)
                foreach (var profile in saved.Profiles!)
                    foreach (var group in profile.Groups.Where(g => g.Items.Count != 0))
                        collect(new(profile.Id + "/" + group.Id, profile.Name, group.Name, group.Items.Count,
                            group.Items.Select(item => item.Title).ToArray(),group.Workspace?.Icon,
                            group.Items[0].ValidImage?.Text,group.Items[0].Icon));
            var active = readProfile == null ? Active(saved) : Profile(saved,readProfile);
            return new(saved.Version, saved.Revision, active.Groups)
            {
                SourcePath = FilePath, SourceProof = written ?? Proof(saved, source), ActiveProfileId = active.Id,
                Profiles = saved.Profiles!.Select(p => new LauncherProfile(p.Id, p.Name)
                    { Layout = p.Layout, Mascot = p.Mascot, GroupCount = p.Groups.Count, Apps = p.LinkedApps?.ToArray() ?? [],
                      PreviewItem = p.Groups.Find(g=>g.Items.Count!=0)?.Items[0] }).ToArray(),
                AppSwitchPaused = saved.AppSwitchPaused, ManualProfileId = saved.ManualProfileId,
                Layout = active.Layout, ButtonCount = active.ButtonCount, ProfileMascot = active.Mascot
            };
        }
        catch (JsonException e) { throw new InvalidDataException("빠른 실행 파일의 형식을 읽을 수 없습니다.", e); }
    }

    private static string ProfileName(string value) => GeuttunDeckTargets.ValidLabel(value) ? value.Trim() :
        throw new ArgumentException($"프로필 이름은 1~{GeuttunDeckTargets.LabelLimit}자로 입력해 주세요.");

    private static void UniqueName(ProfilesFile data, string name, string? except = null)
    {
        if (data.Profiles!.Any(p => p.Id != except && string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("같은 이름의 프로필이 있습니다. 다른 이름을 입력해 주세요.");
    }

    internal LauncherState AddProfile(long revision, string name) => ProfilesAccess(revision, data =>
    {
        var title = ProfileName(name);
        UniqueName(data, title);
        if (data.Profiles!.Count >= MaxProfiles) throw new ArgumentException($"프로필은 {MaxProfiles}개까지 만들 수 있습니다.");
        var profile = NewProfile(Guid.NewGuid().ToString("N"), title);
        data.Profiles.Add(profile); data.ActiveProfileId = profile.Id; data.ManualProfileId = null;
        return true;
    });

    internal LauncherState RenameProfile(long revision, string id, string name) => ProfilesAccess(revision, data =>
    {
        var p = Profile(data, id);
        var title = ProfileName(name);
        UniqueName(data, title, id);
        if (p.Name == title) return false;
        p.Name = title;
        return true;
    });

    internal LauncherState CopyProfile(long revision, string id, string name, string effectiveMascot) =>
        ProfilesAccess(revision, data => InsertCopy(data, Profile(data, id), name, effectiveMascot, id));

    private static bool InsertCopy(ProfilesFile data, ProfileData source, string name, string effectiveMascot, string? after)
    {
        var title = ProfileName(name);
        UniqueName(data, title);
        var profiles = data.Profiles!;
        if (profiles.Count >= MaxProfiles) throw new ArgumentException($"프로필은 {MaxProfiles}개까지 만들 수 있습니다.");
        // Preserve extensions and sparse slots, but never steal a foreground app binding.
        var copy = NewProfile(Guid.NewGuid().ToString("N"), title, source.Groups.Select(group =>
            group with { Id = Guid.NewGuid().ToString("N"), Items = [.. group.Items] }).ToList());
        copy.Layout = source.Layout;
        copy.ButtonCount = source.ButtonCount;
        copy.Mascot = source.Mascot ?? effectiveMascot;
        copy.Extra = source.Extra;
        profiles.Insert(after == null ? profiles.Count : profiles.IndexOf(Profile(data, after)) + 1, copy);
        data.ActiveProfileId = copy.Id;
        data.ManualProfileId = null;
        return true;
    }

    internal LauncherState MoveProfile(long revision, string id, int delta) => ProfilesAccess(revision, data =>
    {
        var profile = Profile(data, id);
        var profiles = data.Profiles!;
        int from = profiles.IndexOf(profile);
        if (delta == 0 || delta < -from || delta >= profiles.Count - from) return false;
        // Dragging across several chips is a single revision, just like a one-step arrow.
        profiles.RemoveAt(from);
        profiles.Insert(from + delta, profile);
        return true;
    });

    internal LauncherState LinkProfileApp(long revision, string id, string path, bool link) => ProfilesAccess(revision, data =>
    {
        string app = GeuttunDeckStore.AppName(path) ?? throw new ArgumentException("실행 파일(.exe)을 선택해 주세요.");
        var profile = Profile(data, id);
        if (!link)
        {
            if (profile.LinkedApps?.Remove(app) != true) return false;
            if (profile.LinkedApps.Count == 0) profile.LinkedApps = null;
        }
        else
        {
            var other = data.Profiles!.FirstOrDefault(p => p.LinkedApps?.Contains(app) == true);
            if (other == profile) return false;
            if (other != null) throw new ArgumentException($"‘{other.Name}’에 이미 연결된 앱입니다. 먼저 연결을 해제하세요.");
            profile.LinkedApps ??= [];
            if (profile.LinkedApps.Count >= GeuttunDeckStore.MaxProfileApps)
                throw new ArgumentException($"프로필당 앱은 {GeuttunDeckStore.MaxProfileApps}개까지 연결할 수 있습니다.");
            profile.LinkedApps.Add(app);
        }
        data.ManualProfileId = null;
        return true;
    });

    internal LauncherState PauseAppSwitch(long revision, bool pause) => ProfilesAccess(revision, data =>
    {
        if (data.AppSwitchPaused == pause) return false;
        data.AppSwitchPaused = pause;
        data.ManualProfileId = null;
        return true;
    });

    internal LauncherState SelectProfile(long revision, string id, bool automatic = false, EditProof? expected = null) =>
        ProfilesAccess(revision, data =>
    {
        var p = Profile(data, id);
        if (data.ActiveProfileId == p.Id && (automatic || data.ManualProfileId == null)) return false;
        data.ManualProfileId = automatic && p.Id != data.ManualProfileId ? data.ManualProfileId ?? data.ActiveProfileId : null;
        data.ActiveProfileId = p.Id;
        return true;
    }, switchingProfile: true, expected: expected);

    // Never hold the deck and launcher mutexes together. Check links before
    // entering the launcher transaction and check the deck stamp again at commit.
    private Action ProtectDeckLinks(IReadOnlySet<string>? targets = null, string? removingProfile = null)
    {
        var stamp = WindowsLaunchTarget.ReadFileIdentity(LinkedDeck.FilePath);
        if (LinkedDeck.LauncherLinkNotice(targets, removingProfile: removingProfile) is { } notice)
            throw new InvalidOperationException(notice);
        return () => VerifyDeckStamp(stamp);
    }

    private void VerifyDeckStamp(WindowsLaunchTarget.FileIdentity? stamp)
    {
        if (stamp != WindowsLaunchTarget.ReadFileIdentity(LinkedDeck.FilePath))
            throw new InvalidOperationException("그뚠뎃 연결이 바뀌었어요. 확인한 뒤 다시 시도해 주세요.");
    }

    internal LauncherState RemoveProfile(long revision, string id) => ProfilesAccess(revision, data =>
    {
        var profiles = data.Profiles!;
        var target = Profile(data, id);
        if (profiles.Count < 2) throw new InvalidOperationException("마지막 프로필은 삭제할 수 없습니다.");
        var at = profiles.IndexOf(target);
        profiles.RemoveAt(at);
        if (data.ActiveProfileId == id)
        {
            data.ActiveProfileId = profiles[Math.Min(at, profiles.Count - 1)].Id;
            data.ManualProfileId = null;
        }
        if (data.ManualProfileId == id) data.ManualProfileId = null;
        return true;
    }, verifyDeck: ProtectDeckLinks(removingProfile: id), destructive: true);

    internal LauncherState SetProfileMascot(long revision, string mascot) => ProfilesAccess(revision, data =>
    {
        if (!KnownMascot(mascot)) throw new ArgumentException("지원되는 그뚠 캐릭터를 선택해 주세요.");
        var p = Active(data);
        // The original profile owns the account's established appearance preference. Do not create
        // a competing override in groups.json or change appearance.json as a side effect here.
        if (p.Id == DefaultProfileId) throw new InvalidOperationException("기본 프로필의 캐릭터는 런처 모양 설정에서 변경해 주세요.");
        if (p.Mascot == mascot) return false;
        p.Mascot = mascot;
        return true;
    });

    internal LauncherState SetLayout(long revision, string layout) => ProfilesAccess(revision, data =>
    {
        if (!KnownLayout(layout)) throw new ArgumentException("지원되는 런처 배치를 선택해 주세요.");
        var p = Active(data);
        if (p.Layout == layout) return false;
        p.Layout = layout;
        return true;
    });

    internal LauncherState SetButtonCount(long revision, int count) => ProfilesAccess(revision, data =>
    {
        if (count is < MinButtonCount or > MaxButtonCount) throw new ArgumentOutOfRangeException(nameof(count), "표시 버튼은 1~12개로 설정해 주세요.");
        var p = Active(data);
        if (p.ButtonCount == count) return false;
        p.ButtonCount = count;
        return true;
    });

    internal static int SlotOf(LauncherState state, string groupId)
    {
        var at = state.Groups.FindIndex(g => g.Id == groupId);
        return at >= 0 ? state.Groups[at].Slot ?? at : -1;
    }

    private static void VerifySlot(int slot)
    {
        if ((uint)slot >= MaxGroups) throw new ArgumentOutOfRangeException(nameof(slot), "사용할 수 있는 버튼 위치를 선택해 주세요.");
    }

    private static void RequireEmpty(List<LauncherGroup> groups, int slot)
    {
        if (groups.Any(g => g.Slot == slot)) throw new InvalidOperationException("이 버튼에는 이미 바로가기가 있습니다.");
    }

    internal LauncherState MoveTo(long revision, string id, int emptySlot) => Access(revision, groups =>
    {
        VerifySlot(emptySlot);
        var group = Find(groups, id);
        if (group.Slot == emptySlot) return false;
        RequireEmpty(groups, emptySlot);
        group.Slot = emptySlot;
        SortGroups(groups);
        return true;
    });

    private static void SortGroups(List<LauncherGroup> groups) => groups.Sort((a,b) => a.Slot!.Value.CompareTo(b.Slot!.Value));

    private static int[] FreeInOrder(List<LauncherGroup> groups, int count)
    {
        var taken = groups.Select(g => g.Slot!.Value).ToHashSet();
        var free = Enumerable.Range(0, MaxGroups).Where(slot => !taken.Contains(slot)).ToArray();
        var tail = free.Where(slot => groups.Count == 0 || slot > groups[^1].Slot!.Value).ToArray();
        return (tail.Length >= count ? tail : free).Take(count).ToArray();
    }

    private static void PlaceBeside(List<LauncherGroup> groups, LauncherGroup anchor, LauncherGroup item, bool after)
    {
        // Insert between neighbours. Reuse a local hole first. If adjacent slots are full, move the
        // shortest contiguous run into a free slot, preserving each unaffected physical position.
        var at = groups.IndexOf(anchor) + (after ? 1 : 0);
        var lo = at > 0 ? groups[at - 1].Slot!.Value : -1;
        var hi = at < groups.Count ? groups[at].Slot!.Value : MaxGroups;
        if (hi - lo > 1) item.Slot = after ? lo + 1 : hi - 1;
        else
        {
            var occupied = groups.Select(g => g.Slot!.Value).ToHashSet();
            int left = lo, right = hi;
            while (left >= 0 && occupied.Contains(left)) left--;
            while (right < MaxGroups && occupied.Contains(right)) right++;
            if (right < MaxGroups && (left < 0 || right - hi <= lo - left))
            {
                foreach (var g in groups.Where(g => g.Slot >= hi && g.Slot < right)) g.Slot++;
                item.Slot = hi;
            }
            else if (left >= 0)
            {
                foreach (var g in groups.Where(g => g.Slot > left && g.Slot <= lo)) g.Slot--;
                item.Slot = lo;
            }
            else throw new InvalidOperationException("더 넣을 수 있는 버튼이 없습니다.");
        }
        groups.Insert(at, item);
    }
}
