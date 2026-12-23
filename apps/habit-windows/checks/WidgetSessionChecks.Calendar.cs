using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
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
using Microsoft.Web.WebView2.Wpf;
using Microsoft.Win32;
using ProPig.Habits;

internal static partial class WidgetSessionChecks
{
    private static readonly CultureInfo CalendarKorean = CultureInfo.GetCultureInfo("ko-KR");

    internal static void CheckNativeCalendarWindows()
    {
        (bool Account, string[] Phases)[] scenarios =
        [
            (false, ["calendar-open", "calendar-restore"]),
            (true, ["calendar-open", "calendar-restore"]),
            (true, ["calendar-revoked"])
        ];
        foreach (var (account, phases) in scenarios)
        {
            var profile = Directory.CreateTempSubdirectory("propig-calendar-check-");
            File.WriteAllText(Path.Combine(profile.FullName, ".calendar-fixture"), profile.Name);
            try
            {
                foreach (var phase in phases)
                    DesktopLayerChecks.RunOnFixtureDesktop($"--widget-session-live {phase} \"{profile.FullName}\"{(account ? " --account" : "")}");
            }
            finally { profile.Delete(recursive: true); }
        }
    }

    private static void PrepareCalendarFixture(string phase, string directory, bool account)
    {
        var profile = new DirectoryInfo(Path.GetFullPath(directory));
        Check(DesktopLayerChecks.OnFixtureDesktop() &&
            profile.Parent?.FullName == Path.TrimEndingDirectorySeparator(Path.GetTempPath()) &&
            profile.Name.StartsWith("propig-calendar-check-", StringComparison.Ordinal) &&
            !profile.Attributes.HasFlag(FileAttributes.ReparsePoint) &&
            File.ReadAllText(Path.Combine(profile.FullName, ".calendar-fixture")) == profile.Name,
            "Calendar checks require a disposable profile on an unswitched desktop.");
        Environment.SetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER", Path.Combine(profile.FullName, "WidgetBrowser"));
        if (phase == "calendar-restore") return;
        new WidgetLayoutStore(directory, null).ReadOrUpdate(layout =>
        {
            layout.CombinedClockLayout = false;
            layout.SetOpen("calendar", account ? null : "other-calendar-account", true);
            if (phase == "calendar-revoked")
            {
                layout.SetOpen("calendar", FixtureUid, true);
                layout.SetOpen("dock", null, true);
                WidgetEntry.ForSurface(DesktopSurface.Todo).SetOpen(layout, null, true);
            }
            var placement = layout.Placement("calendar");
            placement.Width = 240;
            placement.Height = 322;
            placement.ScalePercent = 125;
            placement.Window = new(AlwaysOnTop: true, ClickThrough: true);
            placement.HiddenParts = ["adjacent-dates"];
        });
    }

    private sealed class CalendarRefreshFixture
    {
        private readonly TaskCompletionSource<HttpResponseMessage> response = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal int Requests { get; private set; }

        internal async Task<HttpResponseMessage> Refresh(string refreshToken, CancellationToken cancel)
        {
            Check(refreshToken == "unused-fixture", "The refresh must use only the synthetic session.");
            Requests++;
            return await response.Task.WaitAsync(cancel);
        }

        internal void Revoke()
        {
            var denial = new HttpResponseMessage(HttpStatusCode.BadRequest)
            {
                Content = new StringContent("""{"error":{"message":"USER_DISABLED"}}""")
            };
            if (!response.TrySetResult(denial)) denial.Dispose();
        }
    }

    private static CalendarRefreshFixture HoldCalendarRefresh(HabitApp controller)
    {
        var fixture = new CalendarRefreshFixture();
        const BindingFlags instanceFields = BindingFlags.Instance | BindingFlags.NonPublic;
        // Reuse FirebaseHabits' response seam without widening the product startup API for this fixture.
        var firebase = typeof(HabitApp).GetFields(instanceFields).Single(field => field.FieldType == typeof(FirebaseHabits)).GetValue(controller);
        var callback = typeof(FirebaseHabits).GetFields(instanceFields)
            .Single(field => field.FieldType == typeof(Func<string, CancellationToken, Task<HttpResponseMessage>>));
        callback.SetValue(firebase, (Func<string, CancellationToken, Task<HttpResponseMessage>>)fixture.Refresh);
        return fixture;
    }

    private static async Task CheckCalendarRevocation(Application app, HabitApp controller, string directory, CalendarRefreshFixture refresh)
    {
        var label = WidgetEntry.ForSurface(DesktopSurface.Clock).Label;
        ProPigWindow[] Calendars() => app.Windows.OfType<ProPigWindow>().Where(window => window.SurfaceName == label).ToArray();
        var todo = WidgetEntry.ForSurface(DesktopSurface.Todo);
        bool GuestTodoVisible() => app.Windows.OfType<ProPigWindow>().Any(window => window.SurfaceName == todo.Label && window.IsVisible);
        try
        {
            await WaitFor(() => refresh.Requests == 1 && Calendars() is [{ IsVisible: true }],
                "An account calendar must restore while its only token refresh is held.");
            var early = Calendars().Single();
            Check(!controller.SessionRestored && !early.IsActive && !GuestTodoVisible() && Visuals<NativeCalendar>(early).Count() == 1,
                "Only the current account window should be visible before its refresh response.");
            var closed = false;
            early.Closed += (_, _) => closed = true;
            refresh.Revoke();
            await WaitFor(() => controller.SessionRestored && closed && Calendars() is [{ IsVisible: true }] && GuestTodoVisible(),
                "A rejected account must close its calendar and restore the guest windows.");
            var layout = new WidgetLayoutStore(directory, null).ReadOrUpdate();
            Check(!ReferenceEquals(early, Calendars().Single()) && !File.Exists(Path.Combine(directory, "session.bin")) &&
                LegacyWidgetFixtures.Catalog.ToRestore(layout, FixtureUid).Single().Id == "clock" &&
                LegacyWidgetFixtures.Catalog.ToRestore(layout, null).Select(entry => entry.Id).ToHashSet().SetEquals(["clock", todo.Id]) &&
                !layout.GuestWidgets.Contains("dock"),
                "The rejected account must leave both persisted layouts intact and restore a new guest calendar.");
            Console.WriteLine("PASS account calendar restores before a held refresh; rejection closes it and restores the guest layout once.");
        }
        finally { refresh.Revoke(); }
    }

    private static async Task CheckCalendarPhase(Application app, HabitApp controller, string phase, string directory, bool account)
    {
        var label = WidgetEntry.ForSurface(DesktopSurface.Clock).Label;
        ProPigWindow? Window() => app.Windows.OfType<ProPigWindow>().SingleOrDefault(window => window.SurfaceName == label);
        var restore = phase == "calendar-restore";
        if (!restore)
        {
            Check(Window() == null, "A different owner's open calendar cannot restore in this session.");
            controller.ActivatePanel("main");
            Visuals<TextBox>(app.MainWindow).Single(box => box.IsVisible).Text = "달력";
            app.MainWindow.UpdateLayout();
            ClickCalendar(NamedButton(app.MainWindow, label + " 열기"));
        }
        await WaitFor(() => Window() is { IsVisible: true }, "The calendar must open via the catalog or restore offline.");
        var window = Window()!;
        window.UpdateLayout();
        var combined = Visuals<LocalPcWidgetView>(window).Single();
        var calendar = Visuals<NativeCalendar>(combined).Single();
        var today = DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(9)).DateTime);
        Check(!Visuals<WebView2>(window).Any() && !Directory.Exists(Path.Combine(directory, "WidgetBrowser")) &&
            AutomationProperties.GetName(calendar) == "달력" && MonthHeading(calendar) == today.ToString("yyyy년 M월", CalendarKorean) &&
            Cells(calendar).Count(cell => cell.IsVisible) == DateTime.DaysInMonth(today.Year, today.Month) && DateLabel(calendar, today).IsVisible,
            "The session must show a native calendar with KST today and the saved date visibility without opening a WebView2 profile.");
        Check(Math.Abs(window.ActualWidth - 240) < 2 && Math.Abs(window.ActualHeight - 322) < 2 && window.Topmost && window.PassesPointerInput &&
            ((FrameworkElement)combined.Content).LayoutTransform is ScaleTransform { ScaleX: 1.25 } &&
            Visuals<NativeWeatherPanel>(combined).Count() == 1,
            "The narrow window must honor the persisted scale, size and window options.");
        CheckCompactDates(calendar);
        var actions = window.ContextMenu.Items.OfType<MenuItem>().Select(item => item.Header).OfType<string>().ToArray();
        Check(actions.Contains("위젯 설정…") && actions.Contains("창 동작 설정") && actions.Contains("앱 열기"),
            "Common window and appearance settings stay available on the unified widget.");
        var layout = new WidgetLayoutStore(directory, null).ReadOrUpdate();
        Check(LegacyWidgetFixtures.Catalog.ToRestore(layout, account ? FixtureUid : null).Single().Id == "clock" &&
            File.Exists(Path.Combine(directory, "session.bin")) == account,
            "The old calendar must restore the unified widget for the current owner.");
        if (restore)
        {
            Check(!window.IsActive, "An automatically restored calendar must not take focus.");
            var position = File.ReadAllLines(Path.Combine(directory, "calendar-position"))
                .Select(value => double.Parse(value, CultureInfo.InvariantCulture)).ToArray();
            Check(Math.Abs(window.Left - position[0]) < 2 && Math.Abs(window.Top - position[1]) < 2,
                "The calendar must restore the position left by the earlier process.");
        }
        else
        {
            ClickCalendar(NamedButton(app.MainWindow, label + " 창 찾기"));
            Check(ReferenceEquals(Window(), window), "Repeat catalog activation must find the existing calendar.");
            controller.ActivatePanel("calendar");
            Check(ReferenceEquals(Window(), window), "The legacy calendar link must find the same window.");
            bool CalendarSaved() => new WidgetLayoutStore(directory, null).ReadOrUpdate()
                .FindPlacement(account ? FixtureUid : null, "clock")?.CalendarExpanded == true;
            ClickCalendar(NamedButton(combined, "달력 접기"));
            window.UpdateLayout();
            Check(!calendar.IsVisible && !CalendarSaved() && Math.Abs(window.ActualHeight - 322) < 2,
                "Hiding the month must persist without resizing a custom-size clock.");
            ClickCalendar(NamedButton(combined, $"{today.Month}월 달력 열기"));
            window.UpdateLayout();
            Check(calendar.IsVisible && CalendarSaved() && Math.Abs(window.ActualHeight - 322) < 2,
                "Showing the month must persist and preserve custom dimensions before restart.");
            controller.EditWidgetsFromTray();
            Check(window.IsEditingLayout && !window.PassesPointerInput, "Placement editing must restore pointer input on the native calendar.");
            app.MainWindow.Close();
            Check(!window.IsEditingLayout && window.PassesPointerInput, "Leaving the placement editor must restore click-through.");
            window.Left = SystemParameters.WorkArea.Left + 40;
            window.Top = SystemParameters.WorkArea.Top + 50;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            File.WriteAllLines(Path.Combine(directory, "calendar-position"),
                new[] { window.Left, window.Top }.Select(value => value.ToString("R", CultureInfo.InvariantCulture)));
            if (!account) await CheckCalendarClockAndAppearance(controller);
        }
        Console.WriteLine($"PASS native calendar {(account ? "synthetic account" : "guest")} {phase}: offline catalog/restore, scope, scaling and host options.");
    }

    private static async Task CheckCalendarClockAndAppearance(HabitApp controller)
    {
        var clock = new CalendarClock { Now = new(2024, 1, 31, 14, 59, 59, 750, TimeSpan.Zero) };
        var window = new ProPigWindow("Calendar time fixture", 241, 322);
        window.UseWidgetFrame();
        using var calendar = new NativeCalendar(window, clock);
        window.Content = calendar;
        window.Show();
        try
        {
            window.UpdateLayout();
            Check(MonthHeading(calendar) == "2024년 1월", "The day before KST midnight must still use January.");
            clock.Now = new(2024, 1, 31, 15, 0, 0, TimeSpan.Zero);
            await WaitFor(() => MonthHeading(calendar) == "2024년 2월", "The calendar's midnight timer must cross the KST month boundary.");
            var dates = Cells(calendar);
            Check(dates.Length == 42 && AutomationProperties.GetName((TextBlock)dates[0].Child) == "2024년 1월 28일 일요일" &&
                AutomationProperties.GetName((TextBlock)dates[41].Child) == "2024년 3월 9일 토요일" && DateLabel(calendar, new(2024, 2, 29)).IsVisible &&
                AutomationProperties.GetName(DateLabel(calendar, new(2024, 2, 1))).EndsWith(", 오늘", StringComparison.Ordinal),
                "The leap month must render six Sunday-first weeks with its leap day and an accessible current date.");
            var previous = NamedButton(calendar, "이전 달");
            var today = NamedButton(calendar, "오늘");
            var next = NamedButton(calendar, "다음 달");
            Check(new ButtonAutomationPeer(previous).GetName() == "이전 달" && new ButtonAutomationPeer(next).GetName() == "다음 달" && !today.IsEnabled,
                "Month navigation must expose names and disable Today in the current month.");
            SetCalendarFocus(new WindowInteropHelper(window).Handle);
            Keyboard.Focus(previous);
            KeyCalendar(previous, Key.PageUp);
            Check(previous.IsKeyboardFocused && today.IsEnabled && MonthHeading(calendar) == "2024년 1월", "Page Up must move the month and keep keyboard focus.");
            Check(previous.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)) && today.IsKeyboardFocused,
                "Tab order must move from Previous to Today while browsing.");
            clock.Now = new(2024, 2, 29, 15, 0, 0, TimeSpan.Zero);
            calendar.OnPowerModeChanged(null, new(PowerModes.Resume));
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Check(MonthHeading(calendar) == "2024년 1월" && today.IsKeyboardFocused, "Resume must preserve a browsed month and its keyboard focus.");
            KeyCalendar(today, Key.Home);
            Check(MonthHeading(calendar) == "2024년 3월" && previous.IsKeyboardFocused && !today.IsEnabled,
                "Home must return to KST Today without stranding focus on a disabled button.");

            clock.Now = new(2021, 5, 30, 18, 0, 0, TimeSpan.Zero);
            calendar.OnPowerModeChanged(null, new(PowerModes.Resume));
            await WaitFor(() => MonthHeading(calendar) == "2021년 5월", "A resumed follow-today calendar must catch up.");
            var last = DateLabel(calendar, new(2021, 5, 31));
            Check(Grid.GetRow((Border)last.Parent) == 6, "A six-week month must place its last day in the sixth week.");
            KeyCalendar(previous, Key.PageDown);
            Check(MonthHeading(calendar) == "2021년 6월", "Page Down must open the next month.");
            ClickCalendar(today);
            calendar.ApplyPresentation(new() { ScalePercent = 125, HiddenParts = ["weekends", "adjacent-dates"] });
            window.UpdateLayout();
            Check(Cells(calendar).Count(cell => cell.IsVisible) == 21 && !DateLabel(calendar, new(2021, 5, 30)).IsVisible &&
                !DateLabel(calendar, new(2021, 6, 1)).IsVisible &&
                Visuals<TextBlock>(calendar).Single(label => AutomationProperties.GetName(label) == "일요일").Visibility == Visibility.Collapsed,
                "Both display options must hide their dates or headers.");
            calendar.ApplyPresentation(new() { ScalePercent = 125 });
            window.UpdateLayout();
            Check(Cells(calendar).All(cell => cell.IsVisible), "Re-enabling date parts must show all 42 slots in the same month.");
            CheckCompactDates(calendar);

            Keyboard.Focus(previous);
            var sunday = DateLabel(calendar, new(2021, 5, 30));
            var saturday = DateLabel(calendar, new(2021, 5, 29));
            var sundayHeading = Visuals<TextBlock>(calendar).Single(label => AutomationProperties.GetName(label) == "일요일");
            var saturdayHeading = Visuals<TextBlock>(calendar).Single(label => AutomationProperties.GetName(label) == "토요일");
            var outside = DateLabel(calendar, new(2021, 6, 1));
            foreach (var theme in Enum.GetValues<WidgetTheme>())
            {
                var accent = theme == WidgetTheme.Paper ? "plum" : "sky";
                controller.ThemeResources.Apply(theme, accent, WidgetThemeChecks.FixtureFont);
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Check(last.FontFamily.Source.StartsWith(WidgetThemeChecks.FixtureFont + ",", StringComparison.OrdinalIgnoreCase) &&
                    controller.ThemeResources.EffectiveAccent == accent && previous.IsKeyboardFocused &&
                    ((SolidColorBrush)((Border)last.Parent).Background).Color == ((SolidColorBrush)calendar.FindResource("HabitMint")).Color &&
                    ((SolidColorBrush)sunday.Foreground).Color == ((SolidColorBrush)sundayHeading.Foreground).Color &&
                    ((SolidColorBrush)saturday.Foreground).Color == ((SolidColorBrush)saturdayHeading.Foreground).Color &&
                    ((SolidColorBrush)sunday.Foreground).Color != ((SolidColorBrush)saturday.Foreground).Color,
                    $"{theme} must adapt today's accent, weekend colors and Korean font without taking keyboard focus.");
                CheckCompactDates(calendar);
            }
            var highContrast = new WidgetSystemColors(Colors.Black, Colors.White, Colors.DarkGray, Colors.Yellow, Colors.Black);
            controller.ThemeResources.UpdateSystemColors(highContrast);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Check(((SolidColorBrush)((Border)last.Parent).Background).Color == highContrast.Highlight &&
                ((SolidColorBrush)last.Foreground).Color == highContrast.HighlightText && outside.FontStyle == FontStyles.Italic &&
                ((SolidColorBrush)outside.Foreground).Color == highContrast.WindowText && previous.IsKeyboardFocused,
                "The high-contrast palette must keep today legible and distinguish adjacent dates without depending on color.");
            controller.ThemeResources.UpdateSystemColors(null);

            clock.Now = new(2021, 5, 31, 15, 0, 0, TimeSpan.Zero);
            KeyCalendar(previous, Key.PageDown);
            Check(MonthHeading(calendar) == "2021년 6월" && !today.IsEnabled,
                "Navigation before the midnight repaint must advance the month actually shown by the control.");
            KeyCalendar(previous, Key.PageDown);
            clock.Now = new(2021, 6, 30, 15, 0, 0, TimeSpan.Zero);
            calendar.OnPowerModeChanged(null, new(PowerModes.Resume));
            await WaitFor(() => !today.IsEnabled, "When a browsed future month becomes current, Today must be disabled.");
            clock.Now = new(2021, 7, 31, 15, 0, 0, TimeSpan.Zero);
            calendar.OnPowerModeChanged(null, new(PowerModes.Resume));
            await WaitFor(() => MonthHeading(calendar) == "2021년 8월", "The formerly browsed month must follow today across the following midnight.");

            window.WindowState = WindowState.Minimized;
            var reads = clock.Reads;
            clock.Now = new(2021, 8, 31, 15, 0, 0, TimeSpan.Zero);
            calendar.OnPowerModeChanged(null, new(PowerModes.Resume));
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Check(clock.Reads == reads, "A minimized calendar must stop reading the clock.");
            window.WindowState = WindowState.Normal;
            await WaitFor(() => MonthHeading(calendar) == "2021년 9월", "Returning from minimized must refresh the date.");
            window.SetWidgetCollapsed(true);
            reads = clock.Reads;
            clock.Now = new(2021, 9, 30, 15, 0, 0, TimeSpan.Zero);
            calendar.OnPowerModeChanged(null, new(PowerModes.Resume));
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Check(clock.Reads == reads, "A folded calendar must stop reading the clock.");
            window.SetWidgetCollapsed(false);
            Check(MonthHeading(calendar) == "2021년 10월", "Unfolding must refresh to KST today.");
            window.Hide();
            reads = clock.Reads;
            clock.Now = new(2026, 12, 31, 15, 0, 0, TimeSpan.Zero);
            calendar.OnPowerModeChanged(null, new(PowerModes.Resume));
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Check(clock.Reads == reads, "A hidden calendar must stop reading the clock.");
            window.Show();
            Check(MonthHeading(calendar) == "2027년 1월", "Showing the calendar after a year boundary must refresh immediately.");
            Console.WriteLine("PASS WPF calendar KST midnight, synthetic resume, leap/six-week dates, keyboard focus, four themes and high contrast.");
        }
        finally { window.Close(); }
    }

    private static Border[] Cells(NativeCalendar calendar) => Visuals<Grid>(calendar)
        .Single(grid => AutomationProperties.GetAutomationId(grid) == "CalendarDays").Children.OfType<Border>().ToArray();

    private static void CheckCompactDates(NativeCalendar calendar)
    {
        var clipped = Cells(calendar).Where(cell => cell.IsVisible).Select(cell => (TextBlock)cell.Child)
            .Where(label => LayoutInformation.GetLayoutClip(label) != null).ToArray();
        var first = clipped.FirstOrDefault();
        Check(calendar.ScrollableHeight < 2 && clipped.Length == 0,
            $"The narrow 125% window must fit unclipped dates. Calendar {calendar.RenderSize}, scroll {calendar.ScrollableHeight}. " +
            $"First clipped date {first?.Text}: {first?.RenderSize} in {first?.DesiredSize}, clip {LayoutInformation.GetLayoutClip((FrameworkElement?)first ?? calendar)}.");
    }

    private static TextBlock DateLabel(NativeCalendar calendar, DateOnly day) => Cells(calendar).Select(cell => (TextBlock)cell.Child)
        .Single(label => AutomationProperties.GetName(label).StartsWith(day.ToString("yyyy년 M월 d일 dddd", CalendarKorean), StringComparison.Ordinal));

    private static string MonthHeading(NativeCalendar calendar) => Visuals<TextBlock>(calendar)
        .Single(label => AutomationProperties.GetHeadingLevel(label) == AutomationHeadingLevel.Level2).Text;

    private static void ClickCalendar(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, button));

    // The calendar ignores modified navigation keys. Keep the regular gesture
    // local to the fixture even while someone is typing in another window.
    private static void KeyCalendar(FrameworkElement source, Key key) =>
        Check(GeuttunDeckInspectorChecks.SendKey(source, key), $"Calendar did not handle {key}.");

    [DllImport("user32.dll", EntryPoint = "SetFocus")]
    private static extern nint SetCalendarFocus(nint handle);

    private sealed class CalendarClock : TimeProvider
    {
        internal DateTimeOffset Now { get; set; }
        internal int Reads { get; private set; }
        public override DateTimeOffset GetUtcNow() { Reads++; return Now; }
    }
}
