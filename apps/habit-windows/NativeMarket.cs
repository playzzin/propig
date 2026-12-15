using System.Globalization;
using System.IO;
using System.Net.NetworkInformation;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace ProPig.Habits;

internal sealed partial class NativeMarket : Grid, IDisposable
{
    private static readonly CultureInfo Korean = CultureInfo.GetCultureInfo("ko-KR");
    private readonly ProPigWindow owner;
    private readonly FirebaseHabits firebase;
    private readonly string? uid;
    private readonly Action? checkAccount;
    private readonly Func<string, CancellationToken, Task<string>> createSession;
    private readonly Func<Task> reconnect;
    private readonly Func<bool> networkAvailable;
    private readonly WidgetSettingsFile<NativeMarketSnapshot> cache;
    private readonly StackPanel panel = new() { Margin = new Thickness(10, 8, 10, 10) };
    private readonly StackPanel rows = new(), indexRows = new(), stockRows = new();
    private readonly TextBlock status = Label("");
    private readonly ContentControl refreshHost = new() { Width = 1, Height = 1, Visibility = Visibility.Hidden };
    private readonly DispatcherTimer deadline = new() { Interval = TimeSpan.FromSeconds(35) };
    private readonly DispatcherTimer age = new(DispatcherPriority.Background);
    private readonly Button search, chart;
    private readonly HashSet<string> receivedCodes = new(StringComparer.Ordinal);
    private IDisposable? refreshRenderer, detailsRenderer;
    private ProPigWindow? details;
    private NativeMarketSnapshot snapshot = new();
    private string? result;
    private int updates;
    private bool readingCache = true, refreshing, storageFailed, disposed;

    internal bool IsReady => !readingCache;

    internal NativeMarket(ProPigWindow owner, FirebaseHabits firebase, string? uid,
        Func<string, CancellationToken, Task<string>> createSession, Func<Task> reconnect, Func<bool>? networkAvailable = null)
    {
        this.owner = owner;
        this.firebase = firebase;
        this.uid = uid;
        this.createSession = createSession;
        this.reconnect = reconnect;
        this.networkAvailable = networkAvailable ?? NetworkInterface.GetIsNetworkAvailable;
        checkAccount = uid == null ? null : firebase.MemoSessionGuard(uid);
        cache = NativeMarketSnapshot.Cache(firebase.DataDirectory, uid);
        AutomationProperties.SetName(this, "국내 증시");
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        var scroll = new ScrollViewer { Content = panel, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        scroll.SetResourceReference(StyleProperty, "HabitScrollViewer");
        scroll.SetResourceReference(Control.FontFamilyProperty, "GeuttunFontSans");
        Children.Add(scroll);
        Children.Add(refreshHost);
        var heading = Label("KRX 관심 종목");
        heading.FontWeight = FontWeights.SemiBold;
        heading.VerticalAlignment = VerticalAlignment.Center;
        refresh = Button("시세 새로고침", RequestRefresh);
        refresh.Margin = new(5, 0, 0, 0); refresh.Padding = new(6, 3, 6, 3); refresh.MinHeight = 25;
        AutomationProperties.SetAutomationId(refresh, "MarketWatchRefresh");
        DockPanel.SetDock(refresh, Dock.Right);
        panel.Children.Add(new DockPanel { Children = { refresh, heading } });
        status.Margin = new(0, 3, 0, 0);
        AutomationProperties.SetAutomationId(status, "MarketWatchStatus");
        panel.Children.Add(status);
        receipt.FontSize = 11;
        receipt.SetResourceReference(TextBlock.ForegroundProperty, "HabitMuted");
        AutomationProperties.SetAutomationId(receipt, "MarketWatchLastReceipt");
        panel.Children.Add(receipt);
        rows.Children.Add(indexRows);
        rows.Children.Add(stockRows);
        panel.Children.Add(rows);
        panel.Children.Add(QuoteDetail());
        var actions = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        actions.Children.Add(Button("시세 연결 설정", () => OpenDetails("settings")));
        search = Button("종목 검색", () => OpenDetails("search"));
        chart = Button("전체 차트", () => OpenDetails("chart"));
        actions.Children.Add(search);
        actions.Children.Add(chart);
        panel.Children.Add(actions);
        deadline.Tick += (_, _) => { FinishRefresh(); result = "failed"; Paint(); };
        age.Tick += (_, _) => Paint();
        IsVisibleChanged += (_, _) => MarketActivityChanged();
        owner.StateChanged += MarketWindowStateChanged;
        owner.WidgetCollapseChanged += MarketActivityChanged;
        Loaded += ReadCache;
        Paint();
    }

    internal void ApplyPresentation(DesktopWidgetPlacement placement)
    {
        var scale = WidgetPresentation.ValidScale(placement.ScalePercent) / 100d;
        panel.LayoutTransform = new ScaleTransform(scale, scale);
        indexRows.Visibility = placement.IsVisible("indices") ? Visibility.Visible : Visibility.Collapsed;
        search.Visibility = placement.IsVisible("search") ? Visibility.Visible : Visibility.Collapsed;
        chart.Visibility = placement.IsVisible("chart") ? Visibility.Visible : Visibility.Collapsed;
        Paint();
    }

    private bool IsCurrent()
    {
        if (disposed || firebase.Uid != uid) return false;
        try { checkAccount?.Invoke(); return true; }
        catch (OperationCanceledException) { return false; }
    }

    private async void ReadCache(object sender, RoutedEventArgs args)
    {
        Loaded -= ReadCache;
        var before = updates;
        try
        {
            var saved = await Task.Run(() => cache.ReadOrUpdate(() => new(), inspect: NativeMarketSnapshot.VerifyCache));
            if (IsCurrent() && before == updates) snapshot = saved;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            if (IsCurrent() && before == updates) storageFailed = true;
        }
        finally
        {
            readingCache = false;
            if (IsCurrent()) Paint();
        }
    }

    internal void RequestRefresh()
    {
        if (!IsCurrent() || refreshing) return;
        if (details != null)
        {
            MarketCommand("refresh");
            return;
        }
        receivedCodes.Clear();
        if (!networkAvailable())
        {
            result = "offline";
            Paint();
            return;
        }
        refreshing = true;
        result = null;
        var (view, renderer) = CreateRenderer(true, () => { FinishRefresh(); RequestRefresh(); });
        refreshRenderer = renderer;
        refreshHost.Content = view;
        deadline.Start();
        Paint();
    }

    private void MarketCommand(string action)
    {
        if (detailsRenderer is PublicWidgetView guest) guest.MarketCommand(action);
        else if (detailsRenderer is DesktopWorkspace account) account.MarketCommand(action);
        if (details is not { } window) return;
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        window.Activate();
    }

    private void OpenDetails(string section)
    {
        if (!IsCurrent()) return;
        if (details != null)
        {
            MarketCommand(section);
            return;
        }
        FinishRefresh();
        var window = new ProPigWindow("국내 증시 · 시세 연결과 차트", 760, 670)
        {
            Owner = owner,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false
        };
        details = window;
        void Attach()
        {
            if (!IsCurrent() || details != window) return;
            window.Content = null;
            detailsRenderer?.Dispose();
            var (view, renderer) = CreateRenderer(false, Attach, section);
            detailsRenderer = renderer;
            window.Content = view;
        }
        window.Closed += (_, _) =>
        {
            details = null;
            window.Content = null;
            detailsRenderer?.Dispose();
            detailsRenderer = null;
        };
        Attach();
        window.Show();
        Paint();
    }

    internal void OpenInlineSettings(ContentControl host, string section, Func<bool> current)
    {
        if (!IsCurrent() || !current()) return;
        IDisposable? inline = null;
        void Detach()
        {
            var old = inline;
            inline = null;
            host.Content = null;
            old?.Dispose();
        }
        void Attach()
        {
            if (!IsCurrent() || !current()) return;
            Detach();
            var (view, definition) = CreateRenderer(false, Attach, section, () => current() ? inline : null);
            inline = definition;
            host.Content = view;
        }
        host.Unloaded += (_, _) =>
        {
            Detach();
            Dispose();
        };
        Attach();
    }

    private (FrameworkElement View, IDisposable Renderer) CreateRenderer(bool snapshotOnly, Action retry, string? section = null,
        Func<IDisposable?>? activeRenderer = null)
    {
        IDisposable? instance = null;
        bool Active() => IsCurrent() && instance != null &&
            ReferenceEquals(activeRenderer == null ? (snapshotOnly ? refreshRenderer : detailsRenderer) : activeRenderer(), instance);
        void Receive(NativeMarketSnapshot update)
        {
            if (!Active()) return;
            ApplySnapshot(update);
            if (snapshotOnly) Dispatcher.BeginInvoke(DispatcherPriority.Normal, () =>
            {
                if (!Active()) return;
                FinishRefresh();
                Paint();
            });
        }
        var bridge = new MarketWidgetBridge(snapshotOnly, Active, Receive, section);
        if (uid == null)
        {
            var view = new PublicWidgetView(DesktopSurface.Market, "국내 증시", firebase.DataDirectory, retry, null, bridge);
            instance = view;
            return (view, view);
        }
        var workspace = new DesktopWorkspace(firebase, uid, DesktopSurface.Market, retry, reconnect,
            createWorkspaceSession: createSession, marketBridge: bridge);
        instance = workspace;
        return (workspace, workspace);
    }

    internal void ApplySnapshot(NativeMarketSnapshot update)
    {
        if (!IsCurrent() || !update.IsValid()) return;
        updates++;
        result = update.Status;
        var now = DateTimeOffset.UtcNow;
        if (update.Watchlist.Length != 0)
        {
            snapshot.Merge(update, uid == null, now);
            try
            {
                snapshot = cache.ReadOrUpdate(() => new(), persisted =>
                {
                    if (!persisted.IsValid())
                    {
                        persisted.Watchlist = [];
                        persisted.Quotes = [];
                        persisted.ListRevision = -1;
                    }
                    persisted.Merge(update, uid == null, now);
                }, replaceInvalid: true, shouldWrite: IsCurrent);
                storageFailed = false;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
            {
                storageFailed = true;
            }
        }
        receivedCodes.Clear();
        var arrived = now.ToUnixTimeMilliseconds();
        foreach (var quote in update.Quotes)
        {
            if (quote.QuotedAt <= arrived + 300_000 && snapshot.Quotes.Contains(quote with { QuotedAt = Math.Min(quote.QuotedAt, arrived) }))
                receivedCodes.Add(quote.Code);
        }
        Paint();
    }

    private void FinishRefresh()
    {
        refreshing = false;
        deadline.Stop();
        refreshHost.Content = null;
        refreshRenderer?.Dispose();
        refreshRenderer = null;
    }

    private void Paint()
    {
        var now = DateTimeOffset.UtcNow;
        var items = snapshot.Watchlist.Length == 0 ? NativeMarketSnapshot.Indices : snapshot.Watchlist;
        var visible = items.Where(item => item.Kind != "index" || indexRows.Visibility != Visibility.Collapsed).ToArray();
        var visibleCodes = visible.Select(item => item.Code).ToHashSet(StringComparer.Ordinal);
        var quotes = snapshot.Quotes.Where(quote => visibleCodes.Contains(quote.Code)).ToArray();
        bool hasSavedQuotes = quotes.Any(quote => !receivedCodes.Contains(quote.Code));
        bool hasRecent = quotes.Any(quote => receivedCodes.Contains(quote.Code));
        bool stale = quotes.Any(quote => now - DateTimeOffset.FromUnixTimeMilliseconds(quote.QuotedAt) >= NativeMarketSnapshot.StaleAfter);
        var text = refreshing ? "시세를 확인하는 중이에요." : result switch
        {
            "ready" => hasRecent ? "최근 조회 시세" : "현재 종목의 새 시세가 없습니다.",
            "partial" => "일부 시세를 가져오지 못했습니다.",
            "empty" => "조회된 시세가 없습니다.",
            "unconnected" => "시세 연결이 필요합니다.",
            "offline" => "오프라인입니다.",
            "failed" => "시세를 확인하지 못했습니다.",
            _ when readingCache => "이 PC의 시세를 여는 중이에요.",
            _ when !networkAvailable() => "오프라인입니다.",
            _ when quotes.Length == 0 => "저장된 시세가 없습니다.",
            _ => "마지막으로 저장한 시세"
        };
        if (hasSavedQuotes && result != null)
            text += !hasRecent ? " 저장된 시세를 표시합니다." : " 일부 종목은 저장된 시세입니다.";
        if (stale) text += " 오래된 시세가 있습니다.";
        if (storageFailed) text += " 이 PC의 시세 저장소를 확인할 수 없습니다.";
        if (visible.Length == 0 && !readingCache) text += " 표시할 관심 종목이 없습니다. 위젯의 표시 항목을 확인해 주세요.";
        status.Text = text;
        refresh.IsEnabled = !refreshing;
        PaintQuotes(visible, quotes);
        UpdateAgeTimer(now);
    }

    private void MarketWindowStateChanged(object? sender, EventArgs args) => MarketActivityChanged();

    private void MarketActivityChanged()
    {
        if (IsCurrent() && IsVisible && !owner.IsWidgetCollapsed && owner.WindowState != WindowState.Minimized) Paint();
        else age.Stop();
    }

    private void UpdateAgeTimer(DateTimeOffset now)
    {
        age.Stop();
        if (!IsCurrent() || !IsVisible || owner.IsWidgetCollapsed || owner.WindowState == WindowState.Minimized) return;
        var next = snapshot.Quotes.Select(quote => NativeMarketSnapshot.StaleAfter - (now - DateTimeOffset.FromUnixTimeMilliseconds(quote.QuotedAt)))
            .Where(remaining => remaining > TimeSpan.Zero).DefaultIfEmpty().Min();
        if (next == TimeSpan.Zero) return;
        age.Interval = TimeSpan.FromMilliseconds(Math.Clamp(next.TotalMilliseconds, 1, NativeMarketSnapshot.StaleAfter.TotalMilliseconds));
        age.Start();
    }

    private static TextBlock Label(string text)
    {
        var label = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap };
        label.SetResourceReference(TextBlock.ForegroundProperty, "HabitText");
        return label;
    }

    private static Button Button(string label, Action action)
    {
        var button = new Button { Content = label, Margin = new Thickness(0, 3, 4, 0) };
        button.SetResourceReference(StyleProperty, "HabitButton");
        AutomationProperties.SetName(button, label);
        button.Click += (_, _) => action();
        return button;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        Loaded -= ReadCache;
        age.Stop();
        owner.StateChanged -= MarketWindowStateChanged;
        owner.WidgetCollapseChanged -= MarketActivityChanged;
        FinishRefresh();
        details?.Close();
    }
}
