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
    internal (Guid Id, bool Image)? ShelfEntry { get; init; }
    internal bool RepairRequested { get; set; }

    internal static List<DeckMatch> PrivateEntries(ShelfState snapshot)
    {
        var entries = new List<DeckMatch>();
        void Add(Guid id, bool image, string text, bool favorite, string? category)
        {
            var type = image ? "이미지" : "고정 문구";
            var title = text.Length > 80 ? text[..80] + "…" : text;
            entries.Add(new() { ShelfEntry = (id, image), PageId = "", PageName = type, Favorite = favorite,
                Title = title.ReplaceLineEndings(" ").Trim(), Detail = $"내 보관함  ·  {type}" + (category == null ? "" : $"  ·  #{category}"),
                SearchText = type + " " + text + " #" + category });
        }
        foreach (var p in snapshot.Pictures) Add(p.Id, true, p.Name, p.Favorite, p.Category);
        foreach (var t in snapshot.Texts.Where(t => t.Pinned)) Add(t.Id, false, t.Text, true, t.Category);
        return entries;
    }

    // Realize only the icons visible in the results. No app launch, file lookup or web request.
    public FrameworkElement Icon
    {
        get
        {
            if (ShelfEntry is { } entry) return GeuttunDeckEditor.Glyph(entry.Image ? "\uEB9F" : "\uE718", 17);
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
    private readonly ProgramLibrary library;
    private readonly Func<bool> current;
    private readonly CancellationTokenSource stop = new();
    private Button filter;
    private bool composing;
    private DeckMatch? pressed;
    private List<DeckMatch>? privateEntries;

    internal DeckFinder(List<DeckMatch> index, string profile, Action<DeckMatch?, bool> accept,
        QuickLauncherStore owner, Func<bool> current, bool launcher = false, bool smart = false)
    {
        immediate = smart;
        historyOwner = owner.FilePath;
        library = new(owner);
        this.current = current;
        this.index = index;
        this.accept = accept;
        InitializeComponent();
        Context.Text = profile;
        Context.ToolTip = $"현재 프로필 · {profile}";
        if (launcher)
        {
            PageFilter.Visibility = Visibility.Collapsed;
            Hint.Text = "버튼·그룹 이름, 초성, #번호";
            AutomationProperties.SetName(Query, Hint.Text);
        }
        ProgramLibrary.Classify(index);
        if (smart)
        {
            Hint.Text = "빠른 실행 · 앱, 웹, 초성";
            AutomationProperties.SetName(Query, Hint.Text);
            Context.Text = "전체 검색 준비 중";
            Loaded += BeginQuickSearch;
        }
        var initial=index.ToList();
        IncludeShelf.Click += async (_, _) =>
        {
            if (!current() || !IncludeShelf.IsEnabled) return;
            IncludeShelf.IsEnabled = false;
            try
            {
                if (privateEntries != null) privateEntries = null;
                else
                {
                    var entries = await Task.Run(() => DeckMatch.PrivateEntries(
                        new GeuttunShelfStore(owner.LinkedDeck.FilePath).ReadForSearch()));
                    if (!current() || stop.IsCancellationRequested) return;
                    privateEntries = entries;
                }
                IncludeShelf.Content = privateEntries != null ? "✓ 보관함" : "＋ 보관함";
                IncludeShelf.ToolTip = privateEntries != null ? "검색에서 내 보관함 숨기기" : "이미지와 고정 문구도 검색하기";
                AutomationProperties.SetItemStatus(IncludeShelf, privateEntries != null ? "포함" : "제외");
                filter = Everything;
                Refresh();
                Query.Focus();
            }
            catch (Exception error) when (GeuttunShelfPanel.Recoverable(error))
            { Context.Text = "보관함을 열 수 없어요."; }
            finally { IncludeShelf.IsEnabled = true; }
        };
        bool expanded=false;
        Scope.Click+=async (_,_) =>
        {
            if(!current() || !Scope.IsEnabled) return;
            Scope.IsEnabled=false;
            try
            {
                var rows=expanded ? initial : await Task.Run(()=>owner.UnifiedIndex(stop.Token));
                if (!current() || stop.IsCancellationRequested) return;
                expanded=!expanded;
                index.Clear(); index.AddRange(rows);
                ProgramLibrary.Classify(index);
                reviewDirty=true;
                Scope.Content=expanded?"현재 프로필":"전체 프로필";
                Context.Text=expanded?"전체 프로필":profile;
                PageFilter.Visibility=expanded || !launcher?Visibility.Visible:Visibility.Collapsed;
                filter=Everything;
                starChanged=false;
                Refresh();
                LoadIndicators(this,new RoutedEventArgs());
                Query.Focus();
            }
            catch (Exception ex) when (WorkspaceRestore.Recoverable(ex) || ex is OperationCanceledException)
            { Context.Text="프로필을 다시 확인하세요."; }
            finally { Scope.IsEnabled=true; }
        };
        filter = Everything;
        Loaded += LoadIndicators;
        Unloaded += (_, _) => { stop.Cancel(); pathCheck?.Cancel(); privateEntries = null; Results.ItemsSource = null; };
        ClearRecent.Click += (_,_) =>
        {
            DuoUseHistory.Clear(historyOwner);
            filter=Everything;
            Refresh();
            Query.Focus();
        };
        foreach (var choice in new[] { Everything, PageFilter, Favorites, Review, Recent, Frequent })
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
        Change.Click += (_, _) => Submit(true, repair: true);
        PreviewKeyDown += Navigate;
        Loaded += (_, _) => Dispatcher.InvokeAsync(() =>
        {
            if (IsLoaded && IsVisible) Keyboard.Focus(Query);
        }, DispatcherPriority.Input);
        Refresh();
    }

    private readonly bool immediate;
    private readonly string historyOwner;
    private void BeginQuickSearch(object sender, RoutedEventArgs args)
    {
        Loaded -= BeginQuickSearch;
        Scope.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, Scope));
    }

    private static bool Direct(DeckMatch match) => match.ShelfEntry != null ||
        match is { CanEdit:true, Missing:false, Warning:null, Key.Action:"app" or "file" or "folder" or "web" or GeuttunDeckActions.LauncherGroup };
    private int indexGeneration;
    private CancellationTokenSource? pathCheck;
    private async void LoadIndicators(object sender, RoutedEventArgs e)
    {
        Loaded -= LoadIndicators;
        var generation = ++indexGeneration;
        pathCheck?.Cancel();
        bool Valid() => generation == indexGeneration && !stop.IsCancellationRequested && current();
        if (!index.Any(m => m.CanStar)) return;
        try
        {
            var saved = await Task.Run(library.Read);
            if (Valid() && !starChanged && (saved.Count > 0 || index.Any(m => m.Favorite))) ApplyStars(saved);
        }
        catch (Exception error) when (ProgramLibrary.StorageError(error)) { if (Valid()) StarError(); }
        if (!Valid()) return;
        using var check = new CancellationTokenSource();
        pathCheck=check;
        var snapshot=index.ToArray();
        HashSet<string> missing;
        try { missing = await Task.Run(() => ProgramLibrary.CheckPaths(snapshot, check.Token)); }
        finally { if (ReferenceEquals(pathCheck,check)) pathCheck=null; }
        if (!Valid() || missing.Count == 0 && !index.Any(m => m.Missing)) return;
        foreach (var row in index) row.Missing = row.ProgramId is { } id && missing.Contains(id);
        reviewDirty=true;
        Refresh(Results.SelectedItem as DeckMatch);
    }

    private bool starChanged;
    private void StarClicked(object sender, RoutedEventArgs e)
    {
        pressed = null;
        if (sender is Button { DataContext: DeckMatch match }) ToggleStar(match);
    }

    private void ToggleStar(DeckMatch match)
    {
        if (match.ProgramId is not { } id || !IsLoaded || !current()) return;
        try
        {
            var saved = library.Set(id, !match.Favorite);
            starChanged = true;
            ApplyStars(saved, match);
            Query.Focus();
        }
        catch (Exception error) when (ProgramLibrary.StorageError(error)) { StarError(); }
    }

    private void ApplyStars(HashSet<string> saved, DeckMatch? focus = null)
    {
        foreach (var row in index) row.Favorite = row.ProgramId is { } id && saved.Contains(id);
        Refresh(focus ?? Results.SelectedItem as DeckMatch);
    }

    private void StarError()
    {
        Context.Text = "즐겨찾기 확인 필요";
        Context.ToolTip = "이 계정의 즐겨찾기 파일을 확인한 뒤 다시 시도해 주세요.";
    }

    private DeckMatch? RowAt(object source) => source is DependencyObject child &&
        ItemsControl.ContainerFromElement(Results, child) is ListBoxItem { DataContext: DeckMatch row } ? row : null;

    private bool reviewDirty=true;
    private void Refresh(DeckMatch? keep = null)
    {
        pressed = null;
        if (reviewDirty)
        {
            var issues = index.Count(m => m.NeedsReview);
            var repair = index.Count(m => m.NeedsRepair);
            reviewDirty=false;
            Review.Content = $"점검 {issues}";
            Review.ToolTip = $"복구 필요 {repair}개 · 확인 {issues - repair}개\n다른 프로필이나 다른 키 페이지의 같은 앱은 정상입니다.";
        }
        Hint.Visibility = Query.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var suggestions=DuoUseHistory.List(historyOwner,index,filter==Frequent);
        HistoryRow.Visibility = suggestions.Length==0 ? Visibility.Collapsed : Visibility.Visible;
        if (suggestions.Length==0 && (filter==Recent || filter==Frequent)) filter=Everything;
        foreach (var choice in new[] { Everything, PageFilter, Favorites, Review, Recent, Frequent })
        {
            if (choice == filter) choice.SetResourceReference(BackgroundProperty, "GeuttunBrushChromeChoiceSelected");
            else choice.ClearValue(BackgroundProperty);
            AutomationProperties.SetItemStatus(choice, choice == filter ? "선택됨" : "");
        }
        var source = privateEntries == null ? index : index.Concat(privateEntries);
        if (filter == Review) source = source.Where(r => r.NeedsReview).OrderByDescending(r => r.NeedsRepair);
        else if (filter == PageFilter) source = source.Where(r => r.Key == null && r.ShelfEntry == null);
        else if (filter == Favorites) source = source.Where(r => r.Favorite);
        else if (filter == Recent || filter == Frequent) source = suggestions;
        else if (immediate && Query.Text.Length==0 && suggestions.Length!=0)
            source = DuoUseHistory.List(historyOwner,index,true).Take(4).Concat(source).Distinct();
        var rows = DeckMatch.Filter(source, Query.Text).ToList();
        Count.Text = $"{rows.Count}개";
        Results.Height = Math.Clamp(rows.Count, 2, 6) * 48 + 6;
        Results.ItemsSource = rows;
        Results.SelectedIndex = rows.Count == 0 ? -1 : keep == null ? 0 : Math.Max(0, rows.IndexOf(keep));
        Empty.Visibility = rows.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
        EmptyTitle.Text = string.IsNullOrWhiteSpace(Query.Text) && filter == Favorites ? "별표를 눌러 즐겨찾기에 추가하세요" :
            filter == Review && string.IsNullOrWhiteSpace(Query.Text) ? "정상 · 점검할 항목이 없어요" : "일치하는 항목이 없어요";
        RefreshSelection();
    }

    private void RefreshSelection()
    {
        var match = Results.SelectedItem as DeckMatch;
        Change.Visibility = match?.CanEdit == true ? Visibility.Visible : Visibility.Collapsed;
        Change.Content = match?.Missing == true ? "다시 연결" : "편집  F2";
        Change.ToolTip = match?.Missing == true ? "새 경로 선택 · 현재 이름과 등록한 그림 유지" : "선택 항목 편집";
        Locate.IsEnabled = match != null;
        Locate.ToolTip=match?.CanEdit==true ? "Enter · 위치 보기    Ctrl+Enter · 선택 항목 실행" : null;
        Context.ToolTip=match?.Accessible;
        Locate.Content = match?.ShelfEntry != null ? "보관함에서 보기  ↵" :
            match?.Hidden == true ? "배열 보기  ↵" : match?.Key == null ? "페이지 이동  ↵" : "위치 보기  ↵";
        if (immediate && match != null && Direct(match))
        {
            Locate.Content = match.ShelfEntry != null ? "복사  ↵" : "바로 실행  ↵";
            Locate.ToolTip = match.ShelfEntry != null ? "선택한 항목을 클립보드에 복사합니다." : "Enter로 실행 · F2로 편집";
        }
        if (match != null) Results.ScrollIntoView(match);
    }

    private void Submit(bool edit, bool repair = false)
    {
        if (Results.SelectedItem is not DeckMatch match || edit && !match.CanEdit) return;
        if (immediate && (!Scope.IsEnabled || !IncludeShelf.IsEnabled)) return;
        match.Execute = immediate && !edit && Direct(match);
        match.RepairRequested = repair && match.Missing;
        accept(match, edit);
    }

    private void Navigate(object sender, KeyEventArgs e)
    {
        if (e.Handled || composing || e.Key is Key.ImeProcessed or Key.DeadCharProcessed) return;
        if (e.Key == Key.D && Keyboard.Modifiers == ModifierKeys.Control && Results.SelectedItem is DeckMatch match)
        {
            e.Handled = true;
            if (!e.IsRepeat) ToggleStar(match);
            return;
        }
        if (e.Key==Key.Enter && Keyboard.Modifiers==ModifierKeys.Control)
        {
            e.Handled=true;
            if (!e.IsRepeat && current() && Results.SelectedItem is DeckMatch { CanEdit:true } picked)
            { picked.Execute=true;accept(picked,false); }
            return;
        }
        if (Keyboard.Modifiers != ModifierKeys.None) return;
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
