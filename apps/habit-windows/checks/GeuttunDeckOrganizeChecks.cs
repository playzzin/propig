using System.IO;
using ProPig.Habits;

internal static class GeuttunDeckOrganizeChecks
{
    internal static void Run(string root)
    {
        var store = new GeuttunDeckStore(root, "organize", GeuttunDeckKind.XL);
        var first = store.ActiveProfile(store.Read());
        var home = store.Read().ActivePageId;
        var other = store.AddPage("추가").ActivePageId;
        store.SetKey(home, 2, new("추가로", "page", other, "#326D48", "grid"));
        store.SetProfileApps(first, ["code.exe"]);
        var second = store.ActiveProfile(store.AddProfile("업무"));
        var tools = store.Read().ActivePageId;
        store.SetKey(tools, 1, new("처음", "profile", first, "#326D48", "grid"));
        var third = store.ActiveProfile(store.AddProfile("모음"));
        var all = new HashSet<string> { first, second, third };
        var selected = new HashSet<string> { first, second };
        void Check(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException(message);
        }
        void Refuse(Action action)
        {
            var bytes = File.ReadAllBytes(store.FilePath);
            try { action(); }
            catch (InvalidOperationException)
            {
                Check(bytes.SequenceEqual(File.ReadAllBytes(store.FilePath)), "A rejected edit must not write.");
                return;
            }
            throw new InvalidOperationException("An unsafe edit was accepted.");
        }
        var rev = store.ProfileRevision;
        Refuse(() => store.OrganizeProfiles(all, null, rev));
        Refuse(() => store.OrganizeProfiles(selected, first, rev));
        var copy = store.CopyProfiles(selected);
        var pasted = store.PasteProfiles(copy, rev);
        var profiles = pasted.Profiles!;
        var clone = profiles[3];
        Check(profiles.Count == 5 && clone.Apps == null && profiles[0].Apps?.Single() == "code.exe" &&
            pasted.Pages[0].Keys[2].Target == pasted.Pages.Single(p => p.Name == "추가").Id &&
            pasted.Pages.All(p => p.Id != other) &&
            profiles[4].Pages![0].Keys[1].Target == clone.Id, "Remap pages and cross-profile links without stealing auto switching.");
        Refuse(() => store.OrganizeProfiles(selected, null, rev));
        Check(store.ApplyHistory(false, pasted)!.Value.State.Profiles!.Count == 3, "Undo profile paste.");
        Check(store.ApplyHistory(true)!.Value.State.Profiles!.Count == 5, "Redo profile paste.");
        store.ApplyHistory(false);
        var moved = store.OrganizeProfiles(selected, third, store.ProfileRevision);
        Check(moved.Pages.Any(p => p.Id == tools) && moved.Pages.Any(p => p.Id == home) &&
            moved.Profiles![0].Pages!.Single().Keys.Count == 0 && moved.Profiles[1].Pages!.Single().Keys.Count == 0,
            "Page transfer keeps the original IDs, key targets and empty source containers.");
        store.ApplyHistory(false);
        var deleted = store.OrganizeProfiles(selected, null, store.ProfileRevision);
        Check(deleted.Profiles!.Single().Id == third, "Only selected profiles removed.");
        store.ApplyHistory(false);
        Check(store.Read().Profiles!.Count == 3, "Deleted profiles restored together.");
        store.SelectProfile(first);
        store.SelectPage(home);
        var full = Enumerable.Range(0, 32).ToDictionary(i => i, i => (GeuttunDeckKey?)new GeuttunDeckKey(
            "항목", "next-page", "", "#326D48", "grid"));
        store.SelectPage(other);
        store.ApplySlotChanges(first, other, full.Select(kv => new GeuttunDeckSlotChange(kv.Key, null, kv.Value)).ToArray());
        store.SelectPage(home);
        var source = store.Read().Pages.Single(p => p.Id == home);
        Refuse(() => store.MoveKeys(first, home, other, source.Keys));
        var old = new GeuttunDeckStore(root, "legacy-organize", GeuttunDeckKind.XL, widgetCatalog: LegacyWidgetFixtures.Catalog);
        var original = old.SetKey("home", 8, new("다음", "next-page", "", "#23445B", "arrow"));
        var single = new GeuttunDeckStore(root, "legacy-organize", GeuttunDeckKind.XL);
        var bundle = single.CopyProfiles(new HashSet<string> { single.ActiveProfile(single.Read()) });
        var expanded = single.PasteProfiles(bundle, single.ProfileRevision);
        Check(expanded.Profiles?.Count == 2 && old.Read().Pages.First().Keys[0] == original.Pages.First().Keys[0],
            "Copy the first profile without dropping its hidden keys.");
        single.ApplyHistory(false, expanded);
        var restored = old.Read();
        Check(restored.Version == original.Version, $"Undo first profile paste v{original.Version} restored v{restored.Version}.");
        Check(restored.Pages.Select(p => p.Id).SequenceEqual(original.Pages.Select(p => p.Id)) &&
            restored.Pages.Zip(original.Pages).All(pair =>
                pair.First.Keys.OrderBy(k => k.Key).SequenceEqual(pair.Second.Keys.OrderBy(k => k.Key))),
            "Undo the first profile paste without losing hidden keys on any page.");
        Check(single.ApplyHistory(true)!.Value.State.Profiles?.Count == 2, "Redo first profile paste.");
        Console.WriteLine("PASS First profile paste/undo/redo retains legacy hidden keys and original version on undo.");
        var sourceId = single.ActiveProfile(single.Read());
        single.SetProfileApps(sourceId, ["sample.exe"]);
        single.SetLauncherProfile(sourceId, QuickLauncherStore.DefaultProfileId);
        var duplicate = single.DuplicateProfile(sourceId, "작업 복제");
        var named = duplicate.Profiles!.Single(p => p.Name == "작업 복제");
        Check(named.Apps == null && named.LauncherProfileId == QuickLauncherStore.DefaultProfileId &&
            old.Read().Pages.First().Keys[0] == original.Pages.First().Keys[0], "The menu copy must also preserve hidden and launcher links.");
        var restoredCopy = single.ApplyHistory(false, duplicate)!.Value.State;
        Check(single.ActiveProfile(restoredCopy) == sourceId && restoredCopy.Profiles!.Count == 2, "Undo the named duplicate.");
        var homeId = restoredCopy.Pages.First().Id;
        var from = single.AddPage("이동 원본").ActivePageId;
        var sample = new GeuttunDeckKey("이동 키", "next-page", "", "#23445B", "arrow");
        single.SetKey(from, 0, sample);
        var preview = single.MoveTargets(sourceId, from).Single(p => p.Id == homeId);
        var originalKeys = old.Read().Pages.Single(p => p.Id == homeId).Keys;
        Check(preview.Slots.SequenceEqual(Enumerable.Range(0, 32).Except(originalKeys.Keys)),
            "Preview counts only physically available slots, including reservations from older builds.");
        single.SetKey(homeId, preview.Slots[0], sample);
        var selectedKey = new Dictionary<int, GeuttunDeckKey> { [0] = sample };
        var stable = File.ReadAllBytes(single.FilePath);
        try { single.MoveKeys(sourceId, from, homeId, selectedKey, preview); }
        catch (InvalidOperationException) { }
        Check(stable.SequenceEqual(File.ReadAllBytes(single.FilePath)), "A destination that changed after opening the menu must be reviewed.");
        var currentTarget = single.MoveTargets(sourceId, from).Single(p => p.Id == homeId);
        single.MoveKeys(sourceId, from, homeId, selectedKey, currentTarget);
        var arrived = old.Read().Pages.Single(p => p.Id == homeId).Keys;
        Check(arrived[currentTarget.Slots[0]] == sample && originalKeys.All(p => arrived[p.Key] == p.Value),
            "Movement uses the previewed slot and preserves all live and hidden bindings.");
        Console.WriteLine("PASS Named copy retains launcher and hidden bindings, move preview excludes protected slots and rejects stale destinations.");
        Console.WriteLine("PASS Multi-profile copy, remapped links, batch page transfer, delete/undo/redo, exclusive app bindings, stale and capacity checks.");
    }
}
