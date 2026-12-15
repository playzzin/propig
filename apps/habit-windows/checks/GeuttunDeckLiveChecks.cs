using System.IO;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Wpf;
using ProPig.Habits;

internal static class GeuttunDeckLiveChecks
{
    private const string Prefix = "propig-deck-ui-", Marker = ".deck-ui-fixture";

    internal static bool TryRun(string[] args)
    {
        if (args is ["--widget-native-decks"]) { Run(); return true; }
        if (args is not ["--widget-native-decks", "edit" or "restore", _]) return false;
        var profile = new DirectoryInfo(Path.GetFullPath(args[2]));
        if (!DesktopLayerChecks.OnFixtureDesktop() || !string.Equals(profile.Parent?.FullName,
                Path.TrimEndingDirectorySeparator(Path.GetTempPath()), StringComparison.OrdinalIgnoreCase) ||
            !profile.Name.StartsWith(Prefix, StringComparison.Ordinal) || profile.Attributes.HasFlag(FileAttributes.ReparsePoint) ||
            File.ReadAllText(Path.Combine(profile.FullName, Marker)) != profile.Name)
            throw new InvalidOperationException("A deck check requires its disposable profile on a fixture desktop.");
        Environment.SetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER", Path.Combine(profile.FullName, "WidgetBrowser"));
        try { WidgetSessionChecks.RunNativeDeckPhase(profile.FullName, args[1] == "restore"); }
        catch (Exception error) { File.WriteAllText(Path.Combine(profile.FullName, ".failure"), error.ToString()); throw; }
        return true;
    }

    private static string RetiredData(string root) => Path.Combine(root, "GeuttunDecks", PublicWidgetView.AccountProfileName(null), "n4.json");

    internal static void Run()
    {
        var profile = Directory.CreateTempSubdirectory(Prefix);
        try
        {
            File.WriteAllText(Path.Combine(profile.FullName, Marker), profile.Name);
            var old = System.Text.Json.JsonSerializer.Deserialize<Choices>(
                """{"GuestWidgets":["clock","mirabox-n4","geuttun-n4"],"DesktopWidgets":{"Clock":{"Width":641},"GeuttunN4":{"Width":519},"MiraBoxN4":{"Width":470}}}""")!;
            var mixed = DesktopLayout.FromLegacy(old);
            mixed.MigrateDecks();
            if (!mixed.GuestWidgets.SetEquals(["clock"]) || mixed.FindPlacement("clock")?.Width != 641 ||
                mixed.FindPlacement("geuttun-n4")?.Width != 519 || mixed.FindPlacement("mirabox-n4")?.Width != 470)
                throw new InvalidOperationException("An old N4 surface must remain readable without loss of other window geometry.");
            var state = new WidgetLayoutStore(profile.FullName, null);
            state.ReadOrUpdate(layout =>
            {
                layout.GuestWidgets.UnionWith(["geuttun-n4", "mirabox-n4"]);
                layout.Placements["geuttun-n4"] = new() {Width = 523};
                layout.Placements["geuttun-xl"] = new() {Width = 560};
            });
            var retired = RetiredData(profile.FullName);
            Directory.CreateDirectory(Path.GetDirectoryName(retired)!);
            File.WriteAllText(retired, """{"Version":1,"ActivePageId":"home","Pages":[{"Id":"home","Name":"기존 N4 키","Keys":{}}]}""");
            var bytes = File.ReadAllBytes(retired);
            foreach (var step in new[] { "edit", "restore" })
            {
                try { DesktopLayerChecks.RunOnFixtureDesktop($"--widget-native-decks {step} \"{profile.FullName}\"", 60000); }
                catch (Exception error) when (File.Exists(Path.Combine(profile.FullName, ".failure")))
                { throw new InvalidOperationException(File.ReadAllText(Path.Combine(profile.FullName, ".failure")), error); }
            }
            var saved = state.ReadOrUpdate();
            if (saved.GuestWidgets.Any(GeuttunDeckRoutes.IsRetired) || saved.FindPlacement("geuttun-n4")?.Width != 523 ||
                !File.ReadAllBytes(retired).AsSpan().SequenceEqual(bytes))
                throw new InvalidOperationException("Retire only N4 open flags; keep its saved coordinates and key file.");
            if (saved.FindPlacement("geuttun-xl")?.Width != 560)
                throw new InvalidOperationException("편집 중 넓힌 그뚠뎃 너비를 실행 모드 배치에 저장하면 안 됩니다.");
            Console.WriteLine("PASS native XL editing and two-process restoration. Retired N4 links and startup records open no window and preserve key data.");
        }
        finally { profile.Delete(recursive: true); }
    }
}

internal static partial class WidgetSessionChecks
{
    internal static void RunNativeDeckPhase(string directory, bool restore)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                HabitApp.EnablePerMonitorDpi();
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                app.Resources.MergedDictionaries.Add(new ResourceDictionary
                { Source = new Uri("pack://application:,,,/ProPig.Habits;component/HabitTheme.xaml") });
                var sessionRequests = 0;
                var controller = new HabitApp(directory, (_, _) =>
                { sessionRequests++; throw new InvalidOperationException("Local decks cannot request a web session."); }, widgetCatalog: LegacyWidgetFixtures.Catalog);
                if (!restore)
                {
                    // An older shortcut can arrive while startup is still restoring the valid XL window.
                    controller.QueueStartupPanel("mirabox");
                    controller.QueueStartupPanel("geuttun-xl");
                    controller.QueueStartupPanel("geuttun-n4");
                }
                controller.Attach(app, startup: true);
                app.Startup += (_, _) => app.Dispatcher.InvokeAsync(async () =>
                {
                    try
                    {
                        await WaitFor(() => controller.SessionRestored, "The guest session did not restore.");
                        await ExerciseNativeDecks(app, controller, directory, restore);
                        Check(sessionRequests == 0 && !Directory.Exists(Path.Combine(directory, "WidgetBrowser")),
                            "Native deck Windows must work without creating a WebView2 profile or session.");
                    }
                    catch (Exception error) { failure = error; }
                    finally { app.Shutdown(); }
                }, DispatcherPriority.ApplicationIdle);
                app.Run();
            }
            catch (Exception error) { failure = error; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private static async Task ExerciseNativeDecks(Application app, HabitApp controller, string directory, bool restore)
    {
        const string pageName = "검사 페이지", title = "페이지 넘기기", color = "#125A6C";
        const int slot = 21;
        ProPigWindow? WindowFor(string id) => app.Windows.OfType<ProPigWindow>().SingleOrDefault(w => w.SurfaceName == WidgetEntry.ById(id)?.Label);
        GeuttunDeckView Native(ProPigWindow window, int capacity)
        {
            window.UpdateLayout();
            var view = Visuals<GeuttunDeckView>(window).Single();
            var buttons = Visuals<Button>(view).Where(b => b.IsVisible && AutomationProperties.GetAutomationId(b).StartsWith("GeuttunDeckSlot", StringComparison.Ordinal)).ToArray();
            Check(buttons.Length == capacity && Enumerable.Range(1, capacity).All(i => buttons.Count(b => AutomationProperties.GetAutomationId(b) == $"GeuttunDeckSlot{i}") == 1) &&
                !Visuals<WebView2>(window).Any() && !Visuals<LocalPcWidgetView>(window).Any(),
                $"Expected exactly {capacity} accessible slots in the standalone native deck.");
            return view;
        }
        Button Slot(GeuttunDeckView view) => Visuals<Button>(view).Single(b => AutomationProperties.GetAutomationId(b) == $"GeuttunDeckSlot{slot}");
        string? Selected(GeuttunDeckView view) => (((ComboBox)view.FindName("Pages")).SelectedItem as ComboBoxItem)?.Content as string;
        var xs = new GeuttunDeckStore(directory, null, GeuttunDeckKind.XL, widgetCatalog: LegacyWidgetFixtures.Catalog);
        void CheckEdited(GeuttunDeckView view)
        {
            var saved = xs.Read();
            var page = saved.Pages.Single(p => p.Id == saved.ActivePageId);
            Check(Selected(view) == pageName && AutomationProperties.GetName(Slot(view)).Contains(title) &&
                page.Name == pageName && page.Keys[slot-1] == new GeuttunDeckKey(title, "next-page", "", color, "star"),
                "The edited XL page, slot, action, color and icon must survive restoration.");
        }
        await WaitFor(() => WindowFor("geuttun-xl") is {IsVisible: true}, "XL should be open after initial activation or saved-session restoration.");
        var xw = WindowFor("geuttun-xl")!;
        var xl = Native(xw, 32);
        const string xlTitle = "그뚠뎃 그뚠xl 위젯";
        Check(xw.Title == xlTitle && xw.SurfaceName == "그뚠뎃", "MiraBox와 Stream Dock이 찾는 그뚠뎃 창과 위젯 제목을 유지합니다.");
        Check(!app.Windows.OfType<Window>().Any(w => w.Title.Contains("N4", StringComparison.OrdinalIgnoreCase)),
            "A retired N4 startup record must not create a window.");
        if (!restore)
        {
            controller.ActivatePanel("mirabox");
            Check(ReferenceEquals(WindowFor("geuttun-xl"), xw), "The old XL route reuses XL.");
            ClickButton(NamedButton(xl, "키 편집"));
            var more = (Button)xl.FindName("PageMenu");
            ClickButton(more);
            var menu = PresentationSource.CurrentSources.OfType<HwndSource>().Select(p => p.RootVisual).OfType<DependencyObject>()
                .SelectMany(Visuals<ContextMenu>).Single(m => m.IsOpen && m.PlacementTarget == more);
            var add = menu.Items.OfType<MenuItem>().Single(i => Equals(i.Header, "페이지 추가…"));
            menu.IsOpen = false;
            await EditDialog(() => add.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, add)), d => Field<TextBox>(d, "페이지 이름").Text = pageName);
            ClickButton(Slot(xl));
            xw.UpdateLayout();
            var panel = (GroupBox)xl.FindName("InspectorHost");
            Check(panel.IsVisible && xw.Title == xlTitle && !xw.OwnedWindows.OfType<Window>().Any(w => w.IsVisible),
                "실제 위젯의 편집 패널은 기존 제목을 유지합니다.");
            var advanced = Visuals<Expander>(panel).Single(expander => AutomationProperties.GetAutomationId(expander) == "XLAdvancedOptions");
            Check(!advanced.IsExpanded, "세션에서 처음 연 고급 옵션은 접혀 있습니다.");
            advanced.IsExpanded = true;
            Field<TextBox>(panel, "키 이름").Text = title;
            Choose(panel, "키 동작", "next-page");
            Field<TextBox>(panel, "키 색상 코드").Text = color;
            Choose(panel, "기본 아이콘", "star");
            CheckEdited(xl);
            ClickButton(NamedButton(xl, "편집 완료"));
            ClickButton(Slot(xl));
            Check(Selected(xl) == "홈", "The edited key must actually move to the next page.");
            ClickButton((Button)xl.FindName("Previous"));
            CheckEdited(xl);
            xw.RequestClose();
            await WaitFor(() => WindowFor("geuttun-xl") == null, "XL must close.");
            var openBefore = app.Windows.OfType<Window>().Where(w => w.IsVisible).ToArray();
            foreach (var route in new[] {"mirabox-n4", "geuttun-n4", "settings/mirabox-n4", "settings/geuttun-n4"})
                controller.ActivatePanel(route);
            Check(app.Windows.OfType<Window>().Where(w => w.IsVisible).SequenceEqual(openBefore),
                "Retired N4 links cannot open XL, the main window, or settings.");
            controller.ActivatePanel("mirabox");
            await WaitFor(() => WindowFor("geuttun-xl") is { IsVisible: true }, "XL must be reopenable through the former route.");
            Check(!ReferenceEquals(xw, WindowFor("geuttun-xl")), "Reopening creates a new XL window.");
            xw = WindowFor("geuttun-xl")!;
            xl = Native(xw, 32);
            Check(xw.Title == xlTitle, "기존 MiraBox 경로로 다시 열어도 창 제목을 유지합니다.");
            xl.OpenEditor();
            ClickButton(Slot(xl));
            xw.UpdateLayout();
            Check(Visuals<Expander>(xl).Single(expander => AutomationProperties.GetAutomationId(expander) == "XLAdvancedOptions").IsExpanded,
                "앱 세션에서 그뚠뎃 창을 다시 열어도 고급 옵션 펼침 상태가 유지됩니다.");
            ClickButton(NamedButton(xl, "편집 완료"));
        }
        CheckEdited(xl);
        var screen = (UniformGrid)xl.FindName("MonitorChips");
        Check(screen.IsVisible && screen.Children.Count > 0 && xl.FindName("MonitorChoices") == null,
            "The launch destination is selectable directly from buttons.");
        if (screen.Children.Count > 1)
        {
            var firstDisplay = (Button)screen.Children[1];
            if (!restore)
            {
                ClickButton(firstDisplay);
                Check(xs.Read().SelectedMonitorId != null, "Choosing a real screen persists its stable identity.");
            }
            else Check(AutomationProperties.GetItemStatus(firstDisplay) == "선택됨" &&
                AutomationProperties.GetAutomationId(firstDisplay) == "GeuttunXLMonitor-" + xs.Read().SelectedMonitorId,
                "XL restores the selected launch screen after a process restart.");
        }
        if (!restore)
        {
            var current = ProPigWindow.GetMonitor(xw);
            if (ProPigWindow.WidgetMonitors(true).FirstOrDefault(m => m.Handle != current && m.StableId != null) is {} alternate)
            {
                xw.ApplyPresentation(new() { Window = new() { LockPosition = true } });
                Check(HabitApp.PlaceDeckWidget(xw, alternate.StableId, current).StartsWith('!') && ProPigWindow.GetMonitor(xw) == current,
                    "A locked widget keeps its physical screen.");
                xw.ApplyPresentation(new());
                Check(HabitApp.PlaceDeckWidget(xw, alternate.StableId, current).StartsWith('✓') && ProPigWindow.GetMonitor(xw) == alternate.Handle,
                    "An explicit selection moves only the requested internal widget to its actual physical screen.");
                Check(HabitApp.PlaceDeckWidget(xw, new string('0', 32), current).StartsWith('!') && ProPigWindow.GetMonitor(xw) == current,
                    "A detached preference falls back to the deck screen for this launch.");
            }
        }

        async Task EditDialog(Action open, Action<Window> edit, Window? parent = null)
        {
            parent ??= xw;
            var pending = app.Dispatcher.InvokeAsync(open, DispatcherPriority.Background);
            await WaitFor(() => app.Windows.OfType<Window>().Any(w => w.Owner == parent && w.IsVisible), "Expected an XL-owned editor dialog.");
            var dialog = app.Windows.OfType<Window>().Single(w => w.Owner == parent && w.IsVisible);
            try { dialog.UpdateLayout(); edit(dialog); ClickButton(NamedButton(dialog, "저장")); }
            finally { if (dialog.IsVisible) dialog.Close(); }
            await pending.Task.WaitAsync(TimeSpan.FromSeconds(3));
        }
        static T Field<T>(DependencyObject root, string name) where T : FrameworkElement => Visuals<T>(root).Single(e => AutomationProperties.GetName(e) == name);
        static void Choose(DependencyObject root, string name, string id)
        {
            var combo = Field<ComboBox>(root, name);
            combo.SelectedItem = combo.Items.OfType<ComboBoxItem>().Single(i => Equals(i.Tag, id));
        }
    }
}
