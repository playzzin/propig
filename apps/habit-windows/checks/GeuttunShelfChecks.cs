using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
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
    private static void Until(Func<bool> done, string reason)
    {
        var timer = Stopwatch.StartNew();
        do
        {
            Pump();
            if (done()) return;
            Thread.Sleep(12);
        } while (timer.ElapsedMilliseconds < 7500);
        throw new TimeoutException(reason);
    }

    private sealed class Disconnect(Action action) : IDisposable { public void Dispose() => action(); }

    private static void Press(Button button)
    {
        Assert(button.IsVisible && button.IsEnabled, $"Unavailable control {button.Name} {AutomationProperties.GetName(button)}");
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, button));
        Pump();
    }

    private static IEnumerable<Button> Buttons(DependencyObject node)
    {
        if (node is Button b) yield return b;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            foreach (var child in Buttons(VisualTreeHelper.GetChild(node, i))) yield return child;
    }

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
        File.Delete(pathIn);
        Assert(other.ReadPicture(batch[0].Info).SequenceEqual(imported.Data), "Independent of source file");
        other.Update(s => s with { Pictures = [] });
        try { other.ReadPicture(batch[0].Info); throw new Exception("Removed picture survived"); }
        catch (FileNotFoundException) { }
    }

    private static void ViewChecks(string root)
    {
        var store = new GeuttunDeckStore(root, null, GeuttunDeckKind.XL);
        var state = store.AddPage("웹앱");
        store.SetKey(state.ActivePageId, 0, new("기존 버튼", "web", "https://example.test/", "#744585", "globe"));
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
        string Message() => Find<TextBlock>("Status").Text;
        Capture(view, "keys");
        Press(Deck("ClipPage"));
        Until(() => Button("NewPhrase").IsEnabled, "Shelf loaded");
        Assert(reads == 0 && listeners == 0, "Opening never reads clipboard");
        Capture(view, "first-use");
        Press(Button("Record"));
        Assert(listeners == 0, "Consent before listening");
        Press(Button("Confirm"));
        Until(() => listeners == 1, "Listener attached");
        foreach (var text in new[] { "안녕하세요. 그뚠입니다.", "https://music.youtube.com/", "자료 확인했습니다.\r\n감사합니다.", "회의는 오후 세 시입니다." })
            offer!(text);
        Until(() => Group("Recents").Children.Count == 4 || Button("Pending").IsVisible, "Captured");
        Until(() => new GeuttunShelfStore(store.FilePath).Update().Texts.Length == 4, "Queued writes");
        if (Button("Pending").IsVisible) Press(Button("Pending"));
        Press(Tool("Recents", "문구 고정"));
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
        Capture(view, "clipboard");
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
        Press(Button("Confirm"));
        Until(() => Buttons(Group("Gallery")).Any(b => b.Tag is ShelfPicture { Name: "인사하는 그뚠이" }), "Renamed");
        Capture(view, "images");
        window.Width = 2560;
        window.Height = 720;
        Pump();
        Assert(Find<Grid>("Surface").LayoutTransform.Value.M11 > 1, "Wide touch screen uses larger controls");
        Capture(view, "wide");
        Press(Tool("Gallery", "복사만 하기"));
        Until(() => writes == 3, "Copy image");
        Assert(clip.GetDataPresent("PNG", false) && clip.GetDataPresent(DataFormats.Bitmap) &&
            ((BitmapSource)clip.GetData(DataFormats.Bitmap)).PixelWidth > 96 && sent == 1, "Full resolution plus interoperable bitmap");
        window.Width = 402;
        window.Height = 430;
        Pump();
        Assert(Button("Mode").IsVisible, "Mode accessible on compact display");
        Capture(view, "compact-images");
        Press(Button("ClipsTab"));
        Capture(view, "compact-clips");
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
        active = false;
        Press(Tool("Gallery", "복사만 하기"));
        Assert(writes == 3, "Stale account blocked");
        window.Close();
        Pump();
        Assert(listeners == 0, "No leaked listener");
    }
}
