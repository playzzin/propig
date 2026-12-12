using System.IO;
using ProPig.Habits;
using TestClock = GeuttunDeckHistoryChecks.TestClock;

internal static class BackupHistoryChecks
{
    private static void Need(bool ok, string test)
    {
        if (!ok) throw new InvalidOperationException(test);
    }

    private static byte[] Read(GeuttunDeckSnapshots backups, BackupPoint point)
    {
        using var stream = backups.Open(point.Stamp, point.Day);
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }

    internal static void Run()
    {
        var root = Directory.CreateTempSubdirectory("geuttun-history-");
        try
        {
            CheckXL(root.FullName);
            CheckLauncher(root.FullName);
            CheckMidnight(root.FullName);
            CheckFailedDeletion(root.FullName);
        }
        finally { root.Delete(true); }
    }

    private static void CheckXL(string root)
    {
        var clock = new TestClock();
        var store = new GeuttunDeckStore(root, "xl", GeuttunDeckKind.XL, clock);
        var backups = new GeuttunDeckSnapshots(store.FilePath, clock);
        var original = store.ActiveProfile(store.Read());
        var other = store.ActiveProfile(store.AddProfile("두 번째"));
        store.SetGrid(other, new(10, 5));
        store.SelectProfile(original);
        var existing = backups.History();
        GeuttunDeckSnapshots.Forget(store.FilePath);
        for (int i = 0; i < 30; i++) store.SelectProfile(i % 2 == 0 ? other : original);
        Need(existing.SequenceEqual(backups.History()), "XL profile-only writes made backups.");
        Console.WriteLine("PASS XL 30 profile switches including different grids and the first write of a session.");

        var before = File.ReadAllBytes(store.FilePath);
        void Grid(int n) => store.SetGrid(original, n % 2 == 0 ? new(8, 5) : new(10, 4));
        for (int i = 0; i < 30; i++) { clock.Advance(TimeSpan.FromSeconds(3)); Grid(i); }
        var latest = backups.History();
        Need(latest.Length == existing.Length + 1 && existing.All(latest.Contains) &&
            Read(backups, latest[0]).SequenceEqual(before), "XL burst must retain its exact start.");
        var restored = store.RestoreSnapshot(store.ListSnapshots().First());
        Need(GeuttunDeckGrid.For(restored) == new GeuttunDeckGrid(8, 4), "XL restored the intermediate grid.");
        Console.WriteLine("PASS XL 30 grids, one pre-burst backup, independent restore and older history retained.");

        before = File.ReadAllBytes(store.FilePath);
        store.RemoveProfile(other);
        Need(Read(backups, backups.History()[0]).SequenceEqual(before), "XL missing pre-delete state.");
        store.SelectProfile(original);
        var page = store.Read().ActivePageId;
        store.SetKey(page, 12, new("삭제 확인", "web", "https://example.test/", "#223344", "globe"));
        before = File.ReadAllBytes(store.FilePath);
        store.SetKey(page, 12, null);
        Need(Read(backups, backups.History()[0]).SequenceEqual(before), "XL missing pre-clear state.");
        Console.WriteLine("PASS XL immediate pre-delete profile and pre-clear key copies.");

        var point = Daily(clock, backups, store.FilePath, Grid);
        var choice = store.ListSnapshots(includeInactiveProfiles: true, includeDaily: true)
            .Single(s => s.Day == point.Day && s.ProfileId == original);
        var daily = store.RestoreSnapshot(choice, original);
        Need(store.ActiveProfile(daily) != original && GeuttunDeckGrid.For(daily) == new GeuttunDeckGrid(10, 4),
            "XL daily restoration did not recover its own grid.");
        Console.WriteLine("PASS XL 32 edits over 16 dates, 20 recent and 14 daily copies, restore beyond rotation.");
    }

    private static void CheckLauncher(string root)
    {
        var clock = new TestClock();
        var store = new QuickLauncherStore(root, "launcher", clock);
        var backups = new GeuttunDeckSnapshots(store.FilePath, clock);
        var state = store.AddAt(0, 6, "작업 도구", [new("자료", "web", "https://example.test/")]);
        string original = state.ActiveProfileId;
        state = store.AddProfile(state.Revision, "두 번째");
        string other = state.ActiveProfileId;
        state = store.SetLayout(state.Revision, "square");
        state = store.SelectProfile(state.Revision, original);
        var existing = backups.History();
        GeuttunDeckSnapshots.Forget(store.FilePath);
        for (int i = 0; i < 30; i++) state = store.SelectProfile(state.Revision, i % 2 == 0 ? other : original);
        Need(existing.SequenceEqual(backups.History()), "Launcher profile-only writes made backups.");
        Console.WriteLine("PASS launcher 30 profile switches including different shapes and the first write of a session.");

        var before = File.ReadAllBytes(store.FilePath);
        for (int i = 0; i < 30; i++)
        {
            clock.Advance(TimeSpan.FromSeconds(3));
            state = i % 2 == 0 ? store.SetLayout(state.Revision, i % 4 == 0 ? "radial" : "horizontal") :
                store.SetButtonCount(state.Revision, i % 4 == 1 ? 8 : 6);
        }
        var latest = backups.History();
        Need(latest.Length == existing.Length + 1 && existing.All(latest.Contains) &&
            Read(backups, latest[0]).SequenceEqual(before), "Launcher burst must retain its exact start.");
        state = store.RestoreBackup(state.Revision, latest[0].Stamp, original);
        Need(state.Layout == "vertical" && state.ButtonCount == 4 && state.Groups.Single().Slot == 6, "Launcher burst restore.");
        Console.WriteLine("PASS launcher 30 shape/count changes, one pre-burst backup, sparse-slot restore and older history retained.");

        state = store.SelectProfile(state.Revision, original);
        var group = state.Groups.Single();
        int count = backups.Dates().Length;
        var undo = store.UndoForNextEdit(state.Revision);
        state = store.PlaceButton(state.Revision, new(original, group, true), original, 8);
        state = undo();
        Need(backups.Dates().Length == count && state.Groups.Single().Slot == 6, "Move and undo forced extra snapshots.");
        before = File.ReadAllBytes(store.FilePath);
        state = store.RemoveProfile(state.Revision, other);
        Need(Read(backups, backups.History()[0]).SequenceEqual(before), "Launcher missing pre-delete state.");
        before = File.ReadAllBytes(store.FilePath);
        state = store.Remove(state.Revision, group.Id);
        Need(Read(backups, backups.History()[0]).SequenceEqual(before), "Launcher missing pre-clear state.");
        Console.WriteLine("PASS launcher move/undo throttling, immediate pre-delete profile and pre-clear button copies.");

        var point = Daily(clock, backups, store.FilePath, n => state = store.SetButtonCount(state.Revision, n % 2 == 0 ? 9 : 7));
        Need(store.BackupHistory().Contains(point) && store.BackupProfiles(point.Stamp, point.Day).Any(p => p.Id == original),
            "Daily copy absent from launcher picker.");
        state = store.RestoreBackup(state.Revision, point.Stamp, original, point.Day);
        Need(state.ActiveProfileId != original && state.ButtonCount == 7, "Launcher daily restoration.");
        Console.WriteLine("PASS launcher 32 edits over 16 dates, 20 recent and 14 daily copies, restore beyond rotation.");
    }

    private static BackupPoint Daily(TestClock clock, GeuttunDeckSnapshots backups, string path, Action<int> change)
    {
        var baseline = new Dictionary<DateOnly, byte[]>();
        for (int i = 0; i < 16; i++)
        {
            clock.Advance(TimeSpan.FromDays(1));
            var day = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
            baseline[day] = File.ReadAllBytes(path);
            change(0);
            clock.Advance(TimeSpan.FromMinutes(3));
            if (i == 0) GeuttunDeckSnapshots.Forget(path);
            change(1);
        }
        var days = backups.History().Where(p => p.Day != null).ToArray();
        Need(backups.Dates().Length == 20 && days.Select(p => p.Day!.Value).SequenceEqual(baseline.Keys.Reverse().Take(14)) &&
            days.All(p => Read(backups, p).SequenceEqual(baseline[p.Day!.Value])) &&
            !backups.Dates().Contains(days[^1].Stamp), "Daily rotation or first copy of local day changed.");
        return days[^1];
    }

    private static void CheckMidnight(string root)
    {
        var clock = new TestClock();
        clock.Advance(TimeSpan.FromDays(1) - clock.GetLocalNow().TimeOfDay - TimeSpan.FromSeconds(20));
        var store = new QuickLauncherStore(root, "midnight", clock);
        var state = store.AddProfile(0, "시간대");
        state = store.SetLayout(state.Revision, "square");
        var before = File.ReadAllBytes(store.FilePath);
        var backups = new GeuttunDeckSnapshots(store.FilePath, clock);
        clock.Advance(TimeSpan.FromSeconds(30));
        store.SetButtonCount(state.Revision, 9);
        var daily = backups.History().Where(p => p.Day != null).ToArray();
        Need(backups.Dates().Length == 1 && daily.Length == 2 && daily[0].Day == daily[1].Day!.Value.AddDays(1) &&
            Read(backups, daily[0]).SequenceEqual(before), "Local midnight must not split a layout burst.");
        Console.WriteLine("PASS local midnight creates a new daily backup inside one layout burst.");
    }

    private static void CheckFailedDeletion(string root)
    {
        var xl = new GeuttunDeckStore(root, "blocked", GeuttunDeckKind.XL);
        var id = xl.ActiveProfile(xl.AddProfile("새 프로필"));
        var launcher = new QuickLauncherStore(root, "blocked");
        var state = launcher.AddProfile(0, "새 프로필");
        void Block(string file, Action remove)
        {
            var before = File.ReadAllBytes(file);
            var dir = Directory.CreateDirectory(GeuttunDeckSnapshots.FolderFor(file));
            File.WriteAllText(Path.Combine(dir.FullName, "recent"), "unavailable");
            try { remove(); throw new InvalidOperationException("Deletion must stop without a backup."); }
            catch (IOException) { }
            Need(File.ReadAllBytes(file).SequenceEqual(before), "Blocked deletion changed the original.");
        }
        Block(xl.FilePath, () => xl.RemoveProfile(id));
        Block(launcher.FilePath, () => launcher.RemoveProfile(state.Revision, state.ActiveProfileId));
        Console.WriteLine("PASS XL and launcher reject deletion if the immediate backup cannot be written.");
    }
}
