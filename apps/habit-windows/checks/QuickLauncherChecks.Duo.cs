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
        CheckDeckActions(root, a, b);
        CheckLauncherPrivacy(root);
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

    private static void CheckDeckActions(string root,GeuttunDeckKey a,GeuttunDeckKey b)
    {
        var deck = new GeuttunDeckStore(root,"actions-local",GeuttunDeckKind.XL);
        var next = deck.AddPage("정리").ActivePageId;
        deck.SetKey(next,3,b);
        var from = deck.AddPage("보관").ActivePageId;
        var state = deck.SetKey(from,0,a);
        var owner = deck.ActiveProfile(state);
        var launcher = deck.LinkedLauncher;
        var matches = DeckMatch.Index(state,_=>false,new Dictionary<string,LauncherGroupChoice>(),true,true);
        ProgramLibrary.Classify(matches);
        DuoUseHistory.Mark(launcher.FilePath,a);
        DuoUseHistory.Mark(launcher.FilePath,a);
        DuoUseHistory.Mark(launcher.FilePath,b);
        Check(DuoUseHistory.List(launcher.FilePath,matches,true).First().Key==a &&
            DuoUseHistory.List(launcher.FilePath,matches,false).First().Key==b &&
            DuoUseHistory.List("different",matches,false).Length==0,"Recent and frequent are independent per account.");
        DuoUseHistory.Clear(launcher.FilePath);
        Check(DuoUseHistory.List(launcher.FilePath,matches,false).Length==0,"History can be forgotten.");
        var pinned = a with {ButtonLocked=true};
        deck.SetKey(from,0,pinned,a);
        Reject(()=>deck.SetKey(from,0,null));
        Reject(()=>deck.SetKey(from,0,b));
        Reject(()=>deck.PlaceKeyInVacancy(owner,from,0,pinned,next,1,switchPage:true));
        Check(deck.Read().ActivePageId==from && deck.Read().Pages.Single(p=>p.Id==from).Keys[0]==pinned,"Locked move is atomic.");
        deck.SetKey(from,0,a,pinned);
        Reject(()=>deck.PlaceKeyInVacancy(owner,from,0,a,next,3,switchPage:true));
        state=deck.PlaceKeyInVacancy(owner,from,0,a,next,1,switchPage:true);
        Check(state.ActivePageId==next && !state.Pages.Single(p=>p.Id==from).Keys.ContainsKey(0) &&
            state.Pages.Single(p=>p.Id==next).Keys[1]==a,"Move across pages chooses the requested vacancy without replacing its neighbour.");
        state=deck.ApplyHistory(false,state)!.Value.State;
        Check(state.ActivePageId==from && state.Pages.Single(p=>p.Id==from).Keys[0]==a,"Undo restores the source page.");
        state=deck.PlaceKeyInVacancy(owner,from,0,a,next,2,copy:true,switchPage:true);
        Check(state.Pages.Single(p=>p.Id==from).Keys[0]==a,"Page Ctrl-drag keeps the original.");
        var look=new DeckLook(2,3,1,14);
        state=deck.ApplySlotChanges(owner,next,[new(2,a,a with {Look=look}),new(3,b,b with {Look=look})]);
        var keys=deck.Read().Pages.Single(p=>p.Id==next).Keys;
        Check(keys[2]==(a with {Look=look}) && keys[3]==(b with {Look=look}),"Batch styling preserves both original images and actions.");
        keys=deck.ApplyHistory(false,state)!.Value.State.Pages.Single(p=>p.Id==next).Keys;
        Check(keys[2]==a && keys[3]==b,"One undo restores all styles.");
        var run=launcher.AddAt(0,0,"자료",[new("웹","web",FirstUrl)]);
        var id=run.Groups[0].Id;
        run=launcher.LockButton(run.Revision,id,true);
        Reject(()=>launcher.EditItem(run.Revision,id,0,new("바꾸기","web",SecondUrl)));
        Check(launcher.Read().Groups[0].Items[0].Target==FirstUrl,"Launcher guard protects both linked and direct edits.");
        launcher.LockButton(run.Revision,id,false);
        Check(!launcher.Read().Groups[0].ButtonLocked,"Launcher guard can be released.");
        Dictionary<string,bool> active=new() {["one"]=false,["two"]=true};
        Check(LauncherActivity.Resolve("one",false,active,"one")==LauncherSignal.Foreground &&
            LauncherActivity.Resolve("two",false,active,"one")==LauncherSignal.Minimized &&
            LauncherActivity.Resolve("closed",false,active)==LauncherSignal.Normal &&
            LauncherActivity.Resolve("missing",true,active)==LauncherSignal.Disconnected,"Running, minimized, missing and idle are distinct.");
        var host=LauncherTools.Dialog("가림 검사",360,240);
        host.Content=new TextBox {Text="보존 대상"};
        try
        {
            host.Show();
            Pump();
            DuoPrivacy.Current.Hide();
            Pump();
            Check(host.Template.FindName("PrivacyShade",host) is Border { IsVisible:true } && !((TextBox)host.Content).IsVisible,
                "Privacy covers a live editor.");
            DuoPrivacy.Reveal.Execute(null);
            Pump();
            Check(host.Content is TextBox { IsVisible:true,Text:"보존 대상" },"Revealing preserves an open draft.");
        }
        finally { DuoPrivacy.Reveal.Execute(null); host.Close(); }
        CheckDeckGestures(deck,a,from,next);
        Console.WriteLine("PASS Session ranking, deck & launcher locks, cross-page drop, batch styles, window signals and privacy");
    }

    private static void CheckLauncherPrivacy(string root)
    {
        var store = new QuickLauncherStore(root, "duo-privacy");
        var group = store.AddAt(0, 0, "검사용", [Web(FirstUrl)]).Groups.Single();
        var before = File.ReadAllBytes(store.FilePath);
        int launches = 0;
        using var dock = new QuickLauncherView(store, () => true, _ => launches++,
            readClipboard: () => null, writeClipboard: _ => { })
        {
            PreviewExternal = title => { launches++; return title; }
        };
        var host = new ProPigWindow("Launcher privacy", 310, 400, "그뚠 런처") { ShowInTaskbar = false };
        host.UseLauncherDock();
        host.UseWidgetFrame();
        dock.ConfigureDock(dock.SetDockFolded, () => { }, () => { }, () => { }, () => { }, _ => { }, extent: host.SetLauncherExtent);
        host.Content = dock;
        try
        {
            host.Show();
            Until(() => Locate<ButtonBase>(dock, "QuickLauncherEmpty-2")?.IsVisible == true);
            Click(Find<ButtonBase>(dock, "QuickLauncherEmpty-2"));
            var sheet = Manager(dock, "QuickLauncherInput");
            var input = Find<TextBox>(sheet, "QuickLauncherInput");
            input.Text = SecondUrl;
            Pump();
            var dockSize = host.RenderSize;
            var sheetSize = sheet.RenderSize;
            var run = Find<ButtonBase>(dock, "QuickLauncherRun-" + group.Id);
            foreach (var revealFrom in new Window[] { sheet, host })
            {
                DuoPrivacy.Current.Hide();
                Pump();
                foreach (var window in new Window[] { host, sheet })
                    Check(window.Template.FindName("LauncherContent", window) is FrameworkElement
                            { Opacity: 0, IsEnabled: false, IsHitTestVisible: false } &&
                        window.Template.FindName("PrivacyShade", window) is Border { IsVisible: true },
                        "Privacy masks the dock and its independent sheet, blocking both keyboard and pointer input.");
                Click(run); // Also exercise the command guard when a routed click bypasses hit testing.
                Check(launches == 0 && !run.IsEnabled && !input.IsEnabled && !input.IsHitTestVisible &&
                    dock.IsVisible && ReferenceEquals(dock.ManagerWindow, sheet) &&
                    host.RenderSize == dockSize && sheet.RenderSize == sheetSize,
                    "Privacy keeps the dock session, editor and window sizes intact without dispatching a shortcut.");
                var reveal = Find<Button>(revealFrom, "LauncherPrivacyOff");
                Check(reveal.IsVisible && reveal.IsEnabled, "Either launcher surface can reveal the app.");
                reveal.Command.Execute(null);
                Pump();
                Check(!DuoPrivacy.Current.Active && run.IsEnabled && input.IsEnabled && input.IsHitTestVisible &&
                    ReferenceEquals(input, Find<TextBox>(sheet, "QuickLauncherInput")) && input.Text == SecondUrl &&
                    host.RenderSize == dockSize && sheet.RenderSize == sheetSize && before.SequenceEqual(File.ReadAllBytes(store.FilePath)),
                    "Revealing restores the same unsaved draft and never rewrites the profile.");
            }
        }
        finally { DuoPrivacy.Reveal.Execute(null); dock.ManagerWindow?.Close(); host.Close(); }
        Console.WriteLine("PASS Launcher dock and sheet privacy, input guards, draft and profile preservation");
    }

    private static void CheckDeckGestures(GeuttunDeckStore store,GeuttunDeckKey key,string target,string origin)
    {
        int launches=0;
        var deck=new GeuttunDeckView(store,()=>true,_=>launches++,new GeuttunDeckLauncher(start:_=>launches++),()=>null,_=>{});
        var window=new Window { Content=deck,Width=1170,Height=600,ShowInTaskbar=false };
        try
        {
            window.Show();
            window.Activate();
            Pump();
            var owner=store.LinkedLauncher.FilePath;
            DuoUseHistory.Mark(owner,key);
            deck.QuickSearch();
            var popup=(Popup)deck.FindName("FinderPopup");
            Until(()=>popup.Child is DeckFinder {IsLoaded:true});
            var finder=(DeckFinder)popup.Child;
            Until(()=>((Button)finder.FindName("Scope")).IsEnabled);
            Click((Button)finder.FindName("Recent"));
            Pump();
            var list=(ListBox)finder.FindName("Results");
            Check(list.Items.Count==1 && ((DeckMatch)list.Items[0]).Key?.Target==key.Target,"Recent results have one row per target.");
            GeuttunDeckEditorFlowChecks.Capture(finder,"actions-search.png");
            Click((Button)finder.FindName("ClearRecent"));
            Click((Button)finder.FindName("Dismiss"));
            Pump();
            var grid=(UniformGrid)deck.FindName("Keys");
            var menu=((Button)grid.Children[2]).ContextMenu!;
            menu.PlacementTarget=(Button)grid.Children[2];
            menu.IsOpen=true;
            Pump();
            var style=menu.Items.OfType<MenuItem>().Single(i=>AutomationProperties.GetAutomationId(i)=="DeckStyle");
            menu.IsOpen=false;
            DuoModal(()=>{style.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent,style));return true;},dialog=>
            {
                GeuttunDeckEditorFlowChecks.Capture(dialog,"actions-style.png");
                Click(Find<Button>(dialog,"DeckStyleApply"));
            });
            Pump();
            var styled=store.Read().Pages.Single(p=>p.Id==origin).Keys[2];
            Check(styled.Look!=null && key.Image==styled.Image,"Right-click style preserves the character.");
            var body=(Grid)deck.FindName("DeckBody");
            var chip=Find<Button>(deck,"GeuttunXLPage-"+target);
            Check(chip.IsVisible,"Target tab is visible.");
            deck.DragKey(2,data=>
            {
                Check(Drag(chip,data,DragDrop.DragOverEvent,DragDropEffects.Move)==DragDropEffects.Move,"Tab accepts the internal drag.");
                Until(()=>body.Children.Count>1);
                Check(store.Read().ActivePageId==origin,"Hover alone never persists a page change.");
                return DragDropEffects.None;
            });
            Check(body.Children.Count==1 && store.Read().ActivePageId==origin,"Canceled drag clears the preview.");
            deck.DragKey(2,data=>
            {
                Drag(chip,data,DragDrop.DragOverEvent,DragDropEffects.Move);
                Until(()=>body.Children.Count>1);
                window.UpdateLayout();
                GeuttunDeckEditorFlowChecks.Capture(deck,"actions-page.png");
                var cells=(UniformGrid)body.Children[1];
                Check(Drag(cells.Children[0],data,DragDrop.DropEvent,DragDropEffects.Move)==DragDropEffects.None,"Occupied cell refuses the drop.");
                return Drag(cells.Children[1],data,DragDrop.DropEvent,DragDropEffects.Move);
            });
            Until(()=>store.Read().ActivePageId==target);
            Check(store.Read().Pages.Single(p=>p.Id==target).Keys[1]==styled && launches==0,"Page drag is a single safe move with no launch.");
            Console.WriteLine("PASS Quick search, right-click styling and WPF page tab drag cancel / exact destination");
        }
        finally { window.Close(); }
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
