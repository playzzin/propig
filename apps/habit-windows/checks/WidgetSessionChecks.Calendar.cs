using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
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
        foreach (var account in new[] { false, true })
        {
            var profile = Directory.CreateTempSubdirectory("propig-calendar-check-");
            File.WriteAllText(Path.Combine(profile.FullName, ".calendar-fixture"), profile.Name);
            try
            {
                foreach (var phase in new[] { "calendar-open", "calendar-restore" })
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
        if (phase != "calendar-open") return;
        new WidgetLayoutStore(directory, null).ReadOrUpdate(layout =>
        {
            var entry = WidgetEntry.ForSurface(DesktopSurface.Calendar);
            entry.SetOpen(layout, account ? null : "other-calendar-account", true);
            var placement = layout.Placement(entry.Id);
            placement.Width = 240;
            placement.Height = 322;
            placement.ScalePercent = 125;
            placement.Window = new(AlwaysOnTop: true, ClickThrough: true);
            placement.HiddenParts = ["adjacent-dates"];
        });
    }

    private static async Task CheckCalendarPhase(Application app, HabitApp controller, string phase, string directory, bool account)
    {
        ProPigWindow? Window() => app.Windows.OfType<ProPigWindow>().SingleOrDefault(window => window.SurfaceName == "달력");
        var restore = phase == "calendar-restore";
        if (!restore)
        {
            Check(Window() == null, "A different owner's open calendar cannot restore in this session.");
            controller.ActivatePanel("main");
            Visuals<TextBox>(app.MainWindow).Single(box => box.IsVisible).Text = "달력";
            app.MainWindow.UpdateLayout();
            ClickCalendar(NamedButton(app.MainWindow, "달력 열기"));
        }
        await WaitFor(() => Window() is { IsVisible: true }, "The calendar must open via the catalog or restore offline.");
        var window = Window()!;
        window.UpdateLayout();
        var calendar = Visuals<NativeCalendar>(window).Single();
        var today = DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(9)).DateTime);
        Check(!Visuals<WebView2>(window).Any() && !Directory.Exists(Path.Combine(directory, "WidgetBrowser")) &&
            AutomationProperties.GetName(calendar) == "달력" && MonthHeading(calendar) == today.ToString("yyyy년 M월", CalendarKorean) &&
            Cells(calendar).Count(cell => cell.IsVisible) == DateTime.DaysInMonth(today.Year, today.Month) && DateLabel(calendar, today).IsVisible,
            "The session must show a native calendar with KST today and the saved date visibility without opening a WebView2 profile.");
        Check(Math.Abs(window.ActualWidth - 240) < 2 && Math.Abs(window.ActualHeight - 322) < 2 && window.Topmost && window.PassesPointerInput &&
            ((FrameworkElement)calendar.Content).LayoutTransform is ScaleTransform { ScaleX: 1.25 } && calendar.ScrollableWidth == 0,
            "The narrow window must honor the persisted scale, size and window options without horizontal scrolling.");
        var layout = new WidgetLayoutStore(directory, null).ReadOrUpdate();
        Check(WidgetEntry.ToRestore(layout, account ? FixtureUid : null).Single().Id == "calendar" &&
            File.Exists(Path.Combine(directory, "session.bin")) == account,
            "The original calendar ID and the current owner's restoration entries must stay intact.");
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
            ClickCalendar(NamedButton(app.MainWindow, "달력 창 찾기"));
            Check(ReferenceEquals(Window(), window), "Repeat catalog activation must find the existing calendar.");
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
                Visuals<TextBlock>(calendar).Single(label => AutomationProperties.GetName(label) == "일요일").Visibility == Visibility.Collapsed &&
                calendar.ScrollableWidth == 0, "Both display options must hide their dates or headers without squeezing the weekday columns.");
            calendar.ApplyPresentation(new());
            window.UpdateLayout();
            Check(Cells(calendar).All(cell => cell.IsVisible), "Re-enabling date parts must show all 42 slots in the same month.");

            Keyboard.Focus(previous);
            foreach (var theme in Enum.GetValues<WidgetTheme>())
            {
                var accent = theme == WidgetTheme.Paper ? "plum" : "sky";
                controller.ThemeResources.Apply(theme, accent, WidgetThemeChecks.FixtureFont);
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Check(last.FontFamily.Source.StartsWith(WidgetThemeChecks.FixtureFont + ",", StringComparison.OrdinalIgnoreCase) &&
                    controller.ThemeResources.EffectiveAccent == accent && previous.IsKeyboardFocused &&
                    ((SolidColorBrush)((Border)last.Parent).Background).Color == ((SolidColorBrush)calendar.FindResource("HabitMint")).Color,
                    $"{theme} must adapt today's accent and Korean font without replacing calendar controls or taking keyboard focus.");
            }
            var highContrast = new WidgetSystemColors(Colors.Black, Colors.White, Colors.DarkGray, Colors.Yellow, Colors.Black);
            controller.ThemeResources.UpdateSystemColors(highContrast);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Check(((SolidColorBrush)((Border)last.Parent).Background).Color == highContrast.Highlight &&
                ((SolidColorBrush)last.Foreground).Color == highContrast.HighlightText && previous.IsKeyboardFocused,
                "The shared high-contrast palette must keep today legible and retain keyboard focus.");
            controller.ThemeResources.UpdateSystemColors(null);

            clock.Now = new(2021, 5, 31, 15, 0, 0, TimeSpan.Zero);
            KeyCalendar(previous, Key.PageDown);
            Check(MonthHeading(calendar) == "2021년 6월" && !today.IsEnabled,
                "Navigation before the midnight repaint must advance the month actually shown by the control.");
            window.SetWidgetCollapsed(true);
            var reads = clock.Reads;
            clock.Now = new(2021, 6, 30, 15, 0, 0, TimeSpan.Zero);
            calendar.OnPowerModeChanged(null, new(PowerModes.Resume));
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Check(clock.Reads == reads, "A folded calendar must stop reading the clock.");
            window.SetWidgetCollapsed(false);
            Check(MonthHeading(calendar) == "2021년 7월", "Unfolding must refresh to KST today.");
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

    private static TextBlock DateLabel(NativeCalendar calendar, DateOnly day) => Cells(calendar).Select(cell => (TextBlock)cell.Child)
        .Single(label => AutomationProperties.GetName(label).StartsWith(day.ToString("yyyy년 M월 d일 dddd", CalendarKorean), StringComparison.Ordinal));

    private static string MonthHeading(NativeCalendar calendar) => Visuals<TextBlock>(calendar)
        .Single(label => AutomationProperties.GetHeadingLevel(label) == AutomationHeadingLevel.Level2).Text;

    private static void ClickCalendar(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, button));

    private static void KeyCalendar(FrameworkElement source, Key key) => source.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,
        PresentationSource.FromVisual(source), 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });

    [DllImport("user32.dll", EntryPoint = "SetFocus")]
    private static extern nint SetCalendarFocus(nint handle);

    private sealed class CalendarClock : TimeProvider
    {
        internal DateTimeOffset Now { get; set; }
        internal int Reads { get; private set; }
        public override DateTimeOffset GetUtcNow() { Reads++; return Now; }
    }
}
