using System.IO;
using ProPig.Habits;
using TestClock = GeuttunDeckHistoryChecks.TestClock;

internal static class BackupHistoryChecks
{
    private static readonly WorkspaceFrame Frame = new(new string('a', 32), .1, .1, .5, .5, 1);
    // A copy made before recent and daily backups had their own folders.
    private static readonly BackupPoint Earlier = new(new DateTimeOffset(2025, 3, 1, 0, 0, 0, TimeSpan.Zero));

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

    private static GeuttunDeckKey Web(string title) => new(title, "web", "https://example.test/", "#223344", "globe");

    private static string AddEarlier(string path, byte[] bytes)
    {
        var folder = Directory.CreateDirectory(GeuttunDeckSnapshots.FolderFor(path)).FullName;
        var file = Path.Combine(folder, "20250301T000000.0000000Z.json");
        File.WriteAllBytes(file, bytes);
        File.SetLastWriteTimeUtc(file, Earlier.Stamp.UtcDateTime);
        return file;
    }

    // Stands in for a full disk or missing permission until it is disposed.
    internal static IDisposable Block(string path, string folder = "recent") => new Blocked(path, folder);

    private sealed class Blocked : IDisposable
    {
        private readonly string target;

        internal Blocked(string path, string folder)
        {
            target = Path.Combine(Directory.CreateDirectory(GeuttunDeckSnapshots.FolderFor(path)).FullName, folder);
            if (Directory.Exists(target)) Directory.Move(target, target + "-kept");
            File.WriteAllText(target, "unavailable");
        }

        public void Dispose()
        {
            File.Delete(target);
            if (Directory.Exists(target + "-kept")) Directory.Move(target + "-kept", target);
        }
    }

    internal static void Run()
    {
        var root = Directory.CreateTempSubdirectory("geuttun-history-");
        try
        {
            CheckXL(root.FullName);
            CheckLauncher(root.FullName);
            CheckMidnight(root.FullName);
            CheckVersionDuringSwitch(root.FullName);
            CheckDailyRetry(root.FullName);
            CheckDamagedCopies(root.FullName);
            CheckBlockedEdits(root.FullName);
        }
        finally { root.Delete(true); }
    }

    private static void CheckXL(string root)
    {
        var clock = new TestClock();
        var store = new GeuttunDeckStore(root, "xl", GeuttunDeckKind.XL, clock);
        var backups = new GeuttunDeckSnapshots(store.FilePath, clock);
        var original = store.ActiveProfile(store.Read());
        var added = store.AddProfile("두 번째");
        var other = store.ActiveProfile(added);
        store.SetKey(added.ActivePageId, 5, Web("예전 키"));
        store.SetGrid(other, new(10, 5));
        var earlierBytes = File.ReadAllBytes(store.FilePath);
        var earlier = AddEarlier(store.FilePath, earlierBytes);
        var page = store.SelectProfile(original).ActivePageId;
        var existing = backups.History();
        GeuttunDeckSnapshots.Forget(store.FilePath);
        for (int i = 0; i < 30; i++)
        {
            var (target, open) = i % 2 == 0 ? (other, added.ActivePageId) : (original, page);
            var shown = (i % 3) switch
            {
                0 => store.SelectProfile(target),
                1 => store.SelectProfileForApp(target, null),
                _ => store.SelectWorkspacePage(new(target, open, Frame, ""))
            };
            Need(store.ActiveProfile(shown) == target, "XL profile did not change.");
        }
        Need(existing.SequenceEqual(backups.History()), "XL profile-only writes made backups.");
        Console.WriteLine("PASS XL 30 manual, automatic and workspace switches, including different grids and the first write of a session.");

        var before = File.ReadAllBytes(store.FilePath);
        int grids = 0;
        void Grid(int n) => store.SetGrid(original, n % 2 == 0 ? new(8, 5) : new(10, 4));
        void Next(TimeSpan wait) { clock.Advance(wait); Grid(grids++); }
        for (int i = 0; i < 30; i++) Next(TimeSpan.FromSeconds(3));
        // The two minutes count from the last change, not from the first.
        for (int i = 0; i < 4; i++) Next(TimeSpan.FromSeconds(119));
        var latest = backups.History();
        Need(latest.Length == existing.Length + 1 && existing.All(latest.Contains) &&
            Read(backups, latest[0]).SequenceEqual(before), "XL burst must retain its exact start.");
        before = File.ReadAllBytes(store.FilePath);
        Next(TimeSpan.FromMinutes(2));
        Need(backups.History().Length == latest.Length + 1 && Read(backups, backups.History()[0]).SequenceEqual(before),
            "XL grid changes after two idle minutes must start a new copy.");
        store.SetKey(page, 10, Web("격자 사이의 편집"));
        before = File.ReadAllBytes(store.FilePath);
        Next(TimeSpan.FromSeconds(3));
        Need(Read(backups, backups.History()[0]).SequenceEqual(before), "XL lost the key edited between two grid changes.");
        var restored = store.RestoreSnapshot(store.ListSnapshots().Single(s => s.SavedAt == latest[0].Stamp));
        Need(GeuttunDeckGrid.For(restored) == new GeuttunDeckGrid(8, 4), "XL restored the intermediate grid.");
        Console.WriteLine("PASS XL 34 grids over nine minutes, one pre-burst backup, a new run after two idle minutes or a key edit, independent restore.");

        store.SelectProfile(original);
        GeuttunDeckKey first = Web("첫째"), second = Web("둘째");
        store.SetKey(page, 10, first);
        store.SetKey(page, 11, second);
        store.SetKey(page, 12, Web("삭제 확인"));
        int count = backups.Dates().Length;
        before = File.ReadAllBytes(store.FilePath);
        store.ApplySlotChanges(original, page, [new(10, first, second), new(11, second, first)]);
        var between = File.ReadAllBytes(store.FilePath);
        store.ApplySlotChanges(original, page, [new(10, second, first), new(11, first, second)]);
        Need(backups.Dates().Length == count + 2 && Read(backups, backups.History()[0]).SequenceEqual(between) &&
            Read(backups, backups.History()[1]).SequenceEqual(before), "XL must keep the state before each change of several keys.");

        void Removes(string name, Action remove)
        {
            var saved = File.ReadAllBytes(store.FilePath);
            remove();
            Need(!File.ReadAllBytes(store.FilePath).SequenceEqual(saved) &&
                Read(backups, backups.History()[0]).SequenceEqual(saved), $"XL missing the state before removing {name}.");
        }
        Removes("a key", () => store.SetKey(page, 12, null));
        Removes("several keys", () => store.ApplySlotChanges(original, page, [new(10, first, null), new(11, second, null)]));
        var extra = store.AddPage("지울 페이지").ActivePageId;
        Removes("a page", () => store.RemovePage(extra));
        Removes("a profile", () => store.RemoveProfile(other));
        store.SelectProfile(original);
        Console.WriteLine("PASS XL exact copies before each multi-key change and before removing keys, a page and a profile.");

        var point = Daily(clock, backups, store.FilePath, Grid);
        var choice = store.ListSnapshots(includeInactiveProfiles: true, includeDaily: true)
            .Single(s => s.Day == point.Day && s.ProfileId == original);
        var daily = store.RestoreSnapshot(choice, original);
        Need(store.ActiveProfile(daily) != original && GeuttunDeckGrid.For(daily) == new GeuttunDeckGrid(10, 4),
            "XL daily restoration did not recover its own grid.");
        Console.WriteLine("PASS XL 32 edits over 16 dates, 20 recent and 14 daily copies, restore beyond rotation.");

        Need(backups.History()[^1] == Earlier && File.ReadAllBytes(earlier).SequenceEqual(earlierBytes),
            "XL rotation changed or hid a copy from an earlier release.");
        var old = store.RestoreSnapshot(store.ListSnapshots(includeInactiveProfiles: true)
            .Single(s => s.SavedAt == Earlier.Stamp && s.ProfileId == other), other);
        Need(store.ActiveProfile(old) != other && old.Pages.Single().Keys[5].Title == "예전 키" &&
            GeuttunDeckGrid.For(old) == new GeuttunDeckGrid(10, 5), "XL could not restore a copy from an earlier release.");
        Console.WriteLine("PASS XL keeps an earlier release's copy through rotation and restores a profile deleted since.");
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
        state = store.AddAt(state.Revision, 3, "예전 버튼", [new("예전 자료", "web", "https://example.test/old")]);
        state = store.SetLayout(state.Revision, "square");
        var earlierBytes = File.ReadAllBytes(store.FilePath);
        var earlier = AddEarlier(store.FilePath, earlierBytes);
        state = store.SelectProfile(state.Revision, original);
        var existing = backups.History();
        GeuttunDeckSnapshots.Forget(store.FilePath);
        for (int i = 0; i < 30; i++)
        {
            var target = i % 2 == 0 ? other : original;
            state = store.SelectProfile(state.Revision, target, automatic: i % 3 == 0);
            Need(state.ActiveProfileId == target, "Launcher profile did not change.");
        }
        Need(existing.SequenceEqual(backups.History()), "Launcher profile-only writes made backups.");
        Console.WriteLine("PASS launcher 30 manual and automatic switches, including different shapes and the first write of a session.");

        var before = File.ReadAllBytes(store.FilePath);
        int shapes = 0;
        void Next(TimeSpan wait)
        {
            clock.Advance(wait);
            int i = shapes++;
            state = i % 2 == 0 ? store.SetLayout(state.Revision, i % 4 == 0 ? "radial" : "horizontal") :
                store.SetButtonCount(state.Revision, i % 4 == 1 ? 8 : 6);
        }
        for (int i = 0; i < 30; i++) Next(TimeSpan.FromSeconds(3));
        for (int i = 0; i < 4; i++) Next(TimeSpan.FromSeconds(119));
        var latest = backups.History();
        Need(latest.Length == existing.Length + 1 && existing.All(latest.Contains) &&
            Read(backups, latest[0]).SequenceEqual(before), "Launcher burst must retain its exact start.");
        before = File.ReadAllBytes(store.FilePath);
        Next(TimeSpan.FromMinutes(2));
        Need(backups.History().Length == latest.Length + 1 && Read(backups, backups.History()[0]).SequenceEqual(before),
            "Launcher shape changes after two idle minutes must start a new copy.");
        state = store.Rename(state.Revision, state.Groups.Single().Id, "모양 사이의 편집");
        before = File.ReadAllBytes(store.FilePath);
        Next(TimeSpan.FromSeconds(3));
        Need(Read(backups, backups.History()[0]).SequenceEqual(before), "Launcher lost the name edited between two shape changes.");
        state = store.RestoreBackup(state.Revision, latest[0].Stamp, original);
        Need(state.Layout == "vertical" && state.ButtonCount == 4 && state.Groups.Single() is { Slot: 6, Name: "작업 도구" }, "Launcher burst restore.");
        Console.WriteLine("PASS launcher 34 shape and count changes over nine minutes, one pre-burst backup, a new run after two idle minutes or an edit, sparse-slot restore.");

        state = store.SelectProfile(state.Revision, original);
        var group = state.Groups.Single();
        int count = backups.Dates().Length;
        before = File.ReadAllBytes(store.FilePath);
        var (moved, undo) = store.ReversibleEdit(
            () => store.PlaceButton(state.Revision, new(original, group, true), original, 8), state.SourceProof);
        var between = File.ReadAllBytes(store.FilePath);
        state = undo();
        Need(moved.Groups.Single().Slot == 8 && state.Groups.Single().Slot == 6 && backups.Dates().Length == count + 2 &&
            Read(backups, backups.History()[0]).SequenceEqual(between) && Read(backups, backups.History()[1]).SequenceEqual(before),
            "Launcher must keep the state before a move and before its undo.");

        void Removes(string name, Func<LauncherState> remove)
        {
            var saved = File.ReadAllBytes(store.FilePath);
            state = remove();
            Need(Read(backups, backups.History()[0]).SequenceEqual(saved), $"Launcher missing the state before removing {name}.");
        }
        Removes("a profile", () => store.RemoveProfile(state.Revision, other));
        Removes("a button", () => store.Remove(state.Revision, group.Id));
        Console.WriteLine("PASS launcher exact copies before a move, its undo, and before removing a profile and a button.");

        var point = Daily(clock, backups, store.FilePath, n => state = store.SetButtonCount(state.Revision, n % 2 == 0 ? 9 : 7));
        Need(store.BackupHistory().Contains(point) && store.BackupProfiles(point.Stamp, point.Day).Any(p => p.Id == original),
            "Daily copy absent from launcher picker.");
        state = store.RestoreBackup(state.Revision, point.Stamp, original, point.Day);
        Need(state.ActiveProfileId != original && state.ButtonCount == 7, "Launcher daily restoration.");
        Console.WriteLine("PASS launcher 32 edits over 16 dates, 20 recent and 14 daily copies, restore beyond rotation.");

        Need(store.BackupHistory()[^1] == Earlier && File.ReadAllBytes(earlier).SequenceEqual(earlierBytes) &&
            store.BackupProfiles(Earlier.Stamp).Any(p => p.Id == other), "Launcher rotation changed or hid a copy from an earlier release.");
        state = store.RestoreBackup(state.Revision, Earlier.Stamp, other);
        Need(state.ActiveProfileId != other && state.Layout == "square" && state.Groups.Single() is { Slot: 3, Name: "예전 버튼" },
            "Launcher could not restore a copy from an earlier release.");
        Console.WriteLine("PASS launcher keeps an earlier release's copy through rotation and restores a profile deleted since.");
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
        var recent = backups.Dates().Where(stamp => stamp != Earlier.Stamp).ToArray();
        Need(recent.Length == 20 && days.Select(p => p.Day!.Value).SequenceEqual(baseline.Keys.Reverse().Take(14)) &&
            days.All(p => Read(backups, p).SequenceEqual(baseline[p.Day!.Value])) &&
            !recent.Contains(days[^1].Stamp), "Daily rotation or first copy of local day changed.");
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

    private static void CheckVersionDuringSwitch(string root)
    {
        foreach (bool damaged in new[] { false, true })
        {
            var store = new GeuttunDeckStore(root, "switch-version-" + damaged, GeuttunDeckKind.XL);
            // A first-version file whose long press needs a later version as soon as anything is written.
            var seed = new WidgetSettingsFile<GeuttunDeckState>(store.FilePath).ReadOrUpdate(() => new(1, "home",
            [
                new("home", "홈", new() { [20] = Web("길게 누르기") with { Hold = new("web", "https://example.test/hold") } }),
                new("companion", "작업 환경", new())
            ]), persistNew: true);
            var before = File.ReadAllBytes(store.FilePath);
            var target = new WorkspaceDeck(store.ActiveProfile(seed), "companion", Frame, "");
            var folder = Directory.CreateDirectory(GeuttunDeckSnapshots.FolderFor(store.FilePath)).FullName;
            var permanent = Path.Combine(folder, $"{Path.GetFileName(store.FilePath)}.v{seed.Version}.bak");
            if (!damaged)
            {
                var shown = store.SelectWorkspacePage(target);
                Need(shown.Version > seed.Version && shown.ActivePageId == target.Page && File.ReadAllBytes(permanent).SequenceEqual(before) &&
                    new GeuttunDeckSnapshots(store.FilePath, TimeProvider.System).History().Length == 0,
                    "A switch that raises the file version must keep the original and nothing else.");
                continue;
            }
            File.WriteAllText(permanent, "{}");
            try
            {
                store.SelectWorkspacePage(target);
                throw new InvalidOperationException("A switch must not raise the version without a usable original.");
            }
            catch (IOException) { }
            Need(File.ReadAllBytes(store.FilePath).SequenceEqual(before), "A refused switch changed the file.");
        }
        Console.WriteLine("PASS a switch that raises the file version still protects the original.");
    }

    private static void CheckDailyRetry(string root)
    {
        var clock = new TestClock();
        var store = new GeuttunDeckStore(root, "daily-retry", GeuttunDeckKind.XL, clock);
        var page = store.AddPage("업무").ActivePageId;
        var backups = new GeuttunDeckSnapshots(store.FilePath, clock);
        var daily = Path.Combine(GeuttunDeckSnapshots.FolderFor(store.FilePath), "daily");
        void Edit(string title) => store.SetKey(page, 3, Web(title));
        using (Block(store.FilePath, "daily"))
        {
            Edit("첫 편집");
            Need(backups.Dates().Length == 1 && store.TakeSnapshotWarning(), "A failed daily copy must not stop the recent one, and must warn.");
            for (int i = 0; i < 5; i++) { clock.Advance(TimeSpan.FromSeconds(10)); Edit("편집 " + i); }
            Need(backups.Dates().Length == 1, "A failing daily folder must not fill the recent list.");
        }
        clock.Advance(TimeSpan.FromSeconds(9));
        Edit("대기");
        Need(!Directory.Exists(daily), "The daily copy retried within a minute.");
        clock.Advance(TimeSpan.FromSeconds(1));
        var before = File.ReadAllBytes(store.FilePath);
        Edit("정상화");
        Need(Read(backups, backups.History().Single(p => p.Day != null)).SequenceEqual(before) && backups.Dates().Length == 1,
            "The daily copy must return after a minute without another recent copy.");
        Console.WriteLine("PASS a failing daily folder waits a minute, warns once and leaves the recent list alone.");
    }

    private static void CheckDamagedCopies(string root)
    {
        void Scenario(string path, Action<int> edit, Func<ProfileRecovery> scan, Action<ProfileRecovery, CancellationToken> recover)
        {
            void Damage(IEnumerable<string> copies) { foreach (var copy in copies) File.WriteAllText(copy, "{\"Version\":2}"); }
            void Break() => File.WriteAllText(path, "{\"Version\":2,\"Profiles\":[");
            var folder = GeuttunDeckSnapshots.FolderFor(path);
            var oldest = File.ReadAllBytes(path);
            edit(1);
            var today = File.ReadAllBytes(path);
            // Start over with only the earlier copy, as after an update from the previous release.
            Directory.Delete(folder, true);
            GeuttunDeckSnapshots.Forget(path);
            var earlier = AddEarlier(path, oldest);
            edit(2);

            Break();
            Damage(Directory.GetFiles(Path.Combine(folder, "recent")));
            var ticket = scan();
            recover(ticket, default);
            Need(ticket.Day != null && File.ReadAllBytes(path).SequenceEqual(today), "Recovery must fall back to the daily copy.");
            Break();
            Damage(Directory.GetFiles(Path.Combine(folder, "daily")));
            ticket = scan();
            recover(ticket, default);
            Need(ticket.Day == null && ticket.Time == Earlier.Stamp && File.ReadAllBytes(path).SequenceEqual(oldest) &&
                File.ReadAllBytes(earlier).SequenceEqual(oldest), "Recovery must fall back to a copy from an earlier release.");
            Break();
            Damage([earlier]);
            var broken = File.ReadAllBytes(path);
            try { scan(); throw new InvalidOperationException("Damaged copies must not be offered."); }
            catch (InvalidDataException) { }
            Need(File.ReadAllBytes(path).SequenceEqual(broken) && Directory.GetFiles(folder, "*.damaged").Length == 2,
                "Recovery must leave the live file alone when no copy is usable.");
        }
        var deck = new GeuttunDeckStore(root, "damaged-copies", GeuttunDeckKind.XL);
        deck.AddProfile("복구");
        Scenario(deck.FilePath, n => deck.AddPage("페이지 " + n), deck.FindRecovery, deck.Recover);
        var launcher = new QuickLauncherStore(root, "damaged-copies");
        launcher.AddProfile(0, "복구");
        Scenario(launcher.FilePath, n => launcher.Add(launcher.Read().Revision, null, "버튼 " + n,
            [new("자료 " + n, "web", "https://example.test/" + n)]), launcher.FindRecovery, launcher.Recover);
        Console.WriteLine("PASS recovery of both widgets skips damaged recent copies, then uses the daily copy and the earlier release's copy.");
    }

    private static void CheckBlockedEdits(string root)
    {
        void Scenario(string path, TestClock clock, params (string Name, Action Remove)[] removals)
        {
            var backups = new GeuttunDeckSnapshots(path, clock);
            foreach (var (name, remove) in removals)
            {
                var before = File.ReadAllBytes(path);
                using (Block(path))
                {
                    try
                    {
                        remove();
                        throw new InvalidOperationException($"Removing {name} must stop without a backup.");
                    }
                    catch (BackupRequiredException error)
                    {
                        Need(error.Message.StartsWith("삭제 직전 백업을 만들지 못해") && GeuttunDeckView.ErrorText(error) == error.Message &&
                            !backups.TakeWarning(), $"The reason {name} stayed must reach the screen unreplaced.");
                    }
                    Need(File.ReadAllBytes(path).SequenceEqual(before), $"Blocked removal of {name} changed the original.");
                }
                // Once the folder works again the same removal needs no wait.
                remove();
                Need(!File.ReadAllBytes(path).SequenceEqual(before) && Read(backups, backups.History()[0]).SequenceEqual(before),
                    $"Removing {name} after the folder recovered must keep the state before it.");
            }
        }

        var xlClock = new TestClock();
        var xl = new GeuttunDeckStore(root, "blocked", GeuttunDeckKind.XL, xlClock);
        var profile = xl.ActiveProfile(xl.AddProfile("새 프로필"));
        var page = xl.AddPage("새 페이지").ActivePageId;
        GeuttunDeckKey[] keys = [Web("하나"), Web("둘"), Web("셋")];
        for (int i = 0; i < keys.Length; i++) xl.SetKey(page, i, keys[i]);
        Scenario(xl.FilePath, xlClock,
            ("a key", () => xl.SetKey(page, 0, null)),
            ("several keys", () => xl.ApplySlotChanges(profile, page, [new(1, keys[1], null), new(2, keys[2], null)])),
            ("a page", () => xl.RemovePage(page)),
            ("a profile", () => xl.RemoveProfile(profile)));

        var clock = new TestClock();
        var launcher = new QuickLauncherStore(root, "blocked", clock);
        var state = launcher.AddProfile(0, "새 프로필");
        string active = state.ActiveProfileId;
        for (int i = 0; i < 6; i++)
            state = launcher.AddAt(state.Revision, i, "버튼 " + i, [new("자료", "web", $"https://example.test/{i}"), new("앱", "web", $"https://example.test/app/{i}")]);
        string[] ids = [.. state.Groups.Select(g => g.Id)];
        long Now() => launcher.Read().Revision;
        Scenario(launcher.FilePath, clock,
            ("a group item", () => launcher.Remove(Now(), ids[0], 1)),
            ("a merged group", () => launcher.Merge(Now(), ids[0], ids[1])),
            ("a button", () => launcher.Remove(Now(), ids[2])),
            ("several buttons", () => launcher.Batch(Now(), active, new HashSet<string> { ids[3], ids[4] }, QuickLauncherStore.BatchAction.Clear)),
            ("a profile", () => launcher.RemoveProfile(Now(), active)));
        Console.WriteLine("PASS XL and launcher refuse every kind of deletion without its backup, say why, and allow it as soon as the folder works.");

        using (Block(xl.FilePath))
        {
            var added = xl.AddProfile("백업 없이 추가");
            Need(xl.Read().ActiveProfileId == added.ActiveProfileId && xl.TakeSnapshotWarning(), "XL must save an addition and warn.");
            xl.SetKey(added.ActivePageId, 3, Web("되돌릴 키"));
            var undone = xl.ApplyHistory(redo: false)!.Value.State;
            Need(!undone.Pages.Single().Keys.ContainsKey(3) && !xl.TakeSnapshotWarning(), "XL undo must not depend on a backup or warn twice.");
        }
        using (Block(launcher.FilePath))
        {
            state = launcher.AddProfile(Now(), "백업 없이 추가");
            Need(launcher.WithBackupNotice("추가했어요.").Contains("자동 백업에 실패했어요") &&
                launcher.WithBackupNotice("추가했어요.") == "추가했어요.", "Launcher must save an addition and warn once.");
            var (saved, undo) = launcher.ReversibleEdit(
                () => launcher.AddAt(state.Revision, 2, "되돌릴 버튼", [new("자료", "web", "https://example.test/")]), state.SourceProof);
            Need(saved.Groups.Count == 1 && undo().Groups.Count == 0, "Launcher undo must not depend on a backup.");
        }
        Console.WriteLine("PASS additions and undo still save without a backup and warn once.");
    }
}
