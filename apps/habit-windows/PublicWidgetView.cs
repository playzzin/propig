using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;

namespace ProPig.Habits;

internal sealed class PublicWidgetView : DockPanel, IDisposable
{
    private readonly Uri entry;
    private readonly string title;
    private readonly bool market;
    private readonly string? marketProfile;
    private readonly MarketWidgetBridge? marketBridge;
    private readonly string dataDirectory;
    private static readonly HashSet<string> SourcePages = new(StringComparer.Ordinal)
    {
        "https://www.data.go.kr/data/15094807/openapi.do",
        "https://www.data.go.kr/data/15094808/openapi.do",
    };

    private readonly WidgetWebHost host;
    private bool failed;
    private bool disposed;

    internal void MarketCommand(string action)
    {
        if (!failed && !disposed) marketBridge?.Command(entry, host.View.CoreWebView2, action);
    }

    // WebView2 appends this name to the IndexedDB paths in the Store app's data folder.
    internal static string AccountProfileName(string? uid) => uid == null
        ? "guest" : Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(uid)).AsSpan(0, 16));

    internal static void OpenMarketSource(CoreWebView2NewWindowRequestedEventArgs request)
    {
        if (!request.IsUserInitiated || !SourcePages.Contains(request.Uri)) return;
        try { Process.Start(new ProcessStartInfo(request.Uri) { UseShellExecute = true }); }
        catch (Win32Exception) { }
    }

    public PublicWidgetView(DesktopSurface surface, string title, string dataDirectory, Action retryLoad, string? uid,
        MarketWidgetBridge? marketBridge = null)
    {
        this.dataDirectory = dataDirectory;
        this.title = title;
        market = surface == DesktopSurface.Market;
        this.marketBridge = market ? marketBridge : null;
        marketProfile = market ? AccountProfileName(uid) : null;
        entry = new Uri(FirebaseHabits.WebOrigin + (surface switch
        {
            DesktopSurface.Market => "/propig/desktop/market",
            DesktopSurface.Calendar => "/propig/desktop/pc-widgets?public=calendar",
            _ => throw new ArgumentOutOfRangeException(nameof(surface))
        }));
        host = new(title + " 위젯을 여는 중…", new Thickness(14), () => { retryLoad(); return Task.CompletedTask; });
        host.View.Visibility = Visibility.Collapsed;
        Children.Add(host);
        Loaded += Start;
    }

    private async void Start(object sender, RoutedEventArgs args)
    {
        Loaded -= Start;
        try
        {
            var core = await host.InitializeAsync(dataDirectory, market ? "MarketWebView" : "PublicWidgetsWebView",
                marketProfile, webMessages: marketBridge != null);
            if (core == null || disposed || failed) return;
            core.NavigationStarting += (_, navigation) =>
            {
                navigation.Cancel = failed || !WidgetWebHost.IsEntry(entry, navigation.Uri) ||
                    (marketBridge != null && !marketBridge.AllowNavigation(navigation.NavigationId));
            };
            core.NewWindowRequested += (_, request) =>
            {
                request.Handled = true;
                if (market && WidgetWebHost.IsEntry(entry, core.Source) && marketBridge?.IsCurrent != false) OpenMarketSource(request);
            };
            core.NavigationCompleted += (_, navigation) =>
            {
                if (disposed || failed) return;
                if (navigation.IsSuccess && navigation.HttpStatusCode == 200)
                {
                    host.ShowContent();
                }
                else if (navigation.WebErrorStatus == CoreWebView2WebErrorStatus.OperationCanceled) return;
                else Fail(title + " 화면을 불러오지 못했습니다.");
            };
            core.ProcessFailed += (_, _) => Fail(title + " 화면이 닫혔습니다.");
            if (market)
            {
                await core.AddScriptToExecuteOnDocumentCreatedAsync(
                    "if (window === window.top) Object.defineProperty(window, '__geuttunMarketProfile', {value: 'persistent'});");
                if (disposed) return;
                if (marketBridge != null)
                {
                    core.WebMessageReceived += (_, args) =>
                    {
                        if (!disposed && !failed) marketBridge.Receive(entry, core.Source, args.Source, args.WebMessageAsJson);
                    };
                    await core.AddScriptToExecuteOnDocumentCreatedAsync(marketBridge.Script);
                    if (disposed) return;
                }
            }
            host.View.Source = entry;
        }
        catch (WebView2RuntimeNotFoundException)
        {
            Fail("이 위젯을 열려면 Microsoft Edge WebView2 Runtime이 필요합니다.");
        }
        catch (Exception error) when (error is InvalidOperationException or IOException or UnauthorizedAccessException or COMException)
        {
            Fail(title + " 창을 시작하지 못했습니다.");
        }
    }

    private void Fail(string message)
    {
        if (disposed || failed) return;
        failed = true;
        marketBridge?.Fail();
        host.ShowFailure(message, "다시 시도");
    }

    public void Dispose()
    {
        disposed = true;
        Loaded -= Start;
        host.Dispose();
    }
}
