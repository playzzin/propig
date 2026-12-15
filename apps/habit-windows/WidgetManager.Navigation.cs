using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace ProPig.Habits;

internal sealed partial class WidgetManager
{
    private readonly Button searchScope = new() { Margin = new Thickness(8, 0, 0, 0), Visibility = Visibility.Collapsed };
    private readonly TextBlock searchHint = new()
    {
        Text = "↓ 결과 선택   ·   선택한 행에서 Enter 열기/찾기, Alt+Enter 설정",
        TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 3, 0, 0), Visibility = Visibility.Collapsed
    };
    private bool searchAcrossGroups;
    private bool searchComposing;
    private bool waitForImeKeyUp;

    private void ConnectNavigation()
    {
        AutomationProperties.SetAutomationId(list, "WidgetManagerResults");
        AutomationProperties.SetAutomationId(search, "WidgetManagerSearch");
        AutomationProperties.SetAutomationId(searchScope, "WidgetManagerSearchScope");
        AutomationProperties.SetAutomationId(count, "WidgetManagerCount");
        AutomationProperties.SetLiveSetting(count, AutomationLiveSetting.Polite);
        AutomationProperties.SetAcceleratorKey(search, "Ctrl+F");
        search.ToolTip = "Ctrl+F로 모든 분류에서 검색할 수 있습니다. 열린 위젯만 선택은 유지됩니다.";
        AutomationProperties.SetHelpText(search, "Ctrl+F 전체 분류 검색. 아래쪽 화살표 또는 Enter로 결과를 선택하세요.");
        searchScope.Style = (Style)FindResource("WidgetManagerButton");
        searchHint.SetResourceReference(TextBlock.ForegroundProperty, "HabitMuted");
        searchScope.Click += (_, _) =>
        {
            searchAcrossGroups = !searchAcrossGroups;
            RefreshResults(selectFirst: true);
            search.Focus();
        };
        search.IsKeyboardFocusWithinChanged += (_, _) =>
        {
            searchHint.Visibility = search.IsKeyboardFocusWithin ? Visibility.Visible : Visibility.Collapsed;
            if (!search.IsKeyboardFocusWithin) searchComposing = waitForImeKeyUp = false;
        };
        // TSF may commit Korean text on the same Enter that ends its composition.
        // Let the input method finish without transferring focus or acting on a result.
        search.AddHandler(TextCompositionManager.PreviewTextInputStartEvent, new TextCompositionEventHandler((_, _) => searchComposing = true), true);
        search.AddHandler(TextCompositionManager.PreviewTextInputUpdateEvent, new TextCompositionEventHandler((_, _) => searchComposing = true), true);
        search.AddHandler(TextCompositionManager.PreviewTextInputEvent, new TextCompositionEventHandler((_, _) =>
        {
            if (searchComposing && Keyboard.IsKeyDown(Key.Return)) waitForImeKeyUp = true;
            searchComposing = false;
        }), true);
        search.AddHandler(Keyboard.PreviewKeyUpEvent, new KeyEventHandler((_, _) => waitForImeKeyUp = false), true);
        PreviewKeyDown += OnNavigationKey;
    }

    private void UpdateSearchControls(bool browsing, string query, int visible)
    {
        searchScope.Visibility = browsing && (searchAcrossGroups || query.Length != 0) ? Visibility.Visible : Visibility.Collapsed;
        searchScope.Content = searchAcrossGroups ? "현재 분류로 돌아가기" : "전체에서 검색";
        searchScope.ToolTip = searchAcrossGroups ? "검색어와 열린 위젯 필터를 유지하고 선택한 분류만 봅니다."
            : "검색어와 열린 위젯 필터를 유지하고 바탕화면 위젯과 앱 창에서 모두 찾습니다.";
        if (browsing && !searchAcrossGroups && query.Length != 0 && visible == 0 && openOnly.IsChecked != true)
            empty.Text = "이 분류에 검색 결과가 없습니다. ‘전체에서 검색’으로 다른 분류도 찾아보세요.";
    }

    private ListBoxItem? BestResult(IEnumerable<ListBoxItem> ordered, string query)
    {
        // Preserve the open-window and memo group order. Prefer the actual current name when
        // a broad alias (for instance “메모”) also matches other entries in another group.
        var candidates = ordered.Where(row => row.Tag is WidgetEntry && row.Visibility == Visibility.Visible);
        if (query.Length == 0) return candidates.FirstOrDefault();
        return candidates.OrderBy(row =>
        {
            var name = WidgetEntry.SearchText(rows[(WidgetEntry)row.Tag].Name.Text);
            return name.Equals(query, StringComparison.OrdinalIgnoreCase) ? 0 :
                name.StartsWith(query, StringComparison.OrdinalIgnoreCase) ? 1 : 2;
        }).FirstOrDefault();
    }

    private void OnNavigationKey(object sender, KeyEventArgs e)
    {
        if (e.Handled || !IsVisible || appearance.IsVisible || e.OriginalSource is not DependencyObject source ||
            searchComposing || waitForImeKeyUp || e.Key is Key.ImeProcessed or Key.DeadCharProcessed ||
            Ancestor<ComboBox>(source) is { IsDropDownOpen: true } || Ancestor<MenuBase>(source) != null) return;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var modifiers = Keyboard.Modifiers;
        var inSearch = Ancestor<TextBox>(source) == search;
        if (IsTextEntry(source) && !inSearch) return;
        if (!compact && modifiers == ModifierKeys.Control && key == Key.F)
        {
            searchAcrossGroups = true;
            RefreshResults(selectFirst: true);
            search.Focus();
            search.SelectAll();
            e.Handled = true;
        }
        else if (inSearch && modifiers == ModifierKeys.None && key is Key.Down or Key.Enter)
        {
            // Enter while typing only moves to a result. It takes a separate keypress in
            // the list to open anything, even when the IME or key repeat emits more events.
            if (!e.IsRepeat && list.SelectedItem is ListBoxItem { Tag: WidgetEntry, Visibility: Visibility.Visible } row)
            {
                list.ScrollIntoView(row);
                row.Focus();
            }
            e.Handled = true;
        }
        else if (!inSearch && modifiers == ModifierKeys.Alt && key == Key.Enter && ResultAt(source) is { } row)
        {
            if (!e.IsRepeat) TryRowAction(row, settings: true);
            e.Handled = true;
        }
    }

    private ListBoxItem? ResultAt(DependencyObject source) =>
        (source == list ? list.SelectedItem : ItemsControl.ContainerFromElement(list, source)) as ListBoxItem;

    private bool TryRowAction(ListBoxItem row, bool settings = false)
    {
        if (!IsVisible || !results.IsVisible || row.Visibility != Visibility.Visible || row.Tag is not WidgetEntry entry ||
            !rows.TryGetValue(entry, out var current) || current.Item != row || !available().Contains(entry)) return false;
        if (settings && !canOpen(entry)) return false;
        if (settings) configure(entry);
        else activate(entry); // Also handles the existing guest “로그인 후 열기” path.
        return true;
    }

    private static bool IsTextEntry(DependencyObject source) =>
        Ancestor<TextBoxBase>(source) != null || Ancestor<PasswordBox>(source) != null;

    private static T? Ancestor<T>(DependencyObject? source) where T : DependencyObject
    {
        for (var node = source; node != null; node = node switch
        {
            Visual or Visual3D => VisualTreeHelper.GetParent(node),
            FrameworkContentElement content => content.Parent,
            _ => LogicalTreeHelper.GetParent(node)
        })
            if (node is T match) return match;
        return null;
    }
}
