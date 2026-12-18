using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using ProPig.Habits;

internal static partial class QuickLauncherChecks
{
    private static void CheckDuo(string root)
    {
        using var stream = Application.GetResourceStream(new Uri(
            "pack://application:,,,/ProPig.Habits;component/Assets/Launcher/geuttun-wave.png"))!.Stream;
        var art = GeuttunDeckArtwork.Import(stream);
        var a = new GeuttunDeckKey("자료", "web", FirstUrl, "#245544", "globe", art);
        var b = a with { Title = "업무", Target = SecondUrl };
        DeckMatch Match(string page, string profile) => new()
        {
            PageId = page, PageName = page, ProfileId = profile, Title = a.Title,
            Key = a, Detail = "", SearchText = ""
        };
        var same = new[] { Match("home", "a"), Match("home", "a"), Match("web", "a"), Match("home", "b") };
        ProgramLibrary.Classify(same);
        Check(same.Select(m => m.Duplicate).SequenceEqual([true, true, false, false]),
            "Only duplicates within a deck page need review.");
        ProgramLibrary.Classify(same.Skip(1));
        Check(same.Skip(1).All(m => !m.Duplicate), "Reclassification clears stale badges.");

        var deck = new GeuttunDeckStore(root, Owner, GeuttunDeckKind.XL);
        var page = deck.AddPage("업무").ActivePageId;
        deck.SetKey(page, 1, a);
        deck.SetKey(page, 2, b);
        var profile = deck.ActiveProfile(deck.Read());
        var state = deck.CreateGroup(profile, page, new Dictionary<int, GeuttunDeckKey?> { [1] = a, [2] = b });
        var group = state.Pages.Single(p => p.Id == page).Keys[1].Target;
        var copied = deck.ArrangePage(deck.BeginPageEdit(state), page, 0);
        var clone = copied.Pages.Single(p => p.Id == copied.ActivePageId);
        Check(clone.Id != page && clone.Keys[1].Target != group &&
            copied.Pages.Single(p => p.Id == clone.Keys[1].Target).Keys.Values.Contains(a),
            "New page owns independent key folders and keeps the artwork.");
        var moved = deck.ArrangePage(deck.BeginPageEdit(copied), clone.Id, -1);
        Check(moved.Pages.FindIndex(p => p.Id == clone.Id) < moved.Pages.FindIndex(p => p.Id == page), "Page reorder.");
        var undone = deck.ApplyHistory(false, moved)!.Value.State;
        Check(undone.Pages.FindIndex(p => p.Id == clone.Id) > undone.Pages.FindIndex(p => p.Id == page), "Undo reorder.");
        var copy = deck.ArrangeProfile(deck.ProfileRevision, profile, 0);
        Check(deck.ActiveProfile(copy) != profile && copy.Pages.Any(p => p.Keys.Values.Contains(a)), "Profile clone.");
        var stamp = deck.BackupNow();
        var backup = deck.ListSnapshots().First(s => s.SavedAt == stamp);
        var restored = deck.RestoreSnapshot(backup, backup.ProfileId);
        Check(restored.Pages.Any(p => p.Keys.Values.Contains(a)), "Deck backup preserves character art.");
        var first = Path.Combine(root, "old.txt");
        var last = Path.Combine(root, "new.txt");
        File.WriteAllText(first, "old");
        File.WriteAllText(last, "new");
        var file = a with { Action = "file", Target = first };
        var picks = GeuttunQuickAdd.Repairs(new Dictionary<int,GeuttunDeckKey>
            { [0] = file, [1] = b, [2] = file with { Title = "다른 이름" } }, 2, file with { Target = last, Image = null });
        Check(picks.Length == 2 && picks[0].Slot == 2 && picks[0].Value?.Title == "다른 이름" &&
            picks.All(p => p.Value?.Target == last && p.Value.Image == art), "Batch repair preserves each caption and art.");

        var launcher = deck.LinkedLauncher;
        var run = launcher.SetButtonCount(0, 8);
        run = launcher.AddAt(run.Revision, 0, "자료", [new("자료", "web", FirstUrl)]);
        var id = run.Groups.Single().Id;
        run = launcher.EditItem(run.Revision, id, 0, new("연결 변경", "web", SecondUrl), renameButton: true);
        Check(run.Groups.Single().Id == id && run.Groups.Single().Name == "연결 변경", "Linked name keeps group ID.");
        run = launcher.AddAt(run.Revision, 1, "메모", [new("메모", "file", first)]);
        run = launcher.AddAt(run.Revision, 2, "글", [new("글", "file", first)]);
        File.Delete(first);
        var row = run.Groups.Single(g => g.Slot == 1);
        var old = run.Revision;
        var previousBackups = launcher.BackupDates();
        run = launcher.EditItem(run.Revision, row.Id, 0, row.Items[0] with { Target = last }, repairMatches: true);
        Check(run.Groups.Count(g => g.Items.Single().Target == last) == 2, "Repair shared path across buttons.");
        Check(launcher.BackupDates().Except(previousBackups).Any(), "Always back up before a multi-button repair.");
        Reject(() => launcher.EditItem(old, row.Id, 0, row.Items[0]));
        var saved = launcher.BackupNow();
        var savedProfile = launcher.BackupProfiles(saved).Single(p => p.Id == run.ActiveProfileId);
        var recovered = launcher.RestoreBackup(run.Revision, saved, savedProfile.Id);
        Check(recovered.ActiveProfileId != run.ActiveProfileId && recovered.Groups.Count == 3,
            "Restore into a separate launcher profile.");
        Reject(() => DuoShortcutEditor.Validate(a, " ", FirstUrl));
        Reject(() => DuoShortcutEditor.Validate(a, "금지", "javascript:alert(1)"));
        var host = new Window { Width = 620, Height = 530, ShowInTaskbar = false };
        host.Show();
        try
        {
            Pump();
            var result = DuoModal(() => DuoShortcutEditor.Show(host, a, "그뚠뎃 · 2번", true, () => true, null), dialog =>
            {
                Find<TextBox>(dialog, "DuoName").Text = "자료 변경";
                Find<TextBox>(dialog, "DuoTarget").Text = "example.test";
                Find<CheckBox>(dialog, "DuoConnect").IsChecked = true;
                dialog.UpdateLayout();
                GeuttunDeckEditorFlowChecks.Capture(dialog, "duo-edit.png");
                Click(Find<Button>(dialog, "DuoSave"));
            });
            Check(result is { Connect: true, Key.Title: "자료 변경", Key.Target: "https://example.test/" } &&
                result.Key.Image == art, "Shared dialog commits one normalized draft with original image.");
            var cancelled = DuoModal(() => DuoShortcutEditor.Show(host, file, "그뚠런처 · 2번", false, () => true, null), dialog =>
            {
                GeuttunDeckEditorFlowChecks.Capture(dialog, "duo-launcher.png");
                Click(Find<Button>(dialog, "DuoCancel"));
            });
            Check(cancelled == null, "Cancel discards the draft.");
            var selected = DuoModal(() => DuoOverview.Show(host, false,
                [new("a", "웹앱", "키 27개", true, [a,b]), new("b", "도구", "키 10개", false, [b])], 16), dialog =>
            {
                GeuttunDeckEditorFlowChecks.Capture(dialog, "duo-pages.png");
                Click(Find<Button>(dialog, "DuoDown-a"));
            });
            Check(selected is { Id: "a", Move: 1 }, "Overview passes the intended page and direction.");
            CheckDuoShortcuts(root,host,a);
        }
        finally { host.Close(); }
    }

    private static void CheckDuoShortcuts(string root, Window host, GeuttunDeckKey key)
    {
        var deck = new GeuttunDeckStore(root, "duo-shortcuts", GeuttunDeckKind.XL);
        var page = deck.AddPage("작업").ActivePageId;
        deck.SetKey(page, 1, key);
        int launches = 0;
        var view = new GeuttunDeckView(deck, () => true, _ => launches++, new GeuttunDeckLauncher(start: _ => launches++),
            () => null, _ => { });
        host.Content = view;
        host.Activate();
        Pump();
        void Edit(Button button, string? name, bool connect = false)
        {
            Check(button.Focus(), "Editing requires focused button.");
            var handled = DuoModal(() => GeuttunDeckInspectorChecks.SendKey(button, Key.F2, ModifierKeys.Shift), dialog =>
            {
                if (name != null) Find<TextBox>(dialog, "DuoName").Text = name;
                if (connect) Find<CheckBox>(dialog, "DuoConnect").IsChecked = true;
                Find<TextBox>(dialog, "DuoTarget").Text = SecondUrl;
                Click(Find<Button>(dialog, "DuoSave"));
            });
            Check(handled, "Shift+F2 must consume the gesture.");
            Pump();
        }
        Edit((Button)((UniformGrid)view.FindName("Keys")).Children[1], "공용 자료");
        Check(deck.Read().Pages.Single(p => p.Id == page).Keys[1] == (key with { Title = "공용 자료", Target = SecondUrl }),
            "Deck shortcut writes back to the original key.");
        var launcher = deck.LinkedLauncher;
        var group = launcher.AddAt(0, 0, "바로가기", [new("본문", "web", FirstUrl)]).Groups.Single();
        using var dock = new QuickLauncherView(launcher, () => true, _ => launches++,
            readClipboard: () => null, writeClipboard: _ => { });
        host.Content = dock;
        Pump();
        Edit(Find<Button>(dock, "QuickLauncherRun-" + group.Id), null);
        var result = launcher.Read().Groups.Single();
        Check(result.Name == "바로가기" && result.Items[0].Title == "본문" && result.Items[0].Target == SecondUrl &&
            launches == 0, "Changing only the launch target preserves the item title and never launches.");
        var second = new Window { Content = view, Width = 850, Height = 580, ShowInTaskbar = false };
        try
        {
            second.Show();
            second.Activate();
            Pump();
            view.FindLauncher = () => dock;
            Button Slot() => (Button)((UniformGrid)view.FindName("Keys")).Children[1];
            GeuttunDeckKey ReadKey() => deck.Read().Pages.Single(p => p.Id == page).Keys[1];
            Edit(Slot(), null, connect: true);
            Until(() => ReadKey().Action == GeuttunDeckActions.LauncherGroup);
            var linked = ReadKey();
            Check(linked.Image == key.Image && launcher.Read().Groups.Count == 1, "Reuse the launcher button and retain the deck portrait.");
            var match = ProgramLibrary.Index(launcher.Read()).Single();
            match.SharedEdit = true;
            DuoModal(() => { dock.FromFinder(match, true); return true; }, dialog =>
            {
                Find<TextBox>(dialog, "DuoName").Text = "공유 버튼";
                Find<TextBox>(dialog, "DuoTarget").Text = FirstUrl;
                Click(Find<Button>(dialog, "DuoSave"));
            });
            Until(() => AutomationProperties.GetName(Slot()).Contains("공유 버튼"));
            Check(launcher.Read().Groups.Single().Items[0].Target == FirstUrl && ReadKey() == linked,
                "A linked edit refreshes the visible deck without overwriting its saved character.");
            second.Activate();
            var menu = Slot().ContextMenu!;
            menu.PlacementTarget = Slot();
            menu.IsOpen = true;
            Pump();
            var detach = menu.Items.OfType<MenuItem>().Single(i => AutomationProperties.GetAutomationId(i) == "DeckDetachShortcut");
            menu.IsOpen = false;
            detach.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, detach));
            Pump();
            Check(ReadKey() is { Title: "공유 버튼", Action: "web", Target: FirstUrl } && ReadKey().Image == key.Image,
                "Detach adopts the current target but keeps the existing image.");
            Slot().Focus();
            Check(GeuttunDeckInspectorChecks.SendKey(Slot(), Key.Z, ModifierKeys.Control) && ReadKey() == linked &&
                launches == 0, "Undo restores the live link with no accidental launch.");
        }
        finally { second.Close(); host.Content = null; }
    }

    private static T DuoModal<T>(Func<T> show, Action<ProPigWindow> act)
    {
        Exception? failure = null;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(130) };
        bool acted = false;
        var end = DateTime.UtcNow.AddSeconds(7);
        timer.Tick += (_, _) =>
        {
            var dialog = Application.Current.Windows.OfType<ProPigWindow>().FirstOrDefault(w => w.IsVisible);
            if (dialog == null) return;
            try
            {
                if (DateTime.UtcNow > end) throw new TimeoutException("Duo dialog failed to accept changes.");
                if (acted) return;
                acted = true;
                dialog.UpdateLayout();
                act(dialog);
            }
            catch (Exception error) { failure = error; dialog.Close(); }
        };
        timer.Start();
        try
        {
            var value = show();
            if (failure != null) throw new InvalidOperationException("Duo modal check failed.", failure);
            Check(acted, "Duo dialog opened.");
            return value;
        }
        finally { timer.Stop(); }
    }
}
