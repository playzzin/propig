using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ProPig.Habits;

internal static class GeuttunShelfChecks
{
    internal static bool TryRun(string[] args)
    {
        if (args is ["--xl-shelves"]) DesktopLayerChecks.RunOnFixtureDesktop("--xl-shelves-child", 75000);
        else if (args is ["--xl-shelves-child"]) DesktopLayerChecks.RunSta(Run);
        else return false;
        return true;
    }

    private static void Assert(bool ok, string name)
    {
        if (!ok) throw new InvalidOperationException(name);
    }

    private static void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
    private static void Until(Func<bool> done, string reason, int timeout = 7500)
    {
        var timer = Stopwatch.StartNew();
        do
        {
            Pump();
            if (done()) return;
            Thread.Sleep(12);
        } while (timer.ElapsedMilliseconds < timeout);
        throw new TimeoutException(reason);
    }

    private sealed class Disconnect(Action action) : IDisposable { public void Dispose() => action(); }

    private static void Press(Button button)
    {
        Assert(button.IsVisible && button.IsEnabled, $"Unavailable control {button.Name} {AutomationProperties.GetName(button)}");
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, button));
        Pump();
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject node) where T : DependencyObject
    {
        if (node is T b) yield return b;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            foreach (var child in Descendants<T>(VisualTreeHelper.GetChild(node, i))) yield return child;
    }
    private static IEnumerable<Button> Buttons(DependencyObject node) => Descendants<Button>(node);

    private static void Capture(FrameworkElement view, string name)
    {
        if (Environment.GetEnvironmentVariable("PROPIG_SHELF_CAPTURES") is not { Length: > 0 } folder) return;
        Pump();
        view.UpdateLayout();
        var render = new RenderTargetBitmap((int)Math.Ceiling(view.ActualWidth), (int)Math.Ceiling(view.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        render.Render(view);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(render));
        Directory.CreateDirectory(folder);
        using var file = File.Create(Path.Combine(folder, name + ".png"));
        encoder.Save(file);
    }

    private static void Run()
    {
        Assert(DesktopLayerChecks.OnFixtureDesktop(), "Use the isolated Windows desktop.");
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/ProPig.Habits;component/HabitTheme.xaml") });
        _ = new WidgetThemeResources(app);
        var root = Directory.CreateTempSubdirectory("propig-shelf-tests-");
        try
        {
            StorageChecks(root.FullName);
            ViewChecks(root.FullName);
            Console.WriteLine("PASS shelves · encrypted storage, expiry, media, history, navigation, privacy and layout");
        }
        finally { app.Shutdown(); root.Delete(true); }
    }

    private static void StorageChecks(string root)
    {
        var path = GeuttunDeckStore.PathFor(root, "fixture-owner", GeuttunDeckKind.XL);
        var shelf = new GeuttunShelfStore(path);
        var path1 = new LauncherItem("폴더", "folder", @"C:\Apps");
        Assert(QuickLauncherStore.SameTarget(path1, path1 with { Target = "c:/apps/" }) &&
            !QuickLauncherStore.SameTarget(path1, path1 with { Target = "C:/apps2" }), "Canonical Windows paths");
        Assert(GeuttunShelfClipboard.AppNames("notepad.exe,NOTEPAD; msedge").SequenceEqual(["notepad", "msedge"]),
            "Source application exclusion list");
        var broken = new GeuttunDeckKey("캐릭터", "folder", @"C:\Old", "#275D6A", "grid");
        var candidate = broken with { Title = "새 폴더", Target = @"C:\New", Icon = "folder" };
        Assert(GeuttunQuickAdd.Reconnect(broken, candidate) == broken with { Target = candidate.Target },
            "Repair retains the original label, icon and color");
        try { GeuttunQuickAdd.Reconnect(broken, candidate with { Action = "app" }); throw new Exception("Unsafe repair"); }
        catch (InvalidOperationException) { }
        Assert(!GeuttunQuickAdd.AddressHint("https://example.test/path?q=private").Contains("private"), "Only host in hint");
        var now = DateTimeOffset.UtcNow;
        Assert(shelf.Update() == ShelfState.Empty && !Directory.Exists(GeuttunShelfStore.FolderFor(path)), "No side effects on first use");
        var state = ShelfState.Empty with { Record = true };
        state = state.Capture("보관할 글", now);
        state = state.TogglePin(state.Texts[0].Id, now);
        for (int i = 0; i < 1000; i++) state = state.Capture("item-" + i, now);
        state = state.Capture("item-999", now).Capture("보관할 글", now);
        Assert(state.Texts.Length == 101 && state.Texts[0].Pinned && state.Texts[1].Text == "item-999", "100 recent, pinned, no duplicates");
        Assert(state.WithoutExpired(now.AddDays(31)).Texts.Single().Pinned, "Only pinned survives expiration");
        Assert(ReferenceEquals(state, state.Capture(new string('x', 16385), now)), "No partial text capture");
        var picked = state.Texts[1];
        var changed = state.Capture(picked.Text, now.AddSeconds(1));
        try { changed.SetFavorites([picked], true, now); throw new Exception("Replaced text was selected"); }
        catch (InvalidOperationException) { }
        try { state.MoveCards([picked], state.Texts[0], false); throw new Exception("Moved recent across favorites"); }
        catch (InvalidOperationException) { }
        try { state.SetFavorites([state.Texts[0]], false, now); throw new Exception("Unpin evicted history"); }
        catch (InvalidOperationException) { }
        foreach (var shortcut in new[] { GeuttunXLSummonHotkey.ImagesShortcut, GeuttunXLSummonHotkey.ClipsShortcut })
            Assert(GeuttunDeckHotkey.Named(shortcut)?.IsOwnShortcut == true && LauncherPreferences.Conflict(shortcut, null) != null,
                "Deck keys and launcher search must not steal shelf shortcuts");
        var frozen = state;
        shelf.Update(_ => frozen);
        var other = new GeuttunShelfStore(GeuttunDeckStore.PathFor(root, "other-owner", GeuttunDeckKind.XL));
        Assert(!other.Update().Record && other.Update().Texts.Length == 0, "Account isolation");
        var file = Path.Combine(GeuttunShelfStore.FolderFor(path), "library.bin");
        Assert(!Encoding.UTF8.GetString(File.ReadAllBytes(file)).Contains("item-999"), "No plaintext");
        Assert(new GeuttunShelfStore(path).Update().Texts.SequenceEqual(state.Texts), "Durable text");
        File.WriteAllBytes(file, [4, 5, 6]);
        try { shelf.Update(s => s with { Record = false }); throw new Exception("Corrupt file overwritten"); }
        catch (CryptographicException) { }
        Assert(File.ReadAllBytes(file).Length == 3, "Corrupt file preserved");

        var pixels = BitmapSource.Create(2, 1, 96, 96, PixelFormats.Bgra32, null, new byte[] { 0, 0, 255, 255, 64, 20, 12, 90 }, 8);
        var imported = GeuttunShelfImages.FromBitmap(pixels, "alpha");
        var restored = GeuttunShelfImages.ForPaste(imported.Data);
        byte[] data = new byte[8];
        new FormatConvertedBitmap(restored.Bitmap, PixelFormats.Bgra32, null, 0).CopyPixels(data, 8, 0);
        Assert(data[7] == 90 && imported.Data.SequenceEqual(restored.Png), "PNG alpha and original bytes");
        var pathIn = Path.Combine(root, "fixture.png");
        File.WriteAllBytes(pathIn, imported.Data);
        var files = new DataObject();
        files.SetData(DataFormats.FileDrop, new[] { pathIn });
        var batch = GeuttunShelfImages.FromClipboard(files)();
        other.Update(add: batch);
        try { other.Update(add: batch); throw new Exception("Duplicate picture overwrote another entry"); }
        catch (InvalidOperationException) { }
        File.Delete(pathIn);
        Assert(other.ReadPicture(batch[0].Info).SequenceEqual(imported.Data), "Independent of source file");
        RecoveryChecks(root, batch[0]);
        other.Update(s => s with { Pictures = [] });
        try { other.ReadPicture(batch[0].Info); throw new Exception("Removed picture survived"); }
        catch (FileNotFoundException) { }
    }

    private static void RecoveryChecks(string root, ShelfImport image)
    {
        const string account = "recovery-fixture";
        var source = new GeuttunDeckStore(root, account, GeuttunDeckKind.XL);
        var library = new GeuttunShelfStore(source.FilePath);
        var page = source.AddPage("백업 검증").ActivePageId;
        var pin = new ShelfText(Guid.NewGuid(), "복원할 가상 문구", DateTimeOffset.UtcNow, true, "테스트");
        library.Update(s => s with { Texts = [pin] }, [image]);
        source.SetKey(page, 0, new("문구", GeuttunDeckActions.Shelf, pin.Id.ToString("N"), "#223344", "note"));
        source.SetKey(page, 1, new("그림", GeuttunDeckActions.Shelf, image.Info.Id.ToString("N"), "#223344", "grid"));

        // Keep the account directory name used by DPAPI. Restore only into a fresh lab.
        var restored = new GeuttunDeckStore(Path.Combine(root, "restore"), account, GeuttunDeckKind.XL);
        var folder = GeuttunShelfStore.FolderFor(restored.FilePath);
        Directory.CreateDirectory(folder);
        File.Copy(source.FilePath, restored.FilePath);
        foreach (var item in Directory.EnumerateFiles(GeuttunShelfStore.FolderFor(source.FilePath)))
            File.Copy(item, Path.Combine(folder, Path.GetFileName(item)));
        library.Update(s => s with { Pictures = [], Texts = [] });

        var reopened = new GeuttunShelfStore(restored.FilePath);
        var state = reopened.Update();
        var keys = restored.Read().Pages.Single(p => p.Id == page).Keys;
        Assert(state.Texts.Single() == pin && keys[0].Target == pin.Id.ToString("N") &&
            keys[1].Target == state.Pictures.Single().Id.ToString("N") &&
            reopened.ReadPicture(state.Pictures.Single()).SequenceEqual(image.Data), "Restore profile and encrypted shelf together");
        Console.WriteLine("PASS Reopened a separate encrypted shelf snapshot with the pinned text, PNG and both key links.");
    }

    private static void ViewChecks(string root)
    {
        var store = new GeuttunDeckStore(root, null, GeuttunDeckKind.XL);
        var state = store.AddPage("웹앱");
        store.SetKey(state.ActivePageId, 0, new("기존 버튼", "web", "https://example.test", "#744585", "globe"));
        store.SetKey(state.ActivePageId, 6, new("닫힌 런처", "web", "https://closed.test", "#744585", "globe"));
        var regressions = new List<string>();
        void Review(bool passed, string label)
        {
            if (!passed) regressions.Add(label);
            Console.WriteLine((passed ? "PASS " : "FAIL ") + label);
        }
        var before = File.ReadAllBytes(store.FilePath);
        bool active = true;
        int reads = 0, writes = 0, sent = 0, listeners = 0;
        Action<string>? offer = null;
        IDataObject clip = new DataObject();
        var access = new ShelfClipboardAccess
        {
            Read = () => { reads++; return clip; },
            Write = data => { writes++; clip = data; },
            Paste = valid => { Assert(valid(), "Current target"); sent++; return false; },
            Listen = (_, valid, accept) =>
            {
                listeners++;
                offer = t => { if (valid()) accept(t); };
                return new Disconnect(() => { listeners--; offer = null; });
            }
        };
        var view = new GeuttunDeckView(store, () => active, _ => throw new Exception("Deck key activated")) { ShelfAccess = access };
        var window = new Window { Width = 976, Height = 670, Content = view, ShowInTaskbar = false };
        window.Show();
        window.Activate();
        Pump();
        var shelf = (GeuttunShelfPanel)((ContentControl)view.FindName("ShelfHost")).Content;
        T Find<T>(string name) where T : FrameworkElement => (T)shelf.FindName(name);
        Button Button(string name) => Find<Button>(name);
        Button Deck(string name) => (Button)view.FindName(name);
        Panel Group(string name) => Find<Panel>(name);
        int Pictures() => Group("Gallery").Children.OfType<Border>().Count();
        Button Tool(string group, string name) => Buttons(Group(group)).First(b => AutomationProperties.GetName(b) == name);
        Button Trash(string group, Guid id) => Buttons(Group(group)).Single(b =>
            AutomationProperties.GetAutomationId(b) == "ShelfDelete" &&
            (b.Tag is ShelfText text && text.Id == id || b.Tag is ShelfPicture p && p.Id == id));
        ShelfState Snapshot() => new GeuttunShelfStore(store.FilePath).Update();
        var index = Path.Combine(GeuttunShelfStore.FolderFor(store.FilePath), "library.bin");
        void FailedSaveRetainsDraft()
        {
            var draft = Find<TextBox>("Editor").Text;
            var category = Find<TextBox>("Category").Text;
            var beforeSave = File.ReadAllBytes(index);
            var confirm = Button("Confirm");
            using (var held = new FileStream(index, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                Press(confirm);
                Until(() => confirm.IsEnabled && Find<TextBlock>("DialogError").Text.Length != 0,
                    "Show a recoverable storage error");
                Assert(confirm.IsVisible && Find<TextBox>("Editor").Text == draft && Find<TextBox>("Category").Text == category,
                    "Failed save keeps the editor, draft and category open for retry");
            }
            Assert(beforeSave.SequenceEqual(File.ReadAllBytes(index)), "Failed save leaves the library untouched");
        }
        Button undo = Button("UndoDelete");
        string Message() => Find<TextBlock>("Status").Text;
        Button Face(string group, int n) => Buttons(Group(group)).Where(b => b.Content is StackPanel or Image).ElementAt(n);
        void Drag(string group, int from, int to, bool cancel = false)
        {
            var scroller = Find<ScrollViewer>("Scroller");
            scroller.ScrollToTop();
            Pump();
            view.UpdateLayout();
            var source = Face(group, from);
            Point Center(Button b) => b.TranslatePoint(new Point(b.ActualWidth / 2, b.ActualHeight / 2), scroller);
            var end = Center(Face(group, to));
            shelf.StartSort(source, Center(source));
            shelf.TrackSort(end);
            Assert(source.Opacity < 1, $"Drag threshold {group} from {Center(source)} to {end}");
            if (cancel) GeuttunDeckInspectorChecks.SendKey(source, Key.Escape);
            shelf.FinishSort(end);
            Pump();
            Assert(!shelf.IsMouseCaptured && source.Opacity == 1, "Always release drag");
            Until(() => !shelf.Busy, "Drag finished");
        }
        void Batch(string group, int first, int last, string shot)
        {
            var original = Snapshot();
            bool images = group == "Gallery";
            int used = writes;
            Press(Button("SelectCards"));
            Press(Face(group, first));
            Press(Face(group, last));
            Assert(Find<TextBlock>("SelectionCount").Text.StartsWith("2개"), "Two marked");
            Capture(view, shot);
            Press(Button("RemoveSelected"));
            Press(Button("Cancel"));
            Assert(Snapshot().Pictures.SequenceEqual(original.Pictures) && Snapshot().Texts.SequenceEqual(original.Texts),
                "Cancel preserves all items");
            Assert(Button("SelectCards").Focus() && GeuttunDeckInspectorChecks.SendKey(Button("SelectCards"), Key.Delete),
                "Delete selected by keyboard");
            Press(Button("Confirm"));
            Until(() => !shelf.Busy && undo.IsVisible, "Removed selected records");
            var result = Snapshot();
            Assert(images ? result.Pictures.Length == original.Pictures.Length - 2 : result.Texts.Length == original.Texts.Length - 2,
                "Only two removed");
            Press(undo);
            Until(() => !shelf.Busy && !undo.IsVisible, "One undo restores batch");
            Assert(Snapshot().Pictures.SequenceEqual(original.Pictures) && Snapshot().Texts.SequenceEqual(original.Texts) && writes == used,
                "Batch undo restores exact IDs, favorite flags and positions, without clipboard activity");
        }
        Capture(view, "keys");
        Press(Deck("ClipPage"));
        Until(() => Button("NewPhrase").IsEnabled, "Shelf loaded");
        Assert(reads == 0 && listeners == 0, "Opening never reads clipboard");
        Press(Button("Exclusions"));
        Find<TextBox>("Editor").Text = "notepad.exe, msedge.exe";
        Press(Button("Confirm"));
        Until(() => !shelf.Busy && Snapshot().ExcludedApps == "notepad,msedge", "Exclusions persisted independently of recording");
        Press(Button("Exclusions"));
        Find<TextBox>("Editor").Text = "notepad.exe";
        FailedSaveRetainsDraft();
        Press(Button("Confirm"));
        Until(() => !shelf.Busy && Snapshot().ExcludedApps == "notepad", "Exclusions saved on retry");
        Assert(reads == 0 && listeners == 0, "Saving an exclusion never starts recording");
        Capture(view, "first-use");
        Press(Button("Record"));
        Assert(listeners == 0, "Consent before listening");
        Assert(Find<TextBlock>("DialogDetail").Text.Contains("업데이트 백업"), "Consent explains independent backups");
        Press(Button("Confirm"));
        Until(() => listeners == 1, "Listener attached");
        foreach (var text in new[] { "안녕하세요. 그뚠입니다.", "https://music.youtube.com/", "자료 확인했습니다.\r\n감사합니다.", "회의는 오후 세 시입니다." })
            offer!(text);
        Until(() => Group("Recents").Children.Count == 4 || Button("Pending").IsVisible, "Captured");
        Until(() => new GeuttunShelfStore(store.FilePath).Update().Texts.Length == 4, "Queued writes");
        if (Button("Pending").IsVisible) Press(Button("Pending"));
        Press(Tool("Recents", "즐겨찾기 추가"));
        Until(() => Group("Pinned").Children.Count == 1, "Pinned");
        var search = Find<TextBox>("Search");
        search.Text = "감사";
        Assert(Group("Recents").Children.Count == 1, "Search");
        offer!("오후 회의 자료를 보내드립니다.");
        Until(() => Button("Pending").IsVisible, "No jumping while searching");
        Press(Button("ClearSearch"));
        Assert(Group("Recents").Children.Count == 4 && Group("Pinned").Children.Count == 1, "Reveal new text");
        Press(Button("NewPhrase"));
        Find<TextBox>("Editor").Text = "확인 후 연락드릴게요.";
        Press(Button("Confirm"));
        Until(() => Group("Pinned").Children.Count == 2, "Manual phrase");
        var pinned = Snapshot().Texts[0];
        Drag("Pinned", 0, 1, cancel: true);
        Assert(Snapshot().Texts[0] == pinned, "Esc cancels sorting");
        Drag("Pinned", 0, 1);
        Assert(Snapshot().Texts[1] == pinned, "Reorder text favorites");
        Drag("Recents", 1, 0);
        Batch("Recents", 0, 2, "select-clips");
        Press(Button("SelectCards"));
        Assert(GeuttunDeckInspectorChecks.SendKey(Button("SelectCards"), Key.A, ModifierKeys.Control) &&
            Find<TextBlock>("SelectionCount").Text.StartsWith("6개"), "Ctrl+A across groups");
        Press(Button("ChooseAll"));
        Assert(!Button("RemoveSelected").IsEnabled, "Deselect all");
        Press(Face("Recents", 0));
        Press(Face("Recents", 1));
        Press(Button("StarSelected"));
        Until(() => !shelf.Busy && Group("Pinned").Children.Count == 4, "Two recent favorites added");
        Press(Button("SelectCards"));
        Press(Face("Pinned", 2));
        Press(Face("Pinned", 3));
        Press(Button("StarSelected"));
        Until(() => !shelf.Busy && Group("Pinned").Children.Count == 2, "Remove two favorites");
        GeuttunDeckInspectorChecks.WithModifiers(ModifierKeys.Control, () => { Press(Face("Recents", 0)); return true; });
        GeuttunDeckInspectorChecks.WithModifiers(ModifierKeys.Shift, () => { Press(Face("Recents", 2)); return true; });
        Assert(Find<TextBlock>("SelectionCount").Text.StartsWith("3개"), "Ctrl-click and Shift range");
        Assert(GeuttunDeckInspectorChecks.SendKey(Button("SelectCards"), Key.Escape) && !shelf.Busy, "Escape leaves selection");
        Assert(writes == 0 && sent == 0, "Reordering never copies or pastes");
        Capture(view, "clipboard");
        var phrases = Snapshot().Texts;
        var recent = phrases.First(t => !t.Pinned);
        search.Text = recent.Text;
        Press(Button("SelectCards"));
        Press(Button("ChooseAll"));
        Assert(Find<TextBlock>("SelectionCount").Text.StartsWith("1개"), "Select all affects only matches");
        Press(Button("SelectCards"));
        search.Focus();
        GeuttunDeckInspectorChecks.SendKey(search, Key.Delete);
        Assert(!undo.IsVisible && Snapshot().Texts.SequenceEqual(phrases), "Delete in search belongs to the text box");
        search.Text = recent.Text;
        Press(Trash("Recents", recent.Id));
        Until(() => undo.IsVisible && Group("Recents").Children.Count == 0, "One click deletes just the matching result");
        Assert(search.Text == recent.Text && !Button("Confirm").IsVisible && writes == 0 && sent == 0,
            "Quick delete preserves search, does not copy and never pastes");
        Press(undo);
        Until(() => !undo.IsVisible && Group("Recents").Children.Count == 1, "Restore filtered result");
        Assert(Snapshot().Texts.SequenceEqual(phrases), "Text undo preserves ID, timestamp, pin and order");
        Press(Button("ClearSearch"));
        var card = Buttons(Group("Pinned")).First(b => b.Tag is ShelfText && b.Content is StackPanel);
        Assert(card.Focus() && GeuttunDeckInspectorChecks.SendKey(card, Key.Delete), "Delete is routed to the focused card");
        Until(() => Group("Pinned").Children.Count == 1 && undo.IsVisible, "Delete skips the editor");
        Capture(view, "text-delete");
        Assert(undo.Focus() && GeuttunDeckInspectorChecks.SendKey(undo, Key.Z, ModifierKeys.Control), "Ctrl+Z restores shelf deletion");
        Until(() => !undo.IsVisible && Group("Pinned").Children.Count == 2, "Pin restored");
        Assert(Snapshot().Texts.SequenceEqual(phrases) && writes == 0 && sent == 0, "No paste while managing cards");
        Press(Tool("Recents", "최근 기록 삭제"));
        Until(() => Group("Recents").Children.Count == 3, "First trash action");
        Press(Tool("Recents", "최근 기록 삭제"));
        Until(() => Group("Recents").Children.Count == 2, "Consecutive trash action");
        Press(undo);
        Until(() => Group("Recents").Children.Count == 3 && undo.IsVisible, "Previous undo stays available");
        Press(undo);
        Until(() => Group("Recents").Children.Count == 4 && !undo.IsVisible, "Undo both deletes");
        Assert(Snapshot().Texts.SequenceEqual(phrases), "Two rapid removals restore their original order");
        Press(Button("ClearHistory"));
        Assert(Find<TextBlock>("DialogDetail").Text.Contains("업데이트 백업"), "Clearing history explains independent backups");
        offer!("정리 도중 복사한 문구");
        Until(() => Button("Pending").IsVisible, "New arrival does not move the dialog target");
        Press(Button("Confirm"));
        Until(() => undo.IsVisible && Group("Recents").Children.Count == 1, "Only originals removed");
        Press(undo);
        Until(() => !undo.IsVisible && Group("Recents").Children.Count == 5, "Bulk undo merges with fresh history");
        Assert(Snapshot().Texts.First(t => !t.Pinned).Text == "정리 도중 복사한 문구", "Newer text stays first");
        Assert(view.TurnPageRemotely("next").StartsWith("!"), "Underlay cannot turn pages while using the shelf");
        Press(Button("Mode"));
        Until(() => Button("Mode").IsEnabled && new GeuttunShelfStore(store.FilePath).Update().CopyOnly, "Copy mode persisted");
        Press(Button("Mode"));
        Until(() => Button("Mode").IsEnabled && !new GeuttunShelfStore(store.FilePath).Update().CopyOnly, "Restored paste mode");
        Press(Tool("Recents", "복사만 하기"));
        Assert(writes == 1 && sent == 0 && clip.GetDataPresent(GeuttunShelfClipboard.OwnFormat, false), "Copy only marker");
        Thread.Sleep(275);
        Press(Buttons(Group("Recents")).First(b => b.Content is StackPanel && b.Tag is ShelfText t && t.Text.Contains("감사")));
        Assert(sent == 1 && writes == 2 && (string)clip.GetData(DataFormats.UnicodeText) == "자료 확인했습니다.\r\n감사합니다." &&
            Message().Contains("Ctrl+V"), "Line breaks and safe copy fallback");
        Press(Button("Record"));
        Until(() => listeners == 0 && Button("Record").IsEnabled, "Pause");
        Press(Button("ImagesTab"));
        var file = Path.Combine(root, "반가워요.png");
        File.WriteAllBytes(file, GeuttunShelfImages.FromBitmap(QuickLauncherCompanion.Portrait("geuttun-wave")!, "인사").Data);
        var drop = new DataObject();
        drop.SetData(DataFormats.FileDrop, new[] { file });
        var ctor = typeof(DragEventArgs).GetConstructor(BindingFlags.NonPublic | BindingFlags.Instance, null,
            [typeof(IDataObject), typeof(DragDropKeyStates), typeof(DragDropEffects), typeof(DependencyObject), typeof(Point)], null)!;
        var drag = (DragEventArgs)ctor.Invoke([drop, DragDropKeyStates.None, DragDropEffects.Copy | DragDropEffects.Move, shelf, new Point(5, 5)]);
        drag.RoutedEvent = DragDrop.PreviewDropEvent;
        shelf.RaiseEvent(drag);
        Until(() => Pictures() == 1, "Drag a real PNG onto the image page");
        Assert(drag.Effects == DragDropEffects.Copy && File.Exists(file), "No source move");
        File.Delete(file);
        foreach (var pose in new[] { "cheer", "rest", "think" })
        {
            var bitmap = QuickLauncherCompanion.Portrait("geuttun-" + pose)!;
            var input = new DataObject();
            input.SetImage(bitmap);
            clip = input;
            var count = Pictures();
            Press(Button("ImportClipboard"));
            Until(() => Button("ImportClipboard").IsEnabled, "Import image");
            Assert(Pictures() == count + 1, Message());
        }
        Assert(reads == 3, "Only user initiated imports read clipboard");
        Press(Tool("Gallery", "전체 보기 · 편집 · 삭제"));
        Find<TextBox>("Editor").Text = "인사하는 그뚠이";
        Find<TextBox>("Category").Text = "#회사";
        FailedSaveRetainsDraft();
        Press(Button("Confirm"));
        Until(() => !shelf.Busy && Buttons(Group("Gallery")).Any(b => b.Tag is ShelfPicture { Name: "인사하는 그뚠이", Category: "회사" }), "Renamed");
        var images = Snapshot().Pictures;
        var pictureStore = new GeuttunShelfStore(store.FilePath);
        var duplicatePicture = GeuttunShelfImages.Import(pictureStore.ReadPicture(images[0]), "복사본");
        Assert(pictureStore.NewPictures(images, [duplicatePicture]).Length == 0 &&
            pictureStore.NewPictures([], [duplicatePicture, duplicatePicture]).Length == 1, "Exact image dedup within and across batches");
        var imageQuery = Find<TextBox>("ImageSearch");
        imageQuery.Text = "#회사";
        Pump();
        Assert(Pictures() == 1 && Face("Gallery", 0).Tag is ShelfPicture { Category: "회사" } && images[0].Category == "회사",
            "Image categories survive save and filter");
        Press(Button("SelectCards"));
        Press(Button("ChooseAll"));
        Assert(Find<TextBlock>("SelectionCount").Text.StartsWith("1개"), "Select all is scoped to visible images");
        Press(Button("SelectCards"));
        Press(Button("ClearImageSearch"));
        var searchEntries = DeckMatch.PrivateEntries(new GeuttunShelfStore(store.FilePath).ReadForSearch());
        Assert(searchEntries.Count == images.Length + Snapshot().Texts.Count(t => t.Pinned) &&
            DeckMatch.Filter(searchEntries, "#회사").Single().ShelfEntry?.Id == images[0].Id,
            "Private finder includes categories but not recent clipboard data");
        Drag("Gallery", 0, 2);
        Assert(Snapshot().Pictures[2] == images[0], "Image order persisted");
        Press(Button("UndoArrange"));
        Until(() => !shelf.Busy && Snapshot().Pictures.SequenceEqual(images), "Undo restores the original arrangement");
        Drag("Gallery", 0, 2);
        Press(Button("SelectCards"));
        Press(Face("Gallery", 0));
        Press(Face("Gallery", 1));
        Drag("Gallery", 0, 3);
        Assert(Snapshot().Pictures.SequenceEqual(new[] { images[0], images[3], images[1], images[2] }),
            "Drag moves selected block in original order");
        Press(Button("SelectCards"));
        Press(Face("Gallery", 1));
        Press(Face("Gallery", 3));
        Press(Button("StarSelected"));
        Until(() => !shelf.Busy && Snapshot().Pictures.Take(2).All(p => p.Favorite), "Starred pictures at front");
        Drag("Gallery", 0, 1);
        Assert(Snapshot().Pictures[0].Id == images[2].Id, "Reorder image favorites");
        Press(Tool("Gallery", "즐겨찾기 해제"));
        Until(() => Snapshot().Pictures.Count(p => p.Favorite) == 1 && !shelf.Busy, "Unstar picture");
        Assert(writes == 2 && sent == 1, "Image organize actions never use clipboard");
        Capture(view, "images");
        // Windows clamps the top-level HWND on small runner displays. Exercise the
        // full panel layout in DIPs without unloading the live shelf and its listeners.
        view.Width = 2560;
        view.Height = 720;
        window.Height = 720;
        foreach (var hostWidth in new[] { 2560, 976 })
        {
            window.Width = hostWidth;
            Pump();
            view.UpdateLayout();
            Assert(shelf.RenderSize == new Size(2560, 720), $"Wide shelf measured {shelf.RenderSize}");
            var scale = Find<Grid>("Surface").LayoutTransform.Value.M11;
            Assert(scale > 1, "Wide touch screen uses larger controls");
            Console.WriteLine($"PASS Wide shelf {shelf.RenderSize} in host {window.ActualWidth}, scale {scale}.");
        }
        Capture(view, "wide");
        Press(Tool("Gallery", "복사만 하기"));
        Until(() => writes == 3, "Copy image");
        Assert(clip.GetDataPresent("PNG", false) && clip.GetDataPresent(DataFormats.Bitmap) &&
            ((BitmapSource)clip.GetData(DataFormats.Bitmap)).PixelWidth > 96 && sent == 1, "Full resolution plus interoperable bitmap");
        view.Width = view.Height = double.NaN;
        window.Width = 402;
        window.Height = 430;
        Pump();
        Assert(shelf.ActualWidth < 490 && Find<Grid>("Surface").LayoutTransform.Value.M11 == 1,
            "Compact shelf restores its normal layout and scale");
        Assert(Button("Mode").IsVisible, "Mode accessible on compact display");
        Capture(view, "compact-images");
        Batch("Gallery", 0, 2, "select-images");
        var imageState = Snapshot().Pictures;
        var removedPicture = imageState[1];
        var source = new GeuttunShelfStore(store.FilePath);
        var content = source.ReadPicture(removedPicture);
        Press(Trash("Gallery", removedPicture.Id));
        Until(() => Pictures() == 3 && undo.IsVisible, "Trash on image removes that image only");
        Assert(writes == 3 && sent == 1 && !Button("Confirm").IsVisible, "Trash never uses the picture");
        Capture(view, "image-delete");
        Press(undo);
        Until(() => Pictures() == 4 && !undo.IsVisible, "Picture restored");
        Assert(Snapshot().Pictures.SequenceEqual(imageState) && source.ReadPicture(removedPicture).SequenceEqual(content),
            "Exact picture bytes, ID and order survive undo");
        Press(Button("ClipsTab"));
        Capture(view, "compact-clips");
        Press(Button("SelectCards"));
        Press(Face("Pinned", 0));
        Capture(view, "compact-select-clips");
        Press(Button("SelectCards"));
        Press(Button("ClearHistory"));
        Press(Button("Confirm"));
        Until(() => Group("Recents").Children.Count == 0, "Recent cleared");
        Assert(Group("Pinned").Children.Count == 2, "Pinned remain");
        Press(Button("Back"));
        Assert(Deck("ImagePage").IsVisible && File.ReadAllBytes(store.FilePath).SequenceEqual(before), "Key layout unchanged");
        Press(Deck("ImagePage"));
        Until(() => Pictures() == 4, "Reopen gallery");
        Press(Tool("Gallery", "전체 보기 · 편집 · 삭제"));
        Press(Button("DialogDelete"));
        Press(Button("Confirm"));
        Until(() => Pictures() == 3, "Delete only one picture");
        Press(Button("Back"));
        window.Width = 976;
        window.Height = 670;
        Pump();
        Button Slot(int n) => (Button)((UniformGrid)view.FindName("Keys")).Children[n];
        Button Choice(string id) => Buttons(view.QuickAdd!.Child).Single(b => AutomationProperties.GetAutomationId(b) == "DeckQuick" + id);
        GeuttunDeckKey? Saved(int n) => store.Read().Pages.Single(p => p.Id == state.ActivePageId).Keys.GetValueOrDefault(n);
        var searchItem = DeckMatch.PrivateEntries(Snapshot()).First(m => m.ShelfEntry is { Image: true });
        var beforeFind = writes;
        view.FromFinder(searchItem, false);
        Until(() => view.VisibleShelf == true && Keyboard.FocusedElement is Button { Tag: ShelfPicture p } &&
            p.Id == searchItem.ShelfEntry!.Value.Id, "Navigate to a shelf result without using it");
        Assert(beforeFind == writes, "Locate does not paste");
        Press(Button("Back"));
        Press(Slot(1));
        Assert(view.QuickAdd is { IsOpen: true }, "A vacant key has a simple add surface");
        foreach (var id in new[] { "App", "Web", "File", "Folder", "Image", "Phrase", "Paste", "Editor" })
            Assert(Choice(id).ActualHeight >= 40, "Quick add touch target " + id);
        Capture((FrameworkElement)view.QuickAdd!.Child, "quick-add");
        Press(Choice("Cancel"));
        Assert(before.SequenceEqual(File.ReadAllBytes(store.FilePath)), "Cancel is read-only");
        Press(Slot(1));
        Press(Choice("Web"));
        Press(Choice("Back"));
        Assert(Choice("Web").IsVisible && Saved(1) == null, "Back preserves the vacant key");
        Press(Choice("Web"));
        var address = Descendants<TextBox>(view.QuickAdd!.Child).Single(b => AutomationProperties.GetAutomationId(b) == "DeckQuickAddress");
        address.Text = "javascript:bad";
        Press(Choice("Submit"));
        Assert(view.QuickAdd.IsOpen && Saved(1) == null, "Invalid web target stays editable");
        address.Text = "example.test/new";
        Press(Choice("Submit"));
        Until(() => Saved(1) is { Action: "web", Target: "https://example.test/new" }, "HTTPS without a scheme");
        void OpenAction(int n, string command)
        {
            var context = Slot(n).ContextMenu!;
            context.PlacementTarget = Slot(n);
            context.IsOpen = true;
            Pump();
            var item = context.Items.OfType<MenuItem>().Single(m => AutomationProperties.GetAutomationId(m) == command);
            context.IsOpen = false;
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, item));
            Pump();
        }
        void ToLauncher(int n = 1, bool connect = false) => OpenAction(n, connect ? "DeckLinkToLauncher" : "DeckAddToLauncher");
        ToLauncher();
        var linked = store.LinkedLauncher.Read();
        Assert(linked.Groups.Any(g => g.Items.Any(i => i.Target == Saved(1)!.Target)), "Linked launcher receives the button");
        ToLauncher();
        Assert(linked.Revision == store.LinkedLauncher.Read().Revision, "Repeat does not duplicate the shortcut");
        var originalButton = Saved(1)!;
        ToLauncher(1, connect: true);
        Until(() => Saved(1)?.Action == GeuttunDeckActions.LauncherGroup, "Explicitly link an existing shortcut");
        Assert(linked.Revision == store.LinkedLauncher.Read().Revision &&
            Saved(1)!.Target == linked.ActiveProfileId + "/" + linked.Groups.Single(g => g.Items.Any(i => i.Target == originalButton.Target)).Id &&
            Saved(1)!.StoredImage == originalButton.StoredImage, "Connect preserves artwork and existing slot");
        Press(Deck("UndoNotice"));
        Until(() => Saved(1) == originalButton, "Undo link restores exact independent button");
        Console.WriteLine("PASS Shelf search, private categories, Windows path matching, arrangement and launcher link undo");
        string Feedback() => ((TextBlock)view.FindName("Feedback")).Text;
        ToLauncher(6);
        var closed = store.LinkedLauncher.Read();
        var closedSlot = closed.Groups.Single(g => g.Items.Single().Target == "https://closed.test/").Slot;
        ToLauncher(6);
        linked = store.LinkedLauncher.Read();
        Review(closed.Revision == linked.Revision && Feedback().Contains($"{closedSlot + 1}번에 이미"),
            "Closed launcher recognizes a URL without a final slash");
        using (var dock = new QuickLauncherView(store.LinkedLauncher, () => active, _ => throw new Exception("Launcher fired")))
        {
            var host = new Window { Content = dock, Width = 630, Height = 140, ShowInTaskbar = false };
            view.FindLauncher = () => dock;
            host.Show();
            Pump();
            window.Activate();
            Pump();
            ToLauncher(0);
            Until(() => store.LinkedLauncher.Read().Groups.Count == linked.Groups.Count + 1, "Add to the open launcher");
            var group = store.LinkedLauncher.Read().Groups.Single(g => g.Items.Single().Target == "https://example.test/");
            Until(() => Buttons(dock).Any(b => AutomationProperties.GetAutomationId(b) == "QuickLauncherRun-" + group.Id),
                "Refresh live launcher with the new key");
            Until(() => Feedback().Contains("추가했어요") || Feedback().StartsWith('!'), "Live transfer feedback");
            var live = store.LinkedLauncher.Read();
            Review(Feedback().Contains($"{group.Slot + 1}번에 추가했어요") &&
                group.Items[0].Target == "https://example.test/", "Live transfer reports success for normalized URL");
            ToLauncher(0);
            Until(() => Feedback().Contains("이미") || store.LinkedLauncher.Read().Revision != live.Revision, "Live repeat feedback");
            Review(store.LinkedLauncher.Read().Revision == live.Revision && Feedback().Contains($"{group.Slot + 1}번에 이미"),
                "Open launcher points to the existing slot");
            var first = new LauncherItem("A", "web", "https://example.test/Path?q=A");
            var custom = live with { Groups = [group with { Items = [first] }] };
            foreach (string other in new[] { "https://example.test/path?q=A", "https://example.test/Path?q=a" })
                Assert(QuickLauncherView.DestinationFor(custom, first with { Target = other }) != group.Slot, "Case-sensitive path and query");
            view.FindLauncher = null;
            host.Close();
        }
        Press(Slot(2));
        Press(Choice("Phrase"));
        Assert(Find<TextBlock>("PickTarget").IsVisible, "Selected vacancy is visible on the shelf");
        Press(Button("NewPhrase"));
        const string privateText = "local-only-phrase-731";
        Find<TextBox>("Editor").Text = privateText;
        Find<TextBox>("Category").Text = "#가상";
        FailedSaveRetainsDraft();
        Assert(Saved(2) == null && Find<TextBlock>("PickTarget").IsVisible, "Failed save cannot bind a missing phrase");
        Press(Button("Confirm"));
        Until(() => Saved(2)?.Action == GeuttunDeckActions.Shelf, "Pin a new phrase and link it directly");
        Assert(Snapshot().Texts.Single(t => t.Text == privateText).Category == "가상", "Retry preserves the phrase category");
        Assert(!File.ReadAllText(store.FilePath).Contains(privateText) && Guid.TryParseExact(Saved(2)!.Target, "N", out _),
            "Deck stores only a local reference");
        Thread.Sleep(275);
        Press(Slot(2));
        Until(() => writes == 4, "Quick phrase copied to the fake clipboard");
        Assert((string)clip.GetData(DataFormats.UnicodeText) == privateText, "Correct phrase copied");
        Thread.Sleep(275);
        Press(Slot(3));
        Press(Choice("Image"));
        Press(Buttons(Group("Gallery")).First(b => b.Tag is ShelfPicture && b.Content is not TextBlock));
        Until(() => Saved(3)?.Action == GeuttunDeckActions.Shelf, "Existing image linked directly");
        Press(Slot(3));
        Until(() => writes == 5, "Linked picture copied to fake clipboard");
        Assert(clip.GetDataPresent("PNG", false) && Saved(0)?.Title == "기존 버튼", "Original key preserved and image resolved");
        File.WriteAllBytes(file, GeuttunShelfImages.FromBitmap(QuickLauncherCompanion.Portrait("geuttun-wave")!, "인사").Data);
        void DropPicture()
        {
            var args = (DragEventArgs)ctor.Invoke([drop, DragDropKeyStates.None, DragDropEffects.Copy | DragDropEffects.Move,
                Slot(4), new Point(5, 5)]);
            args.RoutedEvent = DragDrop.PreviewDropEvent;
            Slot(4).RaiseEvent(args);
            Until(() => view.QuickAdd is { IsOpen: true }, "Offer both picture actions");
            Assert(args.Effects == DragDropEffects.Copy && Saved(4) == null && Choice("OpenFile").IsVisible,
                "Image drop never moves the file or registers before the user chooses");
        }
        DropPicture();
        Press(Choice("Cancel"));
        Assert(File.Exists(file) && Saved(4) == null, "Cancelled image stays untouched");
        DropPicture();
        Press(Choice("Import"));
        Until(() => Saved(4)?.Action == GeuttunDeckActions.Shelf, "Image drop adds a private reference");
        var portable = Path.Combine(root, "copy.geuttun-xl.json");
        GeuttunDeckTransfer.Write(portable, store, () => active);
        var json = File.ReadAllText(portable);
        Assert(store.Read().Version == GeuttunDeckStore.ShelfVersion && File.Exists(file) &&
            !json.Contains(privateText) && !json.Contains(Saved(2)!.Target) && !json.Contains(Saved(4)!.Target),
            "Export leaves source files alone and disconnects private shelf links");
        Press(Deck("ImagePage"));
        var keyPicture = Guid.ParseExact(Saved(4)!.Target, "N");
        Press(Button("SelectCards"));
        Press(Buttons(Group("Gallery")).First(b => b.Tag is ShelfPicture p && p.Id == keyPicture && b.Content is Image));
        Press(Button("RemoveSelected"));
        Assert(Find<TextBlock>("DialogDetail").Text.Contains("연결된 키"), "Batch warns before removing linked keys");
        Press(Button("Cancel"));
        Press(Button("SelectCards"));
        Press(Trash("Gallery", keyPicture));
        Assert(Button("Confirm").IsVisible && Find<TextBlock>("DialogDetail").Text.Contains("키 1개"), "Warn before removing a linked picture");
        Capture(view, "linked-warning");
        Press(Button("Cancel"));
        Assert(Snapshot().Pictures.Any(p => p.Id == keyPicture), "Linked picture survives cancel");
        var deckBytes = File.ReadAllBytes(store.FilePath);
        Press(Trash("Gallery", keyPicture));
        Press(Button("Confirm"));
        Until(() => undo.IsVisible && Pictures() == 3, "Confirmed deletion removes the linked picture");
        Assert(File.Exists(file) && deckBytes.SequenceEqual(File.ReadAllBytes(store.FilePath)), "Original file and keys are unchanged");
        Press(undo);
        Until(() => Pictures() == 4, "Linked image undo");
        Press(Button("Back"));
        Press(Slot(4));
        Until(() => writes == 6 && clip.GetDataPresent("PNG", false), "Restored picture resolves through the original key");
        Press(Deck("ClipPage"));
        Press(Trash("Pinned", Guid.ParseExact(Saved(2)!.Target, "N")));
        Assert(Button("Confirm").IsVisible && Find<TextBlock>("DialogDetail").Text.Contains("키 1개"), "Warn before removing a linked phrase");
        Press(Button("Cancel"));
        var linkedId = Guid.ParseExact(Saved(2)!.Target, "N");
        Button Star(string area) => Buttons(Group(area)).Single(b => b.Tag is ShelfText t && t.Id == linkedId &&
            AutomationProperties.GetAutomationId(b) == "ShelfStar");
        Press(Button("Record"));
        Press(Button("Confirm"));
        Until(() => listeners == 1 && Button("Record").IsEnabled, "Enable isolated clipboard");
        Press(Star("Pinned"));
        Press(Button("Confirm"));
        Until(() => !shelf.Busy && Group("Recents").Children.Count == 1, "Move linked phrase to history");
        Press(Button("ClearHistory"));
        Review(Find<TextBlock>("DialogDetail").Text.Contains("키 1개"), "Clear history warns about actual linked keys");
        Press(Button("Cancel"));
        Assert(Snapshot().Texts.Any(t => t.Id == linkedId), "Cancel keeps the linked phrase");
        Press(Button("ClearHistory"));
        offer!("during-clear");
        Until(() => Button("Pending").IsVisible, "Wait for copy while confirming");
        Press(Button("Confirm"));
        Until(() => !shelf.Busy && undo.IsVisible && Snapshot().Texts.All(t => t.Id != linkedId), "Old history removed");
        Assert(Snapshot().Texts.Any(t => t.Text == "during-clear"), "New history retained");
        Press(undo);
        Until(() => !shelf.Busy && !undo.IsVisible, "History undone");
        Press(Star("Recents"));
        Until(() => !shelf.Busy && Snapshot().Texts.Any(t => t.Id == linkedId && t.Pinned), "Re-pin the original ID");
        Press(Button("Back"));
        Thread.Sleep(275);
        Press(Slot(2));
        Until(() => writes == 7, "Re-pinned phrase resolves on the same key");
        Assert((string)clip.GetData(DataFormats.UnicodeText) == privateText, "Re-pinned phrase content");
        Press(Deck("ClipPage"));
        offer!("undo-A");
        offer!("undo-B");
        Until(() => Snapshot().Texts.Any(t => t.Text == "undo-B"), "Two new copies");
        if (Button("Pending").IsVisible) Press(Button("Pending"));
        var a = Snapshot().Texts.Single(t => t.Text == "undo-A");
        var b = Snapshot().Texts.Single(t => t.Text == "undo-B");
        Press(Trash("Recents", a.Id));
        Until(() => !shelf.Busy && undo.IsVisible, "A removed");
        Press(Trash("Recents", b.Id));
        Until(() => !shelf.Busy, "B removed");
        offer!(b.Text);
        Until(() => Snapshot().Texts.Any(t => t.Text == b.Text && t.Id != b.Id), "New B");
        var newer = Snapshot().Texts.Single(t => t.Text == b.Text);
        Assert(GeuttunDeckInspectorChecks.SendKey(view, Key.Z, ModifierKeys.Control), "Undo duplicate B");
        Until(() => !shelf.Busy, "First undo settled");
        Assert(undo.IsVisible && Snapshot().Texts.Contains(newer), "Newer B stays and A can still be undone");
        Press(undo);
        Until(() => !shelf.Busy, "Second undo settled");
        Review(Snapshot().Texts.Contains(a) && Snapshot().Texts.Single(t => t.Text == b.Text) == newer && !undo.IsVisible,
            "Duplicate B does not block the earlier undo for A");
        Press(Trash("Recents", newer.Id));
        Until(() => !shelf.Busy && undo.IsVisible, "Delete B before a transient storage failure");
        using (var held = new FileStream(index, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Press(undo);
            Until(() => !shelf.Busy, "First restoration fails");
            Assert(undo.IsVisible, "Storage errors preserve undo");
        }
        Press(undo);
        Until(() => !shelf.Busy && Snapshot().Texts.Contains(newer), "Retry after releasing the file");
        Press(Button("Record"));
        Until(() => listeners == 0, "Stop isolated clipboard");
        var unlinked = Snapshot().Texts.First(t => t.Pinned && t.Text != privateText);
        Press(Trash("Pinned", unlinked.Id));
        Until(() => !Snapshot().Texts.Contains(unlinked) && undo.IsVisible, "Delete before expiry");
        Until(() => !undo.IsVisible, "Undo expires after ten seconds without any further input", 12500);
        Assert(GeuttunDeckInspectorChecks.SendKey(view, Key.Z, ModifierKeys.Control) && !Snapshot().Texts.Contains(unlinked) &&
            File.ReadAllBytes(store.FilePath).SequenceEqual(deckBytes), "Expired undo cannot change the underlying deck");
        Press(Button("Back"));
        var priorKey = Saved(4)!;
        OpenAction(4, "DeckRelinkShelf");
        Assert(Find<TextBlock>("PickTarget").IsVisible && Pictures() == 4, "Relink opens the picture picker");
        Press(Button("Back"));
        Assert(Saved(4) == priorKey, "Cancelled relink retains the entire key");
        var otherId = Snapshot().Pictures.First(p => p.Id != keyPicture).Id;
        Button OtherPicture() => Buttons(Group("Gallery")).First(b => b.Tag is ShelfPicture p && p.Id == otherId && b.Content is Image);
        OpenAction(4, "DeckRelinkShelf");
        Press(OtherPicture());
        Assert(Saved(4) == (priorKey with { Target = otherId.ToString("N") }), "Relink changes only the target");
        Press(Deck("UndoNotice"));
        Assert(Saved(4) == priorKey, "Undo restores the complete shelf key");
        OpenAction(4, "DeckRelinkShelf");
        var missing = priorKey with { Title = "다른 변경", Target = Guid.NewGuid().ToString("N") };
        store.SetKey(state.ActivePageId, 4, missing, priorKey);
        Press(OtherPicture());
        Assert(Saved(4) == missing, "A concurrent key edit wins over a stale selection");
        OpenAction(4, "DeckRelinkShelf");
        Press(OtherPicture());
        Assert(Saved(4) == (missing with { Target = otherId.ToString("N") }) && writes == 7,
            "Repair a dangling shelf key without copying or changing its appearance");
        Press(Deck("ImagePage"));
        Console.WriteLine("PASS Shelf editor retry, relink, cancellation, undo and concurrent key edits.");
        Console.WriteLine("PASS Direct image / phrase / recent deletion, search, keyboard, merged undo and linked-key protection.");
        Console.WriteLine("PASS Deck quick add, cancel, HTTPS, duplicate-safe launcher transfer and local phrase/image links.");
        active = false;
        Press(Trash("Gallery", keyPicture));
        Assert(!Button("Confirm").IsVisible && Snapshot().Pictures.Length == 4, "Stale account cannot delete");
        Press(Tool("Gallery", "복사만 하기"));
        Assert(writes == 7, "Stale account blocked");
        window.Close();
        Pump();
        Assert(listeners == 0, "No leaked listener");
        Assert(regressions.Count == 0, string.Join(" / ", regressions));
    }
}
