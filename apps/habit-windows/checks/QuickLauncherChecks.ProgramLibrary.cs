using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using ProPig.Habits;

internal static partial class QuickLauncherChecks
{
    private static void CheckProgramLibrary(string root)
    {
        var legacy = new GeuttunDeckStore(root, Owner, GeuttunDeckKind.XL, widgetCatalog: LegacyWidgetFixtures.Catalog);
        var page = legacy.AddPage("업무").ActivePageId;
        var store = new GeuttunDeckStore(root, Owner, GeuttunDeckKind.XL);
        void CheckLegacy()
        {
            Check(legacy.Read().Pages.SelectMany(p => p.Keys.Values).Count(k => k.Action == "widget") == 7 &&
                !store.Read().Pages.SelectMany(p => p.Keys.Values).Any(k => k.Action == "widget"),
                "The same seven older widget bindings must remain on disk only.");
        }
        var doc = Path.Combine(root, "notes.txt");
        File.WriteAllText(doc, "fixture");
        using var stream = Application.GetResourceStream(new Uri(
            "pack://application:,,,/ProPig.Habits;component/Assets/Launcher/geuttun-wave.png"))!.Stream;
        var picture = GeuttunDeckArtwork.Import(stream);
        var original = new GeuttunDeckKey("자료 보관", "web", FirstUrl, "#245544", "folder", picture);
        store.SetKey(page, 1, original);
        var launcher = store.LinkedLauncher;
        var state = launcher.SetButtonCount(0, 8);
        state = launcher.AddAt(state.Revision, 0, "자료실", [new("자료 보관", "web", FirstUrl), new("문서", "file", doc)]);
        var id = state.Groups.Single().Id;
        File.Delete(doc);
        int runs = 0;
        bool active = true;
        IDataObject? data = null;
        using var dock = new QuickLauncherView(launcher, () => active, _ => runs++,
            readClipboard: () => data, writeClipboard: value => data = value);
        var deck = new GeuttunDeckView(store, () => active, _ => runs++, new GeuttunDeckLauncher(start: _ => runs++),
            () => data, value => data = value);
        var a = new Window { Content = deck, Width = 880, Height = 560, ShowInTaskbar = false };
        var b = new Window { Content = dock, Width = 580, Height = 640, ShowInTaskbar = false, WindowStyle = WindowStyle.None };
        Button Slot(int i) => (Button)((UniformGrid)deck.FindName("Keys")).Children[i];
        ButtonBase Tile(string suffix) => Find<ButtonBase>(dock, "QuickLauncher" + suffix);
        GeuttunDeckKey? KeyAt(int i) => store.Read().Pages.Single(p => p.Id == page).Keys.GetValueOrDefault(i);
        LauncherGroup? Group(int i) => launcher.Read().Groups.FirstOrDefault(g => g.Slot == i);
        void CopyToLauncher()
        {
            a.Activate();
            Pump();
            Check(Slot(1).Focus() && ApplicationCommands.Copy.CanExecute(null, Slot(1)), "Focus and copy XL key.");
            ApplicationCommands.Copy.Execute(null, Slot(1));
            Check(data?.GetDataPresent(ProgramTransfer.DeckFormat, false) == true &&
                !data.GetDataPresent(DataFormats.UnicodeText) && !data.GetDataPresent(DataFormats.FileDrop), "Opaque cross-view ticket.");
        }
        DragDropEffects CopyDrag(ButtonBase button, IDataObject payload, RoutedEvent route)
        {
            var e = (DragEventArgs)DragArgs.Invoke([payload, DragDropKeyStates.LeftMouseButton | DragDropKeyStates.ControlKey,
                DragDropEffects.Move | DragDropEffects.Copy, button, new Point(5, 5)]);
            e.RoutedEvent = route;
            button.RaiseEvent(e);
            return e.Effects;
        }

        try
        {
            a.Show(); b.Show(); Pump();
            CopyToLauncher();
            var other = new QuickLauncherStore(root, "other");
            Reject(() => ProgramTransfer.Resolve(data!, ProgramTransfer.DeckFormat, other));
            b.Activate(); Pump();
            Click(Tile("Empty-3")); Pump();
            Check(Keyboard.FocusedElement is TextBox launcherVacancy &&
                GeuttunDeckInspectorChecks.SendKey(launcherVacancy, Key.V, ModifierKeys.Control),
                "Paste onto a precise launcher cell after clicking it.");
            Until(() => Group(2) != null);
            var copy = Group(2)!;
            Check(copy.Items.Single().DeckImage?.Text == picture, "The launcher file keeps the embedded key image.");
            if (!SystemParameters.HighContrast)
                Until(() => Descendants(Tile("Run-" + copy.Id)).OfType<Image>().Any(i => i.Source == GeuttunDeckArtwork.Preview(picture)));
            var export = Path.Combine(root, "program" + QuickLauncherStore.ProfileExtension);
            launcher.ExportProfile(export, launcher.Read().Revision, QuickLauncherSkins.DefaultMascot, () => true);
            Check(QuickLauncherStore.InspectProfile(export).Groups.Single(g => g.Slot == 2).Items.Single().ValidImage?.Text == picture,
                "The exported profile preserves valid button artwork.");
            var broken = copy.Items.Single() with { DeckImage = new(null, "42") };
            Check(ProgramTransfer.AsKey(state.ActiveProfileId, copy with { Items = [broken] }).Image == null,
                "Unsupported optional art never leaves the launcher.");
            Check(copy.Items.Single() is { Title: "자료 보관", Target: FirstUrl, Icon: "folder" } && Group(1) == null,
                "Key name, icon, URL and destination survive.");
            Check(dock.HandleTransferKey(Key.V, Tile("Run-" + id)) && Group(0)!.Items.Count == 2, "No replacement on occupied group.");
            Check(dock.HandleTransferKey(Key.C, Tile("Run-" + copy.Id)), "Copy back a single program.");
            a.Activate(); Pump();
            Check(Slot(4).Focus(), "Focus the vacant deck slot.");
            Click(Slot(4)); Pump();
            Check(deck.QuickAdd?.IsOpen == true && Keyboard.FocusedElement is Button vacancyAction &&
                deck.QuickAdd.Child.IsKeyboardFocusWithin && GeuttunDeckInspectorChecks.SendKey(vacancyAction, Key.V, ModifierKeys.Control),
                "Clicking a vacant key then pressing Ctrl+V accepts a launcher button in quick add.");
            Until(() => KeyAt(4)?.Target == FirstUrl);
            Check(KeyAt(4)?.Image == picture, "The same artwork returns from the launcher.");
            CheckLegacy();
            if (deck.IsEditing) { Click((Button)deck.FindName("Edit")); Pump(); }
            a.Activate(); Pump();
            Check(Slot(4).Focus() && GeuttunDeckInspectorChecks.SendKey(Slot(4), Key.Z, ModifierKeys.Control),
                "Ctrl+Z after pasting a launcher button.");
            Until(() => KeyAt(4) == null);
            CheckLegacy();
            Check(GeuttunDeckInspectorChecks.SendKey(Slot(4), Key.Y, ModifierKeys.Control), "Ctrl+Y replays the copy.");
            Until(() => KeyAt(4)?.Image == picture);
            CheckLegacy();
            Console.WriteLine("PASS copied artwork: visible tile, reopened profile, portable copy and Ctrl+Z/Y preserve all seven hidden bindings.");
            Check(dock.HandleTransferKey(Key.C, Tile("Run-" + id)), "Copy a group as a reference.");
            deck.RegisterFrom(1, () => data).GetAwaiter().GetResult();
            Check(KeyAt(1) == original, "Occupied XL key is protected.");
            deck.RegisterFrom(7, () => data).GetAwaiter().GetResult();
            Until(() => KeyAt(7)?.Target == state.ActiveProfileId + "/" + id);
            Check(KeyAt(7)?.Action == "launcher-group", "A copied group stays linked.");
            Console.WriteLine("PASS program transfer: opaque ticket, account guard, exact slots, icon, occupied cells and group link.");

            b.Activate(); Pump();
            Click(CharacterHandle(dock));
            var sheet = Manager(dock, "QuickLauncherFind");
            GeuttunDeckEditorFlowChecks.Capture(sheet, "launcher-program-entry.png");
            Click(Find<Button>(sheet, "QuickLauncherFind"));
            Until(() => dock.ProgramFinder?.Child is DeckFinder { IsLoaded: true });
            var finder = (DeckFinder)dock.ProgramFinder!.Child;
            var results = (ListBox)finder.FindName("Results");
            var input = (TextBox)finder.FindName("Query");
            var saved = File.ReadAllBytes(launcher.FilePath);
            var privateStore = new GeuttunShelfStore(launcher.LinkedDeck.FilePath);
            var pinned = new ShelfText(Guid.NewGuid(), "작업을 시작할게요.", DateTimeOffset.UtcNow, true, "인사");
            var recent = new ShelfText(Guid.NewGuid(), "보관함 검색에 없는 문구", DateTimeOffset.UtcNow);
            privateStore.Update(s => s with { Texts = [pinned, recent] });
            var includeShelf = (Button)finder.FindName("IncludeShelf");
            Check(!results.Items.OfType<DeckMatch>().Any(m => m.ShelfEntry.HasValue), "Search opens without private contents");
            Click(includeShelf);
            Until(() => results.Items.OfType<DeckMatch>().Any(m => m.ShelfEntry.HasValue));
            input.Text = "#인사"; Pump();
            Check(results.Items.Count == 1 && results.Items.OfType<DeckMatch>().Single().ShelfEntry?.Id == pinned.Id &&
                !((Button)finder.FindName("Change")).IsVisible, "Search reveals only the pinned phrase and cannot run it");
            GeuttunDeckEditorFlowChecks.Capture(finder, "launcher-shelf-search.png");
            input.Text = recent.Text; Pump();
            Check(results.Items.Count == 0, "Recent clipboard text is never indexed");
            input.Clear();
            Click(includeShelf);
            Check(!results.Items.OfType<DeckMatch>().Any(m => m.ShelfEntry.HasValue), "Remove all private hits on toggle");
            Click((Button)finder.FindName("Review"));
            Until(() => results.Items.OfType<DeckMatch>().Count(m => m.Missing) == 1);
            Check(results.Items.OfType<DeckMatch>().Count(m => m.Duplicate) == 2, "Duplicates include group members.");
            results.SelectedItem = results.Items.OfType<DeckMatch>().Single(m => m.Missing);
            Check((string)((Button)finder.FindName("Change")).Content == "다시 연결", "Missing item presents the repair command");
            GeuttunDeckEditorFlowChecks.Capture(finder, "launcher-program-review.png");
            input.Text = "ㅈㄹㅂㄱ #3"; Pump();
            Check(results.Items.Count == 1 && GeuttunDeckInspectorChecks.SendKey(input, Key.D, ModifierKeys.Control),
                "Korean initials and absolute slot narrow the favorite.");
            Click((Button)finder.FindName("Favorites"));
            input.Clear(); Pump();
            Check(results.Items.Count == 2 && new ProgramLibrary(other).Read().Count == 0 &&
                new ProgramLibrary(launcher).Read().Single().Length == 64, "Only this account shares the star across duplicates.");
            Click((Button)finder.FindName("Locate"));
            Until(() => dock.ProgramFinder == null);
            Check(File.ReadAllBytes(launcher.FilePath).SequenceEqual(saved), "Review, star and locate do not rewrite launcher data.");
            Check(GeuttunDeckInspectorChecks.SendKey(Tile("Run-" + id), Key.K, ModifierKeys.Control), "Ctrl+K from a dock button.");
            Until(() => dock.ProgramFinder?.Child is DeckFinder { IsLoaded: true });
            var reopened = (DeckFinder)dock.ProgramFinder!.Child;
            var search = (TextBox)reopened.FindName("Query");
            search.Text = "문서"; Pump();
            Check(GeuttunDeckInspectorChecks.SendKey(search, Key.F2), "F2 on a search result.");
            _ = Manager(dock, "QuickLauncherItemEdit-" + id + "-1");
            CloseManager(dock);
            Check(runs == 0 && File.ReadAllBytes(launcher.FilePath).SequenceEqual(saved), "Open the matching group for repair without running it.");
            a.Activate(); Pump();
            Click((Button)deck.FindName("FindKey")); Pump();
            var shared = (DeckFinder)((Popup)deck.FindName("FinderPopup")).Child;
            Click((Button)shared.FindName("Favorites"));
            var favorites = (ListBox)shared.FindName("Results");
            Until(() => favorites.Items.Count == 2);
            Check(favorites.Items.OfType<DeckMatch>().All(m => m.Key?.Target == FirstUrl && m.Favorite), "Deck and launcher share stars.");
            GeuttunDeckEditorFlowChecks.Capture(shared, "deck-program-stars.png");
            Click((Button)shared.FindName("Dismiss")); Pump();
            Console.WriteLine("PASS program finder: initials, duplicates, missing local document, account-scoped favorites and non-launching locate.");

            Click((Button)deck.FindName("Edit")); Pump();
            deck.DragKey(1, payload =>
            {
                Check(CopyDrag(Slot(4), payload, DragDrop.PreviewDragOverEvent) == DragDropEffects.None, "Ctrl-drag protects occupied XL cell.");
                return CopyDrag(Slot(6), payload, DragDrop.PreviewDropEvent);
            });
            Until(() => KeyAt(6) == original);
            Check(KeyAt(1) == original, "Ctrl-drag preserves XL source.");
            b.Activate(); Pump();
            dock.DragGroup(copy.Id, payload =>
            {
                Check(CopyDrag(Tile("Run-" + id), payload, DragDrop.DragOverEvent) == DragDropEffects.None,
                    "Ctrl-drag cannot merge into occupied group.");
                return CopyDrag(Tile("Empty-4"), payload, DragDrop.DropEvent);
            });
            Until(() => Group(3) != null);
            Check(Group(2)!.Id == copy.Id && Group(3)!.Id != copy.Id && Group(3)!.Items.Single() == copy.Items.Single(), "Launcher Ctrl-drag clones only.");
            Check(dock.HandleTransferKey(Key.Z, Tile("Run-" + copy.Id)), "Ctrl+Z after copying.");
            Until(() => Group(3) == null);
            dock.DragGroup(copy.Id, payload => Drag(Tile("Empty-4"), payload, DragDrop.DropEvent, DragDropEffects.Move));
            Until(() => Group(2) == null && Group(3)?.Id == copy.Id);
            Check(dock.HandleTransferKey(Key.Z, Tile("Run-" + copy.Id)), "Undo a non-copy drag.");
            Until(() => Group(2)?.Id == copy.Id && Group(3) == null);
            var exe = Path.Combine(root, "one.exe");
            var exe2 = Path.Combine(root, "two.exe");
            File.Copy(Path.Combine(AppContext.BaseDirectory, "ProPig.WidgetChecks.exe"), exe);
            File.Copy(exe, exe2);
            Drag(Tile("Empty-2"), Explorer(exe, exe2), DragDrop.DropEvent);
            Until(() => Group(3)?.Items.Single().Target == exe2);
            Check(Group(1)?.Items.Single().Target == exe && Group(2)?.Id == copy.Id, "Batch respects gap and neighbor.");
            Check(dock.HandleTransferKey(Key.Z, Tile("Run-" + copy.Id)), "Undo registration.");
            Until(() => Group(1) == null && Group(3) == null);
            var link = Path.Combine(root, "test.lnk");
            SaveLink(link, exe);
            var shortcut = QuickLauncherStore.FromEntry(new(true, link));
            var probe = new DeckMatch { PageId = id, PageName = "도구", Title = "연결", Detail = "", SearchText = "",
                Key = ProgramTransfer.ItemKey("연결", shortcut) };
            probe.ProgramId = ProgramLibrary.Identity(probe.Key);
            Check(ProgramLibrary.CheckPaths([probe], CancellationToken.None).Count == 0, "Working .lnk is not flagged.");
            File.Delete(exe);
            Check(ProgramLibrary.CheckPaths([probe], CancellationToken.None).Contains(probe.ProgramId!), "Flag a missing .lnk target.");
            CopyToLauncher();
            active = false;
            Reject(() => ProgramTransfer.Resolve(data!, ProgramTransfer.DeckFormat, launcher));
            Check(runs == 0, "No program started during management.");
            Console.WriteLine("PASS program organization: Ctrl-drag in both windows, app batch, undo, expired ticket and zero launches.");
        }
        finally { a.Close(); b.Close(); }
    }
}
