namespace ProPig.Habits;

internal sealed partial class QuickLauncherStore
{
    internal enum BatchAction { Move, Copy, Clear }

    // The confirmation UI and the writer use the same placement rule. Never
    // wrap past the last page, overwrite neighbours or save a partial batch.
    internal static int[] BatchSlots(IEnumerable<LauncherGroup> groups, IReadOnlySet<string> selected, int first, bool move)
    {
        VerifySlot(first);
        var occupied = groups.Where(g => !move || !selected.Contains(g.Id)).Select(g => g.Slot).ToHashSet();
        return Enumerable.Range(first, MaxGroups - first).Where(i => !occupied.Contains(i)).Take(selected.Count).ToArray();
    }

    internal LauncherState Batch(long revision, string source, IReadOnlySet<string> selected, BatchAction action,
        int first = 0, string? destination = null)
    {
        if (!Enum.IsDefined(action) || selected.Count is < 1 or > MaxGroups)
            throw new ArgumentException("한 개 이상의 바로가기를 선택해 주세요.");
        var ids = selected.ToHashSet(StringComparer.Ordinal);
        destination ??= source;
        if (action != BatchAction.Copy && destination != source)
            throw new ArgumentException("다른 프로필로 가져가려면 복사를 선택하세요.");
        if (action == BatchAction.Clear &&
            LinkedDeck.UsesAnyLauncherGroup(ids.Select(id => source + "/" + id).ToHashSet(StringComparer.Ordinal)))
            throw new InvalidOperationException("그뚠뎃에 연결한 버튼이 있어요. 연결을 해제하거나 해당 버튼을 선택에서 빼 주세요.");
        return ProfilesAccess(revision, data =>
        {
            if (source != data.ActiveProfileId) throw new InvalidOperationException(Stale);
            var groups = Active(data).Groups;
            var chosen = groups.Where(g => ids.Contains(g.Id)).OrderBy(g => g.Slot).ToArray();
            if (chosen.Length != ids.Count) throw new InvalidOperationException(Stale);
            if (action == BatchAction.Clear)
            {
                groups.RemoveAll(g => ids.Contains(g.Id));
                return true;
            }

            var target = Profile(data, destination);
            bool move = action == BatchAction.Move;
            var slots = BatchSlots(target.Groups, ids, first, move);
            if (slots.Length != ids.Count || slots[0] != first)
                throw new InvalidOperationException("빈칸이 부족해요. 더 앞쪽의 빈칸을 선택해 주세요.");
            if (move && chosen.Select(g => g.Slot!.Value).SequenceEqual(slots)) return false;
            for (int i = 0; i < chosen.Length; i++)
            {
                var group = chosen[i];
                if (move) group.Slot = slots[i];
                else target.Groups.Add(group with
                {
                    Id = Guid.NewGuid().ToString("N"), Slot = slots[i], Items = [.. group.Items]
                });
            }
            SortGroups(target.Groups);
            if (destination != source)
            {
                data.ActiveProfileId = destination;
                data.ManualProfileId = null;
            }
            return true;
        }, forceBackup: true);
    }
}
