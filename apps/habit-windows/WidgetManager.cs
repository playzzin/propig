using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;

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
    private readonly Dictionary<WidgetEntry, (ListBoxItem Item, TextBlock Status, Button Action, Button Close, Button Pin, Button Settings)> rows = new();
    private readonly Dictionary<string, ListBoxItem> headings = new();
    private readonly Dictionary<ProPigWindow, ListBoxItem> openMemos = new();
    private readonly ListBoxItem memoHeading;

    internal WidgetManager(Func<IEnumerable<WidgetEntry>> available, Func<WidgetEntry, bool> isOpen,
        Func<WidgetEntry, bool> canOpen, Action<WidgetEntry> activate, Action<WidgetEntry> close,
        Func<WidgetEntry, bool> isPinned, Action<WidgetEntry> pin, Action<WidgetEntry> configure)
    {
        this.available = available;
        this.isOpen = isOpen;
        this.canOpen = canOpen;
        this.activate = activate;
        this.close = close;
        this.isPinned = isPinned;
        this.pin = pin;
        this.configure = configure;
        memoHeading = MakeHeading("열린 개별 메모");
        AutomationProperties.SetName(list, "위젯과 전체 화면 도구");
        list.ItemContainerStyle = (Style)FindResource("WidgetManagerRow");
        list.Resources.Add(typeof(System.Windows.Controls.Primitives.ScrollBar), FindResource("HabitScrollBar"));
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        list.Margin = new Thickness(6, 0, 6, 8);
        list.MouseDoubleClick += (_, e) =>
        {
            if (e.ChangedButton != MouseButton.Left || e.OriginalSource is not DependencyObject source ||
                ItemsControl.ContainerFromElement(list, source) is not ListBoxItem { Tag: not null } row) return;
            for (var element = source; element != null && element != row; element = VisualTreeHelper.GetParent(element))
                if (element is Button) return;
            e.Handled = true;
            ActivateRow(row);
        };
        list.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter || e.OriginalSource is Button || list.SelectedItem is not ListBoxItem { Tag: not null } row) return;
            e.Handled = true;
            ActivateRow(row);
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
        var header = new StackPanel { Margin = new Thickness(16, 12, 16, 4), Children = { label, search, categories, filters } };
        DockPanel.SetDock(header, Dock.Top);
        Children.Add(header);
        Children.Add(new Grid { Children = { list, empty } });
        Refresh();
    }

    private void ActivateRow(ListBoxItem row)
    {
        if (row.Tag is WidgetEntry entry) activate(entry);
        else if (row.Tag is Action findMemo) findMemo();
    }

    private ListBoxItem MakeHeading(string label) => new() { Focusable = false, IsEnabled = false, IsHitTestVisible = false,
        Content = new TextBlock { Text = label, Foreground = (Brush)FindResource("HabitMuted"), FontSize = 13,
            FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 5, 0, 0) } };

    internal void TrackMemo(ProPigWindow window, Func<bool> isCurrent)
    {
        void Find()
        {
            if (isCurrent()) window.RevealWidget();
        }
        Binding Label(string format = "{0}") => new(nameof(ProPigWindow.SurfaceName)) { Source = window, StringFormat = format };
        var name = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
            Foreground = (Brush)FindResource("HabitText"), FontSize = 14, FontWeight = FontWeights.SemiBold };
        name.SetBinding(TextBlock.TextProperty, Label());
        var find = new Button { Content = "창 찾기", Style = (Style)FindResource("HabitButton") };
        find.SetBinding(AutomationProperties.NameProperty, Label("{0} 창 찾기"));
        find.Click += (_, _) => Find();
        var closeMemo = new Button { Content = "닫기", Margin = new Thickness(6, 0, 0, 0), Style = find.Style };
        closeMemo.SetBinding(AutomationProperties.NameProperty, Label("{0} 닫기"));
        closeMemo.Click += (_, _) => { if (isCurrent()) window.RequestClose(); };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(6, 0, 0, 0),
            Children = { find, closeMemo } };
        SetDock(actions, Dock.Right);
        var row = new ListBoxItem { Tag = (Action)Find, Content = new DockPanel { Children = { actions, name } } };
        row.SetBinding(AutomationProperties.NameProperty, Label());
        openMemos.Add(window, row);
        window.Closed += (_, _) => { openMemos.Remove(window); Refresh(); };
    }

    private void AddRow(WidgetEntry entry)
    {
        var name = new TextBlock { Text = entry.Label, TextWrapping = TextWrapping.Wrap, Foreground = (Brush)FindResource("HabitText"),
            FontSize = 14, FontWeight = FontWeights.SemiBold };
        var status = new TextBlock { FontSize = 11, Margin = new Thickness(0, 2, 0, 0) };
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { name, status } };
        var action = new Button { MinWidth = 50, Style = (Style)FindResource("HabitButton") };
        action.Click += (_, _) => activate(entry);
        var closeButton = new Button { Content = "닫기", Margin = new Thickness(6, 0, 0, 0), Style = action.Style };
        AutomationProperties.SetName(closeButton, entry.Label + " 닫기");
        closeButton.Click += (_, _) => close(entry);
        var pinButton = new Button { Margin = new Thickness(6, 0, 0, 0), Style = action.Style };
        pinButton.Click += (_, _) => pin(entry);
        var settings = new Button { Content = "설정", Margin = new Thickness(6, 0, 0, 0), Style = action.Style };
        AutomationProperties.SetName(settings, entry.Label + " 설정");
        settings.Click += (_, _) => configure(entry);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(6, 0, 0, 0), Children = { action, closeButton, pinButton, settings } };
        DockPanel.SetDock(buttons, Dock.Right);
        var row = new ListBoxItem { Tag = entry, Content = new DockPanel { Children = { buttons, text } } };
        rows.Add(entry, (row, status, action, closeButton, pinButton, settings));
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
                headings.Add(category, MakeHeading(category));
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
            var allowed = canOpen(entry);
            var pinned = allowed && isPinned(entry);
            if (active) opened++;
            var show = (fullScreenFilter == null || fullScreenFilter == entry.IsFullScreenTool)
                && (openOnly.IsChecked != true || active) && entry.MatchesSearch(query);
            if (show) visible++;
            groups[active ? "열린 위젯" : entry.Category].Add(row.Item);
            row.Item.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            row.Status.Text = active ? "열림" : allowed ? "닫힘" : "로그인 필요";
            row.Status.Foreground = (Brush)FindResource(active ? "HabitMint" : "HabitMuted");
            row.Action.Content = active ? "창 찾기" : allowed ? "열기" : "로그인 후 열기";
            row.Close.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
            row.Pin.Content = pinned ? "항상 위 켜짐" : "항상 위";
            row.Pin.Foreground = (Brush)FindResource(pinned ? "HabitMint" : "HabitMuted");
            row.Pin.IsEnabled = allowed;
            AutomationProperties.SetName(row.Pin, entry.Label + (pinned ? " 항상 위 켜짐 · 끄기" : " 항상 위 켜기"));
            row.Settings.IsEnabled = allowed;
            AutomationProperties.SetName(row.Item, entry.Label + " · " + row.Status.Text);
            AutomationProperties.SetName(row.Action, entry.Label + " " + row.Action.Content);
        }
        var ordered = new List<ListBoxItem>();
        foreach (var (window, row) in openMemos)
        {
            if (fullScreenFilter == true || !WidgetEntry.DetachedMemo.MatchesSearch(query) &&
                !WidgetEntry.SearchText(window.SurfaceName ?? "").Contains(query, StringComparison.OrdinalIgnoreCase) &&
                !WidgetEntry.ForSurface(DesktopSurface.Memo).MatchesSearch(query)) continue;
            ordered.Add(row);
        }
        if (ordered.Count > 0)
        {
            ((TextBlock)memoHeading.Content).Text = $"열린 개별 메모 {ordered.Count}개";
            visible += ordered.Count;
            ordered.Insert(0, memoHeading);
        }
        opened += openMemos.Count;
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
        var total = entries.Length + openMemos.Count;
        count.Text = filtered ? $"표시 {visible}개 · 전체 {total}개" : $"전체 {total}개 · 열림 {opened}개";
        empty.Text = openOnly.IsChecked == true ? "조건에 맞는 열린 위젯이 없습니다."
            : filtered ? "조건에 맞는 도구가 없습니다." : "사용할 위젯을 불러오는 중입니다.";
        empty.Visibility = visible == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (list.SelectedItem is not ListBoxItem { Visibility: Visibility.Visible, Tag: not null })
            list.SelectedItem = ordered.FirstOrDefault(item => item.Visibility == Visibility.Visible && item.Tag != null);
    }
}
