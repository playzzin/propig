using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using ProPig.Habits;

internal static partial class LauncherFeatureChecks
{
    private static void DeckDisplay()
    {
        if(!DesktopLayerChecks.OnFixtureDesktop()) throw new InvalidOperationException();
        HabitApp.EnablePerMonitorDpi();
        var root=Directory.CreateTempSubdirectory();
        var app=new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        app.Resources.MergedDictionaries.Add(new ResourceDictionary
            { Source=new Uri("pack://application:,,,/ProPig.Habits;component/HabitTheme.xaml") });
        _=new WidgetThemeResources(app);
        var store=new GeuttunDeckStore(root.FullName,"display",GeuttunDeckKind.XL);
        var page=store.AddPage("개발").ActivePageId;
        var launcher=store.LinkedLauncher;
        Save(launcher);
        var state=launcher.Read();
        var profile=state.ActiveProfileId;
        var source=state.Groups.Single();
        var destination=store.LinkPages().Single(p=>p.Page==page);
        launcher.LinkToDeck(state.Revision,profile,source.Id,destination,0,false);
        store.SetKey(page,1,new("집중","timer","25","#215D4C","clock"));
        store.SetKey(page,2,new("측정","stopwatch","","#3F5274","clock"));
        for(int i=0;i<5;i++) store.SetKey(page,3+i,GeuttunDeckMedia.All[i].ToKey());
        string[] labels=["그뚠뎃 사용 설명서와 긴 한글 이름이 있는 바로가기","자료실","검증 화면","변경 기록","이슈","일정","회의","스크랩",
            "시안","매출","재고","테스트","원격","예산","일지","도움말"];
        for(int i=0;i<labels.Length;i++) store.SetKey(page,i+8,new(labels[i],"web","https://example.invalid/"+i,
            new[]{"#325677","#265D52","#554478","#805445"}[i%4],new[]{"note","folder","globe","chart"}[i%4]));
        for (int i = 24; i < 32; ++i)
            store.SetKey(page, i, new($"자료 {i + 1}", "web", $"https://example.invalid/{i}", "#275D6A", "globe"));
        var original = store.ActiveProfile(store.Read());
        store.AddProfile("내 작업");
        store.SelectProfile(original);
        var displays = Enumerable.Range(1, 6).Select(n =>
            new WindowsLaunchMonitor.Display(n.ToString("D32"), "test" + n, $"{n} · 화면", n, n == 2)).ToArray();
        var view=new GeuttunDeckView(store,()=>true,_=>throw new InvalidOperationException(),
            new GeuttunDeckLauncher(new WindowsLaunchMonitor(() => displays), _ => throw new InvalidOperationException()));
        var host=new Window {Title="그뚠xl",WindowStyle=WindowStyle.None,ShowInTaskbar=false,Width=900,Height=600,
            Content=new Viewbox {Child=view,Stretch=System.Windows.Media.Stretch.Uniform}};
        try
        {
            view.Width=2560;view.Height=720;
            host.Show();
            Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
            host.UpdateLayout();
            var keys=((UniformGrid)view.FindName("Keys")).Children.OfType<Button>().Where(b=>b.IsVisible).ToArray();
            GeuttunDeckEditorFlowChecks.Capture(view,"deck-touch.png");
            Pass(view.ActualWidth==2560 && view.ActualHeight==720 && keys.Length==32 &&
                keys.All(b=>b.ActualHeight>=44 && b.ActualWidth>=44),
                $"2560x720 WPF touch render {keys.Length} keys, smallest {keys.Min(b=>b.ActualWidth):F0}x{keys.Min(b=>b.ActualHeight):F0}");
            var screens = (Button)view.FindName("ScreenToggle");
            Pass(!((Panel)view.FindName("MonitorChips")).IsVisible && screens.IsVisible, "Resting screen picker is compact.");
            screens.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, screens));
            host.UpdateLayout();
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            VerifyTouchGrid(view, 8, 4);
            VerifyTouchCommands(view);
            foreach (var (width,height) in new[]{(2048,576),(1707,480),(1463,411),(1280,360),(3840,2160)})
            {
                view.Width=width;
                view.Height=height;
                host.UpdateLayout();
                Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
                var visible=((UniformGrid)view.FindName("Keys")).Children.OfType<Button>().Where(b=>b.IsVisible).ToArray();
                VerifyTouchGrid(view, 8, 4);
                if (width != 3840) VerifyTouchCommands(view);
                Pass(visible.Length==keys.Length && visible.All(b=>b.ActualHeight>=44 && b.ActualWidth>=44),
                    $"{width}x{height} logical desktop, {visible.Length} accessible targets, min {visible.Min(b=>b.ActualWidth):F0}x{visible.Min(b=>b.ActualHeight):F0}");
                if(width==1707) GeuttunDeckEditorFlowChecks.Capture(view,"deck-scaled.png");
                if(width==1463) GeuttunDeckEditorFlowChecks.Capture(view,"deck-scaled-175.png");
                if(width==1280) GeuttunDeckEditorFlowChecks.Capture(view,"deck-scaled-200.png");
            }
            var deckProfile = store.ActiveProfile(store.Read());
            VerifyWorkAreas(8, 4);
            void VerifyWorkAreas(int columns, int rows)
            {
                // Vary the usable height (taskbar and frame) in addition to full-screen DPI.
                foreach (var (w, h) in new[] { (2560, 672), (1463, 411), (1463, 480), (1463, 325), (1280, 360),
                             (1280, 336), (1280, 312), (1280, 274), (1200, 256), (1707, 480) })
                {
                    view.Width = w;
                    view.Height = h;
                    host.UpdateLayout();
                    Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                    VerifyTouchGrid(view, columns, rows);
                    VerifyTouchCommands(view);
                    if (h is 274 or 312)
                        GeuttunDeckEditorFlowChecks.Capture(view, $"work-{columns}-{w}-{h}.png");
                    if (h >= 480) continue;
                    if (!GeuttunDeckInspectorChecks.SendKey(view, System.Windows.Input.Key.F1))
                        throw new InvalidOperationException("F1 did not open the touch guide.");
                    Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                    VerifyTouchGrid(view, columns, rows);
                    VerifyTouchCommands(view);
                    if (!GeuttunDeckInspectorChecks.SendKey(view, System.Windows.Input.Key.Escape))
                        throw new InvalidOperationException("Esc did not dismiss the touch guide.");
                    Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                }
            }
            store.SetGrid(deckProfile, new(10, 5));
            view.ReloadProfiles();
            VerifyWorkAreas(10, 5);
            view.Width = 1280;
            view.Height = 360;
            host.UpdateLayout();
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            VerifyTouchGrid(view, 10, 5);
            VerifyTouchCommands(view);
            GeuttunDeckEditorFlowChecks.Capture(view, "deck-50-scaled-200.png");
            host.Hide();
            Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
            Pass(view.ActiveLiveTimerCount==0,"hidden time/volume keys stop sampling");
        }
        finally {host.Close();app.Shutdown();root.Delete(true);}
    }

    private static void VerifyTouchCommands(GeuttunDeckView deck)
    {
        var tools = new[] { "XlProfiles", "ProfileMenu", "ImagePage", "ClipPage", "FindKey", "ModelPitch", "Edit", "ScreenToggle", "DeckTools" }
            .Select(name => (Control)deck.FindName(name)).ToList();
        foreach (var name in new[] { "ProfileChips", "PageChips", "MonitorChips" })
            tools.AddRange(((Panel)deck.FindName(name)).Children.OfType<Button>());
        foreach (var name in new[] { "Previous", "Next", "WelcomeLink", "WelcomeClose" })
            if (deck.FindName(name) is Control { IsVisible: true } command) tools.Add(command);
        var boxes = new List<Rect>();
        foreach (var button in tools)
        {
            var area = button.TransformToAncestor(deck).TransformBounds(new Rect(button.RenderSize));
            var center = new Point(area.Left + area.Width / 2, area.Top + area.Height / 2);
            if (!button.IsVisible || area.Width < 44 || area.Height < 44 || !new Rect(deck.RenderSize).Contains(area) ||
                boxes.Any(b => Rect.Intersect(b, area) is { Width: > .01, Height: > .01 }) ||
                deck.InputHitTest(center) is not DependencyObject hit || hit != button && !button.IsAncestorOf(hit))
                throw new InvalidOperationException($"Touch command {button.Name} ({System.Windows.Automation.AutomationProperties.GetName(button)}) at {deck.RenderSize}, area {area}.");
            boxes.Add(area);
        }
        Pass(boxes.Count >= 16, $"touch commands at {deck.RenderSize}, {boxes.Count} center hits, min {boxes.Min(b => b.Width):F1}x{boxes.Min(b => b.Height):F1} DIP");
    }

    private static void VerifyTouchGrid(GeuttunDeckView deck, int columns, int rows)
    {
        var grid = (UniformGrid)deck.FindName("Keys");
        var buttons = grid.Children.OfType<Button>().Where(b => b.IsVisible).ToArray();
        var boxes = new List<Rect>();
        if (buttons.Length != columns * rows || grid.Columns != columns || grid.Rows != rows)
            throw new InvalidOperationException("A touch row or column is missing.");
        for (int i = 0; i < buttons.Length; i++)
        {
            var button = buttons[i];
            var area = button.TransformToAncestor(deck).TransformBounds(new Rect(button.RenderSize));
            var center = new Point(area.Left + area.Width / 2, area.Top + area.Height / 2);
            if (!Equals(button.Tag, i) || (columns == 8 && PcMiraBoxModel.Slot(MiraBoxFamily.XL, i % 8, i / 8) != i) ||
                area.Width < 44 || area.Height < 44 || !new Rect(deck.RenderSize).Contains(area) ||
                boxes.Any(box => box.IntersectsWith(area)) || deck.InputHitTest(center) is not DependencyObject hit ||
                hit != button && !button.IsAncestorOf(hit))
                throw new InvalidOperationException($"Touch key {i + 1}, grid {columns}x{rows}, {deck.RenderSize}, area {area}");
            boxes.Add(area);
        }
        Pass(true, $"touch {columns}x{rows} at {deck.RenderSize}: visible, no overlap, center hits, min {boxes.Min(b => b.Width):F1}x{boxes.Min(b => b.Height):F1} DIP");
    }
}
