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

internal sealed partial class NativeGuestMemo : DockPanel, IMemoWindowEditor, IDisposable
{
    private const string RecoveryOnlyTitle = "확정하지 못한 새 메모";
    internal static readonly IReadOnlyDictionary<string, (string Name, uint Rgb)> Colors =
        new Dictionary<string, (string, uint)> {
            ["sun"] = ("노랑", 0xe7c66e), ["lime"] = ("연두", 0xa7dc7a), ["sky"] = ("하늘", 0x83c7eb),
            ["rose"] = ("분홍", 0xeea2b7), ["violet"] = ("보라", 0xc1acef), ["slate"] = ("회색", 0xa5b4c5)
        };
    private readonly ProPigWindow owner;
    private readonly GuestMemoStore store;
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
    private readonly Expander unreadableLegacy = new() { Visibility = Visibility.Collapsed };
    private readonly StackPanel notes = new();
    private readonly TextBox search = Input("메모 검색");
    private readonly Button retryLoad;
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

    internal NativeGuestMemo(ProPigWindow owner, string directory, GuestMemoStore store, MemoWindowTarget? target,
        Action<MemoWindowTarget> openMemo, Action openList, Action<string>? copyMemoText = null)
    {
        this.owner = owner;
        this.directory = directory;
        this.store = store;
        this.target = target;
        this.openMemo = openMemo;
        this.openList = openList;
        this.copyMemoText = copyMemoText ?? Clipboard.SetText;
        Margin = new Thickness(10, 8, 10, 8);
        TextElementFont(this);
        AutomationProperties.SetLiveSetting(loadStatus, AutomationLiveSetting.Polite);
        retryLoad = ActionButton("다시 열기", () => _ = LoadAsync());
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
            await GuestMemoMigration.ImportAsync(directory, store, owner, cancel);
            cancel.ThrowIfCancellationRequested();
            var journal = store.ReadJournal();
            if (target == null) BuildList();
            else BuildEditor(journal.Notes.GetValueOrDefault(target.Id), journal.CompositionDrafts.GetValueOrDefault(target.Id));
            IsReady = true;
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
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

    private void BuildList()
    {
        var archive = ActionButton("보관함", () =>
        {
            archived = !archived;
            RefreshList();
        });
        var header = new WrapPanel { Children = { ActionButton("새 메모", StartMemo, primary: true), archive } };
        archive.Click += (_, _) => archive.Content = archived ? "전체 메모" : "보관함";
        search.Margin = new Thickness(0, 2, 0, 5);
        search.TextChanged += (_, _) => RefreshList();
        var layout = new DockPanel();
        AutomationProperties.SetAutomationId(unreadableLegacy, "GuestMemoUnreadableLegacy");
        unreadableLegacy.Content = Label(store.FilePath, "HabitText");
        var top = new StackPanel { Children = { header, Label("메모 검색"), search, listStatus, unreadableLegacy } };
        SetDock(top, Dock.Top);
        layout.Children.Add(top);
        layout.Children.Add(new ScrollViewer { Content = notes, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        content.Content = layout;
        store.Changed += RefreshList;
        RefreshList();
    }

    private void RefreshList()
    {
        if (disposed) return;
        try
        {
            var terms = search.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var journal = store.ReadJournal();
            var culture = CultureInfo.GetCultureInfo("ko-KR").CompareInfo;
            bool Matches(string text) => terms.All(term => culture.IndexOf(text, term, CompareOptions.IgnoreCase) >= 0);
            var rows = journal.Notes.Values.Where(note => note.IsArchived == archived && Matches(SearchText(note)))
                .OrderByDescending(note => !archived && note.IsPinned).ThenByDescending(note => note.UpdatedAt);
            var focused = (Keyboard.FocusedElement as FrameworkElement)?.Tag as string;
            notes.Children.Clear();
            foreach (var note in rows) notes.Children.Add(MemoRow(note));
            if (!archived && Matches(RecoveryOnlyTitle))
                foreach (var id in journal.CompositionDrafts.Keys.Where(id => !journal.Notes.ContainsKey(id)).Order(StringComparer.Ordinal))
                    notes.Children.Add(RecoveryOnlyRow(id));
            if (focused != null)
            {
                var visible = notes.Children.OfType<Border>().SelectMany(row => ((DockPanel)row.Child).Children.OfType<Button>());
                visible.FirstOrDefault(button => Equals(button.Tag, focused))?.Focus();
            }
            listStatus.Text = notes.Children.Count > 0 ? "이 PC의 게스트 메모" :
                terms.Length > 0 ? "검색 결과가 없어요." : archived ? "보관한 메모가 없어요." : "아직 메모가 없어요.";
            var unreadableCount = journal.UnreadableLegacyUtf16.Count;
            unreadableLegacy.Header = $"열 수 없는 이전 메모 {unreadableCount}개를 보존했어요. 보관 위치 보기";
            unreadableLegacy.Visibility = unreadableCount > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        catch (Exception error) when (IsStorageError(error))
        {
            listStatus.Text = "이 PC의 메모 저장소를 확인하지 못했어요.";
            unreadableLegacy.Visibility = Visibility.Collapsed;
        }
    }

    private Border RecoveryOnlyRow(string id)
    {
        var open = ActionButton(RecoveryOnlyTitle, () => openMemo(new(id, true)));
        open.Tag = "open/" + id;
        AutomationProperties.SetName(open, RecoveryOnlyTitle + " · 복구 열기");
        var row = new DockPanel { Children = { open } };
        var card = MemoCard(row);
        card.SetResourceReference(Border.BorderBrushProperty, "HabitMint");
        return card;
    }

    private Border MemoRow(GuestMemo note)
    {
        var (title, body) = Split(note.Content);
        if (title.Length == 0) title = "제목 없는 메모";
        var preview = note.IsChecklist
            ? $"체크리스트 · {note.ExtraItems("checklistItems").Count(item => item.ValueKind == JsonValueKind.Object &&
                item.TryGetProperty("isChecked", out var value) && value.ValueKind == JsonValueKind.True)}/{note.ExtraItems("checklistItems").Count()} 완료"
            : string.IsNullOrWhiteSpace(body) ? "내용 없음" : body.Trim();
        var description = Label(preview);
        description.TextTrimming = TextTrimming.CharacterEllipsis;
        description.TextWrapping = TextWrapping.NoWrap;
        description.Visibility = presentation.VisibilityFor(note.IsChecklist ? "memo-checklist" : "memo-body");
        var heading = Label(title, "HabitText");
        heading.FontWeight = FontWeights.SemiBold;
        heading.TextTrimming = TextTrimming.CharacterEllipsis;
        heading.TextWrapping = TextWrapping.NoWrap;
        var copy = new StackPanel { Children = { heading, description } };
        if (note.NeedsReview) copy.Children.Add(Label("이 PC의 변경 · 확인 필요"));

        var open = ActionButton(title, () =>
        {
            if (archived) UpdateFromList(note, note with { IsArchived = false });
            else openMemo(new(note.Id, false));
        });
        open.Tag = "open/" + note.Id;
        open.Content = copy;
        open.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        AutomationProperties.SetName(open, title + (archived ? " 복원" : " 열기"));
        var row = new DockPanel();
        if (!archived && presentation.VisibilityFor("memo-pin") == Visibility.Visible)
        {
            var pin = ActionButton(note.IsPinned ? "고정 해제" : "고정", () => UpdateFromList(note, note with { IsPinned = !note.IsPinned }));
            pin.Tag = "pin/" + note.Id;
            AutomationProperties.SetName(pin, title + (note.IsPinned ? " 고정 해제" : " 고정"));
            SetDock(pin, Dock.Right);
            row.Children.Add(pin);
        }
        row.Children.Add(open);
        var card = MemoCard(row);
        card.BorderBrush = Swatch(note.Color);
        return card;
    }

    private static Border MemoCard(DockPanel row) => new() { BorderThickness = new Thickness(3, 0, 0, 0),
        CornerRadius = new CornerRadius(4), Margin = new Thickness(0, 0, 0, 3), Child = row };

    private void UpdateFromList(GuestMemo previous, GuestMemo next)
    {
        try { store.Save(previous, next, creating: false); }
        catch (Exception error) when (IsStorageError(error)) { listStatus.Text = "메모의 변경을 저장하지 못했어요. 다시 시도해 주세요."; }
    }

    private static string SearchText(GuestMemo memo) => string.Join(' ', new[] { memo.Content }
        .Concat(memo.ExtraItems("tags").Where(tag => tag.ValueKind == JsonValueKind.String).Select(tag => tag.GetString()))
        .Concat(memo.ExtraItems("checklistItems").Where(item => item.ValueKind == JsonValueKind.Object &&
            item.TryGetProperty("text", out var value) && value.ValueKind == JsonValueKind.String).Select(item => item.GetProperty("text").GetString())));

    private void StartMemo() => openMemo(new(Guid.NewGuid().ToString("D"), true));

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

    private static Brush Swatch(string color)
    {
        var (_, rgb) = Colors[color];
        var brush = new SolidColorBrush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
        brush.Freeze();
        return brush;
    }

    public void Dispose()
    {
        disposed = true;
        saveTimer.Stop();
        store.Changed -= RefreshList;
        lifetime.Cancel();
        lifetime.Dispose();
    }
}
