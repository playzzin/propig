using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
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
            if (args[0] == "--xl-press-logic") DesktopLayerChecks.RunOnFixtureDesktop("--xl-press-logic-child");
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
            using var deck = new DeckFixture(root.FullName);
            deck.PressVariants();
            deck.RunSequences();
            deck.EditKeyLogic();
            Check(deck.OrdinaryStarts == 0, "Every action was intercepted by the fake dispatcher or launcher.");
            Console.WriteLine("PASS XL press logic: zero real launches, keystrokes or audio changes.");
        }
        finally
        {
            app.Shutdown();
            root.Delete(recursive: true);
        }
    }

    private sealed class DeckFixture : IDisposable
    {
        private const string Failure = "검사 대상이 닫혔습니다.";
        private static readonly GeuttunDeckKey Base = new("검사 키", "widget", "memo", "#42566A", "note");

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
        private TaskCompletionSource<bool>? openWeb;
        internal int OrdinaryStarts { get; private set; }

        internal DeckFixture(string directory)
        {
            var screen = new WindowsLaunchMonitor.Display(new string('1', 32), "fixture", "검사 화면", Primary: true);
            var monitor = new WindowsLaunchMonitor(() => [screen], _ => @"C:\fixture\msedge.exe",
                (_, _, _) => { Record("web"); return openWeb?.Task ?? Task.FromResult(true); },
                activation: () => (0, null));
            var launcher = new GeuttunDeckLauncher(monitor, start: _ => OrdinaryStarts++);
            store = new GeuttunDeckStore(directory, null, GeuttunDeckKind.XL)
            {
                OpenWidgetOnMonitor = (target, _, _) =>
                {
                    Record(target);
                    return target == "todo" && failTodo ? "! " + Failure : "✓ 위젯을 열었습니다.";
                },
                ToggleAudio = (target, current) =>
                {
                    Check(current(), "The audio variant requires a current source key.");
                    Record(target);
                    return "✓ 음소거를 전환했습니다.";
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
            store.SetKey(home, 3, Sequence("작업 순서", new("widget", "memo", 100), new("page", next, 200),
                new("next-page", ""), new("widget", "todo", 300), new("previous-page", "", 100), new("layouts", "")));
            store.SetKey(home, 4, Sequence("중단 검사", new("widget", "memo"), new("widget", "todo", 600)));
            store.SetKey(home, 5, Sequence("실패 검사", new("widget", "memo"), new("widget", "todo"), new("layouts", "")));
            store.SetKey(home, 6, Base with { Hold = new("audio", "speaker"), Double = new("audio", "mic") });
            store.SetKey(home, 7, Sequence("실행 중 중단", new("web", "https://example.test/fixture"), new("layouts", "")));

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
            Calls("memo");
            Check(view.HandleSlotPressKey(0, Key.Enter, ModifierKeys.Shift, repeat: false) &&
                view.HandleSlotPressKey(0, Key.Enter, ModifierKeys.Shift, repeat: true), "Shift+Enter is a non-repeating hold gesture.");
            Calls("memo", "speaker");

            var touch = new FixtureTouch(Slot(0));
            Check(touch.Down(), "The held key captures touch on the input route.");
            Advance(hold - 1);
            Calls("memo", "speaker");
            Advance(1);
            Calls("memo", "speaker", "speaker");
            touch.Up();
            Calls("memo", "speaker", "speaker");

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
            Calls("memo");
            Tap(2);
            Calls("memo", "memo");
            Advance(hold + twice);
            Calls("memo", "memo");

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
            Calls("memo");
            Check(status.Text.Contains("2/6 작업 페이지", StringComparison.Ordinal), "Progress names the upcoming step.");
            Advance(199);
            Check(store.Read().ActivePageId == home, "A page step waits its own delay.");
            Advance(1);
            Check(store.Read().ActivePageId == last && status.Text.Contains("4/6", StringComparison.Ordinal),
                "Explicit page and next page steps run from the current page while the source stays guarded.");
            Advance(299);
            Calls("memo");
            Advance(1);
            Calls("memo", "todo");
            Advance(99);
            Check(store.Read().ActivePageId == last, "Previous page also waits.");
            Advance(1);
            Calls("memo", "todo", "layouts");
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
            Calls("memo", "todo");
            Check(status.Text.Contains($"2/3단계 ‘{GeuttunDeckStore.WidgetTargets["todo"]}’에서 멈췄습니다", StringComparison.Ordinal) &&
                status.Text.Contains(Failure, StringComparison.Ordinal) && GeuttunDeckView.GetKeyFeedback(Slot(5)) == "warning",
                $"Failure stops the sequence at the failing step with its reason: '{status.Text}'.");
            failTodo = false;

            void StartWaiting()
            {
                calls.Clear();
                Click(Slot(4));
                Calls("memo");
                Check(status.Text.Contains("2/2", StringComparison.Ordinal), "The second step is waiting.");
            }
            void Canceled()
            {
                Advance(1000);
                Calls("memo");
            }

            StartWaiting();
            MouseDown(4);
            Canceled();
            MouseUp(4);
            Calls("memo");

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

        internal void EditKeyLogic()
        {
            calls.Clear();
            view.OpenEditor();
            Click(Slot(12));
            var panel = (GroupBox)view.FindName("InspectorHost");
            T Field<T>(string name) where T : FrameworkElement => Named<T>(panel, name);
            var actions = Field<ComboBox>("키 동작");
            var hold = Field<ComboBox>("길게 누르면");
            var twice = Field<ComboBox>("두 번 누르면");
            Check(Choice(hold) == "none" && Choice(twice) == "none" && hold.Items.OfType<ComboBoxItem>().All(item => !Equals(item.Tag, "sequence")),
                "Press variants start as 없음 and only offer single actions.");
            Choose(actions, "sequence");
            var review = Field<ListBox>("연속 동작 실행 순서");
            var remove = Field<Button>("선택한 단계 삭제");
            Check(review.Items.Count == 1 && !remove.IsEnabled && KeyAt(12) == null, "A sequence starts with one required draft row.");

            Choose(hold, "audio");
            Choose(Field<ComboBox>("음소거 전환 대상"), "mic");
            Choose(twice, "previous-page");
            Choose(Field<ComboBox>("단계 동작"), "widget");
            Choose(Field<ComboBox>("열 위젯"), "todo");
            Field<Slider>("실행 전 대기 시간(초)").Value = .3;
            Click(Field<Button>("단계 추가"));
            Choose(Field<ComboBox>("단계 동작"), "page");
            Choose(Field<ComboBox>("이동할 페이지"), next);
            Field<Slider>("실행 전 대기 시간(초)").Value = 1.2;
            Click(Field<Button>("선택한 단계를 위로 이동"));
            Check(review.SelectedIndex == 0 && AutomationProperties.GetName((ListBoxItem)review.Items[0]).Contains("작업 페이지", StringComparison.Ordinal) &&
                AutomationProperties.GetName((ListBoxItem)review.Items[1]).Contains("할 일", StringComparison.Ordinal),
                "The review list reflects the reordered actions, targets and delays.");
            Click(Field<Button>("선택한 단계를 아래로 이동"));
            Click(Field<Button>("선택한 단계를 위로 이동"));

            Click(Field<Button>("단계 추가"));
            Click(Field<Button>("저장"));
            Check(view.HasUnsavedDraft && KeyAt(12) == null, "An incomplete step keeps the draft and creates no entry.");
            Click(remove);
            Click(Field<Button>("저장"));
            var saved = KeyAt(12);
            Check(saved is { Action: "sequence" } && saved.Hold == new GeuttunDeckStep("audio", "mic") &&
                saved.Double == new GeuttunDeckStep("previous-page", "") && saved.Steps == new GeuttunDeckSteps(
                    [new("page", next, 1200), new("widget", "todo", 300)]) &&
                store.HistoryLabel(store.Read()) == "‘연속 동작’ 연속 동작 편집", "The inspector saves the entire draft in one labeled edit.");
            var afterUndo = store.ApplyHistory(redo: false, store.Read())?.State ?? throw new InvalidOperationException("Missing sequence edit history.");
            Check(!afterUndo.Pages.Single(page => page.Id == home).Keys.ContainsKey(12), "One undo removes all parts of the edited key.");
            store.ApplyHistory(redo: true, afterUndo);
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
            Click(Field<Button>("저장"));
            Check(KeyAt(13) is { Action: "audio", Target: "mic", Icon: "music" }, "An audio key round trips through the same form.");

            Click(Slot(14));
            var speaker = new GeuttunDeckCatalogDrag.ActionId("audio", "speaker");
            view.ApplyCatalogToSelection(speaker, modal: null);
            Pump();
            Check(KeyAt(14) is { Action: "audio", Target: "speaker", Icon: "music" }, "Catalog application supports concrete audio targets.");
            Click(Slot(15));
            view.ApplyCatalogToSelection(new("sequence"), modal: null);
            Pump();
            Check(Choice(Field<ComboBox>("키 동작")) == "sequence" && KeyAt(15) == null && view.HasUnsavedDraft,
                "Catalog application opens a sequence draft for review.");
            Click(Field<Button>("되돌리기"));

            host.Width = 420;
            Pump();
            Exception? modalFailure = null;
            var inspected = false;
            _ = host.Dispatcher.InvokeAsync(() =>
            {
                if (host.OwnedWindows.OfType<ProPigWindow>().SingleOrDefault(window => window.IsVisible) is not { } modal) return;
                try
                {
                    Pump();
                    Check(Choice(Named<ComboBox>(modal, "길게 누르면")) == "audio" &&
                        Choice(Named<ComboBox>(modal, "두 번 누르면")) == "previous-page" &&
                        Named<ListBox>(modal, "연속 동작 실행 순서").Items.Count == 2 &&
                        Named<Slider>(modal, "실행 전 대기 시간(초)").Value == 1.2,
                        "The narrow modal reopens the exact saved press variants and sequence.");
                    Click(Named<Button>(modal, "저장"));
                    inspected = true;
                }
                catch (Exception error) { modalFailure = error; }
                finally { if (modal.IsVisible) modal.Close(); }
            }, DispatcherPriority.ContextIdle);
            Click(Slot(12));
            if (modalFailure != null) throw new InvalidOperationException("Modal round trip failed.", modalFailure);
            Check(inspected && KeyAt(12) == saved, "The modal saves and preserves the same sequence.");
            Calls();
            Console.WriteLine("PASS XL key logic editor: inspector/modal round trip, step review/add/reorder/remove, one undo, audio defaults and catalog placement.");
        }

        public void Dispose() => host.Close();
    }

    private sealed class ManualClock : TimeProvider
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
