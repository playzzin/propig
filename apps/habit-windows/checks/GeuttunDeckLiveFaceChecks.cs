using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using ProPig.Habits;

internal static class GeuttunDeckLiveFaceChecks
{
    internal static bool TryRun(string[] args)
    {
        if (args is ["--xl-live-faces"])
        {
            DesktopLayerChecks.RunOnFixtureDesktop("--xl-live-faces-child");
            return true;
        }
        if (args is not ["--xl-live-faces-child"]) return false;
        DesktopLayerChecks.RunSta(Run);
        return true;
    }

    private static void Run()
    {
        Check(DesktopLayerChecks.OnFixtureDesktop(), "The WPF checks require a fixture desktop.");
        var now = new DateTime(2026, 12, 9, 14, 5, 59);
        Check(GeuttunDeckLiveFace.Clock(now) == new GeuttunDeckLiveFace.Reading("14:05", "14:05"),
            "Clock uses two digits and 24-hour local time.");
        Check(GeuttunDeckLiveFace.Clock(now.AddSeconds(1)).Text == "14:06", "Clock text changes at the minute boundary.");
        Check(GeuttunDeckLiveFace.Calendar(now) == new GeuttunDeckLiveFace.Reading("12.9\n수", "12월 9일 수요일") &&
            GeuttunDeckLiveFace.Calendar(now.AddDays(1)).Text == "12.10\n목", "Calendar uses Korean weekdays and today's date.");
        var usage = GeuttunDeckLiveFace.Usage(42.2, 63.8);
        Check(usage == new GeuttunDeckLiveFace.Reading("CPU 42%\nRAM 64%", "CPU 42%, 메모리 64%"),
            "System face shows both percentages and names memory in Korean for automation.");
        Check(GeuttunDeckLiveFace.Usage(null, 50) == null && GeuttunDeckLiveFace.Usage(50, null) == null,
            "Either missing metric makes the system face unavailable.");

        var icon = new Border();
        var box = new Viewbox { Child = icon, MaxWidth = 34, MaxHeight = 34 };
        var button = new Button();
        AutomationProperties.SetName(button, "시스템 정보");
        AutomationProperties.SetHelpText(button, "F2로 편집");
        var face = new GeuttunDeckLiveFace("system", button, box, 0, 1, Brushes.White);
        face.Update(usage);
        Check(box.Child is TextBlock { Text: "CPU 42%\nRAM 64%" } &&
            AutomationProperties.GetName(button) == "시스템 정보, CPU 42%, 메모리 64%" &&
            AutomationProperties.GetHelpText(button).Contains("CPU 42%, 메모리 64%", StringComparison.Ordinal),
            "The reading appears in the face, automation name, and help.");
        var readingText = box.Child;
        face.Update(GeuttunDeckLiveFace.Usage(53, 64));
        Check(ReferenceEquals(box.Child, readingText) && readingText is TextBlock { Text: "CPU 53%\nRAM 64%" },
            "A new reading updates the existing live text element.");
        face.Update(GeuttunDeckLiveFace.Usage(null, 64));
        Check(ReferenceEquals(box.Child, icon) && box.MaxWidth == 34 &&
            AutomationProperties.GetName(button) == "시스템 정보" && AutomationProperties.GetHelpText(button) == "F2로 편집",
            "An unavailable reading restores the original icon and clears old automation values.");
        CheckBoundaries();
        CheckView();
        Console.WriteLine("PASS XL live faces: Korean clock/calendar and system text, timed boundaries, null fallback, image/captions, and one visible-view timer.");
    }

    private static void CheckBoundaries()
    {
        var localTime = new DateTime(2026, 12, 9, 23, 59, 59);
        var frame = new DispatcherFrame();
        using var sampler = new GeuttunDeckLiveSampler(() => true, () => frame.Continue = false, () => localTime);
        sampler.Start(sampleSystem: false);
        Check(sampler.ReadingFor("clock")?.Text == "23:59" && sampler.ReadingFor("calendar")?.Text == "12.9\n수",
            "The first read shows the current minute and day.");

        var dispatcher = Dispatcher.CurrentDispatcher;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        using var registration = timeout.Token.Register(() => dispatcher.BeginInvoke(() => frame.Continue = false));
        localTime = localTime.AddSeconds(1);
        var elapsed = Stopwatch.StartNew();
        Dispatcher.PushFrame(frame);
        Check(elapsed.Elapsed <= TimeSpan.FromMilliseconds(1100) &&
            sampler.ReadingFor("clock")?.Text == "00:00" && sampler.ReadingFor("calendar")?.Text == "12.10\n목",
            "One timer tick refreshes the minute and date around midnight within about one second.");
    }

    private static void CheckView()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary
        { Source = new Uri("pack://application:,,,/ProPig.Habits;component/HabitTheme.xaml") });
        _ = new WidgetThemeResources(app);

        var profile = Directory.CreateTempSubdirectory("xl-live-faces-");
        var window = new Window { Width = 720, Height = 395, ShowInTaskbar = false, ShowActivated = false };
        try
        {
            var store = new GeuttunDeckStore(profile.FullName, null, GeuttunDeckKind.XL, widgetCatalog: LegacyWidgetFixtures.Catalog);
            var state = store.Read();
            var page = state.Pages.Single(item => item.Id == state.ActivePageId);
            var clock = new GeuttunDeckKey("집중 시계", "widget", "clock", "#164A42", "clock");
            using var source = Application.GetResourceStream(
                new Uri("pack://application:,,,/ProPig.Habits;component/Assets/ProPig.png"))!.Stream;
            var imageClock = clock with { Image = GeuttunDeckArtwork.Import(source) };
            store.ApplySlotChanges(store.ActiveProfile(state), page.Id,
                Enumerable.Range(5, 26).Select(slot => new GeuttunDeckSlotChange(slot, page.Keys.GetValueOrDefault(slot), clock))
                    .Prepend(new(0, page.Keys[0], clock))
                    .Append(new(31, page.Keys[31], imageClock)).ToArray());
            var imagePage = store.AddPage("이미지").ActivePageId;
            store.SetKey(imagePage, 0, imageClock);
            store.SelectPage(page.Id);

            var view = new GeuttunDeckView(store, () => true,
                _ => throw new InvalidOperationException("Live face reads cannot open widgets."));
            view.ApplyPresentation(new DesktopWidgetPlacement { ScalePercent = 85, HiddenParts = ["key-labels"] });
            var keys = (UniformGrid)view.FindName("Keys");
            Button Key(int slot) => (Button)keys.Children[slot];
            Grid Face(int slot) => (Grid)Key(slot).Content;
            Viewbox Box(int slot) => Face(slot).Children.OfType<Viewbox>().Single();

            window.Content = view;
            window.Show();
            Pump();
            Check(view.ActiveLiveTimerCount == 1 && Enumerable.Range(5, 26).All(slot => Box(slot).Child is TextBlock { Text.Length: 5 }),
                "Many live keys share one timer.");
            Check(Box(31).Child is Image { Source: not null } && !AutomationProperties.GetName(Key(31)).Contains(','),
                "A widget key with a custom image keeps its image and static name.");
            Check(Face(0).RowDefinitions.Count == 1 && Box(0).StretchDirection == StretchDirection.DownOnly,
                "A live key follows hidden-label settings and uses a down-only viewbox.");

            window.Width = 334;
            window.Height = 274;
            Pump();
            var reading = ((TextBlock)Box(0).Child).Text;
            Check(AutomationProperties.GetName(Key(0)) == $"1번 키 · 집중 시계, {reading}" &&
                AutomationProperties.GetHelpText(Key(0)).StartsWith(reading, StringComparison.Ordinal),
                "A size-band change preserves the custom title and appends the current value once.");
            view.OpenEditor();
            Pump();
            Check(Face(0).RowDefinitions.Count == 2 && Face(0).Children.OfType<TextBlock>().Any(text => text.Text == "집중 시계") &&
                view.ActiveLiveTimerCount == 1, "Editing shows the caption and keeps the same shared timer.");

            window.Hide();
            Pump();
            Check(view.ActiveLiveTimerCount == 0 && AutomationProperties.GetName(Key(0)) == "1번 키 · 집중 시계",
                "A hidden window stops the timer and clears the last reading.");
            window.Show();
            Pump();
            Check(view.ActiveLiveTimerCount == 1, "Showing the window resumes sampling.");
            window.WindowState = WindowState.Minimized;
            Pump();
            Check(view.ActiveLiveTimerCount == 0, "Minimizing stops the timer.");
            window.WindowState = WindowState.Normal;
            Pump();
            Check(view.ActiveLiveTimerCount == 1, "Restoring restarts the shared timer.");

            store.SelectPage(imagePage);
            view.ReloadProfiles();
            Check(view.ActiveLiveTimerCount == 0 && Box(0).Child is Image,
                "A page with only an image-based widget key needs no timer.");
            store.SelectPage(page.Id);
            view.ReloadProfiles();
            Check(view.ActiveLiveTimerCount == 1, "Returning to a live page starts one timer.");
            window.Content = null;
            Pump();
            Check(!view.IsLoaded && view.ActiveLiveTimerCount == 0, "Unloading stops the timer.");
        }
        finally
        {
            window.Close();
            app.Shutdown();
            profile.Delete(recursive: true);
        }
    }

    private static void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
