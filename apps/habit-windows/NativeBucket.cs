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
    private readonly ProgressBar progress = new() { Height = 6, Margin = new Thickness(0, 2, 0, 5), Focusable = false };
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
        progress.SetResourceReference(ForegroundProperty, "HabitMint");
        progress.SetResourceReference(BackgroundProperty, "GeuttunBrushChromeProgressTrack");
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
        panel.Children.Add(summary);
        panel.Children.Add(progressLabel);
        panel.Children.Add(progress);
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
        summary.Text = snapshot == null ? "" : $"전체 {items.Length} · 계획 {items.Length - done - underway} · 진행 {underway} · 달성 {done}";
        summary.Visibility = snapshot == null ? Visibility.Collapsed : Visibility.Visible;
        progress.Value = percent;
        progressLabel.Text = $"달성률 {percent}%";
        AutomationProperties.SetName(progress, progressLabel.Text);
        UpdateProgressVisibility();
        pageLabel.Text = $"{page + 1}/{pages}";
        previous.IsEnabled = page > 0;
        next.IsEnabled = page + 1 < pages;
        ((WrapPanel)previous.Parent).Visibility = pages > 1 ? Visibility.Visible : Visibility.Collapsed;
        rows.Children.Clear();
        if (snapshot != null && items.Length == 0) rows.Children.Add(Label("표시할 버킷리스트 항목이 없어요."));
        foreach (var item in items.Skip(page * PageSize).Take(PageSize))
        {
            var category = categories.GetValueOrDefault(item.Category);
            var status = item.Status switch { "done" => "달성", "progress" => "진행", _ => "계획" };
            var priority = item.Priority switch { "high" => "높음", "low" => "낮음", _ => "보통" };
            var heading = Label(string.IsNullOrWhiteSpace(item.Title) ? "제목 없는 버킷리스트" : item.Title);
            heading.FontWeight = FontWeights.SemiBold;
            var metadata = Label($"{status} · {category?.Label ?? BucketFirestore.DefaultCategoryLabel(item.Category)} · 우선순위 {priority}");
            metadata.SetResourceReference(TextBlock.ForegroundProperty, "HabitMuted");
            var row = new StackPanel { Children = { heading, metadata } };
            if (item.Note.Length != 0) row.Children.Add(Label(item.Note));
            if (showDates)
            {
                if (DateOnly.TryParseExact(item.TargetDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var target))
                    row.Children.Add(Label($"목표일 {target:yyyy-MM-dd}"));
                if (item.Status == "done" && item.Completed is { } completed)
                    row.Children.Add(Label($"달성일 {completed.ToLocalTime():yyyy-MM-dd}"));
            }
            var card = new Border { Child = row, Padding = new Thickness(0, 5, 0, 3), BorderThickness = new Thickness(0, 0, 0, 1) };
            card.SetResourceReference(Border.BorderBrushProperty, "HabitLine");
            rows.Children.Add(card);
        }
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
