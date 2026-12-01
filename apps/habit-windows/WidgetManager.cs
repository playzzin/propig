using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace ProPig.Habits;

internal sealed record WidgetEntry(string Id, string Label, DesktopSurface? Surface, string? MenuPath = null)
{
    internal static readonly WidgetEntry Habit = new("habit", "오늘 습관", null);
    internal static readonly WidgetEntry DetachedMemo = new("memo-note", "개별 메모", DesktopSurface.Memo);
    internal static readonly WidgetEntry[] All = [
        new("todo", "빠른 할 일", DesktopSurface.Todo),
        new("bucket", "버킷리스트", DesktopSurface.Bucket, "/bucket-list"),
        new("memo", "빠른 메모", DesktopSurface.Memo),
        Habit,
        new("todo-planner", "할 일 일정표 전체 보기", DesktopSurface.TodoPlanner, "/todo-list"),
        new("memo-workspace", "메모장 전체 보기", DesktopSurface.MemoWorkspace, "/propig/memos"),
        new("sticky-notes", "스티커 메모", DesktopSurface.StickyNotes, "/sticky-notes"),
        new("habit-daily", "습관 기록", DesktopSurface.HabitDaily, "/habit-tracker"),
        new("habit-stats", "습관 통계", DesktopSurface.HabitStats, "/habit-tracker/stats"),
        new("habit-manage", "습관 관리", DesktopSurface.HabitManage, "/habit-tracker/manage"),
        new("habit-manual", "습관 사용 설명서", DesktopSurface.HabitManual, "/habit-tracker/manual"),
        .. PcWidgetWindows.Panels.Select(panel => new WidgetEntry(panel.Id, panel.Label, panel.Surface,
            panel.Surface == DesktopSurface.Market ? "/propig/market" : null)),
        new("calculator", "계산기", DesktopSurface.Calculator, "/propig/calculator"),
        new("bookmarks", "스마트 북마크", DesktopSurface.Bookmarks, "/bookmarks"),
        new("dashboard", "대시보드", DesktopSurface.Dashboard, "/propig"),
        new("store", "상점", DesktopSurface.Store, "/propig/store"),
        new("guide", "기기별 위젯 안내", DesktopSurface.Guide, "/propig/about"),
    ];

    internal bool UsesMenuPage => MenuPath != null && Surface != DesktopSurface.Market;
    internal bool IsFullScreenTool => UsesMenuPage && Id != "bucket";
    internal string Category => IsFullScreenTool ? "전체 화면 도구"
        : Id is "todo" or "bucket" or "memo" or "habit" ? "바탕화면 위젯 · 빠른 기록과 계획" : "바탕화면 위젯 · PC와 생활 정보";

    internal static string SearchText(string value) => string.Concat(value.Where(c => !char.IsWhiteSpace(c)));

    internal bool MatchesSearch(string query) =>
        SearchText(Label).Contains(query, StringComparison.OrdinalIgnoreCase) || (Id switch
        {
            "system" => new[] { "메인보드", "마더보드", "Motherboard", "메모리", "RAM", "램", "CPU", "GPU", "온도" },
            "memo" => ["메모장"],
            "todo" => ["할일일정표"],
            _ => []
        }).Any(alias => alias.Contains(query, StringComparison.OrdinalIgnoreCase));

    internal static WidgetEntry? ById(string? id) => All.FirstOrDefault(entry => entry.Id == id);
    internal static WidgetEntry ForSurface(DesktopSurface surface) => All.First(entry => entry.Surface == surface);
    internal bool CanOpen(string? uid) => uid != null || LocalPcWidgetView.Supports(Surface) ||
        Surface is DesktopSurface.Calendar or DesktopSurface.Market;

    internal static WidgetEntry? ForMenu(string path, string? pcPanel = null)
    {
        path = path.TrimEnd('/');
        if (path == "/propig/pc-widgets")
        {
            var panel = PcWidgetWindows.Panels.FirstOrDefault(panel => panel.Id == pcPanel);
            return ForSurface(panel.Id == null ? DesktopSurface.System : panel.Surface);
        }
        if (path == "/shop") path = "/propig";
        return All.FirstOrDefault(entry => entry.MenuPath == path);
    }

    internal static WidgetEntry? FromDashboardUrl(string? source)
    {
        if (!Uri.TryCreate(source, UriKind.Absolute, out var uri) ||
            uri.GetLeftPart(UriPartial.Authority) != FirebaseHabits.WebOrigin) return null;
        return ForMenu(uri.AbsolutePath, System.Web.HttpUtility.ParseQueryString(uri.Query).Get("panel"));
    }

    internal static IEnumerable<WidgetEntry> ToRestore(WidgetSelection choices, string? uid)
    {
        var saved = uid == null ? choices.GuestWidgets : choices.OpenWidgets.GetValueOrDefault(uid);
        return All.Where(entry => entry.CanOpen(uid) && saved?.Contains(entry.Id) == true);
    }

    internal void SetOpen(WidgetSelection choices, string? uid, bool open)
    {
        if (!CanOpen(uid)) return;
        var saved = choices.GuestWidgets;
        if (uid != null && (!choices.OpenWidgets.TryGetValue(uid, out saved) || saved == null))
        {
            if (!open) return;
            choices.OpenWidgets[uid] = saved = new();
        }
        if (open) saved.Add(Id);
        else saved.Remove(Id);
    }
}

internal sealed class WidgetManager : DockPanel
{
    private readonly ListBox list = new() { BorderThickness = new Thickness(0), Background = Brushes.Transparent };
    private readonly TextBox search = new();
    private readonly CheckBox openOnly = new() { Content = "열린 위젯만", Style = (Style)Application.Current.FindResource("HabitOption") };
    private readonly TextBlock count = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock empty = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(15) };
    private bool? fullScreenFilter;
    private readonly Func<IEnumerable<WidgetEntry>> available;
    private readonly Func<WidgetEntry, bool> isOpen;
    private readonly Func<WidgetEntry, bool> canOpen;
    private readonly Action<WidgetEntry> activate;
    private readonly Action<WidgetEntry> close;
    private readonly Func<WidgetEntry, bool> isPinned;
    private readonly Action<WidgetEntry> pin;
    private readonly Action<WidgetEntry> configure;
    private readonly Func<WidgetEntry, bool> isCollapsed;
    private readonly Action<WidgetEntry> expand;
    private sealed record Row(ListBoxItem Item, TextBlock Name, TextBlock Status, Button Action, Button Expand,
        Button Close, Button Pin, Button Settings, Button Recovery);
    private readonly Dictionary<WidgetEntry, Row> rows = new();
    private readonly Func<WidgetEntry, MemoEditorState?> memoState;
    private readonly Action<WidgetEntry> recoverMemo;
    private readonly DockPanel closeNotice = new() { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 0, 5) };
    private readonly TextBlock closedMessage = new() { VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
    private readonly DispatcherTimer noticeTimer = new() { Interval = TimeSpan.FromSeconds(12) };
    private Action? reopenClosed;
    private readonly Dictionary<string, ListBoxItem> headings = new();
    private readonly Button editLayout = new() { Content = "배치 편집" };
    private readonly Button finishLayout = new() { Content = "배치 완료" };
    private readonly Button cancelLayout = new() { Content = "취소" };
    private readonly TextBlock layoutHint = new() { Text = "제목줄을 끌어 이동하고 모서리로 크기를 조절하세요.", TextWrapping = TextWrapping.Wrap };

    internal WidgetManager(Func<IEnumerable<WidgetEntry>> available, Func<WidgetEntry, bool> isOpen,
        Func<WidgetEntry, bool> canOpen, Action<WidgetEntry> activate, Action<WidgetEntry> close,
        Func<WidgetEntry, bool> isPinned, Action<WidgetEntry> pin, Action<WidgetEntry> configure,
        Func<WidgetEntry, bool> isCollapsed, Action<WidgetEntry> expand, Action beginEdit, Action<bool> finishEdit,
        Func<WidgetEntry, MemoEditorState?> memoState, Action<WidgetEntry> recoverMemo)
    {
        this.available = available;
        this.isOpen = isOpen;
        this.canOpen = canOpen;
        this.activate = activate;
        this.close = close;
        this.isPinned = isPinned;
        this.pin = pin;
        this.configure = configure;
        this.isCollapsed = isCollapsed;
        this.expand = expand;
        this.memoState = memoState;
        this.recoverMemo = recoverMemo;
        AutomationProperties.SetName(list, "위젯과 전체 화면 도구");
        list.ItemContainerStyle = (Style)FindResource("WidgetManagerRow");
        list.Resources.Add(typeof(System.Windows.Controls.Primitives.ScrollBar), FindResource("HabitScrollBar"));
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        list.Margin = new Thickness(6, 0, 6, 8);
        list.MouseDoubleClick += (_, e) =>
        {
            if (e.ChangedButton != MouseButton.Left || e.OriginalSource is not DependencyObject source ||
                ItemsControl.ContainerFromElement(list, source) is not ListBoxItem { Tag: WidgetEntry entry } row) return;
            for (var element = source; element != null && element != row; element = VisualTreeHelper.GetParent(element))
                if (element is Button) return;
            e.Handled = true;
            activate(entry);
        };
        list.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter || e.OriginalSource is Button || list.SelectedItem is not ListBoxItem { Tag: WidgetEntry entry }) return;
            e.Handled = true;
            activate(entry);
        };
        search.Padding = new Thickness(8, 6, 8, 6);
        search.FontSize = 14;
        search.Background = (Brush)FindResource("HabitWidgetSurface");
        search.Foreground = (Brush)FindResource("HabitText");
        search.BorderBrush = (Brush)FindResource("HabitLine");
        search.BorderThickness = new Thickness(1);
        search.TextChanged += (_, _) => Refresh();
        var label = new Label { Content = "위젯 검색", Target = search, Foreground = search.Foreground,
            Padding = new Thickness(0, 0, 0, 5) };
        AutomationProperties.SetLabeledBy(search, label);
        openOnly.Click += (_, _) => Refresh();
        DockPanel.SetDock(openOnly, Dock.Right);
        count.Foreground = empty.Foreground = (Brush)FindResource("HabitMuted");
        var categories = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        AutomationProperties.SetName(categories, "도구 유형");
        foreach (var (title, filter) in new (string Title, bool? FullScreen)[]
        {
            ("전체", null), ("바탕화면 위젯", false), ("전체 화면 도구", true)
        })
        {
            var choice = new RadioButton { Content = title, IsChecked = filter == null, GroupName = "WidgetCategory",
                Style = (Style)FindResource("WidgetChoice") };
            choice.Checked += (_, _) => { fullScreenFilter = filter; Refresh(); };
            categories.Children.Add(choice);
        }
        var filters = new DockPanel { Margin = new Thickness(0, 4, 0, 0), Children = { openOnly, count } };
        var actions = new WrapPanel { Children = { editLayout, finishLayout, cancelLayout } };
        foreach (Button button in actions.Children)
        {
            button.Style = (Style)FindResource(button == finishLayout ? "HabitPrimaryButton" : "HabitButton");
            button.Margin = new Thickness(0, 0, 6, 3);
        }
        editLayout.Click += (_, _) => beginEdit();
        finishLayout.Click += (_, _) => finishEdit(true);
        cancelLayout.Click += (_, _) => finishEdit(false);
        AutomationProperties.SetName(cancelLayout, "배치 편집 취소");
        layoutHint.Foreground = count.Foreground;
        layoutHint.Margin = new Thickness(0, 0, 0, 5);
        ShowLayoutActions(false, false);
        var reopen = new Button { Content = "다시 열기", Style = (Style)FindResource("HabitButton"), Margin = new Thickness(8, 0, 0, 0) };
        AutomationProperties.SetName(reopen, "방금 닫은 창 다시 열기");
        AutomationProperties.SetLiveSetting(closedMessage, AutomationLiveSetting.Polite);
        closedMessage.Foreground = (Brush)FindResource("HabitText");
        reopen.Click += (_, _) => { var action = reopenClosed; ClearCloseNotice(); action?.Invoke(); };
        noticeTimer.Tick += (_, _) => ClearCloseNotice();
        DockPanel.SetDock(reopen, Dock.Right);
        closeNotice.Children.Add(reopen);
        closeNotice.Children.Add(closedMessage);
        var header = new StackPanel { Margin = new Thickness(16, 12, 16, 4),
            Children = { actions, layoutHint, closeNotice, label, search, categories, filters } };
        DockPanel.SetDock(header, Dock.Top);
        Children.Add(header);
        Children.Add(new Grid { Children = { list, empty } });
        Refresh();
    }

    internal void ShowCloseNotice(string label, Action reopen, string? warning)
    {
        noticeTimer.Stop();
        reopenClosed = reopen;
        closedMessage.Text = warning == null ? $"‘{label}’ 창을 닫았어요." : $"‘{label}’ 창을 닫았어요. {warning}";
        closeNotice.Visibility = Visibility.Visible;
        noticeTimer.Start();
    }

    internal void ClearCloseNotice()
    {
        noticeTimer.Stop();
        closeNotice.Visibility = Visibility.Collapsed;
        closedMessage.Text = "";
        reopenClosed = null;
    }

    internal void ShowLayoutActions(bool editing, bool haveWindows)
    {
        editLayout.IsEnabled = haveWindows;
        editLayout.Visibility = editing ? Visibility.Collapsed : Visibility.Visible;
        finishLayout.Visibility = cancelLayout.Visibility = layoutHint.Visibility = editing ? Visibility.Visible : Visibility.Collapsed;
    }

    private void AddRow(WidgetEntry entry)
    {
        var name = new TextBlock { Text = entry.Label, TextWrapping = TextWrapping.Wrap, Foreground = (Brush)FindResource("HabitText"),
            FontSize = 14, FontWeight = FontWeights.SemiBold };
        var status = new TextBlock { FontSize = 11, Margin = new Thickness(0, 2, 0, 0) };
        var recovery = new Button { Style = (Style)FindResource("HabitButton"), HorizontalAlignment = HorizontalAlignment.Left,
            Visibility = Visibility.Collapsed, Margin = new Thickness(0, 2, 0, 0) };
        recovery.Click += (_, _) => recoverMemo(entry);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { name, status, recovery } };
        var action = new Button { MinWidth = 50, Style = (Style)FindResource("HabitButton") };
        action.Click += (_, _) => activate(entry);
        var closeButton = new Button { Content = "닫기", Margin = new Thickness(6, 0, 0, 0), Style = action.Style };
        closeButton.Click += (_, _) => close(entry);
        var expandButton = new Button { Content = "펼치기", Margin = new Thickness(6, 0, 0, 0), Style = action.Style };
        expandButton.Click += (_, _) => expand(entry);
        var pinButton = new Button { Margin = new Thickness(6, 0, 0, 0), Style = action.Style };
        pinButton.Click += (_, _) => pin(entry);
        var settings = new Button { Content = "설정", Margin = new Thickness(6, 0, 0, 0), Style = action.Style };
        settings.Click += (_, _) => configure(entry);
        var buttons = new WrapPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(6, 0, 0, 0), Children = { action, expandButton, closeButton, pinButton, settings } };
        var line = new Grid();
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 86 });
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3, GridUnitType.Star) });
        Grid.SetColumn(buttons, 1);
        line.Children.Add(text);
        line.Children.Add(buttons);
        var row = new ListBoxItem { Tag = entry, Content = line };
        rows.Add(entry, new(row, name, status, action, expandButton, closeButton, pinButton, settings, recovery));
    }

    internal void Refresh()
    {
        var entries = available().ToArray();
        if (!entries.SequenceEqual(rows.Keys))
        {
            rows.Clear();
            headings.Clear();
            list.Items.Clear();
            foreach (var category in new[] { "열린 위젯" }.Concat(entries.Select(entry => entry.Category).Distinct()))
            {
                var heading = new ListBoxItem { Focusable = false, IsEnabled = false, IsHitTestVisible = false,
                    Content = new TextBlock { Text = category, Foreground = count.Foreground, FontSize = 13,
                        FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 5, 0, 0) } };
                headings.Add(category, heading);
            }
            foreach (var entry in entries) AddRow(entry);
        }
        var query = WidgetEntry.SearchText(search.Text);
        var opened = 0;
        var visible = 0;
        var groups = headings.Keys.ToDictionary(category => category, _ => new List<ListBoxItem>());
        foreach (var (entry, row) in rows)
        {
            var active = isOpen(entry);
            var folded = active && isCollapsed(entry);
            var allowed = canOpen(entry);
            var pinned = allowed && isPinned(entry);
            var memo = memoState(entry);
            var name = memo is { Title.Length: > 0 } ? memo.Title : entry.Label;
            var warning = memo?.Warning;
            if (active) opened++;
            var show = (fullScreenFilter == null || fullScreenFilter == entry.IsFullScreenTool)
                && (openOnly.IsChecked != true || active) && (entry.MatchesSearch(query) ||
                    WidgetEntry.SearchText(name).Contains(query, StringComparison.OrdinalIgnoreCase));
            if (show) visible++;
            groups[active ? "열린 위젯" : entry.Category].Add(row.Item);
            row.Item.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            row.Name.Text = name;
            row.Recovery.Content = warning;
            row.Recovery.Visibility = warning == null ? Visibility.Collapsed : Visibility.Visible;
            row.Status.Text = folded ? "접힘" : active ? "열림" : allowed ? "닫힘" : "로그인 필요";
            row.Status.Foreground = (Brush)FindResource(active ? "HabitMint" : "HabitMuted");
            row.Action.Content = active ? "창 찾기" : allowed ? "열기" : "로그인 후 열기";
            row.Close.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
            row.Expand.Visibility = folded ? Visibility.Visible : Visibility.Collapsed;
            row.Pin.Content = pinned ? "항상 위 켜짐" : "항상 위";
            row.Pin.Foreground = (Brush)FindResource(pinned ? "HabitMint" : "HabitMuted");
            row.Pin.IsEnabled = allowed;
            AutomationProperties.SetName(row.Pin, name + (pinned ? " 항상 위 켜짐 · 끄기" : " 항상 위 켜기"));
            row.Settings.IsEnabled = allowed;
            AutomationProperties.SetName(row.Item, name + " · " + row.Status.Text + (warning == null ? "" : " · " + warning));
            AutomationProperties.SetName(row.Action, name + " " + row.Action.Content);
            AutomationProperties.SetName(row.Close, name + " 닫기");
            AutomationProperties.SetName(row.Expand, name + " 펼치기");
            AutomationProperties.SetName(row.Settings, name + " 설정");
            AutomationProperties.SetName(row.Recovery, warning == null ? "" : name + " · " + warning + " · 복구 열기");
        }
        var ordered = new List<ListBoxItem>();
        foreach (var (category, group) in groups)
        {
            if (group.Count == 0) continue;
            var heading = headings[category];
            heading.Visibility = group.Any(item => item.Visibility == Visibility.Visible) ? Visibility.Visible : Visibility.Collapsed;
            ordered.Add(heading);
            ordered.AddRange(group);
        }
        if (!list.Items.Cast<ListBoxItem>().SequenceEqual(ordered))
        {
            var selected = list.SelectedItem;
            list.Items.Clear();
            foreach (var item in ordered) list.Items.Add(item);
            list.SelectedItem = selected;
        }
        var filtered = fullScreenFilter != null || openOnly.IsChecked == true || query.Length > 0;
        var tools = entries.Count(entry => WidgetEntry.All.Contains(entry) && canOpen(entry));
        count.Text = query.Length > 0 ? $"검색 결과 {visible}개" : filtered ? $"표시 중 {visible}개" : $"사용 가능한 도구 {tools}개 · 열린 창 {opened}개";
        empty.Text = openOnly.IsChecked == true ? "조건에 맞는 열린 위젯이 없습니다."
            : filtered ? "조건에 맞는 도구가 없습니다." : "사용할 위젯을 불러오는 중입니다.";
        empty.Visibility = visible == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (list.SelectedItem is not ListBoxItem { Visibility: Visibility.Visible, Tag: WidgetEntry })
            list.SelectedItem = rows.Values.FirstOrDefault(row => row.Item.Visibility == Visibility.Visible)?.Item;
    }
}
