using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace ProPig.Habits;

internal sealed class NativeCalendar : ScrollViewer, IDisposable
{
    private static readonly TimeSpan Korea = TimeSpan.FromHours(9);
    private static readonly CultureInfo Korean = CultureInfo.GetCultureInfo("ko-KR");
    private static readonly string[] Weekdays = ["일", "월", "화", "수", "목", "금", "토"];
    private readonly ProPigWindow owner;
    private readonly TimeProvider time;
    private readonly bool integrated;
    private readonly DispatcherTimer midnight = new(DispatcherPriority.Background);
    private readonly StackPanel panel = new() { Margin = new Thickness(10, 9, 10, 10) };
    private readonly WrapPanel header = new() { Margin = new Thickness(0, 0, 0, 6) };
    private readonly Grid grid = new();
    private readonly TextBlock heading = new() { FontSize = 16, FontWeight = FontWeights.SemiBold,
        VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 3) };
    private readonly Button previous, todayButton, next;
    private readonly TextBlock[] weekdayHeaders = new TextBlock[7];
    private readonly (Border Frame, TextBlock Number)[] cells = new (Border, TextBlock)[42];
    private DateOnly? selectedMonth, renderedDay, renderedMonth;
    private bool weekends = true, adjacent = true, observing, disposed;
    private double scale = 1;

    internal NativeCalendar(ProPigWindow owner, TimeProvider? time = null, bool integrated = false)
    {
        this.owner = owner;
        this.time = time ?? TimeProvider.System;
        this.integrated = integrated;
        if (!integrated) SetResourceReference(StyleProperty, "HabitScrollViewer");
        SetResourceReference(FontFamilyProperty, "GeuttunFontSans");
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        VerticalScrollBarVisibility = integrated ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        AutomationProperties.SetName(this, "달력");
        Content = panel;

        heading.SetResourceReference(TextBlock.ForegroundProperty, "HabitText");
        AutomationProperties.SetHeadingLevel(heading, AutomationHeadingLevel.Level2);
        AutomationProperties.SetLiveSetting(heading, AutomationLiveSetting.Polite);
        previous = Navigation("‹", "이전 달", () => Move(-1));
        todayButton = Navigation("오늘", "오늘", ReturnToToday);
        next = Navigation("›", "다음 달", () => Move(1));
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Children = { previous, todayButton, next } };
        header.Children.Add(heading);
        header.Children.Add(buttons);
        panel.Children.Add(header);
        AutomationProperties.SetAutomationId(grid, "CalendarDays");
        panel.Children.Add(grid);

        for (var column = 0; column < Weekdays.Length; column++)
        {
            grid.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
            var day = weekdayHeaders[column] = CalendarLabel(Weekdays[column]);
            day.FontWeight = FontWeights.SemiBold;
            day.SetResourceReference(TextBlock.ForegroundProperty, DayBrush(column, "HabitMuted"));
            AutomationProperties.SetName(day, Weekdays[column] + "요일");
            Grid.SetColumn(day, column);
            grid.Children.Add(day);
        }
        grid.RowDefinitions.Add(new() { MinHeight = 23, Height = GridLength.Auto });
        for (var week = 0; week < 6; week++) grid.RowDefinitions.Add(new() { MinHeight = 28, Height = GridLength.Auto });
        for (var slot = 0; slot < cells.Length; slot++)
        {
            var label = CalendarLabel("");
            var frame = new Border { Child = label, CornerRadius = new CornerRadius(6), Margin = new Thickness(1, 0, 1, 0) };
            Grid.SetColumn(frame, slot % 7);
            Grid.SetRow(frame, 1 + slot / 7);
            grid.Children.Add(frame);
            cells[slot] = (frame, label);
        }

        midnight.Tick += (_, _) => RefreshDay();
        Loaded += ActivityChanged;
        Unloaded += ActivityChanged;
        IsVisibleChanged += (_, _) => UpdateActivity();
        owner.StateChanged += ActivityChanged;
        owner.WidgetCollapseChanged += UpdateActivity;
        PreviewKeyDown += Navigate;
        SizeChanged += (_, _) => FitRows();
        header.SizeChanged += (_, _) => FitRows();
    }

    internal void ApplyPresentation(DesktopWidgetPlacement placement)
    {
        scale = integrated ? 1 : WidgetPresentation.ValidScale(placement.ScalePercent) / 100d;
        panel.LayoutTransform = new ScaleTransform(scale, scale);
        FitRows();
        weekends = placement.IsVisible("weekends");
        adjacent = placement.IsVisible("adjacent-dates");
        foreach (var column in new[] { 0, 6 })
        {
            grid.ColumnDefinitions[column].Width = weekends ? new(1, GridUnitType.Star) : new(0);
            weekdayHeaders[column].Visibility = weekends ? Visibility.Visible : Visibility.Collapsed;
        }
        if (renderedDay is { } today && renderedMonth is { } month) RenderDays(today, month);
    }

    private void FitRows()
    {
        if (integrated) return;
        var available = ActualHeight / scale - panel.Margin.Top - panel.Margin.Bottom -
            header.ActualHeight - header.Margin.Bottom - 1;
        var weekdayHeight = available < 191 ? 19 : 23;
        grid.RowDefinitions[0].MinHeight = weekdayHeight;
        var dayHeight = Math.Floor(Math.Clamp((available - weekdayHeight) / 6, 18, 28));
        for (var row = 1; row < grid.RowDefinitions.Count; row++)
            grid.RowDefinitions[row].MinHeight = dayHeight;
    }

    private void ActivityChanged(object? sender, EventArgs e) => UpdateActivity();

    private void UpdateActivity()
    {
        var visible = !disposed && IsLoaded && IsVisible && !owner.IsWidgetCollapsed && owner.WindowState != WindowState.Minimized;
        if (visible == observing) return;
        observing = visible;
        if (observing)
        {
            SystemEvents.PowerModeChanged += OnPowerModeChanged;
            SystemEvents.TimeChanged += OnClockChanged;
            RefreshDay();
        }
        else
        {
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            SystemEvents.TimeChanged -= OnClockChanged;
            midnight.Stop();
        }
    }

    internal void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume) OnClockChanged(sender, e);
    }

    private void OnClockChanged(object? sender, EventArgs e) =>
        Dispatcher.InvokeAsync(() => RefreshDay(), DispatcherPriority.Background);

    private void RefreshDay(DateTimeOffset? seoulNow = null)
    {
        if (!observing) return;
        midnight.Stop();
        var now = seoulNow ?? time.GetUtcNow().ToOffset(Korea);
        var today = DateOnly.FromDateTime(now.DateTime);
        ShowMonth(today);
        if (today == DateOnly.MaxValue) return;
        var nextDay = new DateTimeOffset(today.AddDays(1).ToDateTime(TimeOnly.MinValue), Korea);
        midnight.Interval = TimeSpan.FromMilliseconds(Math.Max(1, (nextDay - now).TotalMilliseconds));
        midnight.Start();
    }

    private static DateOnly FirstOfMonth(DateOnly date) => new(date.Year, date.Month, 1);

    private void Move(int months)
    {
        if (!observing) return;
        var now = time.GetUtcNow().ToOffset(Korea);
        var current = FirstOfMonth(DateOnly.FromDateTime(now.DateTime));
        // An input event can arrive after KST midnight and before the dispatcher refreshes the view.
        var shown = renderedMonth ?? current;
        if ((months < 0 && shown == DateOnly.MinValue) || (months > 0 && shown == FirstOfMonth(DateOnly.MaxValue))) return;
        var target = shown.AddMonths(months);
        selectedMonth = target == current ? null : target;
        RefreshDay(now);
    }

    private void ReturnToToday()
    {
        selectedMonth = null;
        RefreshDay();
    }

    private void Navigate(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.None) return;
        switch (e.Key)
        {
            case Key.PageUp: Move(-1); break;
            case Key.PageDown: Move(1); break;
            case Key.Home: ReturnToToday(); break;
            default: return;
        }
        e.Handled = true;
    }

    private void ShowMonth(DateOnly today)
    {
        var currentMonth = FirstOfMonth(today);
        if (selectedMonth == currentMonth) selectedMonth = null;
        var month = selectedMonth ?? currentMonth;
        if (renderedDay == today && renderedMonth == month) return;
        if (renderedMonth != month)
        {
            heading.Text = month.ToString("yyyy년 M월", Korean);
            if (renderedMonth.HasValue && AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged))
                UIElementAutomationPeer.CreatePeerForElement(heading)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }
        renderedDay = today;
        renderedMonth = month;
        previous.IsEnabled = month != DateOnly.MinValue;
        next.IsEnabled = month != FirstOfMonth(DateOnly.MaxValue);
        if (month == currentMonth && todayButton.IsKeyboardFocused)
            (previous.IsEnabled ? previous : next).Focus();
        todayButton.IsEnabled = month != currentMonth;
        RenderDays(today, month);
    }

    private void RenderDays(DateOnly today, DateOnly month)
    {
        var first = month.DayNumber - (int)month.DayOfWeek;
        for (var slot = 0; slot < cells.Length; slot++)
        {
            var (frame, label) = cells[slot];
            var dayNumber = first + slot;
            if (dayNumber < 0 || dayNumber > DateOnly.MaxValue.DayNumber)
            {
                frame.Visibility = Visibility.Collapsed;
                continue;
            }
            var day = DateOnly.FromDayNumber(dayNumber);
            var outside = day.Month != month.Month;
            var isToday = day == today;
            var weekend = day.DayOfWeek is DayOfWeek.Sunday or DayOfWeek.Saturday;
            frame.Visibility = (outside && !adjacent) || (weekend && !weekends) ? Visibility.Collapsed : Visibility.Visible;
            label.Text = day.Day.ToString(Korean);
            AutomationProperties.SetName(label, day.ToString("yyyy년 M월 d일 dddd", Korean) + (isToday ? ", 오늘" : ""));
            label.FontWeight = isToday ? FontWeights.Bold : FontWeights.Normal;
            label.FontStyle = outside ? FontStyles.Italic : FontStyles.Normal;
            label.SetResourceReference(TextBlock.ForegroundProperty, isToday ? "HabitInk" : outside ? "HabitMuted" : DayBrush(slot % 7, "HabitText"));
            if (isToday) frame.SetResourceReference(Border.BackgroundProperty, "HabitMint");
            else frame.ClearValue(Border.BackgroundProperty);
        }
    }

    private static string DayBrush(int column, string weekday) => column switch
    {
        0 => "GeuttunBrushWarning",
        6 => "GeuttunBrushInfo",
        _ => weekday
    };

    private static TextBlock CalendarLabel(string text) => new()
    {
        Text = text, FontSize = 13, HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center
    };

    private static Button Navigation(string glyph, string name, Action action)
    {
        var button = new Button { Content = glyph, MinHeight = 28, MinWidth = 28, Padding = new Thickness(7, 2, 7, 2),
            Margin = new Thickness(0, 0, 4, 3), ToolTip = name };
        button.SetResourceReference(StyleProperty, "HabitButton");
        AutomationProperties.SetName(button, name);
        button.Click += (_, _) => action();
        return button;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        UpdateActivity();
        owner.StateChanged -= ActivityChanged;
        owner.WidgetCollapseChanged -= UpdateActivity;
    }
}
