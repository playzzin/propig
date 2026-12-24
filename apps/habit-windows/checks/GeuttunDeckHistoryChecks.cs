using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ProPig.Habits;

internal static class GeuttunDeckHistoryChecks
{
    internal static bool TryRun(string[] args)
    {
        if (args is ["--xl-profile-drop"]) { GeuttunDeckChecks.Run(); return true; }
        if (args is ["--xl-history-view-child"]) { DesktopLayerChecks.RunSta(CheckKeyboard); return true; }
        if (args is ["--backup-history"]) { BackupHistoryChecks.Run(); return true; }
        if (args is not ["--xl-history" or "--xl-history-store"]) return false;

        var root = Directory.CreateTempSubdirectory("xl-layout-history-");
        try
        {
            CheckRoundTrip(root.FullName);
            CheckProfileEdits(root.FullName);
            CheckExternalChange(root.FullName);
            CheckMatchingMetadata(root.FullName);
            CheckStalePageDialog(root.FullName);
            CheckRetiredBindings(root.FullName);
            CheckIsolation(root.FullName);
            CheckForgottenSessions(root.FullName);
            CheckExistingBackups(root.FullName);
            BackupHistoryChecks.Run();
            CheckRotation(root.FullName);
            CheckVersionCopies(root.FullName);
            CheckRestore(root.FullName);
            CheckProfileRestore(root.FullName);
            CheckSnapshotFailure(root.FullName);
        }
        finally { root.Delete(recursive: true); }
        if (args[0] == "--xl-history") DesktopLayerChecks.RunOnFixtureDesktop("--xl-history-view-child");
        return true;
    }

    private static void CheckRetiredBindings(string root)
    {
        const string account = "preserve-gestures";
        var old = Store(root, account);
        var current = new GeuttunDeckStore(root, account, GeuttunDeckKind.XL);
        var page = old.AddPage("기존 키").ActivePageId;
        var first = Web("업무") with { Hold = new("widget", "clock") };
        var second = Web("일정") with { Double = new("widget", "system") };
        var hidden = Web("이전 위젯") with { Action = "widget", Target = "clock" };
        old.SetKey(page, 2, first);
        old.SetKey(page, 3, second);
        old.SetKey(page, 4, hidden);
        GeuttunDeckKey? Full(string id, int slot) => old.Read().Pages.Single(p => p.Id == id).Keys.GetValueOrDefault(slot);
        var shown = current.Read();
        var profile = current.ActiveProfile(shown);
        var keys = shown.Pages.Single(p => p.Id == page).Keys;
        Need(keys[2].Hold == null && keys[3].Double == null && !keys.ContainsKey(4), "Only installed gestures are visible.");
        var visible = shown.Pages.Single(p => p.Id == page);
        Need(visible.IsReserved(4) && !visible.IsReserved(5) &&
            GeuttunDeckDropData.Plan([first, second], true, 2, 32, keys, visible.Unavailable)
                .Select(entry => entry.Slot).SequenceEqual([5, 6]), "Batch drop skips protected older bindings.");
        var unchanged = File.ReadAllBytes(old.FilePath);
        try { current.SwapKeys(page, 2, 4); } catch (InvalidOperationException) { }
        try { current.ApplySlotChanges(profile, page, [new(4, null, Web("금지"))]); } catch (InvalidOperationException) { }
        SameFile(current, unchanged, "A hidden standalone binding is not a vacancy.");
        var swapped = current.ApplySlotChanges(profile, page, [new(2, keys[2], keys[3]), new(3, keys[3], keys[2])], restoring: true);
        Need(Full(page, 2) == second && Full(page, 3) == first, "Swapping in edit mode moves both hidden gestures.");
        current.ApplyHistory(false, swapped);
        Need(Full(page, 2) == first && Full(page, 3) == second, "Undo moves both originals back.");
        var restored = current.ApplyHistory(true)!.Value.State;
        keys = restored.Pages.Single(p => p.Id == page).Keys;
        var styled = current.ApplySlotChanges(profile, page, [new(2, keys[2], keys[2] with { Icon = "star" }),
            new(3, keys[3], keys[3] with { Color = "#24555B" })]);
        var a = second with { Icon = "star" };
        var b = first with { Color = "#24555B" };
        Need(Full(page, 2) == a && Full(page, 3) == b && Full(page, 4) == hidden, "Batch styling keeps hidden actions.");
        keys = styled.Pages.Single(p => p.Id == page).Keys;
        // A real pre-compact profile can contain gestures that the current UI cannot display.
        var look = new DeckLook(2, 3, 1, 14);
        var decorated = current.ApplySlotChanges(profile, page, [
            new(2, keys[2], keys[2] with { Look = look }),
            new(3, keys[3], keys[3] with { ButtonLocked = true })]);
        Need(Full(page, 2) == (a with { Look = look }) && Full(page, 3) == (b with { ButtonLocked = true }),
            "Decorating or locking a key must keep its hidden double/hold gesture on disk.");
        current.ApplyHistory(false, decorated);
        Need(Full(page, 2) == a && Full(page, 3) == b, "Undo restores both hidden gestures.");
        var redone = current.ApplyHistory(true)!.Value.State;
        Need(Full(page, 2) == (a with { Look = look }) && Full(page, 3) == (b with { ButtonLocked = true }),
            "Redo preserves both hidden gestures.");
        keys = redone.Pages.Single(p => p.Id == page).Keys;
        current.ApplySlotChanges(profile, page, [new(2, keys[2], keys[2] with { Look = null }),
            new(3, keys[3], keys[3] with { ButtonLocked = false })]);
        Need(Full(page, 2) == a && Full(page, 3) == b, "Reset and unlock leave hidden actions intact.");
        keys = current.Read().Pages.Single(p => p.Id == page).Keys;
        Console.WriteLine("PASS styled and locked keys keep retired gestures through edit, undo, redo and unlock.");
        var grouped = current.CreateGroup(profile, page, new Dictionary<int, GeuttunDeckKey?> { [2] = keys[2] });
        var group = grouped.Pages.Single(p => p.Id == page).Keys[2];
        var open = current.OpenGroup(profile, page, 2, group);
        var target = open.Pages.Single(p => p.Id == group.Target).Keys[1];
        var moved = current.MoveIntoGroup(profile, page, 3, keys[3], group.Target, 1, target);
        Need(Full(page, 3) == a && Full(group.Target, 1) == b, "Folder entry swaps both gestures across dictionaries.");
        current.ApplyHistory(false, moved);
        Need(Full(page, 3) == b && Full(group.Target, 1) == a && Full(page, 4) == hidden,
            "Folder undo restores both original bindings.");
        var shelf = first with { Action = GeuttunDeckActions.Shelf, Target = Guid.NewGuid().ToString("N") };
        old.SetKey(page, 7, shelf);
        var visibleShelf = current.SelectPage(page).Pages.Single(p => p.Id == page).Keys[7];
        var next = visibleShelf with { Target = Guid.NewGuid().ToString("N") };
        var retargeted = current.ApplySlotChanges(profile, page, [new(7, visibleShelf, next)]);
        Need(Full(page, 7) == (shelf with { Target = next.Target }), "Shelf relink keeps hidden secondary gestures.");
        current.ApplyHistory(false, retargeted);
        Need(Full(page, 7) == shelf, "Shelf relink undo restores the original target and gestures.");
        Console.WriteLine("PASS retired key isolation, gesture preservation on batch style, swaps, folders, undo and redo.");
    }

    private static void CheckStalePageDialog(string root)
    {
        var first = Store(root, "page-dialog");
        var second = Store(root, "page-dialog");
        var visible = first.AddPage("회의 자료");
        var ticket = first.BeginPageEdit(visible);
        var page = visible.ActivePageId;
        second.SetKey(page, 7, Web("다른 창의 편집"));
        var before = File.ReadAllBytes(first.FilePath);
        void Reject(Action action)
        {
            try { action(); throw new Exception("Stale dialog accepted."); }
            catch (InvalidOperationException error) when (error.Message.Contains("최신 페이지")) { }
            SameFile(first, before, "Stale page dialog keeps the newer file.");
        }
        Reject(() => first.RemovePage(page, ticket));
        Reject(() => first.RenamePage(page, "이전 제목", ticket));
        Reject(() => first.AddPage("오래된 창", ticket));
        Reject(() => first.RemovePage(page, first.BeginPageEdit(visible)));
        var fresh = first.BeginPageEdit(first.Read());
        first.RemovePage(page, fresh);
        Need(Directory.GetFiles(Path.Combine(GeuttunDeckSnapshots.FolderFor(first.FilePath), "recent"), "*.json")
            .Any(file => File.ReadAllBytes(file).SequenceEqual(before)), "Immediate backup before page removal.");
        Need(first.ApplyHistory(false)?.State.Pages.Single(p => p.Id == page).Keys[7].Title == "다른 창의 편집",
            "Undo restores the current page, including the later edit.");
        Console.WriteLine("PASS page dialog revision, stale visible layout, pre-delete backup and undo.");
    }

    private static void CheckProfileEdits(string root)
    {
        var store = Store(root, "profile-preservation");
        var original = store.ActiveProfile(store.Read());
        var work = store.ActiveProfile(store.AddProfile("업무"));
        var paste = store.PasteProfiles(store.CopyProfiles(new HashSet<string> { work }), store.ProfileRevision);
        var clone = store.ActiveProfile(paste);
        store.RenameProfile(original, "계속 사용");
        var latest = store.SetProfileApps(work, ["editor.exe"]);
        var undone = store.ApplyHistory(false, latest)!.Value.State;
        bool Preserved(GeuttunDeckState saved) =>
            saved.Profiles!.Single(p => p.Id == original).Name == "계속 사용" &&
            saved.Profiles!.Single(p => p.Id == work).Apps is ["editor.exe"];
        Need(Preserved(undone) && undone.Profiles!.Count == 2,
            "Undo paste must preserve later names and app links on surviving profiles.");
        var again = store.ApplyHistory(true)!.Value.State;
        Need(Preserved(again) && store.ActiveProfile(again) == clone, "Redo must preserve later changes.");
        var configured = store.SetProfileApps(clone, ["explorer.exe"]);
        var bytes = File.ReadAllBytes(store.FilePath);
        try { store.ApplyHistory(false, configured); }
        catch (InvalidOperationException) { }
        Need(bytes.SequenceEqual(File.ReadAllBytes(store.FilePath)), "Undo must not discard a newly assigned app.");
        var afterRemoval = store.RemoveProfile(work);
        Need(afterRemoval.Profiles!.Count == 2 && store.ApplyHistory(false, afterRemoval)?.State.Profiles?.Count == 3,
            "Single profile removal has the same undo path as batch removal.");
        Need(store.ApplyHistory(true)?.State.Profiles?.Count == 2, "Redo only removes the chosen profile.");
        Console.WriteLine("PASS Profile undo preserves newer metadata, protects new links and covers single deletion.");
    }

    private static void CheckRoundTrip(string root)
    {
        var store = Store(root, "round-trip");
        var original = Seed(store);
        var profile = store.ActiveProfile(original);
        var memo = original.Pages[0].Keys[2];
        var first = Web("문서");
        var second = Web("링크");
        var bytes = new List<byte[]> { File.ReadAllBytes(store.FilePath) };
        var labels = new List<string>();

        GeuttunDeckState Edit(Func<GeuttunDeckState> change, string label)
        {
            var edited = change();
            Need(store.HistoryLabel(edited) == label, $"Expected history label '{label}'.");
            bytes.Add(File.ReadAllBytes(store.FilePath));
            labels.Add(label);
            return edited;
        }

        Edit(() => store.SetKey("home", 2, memo with { Title = "작업 메모" }, memo), $"‘{memo.Title}’ 이름 변경");
        Edit(() => store.ApplySlotChanges(profile, "home", [new(10, null, first), new(11, null, second)], kind: GeuttunDeckBatchKind.Paste),
            "키 2개 붙여넣기");
        Edit(() => store.SwapKeys("home", 10, 11, first, second), "키 자리 바꾸기");
        var newPage = Edit(() => store.AddPage("자료"), "페이지 추가").ActivePageId;
        Edit(() => store.RenamePage(newPage, "참고 자료"), "‘자료’ 페이지 이름 변경");
        Edit(() => store.SetKey(newPage, 0, Web("첫 자료")), "‘첫 자료’ 추가");
        Edit(() => store.SetKey("home", 12, new("자료 열기", "page", newPage, "#223344", "arrow")), "‘자료 열기’ 추가");
        var deleted = Edit(() => store.RemovePage(newPage), "페이지 삭제");
        Need(deleted.Pages[0].Keys[12] is { Action: "none", Target: "" }, "Deleting a page unbinds incoming page keys.");

        var title = "작업 메모";
        while (labels.Count < 60)
        {
            var next = $"메모 {labels.Count + 1}";
            Edit(() => store.SetKey("home", 2, memo with { Title = next }), $"‘{title}’ 이름 변경");
            title = next;
        }
        store.SetKey("home", 2, memo with { Title = title });
        SameFile(store, bytes[^1], "A no-op leaves the file and history unchanged.");
        for (var i = labels.Count - 1; i >= 0; i--)
        {
            Need(store.ApplyHistory(redo: false)?.Label == labels[i], $"Undo label for edit {i + 1}.");
            SameFile(store, bytes[i], $"Undo bytes for edit {i + 1}.");
        }
        Need(store.ApplyHistory(redo: false) == null, "Exactly sixty saved edits can be undone.");
        for (var i = 0; i < labels.Count; i++)
        {
            Need(store.ApplyHistory(redo: true)?.Label == labels[i], $"Redo label for edit {i + 1}.");
            SameFile(store, bytes[i + 1], $"Redo bytes for edit {i + 1}.");
        }
        Need(store.ApplyHistory(redo: true) == null, "Exactly sixty saved edits can be redone.");
        store.ApplyHistory(redo: false);
        store.SetKey("home", 2, memo with { Title = "새 편집" });
        Need(store.ApplyHistory(redo: true) == null, "A new edit drops the redo branch.");
        Console.WriteLine("PASS XL undo/redo 60 edits, byte-identical round trip, localized labels, page links and redo branching.");
    }

    private static void CheckExternalChange(string root)
    {
        var store = Store(root, "external-edit");
        Seed(store);
        store.SetKey("home", 10, Web("첫 편집"));
        store.SetKey("home", 11, Web("최근 편집"));
        var visible = store.ApplyHistory(redo: false)!.Value.State;
        Need(store.HistoryLabel(visible) != null && store.HistoryLabel(visible, redo: true) != null,
            "Prepare both undo and redo entries.");

        // Use the file writer without the layout history, as a separate process would.
        var external = new WidgetSettingsFile<GeuttunDeckState>(store.FilePath);
        external.ReadOrUpdate(store.Model.Defaults, state => state.Pages.Single(page => page.Id == "tools").Keys[20] = Web("외부 변경"));
        var modified = File.ReadAllBytes(store.FilePath);
        Need(store.HistoryLabel(visible) == null && store.HistoryLabel(visible, redo: true) == null,
            "A changed file stops advertising undo and redo even if the visible profile ID is unchanged.");
        ExpectStale(() => store.ApplyHistory(redo: false));
        SameFile(store, modified, "Undo cannot overwrite an external edit, including one on another page.");
        Need(store.ApplyHistory(redo: false) == null && store.ApplyHistory(redo: true) == null, "Stale history is discarded in both directions.");

        store.SetKey("home", 12, Web("새 편집"));
        store.ApplyHistory(redo: false);
        File.AppendAllText(store.FilePath, "\r\n");
        modified = File.ReadAllBytes(store.FilePath);
        ExpectStale(() => store.ApplyHistory(redo: true));
        SameFile(store, modified, "Redo detects external writes even when the parsed keys are unchanged.");

        var edited = store.SetKey("home", 13, Web("Before"));
        var writeTime = File.GetLastWriteTimeUtc(store.FilePath);
        var text = File.ReadAllText(store.FilePath);
        var replacement = text.Replace("\"Before\"", "\"After!\"", StringComparison.Ordinal);
        Need(replacement != text && replacement.Length == text.Length, "Prepare an edit without changing the file length.");
        File.WriteAllText(store.FilePath, replacement);
        File.SetLastWriteTimeUtc(store.FilePath, writeTime);
        modified = File.ReadAllBytes(store.FilePath);
        Need(store.HistoryLabel(edited) == null, "The file identity detects an edit that preserves length and write time.");
        ExpectStale(() => store.ApplyHistory(redo: false));
        SameFile(store, modified, "Undo preserves an external edit with unchanged length and write time.");

        store.SetKey("home", 13, Web("추가 편집"));
        File.WriteAllText(store.FilePath, "{");
        ExpectStale(() => store.ApplyHistory(redo: false));
        Need(File.ReadAllText(store.FilePath) == "{" && store.ApplyHistory(redo: false) == null, "An unreadable external change is preserved.");
        Console.WriteLine("PASS XL history refuses external writes and drops stale undo and redo.");
    }

    private static void CheckMatchingMetadata(string root)
    {
        foreach (var action in new[] { "undo", "redo", "edit" })
        {
            var store = Store(root, "metadata-" + action);
            Seed(store);
            store.SetKey("home", 12, Web("가"));
            store.SetKey("home", 13, Web("later"));
            var state = store.ApplyHistory(redo: false)!.Value.State;
            Need(store.HistoryLabel(state) != null && store.HistoryLabel(state, redo: true) != null,
                "Fixture has both undo and redo before the external change.");

            // Change only the encoding of a JSON escape. Even the parsed layout still matches.
            var path = store.FilePath;
            var original = File.ReadAllText(path);
            var modified = original.Replace(@"\uAC00", @"\uac00", StringComparison.Ordinal);
            Need(original != modified, "Fixture requires an escaped title.");
            var written = File.GetLastWriteTimeUtc(path);
            File.WriteAllText(path, modified);
            File.SetLastWriteTimeUtc(path, written);
            var bytes = File.ReadAllBytes(path);
            // Simulate a coarse filesystem clock deterministically, retaining the original fingerprint.
            var history = GeuttunDeckHistory.For(path);
            var revision = history.Revision!.Value;
            Need(revision.WriteTime == File.GetLastWriteTimeUtc(path) && revision.Length == bytes.Length,
                "External write keeps length and time.");
            history.Revision = revision with { Identity = WindowsLaunchTarget.ReadFileIdentity(path) };

            if (action == "edit")
            {
                store.SetKey("home", 14, Web("new branch"));
                Need(store.ApplyHistory(redo: false) != null && store.ApplyHistory(redo: false) == null,
                    "An ordinary edit cannot inherit history from different bytes.");
                continue;
            }
            Need(store.HistoryLabel(state) == null && store.HistoryLabel(state, redo: true) == null,
                "Byte changes hide undo and redo even when all metadata matches.");
            ExpectStale(() => store.ApplyHistory(redo: action == "redo"));
            SameFile(store, bytes, "A stale replay preserves the exact external bytes.");
            Need(store.ApplyHistory(redo: false) == null && store.ApplyHistory(redo: true) == null,
                "A stale replay clears both directions.");
        }
        Console.WriteLine("PASS XL rejects matching-metadata changes before undo, redo and new edits.");
    }

    private static void CheckIsolation(string root)
    {
        var first = Store(root, "first");
        var second = Store(root, "second");
        var original = Seed(first);
        Seed(second);
        var a = first.SetKey("home", 10, Web("계정 하나"));
        var b = second.SetKey("home", 10, Web("계정 둘"));
        var secondBytes = File.ReadAllBytes(second.FilePath);
        Need(first.HistoryLabel(a) == "‘계정 하나’ 추가" && second.HistoryLabel(b) == "‘계정 둘’ 추가", "History is isolated by account path.");

        var reopened = Store(root, "first");
        Need(reopened.HistoryLabel(reopened.Read()) == "‘계정 하나’ 추가", "The same account retains its session history when its view reopens.");
        reopened.SelectPage("tools");
        reopened.Run("tools", 31, () => true, _ => throw new InvalidOperationException("Page keys should not launch a widget."));
        Need(reopened.Read().ActivePageId == "home", "Run the previous-page key.");
        reopened.SelectPage("tools");
        Need(reopened.ApplyHistory(redo: false)?.State is { ActivePageId: "tools" } undone &&
            !undone.Pages[0].Keys.ContainsKey(10) && reopened.ApplyHistory(redo: false) == null,
            "Navigation and running a key do not add history or undo the selected page.");
        SameFile(second, secondBytes, "Account one's undo leaves account two byte-identical.");

        var otherProfile = first.AddProfile("별개");
        var otherId = first.ActiveProfile(otherProfile);
        Need(first.ApplyHistory(redo: true) == null, "A profile switch clears redo.");
        first.SetKey(otherProfile.ActivePageId, 0, Web("프로필 키"));
        first.SelectProfile(first.ActiveProfile(original));
        Need(first.ApplyHistory(redo: false) == null, "Returning to the first profile does not expose the other's edits.");
        var selected = first.SelectProfile(otherId);
        Need(selected.Pages[0].Keys[0].Title == "프로필 키" && first.ApplyHistory(redo: false) == null,
            "Profile layout persists when its history is cleared.");
        SameFile(second, secondBytes, "Switching profiles leaves the other account unchanged.");
        Console.WriteLine("PASS XL history account/profile isolation, same-session reopen and navigation exclusion.");
    }

    private static void CheckForgottenSessions(string root)
    {
        var clock = new TestClock();
        var store = Store(root, "forgotten-session", clock);
        Seed(store);
        store.SetKey("home", 10, Web("로그아웃 전"));
        store.SetKey("home", 11, Web("다시 실행할 키"));
        var visible = store.ApplyHistory(redo: false)!.Value.State;
        var reopened = Store(root, "forgotten-session", clock);
        Need(reopened.HistoryLabel(visible) != null && reopened.HistoryLabel(visible, redo: true) != null &&
            store.ListSnapshots().Count == 1, "The account has undo, redo and a session snapshot.");

        var other = Store(root, "unforgotten-session", clock);
        Seed(other);
        var otherVisible = other.SetKey("home", 10, Web("다른 계정"));
        var samePath = Path.Combine(Path.GetDirectoryName(store.FilePath)!, ".", Path.GetFileName(store.FilePath));
        GeuttunDeckHistory.Forget(samePath);
        GeuttunDeckSnapshots.Forget(samePath);
        Need(store.HistoryLabel(visible) == null && reopened.HistoryLabel(visible, redo: true) == null &&
            reopened.ApplyHistory(redo: false) == null && store.ApplyHistory(redo: true) == null,
            "Forgetting clears undo and redo for existing and reopened stores on the same path.");
        Need(other.HistoryLabel(otherVisible) != null, "Forgetting one account leaves another account's history available.");

        reopened.SelectPage("tools");
        other.SelectPage("tools");
        Need(store.ListSnapshots().Count == 2 && other.ListSnapshots().Count == 1,
            "The next write takes a fresh snapshot only for the forgotten account.");

        var beforeDeletion = store.SetKey("home", 12, Web("삭제 전"));
        Need(store.HistoryLabel(beforeDeletion) != null, "New edits can be undone after sign-in.");
        File.Delete(store.FilePath);
        Need(store.HistoryLabel(beforeDeletion) == null, "A deleted file has no available history.");
        var recreated = Seed(store);
        Need(store.ActiveProfile(recreated) == store.ActiveProfile(beforeDeletion) && store.HistoryLabel(recreated) == null,
            "Recreating defaults under the same profile ID keeps undo unavailable.");
        ExpectStale(() => store.ApplyHistory(redo: false));
        Console.WriteLine("PASS XL history forgets undo and redo, hides deleted or recreated files, and resets first-write snapshots per account.");
    }

    // Frozen profile shape from develop 52b70e1, before Grid and PinNext existed.
    private sealed record OldProfile(string Id, string Name, string? ActivePageId = null,
        List<GeuttunDeckPage>? Pages = null, string[]? Apps = null);
    private sealed record OldDeck(int Version, string ActivePageId, List<GeuttunDeckPage> Pages,
        string? ActiveProfileId, List<OldProfile>? Profiles);

    private static void CheckVersionCopies(string root)
    {
        var store = Store(root, "version-copy");
        var seed = Seed(store);
        var id = store.ActiveProfile(seed);
        var before = File.ReadAllBytes(store.FilePath);
        var grid = store.SetGrid(id, new(8, 5));
        var folder = GeuttunDeckSnapshots.FolderFor(store.FilePath);
        var old = new WidgetSettingsFile<OldDeck>(store.FilePath).ReadOrUpdate(() => throw new Exception("Expected saved deck"));
        Need(old.Version < 8 && old.Profiles!.Single().Id == id && old.Pages.All(p => p.Keys.Keys.All(i => i < 32)) &&
            GeuttunDeckGrid.For(store.Read()) == new GeuttunDeckGrid(8,5), "Old reader ignores optional grid metadata.");
        if (grid.Version > seed.Version)
            Need(File.ReadAllBytes(Path.Combine(folder, $"xl.json.v{seed.Version}.bak")).SequenceEqual(before), "Preserve original file.");
        var v = File.ReadAllBytes(store.FilePath);
        var first = store.SetKey(grid.ActivePageId, 32, Web("화면 전용"));
        string copy = Path.Combine(folder, $"xl.json.v{grid.Version}.bak");
        Need(first.Version == 8 && File.ReadAllBytes(copy).SequenceEqual(v), "Slot 33 requires v8 and an exact pre-write backup.");
        store.ApplyHistory(false, first);
        store.SetGrid(id, new(10, 5));
        store.SetKey(grid.ActivePageId, 45, Web("두 번째"));
        Need(File.ReadAllBytes(copy).SequenceEqual(v), "A repeated promotion never overwrites the first backup.");
        var linked = store.LinkedLauncher;
        linked.Add(0, null, "테스트", [QuickLauncherStore.FromEntry(new(false, "https://example.test/"))]);
        var prior = File.ReadAllBytes(store.FilePath);
        var next = store.SetKey(grid.ActivePageId, 10, new("실행 그룹", "launcher-group",
            linked.GroupChoices().Single().Target, "#223344", "globe"));
        Need(next.Version == 9 && File.ReadAllBytes(Path.Combine(folder, "xl.json.v8.bak")).SequenceEqual(prior),
            "Linking a group takes a v8 recovery copy.");
        var timed = store.SetKey(grid.ActivePageId, 11, new("집중", "timer", "15", "#223344", "clock"));
        var v11 = File.ReadAllBytes(store.FilePath);
        var shelf = new GeuttunDeckKey("문구", GeuttunDeckActions.Shelf, Guid.NewGuid().ToString("N"), "#223344", "note");
        var withShelf = store.SetKey(grid.ActivePageId, 12, shelf);
        var backup11 = Path.Combine(folder, "xl.json.v11.bak");
        Need(timed.Version == 11 && withShelf.Version == 12 && File.ReadAllBytes(backup11).SequenceEqual(v11),
            "A shelf key must first preserve an exact v11 copy.");
        var recovered = JsonSerializer.Deserialize<GeuttunDeckState>(File.ReadAllBytes(backup11))!;
        Need(recovered.Version == 11 && recovered.Pages.Single(p => p.Id == grid.ActivePageId).Keys[11].Action == "timer",
            "The previous layout stays readable without the new key.");
        store.ApplyHistory(false, withShelf);
        Need(store.Read().Version == 11, "Undo restores the earlier schema.");
        store.ApplyHistory(true);
        Need(store.Read().Version == 12 && File.ReadAllBytes(backup11).SequenceEqual(v11),
            "Redo keeps the first v11 backup.");
        Console.WriteLine("PASS shelf layout v11 to v12, pre-write copy, undo, redo and retained backup.");
        var blocked = Store(root, "blocked-promotion");
        var original = Seed(blocked);
        var bytes = File.ReadAllBytes(blocked.FilePath);
        File.WriteAllText(GeuttunDeckSnapshots.FolderFor(blocked.FilePath), "unwritable fixture");
        try { blocked.SetKey(original.ActivePageId, 15, next.Pages.Single(p => p.Id == grid.ActivePageId).Keys[10]); }
        catch (IOException) { }
        SameFile(blocked, bytes, "A required version backup cannot silently fail.");
        var damaged = Store(root, "damaged-version");
        var versionOne = Seed(damaged);
        var saved = File.ReadAllBytes(damaged.FilePath);
        var permanent = Path.Combine(Directory.CreateDirectory(GeuttunDeckSnapshots.FolderFor(damaged.FilePath)).FullName,
            $"xl.json.v{versionOne.Version}.bak");
        var invalid = $"{{\"Version\":{versionOne.Version}}}";
        File.WriteAllText(permanent, invalid);
        try { damaged.SetKey(versionOne.ActivePageId, 15, next.Pages.Single(p => p.Id == grid.ActivePageId).Keys[10]); }
        catch (IOException) { }
        SameFile(damaged, saved, "A version number without intact pages is not a recovery copy.");
        Need(File.ReadAllText(permanent) == invalid, "Preserve the original damaged copy for inspection.");
        Console.WriteLine("PASS XL previous reader compatibility, v8/v9 pre-write copies, repeat promotion and failure protection.");
    }

    private static void CheckExistingBackups(string root)
    {
        var clock = new TestClock();
        var store = Store(root, "retention-xl", clock);
        var profile = store.ActiveProfile(store.Read());
        var state = store.SetGrid(profile, new(8, 5));
        SnapshotRetentionChecks.CheckExisting17(store.FilePath, state.Version, number =>
        {
            clock.Advance(TimeSpan.FromHours(1));
            store.SetKey(state.ActivePageId, 32, Web($"키 {number}"));
        });
    }

    private static void CheckRotation(string root)
    {
        var clock = new TestClock();
        var store = Store(root, "snapshots", clock);
        Seed(store);
        var original = File.ReadAllBytes(store.FilePath);
        var firstTime = clock.GetUtcNow();
        store.SetKey("home", 10, Web("첫 저장"));
        var first = store.ListSnapshots().Single();
        var folder = Path.Combine(GeuttunDeckSnapshots.FolderFor(store.FilePath), "recent");
        Need(first.SavedAt == firstTime && first.PageCount == 2 && first.KeyCount == 9, "The first snapshot has the pre-edit counts.");
        Need(File.ReadAllBytes(Directory.GetFiles(folder).Single()).AsSpan().SequenceEqual(original), "The snapshot is an exact file copy.");

        clock.Advance(TimeSpan.FromMinutes(59));
        Store(root, "snapshots", clock).SetKey("home", 10, Web("같은 시간"));
        Need(store.ListSnapshots().Count == 1, "Opening another store object does not reset the hourly limit.");
        clock.Advance(TimeSpan.FromMinutes(1));
        store.SelectPage("tools");
        store.Run("tools", 31, () => true, _ => throw new InvalidOperationException("Page keys should not launch a widget."));
        Need(store.ListSnapshots().Count == 1, "Later page turns alone do not take periodic backups.");
        store.SetKey("home", 10, Web("한 시간 경과"));
        Need(store.ListSnapshots().Count == 2, "A write after one hour captures the prior file.");
        for (var i = 2; i <= 25; i++)
        {
            clock.Advance(TimeSpan.FromHours(1));
            store.SetKey("home", 10, Web($"저장 {i}"));
        }
        Need(Directory.GetFiles(folder, "*.json").Length == 20 && store.ListSnapshots().Select(snapshot => snapshot.SavedAt)
            .SequenceEqual(Enumerable.Range(6, 20).Reverse().Select(hour => firstTime.AddHours(hour))),
            "Rotation keeps exactly the 20 newest UTC snapshots.");
        var other = Store(root, "snapshot-other", clock);
        Seed(other);
        Need(other.ListSnapshots().Count == 0, "Another account cannot list these snapshots.");
        other.SelectPage("tools");
        Need(other.ListSnapshots().Count == 1, "Even a page turn backs up a preexisting file before the session's first write.");
        Console.WriteLine("PASS XL automatic snapshots copy before writing, throttle hourly, isolate accounts and retain the latest 20.");

        var copies = new GeuttunDeckSnapshots(store.FilePath, clock);
        var ordered = copies.Dates();
        var oldest = ordered[^1];
        var nextOldest = ordered[^2];
        clock.Advance(TimeSpan.FromHours(1));
        clock.ChangeWallTime(TimeSpan.FromDays(-3));
        var rollbackTime = clock.GetUtcNow();
        using (copies.Open(oldest))
        {
            store.SetKey("home", 10, Web("시계 변경 뒤 저장"));
            var afterRollback = copies.Dates();
            Need(afterRollback.Length == 21 && afterRollback[0] == rollbackTime && afterRollback[^1] == oldest &&
                !store.TakeSnapshotWarning(), "A backwards clock preserves the newest write and a locked old snapshot without a warning.");
        }

        clock.Advance(TimeSpan.FromHours(1));
        var oldTemp = Path.Combine(folder, "orphan.tmp");
        var freshTemp = Path.Combine(folder, "fresh.tmp");
        var busyTemp = Path.Combine(folder, "busy.tmp");
        foreach (var temp in new[] { oldTemp, freshTemp, busyTemp })
        {
            File.WriteAllText(temp, "fixture");
            File.SetLastWriteTimeUtc(temp, clock.GetUtcNow().UtcDateTime.AddMinutes(temp == freshTemp ? -1 : -6));
        }

        using (copies.Open(nextOldest))
        using (File.OpenRead(busyTemp))
        {
            store.SetKey("home", 10, Web("회전 재시도"));
            var afterRetry = copies.Dates();
            Need(afterRetry.Length == 21 && afterRetry[0] == clock.GetUtcNow() && afterRetry[1] == rollbackTime &&
                afterRetry.Contains(nextOldest) && !afterRetry.Contains(oldest),
                "Rotation continues deleting older snapshots after a locked file and preserves both post-rollback copies.");
            Need(!File.Exists(oldTemp) && File.Exists(freshTemp) && File.Exists(busyTemp) && !store.TakeSnapshotWarning(),
                "Rotation clears old temp copies, preserves fresh and busy copies, and emits no warning for delete failures.");
        }

        clock.Advance(TimeSpan.FromHours(1));
        store.SetKey("home", 10, Web("잠금 해제 뒤 저장"));
        var final = copies.Dates();
        Need(final.Length == 20 && final[0] == clock.GetUtcNow() && final.Contains(rollbackTime) &&
            !final.Contains(nextOldest) && !File.Exists(busyTemp) && !File.Exists(freshTemp),
            "A later rotation retries deferred deletes and returns to the 20 newest backups.");
        Console.WriteLine("PASS XL rotation survives a backwards clock, retries locked deletions, and removes only aged temporary copies.");
    }

    private static void CheckRestore(string root)
    {
        var clock = new TestClock();
        var store = Store(root, "restore", clock);
        Seed(store);
        var source = store.AddProfile("복원 원본");
        var home = source.ActivePageId;
        var linked = store.AddPage("연결 대상").ActivePageId;
        store.SetKey(home, 0, new("페이지 이동", "page", linked, "#223344", "arrow"));
        store.SetKey(linked, 1, Web("이전 키"));
        clock.Advance(TimeSpan.FromHours(1));
        store.SetKey(linked, 1, Web("현재 키"));
        var before = store.Read();
        var snapshot = store.ListSnapshots().First();
        Need(snapshot is { ProfileName: "복원 원본", PageCount: 2, KeyCount: 2 }, "The preview counts the profile active at snapshot time.");
        var restored = store.RestoreSnapshot(snapshot);
        var id = store.ActiveProfile(restored);
        var beforeIds = store.Profiles(before).Select(profile => profile.Id).ToHashSet();
        Need(!beforeIds.Contains(id) && store.Profiles(restored).Count == beforeIds.Count + 1 &&
            store.Profiles(restored).Single(profile => profile.Id == id).Name == snapshot.RestoredName,
            "Restore uses a unique profile identity and the requested date name.");
        foreach (var original in beforeIds)
            Need(ProfileBytes(before, original).AsSpan().SequenceEqual(ProfileBytes(restored, original)),
                "Every existing profile payload is byte-identical after restore.");
        Need(restored.Pages.All(page => page.Id != home && page.Id != linked) &&
            restored.Pages[0].Keys[0].Target == restored.Pages[1].Id &&
            restored.ActivePageId == restored.Pages[1].Id && restored.Pages[1].Keys[1].Title == "이전 키" &&
            store.ApplyHistory(redo: false) == null,
            "The restored layout keeps its internal page links and has its own empty edit history.");
        Console.WriteLine("PASS XL snapshot restores a new profile, remaps page links and preserves existing profile bytes.");
    }

    private static void CheckProfileRestore(string root)
    {
        var clock = new TestClock();
        var store = Store(root, "profile-recovery", clock);
        var activeId = store.ActiveProfile(Seed(store));
        var archive = store.AddProfile("비활성 원본");
        var archiveId = store.ActiveProfile(archive);
        var key = Web("비활성 프로필 키");
        store.SetKey(archive.ActivePageId, 0, key);
        var damagedId = store.ActiveProfile(store.AddProfile("손상 대상"));
        store.SelectProfile(activeId);
        clock.Advance(TimeSpan.FromHours(1));
        var stamp = clock.GetUtcNow();
        var live = store.SetKey("home", 10, Web("현재 배치"));

        string path;
        using (var stream = new GeuttunDeckSnapshots(store.FilePath, clock).Open(stamp)) path = stream.Name;
        var saved = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        var damaged = saved["Profiles"]!.AsArray().Single(profile => profile!["Id"]!.GetValue<string>() == damagedId)!;
        damaged["Pages"] = "invalid page payload";
        File.WriteAllText(path, saved.ToJsonString());

        var choices = store.DescribeSnapshot(stamp);
        var active = store.ListSnapshots().Single(snapshot => snapshot.SavedAt == stamp);
        Need(active is { IsActive: true } && active.ProfileId == activeId &&
            choices.Count == 2 && choices.Contains(active) &&
            choices.Single(profile => profile.ProfileId == archiveId) is { IsActive: false, PageCount: 1, KeyCount: 1 },
            "An invalid profile payload leaves active and inactive previews available.");
        var liveBytes = File.ReadAllBytes(store.FilePath);
        try
        {
            store.RestoreSnapshot(active, damagedId);
            throw new InvalidOperationException("A damaged profile must be refused.");
        }
        catch (InvalidOperationException error) when (error.Message.Contains("배치 백업이 바뀌었습니다")) { }
        SameFile(store, liveBytes, "Refusing an invalid restore leaves the current file byte-identical.");

        var restored = store.RestoreSnapshot(active, archiveId);
        Need(restored.Pages[0].Id != archive.ActivePageId && restored.Pages[0].Keys[0] == key &&
            ProfileBytes(restored, activeId).AsSpan().SequenceEqual(ProfileBytes(live, activeId)),
            "Selecting an inactive snapshot profile copies its keys and preserves the live active profile.");

        saved["Pages"] = new JsonArray();
        File.WriteAllText(path, saved.ToJsonString());
        var available = store.DescribeSnapshot(stamp).Single();
        Need(available.ProfileId == archiveId && store.ListSnapshots().All(snapshot => snapshot.SavedAt != stamp) &&
            store.ListSnapshots(includeInactiveProfiles: true).Single(snapshot => snapshot.SavedAt == stamp) == available,
            "An invalid active profile does not prevent listing an intact inactive profile from the same backup.");
        var recovered = store.RestoreSnapshot(available, available.ProfileId);
        Need(recovered.Pages[0].Keys[0] == key, "An intact inactive profile can be restored even if the active one is damaged.");
        Console.WriteLine("PASS XL snapshot profiles validate independently and recover inactive layouts even when the active profile is damaged.");
    }

    private static void CheckSnapshotFailure(string root)
    {
        var clock = new TestClock();
        var store = Store(root, "snapshot-failure", clock);
        Seed(store);
        File.WriteAllText(GeuttunDeckSnapshots.FolderFor(store.FilePath), "fixture blocks directory creation");
        var edited = store.SetKey("home", 10, Web("저장 성공"));
        Need(edited.Pages[0].Keys[10] == store.Read().Pages[0].Keys[10] && store.TakeSnapshotWarning() && !store.TakeSnapshotWarning(),
            "A failed backup does not block saving and reports one warning.");
        clock.Advance(TimeSpan.FromHours(1));
        store.SetKey("home", 10, Web("다시 저장 성공"));
        Need(store.Read().Pages[0].Keys[10].Title == "다시 저장 성공" && !store.TakeSnapshotWarning(),
            "Repeated backup failures do not repeat the session warning.");
        var folder = GeuttunDeckSnapshots.FolderFor(store.FilePath);
        File.Move(folder, folder + "-blocked");
        clock.Advance(TimeSpan.FromSeconds(59));
        store.SetKey("home", 10, Web("잠깐 대기"));
        Need(!Directory.Exists(folder), "Do not retry IO on each keystroke during a failure.");
        var original = File.ReadAllBytes(store.FilePath);
        clock.Advance(TimeSpan.FromSeconds(1));
        store.SetKey("home", 10, Web("정상화"));
        Need(new[] { "recent", "daily" }.All(name =>
                File.ReadAllBytes(Directory.GetFiles(Path.Combine(folder, name), "*.json").Single()).SequenceEqual(original)),
            "A transient failure must not prevent backups for an hour.");
        Console.WriteLine("PASS XL snapshot failures remain nonblocking and warn once per account per session.");
    }

    private static void CheckKeyboard()
    {
        Need(DesktopLayerChecks.OnFixtureDesktop(), "A private Windows desktop is required.");
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/ProPig.Habits;component/HabitTheme.xaml") });
        _ = new WidgetThemeResources(app);
        var root = Directory.CreateTempSubdirectory("xl-history-wpf-");
        var store = Store(root.FullName, "keyboard");
        var original = Seed(store);
        var added = Web("되돌릴 키");
        store.SetKey("home", 10, added);

        var view = new GeuttunDeckView(store, () => true, _ => throw new InvalidOperationException("History must not launch keys."));
        var deck = (Grid)view.FindName("DeckBody");
        var field = new TextBox { Width = 112, Height = 24, VerticalAlignment = VerticalAlignment.Bottom };
        deck.Children.Add(field);
        var slot = (Button)((UniformGrid)view.FindName("Keys")).Children[10];
        var feedback = (TextBlock)view.FindName("Feedback");
        var host = new Window { Width = 660, Height = 420, Content = view, ShowInTaskbar = false };
        try
        {
            host.Show();
            host.Activate();
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Need(ApplicationCommands.Undo.InputGestures.OfType<KeyGesture>().Any(gesture => gesture.Key == Key.Z && gesture.Modifiers == ModifierKeys.Control) &&
                ApplicationCommands.Redo.InputGestures.OfType<KeyGesture>().Any(gesture => gesture.Key == Key.Y && gesture.Modifiers == ModifierKeys.Control),
                "Ctrl+Z and Ctrl+Y use the WPF undo and redo commands.");

            Need(field.Focus(), "The editor textbox has keyboard focus.");
            field.AppendText("초안");
            Need(ApplicationCommands.Undo.CanExecute(null, field), "TextBox owns undo for draft text.");
            ApplicationCommands.Undo.Execute(null, field);
            Need(field.Text == "" && store.Read().Pages[0].Keys[10] == added, "Ctrl+Z in a textbox changes only its draft text.");

            Need(slot.Focus(), "An XL key has keyboard focus.");
            var composition = new TextComposition(InputManager.Current, slot, "한");
            slot.RaiseEvent(new TextCompositionEventArgs(Keyboard.PrimaryDevice, composition)
                { RoutedEvent = TextCompositionManager.PreviewTextInputStartEvent });
            Need(GeuttunDeckInspectorChecks.SendKey(slot, Key.Z, ModifierKeys.Control, imeProcessed: true) &&
                store.Read().Pages[0].Keys[10] == added, "An IME-processed Ctrl+Z does not undo the layout.");
            Need(GeuttunDeckInspectorChecks.SendKey(slot, Key.Z, ModifierKeys.Control),
                "Undo works after the composition is canceled without a TextInput event.");
            Need(store.Read().Pages[0].Keys.Count == original.Pages[0].Keys.Count && feedback.Text.Contains("되돌렸습니다"),
                "The slot's undo restores XL and announces the action.");
            Need(view.Focus() && ApplicationCommands.Redo.CanExecute(null, view), "The focused deck itself supports redo.");
            Need(GeuttunDeckInspectorChecks.SendKey(view, Key.Y, ModifierKeys.Control, imeProcessed: true) &&
                !store.Read().Pages[0].Keys.ContainsKey(10), "An IME-processed Ctrl+Y does not redo the layout.");
            Need(GeuttunDeckInspectorChecks.SendKey(view, Key.Y, ModifierKeys.Control) &&
                store.Read().Pages[0].Keys[10] == added && feedback.Text.Contains("다시 실행했습니다"),
                "Redo from the deck restores the key and announces the action.");

            ApplicationCommands.Undo.Execute(null, view);
            Need(field.Focus(), "Focus the textbox again.");
            GeuttunDeckInspectorChecks.SendKey(field, Key.Z, ModifierKeys.Control | ModifierKeys.Shift);
            Need(!store.Read().Pages[0].Keys.ContainsKey(10), "Ctrl+Shift+Z in a textbox does not redo the layout.");
            Need(view.Focus() && GeuttunDeckInspectorChecks.SendKey(view, Key.Z, ModifierKeys.Control | ModifierKeys.Shift) &&
                store.Read().Pages[0].Keys[10] == added,
                "Ctrl+Shift+Z repeats the edit from deck focus.");
            Console.WriteLine("PASS XL WPF undo/redo on keys and deck, Ctrl+Shift+Z, TextBox Ctrl+Z and IME composition isolation.");
            CheckRestoreMenu(host, view, store, added);
        }
        finally { host.Close(); app.Shutdown(); root.Delete(recursive: true); }
    }

    private static void CheckRestoreMenu(Window host, GeuttunDeckView view, GeuttunDeckStore store, GeuttunDeckKey added)
    {
        void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        var profileButton = (Button)view.FindName("ProfileMenu");
        profileButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, profileButton));
        Pump();
        var menu = PresentationSource.CurrentSources.OfType<PresentationSource>()
            .Where(source => source.RootVisual != null)
            .SelectMany(source => VisualTree(source.RootVisual)).OfType<ContextMenu>()
            .Single(item => item.IsOpen && ReferenceEquals(item.PlacementTarget, profileButton));
        var startRestore = menu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "이전 배치 복원…"));
        var snapshot = store.ListSnapshots().Single();
        var profileId = store.ActiveProfile(store.Read());
        bool restored = false;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(15) };
        timer.Tick += (_, _) =>
        {
            if (host.OwnedWindows.OfType<ProPigWindow>().FirstOrDefault(window => window.IsVisible) is not { } dialog) return;
            timer.Stop();
            var layout = (DockPanel)dialog.Content;
            var list = layout.Children.OfType<ListBox>().Single();
            var footer = layout.Children.OfType<StackPanel>().Single();
            var preview = footer.Children.OfType<TextBlock>().Single();
            Need(list.Items.Count == 2 && list.SelectedItem is ListBoxItem { Content: string row } &&
                row.Contains(snapshot.LocalTime) && row.Contains(snapshot.Counts) &&
                preview.Text.Contains(snapshot.Counts) && preview.Text.Contains(snapshot.RestoredName),
                "The profile menu lists the local time and counts, and previews the new profile name.");
            list.SelectedIndex = 1;
            Need(list.SelectedItem is ListBoxItem { Tag: GeuttunDeckSnapshot { Day: not null } daily, Content: string text } &&
                text.Contains("일별") && preview.Text.Contains(daily.Counts), "Daily restore option and preview.");
            var restore = footer.Children.OfType<StackPanel>().Single().Children.OfType<Button>()
                .Single(button => Equals(button.Content, "새 프로필로 복원"));
            restore.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, restore));
            restored = true;
        };
        try
        {
            menu.IsOpen = false;
            timer.Start();
            startRestore.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, startRestore));
            var deadline = DateTime.UtcNow.AddSeconds(8);
            while (!restored && DateTime.UtcNow < deadline) { Pump(); Thread.Sleep(10); }
            var current = store.Read();
            Need(restored && store.ActiveProfile(current) != profileId &&
                !current.Pages[0].Keys.ContainsKey(10) &&
                current.Profiles!.Single(profile => profile.Id == profileId).Pages![0].Keys[10] == added,
                "Confirming restore opens the earlier layout and retains the prior active profile.");
        }
        finally { timer.Stop(); }
        Console.WriteLine("PASS XL WPF profile menu lists both recent and daily options and restores the daily preview as a new profile.");
    }

    private static IEnumerable<DependencyObject> VisualTree(DependencyObject root)
    {
        yield return root;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (var descendant in VisualTree(VisualTreeHelper.GetChild(root, i)))
                yield return descendant;
    }

    internal sealed class TestClock : TimeProvider
    {
        private DateTimeOffset now = new(2026, 11, 1, 0, 0, 0, TimeSpan.Zero);
        private long timestamp;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => timestamp;
        public override DateTimeOffset GetUtcNow() => now;
        internal void Advance(TimeSpan elapsed)
        {
            now += elapsed;
            timestamp += elapsed.Ticks;
        }
        internal void ChangeWallTime(TimeSpan change) => now += change;
    }

    private static GeuttunDeckStore Store(string root, string account, TimeProvider? clock = null) =>
        new(root, account, GeuttunDeckKind.XL, clock, widgetCatalog: LegacyWidgetFixtures.Catalog);

    private static GeuttunDeckState Seed(GeuttunDeckStore store) =>
        new WidgetSettingsFile<GeuttunDeckState>(store.FilePath).ReadOrUpdate(store.Model.Defaults, persistNew: true);

    private static GeuttunDeckKey Web(string title) => new(title, "web", "https://example.test/", "#223344", "globe");

    private static byte[] ProfileBytes(GeuttunDeckState state, string id)
    {
        var profile = state.Profiles!.Single(item => item.Id == id);
        return JsonSerializer.SerializeToUtf8Bytes(new
        {
            profile.Id, profile.Name,
            ActivePageId = profile.ActivePageId ?? state.ActivePageId,
            Pages = profile.Pages ?? state.Pages
        });
    }

    private static void SameFile(GeuttunDeckStore store, byte[] bytes, string message) =>
        Need(File.ReadAllBytes(store.FilePath).AsSpan().SequenceEqual(bytes), message);

    private static void ExpectStale(Action undo)
    {
        try { undo(); }
        catch (InvalidOperationException error) when (error.Message.Contains("파일이 변경되어") && error.Message.Contains("기록을 지웠습니다")) { return; }
        throw new InvalidOperationException("The write should have refused stale history with a clear message.");
    }

    private static void Need(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }
}
