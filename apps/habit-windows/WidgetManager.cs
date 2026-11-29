using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace ProPig.Habits;

internal sealed record WidgetEntry(string Id, string Label, DesktopSurface? Surface, string? MenuPath = null)
{
    internal static readonly WidgetEntry Habit = new("habit", "오늘 습관", null);
    internal static readonly WidgetEntry[] All = [
        new("todo", "할일 일정표", DesktopSurface.Todo),
        new("bucket", "버킷리스트", DesktopSurface.Bucket, "/bucket-list"),
        new("memo", "메모장", DesktopSurface.Memo),
        Habit,
        new("todo-planner", "할일 일정표 전체 보기", DesktopSurface.TodoPlanner, "/todo-list"),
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
    internal string Category => Surface switch
    {
        null or DesktopSurface.Memo or DesktopSurface.MemoWorkspace or DesktopSurface.StickyNotes or
            DesktopSurface.Todo or DesktopSurface.TodoPlanner or DesktopSurface.Bucket or DesktopSurface.HabitDaily or
            DesktopSurface.HabitStats or DesktopSurface.HabitManage or DesktopSurface.HabitManual => "생활",
        DesktopSurface surface when PcWidgetWindows.PanelId(surface) != null => "PC·정보",
        _ => "도구"
    };
    internal static WidgetEntry? ById(string? id) => All.FirstOrDefault(entry => entry.Id == id);
    internal static WidgetEntry ForSurface(DesktopSurface surface) => All.First(entry => entry.Surface == surface);
    internal bool CanOpen(string? uid) => uid != null || Surface is DesktopSurface.Clock or DesktopSurface.Calendar or DesktopSurface.Market;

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
    private string? category;
    private readonly Func<IEnumerable<WidgetEntry>> available;
    private readonly Func<WidgetEntry, bool> isOpen;
    private readonly Action<WidgetEntry> toggle;
    private readonly Action<WidgetEntry> configure;
    private readonly Dictionary<WidgetEntry, (ListBoxItem Item, TextBlock Status, Button Toggle)> rows = new();

    internal WidgetManager(Func<IEnumerable<WidgetEntry>> available, Func<WidgetEntry, bool> isOpen,
        Action<WidgetEntry> toggle, Action<WidgetEntry> configure)
    {
        this.available = available;
        this.isOpen = isOpen;
        this.toggle = toggle;
        this.configure = configure;
        AutomationProperties.SetName(list, "바탕화면 위젯");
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
            toggle(entry);
        };
        list.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter || e.OriginalSource is Button || list.SelectedItem is not ListBoxItem { Tag: WidgetEntry entry }) return;
            e.Handled = true;
            toggle(entry);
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
        AutomationProperties.SetName(categories, "위젯 분류");
        foreach (var option in new[] { "전체", "생활", "PC·정보", "도구" })
        {
            var choice = new RadioButton { Content = option, IsChecked = option == "전체", GroupName = "WidgetCategory",
                Style = (Style)FindResource("WidgetChoice") };
            choice.Click += (_, _) =>
            {
                category = option == "전체" ? null : option;
                Refresh();
            };
            categories.Children.Add(choice);
        }
        var filters = new DockPanel { Margin = new Thickness(0, 4, 0, 0), Children = { openOnly, count } };
        var header = new StackPanel { Margin = new Thickness(16, 12, 16, 4), Children = { label, search, categories, filters } };
        DockPanel.SetDock(header, Dock.Top);
        Children.Add(header);
        Children.Add(new Grid { Children = { list, empty } });
        Refresh();
    }

    private void AddRow(WidgetEntry entry)
    {
        var name = new TextBlock { Text = entry.Label, TextWrapping = TextWrapping.Wrap, Foreground = (Brush)FindResource("HabitText"),
            FontSize = 14, FontWeight = FontWeights.SemiBold };
        var status = new TextBlock { FontSize = 11, Margin = new Thickness(0, 2, 0, 0) };
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { name, status } };
        var action = new Button { MinWidth = 50, Style = (Style)FindResource("HabitButton") };
        action.Click += (_, _) => toggle(entry);
        var settings = new Button { Content = "설정", Margin = new Thickness(6, 0, 0, 0), Style = action.Style };
        AutomationProperties.SetName(settings, entry.Label + " 설정");
        settings.ToolTip = "크기, 내용 배율, 표시 항목을 바꿉니다.";
        settings.Click += (_, _) => configure(entry);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(6, 0, 0, 0), Children = { action, settings } };
        DockPanel.SetDock(buttons, Dock.Right);
        var row = new ListBoxItem { Tag = entry, Content = new DockPanel { Children = { buttons, text } } };
        rows.Add(entry, (row, status, action));
        list.Items.Add(row);
    }

    internal void Refresh()
    {
        var entries = available().ToArray();
        if (!entries.SequenceEqual(rows.Keys))
        {
            rows.Clear();
            list.Items.Clear();
            foreach (var entry in entries) AddRow(entry);
        }
        static string SearchText(string value) => string.Concat(value.Where(c => !char.IsWhiteSpace(c)));
        var query = SearchText(search.Text);
        var opened = 0;
        var visible = 0;
        foreach (var (entry, row) in rows)
        {
            var active = isOpen(entry);
            if (active) opened++;
            var show = (category == null || category == entry.Category) && (openOnly.IsChecked != true || active) &&
                SearchText(entry.Label).Contains(query, StringComparison.CurrentCultureIgnoreCase);
            if (show) visible++;
            row.Item.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            row.Status.Text = active ? "열림" : "닫힘";
            row.Status.Foreground = (Brush)FindResource(active ? "HabitMint" : "HabitMuted");
            row.Toggle.Content = active ? "닫기" : "열기";
            AutomationProperties.SetName(row.Item, entry.Label + " · " + row.Status.Text);
            AutomationProperties.SetName(row.Toggle, entry.Label + " " + row.Toggle.Content);
        }
        var filtered = query.Length > 0 || category != null || openOnly.IsChecked == true;
        count.Text = filtered ? $"표시 {visible}개 · 전체 {entries.Length}개" : $"전체 {entries.Length}개 · 열림 {opened}개";
        empty.Text = openOnly.IsChecked == true ? "조건에 맞는 열린 위젯이 없습니다."
            : filtered ? "조건에 맞는 위젯이 없습니다." : "사용할 위젯을 불러오는 중입니다.";
        empty.Visibility = visible == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (list.SelectedItem is not ListBoxItem { Visibility: Visibility.Visible })
            list.SelectedItem = rows.Values.FirstOrDefault(row => row.Item.Visibility == Visibility.Visible).Item;
    }
}
