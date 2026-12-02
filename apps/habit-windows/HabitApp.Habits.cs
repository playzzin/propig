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

    private void OpenHabitWidget(bool activate = true, bool restore = false)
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
        var placement = savedLayout.Placement("habit");
        var initialSize = WidgetPresentation.DefaultSize(WidgetEntry.Habit);
        var window = new ProPigWindow("그뚠뎃 오늘 습관 위젯", initialSize.Width, initialSize.Height, "오늘 습관");
        window.MinWidth = minWidth;
        window.MinHeight = minHeight;
        window.ShowActivated = activate;
        window.AddWidgetAction("앱 열기", ShowDashboard);
        window.AddWidgetAction("새로고침", () => _ = Run(Read, "기록을 불러오지 못했습니다."));
        widgetLayout = CreateWidgetLayout(window);
        window.Content = widgetLayout.Root;
        RestoreWidgetPosition(window, WidgetEntry.Habit, placement);
        window.Closed += (_, _) =>
        {
            widgetLayout?.Motion.Dismiss();
            widget = null;
            widgetLayout = null;
            widgetDate = null;
            widgetWeekEnd = null;
            manager.Refresh();
        };
        widget = window;
        ShowWidget(window, WidgetEntry.Habit, restore);
        Paint();
        _ = ChangeWidgetView();
    }

    private HashSet<string> Chosen(string? uid) => uid != null && choices.Habits.TryGetValue(uid, out var saved)
        ? saved.Where(id => Habits.Any(habit => habit.Id == id)).ToHashSet(StringComparer.Ordinal)
        : Habits.Take(5).Select(item => item.Id).ToHashSet(StringComparer.Ordinal);

    private void PaintWindow(bool compact)
    {
        var layout = compact ? widgetLayout : null;
        var scroller = layout?.List ?? mainList;
        var oldOffset = scroller.VerticalOffset;
        var stack = new StackPanel { Margin = compact ? new Thickness(14, 8, 0, 1) : new Thickness(22, 22, 6, 22) };
        scroller.Content = stack;
        var uid = firebase.Uid;
        var selected = Chosen(uid);
        var day = compact ? SelectedWidgetDate : date;
        var rows = compact ? SelectedRows(day, selected) : Habits;
        var available = loaded && records.ContainsKey(day);
        var completed = available ? rows.Count(row => row.Checked) : (int?)null;
        var summary = DailySummary(compact, day, completed, rows.Count);
        if (layout != null)
        {
            var appearance = savedLayout.Placement("habit");
            if (uid != null && appearance.IsVisible("navigation")) summary.Children.Add(WidgetNavigation());
            if (!choices.WeeklyHabits && (completed > 0 || !appearance.IsVisible("habit-completed")))
            {
                var hide = Option("완료 숨기기", !appearance.IsVisible("habit-completed"));
                hide.Margin = new Thickness(2, 4, 0, 0);
                hide.Click += (_, _) =>
                {
                    changedParts[("habit", "habit-completed")] = hide.IsChecked != true;
                    FlushPlacement();
                    PaintWindow(compact: true);
                };
                summary.Children.Add(hide);
            }
            layout.Summary.Content = summary;
            layout.Motion.UpdateProgress(day, completed, rows.Count);
        }
        else stack.Children.Add(summary);

        if (!compact)
        {
            var actions = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
            if (uid != null)
            {
                actions.Children.Add(Button("PC 위젯으로 돌아가기", () => { ShowManager(); return Task.CompletedTask; }, primary: true));
                actions.Children.Add(Button("새로고침", async () => await Run(Read, "기록을 불러오지 못했습니다.")));
            }
            actions.Children.Add(CreateWidgetsMenu());
            stack.Children.Add(actions);
            if (shortcutNotice != null) stack.Children.Add(ShortcutNotice());
        }

        if (uid == null && compact && Habits.Count < 5)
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

        if (available && rows.Count == 0 && uid != null) stack.Children.Add(HabitLabel(compact
            ? "앱에서 위젯에 표시할 체크형 습관을 선택하세요."
            : "웹에서 체크형 습관을 추가하면 여기에 표시됩니다.", 13, "HabitMuted"));
        if (!compact && available && rows.Count > 0) stack.Children.Add(Text("위젯에는 다섯 개까지 표시할 수 있습니다.", 12, Muted));

        if (compact && choices.WeeklyHabits && rows.Count > 0)
        {
            stack.Children.Add(WeeklyRecords(uid, rows));
            scroller.ScrollToVerticalOffset(oldOffset);
            return;
        }

        var onlyRemaining = compact && available && !savedLayout.Placement("habit").IsVisible("habit-completed");
        if (onlyRemaining && rows.Count > 0 && completed == rows.Count)
            stack.Children.Add(HabitLabel("표시 중인 습관을 모두 완료했습니다.", 13, "HabitMint"));
        foreach (var row in onlyRemaining ? rows.Where(row => !row.Checked) : rows)
        {
            var check = RecordCheck(uid, day, row, compact ? "HabitWidgetCheck" : "HabitRecord", compact);
            stack.Children.Add(compact ? WidgetHabitRow(row, check) : HabitCard(row, check));
            if (compact || uid == null) continue;

            var pick = Option("위젯에 표시", selected.Contains(row.Id));
            pick.Margin = new Thickness(8, -2, 0, 8);
            AutomationProperties.SetName(pick, row.Name + " · 위젯에 표시");
            pick.IsEnabled = !busy;
            pick.Click += (_, _) =>
            {
                if (pick.IsChecked == true && selected.Count >= 5) { pick.IsChecked = false; return; }
                if (pick.IsChecked == true) selected.Add(row.Id);
                else selected.Remove(row.Id);
                if (!TrySaveHabitChoices(state => state.Habits[uid] = selected.ToArray())) return;
                if (widget != null) PaintWindow(compact: true);
            };
            stack.Children.Add(pick);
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
            var ledger = new HabitLedger(firebase.DataDirectory, uid);
            var book = ledger.Set(day, habit, desired);
            PaintLocalHabits(uid, book, RecordDates(FirebaseHabits.Today).Distinct().ToArray());
            saved = true;
            return Task.CompletedTask;
        }, "이 PC에 습관 기록을 저장하지 못했습니다.");
        if (saved && uid != null) NotifyHabitWrite();

        var currentRows = SelectedRows(day, selected);
        if (saved && mayCelebrate && ReferenceEquals(currentWidget, widgetLayout) &&
            uid == firebase.Uid && day == FirebaseHabits.Today && day == SelectedWidgetDate &&
            currentRows.Count > 0 && currentRows.All(row => row.Checked))
            currentWidget?.Motion.Celebrate();
    }

    private StackPanel WidgetNavigation()
    {
        var weekly = choices.WeeklyHabits;
        var anchor = weekly ? WeekEnd : SelectedWidgetDate;
        var today = FirebaseHabits.Today;
        async Task SetMode(bool weekMode)
        {
            if (weekMode == choices.WeeklyHabits) return;
            if (weekMode && (SelectedWidgetDate > WeekEnd || SelectedWidgetDate < WeekEnd.AddDays(-6)))
                widgetWeekEnd = widgetDate;
            if (!TrySaveHabitChoices(state => state.WeeklyHabits = weekMode)) return;
            await ChangeWidgetView();
        }
        var modes = new UniformGrid { Columns = 2, Margin = new Thickness(0, 10, 0, 5) };
        modes.Children.Add(Button("하루 보기", () => SetMode(false), primary: !weekly));
        modes.Children.Add(Button("주간 보기", () => SetMode(true), primary: weekly));
        foreach (Button mode in modes.Children) mode.Margin = new Thickness(2, 0, 2, 0);

        async Task GoTo(DateOnly target)
        {
            if (target > today) target = today;
            widgetDate = target == today ? null : target;
            if (weekly || target == today) widgetWeekEnd = widgetDate;
            await ChangeWidgetView();
        }

        var previous = Button("‹", () => GoTo(anchor.AddDays(weekly ? -7 : -1)));
        var next = Button("›", () => GoTo(anchor.AddDays(weekly ? 7 : 1)));
        var now = Button("오늘", () => GoTo(today));
        AutomationProperties.SetName(previous, weekly ? "이전 주" : "이전 날짜");
        AutomationProperties.SetName(next, weekly ? "다음 주" : "다음 날짜");
        next.IsEnabled = !busy && anchor < today;
        foreach (var item in new[] { previous, next, now }) item.Margin = new Thickness(2, 0, 2, 0);
        var label = new TextBlock
        {
            Text = weekly ? $"{WeekEnd.AddDays(-6):M.d} – {WeekEnd:M.d}" : anchor.ToString("M월 d일 ddd", Korean),
            VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center, FontSize = 12,
            TextWrapping = TextWrapping.Wrap
        };
        var dates = new DockPanel();
        DockPanel.SetDock(previous, Dock.Left);
        DockPanel.SetDock(next, Dock.Right);
        DockPanel.SetDock(now, Dock.Right);
        dates.Children.Add(previous);
        dates.Children.Add(now);
        dates.Children.Add(next);
        dates.Children.Add(label);
        return new StackPanel { Children = { modes, dates } };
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
        return new WidgetLayout(viewport, summary, list, motion);
    }

    private static ScrollViewer NewScrollViewer() => new()
    {
        Style = (Style)Application.Current.FindResource("HabitScrollViewer")
    };

    private StackPanel DailySummary(bool compact, DateOnly day, int? completed, int total)
    {
        var statusLabel = HabitLabel(busy ? "연결·저장 중" : status, 12, !busy && status == "동기화됨" ? "HabitMint" : "HabitMuted");
        statusLabel.Margin = new Thickness(0);
        var info = new WrapPanel();
        if (!compact)
        {
            var dateLabel = Text(day.ToString("M월 d일 ddd", Korean), 12, Muted);
            dateLabel.Margin = new Thickness(0, 0, 10, 0);
            info.Children.Add(dateLabel);
        }
        info.Children.Add(statusLabel);
        return new StackPanel
        {
            Margin = new Thickness(0, 0, 0, compact ? 0 : 10),
            Children = { DailyHeading(compact, day, completed, total), info }
        };
    }

    private static DockPanel DailyHeading(bool compact, DateOnly day, int? completed, int total)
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
        heading.Children.Add(new TextBlock
        {
            Text = day == FirebaseHabits.Today ? "오늘의 습관" : $"{day:M월 d일} 습관",
            FontSize = compact ? 21 : 29, FontWeight = FontWeights.Bold, TextTrimming = TextTrimming.CharacterEllipsis
        });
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

    private static Border WidgetHabitRow(Habit habit, CheckBox check)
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
        var row = new DockPanel { Margin = new Thickness(9, 6, 8, 6) };
        check.Margin = new Thickness(6, 0, 0, 0);
        DockPanel.SetDock(check, Dock.Right);
        row.Children.Add(check);
        row.Children.Add(details);
        var frame = new Border
        {
            BorderBrush = HabitAccent(habit), BorderThickness = new Thickness(2, 0, 0, 0),
            CornerRadius = new CornerRadius(7), Margin = new Thickness(0, 0, 4, 6), Child = row
        };
        frame.SetResourceReference(Border.BackgroundProperty, "HabitWidgetSurface");
        return frame;
    }

    private static Border HabitCard(Habit habit, CheckBox check)
    {
        var accent = HabitAccent(habit);
        var banner = new DockPanel { Margin = new Thickness(8, 2, 8, 3) };
        var position = new TextBlock { Text = $"항목 #{habit.Position}", FontSize = 10, Margin = new Thickness(8, 0, 0, 0) };
        DockPanel.SetDock(position, Dock.Right);
        banner.Children.Add(position);
        banner.Children.Add(new TextBlock
        {
            Text = habit.Category, FontSize = 11, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis
        });

        var progress = new ProgressBar { Height = 3, Value = habit.Checked ? 100 : 0, Foreground = accent };
        AutomationProperties.SetName(progress, $"{habit.Name} 진행률");
        var details = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new TextBlock { Text = habit.Name, FontSize = 16, FontWeight = FontWeights.SemiBold,
                    TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = habit.Name },
                new TextBlock { Text = $"체크만 하기 · {(habit.Checked ? 100 : 0)}%", FontSize = 11, Foreground = Muted }
            }
        };
        var control = new DockPanel { Margin = new Thickness(10, 8, 10, 9) };
        details.Margin = new Thickness(0, 0, 0, 7);
        DockPanel.SetDock(details, Dock.Top);
        control.Children.Add(details);
        control.Children.Add(check);

        var band = new Border
        {
            BorderBrush = accent, BorderThickness = new Thickness(3, 0, 0, 0), CornerRadius = new CornerRadius(7, 7, 0, 0),
            Child = banner
        };
        band.SetResourceReference(Border.BackgroundProperty, "GeuttunBrushSurfaceRaised");
        return new Border
        {
            Background = Panel, BorderBrush = FrameLine, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8),
            Margin = new Thickness(0, 0, 0, 7), Child = new StackPanel { Children = { band, progress, control } }
        };
    }
}
