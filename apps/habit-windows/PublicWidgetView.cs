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
    private readonly string dataDirectory;
    private static readonly HashSet<string> SourcePages = new(StringComparer.Ordinal)
    {
        "https://www.data.go.kr/data/15094807/openapi.do",
        "https://www.data.go.kr/data/15094808/openapi.do",
    };

    private readonly WidgetWebHost host;
    private readonly Action retryLoad;
    private readonly DispatcherTimer? deadline;
    private ulong clockNavigation;
    private bool failed;
    private bool disposed;

    // WebView2 appends this name to the IndexedDB paths in the Store app's data folder.
    internal static string AccountProfileName(string? uid) => uid == null
        ? "guest" : Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(uid)).AsSpan(0, 16));

    internal static void OpenMarketSource(CoreWebView2NewWindowRequestedEventArgs request)
    {
        if (!request.IsUserInitiated || !SourcePages.Contains(request.Uri)) return;
        try { Process.Start(new ProcessStartInfo(request.Uri) { UseShellExecute = true }); }
        catch (Win32Exception) { }
    }

    public PublicWidgetView(DesktopSurface surface, string title, string dataDirectory, Action retryLoad, string? uid)
    {
        this.dataDirectory = dataDirectory;
        this.title = title;
        this.retryLoad = retryLoad;
        market = surface == DesktopSurface.Market;
        marketProfile = market ? AccountProfileName(uid) : null;
        entry = new Uri(FirebaseHabits.WebOrigin + (surface switch
        {
            DesktopSurface.Market => "/propig/desktop/market",
            DesktopSurface.Clock => "/propig/desktop/pc-widgets?public=clock",
            DesktopSurface.Calendar => "/propig/desktop/pc-widgets?public=calendar",
            _ => throw new ArgumentOutOfRangeException(nameof(surface))
        }));
        host = new(title + " 위젯을 여는 중…", new Thickness(14), () => { retryLoad(); return Task.CompletedTask; });
        host.View.Visibility = Visibility.Collapsed;
        if (surface == DesktopSurface.Clock)
        {
            host.UseLocalRenderer(new(surface));
            deadline = new() { Interval = TimeSpan.FromSeconds(15) };
            deadline.Tick += (_, _) => Fail("온라인 시계·날씨 화면을 불러오지 못했습니다.");
        }
        Children.Add(host);
        Loaded += Start;
    }

    internal void ApplyNativePresentation(DesktopWidgetPlacement placement) => host.ApplyPresentation(placement);

    private async void Start(object sender, RoutedEventArgs args)
    {
        Loaded -= Start;
        deadline?.Start();
        try
        {
            var core = await host.InitializeAsync(dataDirectory, market ? "MarketWebView" : "PublicWidgetsWebView",
                marketProfile, webMessages: false);
            if (core == null || disposed || failed) return;
            core.NavigationStarting += (_, navigation) =>
            {
                navigation.Cancel = failed || !WidgetWebHost.IsEntry(entry, navigation.Uri);
                if (!navigation.Cancel && deadline != null)
                {
                    clockNavigation = navigation.NavigationId;
                    host.ShowLoading();
                    deadline.Stop();
                    deadline.Start();
                }
            };
            core.NewWindowRequested += (_, request) =>
            {
                request.Handled = true;
                if (market) OpenMarketSource(request);
            };
            core.NavigationCompleted += async (_, navigation) =>
            {
                if (disposed || failed || (deadline != null && navigation.NavigationId != clockNavigation)) return;
                if (navigation.IsSuccess && navigation.HttpStatusCode == 200)
                {
                    if (deadline != null && !await WaitForClock(core, navigation.NavigationId)) return;
                    deadline?.Stop();
                    host.ShowContent();
                }
                else if (navigation.WebErrorStatus == CoreWebView2WebErrorStatus.OperationCanceled && deadline != null) return;
                else Fail(title + " 화면을 불러오지 못했습니다.");
            };
            core.ProcessFailed += (_, _) => Fail(title + " 화면이 닫혔습니다.");
            if (market)
            {
                await core.AddScriptToExecuteOnDocumentCreatedAsync(
                    "if (window === window.top) Object.defineProperty(window, '__geuttunMarketProfile', {value: 'persistent'});");
                if (disposed) return;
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

    private async Task<bool> WaitForClock(CoreWebView2 core, ulong id)
    {
        // Static hosting can return the page shell while the clock script or its assets are unavailable.
        while (!disposed && !failed && id == clockNavigation && WidgetWebHost.IsEntry(entry, core.Source))
        {
            try
            {
                if (await core.ExecuteScriptAsync("""!!document.querySelector('main section[aria-label="시계와 날씨"] time[datetime]')""") == "true")
                    return !disposed && !failed && id == clockNavigation;
            }
            catch (Exception error) when (error is COMException or InvalidOperationException) { return false; }
            await Task.Delay(200);
        }
        return false;
    }

    private void Fail(string message)
    {
        if (disposed || failed) return;
        failed = true;
        deadline?.Stop();
        host.ShowFailure(message, "다시 시도", () => { retryLoad(); return Task.CompletedTask; });
    }

    public void Dispose()
    {
        disposed = true;
        deadline?.Stop();
        Loaded -= Start;
        host.Dispose();
    }
}
