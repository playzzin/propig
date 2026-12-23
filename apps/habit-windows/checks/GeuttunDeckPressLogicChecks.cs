using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using ProPig.Habits;

internal static class GeuttunDeckPressLogicChecks
{
    internal static bool Run(string[] args)
    {
        if (args is not ["--xl-press-logic" or "--xl-press-logic-child"]) return false;
        try
        {
            if (args[0] == "--xl-press-logic") DesktopLayerChecks.RunOnFixtureDesktop("--xl-press-logic-child", timeout: 90_000);
            else DesktopLayerChecks.RunSta(CheckDeck);
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            Environment.ExitCode = 1;
        }
        return true;
    }

    private static void CheckDeck()
    {
        Check(DesktopLayerChecks.OnFixtureDesktop(), "Press logic requires a private desktop.");
        HabitApp.EnablePerMonitorDpi();
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/ProPig.Habits;component/HabitTheme.xaml")
        });
        _ = new WidgetThemeResources(app);
        var root = Directory.CreateTempSubdirectory("xl-press-logic-");
        try
        {
            using (var deck = new DeckFixture(root.FullName))
            {
                deck.FastExternalTaps();
                deck.PressVariants();
                deck.KeyboardHoldHotkeys();
                deck.PressWhileLaunching();
                deck.HideWithPendingPresses();
                deck.RunSequences();
                deck.EscapeDuringSequence();
                deck.EditDuringSequence();
                deck.EditKeyLogic();
                Check(deck.OrdinaryStarts == 0, "Every external action was intercepted by the fake dispatcher or launcher.");
            }
            CheckSummonedSequences(app, root.CreateSubdirectory("summon").FullName);
            Console.WriteLine("PASS XL press logic: zero external launches, keystrokes or audio changes.");
        }
        finally
        {
            app.Shutdown();
            root.Delete(recursive: true);
        }
    }

    private static void CheckSummonedSequences(Application app, string directory)
    {
        var controller = new HabitApp(directory, (_, _) => throw new InvalidOperationException("No web sessions in the summon fixture."), widgetCatalog: LegacyWidgetFixtures.Catalog);
        controller.Attach(app, startup: true);
        // Only the restored guest scope is needed. The fixture does not run startup or register global hotkeys.
        typeof(HabitApp).GetProperty(nameof(HabitApp.SessionRestored), BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(controller, true);
        var store = new GeuttunDeckStore(directory, null, GeuttunDeckKind.XL, widgetCatalog: LegacyWidgetFixtures.Catalog);
        var home = store.AddPage("소환 시작").ActivePageId;
        var destination = store.AddPage("소환 완료").ActivePageId;
        store.SetKey(home, 0, new GeuttunDeckKey("소환 연속 동작", "sequence", "", "#42566A", "note")
        {
            Steps = new([new("widget", "clock"), new("page", destination, 600)])
        });

        var work = ProPigWindow.WidgetMonitors().First(monitor => monitor.Primary).WorkPixels;
        var pointer = ((int)(work.Left + work.Width / 2), (int)(work.Top + work.Height / 2));
        var entry = WidgetEntry.ForSurface(DesktopSurface.GeuttunXL);
        ProPigWindow? FindWindow(string label) => app.Windows.OfType<ProPigWindow>().SingleOrDefault(window => window.SurfaceName == label);

        void RunVisit(ProPigWindow? hidden)
        {
            controller.ToggleXLSummon(pointer);
            var window = FindWindow(entry.Label) ?? throw new InvalidOperationException("The XL visit did not open.");
            Check(hidden == null || window == hidden, "The visit reuses an XL that was hidden.");
            Pump();
            SetActiveWindow(new WindowInteropHelper(window).Handle);
            Check(window.IsActive && window.IsVisible && window.Topmost, "The visit is active beside the pointer.");
            var view = Visuals<GeuttunDeckView>(window).Single();
            var clock = new ManualClock();
            typeof(GeuttunDeckView).GetProperty(nameof(GeuttunDeckView.KeyClock), BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(view, clock);
            var key = (Button)((UniformGrid)view.FindName("Keys")).Children[0];
            Check(AutomationProperties.GetName(key).Contains("소환 연속 동작", StringComparison.Ordinal),
                "The visit displays the sequence on its starting page.");
            Click(key);
            var calendar = FindWindow(GeuttunDeckStore.KnownWidgetTargets["clock"])
                ?? throw new InvalidOperationException("The first step did not open the clock.");
            SetActiveWindow(new WindowInteropHelper(calendar).Handle);
            Pump();
            Check(!window.IsActive && window.IsVisible && view.IsSequenceRunning && store.Read().ActivePageId == home,
                "The first step deactivates the visit without ending it during the next step's delay.");
            clock.Advance(600);
            Until(() => !view.IsSequenceRunning && !window.IsVisible);
            Check(FindWindow(entry.Label) == hidden && store.Read().ActivePageId == destination,
                "After running the last step, the visit returns to closed or hidden as before.");
            calendar.RequestClose();
        }

        store.SelectPage(home);
        RunVisit(hidden: null);
        store.SelectPage(home);
        controller.ActivatePanel(entry.Id);
        var hidden = FindWindow(entry.Label) ?? throw new InvalidOperationException("The regular XL did not open.");
        hidden.Hide();
        RunVisit(hidden);
        hidden.RequestClose();
        Console.WriteLine("PASS XL summoned sequences: a focus-changing step keeps the visit through the final step for closed and hidden XL.");
    }

    [DllImport("user32.dll")]
    private static extern nint SetActiveWindow(nint window);

    private sealed class DeckFixture : IDisposable
    {
        private const string Failure = "검사 대상이 닫혔습니다.";
        private static readonly GeuttunDeckKey Base = new("검사 키", "widget", "memo-workspace", "#42566A", "note");

        private readonly ManualClock clock = new();
        private readonly GeuttunDeckStore store;
        private readonly GeuttunDeckView view;
        private readonly Window host;
        private readonly UniformGrid slots;
        private readonly TextBlock status;
        private readonly string profile, otherProfile, home, next, last;
        private readonly List<(string Name, long Time)> calls = [];
        private bool accountCurrent = true;
        private bool failTodo;
        private bool enterDown;
        private ModifierKeys heldModifiers;
        private TaskCompletionSource<bool>? openWeb;
        private string? lastWeb;
        internal int OrdinaryStarts { get; private set; }

        internal DeckFixture(string directory)
        {
            var screen = new WindowsLaunchMonitor.Display(new string('1', 32), "fixture", "검사 화면", Primary: true);
            var monitor = new WindowsLaunchMonitor(() => [screen], _ => @"C:\fixture\msedge.exe",
                (request, _, _) =>
                {
                    lastWeb = request.ArgumentList.LastOrDefault();
                    Record("web");
                    return openWeb?.Task ?? Task.FromResult(true);
                },
                activation: () => (0, null));
            var launcher = new GeuttunDeckLauncher(monitor, start: _ => OrdinaryStarts++);
            store = new GeuttunDeckStore(directory, null, GeuttunDeckKind.XL, widgetCatalog: LegacyWidgetFixtures.Catalog)
            {
                OpenWidgetOnMonitor = (target, _, _) =>
                {
                    Record(target);
                    return target == "todo-planner" && failTodo ? "! " + Failure : "✓ 위젯을 열었습니다.";
                },
                ToggleAudio = (target, current) =>
                {
                    Check(current(), "The audio variant requires a current source key.");
                    Record(target);
                    return "✓ 음소거를 전환했습니다.";
                },
                SendHotkey = (key, current) =>
                {
                    Check(current() && heldModifiers == ModifierKeys.None && !enterDown,
                        "SendHotkey must run only after Enter and all modifiers are released.");
                    Record(key.Name);
                    return "✓ 단축키를 전달했습니다.";
                },
                OpenSavedLayouts = () => Record("layouts")
            };
            home = store.AddPage("시작").ActivePageId;
            next = store.AddPage("작업 페이지").ActivePageId;
            last = store.AddPage("마지막 페이지").ActivePageId;
            profile = store.ActiveProfile(store.Read());
            otherProfile = store.ActiveProfile(store.AddProfile("별도 프로필"));
            store.SelectProfile(profile);
            store.SelectPage(home);

            store.SetKey(home, 0, Base with { Hold = new("audio", "speaker") });
            store.SetKey(home, 1, Base with { Target = "clock", Double = new("audio", "mic") });
            store.SetKey(home, 2, Base);
            store.SetKey(home, 3, Sequence("작업 순서", new("widget", "memo-workspace", 100), new("page", next, 200),
                new("next-page", ""), new("widget", "todo-planner", 300), new("previous-page", "", 100), new("layouts", "")));
            store.SetKey(home, 4, Sequence("중단 검사", new("widget", "memo-workspace"), new("widget", "todo-planner", 600)));
            store.SetKey(home, 5, Sequence("실패 검사", new("widget", "memo-workspace"), new("widget", "todo-planner"), new("layouts", "")));
            store.SetKey(home, 6, Base with { Hold = new("audio", "speaker"), Double = new("audio", "mic") });
            store.SetKey(home, 7, Sequence("실행 중 중단", new("web", "https://example.test/fixture"), new("layouts", "")));
            store.SetKey(home, 8, Base with { Hold = new("hotkey", "Enter") });
            store.SetKey(home, 9, Base with { Hold = new("hotkey", "Win+V") });
            store.SetKey(home, 21, Base with { Action = "web", Target = "https://example.test/quick" });
            store.SetKey(home, 22, Base with { Action = "web", Target = "https://example.test/second" });
            store.SetKey(home, 23, Base with { Action = "audio", Target = "speaker" });
            store.SetKey(home, 10, Base with { Action = "web", Target = "https://example.test/fixture", Double = new("audio", "mic") });

            view = new GeuttunDeckView(store, () => accountCurrent, _ => throw new InvalidOperationException("Unexpected widget dispatcher."), launcher)
            {
                KeyClock = clock
            };
            host = new Window { Width = 1020, Height = 650, Content = view, ShowInTaskbar = false, ShowActivated = false };
            slots = (UniformGrid)view.FindName("Keys");
            status = (TextBlock)view.FindName("Feedback");
            host.Show();
            Pump();
        }

        private Button Slot(int index) => (Button)slots.Children[index];
        private void Record(string name) => calls.Add((name, clock.GetTimestamp()));
        private void Advance(int milliseconds) { clock.Advance(milliseconds); Pump(); }
        private GeuttunDeckKey? KeyAt(int slot) => store.Read().Pages.Single(page => page.Id == home).Keys.GetValueOrDefault(slot);
        private static GeuttunDeckKey Sequence(string title, params GeuttunDeckStep[] steps) =>
            Base with { Title = title, Action = "sequence", Target = "", Steps = new(steps) };

        private void Calls(params string[] expected) => Check(calls.Select(call => call.Name).SequenceEqual(expected),
            $"Expected [{string.Join(", ", expected)}], got [{string.Join(", ", calls.Select(call => call.Name))}].");

        private void MouseDown(int index) => MouseEvent(Slot(index), UIElement.PreviewMouseLeftButtonDownEvent);
        private void MouseUp(int index)
        {
            MouseEvent(Slot(index), UIElement.PreviewMouseLeftButtonUpEvent);
            Click(Slot(index)); // WPF delivers Click during the release route.
        }
        private void Tap(int index)
        {
            MouseDown(index);
            MouseUp(index);
        }

        private void GoHome()
        {
            store.SelectProfile(profile);
            store.SelectPage(home);
            view.ReloadProfiles();
            Pump();
        }

        internal void FastExternalTaps()
        {
            var window = System.Windows.Forms.SystemInformation.DoubleClickTime;
            Tap(21);
            Calls("web");
            Advance(window - 1);
            Tap(21);
            Calls("web");
            view.ReloadProfiles();
            Tap(21);
            Calls("web");
            const string revised = "https://example.test/revised";
            store.SetKey(home, 21, Base with { Action = "web", Target = revised });
            view.ReloadProfiles();
            Tap(21);
            Calls("web", "web");
            Check(lastWeb == revised, "A changed URL must run immediately, even on the same key.");
            calls.Clear();
            Advance(window);
            Tap(21);
            Calls("web");
            Advance(window - 1);
            Tap(21);
            Calls("web");
            Advance(1);
            Tap(21);
            Tap(22);
            Tap(21);
            Calls("web", "web", "web", "web");
            view.ResetDeviceContacts();
            Tap(21);
            Calls("web", "web", "web", "web", "web");
            calls.Clear();
            Tap(23);
            Tap(23);
            Calls("speaker", "speaker");
            calls.Clear();
            Tap(10);
            Tap(10);
            Calls("mic");
            calls.Clear();
            Console.WriteLine("PASS XL fast external taps: one request within the Windows window, exact expiry, other keys, audio and assigned double taps.");
        }

        internal void PressVariants()
        {
            var hold = (int)GeuttunDeckView.HoldThreshold.TotalMilliseconds;
            var twice = (int)GeuttunDeckView.DoublePressWindow.TotalMilliseconds;
            Check(hold == 500 && twice is >= 1 and <= 500, "Windows timing is capped at the requested threshold.");

            MouseDown(0);
            Advance(hold - 1);
            Calls();
            Advance(1);
            Calls("speaker");
            Check(status.Text.StartsWith("✓ 길게:", StringComparison.Ordinal) && GeuttunDeckView.GetKeyFeedback(Slot(0)) == "ok",
                "A held key reports its variant before release.");
            Advance(hold);
            MouseUp(0);
            Calls("speaker");

            calls.Clear();
            MouseDown(0);
            Advance(hold - 1);
            MouseUp(0);
            Advance(1);
            Calls("memo-workspace");
            Check(view.HandleSlotPressKey(0, Key.Enter, ModifierKeys.Shift, repeat: false) &&
                view.HandleSlotPressKey(0, Key.Enter, ModifierKeys.Shift, repeat: true), "Shift+Enter is a non-repeating hold gesture.");
            Calls("memo-workspace");
            view.HandleSlotPressKeyUp(0, Key.Enter, ModifierKeys.Shift);
            Calls("memo-workspace");
            view.HandleSlotPressKeyUp(0, Key.LeftShift, ModifierKeys.None);
            Calls("memo-workspace", "speaker");

            var touch = new FixtureTouch(Slot(0));
            Check(touch.Down(), "The held key captures touch on the input route.");
            Advance(hold - 1);
            Calls("memo-workspace", "speaker");
            Advance(1);
            Calls("memo-workspace", "speaker", "speaker");
            touch.Up();
            Calls("memo-workspace", "speaker", "speaker");

            calls.Clear();
            Tap(1);
            Advance(twice - 1);
            Calls();
            Advance(1);
            Calls("clock");

            calls.Clear();
            Tap(1);
            Advance(twice - 1);
            MouseDown(1);
            Advance(2);
            Calls();
            MouseUp(1);
            Calls("mic");
            Advance(twice);
            Calls("mic");
            Check(status.Text.StartsWith("✓ 두 번:", StringComparison.Ordinal), "Double press identifies the variant.");

            calls.Clear();
            Down(Slot(1), Key.Enter);
            Calls();
            Down(Slot(1), Key.Enter);
            Advance(twice);
            Calls("mic");

            calls.Clear();
            void Space()
            {
                Down(Slot(1), Key.Space);
                if (!KeyEvent(Slot(1), Key.Space, Keyboard.PreviewKeyUpEvent))
                    KeyEvent(Slot(1), Key.Space, Keyboard.KeyUpEvent);
                Pump();
            }
            Space();
            Calls();
            Space();
            Advance(twice);
            Calls("mic");

            calls.Clear();
            Tap(6);
            MouseDown(6);
            Advance(hold);
            Calls("speaker");
            MouseUp(6);
            Advance(twice);
            Calls("speaker");

            calls.Clear();
            Tap(2);
            Calls("memo-workspace");
            Tap(2);
            Calls("memo-workspace", "memo-workspace");
            Advance(hold + twice);
            Calls("memo-workspace", "memo-workspace");

            calls.Clear();
            Tap(1);
            view.OpenEditor();
            Click(Slot(1));
            MouseDown(0);
            Advance(hold + twice);
            MouseUp(0);
            Down(Slot(1), Key.Enter);
            Calls();
            Check(view.IsEditing, "Editing keeps click and keyboard selection instead of dispatching a key.");
            Click((Button)view.FindName("Edit"));
            Console.WriteLine("PASS XL hold/double input: mouse and touch threshold, release suppression, Shift+Enter, Windows double window, Enter/Space, plain clicks and edit mode.");
        }

        internal void KeyboardHoldHotkeys()
        {
            calls.Clear();
            void Start(int slot)
            {
                enterDown = true;
                heldModifiers = ModifierKeys.Shift;
                Check(view.HandleSlotPressKey(slot, Key.Enter, heldModifiers, repeat: false) &&
                    view.HandleSlotPressKey(slot, Key.Enter, heldModifiers, repeat: true), "Shift+Enter consumes the initial press and repeats.");
            }

            Start(8);
            Calls();
            enterDown = false;
            Check(view.HandleSlotPressKeyUp(8, Key.Enter, heldModifiers), "The handled Enter press also consumes its release.");
            Calls();
            heldModifiers = ModifierKeys.None;
            view.HandleSlotPressKeyUp(8, Key.RightShift, heldModifiers);
            Calls("Enter");

            Start(9);
            Calls("Enter");
            heldModifiers = ModifierKeys.None;
            view.HandleSlotPressKeyUp(9, Key.LeftShift, heldModifiers);
            Check(view.HandleSlotPressKey(9, Key.Enter, heldModifiers, repeat: true), "Releasing Shift first still suppresses Enter auto-repeat.");
            Calls("Enter");
            enterDown = false;
            view.HandleSlotPressKeyUp(9, Key.Enter, heldModifiers);
            Calls("Enter", "Win+V");
            Check(status.Text.StartsWith("✓ 길게:", StringComparison.Ordinal), "The hold hotkey finishes with its variant status.");
            Console.WriteLine("PASS XL hold hotkeys: Browser and PreviousApp dispatch after both releases, in either order.");
        }

        internal void PressWhileLaunching()
        {
            calls.Clear();
            Tap(1);
            Calls();
            MouseDown(2);
            Calls("clock");
            MouseUp(2);
            Calls("clock", "memo-workspace");
            Advance((int)GeuttunDeckView.DoublePressWindow.TotalMilliseconds);
            Calls("clock", "memo-workspace");

            calls.Clear();
            openWeb = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Tap(10);
            Calls();
            MouseDown(0);
            Calls("web");
            Advance((int)GeuttunDeckView.HoldThreshold.TotalMilliseconds);
            Check(status.Text == "! 다른 키를 실행하는 중입니다.", "A hold that reaches its threshold during a launch explains why it cannot run.");
            MouseUp(0);
            Tap(1);
            Advance((int)GeuttunDeckView.DoublePressWindow.TotalMilliseconds);
            Check(status.Text == "! 다른 키를 실행하는 중입니다." && !openWeb.Task.IsCompleted,
                "A single tap on a double-press key also reports an already running launch.");
            openWeb.SetResult(true);
            Until(() => GeuttunDeckView.GetKeyFeedback(Slot(10)) is "ok" or "warning");
            Calls("web");
            openWeb = null;
            Console.WriteLine("PASS XL overlapping presses: another slot flushes the first tap on press and busy holds/taps give feedback.");
        }

        internal void HideWithPendingPresses()
        {
            calls.Clear();
            store.SetKey(next, 2, Base with { Target = "clock" });
            store.SetKey(next, 14, Base with { Target = "clock" });
            GoHome();
            foreach (var slot in new[] { 2, 14 })
            {
                MouseDown(slot);
                view.TurnPageRemotely("next");
                Check(store.Read().ActivePageId == next, "Remote page turn while a cap is down.");
                MouseUp(slot);
                Calls();
                GoHome();
            }
            MouseDown(2);
            view.ResetDeviceContacts();
            view.ResetPendingPress();
            MouseUp(2);
            Calls();
            Check(view.HandleSlotPressKey(2, Key.Enter, ModifierKeys.None, repeat: true) &&
                view.HandleSlotPressKey(2, Key.Space, ModifierKeys.None, repeat: true), "Repeated plain presses never launch a second action.");
            Tap(2);
            Calls("memo-workspace");
            calls.Clear();
            Console.WriteLine("PASS XL plain, empty and held keys reject stale releases and key repeats.");
            Tap(1);
            view.ResetDeviceContacts();
            Advance((int)GeuttunDeckView.DoublePressWindow.TotalMilliseconds);
            Calls();
            MouseDown(0);
            view.ResetDeviceContacts();
            Advance((int)GeuttunDeckView.HoldThreshold.TotalMilliseconds);
            MouseUp(0);
            Calls();
            Check(view.HandleSlotPressKey(8, Key.Enter, ModifierKeys.Shift, repeat: false), "Hold before KVM switch.");
            view.ResetDeviceContacts();
            view.HandleSlotPressKeyUp(8, Key.Enter, ModifierKeys.None);
            Calls();
            Console.WriteLine("PASS XL USB switch clears pending taps, held buttons and trailing releases.");
            Tap(1);
            host.Hide();
            Pump();
            Check(view.IsLoaded && !view.IsVisible, "Hiding leaves the XL view loaded.");
            Check(!view.HandleSlotPressKey(1, Key.Enter, ModifierKeys.None, repeat: false), "Hidden keys reject input.");
            Advance((int)GeuttunDeckView.DoublePressWindow.TotalMilliseconds);
            Calls();
            host.Show();
            Pump();

            MouseDown(0);
            Check(view.HandleSlotPressKey(8, Key.Enter, ModifierKeys.Shift, repeat: false), "Arm a hold before hiding.");
            host.Hide();
            host.Show();
            Pump();
            view.HandleSlotPressKeyUp(8, Key.Enter, ModifierKeys.None);
            Advance((int)GeuttunDeckView.HoldThreshold.TotalMilliseconds);
            Calls();
            Tap(1);
            Advance((int)GeuttunDeckView.DoublePressWindow.TotalMilliseconds);
            Calls("clock");
            calls.Clear();
            Console.WriteLine("PASS XL visibility: pending tap, mouse hold and keyboard hold are dropped across Hide/Show.");
        }

        internal void RunSequences()
        {
            var started = clock.GetTimestamp();
            Down(Slot(3), Key.Enter);
            Pump();
            Calls();
            Check(status.Text.Contains("1/6", StringComparison.Ordinal) && GeuttunDeckView.GetKeyFeedback(Slot(3)) == "busy",
                "Sequence progress appears before the first step.");
            Advance(99);
            Calls();
            Advance(1);
            Calls("memo-workspace");
            Check(status.Text.Contains("2/6 작업 페이지", StringComparison.Ordinal), "Progress names the upcoming step.");
            Advance(199);
            Check(store.Read().ActivePageId == home, "A page step waits its own delay.");
            Advance(1);
            Check(store.Read().ActivePageId == last && status.Text.Contains("4/6", StringComparison.Ordinal),
                "Explicit page and next page steps run from the current page while the source stays guarded.");
            Advance(299);
            Calls("memo-workspace");
            Advance(1);
            Calls("memo-workspace", "todo-planner");
            Advance(99);
            Check(store.Read().ActivePageId == last, "Previous page also waits.");
            Advance(1);
            Calls("memo-workspace", "todo-planner", "layouts");
            Check(calls.Select(call => call.Time - started).SequenceEqual([100L, 600L, 700L]) &&
                store.Read().ActivePageId == next &&
                ((ComboBox)view.FindName("Pages")).SelectedItem is ComboBoxItem { Tag: string shown } && shown == next &&
                status.Text == "✓ 연속 동작: 6단계를 실행했습니다.",
                "Steps run once in order with their own delays, and the view displays the final page.");
            Check(view.HandleSlotPressKey(3, Key.Enter, ModifierKeys.None, repeat: true),
                "Repeating Enter from the same physical press cannot activate a key under the final page.");
            KeyEvent(Slot(3), Key.Enter, Keyboard.PreviewKeyUpEvent);

            GoHome();
            calls.Clear();
            failTodo = true;
            Click(Slot(5));
            Calls("memo-workspace", "todo-planner");
            Check(status.Text.Contains($"2/3단계 ‘{GeuttunDeckStore.KnownWidgetTargets["todo-planner"]}’에서 멈췄습니다", StringComparison.Ordinal) &&
                status.Text.Contains(Failure, StringComparison.Ordinal) && GeuttunDeckView.GetKeyFeedback(Slot(5)) == "warning",
                $"Failure stops the sequence at the failing step with its reason: '{status.Text}'.");
            failTodo = false;

            void StartWaiting()
            {
                calls.Clear();
                Click(Slot(4));
                Calls("memo-workspace");
                Check(status.Text.Contains("2/2", StringComparison.Ordinal), "The second step is waiting.");
            }
            void Canceled()
            {
                Advance(1000);
                Calls("memo-workspace");
            }

            StartWaiting();
            view.ResetDeviceContacts();
            Canceled();
            StartWaiting();
            view.ResetPendingPress();
            Canceled();
            StartWaiting();
            MouseDown(4);
            Canceled();
            MouseUp(4);
            Calls("memo-workspace");

            StartWaiting();
            Check(Down(Slot(4), Key.Escape), "The view handles Esc during a sequence.");
            Canceled();
            Check(status.Text.Contains("중단", StringComparison.Ordinal), "Esc announces cancellation.");

            StartWaiting();
            store.SelectProfile(otherProfile);
            Canceled();
            Check(store.ActiveProfile(store.Read()) == otherProfile, "A saved profile switch cancels the sequence.");
            GoHome();

            StartWaiting();
            var original = KeyAt(4)!;
            store.SetKey(home, 4, original with { Title = "편집된 키" });
            Canceled();
            store.SetKey(home, 4, original);
            view.ReloadProfiles();

            StartWaiting();
            accountCurrent = false;
            Canceled();
            accountCurrent = true;
            view.ReloadProfiles();

            StartWaiting();
            host.Content = null;
            Pump();
            Canceled();
            host.Content = view;
            Pump();

            calls.Clear();
            openWeb = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Click(Slot(7));
            Calls("web");
            Click(Slot(7));
            Calls("web");
            Check(!openWeb.Task.IsCompleted && status.Text.Contains("중단", StringComparison.Ordinal),
                "A second press cancels future steps while the fake launch remains in flight.");
            openWeb.SetResult(true);
            Until(() => GeuttunDeckView.GetKeyFeedback(Slot(7)) == "warning");
            Calls("web");
            openWeb = null;
            Console.WriteLine("PASS XL sequences: progress, ordered per-step delays, page/next/previous, failure reason, second press, Esc, profile/key/account/unload and in-flight launch cancellation.");
        }

        internal void EscapeDuringSequence()
        {
            calls.Clear();
            openWeb = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Click(Slot(7));
            Calls("web");
            foreach (var name in new[] { "Pages", "XlProfiles" })
            {
                var choice = (ComboBox)view.FindName(name);
                choice.IsDropDownOpen = true;
                Check(choice.IsDropDownOpen, $"Open the {name} dropdown before Esc.");
                Down(choice, Key.Escape);
                Check(!choice.IsDropDownOpen && status.Text.Contains("1/2", StringComparison.Ordinal),
                    $"Esc closes {name} without cancelling the in-flight sequence.");
            }

            Check(Down(Slot(7), Key.Escape) && status.Text.Contains("중단", StringComparison.Ordinal),
                "목록이 닫힌 상태에서 Esc를 누르면 연속 동작을 중단합니다.");
            Check(view.IsSequenceRunning && !openWeb.Task.IsCompleted && !Down(Slot(7), Key.Escape),
                "The second Esc can reach the window while the cancelled run is still awaiting its launch.");
            openWeb.SetResult(true);
            Until(() => !view.IsSequenceRunning);
            Calls("web");
            openWeb = null;
            Console.WriteLine("PASS XL Esc 처리 순서, 메뉴 닫기와 연속 동작 중단");
        }

        internal void EditDuringSequence()
        {
            calls.Clear();
            host.Width = 420;
            SetActiveWindow(new WindowInteropHelper(host).Handle);
            Pump();
            Slot(4).Focus();
            Click(Slot(4));
            Calls("memo-workspace");
            Check(status.Text.Contains("2/2", StringComparison.Ordinal), "The sequence shows progress before opening the editor.");

            Check(Down(Slot(4), Key.F2), "F2로 실행 중인 키의 편집 패널을 엽니다.");
            Until(() => !view.IsSequenceRunning);
            Check(view.IsEditing && ((GroupBox)view.FindName("InspectorHost")).IsVisible &&
                !host.OwnedWindows.OfType<ProPigWindow>().Any(window => window.IsVisible) &&
                status.Text == "! 연속 동작: 중단했습니다.",
                "연속 동작을 중단하고 기존 그뚠뎃 창에 편집 패널과 결과를 표시합니다.");
            Click((Button)view.FindName("Edit"));
            Advance(1000);
            Calls("memo-workspace");
            host.Width = 1020;
            Pump();
            Console.WriteLine("PASS XL editor cancellation: F2 replaces stale sequence progress and stops remaining steps.");
        }

        internal void EditKeyLogic()
        {
            calls.Clear();
            view.OpenEditor();
            Click(Slot(12));
            var panel = (GroupBox)view.FindName("InspectorHost");
            T Field<T>(string name) where T : FrameworkElement => Named<T>(panel, name);
            Field<Expander>("고급").IsExpanded = true;
            Pump();
            var actions = Field<ComboBox>("키 동작");
            var hold = Field<ComboBox>("길게 누르면");
            var twice = Field<ComboBox>("두 번 누르면");
            Check(Choice(hold) == "none" && Choice(twice) == "none" && hold.Items.OfType<ComboBoxItem>().All(item => !Equals(item.Tag, "sequence")),
                "Press variants start as 없음 and only offer single actions.");
            Choose(actions, "sequence");
            var review = Field<ListBox>("연속 동작 실행 순서");
            var remove = Field<Button>("선택한 단계 삭제");
            Check(review.Items.Count == 1 && !remove.IsEnabled && KeyAt(12) is { Action: "none", Steps: null } &&
                !Field<Button>("▶ 실행해 보기").IsEnabled,
                "연속 동작은 패널에 미지정 단계 하나를 보여 주고, 저장 파일에는 이전 버전도 여는 '동작 없음'으로 둡니다.");

            Choose(hold, "web");
            Choose(twice, "web");
            Check(VisibleAutomationName(Field<TextBox>("길게 누르면 · 웹 주소")) == "길게 누르면 · 웹 주소" &&
                VisibleAutomationName(Field<TextBox>("두 번 누르면 · 웹 주소")) == "두 번 누르면 · 웹 주소",
                "The Hold and Double web fields have distinct screen reader names.");
            Choose(hold, "hotkey");
            var shortcut = Visuals<GeuttunDeckShortcutField>(panel).Single();
            Visuals<Expander>(shortcut).Single(expander => Equals(expander.Header, "기본 단축키 찾기")).IsExpanded = true;
            Pump();
            Check(VisibleAutomationName(Field<ComboBox>("길게 누르면 · 기본 단축키 선택")) == "길게 누르면 · 기본 단축키 선택",
                "The Hold shortcut fields carry the gesture context.");
            Choose(hold, "audio");
            Choose(Field<ComboBox>("길게 누르면 · 음소거 대상"), "mic");
            Choose(twice, "previous-page");
            Choose(Field<ComboBox>("단계 동작"), "widget");
            Field<Slider>("실행 전 대기 시간(초)").Value = .3;
            Click(Field<Button>("단계 추가"));
            Choose(Field<ComboBox>("단계 동작"), "page");
            Choose(Field<ComboBox>("2단계 · 페이지"), next);
            Field<Slider>("실행 전 대기 시간(초)").Value = 1.2;
            Click(Field<Button>("선택한 단계를 위로 이동"));
            Check(review.SelectedIndex == 0 && AutomationProperties.GetName((ListBoxItem)review.Items[0]).Contains("작업 페이지", StringComparison.Ordinal) &&
                AutomationProperties.GetName((ListBoxItem)review.Items[1]).Contains("런처", StringComparison.Ordinal),
                "The review list reflects the reordered actions, targets and delays.");
            Check(VisibleAutomationName(Field<ComboBox>("1단계 · 페이지")) == "1단계 · 페이지",
                "Reordering a step updates the effective target name.");
            Click(Field<Button>("선택한 단계를 아래로 이동"));
            Click(Field<Button>("선택한 단계를 위로 이동"));

            Click(Field<Button>("단계 추가"));
            Choose(Field<ComboBox>("단계 동작"), "app");
            Check(VisibleAutomationName(Field<TextBox>("3단계 · 앱")) == "3단계 · 앱", "An app target identifies its step.");
            Check(review.Items.Count == 3 && KeyAt(12)?.Steps?.Count == 2 && !Field<Button>("▶ 실행해 보기").IsEnabled,
                "대상 없는 단계는 패널에만 남고 저장 파일에는 들어가지 않으며, 시험 실행을 비활성화합니다.");
            Click(remove);
            var saved = KeyAt(12);
            Check(saved is { Action: "sequence" } && saved.Hold == new GeuttunDeckStep("audio", "mic") &&
                saved.Double == new GeuttunDeckStep("previous-page", "") && saved.Steps == new GeuttunDeckSteps(
                    [new("page", next, 1200), new("widget", "quick-launcher", 300)]) &&
                store.HistoryLabel(store.Read()) == "‘연속 동작’ 연속 동작 편집", "단계 제거와 순서, 대기 시간, 누르는 방법이 자동 저장됩니다.");
            var afterUndo = store.ApplyHistory(redo: false, store.Read())?.State ?? throw new InvalidOperationException("Missing sequence edit history.");
            Check(afterUndo.Pages.Single(page => page.Id == home).Keys.GetValueOrDefault(12) != saved,
                "실행 취소는 마지막으로 저장된 편집을 되돌립니다.");
            var redone = store.ApplyHistory(redo: true, afterUndo)?.State ?? throw new InvalidOperationException("Missing sequence redo.");
            Check(redone.Pages.Single(page => page.Id == home).Keys[12] == saved, "다시 실행하면 저장된 연속 동작으로 돌아옵니다.");
            view.ReloadProfiles();

            Click(Slot(13));
            var search = Field<TextBox>("동작 또는 대상 검색");
            search.Text = "마이크";
            Pump();
            var mic = Visuals<Button>(panel).Single(button => AutomationProperties.GetAutomationId(button) == "XLActionResult-audio-mic");
            Click(mic);
            Check(Choice(Field<ComboBox>("키 동작")) == "audio" && Choice(Field<ComboBox>("음소거 전환 대상")) == "mic" &&
                Field<TextBox>("키 이름").Text == "마이크 음소거" && Choice(Field<ComboBox>("기본 아이콘")) == "music" &&
                Field<TextBox>("키 색상 코드").Text == "#75BCFF", "Audio search uses the target and previews matching defaults.");
            Check(KeyAt(13) is { Action: "audio", Target: "mic", Icon: "music" }, "An audio key round trips through the same form.");

            Click(Slot(14));
            var speaker = new GeuttunDeckCatalogDrag.ActionId("audio", "speaker");
            view.ApplyCatalogToSelection(speaker);
            Pump();
            Check(KeyAt(14) is { Action: "audio", Target: "speaker", Icon: "music" }, "Catalog application supports concrete audio targets.");
            Click(Slot(15));
            view.ApplyCatalogToSelection(new("sequence"));
            Pump();
            Check(Choice(Field<ComboBox>("키 동작")) == "sequence" && KeyAt(15) is null or { Action: "none" },
                "카탈로그의 연속 동작은 편집 패널에서 미지정 단계로 표시하고, 저장 파일에는 '동작 없음'으로 둡니다.");

            host.Width = 420;
            Pump();
            Click(Slot(12));
            Check(panel.IsVisible && !host.OwnedWindows.OfType<Window>().Any(window => window.IsVisible) &&
                Choice(Field<ComboBox>("길게 누르면")) == "audio" &&
                Choice(Field<ComboBox>("두 번 누르면")) == "previous-page" &&
                Field<ListBox>("연속 동작 실행 순서").Items.Count == 2 &&
                Field<Slider>("실행 전 대기 시간(초)").Value == 1.2 && KeyAt(12) == saved,
                "좁은 창의 오른쪽 패널에서도 저장된 누르는 방법과 연속 동작이 복원됩니다.");
            Calls();
            Console.WriteLine("PASS XL 연속 동작 단계 편집과 실행 취소, 누르는 방법, 오디오 기본값 및 카탈로그 적용");
        }

        public void Dispose() => host.Close();
    }

    internal sealed class ManualClock : TimeProvider
    {
        private readonly List<Alarm> alarms = [];
        private long milliseconds;

        public override long TimestampFrequency => 1000;
        public override long GetTimestamp() => milliseconds;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new Alarm(this, callback, state);
            timer.Change(dueTime, period);
            alarms.Add(timer);
            return timer;
        }

        internal void Advance(int elapsed)
        {
            milliseconds += elapsed;
            foreach (var timer in alarms.ToArray())
                if (timer.Due <= milliseconds) timer.Fire();
        }

        private sealed class Alarm(ManualClock clock, TimerCallback callback, object? state) : ITimer
        {
            internal long Due { get; private set; } = long.MaxValue;

            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                Check(period == Timeout.InfiniteTimeSpan, "The test clock handles one-shot timers.");
                Due = dueTime == Timeout.InfiniteTimeSpan ? long.MaxValue :
                    clock.milliseconds + (long)Math.Ceiling(dueTime.TotalMilliseconds);
                return true;
            }

            internal void Fire()
            {
                Dispose();
                callback(state);
            }

            public void Dispose() { Due = long.MaxValue; clock.alarms.Remove(this); }
            public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
        }
    }

    private sealed class FixtureTouch(Button button) : TouchDevice(101)
    {
        private TouchAction action;

        internal bool Down()
        {
            SetActiveSource(PresentationSource.FromVisual(button));
            Activate();
            action = TouchAction.Down;
            return ReportDown();
        }

        internal void Up()
        {
            action = TouchAction.Up;
            ReportUp();
            Deactivate();
        }

        public override TouchPoint GetTouchPoint(IInputElement relativeTo)
        {
            var reference = relativeTo as UIElement ?? (UIElement)ActiveSource.RootVisual;
            var position = button.TranslatePoint(new Point(button.ActualWidth / 2, button.ActualHeight / 2), reference);
            return new TouchPoint(this, position, new Rect(position, new Size(1, 1)), action);
        }

        public override TouchPointCollection GetIntermediateTouchPoints(IInputElement relativeTo) =>
            new() { GetTouchPoint(relativeTo) };
    }

    private static void MouseEvent(Button slot, RoutedEvent route) =>
        slot.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
            { RoutedEvent = route, Source = slot });

    private static bool KeyEvent(UIElement target, Key key, RoutedEvent route)
    {
        var input = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(target), Environment.TickCount, key)
            { RoutedEvent = route, Source = target };
        target.RaiseEvent(input);
        return input.Handled;
    }

    private static bool Down(UIElement target, Key key) =>
        KeyEvent(target, key, Keyboard.PreviewKeyDownEvent) || KeyEvent(target, key, Keyboard.KeyDownEvent);

    private static void Click(Button button)
    {
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, button));
        Pump();
    }

    private static void Choose(ComboBox field, string value)
    {
        field.SelectedItem = field.Items.OfType<ComboBoxItem>().Single(item => Equals(item.Tag, value));
        Pump();
    }

    private static string? Choice(ComboBox field) => (field.SelectedItem as ComboBoxItem)?.Tag as string;

    private static string? VisibleAutomationName(FrameworkElement field) => UIElementAutomationPeer.CreatePeerForElement(field)?.GetName();

    private static T Named<T>(DependencyObject parent, string name) where T : FrameworkElement =>
        Visuals<T>(parent).Single(child => child.IsVisible && AutomationProperties.GetName(child) == name);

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

    private static void Until(Func<bool> ready)
    {
        var elapsed = System.Diagnostics.Stopwatch.StartNew();
        while (!ready() && elapsed.ElapsedMilliseconds < 2000)
        {
            Thread.Sleep(5);
            Pump();
        }
        Check(ready(), "The fake asynchronous action did not finish.");
    }

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}
