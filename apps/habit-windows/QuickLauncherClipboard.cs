namespace ProPig.Habits;

internal sealed partial class QuickLauncherStore
{
    // Only the view that made a copy can use it. The Windows clipboard holds no paths or account data.
    internal sealed record ProfileCopy(string Name, Func<long, string?, LauncherState> Paste);
    internal sealed record ButtonCopy(string Profile, LauncherGroup Group, bool Move);

    private static string AvailableName(ProfilesFile data, string name)
    {
        var title = ProfileName(name);
        for (int n = 2; data.Profiles!.Any(p => p.Name.Equals(title, StringComparison.OrdinalIgnoreCase)); n++)
            title = ShortName(name.Trim(), $" ({n})");
        return title;
    }

    // A detached read under the same account mutex. Neither the editor nor a later read mutates this object.
    private ProfilesFile Snapshot(long revision)
    {
        ProfilesFile? file = null;
        ProfilesAccess(inspect: data => file = data);
        if (file == null || file.Revision != revision) throw new InvalidOperationException(Stale);
        return file;
    }

    internal ProfileCopy CaptureProfile(long revision, string id, string fallbackMascot)
    {
        var source = Profile(Snapshot(revision), id);
        return new(source.Name, (current, after) => ProfilesAccess(current, data =>
            InsertCopy(data, source, AvailableName(data, source.Name), fallbackMascot, after)));
    }

    internal LauncherState Destination(long revision, string id)
    {
        var target = ProfilesAccess(readProfile: id);
        if (target.Revision != revision) throw new InvalidOperationException(Stale);
        return target;
    }

    internal LauncherState PlaceButton(long revision, ButtonCopy copy, string destination, int slot)
    {
        VerifySlot(slot);
        // XL addresses contain the profile as well as the group ID. Don't leave a dead physical key.
        var verifyDeck = copy.Move && copy.Profile != destination
            ? ProtectDeckLinks(new HashSet<string>(StringComparer.Ordinal) { copy.Profile + "/" + copy.Group.Id })
            : null;
        return ProfilesAccess(revision, data =>
        {
            var target = Profile(data, destination);
            RequireEmpty(target.Groups, slot);
            var group = copy.Group;
            if (copy.Move)
            {
                var source = Profile(data, copy.Profile);
                var original = Find(source.Groups, group.Id);
                if (original.Slot != group.Slot || original.Name != group.Name || !original.Items.SequenceEqual(group.Items))
                    throw new InvalidOperationException("이동할 버튼이 바뀌었어요. 다시 선택해 주세요.");
                source.Groups.Remove(original);
                group = original;
            }
            else group = group with { Id = Guid.NewGuid().ToString("N"), Items = [.. group.Items] };
            target.Groups.Add(group with { Slot = slot });
            SortGroups(target.Groups);
            if (data.ActiveProfileId != target.Id)
            {
                data.ActiveProfileId = target.Id;
                data.ManualProfileId = null;
            }
            return true;
        }, forceBackup: copy.Move, verifyDeck: verifyDeck);
    }

    // Cross-window operations have a single rollback, bound to the exact edit.
    // Capture the previous file under the same lock as the write.
    internal (LauncherState Saved, Func<LauncherState> Undo) ReversibleEdit(
        Func<LauncherState> write, EditProof? expected)
    {
        var (saved, before) = RecordEdit(write, expected);
        if (before == null || saved.SourceProof == null || saved.Revision != before.Proof.Revision + 1)
            throw new HistoryConflict();
        return (saved, () => ReplayEdit(saved.SourceProof, before).State);
    }
}
