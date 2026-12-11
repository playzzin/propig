using System.IO;
using System.Globalization;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;

namespace ProPig.Habits;

internal sealed class MarketWidget : DockPanel, IDisposable
{
    private enum Section { Domestic, Overseas, Crypto, Watchlist }

    internal const string Title = "증시·코인";
    internal const string QuoteOrigin = "https://m.stock.naver.com";
    internal const string DomesticPath = "/domestic/home/capitalization/total?domesticStockExchange=KRX";
    internal const string OverseasPath = "/worldstock/home/USA/marketValue/total";
    internal const string CryptoPath = "/crypto";
    private const string Loading = "공개 시세를 불러오는 중이에요.";
    private readonly string dataDirectory;
    private readonly Func<NativeMarket> createWatchlist;
    private readonly Func<bool> networkAvailable;
    private readonly TextBlock sourceLine = new() { FontSize = 11, Margin = new(8, 0, 8, 4), TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock failureText = new() { FontSize = 13, TextWrapping = TextWrapping.Wrap };
    private readonly StackPanel recover = new() { Margin = new(10, 8, 10, 5) };
    private readonly Dictionary<Section, DateTimeOffset> pageReceipts = new();
    private readonly ContentControl body = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch,
        VerticalContentAlignment = VerticalAlignment.Stretch };
    private readonly UniformGrid tabs = new() { Columns = 4, Margin = new Thickness(6, 6, 6, 5) };
    private readonly Button[] tabButtons;
    private readonly DispatcherTimer deadline = new() { Interval = TimeSpan.FromSeconds(25) };
    private WidgetWebHost? browser;
    private NativeMarket? watchlist;
    private DesktopWidgetPlacement? placement;
    private string address = QuoteOrigin + DomesticPath;
    private ulong? navigationId;
    private Section selected;
    private bool browserFailed, disposed;

    internal MarketWidget(string dataDirectory, Func<NativeMarket> createWatchlist, Func<bool>? networkAvailable = null)
    {
        this.dataDirectory = dataDirectory;
        this.createWatchlist = createWatchlist;
        this.networkAvailable = networkAvailable ?? NetworkInterface.GetIsNetworkAvailable;
        sourceLine.SetResourceReference(TextBlock.ForegroundProperty, "HabitMuted");
        AutomationProperties.SetAutomationId(sourceLine, "MarketPublicPageReceipt");
        AutomationProperties.SetName(sourceLine, "공개 시세 화면 연결 시각");
        sourceLine.ToolTip = "연결 시각은 이 PC에서 제공처 화면을 연 시각입니다. 실제 시세 기준시각은 종목 화면에서 확인해 주세요.";
        AutomationProperties.SetLiveSetting(failureText, AutomationLiveSetting.Polite);
        AutomationProperties.SetAutomationId(failureText, "MarketPublicFailure");
        var retry = RecoveryButton("다시 시도", "MarketPublicRetry", Refresh);
        var offline = RecoveryButton("저장된 관심 종목 보기", "MarketPublicOpenSaved", () =>
        {
            OpenWatchlist();
            tabButtons![(int)Section.Watchlist].Focus();
        });
        var choices = new WrapPanel { Children = { retry, offline } };
        recover.Children.Add(failureText); recover.Children.Add(choices);
        SetResourceReference(Control.FontFamilyProperty, "GeuttunFontSans");
        AutomationProperties.SetName(this, Title);
        AutomationProperties.SetName(tabs, "시세 보기");
        tabButtons =
        [
            CreateTab("국내", "국내 증시", () => OpenQuotes(DomesticPath)),
            CreateTab("해외", "해외 증시", () => OpenQuotes(OverseasPath)),
            CreateTab("코인", "코인 시세", () => OpenQuotes(CryptoPath)),
            CreateTab("관심 종목", "KRX 관심 종목", OpenWatchlist),
        ];
        for (int i = 0; i < tabButtons.Length; i++)
            AutomationProperties.SetAutomationId(tabButtons[i], "MarketTab" + (Section)i);
        tabs.PreviewKeyDown += NavigateTabs;
        UpdateTabs();
        SetDock(tabs, Dock.Top);
        SetDock(sourceLine, Dock.Top);
        Children.Add(tabs);
        Children.Add(sourceLine);
        Children.Add(body);
        Loaded += (_, _) => EnsureBrowser();
        body.SizeChanged += (_, _) => ApplyZoom();
        deadline.Tick += (_, _) => Fail("공개 시세 응답이 늦어지고 있습니다.");
    }

    private Button CreateTab(string label, string name, Action open)
    {
        var button = new Button { Content = label, ToolTip = name, Margin = new Thickness(1), Padding = new Thickness(3, 4, 3, 4) };
        AutomationProperties.SetName(button, name);
        button.Click += (_, _) => open();
        tabs.Children.Add(button);
        return button;
    }

    private static Button RecoveryButton(string title, string id, Action activate)
    {
        var button = new Button { Content = title, Margin = new(0, 6, 5, 0), Padding = new(7, 3, 7, 3), MinHeight = 28 };
        button.SetResourceReference(StyleProperty, "HabitButton");
        AutomationProperties.SetName(button, title);
        AutomationProperties.SetAutomationId(button, id);
        button.Click += (_, _) => activate();
        return button;
    }

    private void NavigateTabs(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.None || e.OriginalSource is not Button from) return;
        int idx = Array.IndexOf(tabButtons, from);
        if (idx < 0) return;
        int target = e.Key switch { Key.Left => (idx + tabButtons.Length - 1) % tabButtons.Length,
            Key.Right => (idx + 1) % tabButtons.Length, Key.Home => 0, Key.End => tabButtons.Length - 1, _ => -1 };
        if (target < 0) return;
        e.Handled = true;
        if (target != idx) tabButtons[target].RaiseEvent(new RoutedEventArgs(Button.ClickEvent, tabButtons[target]));
        tabButtons[target].Focus();
    }

    private void ShowSource()
    {
        sourceLine.Visibility = selected == Section.Watchlist ? Visibility.Collapsed : Visibility.Visible;
        sourceLine.Text = pageReceipts.TryGetValue(selected, out var receipt)
            ? "네이버페이 증권 · 화면 연결 " + receipt.ToOffset(TimeSpan.FromHours(9)).ToString("MM-dd HH:mm", CultureInfo.InvariantCulture) + " KST"
            : "네이버페이 증권 · 공개 시세";
        AutomationProperties.SetHelpText(sourceLine, sourceLine.Text + ". " + sourceLine.ToolTip);
    }

    private void UpdateTabs()
    {
        for (var index = 0; index < tabButtons.Length; index++)
        {
            var button = tabButtons[index];
            var active = (int)selected == index;
            button.SetResourceReference(StyleProperty, active ? "HabitPrimaryButton" : "HabitButton");
            AutomationProperties.SetItemStatus(button, active ? "선택됨" : "");
            button.IsTabStop = active;
        }
        ShowSource();
    }

    internal void ApplyPresentation(DesktopWidgetPlacement next)
    {
        placement = next;
        watchlist?.ApplyPresentation(next);
        ApplyZoom();
    }

    private void ApplyZoom()
    {
        if (browser?.View is not { CoreWebView2: not null } view || body.ActualWidth <= 0) return;
        var scale = WidgetPresentation.ValidScale(placement?.ScalePercent ?? 100) / 100d;
        // Keep the source page's mobile viewport usable at the widget's minimum width.
        var zoom = Math.Clamp(Math.Min(body.ActualWidth / 320, scale), 0.5, 2);
        if (Math.Abs(view.ZoomFactor - zoom) > 0.001) view.ZoomFactor = zoom;
    }

    private void OpenWatchlist()
    {
        if (disposed || selected == Section.Watchlist) return;
        selected = Section.Watchlist;
        UpdateTabs();
        RemoveBrowser();
        watchlist ??= createWatchlist();
        if (placement != null) watchlist.ApplyPresentation(placement);
        body.Content = watchlist;
    }

    private void OpenQuotes(string path)
    {
        if (disposed) return;
        UpdateAddress(QuoteOrigin + path);
        Refresh();
    }

    private void UpdateAddress(string location)
    {
        address = location;
        var path = new Uri(location).AbsolutePath;
        var next = path.StartsWith("/domestic/", StringComparison.Ordinal) ? Section.Domestic
            : path.StartsWith("/worldstock/", StringComparison.Ordinal) ? Section.Overseas
            : path == CryptoPath || path.StartsWith("/crypto/", StringComparison.Ordinal) ? Section.Crypto
            : selected;
        if (next == selected) return;
        selected = next;
        UpdateTabs();
    }

    internal void Refresh()
    {
        if (disposed) return;
        if (selected == Section.Watchlist)
        {
            watchlist?.RequestRefresh();
            return;
        }
        if (browserFailed) RemoveBrowser();
        if (!networkAvailable()) { Fail("오프라인입니다. 이 PC에 저장한 관심 종목 시세를 볼 수 있어요."); return; }
        if (browser?.View.CoreWebView2 is { } core) core.Navigate(address);
        else EnsureBrowser();
    }

    private async void EnsureBrowser()
    {
        if (disposed || !IsLoaded || selected == Section.Watchlist || browser != null || browserFailed) return;
        if (!networkAvailable()) { Fail("오프라인입니다. 이 PC에 저장한 관심 종목 시세를 볼 수 있어요."); return; }
        var host = new WidgetWebHost(Loading, new Thickness(12), () => { Refresh(); return Task.CompletedTask; });
        browser = host;
        host.View.Visibility = Visibility.Collapsed;
        body.Content = host;
        deadline.Start();
        try
        {
            var core = await host.InitializeAsync(dataDirectory, "MarketQuotes", profile: null, webMessages: false, appOwnedPage: false);
            if (!IsCurrent(host) || browserFailed || core == null) return;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsBuiltInErrorPageEnabled = false;
            core.NavigationStarting += (_, navigation) =>
            {
                navigation.Cancel = !IsCurrent(host) || browserFailed || !MayOpen(navigation.Uri);
                if (navigation.Cancel) return;
                address = navigation.Uri;
                navigationId = navigation.NavigationId;
                host.ShowLoading();
                deadline.Stop();
                deadline.Start();
            };
            core.SourceChanged += (_, change) =>
            {
                if (IsCurrent(host) && !browserFailed && !change.IsNewDocument && MayOpen(core.Source))
                    UpdateAddress(core.Source);
            };
            core.NavigationCompleted += (_, navigation) =>
            {
                if (!IsCurrent(host) || browserFailed || navigation.NavigationId != navigationId ||
                    navigation.WebErrorStatus == CoreWebView2WebErrorStatus.OperationCanceled) return;
                deadline.Stop();
                if (navigation.IsSuccess && navigation.HttpStatusCode is >= 200 and < 300 && MayOpen(core.Source))
                {
                    UpdateAddress(core.Source);
                    pageReceipts[selected] = DateTimeOffset.UtcNow;
                    ShowSource();
                    host.ShowContent();
                }
                else
                    Fail("공개 시세를 불러오지 못했습니다. 연결 상태를 확인해 주세요.");
            };
            core.NewWindowRequested += (_, request) =>
            {
                request.Handled = true;
                if (IsCurrent(host) && !browserFailed && request.IsUserInitiated && MayOpen(request.Uri))
                    core.Navigate(request.Uri);
            };
            core.DownloadStarting += (_, download) => download.Cancel = true;
            core.LaunchingExternalUriScheme += (_, launch) => launch.Cancel = true;
            core.ProcessFailed += (_, failure) =>
            {
                if (IsCurrent(host) && failure.ProcessFailedKind is CoreWebView2ProcessFailedKind.BrowserProcessExited
                    or CoreWebView2ProcessFailedKind.RenderProcessExited)
                    Fail("시세 화면이 종료되었습니다.");
            };
            ApplyZoom();
            core.Navigate(address);
        }
        catch (WebView2RuntimeNotFoundException)
        {
            if (IsCurrent(host)) Fail("공개 시세를 보려면 Microsoft Edge WebView2 Runtime이 필요합니다.");
        }
        catch (Exception error) when (error is IOException or InvalidOperationException or UnauthorizedAccessException or COMException)
        {
            if (IsCurrent(host)) Fail("공개 시세 화면을 시작하지 못했습니다.");
        }
    }

    // InPrivate browsing uses the original quote pages and their normal navigation. Only public market paths
    // can become the top-level document, so the widget cannot follow account, order or external-app links.
    internal static bool MayOpen(string? value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
            uri.Host != "m.stock.naver.com" || !uri.IsDefaultPort || uri.UserInfo.Length != 0) return false;
        return uri.AbsolutePath is "/" or CryptoPath or "/search"
            || uri.AbsolutePath.StartsWith("/domestic/", StringComparison.Ordinal)
            || uri.AbsolutePath.StartsWith("/worldstock/", StringComparison.Ordinal)
            || uri.AbsolutePath.StartsWith("/crypto/", StringComparison.Ordinal)
            || uri.AbsolutePath.StartsWith("/marketindex/", StringComparison.Ordinal)
            || uri.AbsolutePath.StartsWith("/search/", StringComparison.Ordinal);
    }

    private bool IsCurrent(WidgetWebHost host) => !disposed && ReferenceEquals(host, browser);

    private void Fail(string message)
    {
        if (disposed || selected == Section.Watchlist || browserFailed) return;
        deadline.Stop();
        browserFailed = true;
        failureText.Text = message;
        if (browser != null) browser.View.Visibility = Visibility.Collapsed;
        body.Content = recover;
    }

    private void RemoveBrowser()
    {
        deadline.Stop();
        var previous = browser;
        browser = null;
        browserFailed = false;
        navigationId = null;
        if (previous == null) return;
        body.Content = null;
        previous.Dispose();
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        RemoveBrowser();
        watchlist?.Dispose();
    }
}
