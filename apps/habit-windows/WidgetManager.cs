using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace ProPig.Habits;

internal sealed record WidgetEntry(string Id, string Label, DesktopSurface? Surface, string? MenuPath = null, string? HabitView = null)
{
    // 기록·통계·관리·설명서는 습관 트래커 창 하나 안의 보기다. 창과 배치 키는 habit-daily 하나다.
    internal static readonly WidgetEntry HabitTracker = new("habit-daily", "습관 트래커", DesktopSurface.HabitDaily, "/habit-tracker");
    // Former separate habit windows. Deep links, saved layouts, presets and older device requests can still name these
    // IDs and paths; they resolve to the one habit window on that view. Views match HabitView in HabitTrackerApp.tsx.
    internal static readonly (string Id, string View, string Path)[] HabitViews =
    [
        ("habit-stats", "stats", "/habit-tracker/stats"),
        ("habit-manage", "manage", "/habit-tracker/manage"),
        ("habit-manual", "manual", "/habit-tracker/manual"),
    ];
    internal const string LegacyTodayHabitId = "habit";
    internal const string RetiredBucketId = "bucket";
    internal const string LegacyCalendarId = "calendar";
    internal const string RetiredDockId = "dock";
    internal static readonly WidgetEntry QuickLauncher = new("quick-launcher", "그뚠 런처", DesktopSurface.QuickLauncher);
    internal static bool IsRemovedWidgetId(string? id) => id is "todo" or "memo" or RetiredDockId;
    internal static bool IsRetiredWidgetId(string? id) => id is RetiredBucketId or LegacyCalendarId || IsRemovedWidgetId(id);
    internal static bool IsLegacyHabitId(string? id) => id == LegacyTodayHabitId || HabitViews.Any(view => view.Id == id);
    internal static bool IsHabitView(string? view) => view == "daily" || HabitViews.Any(item => item.View == view);
    internal WidgetEntry Canonical => HabitView == null ? this : this with { HabitView = null };
    private static WidgetEntry? LegacyHabit(Func<(string Id, string View, string Path), bool> match) =>
        HabitViews.Where(match).Select(view => HabitTracker with { HabitView = view.View }).FirstOrDefault();
    internal static readonly WidgetEntry DetachedMemo = new("memo-note", "개별 메모", DesktopSurface.Memo);
    // The name inside window titles. Stream Dock workspace restore finds windows by title, so the main deck
    // keeps 그뚠xl there although people see 그뚠뎃 everywhere else.
    internal string WindowName => Id == "geuttun-xl" ? "그뚠xl" : Label;
    internal bool IsMemoInstance => Id.StartsWith("memo/", StringComparison.Ordinal);
    internal string OpenActionLabel(bool open, bool hidden) =>
        Label + (hidden ? " · 숨김 · 다시 표시" : open ? " · 창 찾기" : " · 열기");
    internal static readonly WidgetEntry[] All = [
        new("todo-planner", "할 일 일정표 전체 보기", DesktopSurface.TodoPlanner, "/todo-list"),
        new("memo-workspace", "메모장 전체 보기", DesktopSurface.MemoWorkspace, "/propig/memos"),
        new("sticky-notes", "스티커 메모", DesktopSurface.StickyNotes, "/sticky-notes"),
        HabitTracker,
        QuickLauncher,
        .. PcWidgetWindows.Panels.Select(panel => new WidgetEntry(panel.Id, panel.Label, panel.Surface,
            panel.Surface == DesktopSurface.Market ? "/propig/market" : null)),
        new("calculator", "계산기", DesktopSurface.Calculator, "/propig/calculator"),
        new("bookmarks", "스마트 북마크", DesktopSurface.Bookmarks, "/bookmarks"),
        new("dashboard", "대시보드", DesktopSurface.Dashboard, "/propig"),
        new("store", "상점", DesktopSurface.Store, "/propig/store"),
        new("guide", "기기별 위젯 안내", DesktopSurface.Guide, "/propig/about"),
    ];

    // 대시보드·상점·안내는 메인 창 왼쪽 메뉴에 있는 화면이라 따로 위젯 창을 띄우지 않는다. 예전 배치·프리셋·링크가
    // 이 ID를 가리켜도 읽을 수 있도록 목록에는 남기고, 열면 메인 창을 보여 준다(HabitApp.OpenManagedWidget).
    internal static readonly string[] MainWindowScreenIds = ["dashboard", "store", "guide"];
    internal bool OpensInMainWindow => MainWindowScreenIds.Contains(Id);
    /// <summary>위젯 관리·트레이·메뉴에 보이고 다시 열리는 창. 메인 창 화면은 빠진다.</summary>
    internal static IEnumerable<WidgetEntry> Listed => DesktopWidgetCatalog.Windows.Listed;

    internal bool UsesMenuPage => MenuPath != null && Surface != DesktopSurface.Market;
    internal bool HasOfflineRecords => Surface is DesktopSurface.MemoWorkspace or DesktopSurface.TodoPlanner;
    internal bool OpensCompactRecords(DesktopWidgetPlacement placement, string? account) =>
        HasOfflineRecords && (account == null || (placement.Window.CompactRecords ?? placement.Width is > 0 and <= 480));
    internal bool IsFullScreenTool => UsesMenuPage;
    internal string Category => IsFullScreenTool ? "앱 창 · 메모장, 할 일, 습관 같은 큰 화면"
        : "바탕화면 위젯 · PC와 생활 정보";

    internal static string SearchText(string value) => string.Concat(value.Where(c => !char.IsWhiteSpace(c)));

    internal bool MatchesSearch(string query) =>
        SearchText(Label).Contains(query, StringComparison.OrdinalIgnoreCase) || (Id switch
        {
            "system" => new[] { "메인보드", "마더보드", "Motherboard", "메모리", "RAM", "램", "CPU", "GPU", "온도" },
            "clock" => ["시계날씨", "월간달력", "날씨예보"],
            "quick-launcher" => ["빠른실행", "그룹실행", "앱런처", "launcher"],
            "geuttun-xl" => ["그뚠XL", "그뚠엑스엘", "스트림독", "스트림덱", "MiraBox XL", "미라박스XL", "미라박스엑스엘"],
            "market" => ["국내증시", "해외증시", "국내주식", "해외주식", "가상자산"],
            "habit-daily" => ["습관기록", "습관통계", "습관관리", "습관사용설명서"],
            _ => []
        }).Any(alias => alias.Contains(query, StringComparison.OrdinalIgnoreCase));

    internal static string? CurrentId(string? id) => id switch
    {
        LegacyCalendarId => "clock",
        "todo" => "todo-planner",
        "memo" => "memo-workspace",
        _ => GeuttunDeckRoutes.CurrentId(id)
    };
    internal static WidgetEntry? ById(string? id) => id == LegacyTodayHabitId ? HabitTracker with { HabitView = "daily" } :
        All.FirstOrDefault(entry => entry.Id == CurrentId(id)) ?? LegacyHabit(view => view.Id == id);
    internal static WidgetEntry ForSurface(DesktopSurface surface) => All.First(entry => entry.Surface == (surface switch
    {
        DesktopSurface.Calendar => DesktopSurface.Clock,
        DesktopSurface.Todo => DesktopSurface.TodoPlanner,
        DesktopSurface.Memo => DesktopSurface.MemoWorkspace,
        _ => surface
    }));
    internal bool CanOpen(string? uid) => uid != null || LocalPcWidgetView.Supports(Surface) || GeuttunDeckRoutes.IsDeck(Surface) ||
        Id == HabitTracker.Id && HabitView is null or "daily" ||
        HasOfflineRecords || Surface is DesktopSurface.Market or DesktopSurface.Memo or DesktopSurface.QuickLauncher or DesktopSurface.Calculator;

    internal static WidgetEntry? ForMenu(string path, string? pcPanel = null)
    {
        path = path.TrimEnd('/');
        if (path == "/propig/pc-widgets")
        {
            if (GeuttunDeckRoutes.IsRetired(pcPanel) || pcPanel == RetiredDockId) return null;
            var panel = PcWidgetWindows.Panels.FirstOrDefault(panel => panel.Id == CurrentId(pcPanel));
            return ForSurface(panel.Id == null ? DesktopSurface.System : panel.Surface);
        }
        if (path == "/shop") path = "/propig";
        return All.FirstOrDefault(entry => entry.MenuPath == path) ?? LegacyHabit(view => view.Path == path);
    }

    // An explicit link from a menu page asks for that page. The habit tracker path names the 기록 view, so it switches
    // an open habit window back from 통계/관리/설명서; finding the window from the tray or the widget list (ById) keeps
    // whatever view it shows.
    internal static WidgetEntry? ForMenuLink(string path) =>
        ForMenu(path) is { } entry && entry == HabitTracker ? entry with { HabitView = "daily" } : ForMenu(path);

    // Copies the first usable legacy habit window value to the single habit window when it has none. Legacy keys stay
    // so an older build that shares the file still reads its own windows.
    internal static bool MergeLegacyHabitWindows<T>(Dictionary<string, T>? values, Func<T, bool> usable) where T : class
    {
        if (values == null || values.GetValueOrDefault(HabitTracker.Id) is { } current && usable(current)) return false;
        var legacy = LegacyHabitValues(values).FirstOrDefault(usable);
        if (legacy == null) return false;
        // A copy, so later changes to the habit window do not move the legacy entry with it.
        values[HabitTracker.Id] = System.Text.Json.JsonSerializer.Deserialize<T>(System.Text.Json.JsonSerializer.Serialize(legacy))!;
        return true;
    }

    private static IEnumerable<T> LegacyHabitValues<T>(Dictionary<string, T> values) where T : class =>
        HabitViews.Select(view => view.Id).Prepend(LegacyTodayHabitId)
            .Select(id => values.GetValueOrDefault(id)).OfType<T>();

    internal static bool HasConfiguredHabitPlacement(DesktopWidgetPlacement? placement) =>
        placement != null &&
        (placement.Left != null || placement.Top != null || placement.Width != null || placement.Height != null ||
         placement.MonitorAnchor != null || placement.ControlAbsolute != null || placement.ControlTheme != null ||
         placement.ScalePercent != 100 || placement.HiddenParts?.Count > 0 ||
         placement.Window != null && placement.Window != new WidgetWindowOptions());

    // Options can be set before a window is opened. Keep the tracker's own settings and fill missing geometry
    // independently: each saved axis of the habit window (position, width, height) is kept, and only a missing axis
    // comes from a former window. A former window that has the whole rectangle is preferred, so the filled axes come
    // from one saved rectangle where possible (restore still fits the result into the work area). Legacy entries stay
    // available to older builds.
    internal static bool MergeLegacyHabitPlacements(Dictionary<string, DesktopWidgetPlacement>? values)
    {
        if (values == null) return false;
        var legacy = LegacyHabitValues(values).Where(HasConfiguredHabitPlacement).ToArray();
        if (legacy.Length == 0) return false;
        var changed = false;
        if (values.GetValueOrDefault(HabitTracker.Id) is not { } current || !HasConfiguredHabitPlacement(current))
        {
            // A copy, so later changes to the habit window do not move the legacy entry with it.
            current = System.Text.Json.JsonSerializer.Deserialize<DesktopWidgetPlacement>(
                System.Text.Json.JsonSerializer.Serialize(legacy[0]))!;
            current.Left = current.Top = current.Width = current.Height = null;
            current.MonitorAnchor = null;
            current.ControlAbsolute = null;
            values[HabitTracker.Id] = current;
            changed = true;
        }
        static bool Positioned(DesktopWidgetPlacement placement) => placement.MonitorAnchor is { IsValid: true } ||
            placement.Left is double x && double.IsFinite(x) && placement.Top is double y && double.IsFinite(y);
        static bool ValidDimension(double? dimension) => dimension is double length && length > 0 && double.IsFinite(length);
        static bool Complete(DesktopWidgetPlacement placement) =>
            Positioned(placement) && ValidDimension(placement.Width) && ValidDimension(placement.Height);
        // Former windows with a whole rectangle first, then the rest in their saved order.
        var donors = legacy.Where(Complete).Concat(legacy.Where(placement => !Complete(placement))).ToArray();
        var positionDonor = Positioned(current) ? null : donors.FirstOrDefault(Positioned);
        var widthDonor = ValidDimension(current.Width) ? null : donors.FirstOrDefault(placement => ValidDimension(placement.Width));
        var heightDonor = ValidDimension(current.Height) ? null : donors.FirstOrDefault(placement => ValidDimension(placement.Height));
        if (positionDonor != null)
        {
            (current.Left, current.Top) = (positionDonor.Left, positionDonor.Top);
            current.MonitorAnchor = positionDonor.MonitorAnchor;
        }
        if (widthDonor != null) current.Width = widthDonor.Width;
        if (heightDonor != null) current.Height = heightDonor.Height;
        if (positionDonor == null && widthDonor == null && heightDonor == null) return changed;
        // An absolute control rectangle is valid only for the full geometry it was saved with.
        current.ControlAbsolute = positionDonor == widthDonor && positionDonor == heightDonor ? positionDonor?.ControlAbsolute : null;
        return true;
    }

    internal static WidgetEntry? FromDashboardUrl(string? source)
    {
        if (!Uri.TryCreate(source, UriKind.Absolute, out var uri) ||
            uri.GetLeftPart(UriPartial.Authority) != FirebaseHabits.WebOrigin) return null;
        return ForMenu(uri.AbsolutePath, System.Web.HttpUtility.ParseQueryString(uri.Query).Get("panel"));
    }

    internal static IEnumerable<WidgetEntry> ToRestore(WidgetSelection choices, string? uid) =>
        DesktopWidgetCatalog.Windows.ToRestore(choices, uid);

    internal void SetOpen(WidgetSelection choices, string? uid, bool open)
    {
        if (CanOpen(uid)) choices.SetOpen(Id, uid, open);
    }
}

internal sealed partial class WidgetManager : DockPanel
{
    private readonly bool compact;
    private readonly ListBox list = new() { BorderThickness = new Thickness(0), Background = Brushes.Transparent };
    private readonly TextBox search = new();
    private readonly TextBlock title = new() { FontSize = 24, FontWeight = FontWeights.SemiBold,
        VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
    private readonly Button add = new() { Content = "+ 위젯 추가" };
    private readonly RadioButton home = new() { Content = "내 위젯", GroupName = "WidgetView", IsChecked = true };
    private readonly RadioButton catalog = new() { Content = "바탕화면 위젯", GroupName = "WidgetView" };
    private readonly RadioButton webTools = new() { Content = "앱 창", GroupName = "WidgetView" };
    private readonly CheckBox openOnly = new() { Content = "열린 위젯만", Style = (Style)Application.Current.FindResource("HabitOption") };
    private readonly TextBlock count = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock empty = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(15) };
    private readonly Button moreActions = new() { Content = "더 보기 ▾" };
    private readonly MenuItem presets = new() { Header = "위젯 조합" };
    private readonly MenuItem savedLayouts = new() { Header = "저장한 배치…" };
    private readonly ContentControl appearance = new() { Visibility = Visibility.Collapsed,
        HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
    private readonly Expander starter = new() { Header = "예시 배치로 시작하기", Visibility = Visibility.Collapsed,
        Margin = new Thickness(16, 0, 16, 4) };
    private readonly TextBlock desktopStatus = new() { TextWrapping = TextWrapping.Wrap, FontSize = 13, FontWeight = FontWeights.SemiBold };
    private readonly Func<IEnumerable<WidgetEntry>> available;
    private readonly Func<WidgetEntry, bool> isOpen;
    private readonly Func<WidgetEntry, bool> isHidden;
    private readonly Func<WidgetEntry, bool> canOpen;
    private readonly Action<WidgetEntry> activate;
    private readonly Action<WidgetEntry> close;
    private readonly Func<WidgetEntry, bool> isPinned;
    private readonly Action<WidgetEntry> pin;
    private readonly Action<WidgetEntry> configure;
    private readonly Func<WidgetEntry, bool> isCollapsed;
    private readonly Action<WidgetEntry> expand;
    private const string OpenMemoGroup = "개별 메모";
    private const string ActiveGroup = "위젯 창";
    private const string StarterGroup = "추천 위젯";
    private readonly MenuItem groupFold = new();
    private readonly Button groupVisibility = new();
    private readonly Func<(string Label, bool Enabled)> groupFoldAction;
    private readonly Func<(string Label, bool Enabled, string Help)> groupVisibilityAction;
    private readonly Func<WidgetEntry, string> displayName;
    private readonly Func<WidgetEntry, (string Label, string Detail)?> location;
    private readonly Func<WidgetEntry, string?> storageWarning;
    private readonly Action<WidgetEntry> openRecovery;
    private readonly Dictionary<WidgetEntry, (ListBoxItem Item, TextBlock Name, TextBlock Status, Border Chip, TextBlock Location, Button Action,
        Button Expand, Button Close, Button More, MenuItem Pin, MenuItem Settings, Button Gear, Button Recovery)> rows = new();
    private readonly Dictionary<string, ListBoxItem> headings = new();
    private readonly Button editLayout = new() { Content = "배치 편집" };
    private readonly Button finishLayout = new() { Content = "배치 완료" };
    private readonly Button cancelLayout = new() { Content = "취소" };
    private readonly TextBlock layoutHint = new() { Text = "제목줄을 끌어 이동하고 모서리로 크기를 조절하세요.", TextWrapping = TextWrapping.Wrap };
    private readonly ContentControl closeNotice = new() { Visibility = Visibility.Collapsed,
        HorizontalContentAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 4, 0, 4) };
    private readonly DispatcherTimer noticeTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private int noticeSecondsLeft;
    private Action? dismissNotice;
    private bool editingLayout;
    private readonly FrameworkElement results;
    private readonly WrapPanel views;
    private readonly ScrollViewer header;
    private readonly ContextMenu managerMenu;
    private MenuItem? applicationMenu;

    internal WidgetManager(Func<IEnumerable<WidgetEntry>> available, Func<WidgetEntry, bool> isOpen, Func<WidgetEntry, bool> isHidden,
        Func<WidgetEntry, bool> canOpen, Action<WidgetEntry> activate, Action<WidgetEntry> close,
        Func<WidgetEntry, bool> isPinned, Action<WidgetEntry> pin, Action<WidgetEntry> configure,
        Func<WidgetEntry, bool> isCollapsed, Action<WidgetEntry> expand, Action beginEdit, Action<bool> finishEdit, Func<WidgetEntry, string> displayName,
        Func<WidgetEntry, (string Label, string Detail)?> location, Func<WidgetEntry, string?> storageWarning, Action<WidgetEntry> openRecovery,
        Func<(string Label, bool Enabled)> groupFoldAction, Action toggleGroupFold,
        Func<(string Label, bool Enabled, string Help)> groupVisibilityAction, Action toggleGroupVisibility,
        Action showSavedLayouts, Action<bool> applyPreset, FrameworkElement appearanceOptions, bool compact = false)
    {
        this.compact = compact;
        this.available = available;
        this.isOpen = isOpen;
        this.isHidden = isHidden;
        this.canOpen = canOpen;
        this.activate = activate;
        this.close = close;
        this.isPinned = isPinned;
        this.pin = pin;
        this.configure = configure;
        this.isCollapsed = isCollapsed;
        this.expand = expand;
        this.displayName = displayName;
        this.location = location;
        this.storageWarning = storageWarning;
        this.openRecovery = openRecovery;
        this.groupFoldAction = groupFoldAction;
        this.groupVisibilityAction = groupVisibilityAction;
        closeNotice.IsVisibleChanged += (_, _) => noticeTimer.IsEnabled = closeNotice.IsVisible;
        noticeTimer.Tick += (_, _) =>
        {
            if (Window.GetWindow(this)?.IsActive == true && !closeNotice.IsMouseOver &&
                !closeNotice.IsKeyboardFocusWithin && --noticeSecondsLeft <= 0) dismissNotice?.Invoke();
        };
        AutomationProperties.SetName(list, compact ? "그뚠뎃과 그뚠 런처" : "위젯과 앱 창");
        AutomationProperties.SetLiveSetting(desktopStatus, AutomationLiveSetting.Polite);
        desktopStatus.SetResourceReference(TextBlock.ForegroundProperty, "HabitText");
        list.ItemContainerStyle = (Style)FindResource("WidgetManagerRow");
        list.Resources.Add(typeof(System.Windows.Controls.Primitives.ScrollBar), FindResource("HabitScrollBar"));
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        KeyboardNavigation.SetTabNavigation(list, KeyboardNavigationMode.Continue);
        list.Margin = new Thickness(16, 0, 16, 8);
        list.MouseDoubleClick += (_, e) =>
        {
            if (e.ChangedButton != MouseButton.Left || e.OriginalSource is not DependencyObject source ||
                ItemsControl.ContainerFromElement(list, source) is not ListBoxItem { Tag: WidgetEntry entry } row) return;
            for (var element = source; element != null && element != row; element = element is FrameworkContentElement content
                ? content.Parent : VisualTreeHelper.GetParent(element))
                if (element is Button) return;
            e.Handled = true;
            TryRowAction(row);
        };
        list.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.None || e.OriginalSource is not DependencyObject source ||
                IsTextEntry(source) || Ancestor<System.Windows.Controls.Primitives.ButtonBase>(source) != null ||
                ResultAt(source) is not { } row) return;
            e.Handled = true;
            if (!e.IsRepeat) TryRowAction(row);
        };
        title.SetResourceReference(TextBlock.ForegroundProperty, "HabitText");
        AutomationProperties.SetHeadingLevel(title, AutomationHeadingLevel.Level1);
        add.Style = (Style)FindResource("HabitPrimaryButton");
        AutomationProperties.SetName(add, "위젯 추가");
        add.VerticalAlignment = VerticalAlignment.Center;
        add.Margin = new Thickness(10, 0, 0, 0);
        add.Click += (_, _) =>
        {
            catalog.IsChecked = true;
            openOnly.IsChecked = false;
            search.Clear();
            Refresh();
            search.Focus();
        };
        SetDock(add, Dock.Right);
        search.Style = (Style)FindResource("WidgetManagerSearch");
        search.TextChanged += (_, _) => RefreshResults(selectFirst: true);
        var label = new Label { Content = "검색 (Ctrl+F)", Target = search, VerticalAlignment = VerticalAlignment.Center,
            Padding = new Thickness(0, 0, 8, 0) };
        label.SetResourceReference(Control.ForegroundProperty, "HabitMuted");
        AutomationProperties.SetLabeledBy(search, label);
        var searchRow = new DockPanel { Margin = new Thickness(0, 5, 0, 0), Children = { label, search } };
        openOnly.Click += (_, _) => RefreshResults(selectFirst: true);
        openOnly.Style = (Style)FindResource("WidgetManagerFilter");
        count.SetResourceReference(TextBlock.ForegroundProperty, "HabitMuted");
        empty.SetResourceReference(TextBlock.ForegroundProperty, "HabitMuted");
        views = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
        foreach (var view in new[] { home, catalog, webTools })
        {
            view.Style = (Style)FindResource("WidgetChoice");
            view.Checked += (_, _) =>
            {
                searchAcrossGroups = false;
                RefreshResults(selectFirst: true);
            };
            views.Children.Add(view);
        }
        foreach (var (title, monitoring) in new[] { ("코딩 모드 · 메모, 할 일, 시계", false), ("모니터링 모드 · 시스템, 시계", true) })
        {
            var item = new MenuItem { Header = title };
            item.Click += (_, _) => applyPreset(monitoring);
            presets.Items.Add(item);
        }
        presets.ToolTip = "선택한 조합을 이 화면에 배치합니다. 잠긴 위젯은 기존 자리에 둡니다.";
        savedLayouts.Click += (_, _) => showSavedLayouts();
        savedLayouts.ToolTip = "현재 배치를 저장하거나 저장한 배치를 불러옵니다.";
        var appearanceItem = new MenuItem { Header = "테마·글꼴 설정…" };
        var shortcutItem = new MenuItem { Header = "위젯 단축키" };
        shortcutItem.Click += (_, _) => MessageBox.Show(Window.GetWindow(this), groupVisibilityAction().Help,
            "위젯 단축키", MessageBoxButton.OK, MessageBoxImage.Information);
        AutomationProperties.SetName(moreActions, "위젯 관리 더 보기");
        managerMenu = new ContextMenu { Items = { savedLayouts, presets, groupFold, new Separator(), appearanceItem, shortcutItem } };
        if (compact) managerMenu.Items.Remove(presets);
        AttachMenu(moreActions, managerMenu);
        var filters = new WrapPanel { Margin = new Thickness(0, 4, 0, 0), Children = { openOnly, count, searchScope } };
        var actions = new WrapPanel { Margin = new Thickness(0, 7, 0, 0),
            Children = { editLayout, finishLayout, cancelLayout, groupVisibility, moreActions } };
        foreach (Button button in actions.Children)
        {
            button.Style = (Style)FindResource(button == finishLayout ? "HabitPrimaryButton" : "WidgetManagerButton");
            button.Margin = new Thickness(0, 0, 8, 4);
        }
        editLayout.Click += (_, _) =>
        {
            var hadFocus = editLayout.IsKeyboardFocused;
            beginEdit();
            if (hadFocus && finishLayout.IsVisible) finishLayout.Focus();
        };
        groupFold.Click += (_, _) => toggleGroupFold();
        groupVisibility.Click += (_, _) => toggleGroupVisibility();
        ToolTipService.SetShowOnDisabled(groupVisibility, true);
        finishLayout.Click += (_, _) => EndEdit(true);
        cancelLayout.Click += (_, _) => EndEdit(false);
        AutomationProperties.SetName(cancelLayout, "배치 편집 취소");
        layoutHint.SetResourceReference(TextBlock.ForegroundProperty, "HabitMuted");
        layoutHint.Margin = new Thickness(0, 4, 0, 5);
        ShowLayoutActions(false, false);
        desktopStatus.Margin = new Thickness(0, 4, 0, 0);
        var headerBody = new StackPanel { Margin = new Thickness(16, 12, 16, 5),
            Children = { new DockPanel { Children = { add, title } }, desktopStatus, actions, layoutHint, views, searchRow, filters, searchHint, closeNotice } };
        if (compact)
        {
            headerBody.Children.Remove(searchRow);
            headerBody.Children.Remove(filters);
            headerBody.Children.Remove(searchHint);
        }
        header = new ScrollViewer { Content = headerBody, Focusable = false, Style = (Style)FindResource("HabitScrollViewer") };
        // Keep the list's own viewport available when the window is shorter than its controls.
        SizeChanged += (_, e) => header.MaxHeight = Math.Max(0, e.NewSize.Height - 104);
        SetDock(header, Dock.Top);
        Children.Add(header);
        var back = new Button { Content = "내 위젯으로 돌아가기", Style = (Style)FindResource("WidgetManagerButton"),
            HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(16, 5, 16, 6) };
        SetDock(back, Dock.Top);
        var appearanceScroll = new ScrollViewer { Content = appearanceOptions, Style = (Style)FindResource("HabitScrollViewer") };
        appearance.Content = new DockPanel { Children = { back, appearanceScroll } };
        starter.SetResourceReference(Control.ForegroundProperty, "HabitText");
        Grid.SetRow(starter, 1);
        results = new Grid
        {
            RowDefinitions = { new RowDefinition(), new RowDefinition { Height = GridLength.Auto } },
            Children = { new Grid { Children = { list, empty } }, starter }
        };
        Children.Add(new Grid { Children = { results, appearance } });
        appearanceItem.Click += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Input, () => SetAppearance(true));
        back.Click += (_, _) => SetAppearance(false);
        ConnectNavigation();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Handled || e.Key != Key.Escape || Keyboard.Modifiers != ModifierKeys.None || searchComposing ||
                e.OriginalSource is not DependencyObject source || Ancestor<ComboBox>(source) is { IsDropDownOpen: true }) return;
            if (appearance.IsVisible) SetAppearance(false);
            else if (editingLayout) EndEdit(false);
            else if (search.Text.Length > 0) search.Clear();
            else if (home.IsChecked != true) { ShowHome(); add.Focus(); }
            else return;
            e.Handled = true;
        };
        Refresh();

        void EndEdit(bool commit)
        {
            var hadFocus = IsKeyboardFocusWithin;
            finishEdit(commit);
            if (hadFocus && editLayout.IsVisible && !editLayout.Focus()) search.Focus();
        }

        void SetAppearance(bool show)
        {
            header.Visibility = results.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
            appearance.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (show) back.Focus();
            else moreActions.Focus();
        }
    }

    private static void AttachMenu(Button button, ContextMenu menu)
    {
        button.ContextMenu = menu;
        menu.PlacementTarget = button;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.SetBinding(Control.FontFamilyProperty, new System.Windows.Data.Binding(nameof(FontFamily)) { Source = button });
        button.Click += (_, _) =>
        {
            menu.IsOpen = true;
            menu.Items.OfType<MenuItem>().FirstOrDefault(item => item.IsEnabled && item.Visibility == Visibility.Visible)?.Focus();
        };
    }

    internal void ShowHome()
    {
        header.Visibility = results.Visibility = Visibility.Visible;
        appearance.Visibility = Visibility.Collapsed;
        header.ScrollToTop();
        searchAcrossGroups = false;
        home.IsChecked = true;
        openOnly.IsChecked = false;
        search.Clear();
        Refresh();
    }

    internal void SetApplicationMenu(MenuItem menu)
    {
        if (applicationMenu != null) managerMenu.Items.Remove(applicationMenu);
        managerMenu.Items.Add(applicationMenu = menu);
    }

    internal void SetStarterLayout(FrameworkElement? content)
    {
        starter.Content = content;
        if (content == null) starter.IsExpanded = false;
    }

    internal void ShowLayoutActions(bool editing, bool haveWindows)
    {
        editingLayout = editing;
        editLayout.IsEnabled = haveWindows;
        editLayout.Visibility = editing ? Visibility.Collapsed : Visibility.Visible;
        finishLayout.Visibility = cancelLayout.Visibility = layoutHint.Visibility = editing ? Visibility.Visible : Visibility.Collapsed;
    }

    internal void ShowCloseNotice(string label, Action reopen, Action dismiss, string? warning)
    {
        dismissNotice = dismiss;
        noticeSecondsLeft = 12;
        var title = $"‘{label}’ 창을 닫았어요.";
        var message = new TextBlock { Text = warning == null ? title : $"{title} {warning}", TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center, Foreground = (Brush)FindResource("HabitText") };
        AutomationProperties.SetLiveSetting(message, AutomationLiveSetting.Polite);
        var undo = new Button { Content = "다시 열기", Style = (Style)FindResource("HabitButton") };
        AutomationProperties.SetName(undo, label + " 다시 열기");
        undo.Click += (_, _) => reopen();
        var hide = new Button { Content = "×", ToolTip = "알림 닫기", Margin = new Thickness(4, 0, 0, 0), Style = undo.Style };
        AutomationProperties.SetName(hide, "알림 닫기");
        hide.Click += (_, _) => dismiss();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(6, 0, 0, 0), Children = { undo, hide } };
        SetDock(buttons, Dock.Right);
        closeNotice.Content = new DockPanel { Children = { buttons, message } };
        closeNotice.Visibility = Visibility.Visible;
    }

    internal void ClearCloseNotice()
    {
        noticeTimer.Stop();
        dismissNotice = null;
        closeNotice.Visibility = Visibility.Collapsed;
        closeNotice.Content = null;
    }

    private void AddRow(WidgetEntry entry)
    {
        var name = new TextBlock { Text = entry.Label, FontSize = 14, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0), Style = (Style)FindResource("WidgetManagerRowName") };
        var status = new TextBlock { FontSize = 12, FontWeight = FontWeights.SemiBold };
        var chip = new Border { Child = status, Padding = new Thickness(5, 1, 5, 1),
            CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center };
        chip.SetResourceReference(Border.BorderBrushProperty, "WidgetManagerStatusOutline");
        var identity = new WrapPanel { Children = { name, chip } };
        var position = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0),
            Style = (Style)FindResource("WidgetManagerRowMetadata") };
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { identity, position } };
        var recovery = new Button { Style = (Style)FindResource("WidgetManagerWarningButton"), HorizontalAlignment = HorizontalAlignment.Left,
            Visibility = Visibility.Collapsed, ToolTip = "이 메모의 저장 문제 확인" };
        if (entry.IsMemoInstance)
        {
            recovery.Click += (_, _) => openRecovery(entry);
            text.Children.Add(recovery);
        }
        var action = new Button { MinWidth = 46, Style = (Style)FindResource("WidgetManagerButton") };
        action.Click += (_, _) =>
        {
            if (rows.TryGetValue(entry, out var current) && current.Action == action) TryRowAction(current.Item);
        };
        var menu = new ContextMenu();
        MenuItem MoreAction(string title, Action<WidgetEntry> invoke)
        {
            var item = new MenuItem { Header = title };
            item.Click += (_, _) =>
            {
                // A closed editor can be reopened before a floating context menu loses focus.
                if (rows.TryGetValue(entry, out var current) && current.Action == action) invoke(entry);
            };
            menu.Items.Add(item);
            return item;
        }
        void OpenSettings(WidgetEntry id)
        {
            if (rows.TryGetValue(id, out var current) && current.Action == action) TryRowAction(current.Item, settings: true);
        }
        var settings = MoreAction("설정", OpenSettings);
        settings.InputGestureText = "Alt+Enter";
        var gear = new Button
        {
            Style = action.Style, MinWidth = 30, Padding = new Thickness(5, 3, 5, 3), Margin = new Thickness(3, 0, 0, 2),
            Content = new TextBlock { Text = "\uE713", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
                VerticalAlignment = VerticalAlignment.Center }
        };
        ToolTipService.SetShowOnDisabled(gear, true);
        gear.Click += (_, _) => OpenSettings(entry);
        var pinButton = MoreAction("항상 위", pin);
        var textButton = action.Style;
        var closeButton = new Button { Content = "닫기", Style = textButton, Margin = new Thickness(4, 0, 0, 2) };
        closeButton.Click += (_, _) =>
        {
            if (!rows.TryGetValue(entry, out var current) || current.Close != closeButton) return;
            var hadFocus = closeButton.IsKeyboardFocused;
            close(entry);
            if (!hadFocus || isOpen(entry)) return;
            Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
            {
                if (!IsVisible || Window.GetWindow(this)?.IsActive != true) return;
                if (action.IsVisible) action.Focus();
                else search.Focus();
            }));
        };
        action.Margin = new Thickness(0, 0, 0, 2);
        var more = new Button { Content = "⋯", Margin = new Thickness(2, 0, 0, 2), Style = textButton, ToolTip = "위젯 동작 더 보기" };
        AttachMenu(more, menu);
        var expandButton = new Button { Content = "펼치기", Margin = new Thickness(4, 0, 0, 2), Style = textButton };
        expandButton.Click += (_, _) => expand(entry);
        var buttons = new WrapPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(6, 0, 0, 0), Children = { action, closeButton, expandButton, gear, more } };
        var line = new Grid();
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        buttons.MaxWidth = 150;
        line.SizeChanged += (_, e) => buttons.MaxWidth = Math.Clamp(e.NewSize.Width - 112, 128, 276);
        Grid.SetColumn(buttons, 1);
        line.Children.Add(text);
        line.Children.Add(buttons);
        var row = new ListBoxItem { Tag = entry, Content = line };
        AutomationProperties.SetAutomationId(row, "WidgetManagerRow-" + entry.Id);
        AutomationProperties.SetAutomationId(action, "WidgetManagerOpen-" + entry.Id);
        AutomationProperties.SetAutomationId(closeButton, "WidgetManagerClose-" + entry.Id);
        AutomationProperties.SetAutomationId(gear, "WidgetManagerSettings-" + entry.Id);
        rows.Add(entry, (row, name, status, chip, position, action, expandButton, closeButton, more, pinButton, settings, gear, recovery));
    }

    internal void Refresh() => RefreshResults(selectFirst: false);

    private void RefreshResults(bool selectFirst)
    {
        var entries = available().ToArray();
        if (!entries.SequenceEqual(rows.Keys))
        {
            rows.Clear();
            headings.Clear();
            list.Items.Clear();
            foreach (var category in new[] { OpenMemoGroup, ActiveGroup, StarterGroup }.Concat(entries.Select(entry => entry.Category).Distinct()))
            {
                var heading = new ListBoxItem { Focusable = false, IsEnabled = false, IsHitTestVisible = false,
                    Content = new TextBlock { Text = category, FontSize = 13, TextWrapping = TextWrapping.Wrap,
                        FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 4, 0, 0) } };
                var headingText = (TextBlock)heading.Content;
                headingText.SetResourceReference(TextBlock.ForegroundProperty, "HabitMuted");
                AutomationProperties.SetHeadingLevel(headingText, AutomationHeadingLevel.Level2);
                headings.Add(category, heading);
            }
            foreach (var entry in entries) AddRow(entry);
        }
        var query = WidgetEntry.SearchText(search.Text);
        var browse = !compact && home.IsChecked != true;
        var fullScreenFilter = webTools.IsChecked == true;
        var listing = browse || query.Length > 0;
        title.Text = compact ? "내 프로그램" : browse ? "위젯 추가" : "내 위젯";
        add.Visibility = compact || browse || editingLayout ? Visibility.Collapsed : Visibility.Visible;
        views.Visibility = browse ? Visibility.Visible : Visibility.Collapsed;
        openOnly.Visibility = browse ? Visibility.Visible : Visibility.Collapsed;
        var opened = entries.Count(isOpen);
        var hidden = entries.Count(isHidden);
        var collapsed = entries.Count(entry => isOpen(entry) && !isHidden(entry) && isCollapsed(entry));
        starter.Visibility = !listing && opened == 0 && starter.Content is FrameworkElement { Visibility: Visibility.Visible }
            ? Visibility.Visible : Visibility.Collapsed;
        desktopStatus.Text = $"열림 {opened - hidden - collapsed}개 · 숨김 {hidden}개" + (collapsed == 0 ? "" : $" · 접힘 {collapsed}개");
        var visibility = groupVisibilityAction();
        groupVisibility.Content = visibility.Label;
        groupVisibility.IsEnabled = visibility.Enabled;
        groupVisibility.ToolTip = visibility.Help;
        AutomationProperties.SetHelpText(groupVisibility, visibility.Help);
        groupVisibility.Visibility = opened > 0 ? Visibility.Visible : Visibility.Collapsed;
        var signedIn = canOpen(WidgetEntry.ForSurface(DesktopSurface.Store));
        savedLayouts.IsEnabled = presets.IsEnabled = entries.Length > 0 && !editingLayout;
        (groupFold.Header, groupFold.IsEnabled) = groupFoldAction();
        groupFold.Visibility = opened > 0 ? Visibility.Visible : Visibility.Collapsed;
        var visible = 0;
        var groups = headings.Keys.ToDictionary(category => category, _ => new List<ListBoxItem>());
        foreach (var (entry, row) in rows)
        {
            var active = isOpen(entry);
            var hiddenWindow = active && isHidden(entry);
            var folded = active && isCollapsed(entry);
            var allowed = canOpen(entry);
            var pinned = allowed && isPinned(entry);
            var label = displayName(entry);
            row.Name.Text = label;
            var warning = entry.IsMemoInstance ? storageWarning(entry) : null;
            if (entry.IsMemoInstance)
            {
                row.Recovery.Content = warning;
                row.Recovery.Visibility = warning == null ? Visibility.Collapsed : Visibility.Visible;
                AutomationProperties.SetName(row.Recovery, $"{label} · {warning} · 복구 열기");
            }
            var starter = signedIn ? entry.HasOfflineRecords : entry.Id == "clock";
            var show = compact || (!browse || query.Length > 0 && searchAcrossGroups || fullScreenFilter == entry.IsFullScreenTool)
                && (!browse || openOnly.IsChecked != true || active) && (listing || active || opened == 0 && starter)
                && (entry.MatchesSearch(query) || entry.IsMemoInstance &&
                    (WidgetEntry.SearchText(label).Contains(query, StringComparison.OrdinalIgnoreCase) ||
                     DetachedMemoSearch(query)));
            if (show) visible++;
            groups[compact ? ActiveGroup : entry.IsMemoInstance ? OpenMemoGroup : active ? ActiveGroup :
                !listing && opened == 0 && starter ? StarterGroup : entry.Category].Add(row.Item);
            row.Item.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            var (glyph, state) = hiddenWindow ? ("◌", "숨김") : folded ? ("▸", "접힘") : active ? ("✓", "열림") : ("○", "닫힘");
            row.Status.Text = $"{glyph}\u00a0{state}";
            var palette = state == "열림" ? "WidgetManagerApplied" : "WidgetManagerNeutral";
            row.Status.SetResourceReference(TextBlock.ForegroundProperty, palette + "Text");
            row.Chip.SetResourceReference(Border.BackgroundProperty, palette + "Fill");
            var position = show && active && IsVisible ? location(entry) : null;
            row.Location.Text = position?.Label ?? "";
            row.Location.ToolTip = position?.Detail;
            row.Location.Visibility = position.HasValue ? Visibility.Visible : Visibility.Collapsed;
            row.Action.Content = hiddenWindow ? "다시 표시" : active ? "창 찾기" : allowed ? "열기" : "로그인 후 열기";
            row.Close.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
            row.Expand.Visibility = folded && !hiddenWindow ? Visibility.Visible : Visibility.Collapsed;
            row.Pin.Header = pinned ? "항상 위 끄기" : "항상 위 켜기";
            row.Pin.IsEnabled = allowed;
            AutomationProperties.SetName(row.Pin, label + (pinned ? " 항상 위 켜짐 · 끄기" : " 항상 위 켜기"));
            row.Gear.IsEnabled = row.Settings.IsEnabled = allowed;
            row.Gear.ToolTip = allowed ? label + " 설정 (Alt+Enter)" : label + " 설정은 로그인 후 사용할 수 있습니다.";
            AutomationProperties.SetName(row.Gear, label + " 설정");
            AutomationProperties.SetAcceleratorKey(row.Gear, "Alt+Enter");
            AutomationProperties.SetName(row.Item, label + " · " + state + (warning == null ? "" : " · " + warning) +
                (position.HasValue ? " · " + position.Value.Label : ""));
            AutomationProperties.SetHelpText(row.Item, (position.HasValue ? position.Value.Detail + " · " : "") +
                (allowed ? "Enter 열기 또는 창 찾기 · Alt+Enter 설정" : "Enter 로그인 후 열기"));
            AutomationProperties.SetName(row.Action, label + " " + row.Action.Content);
            AutomationProperties.SetName(row.Close, label + " 닫기");
            AutomationProperties.SetName(row.More, label + " 더 보기");
            AutomationProperties.SetName(row.Settings, label + " 설정");
            AutomationProperties.SetName(row.Expand, label + " 펼치기");
        }
        var ordered = new List<ListBoxItem>();
        foreach (var (category, group) in groups)
        {
            if (group.Count == 0) continue;
            var heading = headings[category];
            if (category == OpenMemoGroup)
                ((TextBlock)heading.Content).Text = $"{category} {group.Count(item => item.Visibility == Visibility.Visible)}개";
            heading.Visibility = group.Any(item => item.Visibility == Visibility.Visible) ? Visibility.Visible : Visibility.Collapsed;
            if (!compact) ordered.Add(heading);
            ordered.AddRange(group);
        }
        if (!list.Items.Cast<ListBoxItem>().SequenceEqual(ordered))
        {
            var selected = list.SelectedItem;
            list.Items.Clear();
            foreach (var item in ordered) list.Items.Add(item);
            list.SelectedItem = selected;
        }
        var onlyOpen = browse && openOnly.IsChecked == true;
        count.Text = query.Length > 0 ? $"검색 결과 {visible}개" : onlyOpen ? $"열린 창 {visible}개" : $"표시 {visible}개";
        count.Visibility = listing ? Visibility.Visible : Visibility.Collapsed;
        empty.Text = !listing && entries.Length > 0 ? "열린 위젯이 없습니다. 위젯 추가에서 시작하세요."
            : onlyOpen ? "조건에 맞는 열린 위젯이 없습니다."
            : entries.Length == 0 ? "사용할 위젯을 불러오는 중입니다." : "조건에 맞는 도구가 없습니다.";
        empty.Visibility = visible == 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateSearchControls(browse, query, visible);
        if (selectFirst || list.SelectedItem is not ListBoxItem { Visibility: Visibility.Visible, Tag: WidgetEntry })
            list.SelectedItem = BestResult(ordered, query);
    }

    private static bool DetachedMemoSearch(string query) =>
        WidgetEntry.DetachedMemo.MatchesSearch(query) || WidgetEntry.ForSurface(DesktopSurface.Memo).MatchesSearch(query);
}
