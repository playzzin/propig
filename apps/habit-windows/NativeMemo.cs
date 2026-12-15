using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;

namespace ProPig.Habits;

internal sealed partial class NativeMemo : DockPanel, IMemoWindowEditor, IDisposable
{
    private const string RecoveryOnlyTitle = "확정하지 못한 새 메모";
    internal static readonly IReadOnlyDictionary<string, (string Name, uint Rgb)> Colors =
        new Dictionary<string, (string, uint)> {
            ["sun"] = ("노랑", 0xe7c66e), ["lime"] = ("연두", 0xa7dc7a), ["sky"] = ("하늘", 0x83c7eb),
            ["rose"] = ("분홍", 0xeea2b7), ["violet"] = ("보라", 0xc1acef), ["slate"] = ("회색", 0xa5b4c5)
        };
    private readonly ProPigWindow owner;
    private readonly LocalMemoStore store;
    private readonly AccountMemoSync? account;
    private readonly Action? openFullMemo;
    private readonly string directory;
    private readonly Action<MemoWindowTarget> openMemo;
    private readonly Action openList;
    private readonly Action<string> copyMemoText;
    private readonly MemoWindowTarget? target;
    private readonly CancellationTokenSource lifetime = new();
    private readonly ContentControl content = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch,
        VerticalContentAlignment = VerticalAlignment.Stretch };
    private readonly TextBlock loadStatus = Label("이 PC의 메모를 여는 중입니다.");
    private readonly TextBlock listStatus = Label("이 PC의 게스트 메모");
    private readonly TextBlock connectionStatus = Label("");
    private readonly Button? reconnectButton;
    private readonly Expander unreadableLegacy = new() { Visibility = Visibility.Collapsed };
    private readonly MemoListItems notes;
    private readonly TextBox search = Input("메모 검색");
    private readonly Button retryLoad;
    private readonly MemoCategoryNames categories;
    private WidgetPresentationState presentation = new();
    private bool archived, disposed, loading;

    private sealed record WidgetPresentationState(double Scale = 1, HashSet<string>? Hidden = null)
    {
        internal Visibility VisibilityFor(string part) => Hidden?.Contains(part) == true ? Visibility.Collapsed : Visibility.Visible;
    }

    public MemoEditorState MemoState { get; private set; } = new("", MemoSaveStatus.Normal, false);
    public event Action? MemoStateChanged;
    public event Action? CloseMemoWithoutSaving;
    internal bool IsReady { get; private set; }
    internal string? NoteId => target?.Id;

    internal NativeMemo(ProPigWindow owner, string directory, LocalMemoStore store, MemoWindowTarget? target,
        Action<MemoWindowTarget> openMemo, Action openList, Action<string>? copyMemoText = null,
        AccountMemoSync? account = null, Action? openFullMemo = null, Func<Task>? reconnect = null)
    {
        this.owner = owner;
        this.directory = directory;
        this.store = store;
        this.target = target;
        this.openMemo = openMemo;
        this.openList = openList;
        this.account = account;
        this.openFullMemo = openFullMemo;
        this.copyMemoText = copyMemoText ?? Clipboard.SetText;
        categories = MemoCategoryNames.For(directory, account?.Store.Uid);
        notes = new MemoListItems(this);
        Margin = new Thickness(10, 8, 10, 8);
        TextElementFont(this);
        AutomationProperties.SetLiveSetting(loadStatus, AutomationLiveSetting.Polite);
        retryLoad = ActionButton("다시 열기", () => _ = LoadAsync());
        if (reconnect != null)
            reconnectButton = ActionButton("계정 다시 연결", () => _ = reconnect());
        retryLoad.Visibility = Visibility.Collapsed;
        Children.Add(content);
        content.Content = new StackPanel { Children = { loadStatus, retryLoad } };
        Loaded += OnLoaded;
        PreviewKeyDown += OnKeyDown;
    }

    private async void OnLoaded(object sender, RoutedEventArgs args)
    {
        Loaded -= OnLoaded;
        await LoadAsync();
    }

    private async Task LoadAsync()
    {
        if (disposed || loading || IsReady) return;
        loading = true;
        retryLoad.Visibility = Visibility.Collapsed;
        loadStatus.Text = "이 PC의 메모를 여는 중입니다.";
        var cancel = lifetime.Token;
        try
        {
            await MemoProfileMigration.ImportAsync(directory, store, owner, cancel, account == null ? null : account.CheckAccount);
            cancel.ThrowIfCancellationRequested();
            account?.CheckAccount();
            var journal = store.ReadJournal();
            if (target == null) BuildList(journal);
            else
            {
                ReadAccountRevision(journal);
                BuildEditor(journal.Notes.GetValueOrDefault(target.Id), journal.CompositionDrafts.GetValueOrDefault(target.Id));
                if (account != null) store.Changed += RefreshAccountEditor;
            }
            IsReady = true;
            if (account != null)
            {
                account.StatusChanged += UpdateConnectionStatus;
                owner.IsVisibleChanged += ObserveAccount;
                account.SetVisible(owner, owner.IsVisible);
                UpdateConnectionStatus();
                account.Refresh();
                if (target == null) account.SyncCategoryNames(categories);
            }
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
        catch (OperationCanceledException) when (account != null) { }
        catch (Exception error) when (IsStorageError(error) ||
            error is COMException or TimeoutException or InvalidOperationException or WebView2RuntimeNotFoundException)
        {
            loadStatus.Text = "이 PC의 메모 저장소를 열지 못했어요.";
            retryLoad.Visibility = Visibility.Visible;
        }
        finally { loading = false; }
    }

    internal void ApplyPresentation(DesktopWidgetPlacement placement)
    {
        presentation = new(placement.ScalePercent / 100d, placement.HiddenParts);
        content.LayoutTransform = new ScaleTransform(presentation.Scale, presentation.Scale);
        if (!IsReady) return;
        if (target == null) RefreshList();
        else ApplyEditorPresentation();
    }

    private void BuildList(LocalMemoStore.Journal journal)
    {
        var archive = ActionButton("보관함", () =>
        {
            archived = !archived;
            RefreshList();
        });
        var create = ActionButton("새 메모", StartMemo, primary: true);
        AutomationProperties.SetAutomationId(create, "MemoQuickNew");
        AutomationProperties.SetAcceleratorKey(create, "Ctrl+N");
        create.ToolTip = "새 메모 (Ctrl+N)";
        Compact(create);
        Compact(archive);
        var header = new DockPanel { LastChildFill = true };
        SetDock(create, Dock.Left);
        SetDock(archive, Dock.Right);
        header.Children.Add(create);
        header.Children.Add(archive);
        archive.Click += (_, _) => archive.Content = archived ? "전체 메모" : "보관함";
        search.Padding = new Thickness(7, 3, 7, 3);
        search.Margin = new Thickness(0, 0, 4, 4);
        search.ToolTip = "메모·카테고리 검색 (Ctrl+F)";
        AutomationProperties.SetAcceleratorKey(search, "Ctrl+F");
        header.Children.Add(WidgetInputHint.Wrap(search, "메모·카테고리 검색"));
        search.TextChanged += (_, _) => RefreshList();
        var layout = new DockPanel();
        AutomationProperties.SetAutomationId(unreadableLegacy, "GuestMemoUnreadableLegacy");
        unreadableLegacy.Content = Label(store.FilePath, "HabitText");
        listStatus.Margin = new Thickness(0, 0, 0, 3);
        AutomationProperties.SetAutomationId(listStatus, "MemoRecentCount");
        var top = new StackPanel { Children = { header, BuildCategoryChips(), listStatus, unreadableLegacy } };
        if (account != null)
        {
            var actions = new WrapPanel();
            AddAccountActions(actions);
            foreach (var button in actions.Children.OfType<Button>()) Compact(button);
            top.Children.Add(actions);
            top.Children.Add(connectionStatus);
        }
        listTop = top;
        SetDock(top, Dock.Top);
        layout.Children.Add(top);
        layout.Children.Add(notes);
        content.Content = layout;
        store.Changed += RefreshList;
        categories.Changed += OnCategoriesChanged;
        RenderList(journal);
    }


    private void RefreshList()
    {
        if (disposed) return;
        try
        {
            RenderList(store.ReadJournal());
        }
        catch (Exception error) when (IsStorageError(error))
        {
            ShowListStatus("이 PC의 메모 저장소를 확인하지 못했어요.");
            unreadableLegacy.Visibility = Visibility.Collapsed;
        }
    }

    private void RenderList(LocalMemoStore.Journal journal)
    {
        var terms = search.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var culture = CultureInfo.GetCultureInfo("ko-KR").CompareInfo;
        bool Matches(string text) => terms.All(term => culture.IndexOf(text, term, CompareOptions.IgnoreCase) >= 0);
        var shelf = journal.Notes.Values.Where(note => note.IsArchived == archived).ToList();
        UpdateCategoryChips(shelf);
        var rows = shelf
            .Where(note => (colorFilter == null || note.Color == colorFilter) &&
                (terms.Length == 0 || Matches(SearchText(note) + " " + categories.NameOf(note.Color))))
            .OrderByDescending(note => !archived && note.IsPinned).ThenByDescending(note => note.UpdatedAt)
            .Select(note => new ListRow(note.Id, note, journal.AccountRevisions?.GetValueOrDefault(note.Id)?.Pending == true))
            .ToList();
        if (!archived && colorFilter == null && Matches(RecoveryOnlyTitle))
            rows.AddRange(journal.CompositionDrafts.Keys.Where(id => !journal.Notes.ContainsKey(id)).Order(StringComparer.Ordinal)
                .Select(id => new ListRow(id, null, false)));
        notes.ShowRows(rows);
        var category = colorFilter != null ? categories.NameOf(colorFilter) : null;
        ShowListStatus(rows.Count > 0 ? terms.Length != 0 ? $"검색 결과 {rows.Count}개" :
            category != null ? $"{category} {(archived ? "보관한 " : "")}메모 {rows.Count}개" :
            archived ? $"보관한 메모 {rows.Count}개" : $"최근 메모 {rows.Count}개" :
            terms.Length > 0 ? "검색 결과가 없어요." :
            category != null ? $"{category} 카테고리에 {(archived ? "보관한 " : "")}메모가 없어요." :
            archived ? "보관한 메모가 없어요." : "아직 메모가 없어요.");
        var unreadableCount = journal.UnreadableLegacyUtf16.Count;
        unreadableLegacy.Header = $"열 수 없는 이전 메모 {unreadableCount}개를 보존했어요. 보관 위치 보기";
        unreadableLegacy.Visibility = unreadableCount > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ShowListStatus(string? text)
    {
        listStatus.Text = text ?? "";
        listStatus.Visibility = text == null ? Visibility.Collapsed : Visibility.Visible;
    }

    private sealed record ListRow(string Id, LocalMemo? Note, bool Pending);

    private sealed class MemoListItems : ItemsControl
    {
        private readonly NativeMemo memo;

        internal MemoListItems(NativeMemo memo)
        {
            this.memo = memo;
            var scroll = new FrameworkElementFactory(typeof(ScrollViewer));
            scroll.SetResourceReference(StyleProperty, "HabitScrollViewer");
            scroll.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Auto);
            scroll.SetValue(ScrollViewer.CanContentScrollProperty, true);
            scroll.AppendChild(new FrameworkElementFactory(typeof(ItemsPresenter)));
            Template = new ControlTemplate(typeof(ItemsControl)) { VisualTree = scroll };
            ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(VirtualizingStackPanel)));
            VirtualizingPanel.SetIsVirtualizing(this, true);
            VirtualizingPanel.SetScrollUnit(this, ScrollUnit.Pixel);
        }

        protected override DependencyObject GetContainerForItemOverride() => new ContentPresenter();

        protected override void PrepareContainerForItemOverride(DependencyObject element, object item)
        {
            base.PrepareContainerForItemOverride(element, item);
            var row = (ListRow)item;
            ((ContentPresenter)element).Content = row.Note is { } note
                ? memo.MemoRow(note, row.Pending) : memo.RecoveryOnlyRow(row.Id);
        }

        internal void ShowRows(List<ListRow> rows)
        {
            var focused = IsKeyboardFocusWithin ? (Keyboard.FocusedElement as Button)?.Tag as string : null;
            ItemsSource = rows;
            UpdateLayout();
            if (focused == null) return;
            var id = focused[(focused.IndexOf('/') + 1)..];
            var index = rows.FindIndex(row => row.Id == id);
            if (index < 0) return;
            if (ItemContainerGenerator.ContainerFromIndex(index) == null)
                FindPanel(this)?.BringIndexIntoViewPublic(index);
            if (ItemContainerGenerator.ContainerFromIndex(index) is ContentPresenter { Content: Border { Child: DockPanel row } })
                row.Children.OfType<Button>().FirstOrDefault(button => Equals(button.Tag, focused))?.Focus();
        }

        private static VirtualizingStackPanel? FindPanel(DependencyObject element)
        {
            if (element is VirtualizingStackPanel panel) return panel;
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++)
            {
                if (FindPanel(VisualTreeHelper.GetChild(element, i)) is { } child) return child;
            }
            return null;
        }
    }

    private Border RecoveryOnlyRow(string id)
    {
        var heading = Label(RecoveryOnlyTitle);
        heading.FontStyle = FontStyles.Italic;
        heading.TextTrimming = TextTrimming.CharacterEllipsis;
        heading.TextWrapping = TextWrapping.NoWrap;
        var line = new DockPanel { Children = { Suffix("복구", RecoveryOnlyTitle + " · 복구 열기"), heading } };
        var open = RowButton(line, () => openMemo(new(id, true)));
        open.Tag = "open/" + id;
        AutomationProperties.SetName(open, RecoveryOnlyTitle + " · 복구 열기");
        var row = new DockPanel { Children = { open } };
        var card = MemoCard(row);
        card.SetResourceReference(Border.BorderBrushProperty, "HabitMint");
        return card;
    }

    // One compact line per memo: colour stripe, title, then short checklist and sync marks.
    private Border MemoRow(LocalMemo note, bool pending)
    {
        var title = Split(note.Content).Title;
        if (title.Length == 0) title = "제목 없는 메모";
        var heading = Label(title, "HabitText");
        heading.FontWeight = FontWeights.SemiBold;
        heading.TextTrimming = TextTrimming.CharacterEllipsis;
        heading.TextWrapping = TextWrapping.NoWrap;
        heading.VerticalAlignment = VerticalAlignment.Center;
        var line = new DockPanel();
        if (note.IsChecklist && presentation.VisibilityFor("memo-checklist") == Visibility.Visible)
        {
            var items = note.ExtraItems("checklistItems").ToList();
            var done = items.Count(item => item.ValueKind == JsonValueKind.Object &&
                item.TryGetProperty("isChecked", out var value) && value.ValueKind == JsonValueKind.True);
            line.Children.Add(Suffix($"{done}/{items.Count}", $"체크리스트 {done}/{items.Count} 완료"));
        }
        if (note.NeedsReview) line.Children.Add(Suffix("확인 필요", "이 PC의 변경 · 확인 필요"));
        else if (pending) line.Children.Add(Suffix("동기화 대기", "계정 동기화 대기"));
        line.Children.Add(heading);

        var open = RowButton(line, () =>
        {
            if (archived && !note.NeedsReview) UpdateFromList(note, note with { IsArchived = false });
            else if (note.IsChecklist && !note.NeedsReview && openFullMemo != null) openFullMemo();
            else openMemo(new(note.Id, false));
        });
        open.Tag = "open/" + note.Id;
        open.ToolTip = $"{title}\n{categories.NameOf(note.Color)}";
        AutomationProperties.SetAutomationId(open, "MemoOpen-" + note.Id);
        AutomationProperties.SetName(open, title + (archived && !note.NeedsReview ? " 복원" :
            note.IsChecklist && !note.NeedsReview && openFullMemo != null ? " 메모장 전체에서 열기" : " 열기"));
        var row = new DockPanel();
        if (!archived && presentation.VisibilityFor("memo-pin") == Visibility.Visible)
        {
            var pin = RowButton(note.IsPinned ? "\uE841" : "\uE718", () => UpdateFromList(note, note with { IsPinned = !note.IsPinned }));
            pin.FontFamily = IconFont;
            pin.HorizontalContentAlignment = HorizontalAlignment.Center;
            pin.Padding = new Thickness(5, 0, 5, 0);
            pin.MinWidth = 26;
            pin.SetResourceReference(Control.ForegroundProperty, note.IsPinned ? "HabitMint" : "HabitMuted");
            pin.ToolTip = note.IsPinned ? "고정 해제" : "고정";
            pin.Tag = "pin/" + note.Id;
            AutomationProperties.SetName(pin, title + (note.IsPinned ? " 고정 해제" : " 고정"));
            SetDock(pin, Dock.Right);
            row.Children.Add(pin);
        }
        row.Children.Add(open);
        var card = MemoCard(row);
        card.BorderBrush = Swatch(note.Color);
        card.Background = Swatch(note.Color, 0x26);
        return card;
    }

    private static Border MemoCard(DockPanel row) => new() { BorderThickness = new Thickness(3, 0, 0, 0),
        CornerRadius = new CornerRadius(4), Margin = new Thickness(0, 0, 0, 3), Child = row };

    private static TextBlock Suffix(string text, string description)
    {
        var label = Label(text);
        label.FontSize = 11;
        label.TextWrapping = TextWrapping.NoWrap;
        label.VerticalAlignment = VerticalAlignment.Center;
        label.Margin = new Thickness(6, 0, 0, 0);
        label.ToolTip = description;
        SetDock(label, Dock.Right);
        return label;
    }

    private void UpdateFromList(LocalMemo previous, LocalMemo next)
    {
        try { account?.CheckAccount(); store.Save(previous, next, creating: false); }
        catch (OperationCanceledException) when (account != null) { }
        catch (Exception error) when (IsStorageError(error)) { ShowListStatus("메모의 변경을 저장하지 못했어요. 다시 시도해 주세요."); }
    }

    private void AddAccountActions(WrapPanel header)
    {
        if (account == null) return;
        header.Children.Add(ActionButton("새로고침", () =>
        {
            account.Refresh(force: true);
            if (target == null) account.SyncCategoryNames(categories);
        }));
        if (openFullMemo != null) header.Children.Add(ActionButton("메모장 전체 보기", openFullMemo));
        if (reconnectButton != null)
        {
            if (reconnectButton.Parent is Panel prior) prior.Children.Remove(reconnectButton);
            header.Children.Add(reconnectButton);
        }
    }

    private void ObserveAccount(object sender, DependencyPropertyChangedEventArgs args) => account?.SetVisible(owner, owner.IsVisible);

    private void UpdateConnectionStatus()
    {
        connectionStatus.Text = account?.Status ?? "";
        if (reconnectButton != null) reconnectButton.Visibility = account?.NeedsReconnect == true ? Visibility.Visible : Visibility.Collapsed;
        if (target != null && editorFrame != null) UpdateEditorState();
    }

    private static string SearchText(LocalMemo memo) => string.Join(' ', new[] { memo.Content }
        .Concat(memo.ExtraItems("tags").Where(tag => tag.ValueKind == JsonValueKind.String).Select(tag => tag.GetString()))
        .Concat(memo.ExtraItems("checklistItems").Where(item => item.ValueKind == JsonValueKind.Object &&
            item.TryGetProperty("text", out var value) && value.ValueKind == JsonValueKind.String).Select(item => item.GetProperty("text").GetString())));

    private void StartMemo()
    {
        var id = Guid.NewGuid().ToString("D");
        // A memo started while the list shows one category starts in that category.
        if (target == null && colorFilter != null) (newMemoColors ??= new(StringComparer.Ordinal))[id] = colorFilter;
        openMemo(new(id, true));
    }

    private void OnKeyDown(object sender, KeyEventArgs args)
    {
        if (!IsReady || (Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
        if (InputInProgress && args.Key != Key.Enter) return;
        switch (args.Key)
        {
            case Key.N: StartMemo(); break;
            case Key.F:
                if (target == null) search.Focus();
                else openList();
                break;
            case Key.Enter when target != null: RetrySave(); break;
            default: return;
        }
        args.Handled = true;
    }

    private static (string Title, string Body) Split(string text)
    {
        var parts = text.Split(['\r', '\n', '\u0085', '\u2028', '\u2029'], 2);
        return (string.Concat(parts[0].Select(c => char.IsControl(c) ? ' ' : c)).Trim(),
            parts.Length == 2 ? parts[1].TrimStart('\n') : "");
    }

    private static bool IsStorageError(Exception error) => error is IOException or InvalidDataException or UnauthorizedAccessException or JsonException;

    private static TextBlock Label(string text, string brush = "HabitMuted")
    {
        var label = new TextBlock { Text = text, FontSize = 12, TextWrapping = TextWrapping.Wrap };
        label.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return label;
    }

    private static Button ActionButton(string text, Action action, bool primary = false)
    {
        var button = new Button { Content = text, Margin = new Thickness(0, 0, 4, 3) };
        button.SetResourceReference(StyleProperty, primary ? "HabitPrimaryButton" : "HabitButton");
        button.Click += (_, _) => action();
        return button;
    }

    private static Button RowButton(object content, Action action)
    {
        var button = new Button { Content = content };
        button.SetResourceReference(StyleProperty, "HabitMemoRowButton");
        button.Click += (_, _) => action();
        return button;
    }

    private static void Compact(Button button)
    {
        button.MinHeight = 26;
        button.Padding = new Thickness(9, 2, 9, 2);
        button.Margin = new Thickness(0, 0, 4, 4);
    }

    private static TextBox Input(string name)
    {
        var input = new TextBox { FontSize = 13, Padding = new Thickness(7, 5, 7, 5) };
        input.SetResourceReference(Control.ForegroundProperty, "HabitText");
        input.SetResourceReference(Control.BackgroundProperty, "GeuttunBrushSurfaceSunken");
        input.SetResourceReference(Control.BorderBrushProperty, "HabitControlLine");
        input.SetResourceReference(TextBox.CaretBrushProperty, "HabitText");
        AutomationProperties.SetName(input, name);
        return input;
    }

    private static void TextElementFont(FrameworkElement control) =>
        control.SetResourceReference(System.Windows.Documents.TextElement.FontFamilyProperty, "GeuttunFontSans");

    private static Brush Swatch(string color, byte alpha = 0xff)
    {
        var (_, rgb) = Colors[color];
        var brush = new SolidColorBrush(Color.FromArgb(alpha, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
        brush.Freeze();
        return brush;
    }

    public void Dispose()
    {
        disposed = true;
        saveTimer.Stop();
        store.Changed -= RefreshList;
        store.Changed -= RefreshAccountEditor;
        categories.Changed -= OnCategoriesChanged;
        if (account != null)
        {
            owner.IsVisibleChanged -= ObserveAccount;
            account.SetVisible(owner, false);
            account.StatusChanged -= UpdateConnectionStatus;
        }
        lifetime.Cancel();
        lifetime.Dispose();
    }
}
