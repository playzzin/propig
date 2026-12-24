using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using ProPig.Habits;

// The deck around a Skydive press: what may happen on screen meanwhile without losing it, and what ends it.
// The official app, the shortcut check and the press itself are simulated on a private desktop.
internal static class GeuttunDeckSkydiveViewChecks
{
    internal static bool TryRun(string[] args)
    {
        if (args is ["--xl-skydive-view"]) DesktopLayerChecks.RunOnFixtureDesktop("--xl-skydive-view-child", timeout: 90_000);
        else if (args is ["--xl-skydive-view-child"]) DesktopLayerChecks.RunSta(Run);
        else return false;
        return true;
    }

    private static readonly SkydiveWindow Closed = new(SkydiveState.Closed, 0, 32, 17);
    private static readonly SkydiveWindow Idle = new(SkydiveState.Open, 100, 32, 17, 100);
    private static readonly SkydiveWindow Live = Idle.WithCapture(true);

    private static void Run()
    {
        Check(DesktopLayerChecks.OnFixtureDesktop(), "The Skydive view checks require a private desktop.");
        HabitApp.EnablePerMonitorDpi();
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/ProPig.Habits;component/HabitTheme.xaml")
        });
        _ = new WidgetThemeResources(app);
        var root = Directory.CreateTempSubdirectory("xl-skydive-view-");
        try
        {
            using (var deck = new Deck(root.CreateSubdirectory("deck").FullName))
            {
                deck.PressAndResult();
                deck.LeftToTheUser();
                deck.KeepsPress();
                deck.EndsPress();
                deck.UnreadFace();
                deck.UnverifiedApp();
                deck.Contacts();
            }
            Covered();
            Summoned(app, root.CreateSubdirectory("summon").FullName);
        }
        finally
        {
            app.Shutdown();
            root.Delete(recursive: true);
        }
        var down = new Point(20, 20);
        Check(!LauncherSlotShortcuts.BeyondClick(down, new(29, 20), 12) && LauncherSlotShortcuts.BeyondClick(down, new(33, 20), 12) &&
            LauncherSlotShortcuts.BeyondClick(down, new(29, 20)), "A Skydive press with the mouse still in motion is not a drag yet.");
        Console.WriteLine("PASS Skydive deck: no app, input or audio was used.");
    }

    private static GeuttunDeckKey SkydiveKey(string shortcut) =>
        new("Skydive", "hotkey", "Ctrl+Shift+Space", "#151622", "grid", Hold: new("app", shortcut));

    // A key only accepts a shortcut that opens something. This one has the right name and a harmless target.
    private static string Shortcut(string directory)
    {
        var path = Path.Combine(directory, "Skydive.lnk");
        var shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", throwOnError: true)!)!;
        object? link = null;
        try
        {
            dynamic item = link = ((dynamic)shell).CreateShortcut(path);
            item.TargetPath = Path.Combine(Environment.SystemDirectory, "whoami.exe");
            item.Save();
        }
        finally
        {
            if (link != null) Marshal.FinalReleaseComObject(link);
            Marshal.FinalReleaseComObject(shell);
        }
        return path;
    }

    private sealed class Deck : IDisposable
    {
        private readonly GeuttunDeckPressLogicChecks.ManualClock clock = new();
        private readonly GeuttunDeckStore store;
        private readonly GeuttunDeckView view;
        private readonly Window host;
        private readonly UniformGrid slots;
        private readonly TextBlock status;
        private readonly string profile, otherProfile, home, next;
        private readonly GeuttunDeckKey skydive;
        private readonly List<(SkydiveWindow Shown, bool MayStart)> presses = [];
        private readonly List<string> others = [];
        private readonly List<bool> finished = [];
        private TaskCompletionSource<string> answer = new();
        private TaskCompletionSource<bool>? openWeb;
        private Func<bool> stands = () => false;
        private Action<SkydiveWindow?> report = _ => { };
        private SkydiveWindow reading = Idle;
        private bool verified = true;
        private int apps;

        internal Deck(string directory)
        {
            skydive = SkydiveKey(Shortcut(directory));
            var screen = new WindowsLaunchMonitor.Display(new string('1', 32), "fixture", "검사 화면", Primary: true);
            var monitor = new WindowsLaunchMonitor(() => [screen], _ => @"C:\fixture\msedge.exe", (_, _, _) =>
            {
                others.Add("web");
                return openWeb?.Task ?? Task.FromResult(true);
            }, activation: () => (0, null));
            store = new GeuttunDeckStore(directory, null, GeuttunDeckKind.XL, widgetCatalog: LegacyWidgetFixtures.Catalog)
            {
                OfficialSkydive = key => verified && GeuttunDeckSkydive.Supports(key),
                PressSkydive = (observation, current) =>
                {
                    presses.Add((observation.SkydiveAtPress!.Value, observation.SkydiveMayStart));
                    stands = current;
                    report = result => observation.SkydiveResult = result;
                    return answer.Task;
                },
                SendHotkey = (key, _) => { others.Add(key.Name); return "✓ 단축키를 전달했습니다."; },
                OpenWidgetOnMonitor = (target, _, _) => { others.Add(target); return "✓ 위젯을 열었습니다."; },
                LiveData = new(() => null, () => null, () => null, Skydive: () => reading)
            };
            home = store.AddPage("시작").ActivePageId;
            next = store.AddPage("다음").ActivePageId;
            profile = store.ActiveProfile(store.Read());
            otherProfile = store.ActiveProfile(store.AddProfile("별도 프로필"));
            store.SelectProfile(profile);
            store.SelectPage(home);
            store.SetKey(home, 0, skydive);
            store.SetKey(home, 1, new("메모", "widget", "memo-workspace", "#42566A", "note"));
            store.SetKey(home, 2, new("웹", "web", "https://example.test/fixture", "#42566A", "note"));
            view = new GeuttunDeckView(store, () => true, _ => throw new InvalidOperationException("Unexpected widget dispatcher."),
                new GeuttunDeckLauncher(monitor, start: _ => apps++)) { KeyClock = clock, SkydiveRetryInterval = TimeSpan.FromMilliseconds(300) };
            view.SkydiveFinished += finished.Add;
            host = new Window { Width = 1020, Height = 650, Content = view, ShowInTaskbar = false, ShowActivated = false };
            slots = (UniformGrid)view.FindName("Keys");
            status = (TextBlock)view.FindName("Feedback");
            host.Show();
            Pump();
        }

        private Button Slot(int index) => (Button)slots.Children[index];
        private bool Shows(string words) => AutomationProperties.GetName(Slot(0)).Contains(words, StringComparison.Ordinal);
        private void Down(int index) => Slot(index).RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
            { RoutedEvent = UIElement.PreviewMouseLeftButtonDownEvent, Source = Slot(index) });
        private void Up(int index)
        {
            Slot(index).RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
                { RoutedEvent = UIElement.PreviewMouseLeftButtonUpEvent, Source = Slot(index) });
            Slot(index).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, Slot(index)));
            Pump();
        }
        private void Tap(int index) { Down(index); Up(index); }

        private void Home(SkydiveWindow state)
        {
            if (view.IsSkydivePending) Finish("! 검사 정리");
            bool turns = reading.Working != state.Working;
            reading = state;
            if (view.IsEditing) ((Button)view.FindName("Edit")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            if (!host.IsVisible) host.Show();
            store.SelectProfile(profile);
            store.SelectPage(home);
            store.SetKey(home, 0, skydive);
            view.ReloadProfiles();
            Pump();
            presses.Clear();
            others.Clear();
            finished.Clear();
            answer = new();
            Until(() => Shows(GeuttunDeckLiveFace.Skydive(state.State).Spoken), $"The key shows {state.State}.");
            // A press answers what was on the key a quarter of a second ago.
            long since = Environment.TickCount64;
            if (turns) Until(() => Environment.TickCount64 - since > 270, "Time to see it.");
        }

        private void Finish(string result, SkydiveWindow? confirmed = null)
        {
            if (confirmed is { } state) { reading = state; report(state); }
            answer.SetResult(result);
            Until(() => !view.IsSkydivePending, "The press ends with its result.");
            answer = new();
        }

        internal void PressAndResult()
        {
            Home(Idle);
            Tap(0);
            Check(presses is [var press] && press == (Idle, true) && view.IsSkydivePending && Shows("음성 연결 확인 중") &&
                status.Text.StartsWith('…'), "One press with the state on the face. The key shows that it is starting.");
            for (int i = 0; i < 20; i++) Tap(0);
            Check(presses.Count == 1 && !status.Text.StartsWith('!'), "Impatient presses change nothing and are no error.");
            Finish(GeuttunDeckSkydive.Started, Live);
            Check(Shows("듣는 중") && status.Text == GeuttunDeckSkydive.Started && finished is [true] &&
                GeuttunDeckView.GetKeyFeedback(Slot(0)) == "ok", "The confirmed state is on the key at once.");
            Tap(0);
            Check(presses.Count == 2 && presses[1].Shown == Live && Shows("종료 확인 중"), "The next press stops the session on the face.");
            Finish("✓ Skydive 작업을 종료했어요.", Closed);
            Check(Shows("꺼짐"), "Stopped.");

            Home(Closed);
            Tap(0);
            Finish(GeuttunDeckSkydive.MicHidden);
            Check(finished is [false] && status.Text == GeuttunDeckSkydive.MicHidden && Shows("확인 필요") &&
                GeuttunDeckView.GetKeyFeedback(Slot(0)) == "warning", "A failure names its reason on the key and below.");
            reading = Live;
            Until(() => Shows("듣는 중") && !status.Text.StartsWith('!'), "A start that worked after all clears the warning.");
            // The session ends and the key turns to "off" in the moment of the press, which was meant to stop it.
            for (int left = 2; ; left--)
            {
                Home(Live);
                reading = Closed;
                Until(() => Shows("꺼짐"), "The session is over.");
                Tap(0);
                Check(presses is [_] && (presses[0].Shown == Live || left > 0), "Nobody can have seen the new face yet. This is no start.");
                if (presses[0].Shown == Live) break; // otherwise this PC was too slow for the moment
            }
            Finish(GeuttunDeckSkydive.AlreadyStopped, Closed);
            Console.WriteLine("PASS Skydive press on the deck: progress, impatient presses, result, stop, reason of a failure, late success and a face that turns over under the finger.");
        }

        internal void LeftToTheUser()
        {
            const string on = "마이크가 켜져 있음";
            // An app that does not listen by itself. The deck stays a moment longer, so that this can be read.
            Home(Closed);
            Tap(0);
            Finish(GeuttunDeckSkydive.BarOnly, Idle);
            Check(Shows("입력 대기") && !Shows("확인 필요") && status.Text == GeuttunDeckSkydive.BarOnly && finished is [false] &&
                GeuttunDeckView.GetKeyFeedback(Slot(0)) == "ok", "The bar is open, and the deck says what is left to do. That is no failure.");
            reading = Live;
            Until(() => Shows("듣는 중"), "The user has clicked the microphone.");
            Home(Idle);
            Tap(0);
            Finish(GeuttunDeckSkydive.NeverListens, Idle);
            Check(Shows("확인 필요") && status.Text == GeuttunDeckSkydive.NeverListens && finished is [false], "The open bar has to be clicked.");
            reading = Closed;
            Until(() => Shows("꺼짐") && !Shows("확인 필요"), "Without a bar there is nothing to click.");

            // The app is stuck: the session is over, and its microphone stays on.
            var left = Idle with { MicLeft = true };
            Home(Live);
            Tap(0);
            Finish(GeuttunDeckSkydive.MicStays, left);
            Check(Shows("확인 필요") && Shows("마이크를 끄지 못했어요") && status.Text == GeuttunDeckSkydive.MicStays && finished is [false], "That did not end well.");
            Tap(0);
            Finish(GeuttunDeckSkydive.AppStuck, left);
            Check(Shows("반응하지 않아요"), "Its open bar does not hide that it is stuck.");
            reading = Closed with { MicLeft = true };
            Pump();
            Until(() => Shows("반응하지 않아요"), "Nor does closing it by hand.");
            reading = new(SkydiveState.Closed);
            Until(() => Shows("꺼짐") && !Shows("확인 필요") && !Shows(on), "The user has ended the app.");
            // Nobody has to press the key to see it.
            Home(Idle);
            reading = left;
            Until(() => Shows(on) && Shows("입력 대기"), "The microphone of an idle app is on.");
            reading = Idle;
            Until(() => Shows("입력 대기") && !Shows(on), "It is off.");
            Console.WriteLine("PASS Skydive key: a bar that waits for a click, a hint that ends with the bar, and a microphone that stays on.");
        }

        internal void KeepsPress()
        {
            Home(Closed);
            Tap(0);
            view.ReloadProfiles();
            Pump();
            Check(stands() && view.IsSkydivePending && Shows("음성 연결 확인 중"), "A redraw keeps the press and its progress.");
            view.ResetDeviceContacts();
            Pump();
            Check(stands() && view.IsSkydivePending, "A device that is plugged in or wakes up keeps the press.");
            store.SetMonitor(new string('1', 32));
            Check(stands() && view.IsSkydivePending, "Another screen for the windows of the deck keeps the press.");
            store.SetMonitor(null);
            Tap(1);
            Check(others is ["memo-workspace"] && stands() && view.IsSkydivePending, "Other keys work meanwhile.");
            store.SelectPage(next);
            view.ReloadProfiles();
            Pump();
            Check(stands() && view.IsSkydivePending, "Another page keeps the press.");
            Finish(GeuttunDeckSkydive.Started, Live);
            Check(status.Text == GeuttunDeckSkydive.Started && finished is [true], "The result is told on the other page too.");
            store.SelectPage(home);
            view.ReloadProfiles();
            Until(() => Shows("듣는 중"), "Back on its page the key shows the session.");

            // Another key is still at work: that used to refuse Skydive.
            Home(Idle);
            openWeb = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Tap(2);
            Check(others is ["web"], "A slow web key is running.");
            Tap(0);
            Check(presses.Count == 1 && stands(), "Skydive does not wait for another key.");
            openWeb.SetResult(true);
            Until(() => !status.Text.Contains("실행 중", StringComparison.Ordinal), "The web key ends.");
            openWeb = null;
            Check(stands() && view.IsSkydivePending, "The end of the other key leaves the press alone.");
            Finish(GeuttunDeckSkydive.Started, Live);

            // Between press and release.
            Home(Idle);
            Down(0);
            view.ReloadProfiles();
            Pump();
            Up(0);
            Check(presses.Count == 1, "A redraw under the finger does not lose the press.");
            Finish(GeuttunDeckSkydive.Started, Live);
            Home(Live);
            Down(0);
            reading = Idle;
            Until(() => Shows("입력 대기"), "The session ends under the finger.");
            Up(0);
            Check(presses is [var stop] && stop.Shown == Live, "The press keeps meaning what the face said when it began.");
            Finish(GeuttunDeckSkydive.AlreadyStopped, Idle);
            Console.WriteLine("PASS Skydive press survives redraw, device change, other keys, another page and a state change under the finger.");
        }

        internal void EndsPress()
        {
            void Ends(string what, Action change)
            {
                Home(Closed);
                Tap(0);
                Check(presses.Count == 1 && stands(), $"{what}: the press begins.");
                change();
                Pump();
                Check(!stands(), $"{what} ends the press.");
            }
            Ends("Hiding the deck", host.Hide);
            Ends("Editing", view.OpenEditor);
            Ends("Another key in its place", () => { store.SetKey(home, 0, skydive with { Title = "바꾼 키" }); view.ReloadProfiles(); });
            Ends("Another profile", () => { store.SelectProfile(otherProfile); view.ReloadProfiles(); });
            Home(Closed);
            Console.WriteLine("PASS Skydive press ends with hiding, editing, a changed key and another profile.");
        }

        internal void UnreadFace()
        {
            Home(Live);
            reading = default;
            Until(() => Shows("상태를 확인할 수 없음"), "Without a reading the key says so.");
            Tap(0);
            Check(presses is [var unread] && unread == (default(SkydiveWindow), false),
                "The press is taken. The session may still run, so it must not start another one.");
            reading = Live;
            Until(() => Shows("종료 확인 중"), "The key shows the direction as soon as it is known.");
            Finish("✓ Skydive 작업을 종료했어요.", Closed);
            Console.WriteLine("PASS Skydive press on a key without a reading.");
        }

        internal void UnverifiedApp()
        {
            // Right after signing in, or while Windows installs an update of the app.
            void Draw(string color)
            {
                Home(Closed);
                verified = false;
                store.SetKey(home, 0, skydive with { Color = color });
                view.ReloadProfiles();
                Pump();
                Check(!Shows("꺼짐"), "Windows cannot verify the app when the key is drawn.");
            }
            Draw("#203040");
            verified = true;
            Tap(0);
            Check(presses is [var first] && first.Shown == default && Shows("음성 연결 확인 중"),
                "The next press checks again, works and gives the key its state. It used to ask for the end of editing.");
            Finish(GeuttunDeckSkydive.Started, Live);
            Check(others.Count == 0, "The plain shortcut was not sent.");
            var drawn = Slot(0).Background.ToString();
            view.ReloadProfiles();
            Pump();
            Check(drawn == Slot(0).Background.ToString(), "The single repainted key looks like the rest of the page.");
            Draw("#304050");
            verified = true;
            Down(1);
            Until(() => Shows("꺼짐"), "Without a press the key gets its state a little later.");
            Up(1);
            Check(others is ["memo-workspace"] && presses.Count == 0, "Another key under the finger at that moment still works.");
            Console.WriteLine("PASS Skydive key drawn before Windows could verify the app.");
        }

        internal void Contacts()
        {
            // A slow finger. The long press only opens the app without voice.
            Home(Idle);
            Down(0);
            clock.Advance(700);
            Pump();
            Up(0);
            Check(presses.Count == 1 && apps == 0, "Seven tenths of a second is still a press.");
            Finish(GeuttunDeckSkydive.Started, Live);
            Home(Idle);
            Down(0);
            clock.Advance((int)GeuttunDeckView.SkydiveHoldThreshold.TotalMilliseconds);
            Pump();
            Up(0);
            Check(presses.Count == 0, "A long press keeps its own action.");
            // A press that began while the previous one was under way is not a new one on release.
            Home(Idle);
            Tap(0);
            Down(0);
            Finish(GeuttunDeckSkydive.Started, Live);
            Up(0);
            Check(presses.Count == 1, "An impatient press must not stop the session that has just started.");
            Console.WriteLine("PASS Skydive contacts: slow press, long press and a press across the result.");
        }

        public void Dispose() => host.Close();
    }

    // Both are topmost windows, and the deck was clicked last, right over the microphone.
    private static void Covered()
    {
        static Window Top(double left, double top, double width, double height) => new()
        {
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, Topmost = true,
            Left = left, Top = top, Width = width, Height = height
        };
        var bar = Top(300, 300, 300, 90);
        var deck = Top(200, 200, 600, 400);
        bar.Show();
        deck.Show();
        nint target = new WindowInteropHelper(bar).Handle, own = new WindowInteropHelper(deck).Handle;
        SetActiveWindow(own);
        Pump();
        var middle = bar.PointToScreen(new Point(150, 45));
        var spot = new System.Drawing.Point((int)middle.X, (int)middle.Y);
        nint Above() => GetAncestor(WindowFromPoint(spot), 2);
        var place = deck.PointToScreen(new Point());
        Check(Above() == own, "The deck covers the microphone.");
        bar.Topmost = false;
        Pump();
        Check(!WindowsLaunchMonitor.StepBehind(spot, target) && Above() == own, "Behind an ordinary window the deck would not stay on top.");
        bar.Topmost = true;
        SetActiveWindow(own);
        deck.Topmost = false;
        deck.Topmost = true;
        Pump();
        Check(Above() == own, "The deck covers the microphone again.");
        Check(WindowsLaunchMonitor.StepBehind(spot, target), "A window of this app may step behind the bar.");
        Until(() => Above() == target, "The microphone is free.");
        Check(deck.IsVisible && deck.Topmost && deck.IsActive && !bar.IsActive && deck.PointToScreen(new Point()) == place,
            "The deck stays where it is, on top of ordinary windows, and nothing was activated.");
        Check(!WindowsLaunchMonitor.StepBehind(spot, target) && !WindowsLaunchMonitor.StepBehind(new(-30_000, -30_000), target),
            "Nothing is done without a window in the way.");
        var ended = new SkydiveWindow(SkydiveState.Closed, ProcessId: (uint)Environment.ProcessId, Taskbar: target);
        Check(WindowsLaunchMonitor.SessionWindows(ended) && !WindowsLaunchMonitor.SessionWindows(default) &&
            !WindowsLaunchMonitor.SessionWindows(ended with { ProcessId = 4 }), "Only windows of the app itself count as left by its session.");
        deck.Close();
        bar.Close();
        Console.WriteLine("PASS deck over the microphone: it steps right behind the official bar without moving or losing the focus.");
    }

    // The deck was called to the pointer. The official app takes the focus while it starts, which used to put the
    // deck away and cancel the press.
    private static void Summoned(Application app, string directory)
    {
        var controller = new HabitApp(directory, (_, _) => throw new InvalidOperationException("No web sessions in the summon fixture."),
            widgetCatalog: LegacyWidgetFixtures.Catalog) { SummonResultPause = 400 };
        controller.Attach(app, startup: true);
        Set(controller, nameof(HabitApp.SessionRestored), true);
        var shortcut = Shortcut(directory);
        var store = new GeuttunDeckStore(directory, null, GeuttunDeckKind.XL, widgetCatalog: LegacyWidgetFixtures.Catalog);
        store.SetKey(store.AddPage("소환").ActivePageId, 0, SkydiveKey(shortcut));
        var work = ProPigWindow.WidgetMonitors().First(monitor => monitor.Primary).WorkPixels;
        var pointer = ((int)(work.Left + work.Width / 2), (int)(work.Top + work.Height / 2));
        var label = WidgetEntry.ForSurface(DesktopSurface.GeuttunXL).Label;
        ProPigWindow? Visit() => app.Windows.OfType<ProPigWindow>().SingleOrDefault(window => window.SurfaceName == label);

        foreach (var (result, works) in new[] { (GeuttunDeckSkydive.Started, true), (GeuttunDeckSkydive.MicHidden, false) })
        {
            controller.ToggleXLSummon(pointer);
            var window = Visit() ?? throw new InvalidOperationException("The deck was not called.");
            Pump();
            SetActiveWindow(new WindowInteropHelper(window).Handle);
            var view = Visuals<GeuttunDeckView>(window).Single();
            var answer = new TaskCompletionSource<string>();
            Func<bool>? stands = null;
            var inner = typeof(GeuttunDeckView).GetField("store", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(view)!;
            Set(inner, nameof(GeuttunDeckStore.OfficialSkydive), (Func<GeuttunDeckKey, bool>)GeuttunDeckSkydive.Supports);
            Set(inner, nameof(GeuttunDeckStore.PressSkydive),
                (Func<GeuttunDeckStore.LaunchObservation, Func<bool>, Task<string>>)((_, current) => { stands = current; return answer.Task; }));
            var key = (Button)((UniformGrid)view.FindName("Keys")).Children[0];
            key.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, key));
            Pump();
            Check(view.IsSkydivePending && stands?.Invoke() == true, "The press begins on the called deck.");
            var bar = new Window { Width = 200, Height = 80, ShowInTaskbar = false, Title = "fixture bar" };
            bar.Show();
            SetActiveWindow(new WindowInteropHelper(bar).Handle);
            Pump();
            Check(!window.IsActive && window.IsVisible && stands!(), "The official app takes the focus. The deck and the press stay.");
            answer.SetResult(result);
            Until(() => !view.IsSkydivePending, "The press ends.");
            if (!works)
            {
                Pump();
                Check(window.IsVisible, "The reason of a failure stays readable for a moment.");
            }
            Until(() => !window.IsVisible, "Then the deck returns to where it was called from.");
            bar.Close();
        }
        Console.WriteLine("PASS called deck: it stays through a Skydive press, leaves after success, and a failure can be read first.");
    }

    private static void Set(object target, string property, object value) =>
        target.GetType().GetProperty(property, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(target, value);

    [DllImport("user32.dll")]
    private static extern nint SetActiveWindow(nint window);
    [DllImport("user32.dll")]
    private static extern nint WindowFromPoint(System.Drawing.Point point);
    [DllImport("user32.dll")]
    private static extern nint GetAncestor(nint window, uint flags);

    private static IEnumerable<T> Visuals<T>(DependencyObject parent) where T : DependencyObject
    {
        if (parent is T match) yield return match;
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
            foreach (var child in Visuals<T>(VisualTreeHelper.GetChild(parent, index))) yield return child;
    }

    private static void Pump()
    {
        var frame = new DispatcherFrame();
        _ = Dispatcher.CurrentDispatcher.BeginInvoke(() => frame.Continue = false, DispatcherPriority.ApplicationIdle);
        Dispatcher.PushFrame(frame);
    }

    private static void Until(Func<bool> ready, string message)
    {
        var elapsed = System.Diagnostics.Stopwatch.StartNew();
        while (!ready() && elapsed.ElapsedMilliseconds < 5000)
        {
            Thread.Sleep(5);
            Pump();
        }
        Check(ready(), message);
    }

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}
