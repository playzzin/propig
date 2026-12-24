using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ProPig.Habits;

internal static class DeckProductUsageChecks
{
    internal static bool TryRun(string[] args)
    {
        if (args is ["--deck-usage"]) DesktopLayerChecks.RunOnFixtureDesktop("--deck-usage-child", 180000);
        else if (args is ["--deck-usage-child"]) DesktopLayerChecks.RunSta(Check);
        else return false;
        return true;
    }

    private static void Need(bool condition, string failure)
    {
        if (!condition) throw new InvalidOperationException(failure);
    }

    private static IEnumerable<T> Visuals<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T value) yield return value;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (var item in Visuals<T>(VisualTreeHelper.GetChild(root, i))) yield return item;
    }

    private static void Check()
    {
        if (!DesktopLayerChecks.OnFixtureDesktop()) throw new InvalidOperationException();
        HabitApp.EnablePerMonitorDpi();
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary
            { Source = new Uri("pack://application:,,,/ProPig.Habits;component/HabitTheme.xaml") });
        _ = new WidgetThemeResources(app);
        var folder = Directory.CreateTempSubdirectory("geuttun-usage-");
        try
        {
            var store = new GeuttunDeckStore(folder.FullName, null, GeuttunDeckKind.XL);
            CheckEditingRoom(Path.Combine(folder.FullName, "editor"));
            FirstRun(store);
            HundredCycles(store, folder.FullName);
            CheckConcurrentEdit(folder.FullName);
            CheckArtworkSwap(Path.Combine(folder.FullName, "faces"));
            CheckHomeFeedback(Path.Combine(folder.FullName, "home"));
        }
        finally { app.Shutdown(); folder.Delete(true); }
    }

    private static void CheckEditingRoom(string folder)
    {
        var store = new GeuttunDeckStore(folder, null, GeuttunDeckKind.XL);
        var page = store.AddPage("모든 키").ActivePageId;
        var view = new GeuttunDeckView(store, () => true, _ => throw new InvalidOperationException());
        var host = new Window { Content = view, Width = 940, Height = 404, WindowStyle = WindowStyle.None, ShowInTaskbar = false };
        void Drain() => host.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        Button Command(string name) => view.FindName(name) as Button ?? throw new InvalidOperationException(name + " missing");
        void Press(Button button)
        {
            Need(button.IsEnabled && button.IsVisible, button.Name + " unavailable.");
            button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, button));
            Drain();
        }
        void Reach(Button button)
        {
            Need(button.IsVisible, button.Name + " hidden.");
            button.BringIntoView();
            Drain();
            var center = button.TranslatePoint(new Point(button.ActualWidth / 2, button.ActualHeight / 2), host);
            var hit = host.InputHitTest(center) as DependencyObject;
            Need(hit != null && (hit == button || button.IsAncestorOf(hit)),
                $"{button.Name} is unreachable at {host.ActualHeight}, y={center.Y}.");
        }
        void VisibleAction(Button button)
        {
            var scroll = (ScrollViewer)view.FindName("InspectorViewport");
            var box = button.TransformToAncestor(scroll).TransformBounds(new Rect(button.RenderSize));
            Need(button.IsVisible && box.Top >= -1 && box.Bottom <= scroll.ViewportHeight + 1 &&
                box.Left >= -1 && box.Right <= scroll.ViewportWidth + 1 && box.Height >= 43,
                $"Quick action {AutomationProperties.GetAutomationId(button)} needs its whole target before scrolling at {host.Width}x{host.Height}, {box}, viewport {scroll.ViewportWidth}x{scroll.ViewportHeight}.");
            var point = button.TranslatePoint(new Point(button.ActualWidth / 2, button.ActualHeight / 2), host);
            var target = host.InputHitTest(point) as DependencyObject;
            Need(target != null && (target == button || button.IsAncestorOf(target)), "A quick action was covered.");
        }
        void Fill(int first, int count)
        {
            for (int i = first; i < count; i++)
                store.SetKey(page, i, new GeuttunDeckKey($"도구 {i+1}", "next-page", "", "#5C4580", "globe"), null);
        }

        try
        {
            host.Show();
            Drain();
            Press(Command("Edit"));
            foreach (int height in new[] { 404, 365, 460, 610 })
            {
                host.Height = height;
                Drain();
                Reach(Command("FirstFreeKey"));
                VisibleAction(Command("FirstFreeKey"));
                VisibleAction(Command("FirstFreeLauncher"));
                var choices = (UniformGrid)view.FindName("FirstFreeActions");
                Need(choices.Children.Count == 6, "Expected the six quick choices.");
                foreach (Button choice in choices.Children) VisibleAction(choice);
                if (height == 365) GeuttunDeckEditorFlowChecks.Capture(host, "usage-lowest-editor.png");
                if (height == 404) GeuttunDeckEditorFlowChecks.Capture(host, "usage-low-editor.png");
                Reach(Command("FirstFreeLauncher"));
                Reach(Command("FirstFreeKey"));
            }
            host.Width = 340;
            Drain();
            Reach(Command("FirstFreeKey"));
            Reach(Command("FirstFreeLauncher"));
            Need(Command("FirstFreeKey").ActualWidth > 110 && Command("FirstFreeLauncher").ActualWidth > 110 &&
                 Command("FirstFreeLauncher").TranslatePoint(new Point(0, 0), host).Y >
                 Command("FirstFreeKey").TranslatePoint(new Point(0, 0), host).Y + 40,
                 "An extra narrow inspector must stack its two primary actions.");
            var hint = (TextBlock)view.FindName("Feedback");
            var label = new TextBlock { Text = hint.Text, FontSize = hint.FontSize, FontWeight = hint.FontWeight, FontFamily = hint.FontFamily };
            label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Need(hint.IsVisible && hint.Text.Contains("Ctrl+") && hint.ToolTip is string detail && detail.Contains("Shift+") &&
                 hint.ActualWidth >= label.DesiredSize.Width - 1, "Narrow editing hint must fit and keep the full shortcut guide.");
            GeuttunDeckEditorFlowChecks.Capture(host, "usage-narrow-actions.png");
            host.Width = 940;
            Drain();
            Console.WriteLine("PASS eight full quick actions before scrolling at four heights and stacked labels on a narrow window.");
            Press(Command("Edit"));
            Fill(0, 32);
            Press(Command("Edit"));
            GeuttunDeckEditorFlowChecks.Capture(host, "usage-full-grid.png");
            var before = File.ReadAllBytes(store.FilePath);
            Need(!Command("FirstFreeKey").IsVisible, "Full grid still offers an occupied key.");
            var more = Command("FullGrid");
            var add = Command("FullPage");
            Reach(add);
            Reach(more);
            Press(more);
            var options = (UniformGrid)view.FindName("GridChoices");
            var expand = options.Children.OfType<Button>().Single(b => AutomationProperties.GetAutomationId(b) == "XLGrid-10x5");
            Need(before.SequenceEqual(File.ReadAllBytes(store.FilePath)), "Opening the layout picker changed keys.");
            Press(expand);
            Need(Command("FirstFreeKey").IsVisible && !more.IsVisible && !add.IsVisible, "Expanded layout must offer its first free key.");
            Press(Command("Edit"));
            Fill(32, 50);
            Press(Command("Edit"));
            Need(!more.IsVisible && !Command("FirstFreeKey").IsVisible, "No expansion beyond 50 keys.");
            Reach(add);
            GeuttunDeckEditorFlowChecks.Capture(host, "usage-full-page.png");
            void NewPage(bool save)
            {
                bool opened = false;
                host.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
                {
                    var modal = host.OwnedWindows.OfType<Window>().Single();
                    opened = true;
                    var name = Visuals<TextBox>(modal).Single();
                    name.Text = "다음 작업";
                    var choice = Visuals<Button>(modal).Single(b => save ? b.IsDefault : b.IsCancel);
                    choice.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, choice));
                }));
                Press(add);
                Need(opened, "The page dialog did not open.");
            }
            before = File.ReadAllBytes(store.FilePath);
            NewPage(false);
            Need(before.SequenceEqual(File.ReadAllBytes(store.FilePath)), "Cancel must not change the full page.");
            NewPage(true);
            var saved = store.Read();
            Need(saved.Pages.Single(p => p.Id == page).Keys.Count == 50 &&
                saved.Pages.Single(p => p.Id == saved.ActivePageId) is { Name: "다음 작업", Keys.Count: 0 } &&
                Command("FirstFreeKey").IsVisible && !add.IsVisible, "The original keys and new page must be separate.");
            Console.WriteLine("PASS editor actions reachable at four heights, full 32/50-key grids, expand, cancel and add page without losing keys.");
        }
        finally { host.Close(); }
    }

    private static void CheckHomeFeedback(string folder)
    {
        var store = new GeuttunDeckStore(folder, null, GeuttunDeckKind.XL);
        var other = store.AddPage("웹앱 2").ActivePageId;
        var key = new GeuttunDeckKey("웹앱 2", "page", other, "#5C4580", "globe");
        store.SetKey("home", 5, key);
        store.SelectPage("home");
        var displays = new[] { "왼쪽", "기본", "오른쪽", "아래 왼쪽", "아래 오른쪽", "아래" }
            .Select((label, i) => new WindowsLaunchMonitor.Display((i + 1).ToString("D32"),
                "test" + (i + 1), $"{i + 1} · {label}", i + 1, i == 1)).ToArray();
        IDataObject? clip = null;
        var view = new GeuttunDeckView(store, () => true, _ => throw new InvalidOperationException(),
            new GeuttunDeckLauncher(new WindowsLaunchMonitor(() => displays), _ => throw new InvalidOperationException()),
            () => clip, value => clip = value);
        var host = new ProPigWindow("검사 창", 1090, 610, "그뚠뎃") { Content = view, ShowInTaskbar = false };
        host.UseWidgetFrame();
        var keys = (UniformGrid)view.FindName("Keys");
        var pages = (UniformGrid)view.FindName("PageChips");
        var notice = (Button)view.FindName("UndoNotice");
        var feedback = (TextBlock)view.FindName("Feedback");
        Button Slot(int index) => (Button)keys.Children[index];
        Button Home() => pages.Children.OfType<Button>().Single(b => AutomationProperties.GetAutomationId(b) == "GeuttunXLPage-home");
        Rect Bounds(FrameworkElement element) => element.TransformToAncestor(host).TransformBounds(new Rect(element.RenderSize));
        void Drain() => host.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        void Click(Button button)
        {
            button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, button));
            Drain();
        }
        try
        {
            host.Show(); host.Activate(); Drain();
            var initial = Bounds(Slot(31));
            Need(Slot(5).Focus() && ApplicationCommands.Copy.CanExecute(null, Slot(5)), "Copy page shortcut in run mode.");
            ApplicationCommands.Copy.Execute(null, Slot(5)); Drain();
            var copied = Bounds(Slot(31));
            Need(clip != null && feedback.IsVisible && Slot(13).Focus(), "Copy feedback visible with a focused destination.");
            ApplicationCommands.Paste.Execute(null, Slot(13)); Drain();
            var pasted = Bounds(Slot(31));
            Need(notice.IsVisible && store.Read().Pages.Single(p => p.Id == "home").Keys[13] == key, "Pasted page and undo button.");
            GeuttunDeckEditorFlowChecks.Capture(host, "usage-paste.png");
            var row = (Panel)view.FindName("MonitorChips");
            Need(!row.IsVisible, "Monitor choices are collapsed until the user opens them.");
            Click((Button)view.FindName("ScreenToggle"));
            Drain();
            void FullCaptions()
            {
                var names = row.Children.OfType<Button>().Select(b => (TextBlock)b.Content).ToArray();
                Need(notice.IsVisible && names[5].Text == displays[4].Label, "Desktop width should retain monitor directions and undo.");
                foreach (var text in names.Append((TextBlock)view.FindName("LayoutNoticeText")))
                {
                    var full = new TextBlock { Text = text.Text, FontFamily = text.FontFamily, FontSize = text.FontSize, FontWeight = text.FontWeight };
                    full.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                    Need(text.ActualWidth + 1 >= full.DesiredSize.Width,
                        $"Desktop label at {host.ActualWidth:F1} trimmed, got {text.Text} {text.ActualWidth:F1} of {full.DesiredSize.Width:F1}.");
                }
            }
            FullCaptions();
            Click(Slot(13));
            Need(store.Read().ActivePageId == other, "Pasted key opens the same page.");
            Click(Home());
            Need(Home().Focus(), "Returned to the home page tab.");
            var handled = GeuttunDeckInspectorChecks.SendKey(Home(), Key.Z, ModifierKeys.Control);
            Drain();
            var result = store.Read().Pages.Single(p => p.Id == "home").Keys;
            Console.WriteLine($"HOME last key idle={initial}, copy={copied}, paste={pasted}, tab undo={handled}");
            Need(handled && result[5] == key && !result.ContainsKey(13), "Ctrl+Z from the page tab undoes the paste only.");
            Need(initial == copied && copied == pasted, "Status notices must not shift keys during copy/paste.");
            Need(GeuttunDeckInspectorChecks.SendKey(Home(), Key.Y, ModifierKeys.Control) &&
                store.Read().Pages.Single(p => p.Id == "home").Keys[13] == key, "Redo from the page tab restores the shortcut.");
            Console.WriteLine("PASS Home tab undo/redo after navigation and stable key bounds during copy and paste.");
            Drain();
            void VerifyPaste(FrameworkElement surface, string capture)
            {
                var width = surface.ActualWidth;
                var height = surface.ActualHeight;
                var pageKeys = Bounds(Slot(31));
                Need(Slot(5).Focus(), "Focus before repeat paste.");
                ApplicationCommands.Copy.Execute(null, Slot(5));
                Need(Slot(15).Focus(), "Empty slot focus.");
                ApplicationCommands.Paste.Execute(null, Slot(15)); Drain();
                var destination = Bounds(Slot(15));
                var undo = Bounds(notice);
                var screens = (Panel)view.FindName("MonitorChips");
                var hit = host.InputHitTest(new Point(undo.Left + undo.Width / 2, undo.Top + undo.Height / 2)) as DependencyObject;
                Need(notice.IsVisible && undo.Bottom <= host.ActualHeight && undo.Right <= host.ActualWidth &&
                    hit != null && (hit == notice || notice.IsAncestorOf(hit)) && !destination.IntersectsWith(undo) &&
                    screens.Children.OfType<Button>().All(b => !Bounds(b).IntersectsWith(undo)),
                    $"Undo is visible and separately tappable at {width}x{height}, {undo}.");
                if (width >= 960)
                {
                    FullCaptions();
                    Need(Bounds(Slot(31)) == pageKeys, $"Status shifted keys at {width}.");
                }
                if (width >= 1200 && width >= 2.65 * height)
                {
                    Rect Target(FrameworkElement button) =>
                        button.TransformToAncestor(surface).TransformBounds(new Rect(button.RenderSize));
                    var touchUndo = Target(notice);
                    var touchKey = Target(Slot(15));
                    Need(new Rect(surface.RenderSize).Contains(touchUndo) && new Rect(surface.RenderSize).Contains(touchKey)
                        && touchUndo.Height >= 44 && touchUndo.Width >= 44 && touchKey.Height >= 44 && touchKey.Width >= 44,
                        $"Touch targets at {width}x{height}, undo={touchUndo}, key={touchKey}.");
                    Console.WriteLine($"INFO {capture} at {surface.RenderSize} DIP, undo={touchUndo.Size}, key={touchKey.Size}.");
                    if (surface == view && height <= 360)
                    {
                        Need(GeuttunDeckInspectorChecks.SendKey(view, Key.F1), "Show the guide after pasting.");
                        Drain();
                        var viewport = (ScrollViewer)view.FindName("MonitorViewport");
                        var guide = (Button)view.FindName("WelcomeClose");
                        Need(guide.IsVisible && viewport.ScrollableHeight == 0 && Bounds(Slot(31)) == pageKeys,
                            $"Guide shifted the grid or clipped an action at {width}x{height}.");
                        foreach (var command in new[] { notice, guide, (Button)view.FindName("DeckTools") })
                        {
                            var rect = Target(command);
                            var point = new Point(rect.Left + rect.Width / 2, rect.Top + rect.Height / 2);
                            Need(new Rect(surface.RenderSize).Contains(rect) && rect.Width >= 44 && rect.Height >= 44 &&
                                surface.InputHitTest(point) is DependencyObject child && (child == command || command.IsAncestorOf(child)),
                                $"Guide obscured {command.Name} at {width}x{height}.");
                        }
                        GeuttunDeckEditorFlowChecks.Capture(surface, capture + "-help.png");
                        Need(GeuttunDeckInspectorChecks.SendKey(view, Key.Escape), "Close the guide.");
                        Drain();
                        Need(!guide.IsVisible && Bounds(Slot(31)) == pageKeys, "Grid moved after closing the guide.");
                        FullCaptions();
                    }
                }
                GeuttunDeckEditorFlowChecks.Capture(surface, capture + ".png");
                Click(notice);
                Need(!store.Read().Pages.Single(p => p.Id == "home").Keys.ContainsKey(15), "Only the new copy is removed.");
            }
            foreach (var (width, height) in new[] { (420, 320), (790, 460), (960, 550), (1024, 610), (1090, 610), (1280, 360), (2560, 720) })
            {
                host.Width = width; host.Height = height; Drain();
                Console.WriteLine($"INFO window requested {width}x{height}, measured {host.RenderSize}.");
                VerifyPaste(host, $"usage-notice-{width}");
            }
            Need(Slot(13).Focus(), "Set previous key.");
            var next = Slot(5);
            next.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Right)
                { RoutedEvent = UIElement.PreviewMouseRightButtonDownEvent, Source = next });
            next.ContextMenu.PlacementTarget = next;
            next.ContextMenu.IsOpen = true; Drain();
            Need(LogicalTreeHelper.GetParent(next.ContextMenu) is Popup { PopupAnimation: PopupAnimation.None } &&
                next.TryFindResource(SystemParameters.MenuPopupAnimationKey) is PopupAnimation.None &&
                ((Popup)view.FindName("GridPicker")).PopupAnimation == PopupAnimation.None &&
                ((Popup)view.FindName("FinderPopup")).PopupAnimation == PopupAnimation.None,
                "The deck menu, grid and finder must be ready without an animated popup.");
            next.ContextMenu.IsOpen = false; Drain();
            Need(next.IsKeyboardFocused, "Dismissed right click left focus on another key.");
            Console.WriteLine("PASS Right-click then dismiss targets the clicked key, with no extra launch.");

            // Windows can clamp the HWND to 1044 DIP on a 1024-wide runner. In
            // addition to the real-window hit tests, always exercise both full
            // touch panels inside a smaller host. Measure in the panel's own DIP.
            host.Content = null;
            host.Width = 900;
            host.Height = 540;
            host.Content = new Viewbox { Child = view, Stretch = Stretch.Uniform };
            foreach (var (width, height) in new[] { (1200, 256), (1280, 274), (1280, 360), (2560, 720) })
            {
                view.Width = width; view.Height = height; Drain();
                Need(view.RenderSize == new Size(width, height), $"Panel measured {view.RenderSize}, expected {width}x{height}.");
                VerifyPaste(view, height < 360 ? $"usage-touch-{width}-{height}" : $"usage-touch-{width}");
            }
            Console.WriteLine("PASS Seven window sizes plus four touch panels, separate undo targets and stable desktop labels.");

            var profile = store.ActiveProfile(store.Read());
            var grouped = store.CreateGroup(profile, "home", new Dictionary<int, GeuttunDeckKey?> { [5] = key });
            var owner = grouped.Pages.Single(p => p.Id == "home").Keys[5];
            var nested = store.OpenGroup(profile, "home", 5, owner);
            view.Width = 1200;
            view.Height = 256;
            view.ReloadProfiles();
            Drain();
            Need(Slot(1).Focus(), "Focus the first key inside a folder.");
            ApplicationCommands.Copy.Execute(null, Slot(1));
            Need(Slot(15).Focus(), "Focus the destination in the folder.");
            ApplicationCommands.Paste.Execute(null, Slot(15));
            Drain();
            Need(notice.IsVisible && GeuttunDeckInspectorChecks.SendKey(view, Key.F1), "Open F1 over the folder receipt.");
            Drain();
            var viewer = (ScrollViewer)view.FindName("MonitorViewport");
            var wheel = new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, -120)
                { RoutedEvent = UIElement.PreviewMouseWheelEvent, Source = row };
            Need(viewer.ScrollableHeight > 0, "The narrow folder must leave room to scroll the receipt.");
            GeuttunDeckEditorFlowChecks.Capture(view, "usage-folder-help.png");
            row.RaiseEvent(wheel);
            Drain();
            Need(wheel.Handled && viewer.VerticalOffset > 0 && store.Read().SelectedMonitorId == nested.SelectedMonitorId,
                "Scrolling a receipt must not select a different display.");
            GeuttunDeckEditorFlowChecks.Capture(view, "usage-folder-undo.png");
            Need(GeuttunDeckInspectorChecks.SendKey(view, Key.Escape), "Close F1 inside the folder.");
            Drain();
            Need(viewer.VerticalOffset == 0 && viewer.ScrollableHeight == 0 && store.Read().ActivePageId == nested.ActivePageId,
                "Closing F1 must not leave the current folder or the toolbar scrolled out of view.");
            Click(notice);
            Need(!store.Read().Pages.Single(p => p.Id == nested.ActivePageId).Keys.ContainsKey(15), "Undo inside the folder.");
            Console.WriteLine("PASS Folder with guide, wheel scroll, unchanged monitor selection, escape and undo.");
        }
        finally { host.Close(); }
    }

    private static void CheckArtworkSwap(string folder)
    {
        static string Art(string pose)
        {
            using var file = Application.GetResourceStream(
                new Uri($"pack://application:,,,/ProPig.Habits;component/Assets/Launcher/geuttun-{pose}.png"))!.Stream;
            using var data = new MemoryStream();
            file.CopyTo(data);
            return GeuttunDeckArtwork.Import(data);
        }
        var seen = new List<GeuttunDeckKey>();
        var store = new GeuttunDeckStore(folder, null, GeuttunDeckKind.XL)
        {
            PreviewExternal = key => { seen.Add(key); return "✓"; }
        };
        var left = new GeuttunDeckKey("집중", "web", "https://example.org/work", "#24555B", "globe", Art("think"));
        var right = new GeuttunDeckKey("휴식", "web", "https://example.org/rest", "#40586A", "globe", Art("rest"));
        var first = store.AddPage("업무").ActivePageId;
        store.SetKey(first, 0, left);
        var second = store.AddPage("일상").ActivePageId;
        store.SetKey(second, 0, right);
        var deck = new GeuttunDeckView(store, () => true, _ => throw new InvalidOperationException(),
            new GeuttunDeckLauncher(start: _ => throw new InvalidOperationException()));
        var host = new Window { Content = deck, Width = 1050, Height = 570, ShowInTaskbar = false };
        try
        {
            host.Show();
            var keys = (UniformGrid)deck.FindName("Keys");
            for (int i = 0; i < 20; i++)
            {
                var key = i % 2 == 0 ? left : right;
                var page = i % 2 == 0 ? first : second;
                store.SelectPage(page);
                deck.ReloadProfiles();
                host.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                var slot = (Button)keys.Children[0];
                Need(Visuals<Image>(slot).Any(image => image.Source == GeuttunDeckArtwork.Preview(key.Image)) &&
                     Visuals<TextBlock>(slot).Any(text => text.Text == key.Title) &&
                     AutomationProperties.GetName(slot).Contains(key.Title) &&
                     (slot.Background as SolidColorBrush)?.Color.ToString() == "#FF" + key.Color[1..],
                     $"Wrong key artwork, caption or color at switch {i}.");
                slot.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, slot));
                Need(seen.Count == i + 1 && seen[i] == key, "A previous page's target remained active.");
            }
            store.SetKey(second, 0, right with { Image = null });
            deck.ReloadProfiles();
            host.UpdateLayout();
            Need(!Visuals<Image>(keys.Children[0]).Any(), "A removed photo survived the page change.");
            Console.WriteLine("PASS 20 picture switches, title, color, accessibility, activation and fallback after clearing art.");
        }
        finally { host.Close(); }
    }

    private static void CheckConcurrentEdit(string folder)
    {
        var store = new GeuttunDeckStore(folder, null, GeuttunDeckKind.XL) { ToggleAudio = (_, _) => "✓ 모의 전환" };
        var page = store.AddPage("변경 확인").ActivePageId;
        var original = new GeuttunDeckKey("오디오", "audio", "mic", "#24555B", "globe");
        store.SetKey(page, 0, original);
        var seen = new GeuttunDeckStore.LaunchObservation();
        static void Unexpected(string target) => throw new InvalidOperationException("Unexpected dispatch " + target);
        store.RunAsync(page, 0, () => true, Unexpected, original, new GeuttunDeckLauncher(start: _ => Unexpected("process")),
            0, observation: seen).GetAwaiter().GetResult();
        var partner = new GeuttunDeckStore(folder, null, GeuttunDeckKind.XL);
        partner.SetKey(page, 0, original with { Title = "동시 편집" });
        Need(store.ReadAfterLaunch(seen).Pages.Single(p => p.Id == page).Keys[0].Title == "동시 편집",
            "A concurrent edit must invalidate the dispatch read.");
        Console.WriteLine("PASS simultaneous write invalidates post-launch feedback.");
    }

    private static void FirstRun(GeuttunDeckStore store)
    {
        var entry = WidgetEntry.ForSurface(DesktopSurface.GeuttunXL);
        var host = new ProPigWindow("검사 창", 970, 550, entry.Label);
        host.UseWidgetFrame();
        var view = new GeuttunDeckView(store, () => true, _ => throw new InvalidOperationException());
        host.Content = view;
        var placement = new DesktopWidgetPlacement();
        host.ApplyNativePresentation = view.ApplyPresentation;
        host.AddWidgetMenu(entry, () => { }, _ => { }, () => { }, () => { }, _ => { }, () => [], () => { },
            change => { placement.Window = change(placement.Window); host.ApplyPresentation(placement); });
        void Drain() => host.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        void Tap(string name)
        {
            var button = (Button)view.FindName(name);
            Need(button.IsVisible && button.IsEnabled, name + " not available");
            button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, button));
            Drain();
        }
        void Help()
        {
            // Plain F1 and Shift+F1 are different gestures. Specify each on the
            // private test thread, including when another window has a modifier down.
            var title = (TextBlock)view.FindName("WelcomeTitle");
            var before = title.Text;
            Need(!GeuttunDeckInspectorChecks.SendKey(view, Key.F1, ModifierKeys.Shift) && title.Text == before,
                "A modified F1 must not change the help panel.");
            Need(GeuttunDeckInspectorChecks.SendKey(view, Key.F1), "F1 ignored");
            Drain();
            Need(title.IsVisible && title.Text == "키 사용법", "F1 did not show the keyboard guide.");
        }
        try
        {
            host.ApplyPresentation(placement);
            host.Show();
            Drain();
            var welcome = (Border)view.FindName("Welcome");
            Need(welcome.IsVisible && ((Image)view.FindName("WelcomeFace")).Source != null, "Brand welcome missing");
            GeuttunDeckEditorFlowChecks.Capture(host, "usage-welcome.png");
            var keys = (UniformGrid)view.FindName("Keys");
            Need(keys.Children.Count == 32 && keys.Children[1] is Button { ToolTip: ToolTip { Content: string tip } } vacant &&
                tip.Split("Ctrl+V").Length == 2 && AutomationProperties.GetHelpText(vacant).Split("Ctrl+V").Length == 2,
                "Paste must be announced exactly once, both on hover and for a screen reader.");
            Help();
            Tap("WelcomeClose");
            Need(!welcome.IsVisible && placement.Window.Deck?.HideWelcome == true, "Welcome dismissal did not persist.");
            Help();
            Need(welcome.IsVisible, "Help should remain accessible.");
            Tap("WelcomeLink");
            Need(!welcome.IsVisible && view.IsEditing, "Quick link did not enter key edit.");
            var nav = (Button)keys.Children[31];
            Need(AutomationProperties.GetName(nav).Contains("다음 페이지", StringComparison.Ordinal) &&
                Visuals<TextBlock>(nav).Any(t => t.IsVisible && t.Text == "다음"),
                "Do not orphan the final character of the default page caption in the 8-column editor.");
            Need(Grid.GetRow((Grid)view.FindName("XlPager")) == 0 &&
                (string)((Button)view.FindName("ProfileBatch")).Content == "프로필 관리",
                "A single profile needs direct management and one edit toolbar.");
            var address = Visuals<TextBox>(view).Single(x => x.IsVisible && AutomationProperties.GetName(x) == "동작 대상");
            var indicator = Visuals<TextBlock>(view).Single(x => AutomationProperties.GetAutomationId(x) == "XLKeySaveState");
            var retry = Visuals<Button>(view).Single(x => AutomationProperties.GetAutomationId(x) == "XLKeyRetrySave");
            var path = store.FilePath;
            if (!File.Exists(path)) store.SelectPage("home");
            var initial = File.ReadAllBytes(path);
            var previousStage = path + ".tmp";
            File.WriteAllText(previousStage, "previous-run");
            address.Focus();
            address.Text = "https://example.org/verify";
            Need(indicator.Text == "입력 중", "Typing must never show a stale success.");
            using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                Need(!view.FlushInspectorEdit(), "Saving over a file which denies replacement must fail.");
                Drain();
                Need(retry.IsVisible && address.Text == "https://example.org/verify" && initial.SequenceEqual(File.ReadAllBytes(path)),
                    "A transient failure lost the draft or changed the saved file.");
                GeuttunDeckEditorFlowChecks.Capture(host, "usage-retry.png");
            }
            retry.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, retry));
            Drain();
            Need(!retry.IsVisible && indicator.IsVisible && indicator.Text == "저장됨",
                $"Retry visibility={retry.IsVisible}, label visibility={indicator.IsVisible}, text={indicator.Text}");
            Need(File.ReadAllText(previousStage) == "previous-run" &&
                Directory.GetFiles(Path.GetDirectoryName(path)!, "*.tmp").Length == 1,
                "Leaked an incomplete write or overwrote a previous temporary file.");
            Need(Visuals<TextBlock>(view).Single(x => AutomationProperties.GetAutomationId(x) == "XLKeyPreviewTitle").Text
                == "example.org", "The preview must agree with the stored automatic title.");
            GeuttunDeckEditorFlowChecks.Capture(host, "usage-saved.png");
            Console.WriteLine("PASS denied replacement preserves input, last good profile and old stage; explicit retry saves the draft.");
            Tap("ProfileBatch");
            var menu = ((Button)view.FindName("ProfileMenu")).ContextMenu;
            Need(menu is { IsOpen: true } && menu.Items.OfType<MenuItem>().Any(m => Equals(m.Header, "프로필 추가…")),
                "New users must be able to create a profile from the editor.");
            Need(LogicalTreeHelper.GetParent(menu!) is Popup { PopupAnimation: PopupAnimation.None },
                "The profile menu must not wait for animated presentation.");
            menu!.IsOpen = false;
            Drain();
            Tap("Edit");
            var home = store.Read().Pages.Single(p => p.Id == "home");
            Need(!welcome.IsVisible && home.Keys[1] is { Action: "web", Target: "https://example.org/verify" } &&
                home.Keys[0].Action == "widget" && home.Keys[31].Action == "next-page", "URL replaced a different key.");
            GeuttunDeckEditorFlowChecks.Capture(host, "usage-registered.png");
            host.Width = 455;
            host.Height = 356;
            Drain();
            Need(!welcome.IsVisible && keys.ActualWidth > 0 && keys.ActualHeight > 0 &&
                Grid.GetRow((Grid)view.FindName("XlPager")) == 0, "Compact deck lost its grid or left a blank toolbar.");
            GeuttunDeckEditorFlowChecks.Capture(host, "usage-compact.png");
            Console.WriteLine("PASS welcome, F1, web link on first real vacancy, save, compact size and no duplicate prompt.");
        }
        finally { host.Close(); }
    }

    private static void HundredCycles(GeuttunDeckStore store, string directory)
    {
        var watch = Stopwatch.StartNew();
        var original = store.ActiveProfile(store.Read());
        var other = store.ActiveProfile(store.AddProfile("집중"));
        string page = store.AddPage("반복").ActivePageId;
        var dock = store.LinkedLauncher;
        var state = dock.Add(0, null, "연결", [new("팀 문서", "web", "https://example.org/data")]);
        var group = state.Groups.Single();
        var link = state.ActiveProfileId + "/" + group.Id;
        for (int i = 0; i < 100; i++)
        {
            var first = new GeuttunDeckKey("작업 " + i, "timer", (1 + i).ToString(), "#225248", "clock");
            var second = new GeuttunDeckKey("연결", "launcher-group", link, "#40586A", "grid");
            store.ApplySlotChanges(other, page, [new(1, null, first), new(2, null, second)], kind: GeuttunDeckBatchKind.Paste);
            var exchanged = store.SwapKeys(page, 1, 2, first, second);
            var undone = store.ApplyHistory(false, exchanged)!.Value.State;
            Need(undone.Pages.Single(p => p.Id == page).Keys[1] == first, "Swap undo " + i);
            var redone = store.ApplyHistory(true, undone)!.Value.State;
            Need(redone.Pages.Single(p => p.Id == page).Keys[2] == first, "Swap redo " + i);
            state = dock.Remove(state.Revision, group.Id);
            Need(state.Groups.Count == 0, "Launcher clear " + i);
            state = dock.RestoreCleared(state.Revision, state.ActiveProfileId, group);
            store.SelectProfile(original);
            store.SelectProfile(other);
            var reopened = new GeuttunDeckStore(directory, null, GeuttunDeckKind.XL);
            var persisted = reopened.Read();
            var keys = persisted.Pages.Single(p => p.Id == page).Keys;
            Need(reopened.ActiveProfile(persisted) == other && persisted.ActivePageId == page &&
                keys[1] == second && keys[2] == first && reopened.LinkedLauncher.Read().Groups.Single() is { } loaded &&
                loaded.Id == group.Id && loaded.Slot == group.Slot, "Reload or group ID changed " + i);
            store.ApplySlotChanges(other, page, [new(1, second, null), new(2, first, null)]);
        }
        foreach (string file in new[] { store.FilePath, dock.FilePath })
        {
            var backups = GeuttunDeckSnapshots.FolderFor(file);
            Need(Directory.GetFiles(Path.Combine(backups, "recent"), "*.json").Length == 20 &&
                Directory.GetFiles(Path.Combine(backups, "daily"), "*.json").Length is 1 or 2 &&
                Directory.GetFiles(backups, "*.json").Length == 0 &&
                !Directory.EnumerateFiles(backups, "*.tmp", SearchOption.AllDirectories).Any(), "Rotation did not bound backups.");
        }
        Console.WriteLine($"PASS 100 end-to-end cycles of batch paste, swap, undo/redo, launcher clear/restore, profile switch, fresh read and clear in {watch.ElapsedMilliseconds}ms.");
    }
}
