using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;

namespace ProPig.Habits;

internal sealed class NativeTodo : Grid, IDisposable
{
    private readonly ProPigWindow window;
    private readonly string directory;
    private readonly TodoStore store;
    private readonly AccountTodoSync? account;
    private readonly CancellationTokenSource lifetime = new();
    private readonly StackPanel root = new(), rows = new(), editor = new();
    private readonly CompletionUndoBar undo = new();
    private readonly Dictionary<(string Id, string Day), CheckBox> rowChecks = new();
    private readonly TextBlock message = Label("이 PC의 할 일을 여는 중이에요."), connection = Label(""), counts = Label("");
    private readonly TextBox title = Input("할 일 제목"), search = Input("할 일 검색"), time = Input("시간 (HH:mm)"), categoryName = Input("분류 이름");
    private readonly ComboBox category = new() { DisplayMemberPath = nameof(QuickTodoCategory.Label), SelectedValuePath = nameof(QuickTodoCategory.Id) };
    private readonly Expander excluded = new() { Visibility = Visibility.Collapsed };
    private readonly TextBlock resumeDetails = Label("이전 원문과 계정 영수증을 유지합니다. 읽을 수 있는 미처리 작업은 복구 사본으로 표시합니다.");
    private readonly TextBlock resumedArchive = Label("이전 대기 원문과 계정 영수증을 보관했어요. 새 변경은 새 동기화 기록을 사용해요.");
    private readonly Button resumeLegacy;
    private readonly Button? retrySync, reconnectAccount;
    private readonly DockPanel dateRow = new() { Margin = new Thickness(0, 0, 0, 4) };
    private readonly DatePicker date = new() { SelectedDate = DateTime.Today };
    private readonly CheckBox anytime = new() { Content = "날짜 미정", Margin = new Thickness(0, 4, 8, 4) };
    private readonly WrapPanel categoryForm = new(), failure = new();
    private readonly StackPanel options = new() { Visibility = Visibility.Collapsed };
    private readonly TextBlock filterSummary = Label("");
    private readonly DispatcherTimer clock = new() { Interval = TimeSpan.FromMinutes(1) };
    private readonly Dictionary<string, bool> expanded = [];
    private HashSet<string> hidden = [];
    private DateTime lastToday = DateTime.Today;
    private TodoJournal? data;
    private (TodoChange Change, Action? Saved)? failedWrite;
    private long? failedConflict;
    private bool copyConflict, observing, loading, disposed;
    private TextBox? composing;
    private TextComposition? activeComposition;

    internal bool IsReady { get; private set; }

    internal NativeTodo(ProPigWindow window, string directory, TodoStore store, AccountTodoSync? account,
        Action? openPlanner, Func<Task>? reconnect)
    {
        this.window = window;
        this.directory = directory;
        this.store = store;
        this.account = account;
        Margin = new Thickness(10, 8, 10, 8);
        SetResourceReference(TextElement.FontFamilyProperty, "GeuttunFontSans");
        AutomationProperties.SetAutomationId(this, "NativeTodo");
        AutomationProperties.SetLiveSetting(message, AutomationLiveSetting.Polite);
        AutomationProperties.SetName(date, "할 일 날짜");
        AutomationProperties.SetName(category, "할 일 분류");
        category.SetResourceReference(StyleProperty, "WidgetAppearancePicker");
        category.SetResourceReference(Control.ForegroundProperty, "HabitText");
        category.SetResourceReference(Control.BackgroundProperty, "GeuttunBrushSurfaceSunken");
        anytime.SetResourceReference(StyleProperty, "HabitOption");
        anytime.SetResourceReference(Control.ForegroundProperty, "HabitText");
        date.SetResourceReference(StyleProperty, "HabitDatePicker");
        var commands = new WrapPanel();
        // Like the memo widget, the recovery buttons show only while the account is out of sync.
        if (account != null) commands.Children.Add(retrySync = Button("동기화 다시 시도", account.Retry));
        if (reconnect != null) commands.Children.Add(reconnectAccount = Button("계정 다시 연결", () => _ = reconnect()));
        foreach (var recovery in new[] { retrySync, reconnectAccount }) if (recovery != null) recovery.Visibility = Visibility.Collapsed;
        root.Children.Add(commands);
        root.Children.Add(message);
        root.Children.Add(failure);
        excluded.SetResourceReference(Control.ForegroundProperty, "HabitText");
        resumeLegacy = Button("원문 보관 후 새 변경 동기화", ResumeLegacy);
        excluded.Content = new StackPanel { Children =
        {
            Label($"이 PC의 보관 위치\n{store.FilePath}"),
            Button("보관 파일 경로 복사", () =>
            {
                try { Clipboard.SetText(store.FilePath); }
                catch (COMException) { ShowMessage("보관 위치의 경로를 복사하지 못했어요."); }
            }),
            resumeDetails, resumeLegacy, resumedArchive
        } };
        root.Children.Add(excluded);
        root.Children.Add(editor);
        root.Children.Add(rows);
        root.Children.Add(connection);
        var scroll = new ScrollViewer { Content = root };
        scroll.SetResourceReference(StyleProperty, "HabitScrollViewer");
        RowDefinitions.Add(new RowDefinition());
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Children.Add(scroll);
        SetRow(undo, 1);
        Children.Add(undo);

        var quick = new DockPanel();
        var add = Button("추가", CreateTask, true);
        var detail = Button("옵션 ▾", null);
        detail.Padding = new Thickness(5, 2, 5, 2);
        detail.Margin = new Thickness(0);
        detail.ToolTip = "날짜, 시간, 분류 및 검색";
        AutomationProperties.SetName(detail, "할 일 입력과 검색 옵션");
        AutomationProperties.SetAutomationId(detail, "TodoOptions");
        AutomationProperties.SetAutomationId(title, "TodoQuickTitle");
        AutomationProperties.SetAutomationId(add, "TodoQuickAdd");
        AutomationProperties.SetHelpText(title, "제목을 쓰고 Enter를 누르면 할 일이 추가됩니다.");
        detail.Click += (_, _) =>
        {
            options.Visibility = options.IsVisible ? Visibility.Collapsed : Visibility.Visible;
            detail.Content = options.Visibility == Visibility.Visible ? "옵션 ▴" : "옵션 ▾";
            AutomationProperties.SetItemStatus(detail, options.Visibility == Visibility.Visible ? "펼침" : "접힘");
            UpdateFilterSummary();
        };
        AutomationProperties.SetItemStatus(detail, "접힘");
        DockPanel.SetDock(detail, Dock.Right);
        DockPanel.SetDock(add, Dock.Right);
        quick.Children.Add(detail);
        quick.Children.Add(add);
        title.Margin = new Thickness(0, 1, 4, 1);
        quick.Children.Add(WidgetInputHint.Wrap(title, "할 일 제목"));
        editor.Children.Add(quick);
        filterSummary.Visibility = Visibility.Collapsed;
        AutomationProperties.SetAutomationId(filterSummary, "TodoActiveOptions");
        editor.Children.Add(filterSummary);
        // The selected date controls both the list and the quick entry. Keep non-default choices
        // visible in compact mode as well as preserving them when editing another title.
        var dateLabel = Label("날짜");
        dateLabel.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(dateLabel, Dock.Left);
        dateRow.Children.Add(dateLabel);
        dateRow.Children.Add(date);
        options.Children.Add(dateRow);
        options.Children.Add(Label("시간 (HH:mm)"));
        options.Children.Add(time);
        options.Children.Add(Label("분류"));
        options.Children.Add(category);
        categoryForm.Children.Add(categoryName);
        categoryForm.Children.Add(Button("분류 추가", CreateCategory));
        categoryName.MinWidth = 94;
        options.Children.Add(categoryForm);
        options.Children.Add(anytime);
        options.Children.Add(WidgetInputHint.Wrap(search, "할 일 검색"));
        if (openPlanner != null) options.Children.Add(Button("할 일 일정표 전체 보기", openPlanner));
        editor.Children.Add(options);
        editor.Children.Add(counts);

        search.TextChanged += (_, _) => RenderRows();
        date.SelectedDateChanged += (_, _) => { undo.Dismiss(); RenderRows(); };
        time.TextChanged += (_, _) => UpdateFilterSummary();
        anytime.Checked += (_, _) => UpdateFilterSummary();
        anytime.Unchecked += (_, _) => UpdateFilterSummary();
        category.SelectionChanged += (_, _) => UpdateFilterSummary();
        foreach (var input in new[] { title, categoryName })
        {
            TextCompositionManager.AddPreviewTextInputStartHandler(input, StartComposition);
            TextCompositionManager.AddPreviewTextInputUpdateHandler(input, UpdateComposition);
            TextCompositionManager.AddPreviewTextInputHandler(input, CompleteComposition);
            input.LostKeyboardFocus += (_, _) => { if (composing == input) EndComposition(); };
            input.PreviewKeyDown += (_, args) =>
            {
                if (args.Key != System.Windows.Input.Key.Enter || composing != null) return;
                args.Handled = true;
                if (input == title) CreateTask();
                else CreateCategory();
            };
        }
        clock.Tick += (_, _) =>
        {
            var followToday = date.SelectedDate == lastToday;
            lastToday = DateTime.Today;
            if (followToday) date.SelectedDate = lastToday;
        };
        editor.IsEnabled = false;
        Loaded += FirstLoad;
    }

    private async void FirstLoad(object sender, RoutedEventArgs args)
    {
        Loaded -= FirstLoad;
        await LoadAsync();
    }

    private async Task LoadAsync()
    {
        if (disposed || loading) return;
        loading = true;
        failure.Children.Clear();
        try
        {
            var cancel = lifetime.Token;
            await TodoProfileMigration.ImportAsync(directory, store, window, cancel);
            cancel.ThrowIfCancellationRequested();
            Refresh();
            if (data == null) throw new InvalidOperationException("할 일을 열지 못했어요.");
            store.Changed += Refresh;
            if (account != null)
            {
                account.StatusChanged += Refresh;
                account.AddView();
                observing = true;
            }
            IsReady = true;
            ShowMessage("");
            clock.Start();
        }
        catch (OperationCanceledException) { }
        catch (Exception error) when (AccountTodoSync.StorageError(error) || error is InvalidOperationException or COMException or
            TimeoutException or WebView2RuntimeNotFoundException)
        {
            ShowMessage("이전 할 일 또는 이 PC의 저장소를 열지 못했어요.");
            failure.Children.Add(Button("다시 열기", () => _ = LoadAsync()));
        }
        finally { loading = false; }
    }

    private void Refresh()
    {
        if (disposed) return;
        try
        {
            var journal = store.Read();
            data = journal.WithPending();
            var unavailable = journal.Revoked || account?.Denied == true;
            if (unavailable) undo.Dismiss();
            editor.IsEnabled = !unavailable;
            editor.Visibility = unavailable ? Visibility.Collapsed : Visibility.Visible;
            connection.Text = account?.Status ?? "이 PC의 게스트 할 일";
            if (retrySync != null)
                retrySync.Visibility = account!.Connected && journal.Pending.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            if (reconnectAccount != null) reconnectAccount.Visibility = account?.Denied == true ? Visibility.Visible : Visibility.Collapsed;
            counts.Text = journal.Pending.Count == 0 ? "" : $"계정 동기화 대기 {journal.Pending.Count}개";
            excluded.Visibility = journal.ExcludedLegacyRows.Count > 0 && !unavailable ? Visibility.Visible : Visibility.Collapsed;
            excluded.Header = $"이전 할 일 보관 위치 보기 · {journal.ExcludedLegacyRows.Count}개";
            resumeLegacy.Visibility = resumeDetails.Visibility = journal.LegacyPendingHeld ? Visibility.Visible : Visibility.Collapsed;
            resumedArchive.Visibility = journal.ArchivedLegacyReceipt == null ? Visibility.Collapsed : Visibility.Visible;
            resumeLegacy.IsEnabled = !journal.LegacyResumeRequested;
            if (journal.LegacyPendingHeld)
                counts.Text = (journal.LegacyResumeRequested ? "이전 계정 영수증을 확인하는 중이에요. " :
                    "보관 위치를 열어 새 변경의 동기화를 재개할 수 있어요. ") + $"아직 보내지 않은 변경 {journal.Pending.Count}개가 이 PC에 있어요.";
            counts.Visibility = counts.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            if (!unavailable)
            {
                var previous = category.SelectedValue as string ?? "";
                var noCategory = new QuickTodoCategory("", "분류 없음", "", "", "");
                category.ItemsSource = data.Categories.OrderBy(item => item.CreatedAt, StringComparer.Ordinal).Prepend(noCategory).ToArray();
                category.SelectedValue = data.Categories.Any(item => item.Id == previous) ? previous : "";
                categoryForm.Visibility = data.Categories.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            }
            RenderRows();
        }
        catch (OperationCanceledException) { }
        catch (Exception error) when (AccountTodoSync.StorageError(error))
        {
            ShowMessage("이 PC에 저장된 할 일을 확인하지 못했어요.");
            if (account?.Denied == true) { editor.Visibility = excluded.Visibility = Visibility.Collapsed; rows.Children.Clear(); }
        }
    }

    private void ResumeLegacy()
    {
        try { store.RequestLegacyResume(); ShowMessage(""); }
        catch (OperationCanceledException) { }
        catch (Exception error) when (AccountTodoSync.StorageError(error))
        { ShowMessage("이 PC에 동기화 재개 요청을 저장하지 못했어요. 다시 시도해 주세요."); }
    }

    internal void ApplyPresentation(DesktopWidgetPlacement placement)
    {
        hidden = placement.HiddenParts ?? [];
        var scale = placement.ScalePercent / 100d;
        root.LayoutTransform = new ScaleTransform(scale, scale);
        undo.LayoutTransform = new ScaleTransform(scale, scale);
        dateRow.Visibility = VisibilityFor("todo-date");
        RenderRows();
    }

    private Visibility VisibilityFor(string part) => hidden.Contains(part) ? Visibility.Collapsed : Visibility.Visible;
    private DateTime Selected => hidden.Contains("todo-date") ? DateTime.Today : date.SelectedDate ?? DateTime.Today;
    private static string Key(DateTime day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private void UpdateFilterSummary()
    {
        var applied = new List<string>();
        if (Selected.Date != DateTime.Today) applied.Add(Selected.ToString("M/d"));
        if (anytime.IsChecked == true) applied.Add("날짜 미정");
        if (!string.IsNullOrWhiteSpace(time.Text)) applied.Add(time.Text.Trim());
        if (category.SelectedItem is QuickTodoCategory { Id.Length: > 0 } cat) applied.Add(cat.Label);
        if (!string.IsNullOrWhiteSpace(search.Text)) applied.Add("검색 ‘" + search.Text.Trim() + "’");
        filterSummary.Text = string.Join(" · ", applied);
        filterSummary.TextWrapping = TextWrapping.NoWrap;
        filterSummary.TextTrimming = TextTrimming.CharacterEllipsis;
        filterSummary.ToolTip = filterSummary.Text;
        filterSummary.Visibility = applied.Count > 0 && options.Visibility == Visibility.Collapsed ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RenderRows()
    {
        UpdateFilterSummary();
        rows.Children.Clear();
        rowChecks.Clear();
        if (data == null || data.Revoked || account?.Denied == true) return;
        var key = Key(Selected);
        var query = search.Text.Trim();
        var labels = data.Categories.GroupBy(item => item.Id).ToDictionary(group => group.Key, group => group.First());
        var matched = data.Tasks.Where(task => query.Length == 0 ||
            task.Title.Contains(query, StringComparison.CurrentCultureIgnoreCase) || task.Time.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            labels.GetValueOrDefault(task.CategoryId)?.Label.Contains(query, StringComparison.CurrentCultureIgnoreCase) == true).ToArray();
        IEnumerable<Occurrence> items = matched.Where(task => task.Occurs(key)).Select(task => new Occurrence(task, key));
        AddGroup(Selected.Date == DateTime.Today ? "오늘 일정" : Key(Selected) + " 일정", "selected", items, labels);
        if (!hidden.Contains("todo-anytime")) AddGroup("상시 할 일", "anytime",
            matched.Where(task => task.IsAnytime).Select(task => new Occurrence(task, QuickTodo.Anytime)), labels);
        var overdue = matched.Select(task => Overdue(task, DateTime.Today)).OfType<Occurrence>().Where(item => item.Key != key)
            .OrderByDescending(item => item.Key, StringComparer.Ordinal).ThenBy(item => item.Task.Time, StringComparer.Ordinal).ToArray();
        if (overdue.Length > 0) AddGroup("지난 미완료", "overdue", overdue, labels, true);
        foreach (var conflict in data.Conflicts)
        {
            var item = conflict.Change.Task?.Title ?? conflict.Change.Category?.Label;
            var info = conflict.DependentTasks is { Count: > 0 } tasks ? $" · 연결된 할 일 {tasks.Count}개" : "";
            rows.Children.Add(Label(conflict.LegacyCopy ? $"‘{item}’ · 이전 대기 작업의 복구 사본{info}" :
                $"‘{item}’의 계정 항목이 바뀌어 이 PC의 변경을 보관했어요.{info}"));
            rows.Children.Add(new WrapPanel { Children =
            {
                Button("새 항목으로 복구", () => Resolve(conflict.Sequence, true)),
                Button(conflict.LegacyCopy ? "보관 사본 닫기" : "계정 상태 사용", () => Resolve(conflict.Sequence, false))
            } });
        }
    }

    private sealed record Occurrence(QuickTodo Task, string Key)
    {
        internal bool Done => Task.CompletedDates.Contains(Key);
    }

    private static Occurrence? Overdue(QuickTodo task, DateTime day)
    {
        if (task.IsAnytime) return null;
        var today = Key(day);
        bool Unfinished(string candidate) => candidate.Length > 0 && string.CompareOrdinal(candidate, today) < 0 &&
            !task.CompletedDates.Contains(candidate);
        var key = task.Recurrence.Mode switch
        {
            "once" => Unfinished(task.StartDate) ? task.StartDate : null,
            "dates" => task.Recurrence.Dates.LastOrDefault(Unfinished),
            _ => Enumerable.Range(1, 62).Select(n => Key(day.AddDays(-n))).FirstOrDefault(candidate => Unfinished(candidate) && task.Occurs(candidate))
        };
        return key == null ? null : new(task, key);
    }

    private void AddGroup(string heading, string id, IEnumerable<Occurrence> source, Dictionary<string, QuickTodoCategory> categories, bool overdue = false)
    {
        var items = overdue ? source.ToArray() : source.OrderBy(item => item.Task.Time, StringComparer.Ordinal)
            .ThenByDescending(item => item.Task.CreatedAt, StringComparer.Ordinal).ToArray();
        var remaining = items.Where(item => !item.Done).ToArray();
        var completed = items.Where(item => item.Done).ToArray();
        var count = Label($"{heading} · 남은 {remaining.Length}개", "HabitText");
        count.FontWeight = FontWeights.SemiBold;
        AutomationProperties.SetAutomationId(count, "TodoRemaining-" + id);
        rows.Children.Add(count);
        foreach (var occurrence in remaining) rows.Children.Add(Row(occurrence, categories, overdue));
        if (remaining.Length == 0) rows.Children.Add(Label(completed.Length > 0 ? "남은 할 일이 없어요." : "표시할 할 일이 없어요."));
        if (completed.Length == 0 || hidden.Contains("todo-completed")) return;
        var done = new StackPanel();
        foreach (var occurrence in completed) done.Children.Add(Row(occurrence, categories, overdue));
        var expander = new Expander { Header = $"완료한 할 일 {completed.Length}개", Content = done, IsExpanded = expanded.GetValueOrDefault(id) };
        AutomationProperties.SetAutomationId(expander, "TodoCompleted-" + id);
        expander.SetResourceReference(Control.ForegroundProperty, "HabitText");
        expander.Expanded += (_, _) => expanded[id] = true;
        expander.Collapsed += (_, _) => expanded[id] = false;
        rows.Children.Add(expander);
    }

    private FrameworkElement Row(Occurrence item, Dictionary<string, QuickTodoCategory> categories, bool overdue)
    {
        var label = Label(item.Task.Title, "HabitText");
        var content = new StackPanel { Children = { label } };
        var details = new WrapPanel();
        if (overdue) details.Children.Add(Label(item.Key));
        if (!hidden.Contains("todo-details"))
        {
            if (item.Task.Time.Length > 0) details.Children.Add(Label(item.Task.Time));
            if (categories.GetValueOrDefault(item.Task.CategoryId) is { } group)
            {
                var badge = Label(group.Label);
                try
                {
                    if (ColorConverter.ConvertFromString(group.Color) is Color color)
                        details.Children.Add(new Border { BorderBrush = new SolidColorBrush(color), BorderThickness = new Thickness(3, 0, 0, 0),
                            Padding = new Thickness(4, 0, 0, 0), Child = badge });
                }
                catch (FormatException) { details.Children.Add(badge); }
            }
        }
        if (details.Children.Count != 0) content.Children.Add(details);
        var checkbox = new CheckBox { Content = content, IsChecked = item.Done, Margin = new Thickness(0, 1, 0, 1) };
        checkbox.SetResourceReference(StyleProperty, "HabitOption");
        AutomationProperties.SetName(checkbox, item.Task.Title);
        rowChecks[(item.Task.Id, item.Key)] = checkbox;
        checkbox.Click += (_, _) =>
        {
            checkbox.IsChecked = item.Done;
            var day = Selected;
            Save(TodoChange.Complete(item.Task, item.Key, !item.Done), () =>
            {
                undo.Dismiss();
                if (!item.Done && !disposed && day == Selected && data?.Revoked == false && account?.Denied != true)
                    undo.Offer(item.Task.Title, () => UndoTodo(item, day));
            });
        };
        return checkbox;
    }

    private Task UndoTodo(Occurrence item, DateTime day)
    {
        if (disposed || Selected != day || data?.Revoked != false || account?.Denied == true ||
            failedWrite != null || failedConflict != null) return Task.CompletedTask;
        try
        {
            if (!store.UndoCompletion(item.Task, item.Key)) ShowMessage("해당 할 일이 변경되어 되돌리지 않았어요.");
            else
            {
                ShowMessage("");
                Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
                {
                    if (disposed || !rowChecks.TryGetValue((item.Task.Id, item.Key), out var row) || row.IsChecked != false) return;
                    row.BringIntoView();
                    row.Focus();
                }));
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception error) when (AccountTodoSync.StorageError(error) || error is InvalidOperationException)
        {
            ShowMessage("완료 취소를 저장하지 못했어요. 다시 시도해 주세요.");
            undo.Offer(item.Task.Title, () => UndoTodo(item, day));
        }
        return Task.CompletedTask;
    }

    private void CreateTask()
    {
        if (composing != null || string.IsNullOrWhiteSpace(title.Text)) return;
        var scheduledTime = time.Text.Trim();
        if (scheduledTime.Length != 0 && !TimeOnly.TryParseExact(scheduledTime, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
        { ShowMessage("시간을 HH:mm 형식으로 입력해 주세요."); return; }
        var stamp = DateTimeOffset.UtcNow.ToString("O");
        var name = title.Text;
        var unscheduled = anytime.IsChecked == true;
        var start = unscheduled ? "" : Key(Selected);
        var item = new QuickTodo(Guid.NewGuid().ToString(), name.Trim(), "", category.SelectedValue as string ?? "", start,
            scheduledTime, TodoRepeat.Once(unscheduled), [], stamp, stamp);
        Save(TodoChange.Create(item), () => { if (title.Text == name) title.Clear(); });
    }

    private void CreateCategory()
    {
        if (composing != null || string.IsNullOrWhiteSpace(categoryName.Text) || data?.Categories.Count != 0) return;
        var stamp = DateTimeOffset.UtcNow.ToString("O");
        var name = categoryName.Text;
        var item = new QuickTodoCategory(Guid.NewGuid().ToString(), name.Trim(), "#4ade80", stamp, stamp);
        Save(TodoChange.Create(item), () => { if (categoryName.Text == name) categoryName.Clear(); category.SelectedValue = item.Id; });
    }

    private void Save(TodoChange change, Action? saved = null)
    {
        if (failedWrite != null || failedConflict != null || account?.Denied == true || data?.Revoked == true) return;
        failedWrite = (change, saved);
        SaveBeforeClose();
    }

    private void Resolve(long sequence, bool copy)
    {
        if (failedWrite != null || failedConflict != null || account?.Denied == true || data?.Revoked == true) return;
        failedConflict = sequence;
        copyConflict = copy;
        SaveBeforeClose();
    }

    internal bool SaveBeforeClose()
    {
        if (failedWrite == null && failedConflict == null) return true;
        if (composing != null) return false;
        try
        {
            if (failedWrite is { } attempt)
            {
                store.Save(attempt.Change);
                failedWrite = null;
                attempt.Saved?.Invoke();
            }
            if (failedConflict is { } sequence)
            {
                store.Resolve(sequence, copyConflict);
                failedConflict = null;
            }
            failure.Children.Clear();
            ShowMessage("");
            return true;
        }
        catch (OperationCanceledException) { return false; }
        catch (Exception error) when (AccountTodoSync.StorageError(error) || error is InvalidOperationException)
        {
            ShowMessage("이 PC에 저장하지 못했어요. 저장을 다시 시도하거나 변경을 버릴 수 있어요.");
            failure.Children.Clear();
            failure.Children.Add(Button("저장 다시 시도", () => SaveBeforeClose()));
            failure.Children.Add(Button("저장하지 않은 변경 버리기", () =>
            {
                failedWrite = null;
                failedConflict = null;
                failure.Children.Clear();
                ShowMessage("");
            }));
            return false;
        }
    }

    private void StartComposition(object sender, TextCompositionEventArgs args)
    { composing = (TextBox)sender; activeComposition = args.TextComposition; }

    private void UpdateComposition(object sender, TextCompositionEventArgs args)
    {
        if (composing == sender && args.TextComposition.CompositionText.Length == 0) CompleteComposition(sender, args);
    }

    private void CompleteComposition(object sender, TextCompositionEventArgs args)
    {
        var previous = activeComposition;
        Dispatcher.InvokeAsync(() => { if (composing == sender && ReferenceEquals(activeComposition, previous)) EndComposition(); }, DispatcherPriority.Input);
    }

    private void EndComposition() { composing = null; activeComposition = null; }
    private void ShowMessage(string value) { message.Text = value; message.Visibility = value.Length == 0 ? Visibility.Collapsed : Visibility.Visible; }

    private static TextBlock Label(string text, string brush = "HabitMuted")
    {
        var label = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 5, 3) };
        label.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return label;
    }

    private static TextBox Input(string name)
    {
        var input = new TextBox { Margin = new Thickness(0, 2, 0, 3), Padding = new Thickness(5, 3, 5, 3) };
        AutomationProperties.SetName(input, name);
        input.SetResourceReference(Control.ForegroundProperty, "HabitText");
        input.SetResourceReference(Control.BackgroundProperty, "GeuttunBrushSurfaceSunken");
        input.SetResourceReference(Control.BorderBrushProperty, "HabitControlLine");
        input.SetResourceReference(TextBox.CaretBrushProperty, "HabitText");
        return input;
    }

    private static Button Button(string text, Action? action, bool primary = false)
    {
        var button = new Button { Content = text, Margin = new Thickness(0, 2, 5, 2) };
        button.SetResourceReference(StyleProperty, primary ? "HabitPrimaryButton" : "HabitButton");
        if (action != null) button.Click += (_, _) => action();
        return button;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        undo.Dismiss();
        clock.Stop();
        lifetime.Cancel();
        lifetime.Dispose();
        store.Changed -= Refresh;
        if (account == null) return;
        account.StatusChanged -= Refresh;
        if (observing) account.RemoveView();
    }
}
