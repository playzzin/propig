namespace ProPig.Habits;

internal sealed partial class GeuttunDeckStore
{
    // All payloads stay in this store's session. The clipboard receives only a random reference.
    internal sealed record ProfileBundle(GeuttunDeckProfile[] Profiles, string Active, string? ReturnTo, bool LegacySingle)
    {
        internal void Restore(GeuttunDeckState state, ProfileBundle expected)
        {
            PrepareProfiles(state);
            // Names and automatic switching are saved independently of key history. A later
            // assignment must survive undo, or block undo if its owner would disappear.
            var current = state.Profiles!.ToDictionary(p => p.Id);
            if (state.ActiveProfileId != expected.Active || current.Count != expected.Profiles.Length ||
                expected.Profiles.Any(p => !current.ContainsKey(p.Id)))
                throw new InvalidOperationException(MissingProfile);
            foreach (var previous in expected.Profiles)
            {
                if (Profiles.Any(p => p.Id == previous.Id)) continue;
                var live = current[previous.Id];
                if (live.Name != previous.Name || live.LauncherProfileId != previous.LauncherProfileId ||
                    !(live.Apps ?? []).SequenceEqual(previous.Apps ?? []))
                    throw new InvalidOperationException($"‘{live.Name}’의 이름이나 연결이 바뀌어 프로필을 보존했어요. 삭제하려면 프로필 정리를 사용하세요.");
            }
            var restored = Profiles.Select(p => current.TryGetValue(p.Id, out var live)
                ? p with { Name = live.Name, Apps = live.Apps, LauncherProfileId = live.LauncherProfileId }
                : p).ToArray();
            var active = restored.Single(p => p.Id == Active);
            state.ActiveProfileId = Active;
            state.AutoProfileReturnId = ReturnTo;
            state.Pages = CopyPayload(active.Pages!);
            state.ActivePageId = active.ActivePageId!;
            if (LegacySingle && !state.AutoProfilesLocked && state.AutoProfilesPaused == null &&
                active is { Name: DefaultProfileName, Apps: null, LauncherProfileId: null })
            {
                state.Version = 1;
                state.ActiveProfileId = null;
                state.Profiles = null;
                return;
            }
            state.Profiles = restored.Select(p => p.Id == Active ? p with { Pages = null, ActivePageId = null }
                : p with { Pages = CopyPayload(p.Pages!) }).ToList();
        }

        private static List<GeuttunDeckPage> CopyPayload(List<GeuttunDeckPage> pages) =>
            pages.Select(page => page with { Keys = new(page.Keys) }).ToList();
    }

    private ProfileBundle CaptureBundle(GeuttunDeckState state, List<ReservedDeckKey> reserved,
        IReadOnlySet<string>? only = null)
    {
        var all = state.Profiles ?? [new(OriginalProfile, DefaultProfileName)];
        var copies = all.Where(p => only == null || only.Contains(p.Id)).Select(p =>
        {
            var pages = (p.Pages ?? state.Pages).Select(page =>
            {
                var keys = new Dictionary<int, GeuttunDeckKey>(page.Keys);
                foreach (var hidden in reserved)
                    if (ReferenceEquals(hidden.Keys, page.Keys) && hidden.Unchanged) keys[hidden.Slot] = hidden.Original;
                return page with { Keys = keys };
            }).ToList();
            return p with { Pages = pages, ActivePageId = p.ActivePageId ?? state.ActivePageId };
        }).ToArray();
        if (copies.Length == 0 || only != null && copies.Length != only.Count) throw new InvalidOperationException(MissingProfile);
        return new(copies, ActiveProfile(state), state.AutoProfileReturnId, state.Version == 1);
    }

    internal ProfileBundle CopyProfiles(IReadOnlySet<string> ids)
    {
        List<ReservedDeckKey> reserved = [];
        var state = Load(historyKeys: reserved);
        return CaptureBundle(state, reserved, ids);
    }

    internal GeuttunDeckHistory.FileRevision? ProfileRevision => ReadHistoryRevision();

    private GeuttunDeckState EditProfiles(GeuttunDeckHistory.FileRevision? expected, string label,
        Action<GeuttunDeckState, ProfileBundle> edit, bool destructive = false)
    {
        List<ReservedDeckKey> reserved = [];
        ProfileBundle? before = null, after = null;
        GeuttunDeckHistory.Layout? layout = null;
        return displayed = Load(state =>
        {
            if (ReadHistoryRevision() != expected) throw new InvalidOperationException(MissingProfile);
            before = CaptureBundle(state, reserved);
            layout = GeuttunDeckHistory.Layout.Capture(state, null, reserved);
            PrepareProfiles(state);
            edit(state, before);
            after = CaptureBundle(state, reserved);
        }, afterWrite: state =>
        {
            // Keep at most one whole-deck transaction. Regular key edits can follow on top of it.
            history.Clear();
            history.Record(ActiveProfile(state), new(label, layout!,
                GeuttunDeckHistory.Layout.Capture(state, null, reserved), false, null, before, after));
        }, forceSnapshot: true, notifyRouting: true, historyKeys: reserved, destructive: destructive);
    }

    internal GeuttunDeckState PasteProfiles(ProfileBundle source, GeuttunDeckHistory.FileRevision? expected) =>
        EditProfiles(expected, $"프로필 {source.Profiles.Length}개 붙여넣기",
            (state, _) => InsertCopies(state, source.Profiles));

    internal GeuttunDeckState DuplicateProfile(string id, string name) =>
        EditProfiles(ProfileRevision, "프로필 복제", (state, before) =>
        {
            var item = before.Profiles.SingleOrDefault(p => p.Id == id) ?? throw new InvalidOperationException(MissingProfile);
            InsertCopies(state, [item], ProfileName(name));
        });

    private void InsertCopies(GeuttunDeckState state, GeuttunDeckProfile[] source, string? customName = null)
    {
        if (state.Profiles!.Count + source.Length > MaxProfiles)
            throw new InvalidOperationException($"프로필은 최대 {MaxProfiles}개예요. 붙여넣을 자리가 부족합니다.");
        var names = state.Profiles.Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var ids = source.ToDictionary(p => p.Id, _ => NewId());
        var first = state.Profiles.Count;
        foreach (var profile in source)
        {
            var name = customName;
            if (name == null)
            {
                int i = 1;
                do
                {
                    var suffix = i == 1 ? " 복사" : $" 복사 {i}";
                    var length = Math.Min(profile.Name.Length, ProfileNameLimit - suffix.Length);
                    if (char.IsHighSurrogate(profile.Name[length - 1])) length--;
                    name = profile.Name[..length].TrimEnd() + suffix;
                    i++;
                } while (!names.Add(name));
            }
            var (pages, selected) = CopyPages(profile.Pages!, profile.ActivePageId!, verifyArtwork: false);
            foreach (var page in pages)
            foreach (var (slot, key) in page.Keys.ToArray())
                if (key.Action == GeuttunDeckActions.Profile && ids.TryGetValue(key.Target, out var target))
                    page.Keys[slot] = key with { Target = target };
            // A process can switch to one profile only. Preserve the original exclusive app assignment.
            state.Profiles.Add(profile with { Id = ids[profile.Id], Name = name, Pages = pages,
                ActivePageId = selected, Apps = null });
        }
        Activate(state, first);
    }

    internal GeuttunDeckState OrganizeProfiles(IReadOnlySet<string> ids, string? destination,
        GeuttunDeckHistory.FileRevision? expected) =>
        EditProfiles(expected, $"프로필 {ids.Count}개 " + (destination == null ? "삭제" : "페이지 이동"), (state, _) =>
        {
            var profiles = state.Profiles!;
            if (ids.Count == 0 || profiles.Count(p => ids.Contains(p.Id)) != ids.Count)
                throw new InvalidOperationException(MissingProfile);
            if (ids.Count == profiles.Count)
                throw new InvalidOperationException("프로필을 하나 이상 남겨 주세요.");
            if (destination == null)
            {
                if (ids.Contains(ActiveProfile(state)))
                {
                    int index = ProfileIndex(state, ActiveProfile(state));
                    int next = profiles.FindIndex(index + 1, p => !ids.Contains(p.Id));
                    Activate(state, next >= 0 ? next : profiles.FindLastIndex(p => !ids.Contains(p.Id)));
                }
                if (state.AutoProfileReturnId is { } old && ids.Contains(old)) state.AutoProfileReturnId = null;
                profiles.RemoveAll(p => ids.Contains(p.Id));
                return;
            }
            if (ids.Contains(destination)) throw new InvalidOperationException("선택하지 않은 프로필을 목적지로 골라 주세요.");
            Activate(state, ProfileIndex(state, destination));
            var moved = profiles.Where(p => ids.Contains(p.Id)).SelectMany(p => p.Pages!).ToArray();
            if (VisiblePages(state).Count + moved.Count(p => !p.IsGroup) > MaxPages)
                throw new InvalidOperationException($"옮긴 뒤 페이지가 {MaxPages}개를 넘습니다. 원래 배치를 유지했어요.");
            if (moved.Any(p => p.Keys.Keys.Any(slot => slot >= GeuttunDeckGrid.For(state).Capacity)))
                throw new InvalidOperationException("숨겨지는 키가 있어요. 목적지의 배열을 먼저 늘려 주세요.");
            foreach (var profile in profiles.Where(p => ids.Contains(p.Id)).ToArray())
            {
                var home = new GeuttunDeckPage(NewId(), "홈", new());
                profiles[profiles.IndexOf(profile)] = profile with { Pages = [home], ActivePageId = home.Id };
            }
            state.Pages.AddRange(moved);
            state.ActivePageId = moved.First(p => !p.IsGroup).Id;
        }, destructive: destination == null);

    internal sealed record MoveTarget(string Id, string Name, int[] Slots);

    // Older bindings can look like blank slots. Preview and commit must exclude the same ones.
    private static int[] Vacancies(GeuttunDeckState state, GeuttunDeckPage page, List<ReservedDeckKey> reserved) =>
        Enumerable.Range(0, GeuttunDeckGrid.For(state).Capacity)
            .Where(i => !page.Keys.ContainsKey(i) && !reserved.Any(r => r.Keys == page.Keys && r.Slot == i)).ToArray();

    internal MoveTarget[] MoveTargets(string profile, string from)
    {
        List<ReservedDeckKey> reserved = [];
        var state = Load(historyKeys: reserved);
        if (ActiveProfile(state) != profile || state.ActivePageId != from) throw new InvalidOperationException(Changed);
        return VisiblePages(state).Where(p => p.Id != from)
            .Select(p => new MoveTarget(p.Id, p.Name, Vacancies(state, p, reserved))).ToArray();
    }

    // Cut only publishes a ticket. Validate both ends against the same saved layout on paste,
    // including a hidden legacy binding which may look like a vacancy in the grid.
    internal GeuttunDeckState PlaceKeyInVacancy(string profile, string from, int slot, GeuttunDeckKey expected,
        string to, int destination, bool copy = false, bool switchPage = false)
    {
        List<ReservedDeckKey> reserved = [];
        return EditLayout(state =>
        {
            if (state.ActivePageId != (switchPage ? from : to) || !SourceKeyMatches(state, profile, from, slot, expected))
                throw new InvalidOperationException(Changed);
            var source = Page(state, from);
            var target = Page(state, to);
            if (switchPage)
            {
                if (target.IsGroup || from == to) throw new InvalidOperationException(Changed);
                state.ActivePageId = to;
            }
            CheckWritableSlot(source, slot);
            CheckWritableSlot(target, destination);
            if (target.IsGroup && expected.Action == "group")
                throw new InvalidOperationException("키 폴더 안에는 또 다른 키 폴더를 넣을 수 없어요.");
            if (!Vacancies(state, target, reserved).Contains(destination))
                throw new InvalidOperationException("다른 빈칸을 선택해 주세요. 원래 키는 그대로 있어요.");
            if (copy)
            {
                if (expected.Action == "group") throw new InvalidOperationException("키 폴더는 Ctrl+C와 Ctrl+V로 복사해 주세요.");
                WriteSlot(state, target.Keys, destination, null, expected, restoring: true);
                return "키 복사";
            }
            RelocateKey(source, slot, target, destination, reserved);
            return "키 이동";
        }, protectedSlots: reserved);
    }

    internal (GeuttunDeckState State, int Slot) ArrangeRunKeys(string profile, string pageId, int from, int to, bool? insertAfter,
        IReadOnlyDictionary<int, GeuttunDeckKey> expected)
    {
        List<ReservedDeckKey> reserved = [];
        int destination = from;
        var layout = EditLayout(state =>
        {
            if (state.ActivePageId != pageId || ActiveProfile(state) != profile) throw new InvalidOperationException(Changed);
            var page = Page(state, pageId);
            CheckSlot(state, from);
            CheckSlot(state, to);
            CheckWritableSlot(page, from);
            CheckWritableSlot(page, to);
            if (from == to || !expected.ContainsKey(from) || !expected.ContainsKey(to))
                throw new InvalidOperationException(Changed);

            // Rotate only the occupied positions. A visible gap, a hidden older key and any
            // hardware slots outside the interval must stay exactly where they were.
            var positions = new List<int>();
            for (int i = Math.Min(from, to); i <= Math.Max(from, to); i++)
            {
                if (insertAfter == null && i != from && i != to) continue; // Center swap touches just two keys.
                if (page.Keys.GetValueOrDefault(i) != expected.GetValueOrDefault(i)) throw new InvalidOperationException(Changed);
                if (page.Keys.ContainsKey(i)) positions.Add(i);
            }
            var order = new List<int>(positions);
            if (insertAfter is bool after)
            {
                order.Remove(from);
                order.Insert(order.IndexOf(to) + (after ? 1 : 0), from);
            }
            else order.Reverse();
            var destinations = order.Zip(positions).ToDictionary(pair => pair.First, pair => pair.Second);
            destination = destinations[from];
            foreach (var (old, next) in destinations) page.Keys[next] = expected[old];
            for (int i = 0; i < reserved.Count; i++)
                if (reserved[i].Keys == page.Keys && destinations.TryGetValue(reserved[i].Slot, out var next))
                    reserved[i] = reserved[i] with { Slot = next };
            return insertAfter.HasValue ? "키 순서 변경" : "키 자리 바꾸기";
        }, protectedSlots: reserved);
        return (layout, destination);
    }

    internal GeuttunDeckState AppendKeyToFolder(string profile, string pageId, int from, GeuttunDeckKey source,
        int to, GeuttunDeckKey folder)
    {
        List<ReservedDeckKey> reserved = [];
        return EditLayout(state =>
        {
            if (state.ActivePageId != pageId || source.Action == "group" || folder.Action != "group" ||
                !SourceKeyMatches(state, profile, pageId, from, source) || !SourceKeyMatches(state, profile, pageId, to, folder))
                throw new InvalidOperationException(Changed);
            var group = Page(state, folder.Target);
            var next = Vacancies(state, group, reserved).FirstOrDefault(index => index != GroupBackSlot, -1);
            if (next < 0) throw new InvalidOperationException("키 폴더가 가득 찼어요. 원래 키는 그대로 있어요.");
            RelocateKey(Page(state, pageId), from, group, next, reserved);
            return "키 폴더에 추가";
        }, protectedSlots: reserved);
    }

    private static void RelocateKey(GeuttunDeckPage source, int slot, GeuttunDeckPage target, int next, List<ReservedDeckKey> reserved)
    {
        var found = reserved.FindIndex(r => r.Keys == source.Keys && r.Slot == slot);
        if (found >= 0) reserved[found] = reserved[found] with { Keys = target.Keys, Slot = next };
        target.Keys.Add(next, source.Keys[slot]);
        source.Keys.Remove(slot);
    }

    internal GeuttunDeckState MoveKeys(string profile, string from, string to, IReadOnlyDictionary<int, GeuttunDeckKey> expected,
        MoveTarget? preview = null)
    {
        List<ReservedDeckKey> reserved = [];
        return EditLayout(state =>
        {
            if (ActiveProfile(state) != profile || state.ActivePageId != from || from == to || expected.Count == 0)
                throw new InvalidOperationException(Changed);
            var source = Page(state, from);
            var target = Page(state, to);
            if (target.IsGroup || expected.Any(pair => source.Keys.GetValueOrDefault(pair.Key) != pair.Value))
                throw new InvalidOperationException(Changed);
            var free = Vacancies(state, target, reserved);
            if (preview != null && (preview.Id != to || preview.Name != target.Name || !free.SequenceEqual(preview.Slots)))
                throw new InvalidOperationException("이동할 페이지가 바뀌었어요. 빈칸을 다시 확인해 주세요.");
            if (free.Length < expected.Count)
                throw new InvalidOperationException($"‘{target.Name}’ 빈칸 {free.Length}개 · {expected.Count}개가 필요해요. 이동하지 않았습니다.");
            int index = 0;
            foreach (var slot in expected.Keys.Order())
                RelocateKey(source, slot, target, free[index++], reserved);
            state.ActivePageId = target.Id;
            return $"키 {expected.Count}개 페이지 이동";
        }, protectedSlots: reserved);
    }
}
