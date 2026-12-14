using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace ProPig.Habits;

internal sealed partial class DeckMatch
{
    // Realize only the icons visible in the results. No app launch, file lookup or web request.
    public FrameworkElement Icon
    {
        get
        {
            if (Key == null) return GeuttunDeckEditor.Glyph("\uE8A9", 16);
            if (Key.Image is { Length: > 0 } data && GeuttunDeckArtwork.Preview(data) is { } image)
                return new Image { Source = image, Stretch = Stretch.Uniform, Width = 32, Height = 32 };
            var fill = SystemParameters.HighContrast ? null : (SolidColorBrush)new BrushConverter().ConvertFromString(Key.Color)!;
            var ink = fill == null ? null : GeuttunDeckEditor.OnColor(fill);
            var icon = GeuttunDeckMedia.Face(Key) is { } glyph ? GeuttunDeckEditor.Glyph(glyph, 19, ink) :
                GeuttunDeckEditor.Graphic(Key.Icon, 19, ink, Key.Action == "previous-page");
            return new Border { Child = icon, Background = fill, CornerRadius = new(9) };
        }
    }
}

internal sealed partial class DeckFinder : UserControl
{
    private readonly List<DeckMatch> index;
    private readonly Action<DeckMatch?, bool> accept;
    private Button filter;
    private bool composing;
    private DeckMatch? pressed;

    internal DeckFinder(List<DeckMatch> index, string profile, Action<DeckMatch?, bool> accept)
    {
        this.index = index;
        this.accept = accept;
        InitializeComponent();
        Context.Text = profile;
        Context.ToolTip = $"현재 프로필 · {profile}";
        filter = Everything;
        Review.Content = $"점검 {index.Count(m => m.NeedsReview)}";
        foreach (var choice in new[] { Everything, PageFilter, Review })
            choice.Click += (_, _) => { filter = choice; Refresh(); Query.Focus(); };
        Dismiss.Click += (_, _) => accept(null, false);
        ResetFilter.Click += (_, _) =>
        {
            filter = Everything;
            if (Query.Text.Length == 0) Refresh();
            else Query.Clear();
            Query.Focus();
        };
        Query.TextChanged += (_, _) => Refresh();
        TextCompositionManager.AddPreviewTextInputStartHandler(Query, (_, e) => composing = e.TextComposition.CompositionText.Length != 0);
        TextCompositionManager.AddPreviewTextInputUpdateHandler(Query, (_, e) => composing = e.TextComposition.CompositionText.Length != 0);
        TextCompositionManager.AddPreviewTextInputHandler(Query, (_, _) => composing = false);
        Query.LostKeyboardFocus += (_, _) => composing = false;
        Results.SelectionChanged += (_, _) => RefreshSelection();
        Results.PreviewMouseLeftButtonDown += (_, e) => pressed = RowAt(e.OriginalSource);
        Results.AddHandler(Mouse.MouseUpEvent, new MouseButtonEventHandler((_, e) =>
        {
            if (e.ChangedButton != MouseButton.Left) return;
            var row = pressed;
            pressed = null;
            if (row == null || row != RowAt(e.OriginalSource) || Results.SelectedItem != row) return;
            e.Handled = true;
            Submit(false);
        }), handledEventsToo: true);
        Locate.Click += (_, _) => Submit(false);
        Change.Click += (_, _) => Submit(true);
        PreviewKeyDown += Navigate;
        Loaded += (_, _) => Dispatcher.InvokeAsync(() =>
        {
            if (IsLoaded && IsVisible) Keyboard.Focus(Query);
        }, DispatcherPriority.Input);
        Refresh();
    }

    private DeckMatch? RowAt(object source) => source is DependencyObject child &&
        ItemsControl.ContainerFromElement(Results, child) is ListBoxItem { DataContext: DeckMatch row } ? row : null;

    private void Refresh()
    {
        pressed = null;
        Hint.Visibility = Query.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var choice in new[] { Everything, PageFilter, Review })
        {
            if (choice == filter) choice.SetResourceReference(BackgroundProperty, "GeuttunBrushChromeChoiceSelected");
            else choice.ClearValue(BackgroundProperty);
            AutomationProperties.SetItemStatus(choice, choice == filter ? "선택됨" : "");
        }
        var rows = DeckMatch.Filter(index.Where(row => filter == Everything ||
            (filter == PageFilter ? row.Key == null : row.NeedsReview)), Query.Text).ToList();
        Count.Text = $"{rows.Count}개";
        Results.Height = Math.Clamp(rows.Count, 2, 6) * 48 + 6;
        Results.ItemsSource = rows;
        Results.SelectedIndex = rows.Count > 0 ? 0 : -1;
        Empty.Visibility = rows.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
        EmptyTitle.Text = filter == Review && string.IsNullOrWhiteSpace(Query.Text)
            ? "점검할 키가 없어요" : "일치하는 키나 페이지가 없어요";
        RefreshSelection();
    }

    private void RefreshSelection()
    {
        var match = Results.SelectedItem as DeckMatch;
        Change.Visibility = match?.CanEdit == true ? Visibility.Visible : Visibility.Collapsed;
        Locate.IsEnabled = match != null;
        Locate.Content = match?.Hidden == true ? "배열 보기  ↵" : match?.Key == null ? "페이지 이동  ↵" : "위치 보기  ↵";
        if (match != null) Results.ScrollIntoView(match);
    }

    private void Submit(bool edit)
    {
        if (Results.SelectedItem is DeckMatch match && (!edit || match.CanEdit)) accept(match, edit);
    }

    private void Navigate(object sender, KeyEventArgs e)
    {
        if (e.Handled || composing || e.Key is Key.ImeProcessed or Key.DeadCharProcessed || Keyboard.Modifiers != ModifierKeys.None) return;
        if (e.Key == Key.Escape) { e.Handled = true; accept(null, false); return; }
        if (e.Key == Key.F2) { e.Handled = true; Submit(true); return; }
        if (!Query.IsKeyboardFocusWithin && !Results.IsKeyboardFocusWithin) return;
        if (e.Key == Key.Enter) { e.Handled = true; if (!e.IsRepeat) Submit(false); return; }
        if (Query.IsKeyboardFocusWithin && e.Key is Key.Up or Key.Down && Results.Items.Count > 0)
        {
            e.Handled = true;
            Results.SelectedIndex = Math.Clamp(Results.SelectedIndex + (e.Key == Key.Up ? -1 : 1), 0, Results.Items.Count - 1);
        }
    }
}
