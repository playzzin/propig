namespace ProPig.Habits;

internal sealed partial class GeuttunDeckStore
{
    // All payloads stay in this store's session. The clipboard receives only a random reference.
    internal sealed record ProfileBundle(GeuttunDeckProfile[] Profiles, string Active, string? ReturnTo, bool LegacySingle)
    {
        internal void Restore(GeuttunDeckState state)
        {
            PrepareProfiles(state);
            var active = Profiles.Single(p => p.Id == Active);
            state.ActiveProfileId = Active;
            state.AutoProfileReturnId = ReturnTo;
            state.Pages = CopyPayload(active.Pages!);
            state.ActivePageId = active.ActivePageId!;
            if (LegacySingle && !state.AutoProfilesLocked && state.AutoProfilesPaused == null)
            {
                state.Version = 1;
                state.ActiveProfileId = null;
                state.Profiles = null;
                return;
            }
            state.Profiles = Profiles.Select(p => p.Id == Active ? p with { Pages = null, ActivePageId = null }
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
        Action<GeuttunDeckState> edit)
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
            edit(state);
            after = CaptureBundle(state, reserved);
        }, afterWrite: state =>
        {
            // Keep at most one whole-deck transaction. Regular key edits can follow on top of it.
            history.Clear();
            history.Record(ActiveProfile(state), new(label, layout!,
                GeuttunDeckHistory.Layout.Capture(state, null, reserved), false, null, before, after));
        }, forceSnapshot: true, notifyRouting: true, historyKeys: reserved);
    }

    internal GeuttunDeckState PasteProfiles(ProfileBundle source, GeuttunDeckHistory.FileRevision? expected) =>
        EditProfiles(expected, $"프로필 {source.Profiles.Length}개 붙여넣기", state =>
        {
            if (state.Profiles!.Count + source.Profiles.Length > MaxProfiles)
                throw new InvalidOperationException($"프로필은 최대 {MaxProfiles}개예요. 붙여넣을 자리가 부족합니다.");
            var names = state.Profiles.Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var ids = source.Profiles.ToDictionary(p => p.Id, _ => NewId());
            var first = state.Profiles.Count;
            foreach (var profile in source.Profiles)
            {
                string name;
                int i = 1;
                do
                {
                    var suffix = i == 1 ? " 복사" : $" 복사 {i}";
                    var length = Math.Min(profile.Name.Length, ProfileNameLimit - suffix.Length);
                    if (char.IsHighSurrogate(profile.Name[length - 1])) length--;
                    name = profile.Name[..length].TrimEnd() + suffix;
                    i++;
                } while (!names.Add(name));
                var (pages, selected) = CopyPages(profile.Pages!, profile.ActivePageId!, verifyArtwork: false);
                foreach (var page in pages)
                foreach (var (slot,key) in page.Keys.ToArray())
                    if (key.Action == GeuttunDeckActions.Profile && ids.TryGetValue(key.Target, out var target))
                        page.Keys[slot] = key with { Target = target };
                // A process can switch to one profile only. Preserve the original exclusive app assignment.
                state.Profiles.Add(profile with { Id = ids[profile.Id], Name = name, Pages = pages,
                    ActivePageId = selected, Apps = null });
            }
            Activate(state, first);
        });

    internal GeuttunDeckState OrganizeProfiles(IReadOnlySet<string> ids, string? destination,
        GeuttunDeckHistory.FileRevision? expected) =>
        EditProfiles(expected, $"프로필 {ids.Count}개 " + (destination == null ? "삭제" : "페이지 이동"), state =>
        {
            var profiles = state.Profiles!;
            if (ids.Count == 0 || profiles.Count(p => ids.Contains(p.Id)) != ids.Count)
                throw new InvalidOperationException(MissingProfile);
            if (ids.Count == profiles.Count)
                throw new InvalidOperationException("프로필을 하나 이상 남겨 주세요.");
            if (destination == null)
            {
                if (ids.Contains(ActiveProfile(state))) Activate(state, profiles.FindIndex(p => !ids.Contains(p.Id)));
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
        });

    internal GeuttunDeckState MoveKeys(string profile, string from, string to, IReadOnlyDictionary<int,GeuttunDeckKey> expected)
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
            var free = new Queue<int>(Enumerable.Range(0, GeuttunDeckGrid.For(state).Capacity)
                .Where(i => !target.Keys.ContainsKey(i) && !reserved.Any(r => r.Keys == target.Keys && r.Slot == i)));
            if (free.Count < expected.Count)
                throw new InvalidOperationException($"‘{target.Name}’ 빈칸 {free.Count}개 · {expected.Count}개가 필요해요. 이동하지 않았습니다.");
            foreach (var (slot,key) in expected.OrderBy(pair => pair.Key))
            {
                int next = free.Dequeue();
                var found = reserved.FindIndex(r => r.Keys == source.Keys && r.Slot == slot);
                if (found >= 0) reserved[found] = reserved[found] with { Keys = target.Keys, Slot = next };
                source.Keys.Remove(slot);
                target.Keys.Add(next, key);
            }
            state.ActivePageId = target.Id;
            return $"키 {expected.Count}개 페이지 이동";
        }, protectedSlots: reserved);
    }
}
