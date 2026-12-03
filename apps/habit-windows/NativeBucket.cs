using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Grpc.Core;

namespace ProPig.Habits;

internal sealed class NativeBucket : ScrollViewer, IDisposable
{
    private const int PageSize = 30;
    private readonly BucketCache cache;
    private readonly BucketFirestore cloud;
    private readonly Action checkSession;
    private readonly Task? sessionReady;
    private readonly CancellationTokenSource lifetime = new();
    private readonly StackPanel panel = new() { Margin = new Thickness(10, 8, 10, 10) };
    private readonly StackPanel rows = new();
    private readonly TextBlock state = Label(""), summary = Label(""), progressLabel = Label(""), pageLabel = Label("");
    // 진행 막대: 달성(초록)·진행(파랑)·계획(회색) 비율을 웹 /bucket-list와 같은 순서와 색 의미로 보여 준다.
    private readonly Grid progress = new() { Height = 6, Margin = new Thickness(0, 4, 0, 6), ClipToBounds = true };
    private readonly WrapPanel statusChips = new() { Margin = new Thickness(0, 2, 0, 0) };
    private readonly Border overview = new()
    {
        CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 8, 10, 8), Margin = new Thickness(0, 4, 0, 8), BorderThickness = new Thickness(1),
    };
    private readonly Button editor, previous, next, reconnect;
    private BucketSnapshot? snapshot;
    private bool showDates = true, showProgress = true, disposed, cacheFailed;
    private int page;

    internal bool IsReady { get; private set; }

    internal NativeBucket(BucketCache cache, BucketFirestore cloud, Action checkSession, Action openEditor, Func<Task> reconnectAccount,
        Task? sessionReady = null)
    {
        this.cache = cache;
        this.cloud = cloud;
        this.checkSession = checkSession;
        this.sessionReady = sessionReady;
        SetResourceReference(StyleProperty, "HabitScrollViewer");
        SetResourceReference(FontFamilyProperty, "GeuttunFontSans");
        AutomationProperties.SetName(this, "버킷리스트");
        AutomationProperties.SetLiveSetting(state, AutomationLiveSetting.Polite);
        state.SetResourceReference(TextBlock.ForegroundProperty, "HabitMuted");
        progress.SetResourceReference(Panel.BackgroundProperty, "GeuttunBrushChromeProgressTrack");
        overview.SetResourceReference(Border.BackgroundProperty, "GeuttunBrushSurfaceSunken");
        overview.SetResourceReference(Border.BorderBrushProperty, "HabitLine");
        progressLabel.FontWeight = FontWeights.Bold;
        progressLabel.FontSize = 15;
        summary.SetResourceReference(TextBlock.ForegroundProperty, "HabitMuted");
        summary.FontSize = 11;
        summary.HorizontalAlignment = HorizontalAlignment.Right;
        summary.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(summary, Dock.Right);
        overview.Child = new StackPanel
        {
            Children = { new DockPanel { LastChildFill = true, Children = { summary, progressLabel } }, progress, statusChips },
        };
        Content = panel;
        editor = Button("전체 편집 및 분류 관리", openEditor);
        reconnect = Button("계정 연결 확인", async () => { if (Current()) await reconnectAccount(); });
        reconnect.Visibility = Visibility.Collapsed;
        previous = Button("이전", () => MovePage(-1));
        next = Button("다음", () => MovePage(1));
        AutomationProperties.SetName(previous, "이전 목록");
        AutomationProperties.SetName(next, "다음 목록");
        panel.Children.Add(editor);
        panel.Children.Add(new WrapPanel { Children = { previous, pageLabel, next } });
        panel.Children.Add(state);
        panel.Children.Add(reconnect);
        panel.Children.Add(overview);
        panel.Children.Add(rows);
        Loaded += Start;
    }

    internal void ApplyPresentation(DesktopWidgetPlacement placement)
    {
        var scale = WidgetPresentation.ValidScale(placement.ScalePercent) / 100d;
        panel.LayoutTransform = new ScaleTransform(scale, scale);
        var dates = placement.IsVisible("dates");
        showProgress = placement.IsVisible("progress");
        if (dates == showDates) { UpdateProgressVisibility(); return; }
        showDates = dates;
        Paint();
    }

    private async void Start(object sender, RoutedEventArgs args)
    {
        Loaded -= Start;
        var cancel = lifetime.Token;
        if (!Current()) return;
        try { snapshot = cache.Read(); }
        catch (Exception error) when (DiskError(error)) { cacheFailed = true; }
        Paint();
        IsReady = true;
        Connecting();

        var delay = 1;
        try
        {
            if (sessionReady != null) await sessionReady.WaitAsync(cancel);
            while (Current())
            {
                try
                {
                    await cloud.WatchAsync(Receive, () =>
                    {
                        if (!Current()) return;
                        delay = 1;
                        state.Text = cacheFailed ? "계정에 연결됐어요. 이 PC에 목록을 저장하지 못했어요." : "계정에 연결됐어요.";
                    }, cancel);
                }
                catch (Exception) when (cancel.IsCancellationRequested || !Current()) { return; }
                catch (Exception error) when (RequiresSignIn(error))
                {
                    snapshot = null;
                    try { cache.Write(null, checkSession); }
                    catch (Exception disk) when (DiskError(disk)) { }
                    Paint();
                    state.Text = "버킷리스트를 보려면 계정 연결을 다시 확인해 주세요.";
                    reconnect.Visibility = Visibility.Visible;
                    return;
                }
                catch (Exception error) when (DiskError(error) || error is RpcException or HttpRequestException or TaskCanceledException)
                {
                    if (error is RpcException { StatusCode: StatusCode.InvalidArgument or StatusCode.FailedPrecondition }) cloud.Reset();
                    Connecting();
                }
                await Task.Delay(TimeSpan.FromSeconds(delay), cancel);
                delay = Math.Min(30, delay * 2);
            }
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested || !Current()) { }
    }

    private bool Receive(BucketSnapshot update)
    {
        if (!Current()) return false;
        if (snapshot?.ReadAt > update.ReadAt) { cloud.Reset(); return false; }
        snapshot = update;
        try { cache.Write(update, checkSession); cacheFailed = false; }
        catch (Exception error) when (DiskError(error)) { cacheFailed = true; }
        Paint();
        return true;
    }

    private bool Current()
    {
        if (disposed) return false;
        try { checkSession(); return true; }
        catch (OperationCanceledException)
        {
            if (snapshot != null) { snapshot = null; Paint(); }
            editor.IsEnabled = reconnect.IsEnabled = false;
            state.Text = "계정이 변경됐어요.";
            return false;
        }
    }

    private void Connecting() => state.Text = snapshot is { } saved
        ? $"연결 대기 중 · 이 PC에 저장된 목록 ({saved.ReadAt.ToLocalTime():MM-dd HH:mm})"
        : cacheFailed ? "이 PC에 저장된 목록을 읽지 못했어요. 연결을 기다리고 있어요."
        : "연결을 기다리고 있어요. 이 PC에 저장된 목록이 없어요.";

    private void MovePage(int step)
    {
        var source = step > 0 ? next : previous;
        var hadFocus = source.IsKeyboardFocused;
        page += step;
        Paint();
        if (hadFocus && !source.IsEnabled) Keyboard.Focus(step > 0 ? previous : next);
        ScrollToTop();
    }

    private void Paint()
    {
        var items = snapshot?.Items ?? [];
        var categories = (snapshot?.Categories ?? []).GroupBy(category => category.Id)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
        var done = items.Count(item => item.Status == "done");
        var underway = items.Count(item => item.Status == "progress");
        var percent = items.Length == 0 ? 0 : (int)Math.Round(done * 100d / items.Length, MidpointRounding.AwayFromZero);
        var pages = Math.Max(1, (items.Length + PageSize - 1) / PageSize);
        page = Math.Clamp(page, 0, pages - 1);
        var planned = items.Length - done - underway;
        summary.Text = snapshot == null ? "" : $"전체 {items.Length}";
        overview.Visibility = snapshot == null ? Visibility.Collapsed : Visibility.Visible;
        PaintProgress(done, underway, planned);
        progressLabel.Text = $"달성률 {percent}%";
        AutomationProperties.SetName(progress, $"{progressLabel.Text}, 계획 {planned} · 진행 {underway} · 달성 {done}");
        statusChips.Children.Clear();
        foreach (var (status, count) in new[] { ("planned", planned), ("progress", underway), ("done", done) })
            statusChips.Children.Add(StatusChip(status, count));
        UpdateProgressVisibility();
        pageLabel.Text = $"{page + 1}/{pages}";
        previous.IsEnabled = page > 0;
        next.IsEnabled = page + 1 < pages;
        ((WrapPanel)previous.Parent).Visibility = pages > 1 ? Visibility.Visible : Visibility.Collapsed;
        rows.Children.Clear();
        if (snapshot != null && items.Length == 0) rows.Children.Add(Label("표시할 버킷리스트 항목이 없어요."));
        var today = DateOnly.FromDateTime(DateTime.Now);
        foreach (var item in items.Skip(page * PageSize).Take(PageSize))
        {
            var category = categories.GetValueOrDefault(item.Category);
            var accent = CategoryColor(category?.Color);
            var status = StatusLabel(item.Status);
            var heading = Label(string.IsNullOrWhiteSpace(item.Title) ? "제목 없는 버킷리스트" : item.Title);
            heading.FontWeight = FontWeights.SemiBold;
            heading.Margin = new Thickness(0);
            if (item.Status == "done") heading.SetResourceReference(TextBlock.ForegroundProperty, "HabitMuted");
            var glyph = new TextBlock
            {
                Text = item.Status switch { "done" => "✓", "progress" => "◐", _ => "○" },
                FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 5, 0), VerticalAlignment = VerticalAlignment.Top,
            };
            glyph.SetResourceReference(TextBlock.ForegroundProperty, StatusBrush(item.Status));
            AutomationProperties.SetName(glyph, status);
            var title = new DockPanel { LastChildFill = true };
            var hasTarget = DateOnly.TryParseExact(item.TargetDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var target);
            if (showDates && hasTarget)
            {
                var badge = DdayBadge(target.DayNumber - today.DayNumber, item.Status == "done");
                DockPanel.SetDock(badge, Dock.Right);
                title.Children.Add(badge);
            }
            DockPanel.SetDock(glyph, Dock.Left);
            title.Children.Add(glyph);
            title.Children.Add(heading);
            var priority = item.Priority == "high" ? " · 중요" : "";
            var metadata = Label($"{status} · {category?.Label ?? BucketFirestore.DefaultCategoryLabel(item.Category)}{priority}");
            metadata.SetResourceReference(TextBlock.ForegroundProperty, "HabitMuted");
            metadata.FontSize = 11;
            metadata.Margin = new Thickness(0);
            var dot = new Border
            {
                Width = 7, Height = 7, CornerRadius = new CornerRadius(4), Margin = new Thickness(0, 0, 5, 0), Background = accent,
                VerticalAlignment = VerticalAlignment.Center,
            };
            var metaLine = new DockPanel { Margin = new Thickness(0, 2, 0, 0), Children = { dot, metadata } };
            DockPanel.SetDock(dot, Dock.Left);
            var row = new StackPanel { Children = { title, metaLine } };
            if (item.Note.Length != 0)
            {
                var note = SmallLabel(item.Note);
                note.MaxHeight = 48;
                note.TextTrimming = TextTrimming.CharacterEllipsis;
                row.Children.Add(note);
            }
            if (showDates)
            {
                if (hasTarget) row.Children.Add(SmallLabel($"목표일 {target:yyyy-MM-dd}"));
                if (item.Status == "done" && item.Completed is { } completed)
                    row.Children.Add(SmallLabel($"달성일 {completed.ToLocalTime():yyyy-MM-dd}"));
            }
            // 분류 색 띠와 옅은 분류 색 배경. 반투명이라 위젯 테마와 투명도 설정이 그대로 비친다.
            var tint = accent is SolidColorBrush { Color: var color }
                ? new SolidColorBrush(Color.FromArgb(item.Status == "done" ? (byte)0x12 : (byte)0x22, color.R, color.G, color.B))
                : null;
            tint?.Freeze();
            var card = new Border
            {
                Child = row, Padding = new Thickness(8, 6, 8, 6), Margin = new Thickness(0, 0, 0, 6), CornerRadius = new CornerRadius(6),
                BorderThickness = new Thickness(3, 0, 0, 0), BorderBrush = accent,
            };
            if (tint != null) card.Background = tint;
            else card.SetResourceReference(Border.BackgroundProperty, "GeuttunBrushSurfaceSunken");
            rows.Children.Add(card);
        }
    }

    private void PaintProgress(int done, int underway, int planned)
    {
        progress.ColumnDefinitions.Clear();
        progress.Children.Clear();
        var column = 0;
        foreach (var (status, count) in new[] { ("done", done), ("progress", underway), ("planned", planned) })
        {
            if (count == 0) continue;
            progress.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(count, GridUnitType.Star) });
            var segment = new Border { Margin = new Thickness(column == 0 ? 0 : 1, 0, 0, 0) };
            segment.SetResourceReference(Border.BackgroundProperty, StatusBrush(status));
            if (status == "planned") segment.Opacity = 0.45;
            Grid.SetColumn(segment, column++);
            progress.Children.Add(segment);
        }
    }

    private static string StatusLabel(string status) => status switch { "done" => "달성", "progress" => "진행", _ => "계획" };
    private static string StatusBrush(string status) => status switch
    {
        "done" => "GeuttunBrushSuccess",
        "progress" => "GeuttunBrushInfo",
        _ => "GeuttunBrushTextMuted",
    };

    private static Border StatusChip(string status, int count)
    {
        var dot = new Border { Width = 6, Height = 6, CornerRadius = new CornerRadius(3), Margin = new Thickness(0, 0, 3, 0), VerticalAlignment = VerticalAlignment.Center };
        dot.SetResourceReference(Border.BackgroundProperty, StatusBrush(status));
        var text = new TextBlock { Text = $"{StatusLabel(status)} {count}", FontSize = 10.5, VerticalAlignment = VerticalAlignment.Center };
        text.SetResourceReference(TextBlock.ForegroundProperty, "HabitText");
        var chip = new Border
        {
            Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { dot, text } },
            Padding = new Thickness(5, 1, 6, 1), Margin = new Thickness(0, 2, 4, 0), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1),
        };
        chip.SetResourceReference(Border.BorderBrushProperty, "HabitLine");
        AutomationProperties.SetName(chip, text.Text);
        return chip;
    }

    // D-day 배지: 웹 카드와 같은 표기(D-12, D-DAY, D+3)와 색 의미(남음=파랑, 오늘=노랑, 지남=빨강, 달성=초록).
    private static Border DdayBadge(int days, bool done)
    {
        var text = days == 0 ? "D-DAY" : days > 0 ? $"D-{days}" : $"D+{-days}";
        var brush = done ? "GeuttunBrushSuccess" : days == 0 ? "GeuttunBrushWarning" : days > 0 ? "GeuttunBrushInfo" : "GeuttunBrushDanger";
        var label = new TextBlock { Text = text, FontSize = 10.5, FontWeight = FontWeights.Bold };
        label.SetResourceReference(TextBlock.ForegroundProperty, brush);
        var badge = new Border
        {
            Child = label, Padding = new Thickness(6, 0, 6, 1), Margin = new Thickness(6, 1, 0, 0), CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Top,
        };
        badge.SetResourceReference(Border.BorderBrushProperty, brush);
        AutomationProperties.SetName(badge, done ? $"{text}, 달성" : days == 0 ? "오늘이 목표일" : days > 0 ? $"목표일까지 {days}일" : $"목표일에서 {-days}일 지남");
        return badge;
    }

    private Brush CategoryColor(string? value)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(value) && ColorConverter.ConvertFromString(value) is Color color)
            {
                var brush = new SolidColorBrush(color);
                brush.Freeze();
                return brush;
            }
        }
        catch (FormatException) { }
        return TryFindResource("HabitMint") as Brush ?? Brushes.Gray;
    }

    private static TextBlock SmallLabel(string text)
    {
        var label = Label(text);
        label.FontSize = 11;
        label.Margin = new Thickness(0, 1, 0, 0);
        label.SetResourceReference(TextBlock.ForegroundProperty, "HabitMuted");
        return label;
    }

    private void UpdateProgressVisibility() => progressLabel.Visibility = progress.Visibility =
        showProgress && snapshot != null ? Visibility.Visible : Visibility.Collapsed;

    private static bool DiskError(Exception error) => error is IOException or InvalidDataException or UnauthorizedAccessException or JsonException;
    private static bool RequiresSignIn(Exception error) => error is FirebaseRefreshException { RequiresSignIn: true } ||
        error is not FirebaseRefreshException && error is (RpcException { StatusCode: StatusCode.PermissionDenied } or
            HttpRequestException { StatusCode: HttpStatusCode.Forbidden });

    private static TextBlock Label(string text)
    {
        var label = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 2) };
        label.SetResourceReference(TextBlock.ForegroundProperty, "HabitText");
        return label;
    }

    private Button Button(string text, Action action)
    {
        var button = new Button { Content = text, Margin = new Thickness(0, 3, 4, 3), HorizontalAlignment = HorizontalAlignment.Left };
        button.SetResourceReference(StyleProperty, "HabitButton");
        button.Click += (_, _) => { if (Current()) action(); };
        return button;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        Loaded -= Start;
        lifetime.Cancel();
        lifetime.Dispose();
    }
}
