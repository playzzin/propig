using System.IO;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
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

    internal static void Run()
    {
        var profile = Directory.CreateTempSubdirectory(Prefix);
        try
        {
            File.WriteAllText(Path.Combine(profile.FullName, Marker), profile.Name);
            foreach (var step in new[] { "edit", "restore" })
            {
                try { DesktopLayerChecks.RunOnFixtureDesktop($"--widget-native-decks {step} \"{profile.FullName}\"", 60000); }
                catch (Exception error) when (File.Exists(Path.Combine(profile.FullName, ".failure")))
                { throw new InvalidOperationException(File.ReadAllText(Path.Combine(profile.FullName, ".failure")), error); }
            }
            Console.WriteLine("Independent XL/N4 guest Windows: native slots, editing, reopen and two-process restoration passed.");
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
                { sessionRequests++; throw new InvalidOperationException("Local decks cannot request a web session."); });
                if (!restore)
                {
                    // Both shortcuts can be clicked while the first launch is still restoring its session.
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
        var xs = new GeuttunDeckStore(directory, null, GeuttunDeckKind.XL);
        var ns = new GeuttunDeckStore(directory, null, GeuttunDeckKind.N4);
        void CheckEdited(GeuttunDeckView view)
        {
            var saved = xs.Read();
            var page = saved.Pages.Single(p => p.Id == saved.ActivePageId);
            Check(Selected(view) == pageName && AutomationProperties.GetName(Slot(view)).Contains(title) &&
                page.Name == pageName && page.Keys[slot-1] == new GeuttunDeckKey(title, "next-page", "", color, "star"),
                "The edited XL page, slot, action, color and icon must survive restoration.");
        }
        void CheckN4(GeuttunDeckView view, bool customized)
        {
            var pages = (ComboBox)view.FindName("Pages");
            Check(Selected(view) == "홈" && !pages.Items.OfType<ComboBoxItem>().Any(p => Equals(p.Content, pageName)) &&
                ns.Read().Pages.All(p => p.Name != pageName) && File.Exists(ns.FilePath) == customized &&
                (!customized || AutomationProperties.GetName(Visuals<Button>(view).Single(b =>
                    AutomationProperties.GetAutomationId(b) == "GeuttunDeckSlot12")).Contains("N4 전용 노브")),
                "Editing XL must not change the default N4 window or write its independent file.");
        }
        await WaitFor(() => WindowFor("geuttun-xl") is { IsVisible: true } && WindowFor("geuttun-n4") is { IsVisible: true },
            restore ? "Both decks must reopen at app startup without manual activation." : "Both product activation routes must open in guest mode.");
        var xw = WindowFor("geuttun-xl")!;
        var nw = WindowFor("geuttun-n4")!;
        var xl = Native(xw, 32);
        var n4 = Native(nw, 14);
        CheckN4(n4, restore);
        if (!restore)
        {
            controller.ActivatePanel("mirabox");
            controller.ActivatePanel("mirabox-n4");
            Check(ReferenceEquals(WindowFor("geuttun-xl"), xw) && ReferenceEquals(WindowFor("geuttun-n4"), nw),
                "Compatibility routes must reuse the corresponding XL/N4 window.");
            ClickButton(NamedButton(xl, "키 편집"));
            var more = (Button)xl.FindName("PageMenu");
            ClickButton(more);
            var menu = PresentationSource.CurrentSources.OfType<HwndSource>().Select(p => p.RootVisual).OfType<DependencyObject>()
                .SelectMany(Visuals<ContextMenu>).Single(m => m.IsOpen && m.PlacementTarget == more);
            var add = menu.Items.OfType<MenuItem>().Single(i => Equals(i.Header, "페이지 추가…"));
            menu.IsOpen = false;
            await EditDialog(() => add.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, add)), d => Field<TextBox>(d, "페이지 이름").Text = pageName);
            await EditDialog(() => ClickButton(Slot(xl)), d =>
            {
                Field<TextBox>(d, "키 이름").Text = title;
                Choose(d, "키 동작", "next-page");
                Field<TextBox>(d, "키 색상 코드").Text = color;
                Choose(d, "기본 아이콘", "star");
            });
            CheckEdited(xl);
            ClickButton(NamedButton(xl, "편집 완료"));
            ClickButton(Slot(xl));
            Check(Selected(xl) == "홈", "The edited key must actually move to the next page.");
            ClickButton((Button)xl.FindName("Previous"));
            CheckEdited(xl);
            xw.RequestClose();
            await WaitFor(() => WindowFor("geuttun-xl") == null && nw.IsVisible, "Closing XL must leave N4 open.");
            controller.ActivatePanel("mirabox");
            await WaitFor(() => WindowFor("geuttun-xl") is { IsVisible: true }, "XL must be reopenable through the former route.");
            Check(!ReferenceEquals(xw, WindowFor("geuttun-xl")) && ReferenceEquals(nw, WindowFor("geuttun-n4")), "Only XL should have a new window.");
            xl = Native(WindowFor("geuttun-xl")!, 32);
        }
        CheckEdited(xl);
        CheckN4(n4, restore);
        var screen = (ComboBox)xl.FindName("MonitorChoices");
        if (screen.Items.Count > 1)
        {
            if (!restore)
            {
                screen.SelectedIndex = 1;
                Check(xs.Read().SelectedMonitorId != null, "Choosing a real screen persists its stable identity.");
            }
            else Check(screen.SelectedIndex == 1 && xs.Read().SelectedMonitorId != null,
                "XL restores the selected launch screen after a process restart.");
        }
        if (!restore)
        {
            ClickButton(NamedButton(n4, "키 편집"));
            var knob = Visuals<Button>(n4).Single(b => AutomationProperties.GetAutomationId(b) == "GeuttunDeckSlot12");
            await EditDialog(() => ClickButton(knob), d =>
            {
                Field<TextBox>(d, "키 이름").Text = "N4 전용 노브";
                Choose(d, "키 동작", "previous-page");
            }, nw);
            ClickButton(NamedButton(n4, "편집 완료"));
            CheckN4(n4, true);
            CheckEdited(xl);
            var current = ProPigWindow.GetMonitor(nw);
            if (ProPigWindow.WidgetMonitors(true).FirstOrDefault(m => m.Handle != current && m.StableId != null) is {} alternate)
            {
                nw.ApplyPresentation(new() { Window = new() { LockPosition = true } });
                Check(HabitApp.PlaceDeckWidget(nw, alternate.StableId, current).StartsWith('!') && ProPigWindow.GetMonitor(nw) == current,
                    "A locked widget keeps its physical screen.");
                nw.ApplyPresentation(new());
                Check(HabitApp.PlaceDeckWidget(nw, alternate.StableId, current).StartsWith('✓') && ProPigWindow.GetMonitor(nw) == alternate.Handle,
                    "An explicit selection moves only the requested internal widget to its actual physical screen.");
                Check(HabitApp.PlaceDeckWidget(nw, new string('0', 32), current).StartsWith('!') && ProPigWindow.GetMonitor(nw) == current,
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
        static T Field<T>(Window window, string name) where T : FrameworkElement => Visuals<T>(window).Single(e => AutomationProperties.GetName(e) == name);
        static void Choose(Window window, string name, string id)
        {
            var combo = Field<ComboBox>(window, name);
            combo.SelectedItem = combo.Items.OfType<ComboBoxItem>().Single(i => Equals(i.Tag, id));
        }
    }
}
