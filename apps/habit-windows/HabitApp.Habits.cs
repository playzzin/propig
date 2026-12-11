using System.Net.Http;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace ProPig.Habits;

internal sealed partial class HabitApp
{
    private IReadOnlyList<Habit> HabitsOn(DateOnly day) =>
        records.GetValueOrDefault(day) ?? Array.Empty<Habit>();

    private bool RecordsChanged(IReadOnlyDictionary<DateOnly, IReadOnlyList<Habit>> previous) =>
        !ReferenceEquals(previous, records) &&
        (previous.Count != records.Count || records.Any(entry =>
            !previous.TryGetValue(entry.Key, out var before) || !before.SequenceEqual(entry.Value)));

    private IEnumerable<DateOnly> WeekDays() =>
        Enumerable.Range(0, 7).Select(offset => WeekEnd.AddDays(-offset));

    private IEnumerable<DateOnly> RecordDates(DateOnly today)
    {
        yield return today;
        if (widget == null) yield break;
        yield return SelectedWidgetDate;
        if (choices.WeeklyHabits)
            foreach (var day in WeekDays()) yield return day;
    }

    private async Task ChangeWidgetView()
    {
        widgetLayout?.Motion.Dismiss();
        if (RecordDates(FirebaseHabits.Today).Any(day => !records.ContainsKey(day)))
            await Run(Read, "선택한 날짜의 기록을 불러오지 못했습니다.");
        else Paint();
    }

    private void OpenGuestHabitTracker(bool activate = true, bool restore = false)
    {
        if (widget != null)
        {
            if (!activate) return;
            if (!widget.IsVisible) widget.Show();
            if (widget.WindowState == WindowState.Minimized) widget.WindowState = WindowState.Normal;
            widget.Activate();
            return;
        }

        const double minWidth = 260;
        const double minHeight = 250;
        var placement = savedLayout.Placement(WidgetEntry.HabitTracker.Id);
        var initialSize = new Size(320, 478);
        var window = new ProPigWindow("그뚠뎃 습관 트래커 위젯", initialSize.Width, initialSize.Height, WidgetEntry.HabitTracker.Label);
        window.MinWidth = minWidth;
        window.MinHeight = minHeight;
        window.ShowActivated = activate;
        window.AddWidgetAction("앱 열기", ShowDashboard);
        window.AddWidgetAction("새로고침", () => _ = Run(Read, "기록을 불러오지 못했습니다."));
        widgetLayout = CreateWidgetLayout(window);
        window.Content = widgetLayout.Root;
        RestoreWidgetPosition(window, WidgetEntry.HabitTracker, placement);
        window.Closed += (_, _) =>
        {
            widgetLayout?.Motion.Dismiss();
            widgetLayout?.Undo.Dismiss();
            widget = null;
            widgetLayout = null;
            widgetDate = null;
            widgetWeekEnd = null;
            manager.Refresh();
        };
        widget = window;
        ShowWidget(window, WidgetEntry.HabitTracker, restore);
        Paint();
        _ = ChangeWidgetView();
    }

    private HashSet<string> Chosen(string? uid) => uid != null && choices.Habits.TryGetValue(uid, out var saved)
        ? saved.Where(id => Habits.Any(habit => habit.Id == id)).ToHashSet(StringComparer.Ordinal)
        : Habits.Take(5).Select(item => item.Id).ToHashSet(StringComparer.Ordinal);

    private void PaintGuestHabitTracker()
    {
        if (widgetLayout is not { } layout || firebase.Uid != null) return;
        var scroller = layout.List;
        layout.Checks.Clear();
        var oldOffset = scroller.VerticalOffset;
        var stack = new StackPanel { Margin = new Thickness(14, 8, 0, 1) };
        scroller.Content = stack;
        var day = SelectedWidgetDate;
        var rows = SelectedRows(day, Chosen(null));
        var available = loaded && records.ContainsKey(day);
        var completed = available ? rows.Count(row => row.Checked) : (int?)null;
        var summary = DailySummary(day, completed, rows.Count);
        var placement = savedLayout.Placement(WidgetEntry.HabitTracker.Id);
        if (!choices.WeeklyHabits && (completed > 0 || !placement.IsVisible("habit-completed")))
        {
            var hide = Option("완료 숨기기", !placement.IsVisible("habit-completed"));
            hide.Margin = new Thickness(2, 4, 0, 0);
            hide.Click += (_, _) =>
            {
                changedParts[(WidgetEntry.HabitTracker.Id, "habit-completed")] = hide.IsChecked != true;
                FlushPlacement();
                PaintGuestHabitTracker();
            };
            summary.Children.Add(hide);
        }
        layout.Summary.Content = summary;
        layout.Motion.UpdateProgress(day, completed, rows.Count);

        if (Habits.Count < 5)
        {
            var input = new TextBox { MaxLength = 80, MinWidth = 110, Margin = new Thickness(0, 4, 4, 4) };
            AutomationProperties.SetName(input, "이 PC에 추가할 습관 이름");
            var add = Button("습관 추가", async () =>
            {
                if (firebase.Uid != null || string.IsNullOrWhiteSpace(input.Text)) return;
                await Run(async () => { new HabitLedger(firebase.DataDirectory, null).AddGuest(input.Text); await Read(); }, "습관을 저장하지 못했습니다.");
            });
            stack.Children.Add(new WrapPanel { Children = { input, add } });
        }

        if (choices.WeeklyHabits && rows.Count > 0)
            stack.Children.Add(WeeklyRecords(null, rows));
        else
        {
            var onlyRemaining = available && !placement.IsVisible("habit-completed");
            if (onlyRemaining && rows.Count > 0 && completed == rows.Count)
                stack.Children.Add(HabitLabel("표시 중인 습관을 모두 완료했습니다.", 13, "HabitMint"));
            foreach (var row in onlyRemaining ? rows.Where(row => !row.Checked) : rows)
                stack.Children.Add(WidgetHabitRow(row, RecordCheck(null, day, row, "HabitOption", true)));
        }
        scroller.ScrollToVerticalOffset(oldOffset);
    }

    private IReadOnlyList<Habit> SelectedRows(DateOnly day, HashSet<string> selected) =>
        HabitsOn(day).Where(habit => selected.Contains(habit.Id)).Take(5).ToArray();

    private CheckBox RecordCheck(string? uid, DateOnly day, Habit habit, string style, bool fromWidget)
    {
        var check = new CheckBox
        {
            IsChecked = habit.Checked,
            IsEnabled = loaded && !busy && day <= FirebaseHabits.Today && records.ContainsKey(day),
            Style = (Style)Application.Current.FindResource(style),
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = $"{day:M월 d일} · {habit.Name}"
        };
        AutomationProperties.SetName(check, $"{day:M월 d일} {habit.Name} · {habit.Category}");
        if (fromWidget && widgetLayout is { } layout) layout.Checks[(day, habit.Id)] = check;
        check.Click += async (_, _) =>
        {
            if (busy) { check.IsChecked = habit.Checked; return; }
            if (day != FirebaseHabits.Today && (!fromWidget || (!choices.WeeklyHabits && widgetDate == null)))
            {
                await Run(Read, "오늘 기록을 불러오지 못했습니다.");
                return;
            }
            await SaveRecord(uid, day, habit, check.IsChecked == true, fromWidget);
        };
        return check;
    }

    private async Task SaveRecord(string? uid, DateOnly day, Habit habit, bool desired, bool fromWidget)
    {
        var currentWidget = fromWidget ? widgetLayout : null;
        var selected = Chosen(uid);
        var widgetRows = SelectedRows(day, selected);
        var mayCelebrate = currentWidget != null && day == FirebaseHabits.Today && desired && !habit.Checked;
        if (fromWidget && choices.WeeklyHabits)
        {
            if (day != SelectedWidgetDate)
                widgetLayout?.Motion.UpdateProgress(day, widgetRows.Count(row => row.Checked), widgetRows.Count);
            widgetDate = day == FirebaseHabits.Today ? null : day;
        }
        if (!desired) widgetLayout?.Motion.Dismiss();

        var saved = false;
        await Run(() =>
        {
            if (uid != firebase.Uid) return Task.CompletedTask;
            var ledger = new HabitLedger(firebase.DataDirectory, uid, () => firebase.ResetGeneration(uid));
            var book = ledger.Set(day, habit, desired);
            PaintLocalHabits(uid, book, RecordDates(FirebaseHabits.Today).Distinct().ToArray());
            saved = true;
            return Task.CompletedTask;
        }, "이 PC에 습관 기록을 저장하지 못했습니다.");
        if (saved && uid != null) NotifyHabitWrite();

        var currentRows = SelectedRows(day, selected);
        if (saved && currentWidget != null && ReferenceEquals(currentWidget, widgetLayout) && uid == firebase.Uid)
        {
            currentWidget.Undo.Dismiss();
            if (desired && !habit.Checked && day == SelectedWidgetDate)
                currentWidget.Undo.Offer(habit.Name, async () =>
                {
                    if (busy || !ReferenceEquals(currentWidget, widgetLayout) || uid != firebase.Uid || day != SelectedWidgetDate) return;
                    var latest = SelectedRows(day, Chosen(uid)).FirstOrDefault(row => row.Id == habit.Id && row.Checked);
                    if (latest == null) return;
                    await SaveRecord(uid, day, latest, false, true);
                    await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Loaded);
                    if (!ReferenceEquals(currentWidget, widgetLayout) || uid != firebase.Uid || day != SelectedWidgetDate ||
                        !currentWidget.Checks.TryGetValue((day, habit.Id), out var restored) || restored.IsChecked != false) return;
                    restored.BringIntoView();
                    restored.Focus();
                });
        }
        if (saved && mayCelebrate && ReferenceEquals(currentWidget, widgetLayout) &&
            uid == firebase.Uid && day == FirebaseHabits.Today && day == SelectedWidgetDate &&
            currentRows.Count > 0 && currentRows.All(row => row.Checked))
            currentWidget?.Motion.Celebrate();
    }

    private Grid WeeklyRecords(string? uid, IReadOnlyList<Habit> rows)
    {
        var calendar = new Grid { Margin = new Thickness(0, 0, 4, 8) };
        calendar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2.2, GridUnitType.Star) });
        foreach (var _ in WeekDays()) calendar.ColumnDefinitions.Add(new ColumnDefinition());
        for (var index = 0; index <= rows.Count; index++)
            calendar.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        void Cell(FrameworkElement element, int row, int column)
        {
            Grid.SetRow(element, row);
            Grid.SetColumn(element, column);
            calendar.Children.Add(element);
        }

        var columnHeading = HabitLabel("습관", 11, "HabitMuted");
        columnHeading.VerticalAlignment = VerticalAlignment.Center;
        Cell(columnHeading, 0, 0);
        for (var row = 0; row < rows.Count; row++)
        {
            var habit = rows[row];
            var name = new TextBlock
            {
                Text = habit.Name, ToolTip = habit.Name, FontSize = 12, FontWeight = FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 5, 0)
            };
            Cell(name, row + 1, 0);
        }

        var column = 1;
        foreach (var day in WeekDays())
        {
            var dateButton = new Button
            {
                Content = day.ToString("ddd\nd", Korean),
                Style = (Style)Application.Current.FindResource(day == SelectedWidgetDate ? "HabitWeekDayActive" : "HabitWeekDay"),
                IsEnabled = !busy
            };
            AutomationProperties.SetName(dateButton, day.ToString("M월 d일 dddd", Korean));
            dateButton.Click += async (_, _) =>
            {
                if (day != SelectedWidgetDate) widgetLayout?.Undo.Dismiss();
                widgetDate = day == FirebaseHabits.Today ? null : day;
                await ChangeWidgetView();
            };
            Cell(dateButton, 0, column);
            var entries = HabitsOn(day).ToDictionary(habit => habit.Id);
            for (var row = 0; row < rows.Count; row++)
            {
                var habit = entries.GetValueOrDefault(rows[row].Id) ?? rows[row] with { Checked = false };
                var check = RecordCheck(uid, day, habit, "HabitWeeklyCheck", fromWidget: true);
                if (day == SelectedWidgetDate) check.SetResourceReference(Control.BorderBrushProperty, "HabitLine");
                Cell(check, row + 1, column);
            }
            column++;
        }
        return calendar;
    }

    private static WidgetLayout CreateWidgetLayout(ProPigWindow window)
    {
        var summary = new ContentControl { Focusable = false, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        var list = NewScrollViewer();
        AutomationProperties.SetName(list, "습관 목록");

        var motion = new HabitWidgetMotion();
        var progress = new Border { Child = motion.Progress };
        var summaryBar = new Border
        {
            Padding = new Thickness(9, 6, 9, 7),
            Child = new StackPanel { Children = { summary, progress, motion.Message } }
        };
        var grid = new Grid
        {
            RowDefinitions =
            {
                new RowDefinition { Height = GridLength.Auto },
                new RowDefinition()
            },
            Children = { summaryBar, list, motion.Particles }
        };
        Grid.SetRow(list, 1);
        Grid.SetRowSpan(motion.Particles, 2);
        var viewport = new ScrollViewer { Content = grid, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
        double scale = 1;
        void FitViewport()
        {
            var shortWindow = viewport.ActualHeight / scale < 335;
            var dense = shortWindow || viewport.ActualWidth / scale < 300;
            summaryBar.Padding = dense ? new Thickness(6, 3, 6, 4) : new Thickness(9, 6, 9, 7);
            viewport.VerticalScrollBarVisibility = shortWindow ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
            list.VerticalScrollBarVisibility = shortWindow ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
            grid.RowDefinitions[1].Height = shortWindow ? GridLength.Auto : new GridLength(1, GridUnitType.Star);
        }
        viewport.SizeChanged += (_, _) => FitViewport();
        list.PreviewMouseWheel += (_, e) =>
        {
            if (viewport.VerticalScrollBarVisibility != ScrollBarVisibility.Auto) return;
            e.Handled = true;
            viewport.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = UIElement.MouseWheelEvent });
        };
        window.ApplyNativePresentation = current =>
        {
            scale = WidgetPresentation.ValidScale(current.ScalePercent) / 100d;
            grid.LayoutTransform = scale == 1 ? Transform.Identity : new ScaleTransform(scale, scale);
            progress.Visibility = current.IsVisible("progress") ? Visibility.Visible : Visibility.Collapsed;
            FitViewport();
        };
        var undo = new CompletionUndoBar { Margin = new Thickness(6,2,6,4) };
        DockPanel.SetDock(undo, Dock.Bottom);
        return new WidgetLayout(new DockPanel { Children = { undo, viewport } }, summary, list, motion, undo);
    }

    private static ScrollViewer NewScrollViewer() => new()
    {
        Style = (Style)Application.Current.FindResource("HabitScrollViewer")
    };

    private StackPanel DailySummary(DateOnly day, int? completed, int total) => new()
    {
        Children =
        {
            DailyHeading(day, completed, total),
            HabitLabel(busy ? "연결·저장 중" : status, 12, "HabitMuted")
        }
    };

    internal static DockPanel DailyHeading(DateOnly day, int? completed, int total)
    {
        var heading = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
        if (completed is int count)
        {
            var label = HabitLabel($"{count}/{total} 완료", 12, "HabitMint");
            label.FontWeight = FontWeights.SemiBold;
            var badge = new Border
            {
                CornerRadius = new CornerRadius(7), Padding = new Thickness(8, 4, 8, 5),
                Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
                Child = label
            };
            badge.SetResourceReference(Border.BackgroundProperty, "HabitWidgetSurface");
            DockPanel.SetDock(badge, Dock.Right);
            heading.Children.Add(badge);
        }
        var period = day == FirebaseHabits.Today ? "오늘" : $"{day:M/d}";
        var remaining = new TextBlock
        {
            Text = completed is int done ? $"{period} 남은 {Math.Max(0,total-done)}개" : $"{period} 습관",
            FontSize = 17, FontWeight = FontWeights.Bold, TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetAutomationId(remaining, "HabitRemaining");
        heading.Children.Add(remaining);
        return heading;
    }

    private static Brush HabitAccent(Habit habit) =>
        new SolidColorBrush(Color.FromRgb((byte)(habit.Color >> 16), (byte)(habit.Color >> 8), (byte)habit.Color));

    private static TextBlock HabitLabel(string text, double size, string foreground)
    {
        var label = Text(text, size);
        label.SetResourceReference(TextBlock.ForegroundProperty, foreground);
        return label;
    }

    internal static Border WidgetHabitRow(Habit habit, CheckBox check)
    {
        var category = HabitLabel(habit.Category, 11, "HabitMuted");
        category.TextTrimming = TextTrimming.CharacterEllipsis;
        var details = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new TextBlock { Text = habit.Name, FontSize = 13, FontWeight = FontWeights.SemiBold,
                    TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = habit.Name },
                category
            }
        };
        check.Content = details;
        check.Padding = new Thickness(7, 3, 6, 3);
        check.HorizontalAlignment = HorizontalAlignment.Stretch;
        AutomationProperties.SetAutomationId(check, "HabitComplete-" + habit.Id);
        var frame = new Border
        {
            BorderBrush = HabitAccent(habit), BorderThickness = new Thickness(2, 0, 0, 0),
            CornerRadius = new CornerRadius(7), Margin = new Thickness(0, 0, 4, 4), Child = check
        };
        frame.SetResourceReference(Border.BackgroundProperty, "HabitWidgetSurface");
        return frame;
    }
}
