using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace ProPig.Habits;

internal sealed partial class DesktopWorkspace : DockPanel, IDisposable
{
    private const int ProtocolVersion = 1;
    private readonly Uri entry;
    private readonly DesktopSurface surface;
    private readonly (string Folder, string? Profile) storage;
    private readonly WidgetWebHost host;
    private readonly MarketWidgetBridge? marketBridge;
    private WebView2 web => host.View;
    private readonly DispatcherTimer timeout = new() { Interval = TimeSpan.FromSeconds(40) };
    private readonly CancellationTokenSource lifetime = new();
    private readonly FirebaseHabits firebase;
    private readonly Func<string, CancellationToken, Task<string>> createWorkspaceSession;
    private readonly Action? showOfflineRecords;
    private readonly PcWidgetHub? pcWidgets;
    private ProPigWindow? pcWidgetWindow;
    private readonly Action<string>? openPcPanel;
    private int? actionDocument;
    private int lastActionId;
    private readonly Action? recordsChanged;
    private readonly Action<WidgetEntry>? openWidget;
    private readonly Action<MemoWindowTarget>? openMemo;
    private readonly MemoWindowTarget? memo;
    private MemoCloseAttempt? memoFlush;
    private readonly StackPanel? memoRecovery;
    private readonly TextBlock? memoRecoveryMessage;
    private bool memoWasConnected;
    private bool memoReportedState;
    private bool memoReportedLegacyStorage;
    internal MemoEditorState MemoState { get; private set; } = new("", MemoSaveStatus.Normal, false);
    internal event Action? MemoStateChanged;
    private readonly Action? currentMenuChanged;
    private readonly bool opensWebLinks;
    private readonly Action retry;
    private readonly Func<Task> retryRemote;
    private readonly Func<Task> reconnect;
    private string? requestId;
    private int navigation;
    private bool tokenDelivered;
    private bool connected;
    private bool failed;
    private bool reconnectRequired;
    private bool disposed;
    private bool pcSettingsPending;
    private string? pendingHabitView;
    private bool offlineTodoSupported;
    private bool localReady;
    private long memoRevision = -1;
    private bool memoDurable;
    private readonly DispatcherTimer localRetry = new() { Interval = TimeSpan.FromMinutes(1) };
    private bool CanUsePersonalDocument => localReady || connected;
    private bool LocalCheckpoint => memoDurable && memo != null && !disposed && firebase.Uid == AccountUid;
    private void RetryPersonalSession(object? sender, EventArgs args)
    {
        localRetry.Stop();
        if (!disposed && !failed && !connected && localReady && AccountUid != null && requestId is { } id)
            _ = ConnectRenderer(id, navigation);
    }

    internal string? AccountUid { get; }
    internal void MarketCommand(string action)
    {
        if (!failed && !disposed && connected) marketBridge?.Command(entry, web.CoreWebView2, action);
    }
    internal event Action? CloseMemoWithoutSaving;
    internal WidgetEntry? CurrentMenu => !disposed && connected && !failed && firebase.Uid == AccountUid && openPcPanel != null
        ? WidgetEntry.FromDashboardUrl(web.CoreWebView2?.Source) : null;

    internal static string EntryPath(DesktopSurface surface) => surface switch
    {
        DesktopSurface.Workspace => "/propig?windows=dashboard",
        DesktopSurface.Memo => "/propig/desktop/memo?launcher=1",
        DesktopSurface.Todo => "/propig/desktop/todo",
        DesktopSurface.Market => "/propig/desktop/market?account=1",
        _ when PcWidgetWindows.PanelId(surface) is string panel => "/propig/desktop/pc-widgets?panel=" + panel,
        _ when WidgetEntry.ForSurface(surface) is { UsesMenuPage: true } menu => "/propig/desktop/menu?widget=" + menu.Id,
        _ => throw new ArgumentOutOfRangeException(nameof(surface))
    };

    internal static (string Folder, string? Profile) StorageFor(DesktopSurface surface, string? uid) => surface switch
    {
        DesktopSurface.Market => ("MarketWebView", PublicWidgetView.AccountProfileName(uid)),
        DesktopSurface.Memo => ("MemoWebView", PublicWidgetView.AccountProfileName(uid)),
        DesktopSurface.Todo => ("TodoWebView", PublicWidgetView.AccountProfileName(uid)),
        // Doodles, planner defaults and offline calculator records live on this PC.
        DesktopSurface.MemoWorkspace or DesktopSurface.TodoPlanner or DesktopSurface.Calculator =>
            ("MenuWebView", PublicWidgetView.AccountProfileName(uid)),
        _ => ("WorkspaceWebView", null)
    };

    internal DesktopWorkspace(FirebaseHabits firebase, string? uid, DesktopSurface surface, Action retry, Func<Task> reconnect,
        Action? recordsChanged = null, Action<WidgetEntry>? openWidget = null, PcWidgetHub? pcWidgets = null,
        Action<string>? openPcPanel = null, Action? currentMenuChanged = null,
        Action<MemoWindowTarget>? openMemo = null, MemoWindowTarget? memo = null,
        Func<string, CancellationToken, Task<string>>? createWorkspaceSession = null, MarketWidgetBridge? marketBridge = null,
        Action? showOfflineRecords = null)
    {
        if (LocalPcWidgetView.Supports(surface)) throw new ArgumentOutOfRangeException(nameof(surface), "This widget uses a native renderer.");
        entry = new Uri(FirebaseHabits.WebOrigin + (memo == null ? EntryPath(surface) : "/propig/desktop/memo" + memo.Query));
        this.firebase = firebase;
        this.createWorkspaceSession = createWorkspaceSession ?? firebase.CreateWorkspaceSessionAsync;
        this.showOfflineRecords = showOfflineRecords;
        this.surface = surface;
        this.marketBridge = surface == DesktopSurface.Market ? marketBridge : null;
        storage = StorageFor(surface, uid);
        if (storage.Profile is { } profile)
            storage = (storage.Folder, firebase.AccountBrowserProfile(uid, profile));
        this.pcWidgets = surface != DesktopSurface.Market && PcWidgetWindows.PanelId(surface) != null ? pcWidgets : null;
        if (surface == DesktopSurface.Memo)
        {
            this.openWidget = openWidget;
            this.openMemo = openMemo;
            this.memo = memo;
        }
        else if (surface == DesktopSurface.Workspace || WidgetEntry.ForSurface(surface).UsesMenuPage)
        {
            this.recordsChanged = recordsChanged;
            this.openWidget = openWidget;
        }
        if (surface == DesktopSurface.Workspace)
        {
            this.openPcPanel = openPcPanel;
            this.currentMenuChanged = currentMenuChanged;
        }
        opensWebLinks = surface is DesktopSurface.Bookmarks or DesktopSurface.Guide;
        this.retry = retry;
        this.reconnect = reconnect;
        AccountUid = uid;
        retryRemote = async () =>
        {
            if (reconnectRequired) await this.reconnect();
            else this.retry();
        };
        host = new("그뚠뎃 화면을 여는 중", new Thickness(16, 10, 16, 8), retryRemote);
        if (memo != null)
        {
            web.Visibility = Visibility.Hidden;
            memoRecoveryMessage = new TextBlock { TextWrapping = TextWrapping.Wrap };
            System.Windows.Automation.AutomationProperties.SetLiveSetting(memoRecoveryMessage,
                System.Windows.Automation.AutomationLiveSetting.Polite);
            var buttons = new WrapPanel();
            var choices = new StackPanel { Children = { memoRecoveryMessage, buttons } };
            var confirmation = new StackPanel { Visibility = Visibility.Collapsed };
            confirmation.Children.Add(new TextBlock { Text = "아직 저장되지 않은 변경 내용은 잃을 수 있어요. 이 메모 창을 닫을까요?", TextWrapping = TextWrapping.Wrap });
            var confirmButtons = new WrapPanel();
            confirmation.Children.Add(confirmButtons);
            Button AddButton(Panel parent, string label, Action action)
            {
                var button = new Button { Content = label, Margin = new Thickness(0, 4, 4, 0),
                    Style = (Style)Application.Current.FindResource("HabitButton") };
                button.Click += (_, _) => action();
                parent.Children.Add(button);
                return button;
            }
            var retryClose = AddButton(buttons, "저장 후 닫기 다시 시도", () => (Window.GetWindow(this) as ProPigWindow)?.RequestClose());
            AddButton(buttons, "메모 내용 복사", async () => await CopyMemoAsync());
            var cancel = AddButton(confirmButtons, "취소", () =>
            {
                confirmation.Visibility = Visibility.Collapsed;
                choices.Visibility = Visibility.Visible;
                retryClose.Focus();
            });
            AddButton(confirmButtons, "이 메모 창 닫기", () => CloseMemoWithoutSaving?.Invoke());
            AddButton(buttons, "저장 확인 없이 닫기…", () =>
            {
                choices.Visibility = Visibility.Collapsed;
                confirmation.Visibility = Visibility.Visible;
                cancel.Focus();
            });
            memoRecovery = new StackPanel { Margin = new Thickness(10, 6, 10, 4),
                Visibility = Visibility.Collapsed, Children = { choices, confirmation } };
            SetDock(memoRecovery, Dock.Top);
            Children.Add(memoRecovery);
        }
        AddQuickTools(openMemo);
        Children.Add(host);

        timeout.Tick += (_, _) => Fail("그뚠뎃 화면 연결에 시간이 걸리고 있습니다.");
        localRetry.Tick += RetryPersonalSession;
        Loaded += Start;
    }

    private async void Start(object sender, RoutedEventArgs args)
    {
        Loaded -= Start;
        timeout.Start();
        try
        {
            var core = await host.InitializeAsync(firebase.DataDirectory, storage.Folder, storage.Profile,
                webMessages: true, lifetime.Token);
            if (core == null || lifetime.IsCancellationRequested) return;
            if (surface is DesktopSurface.Memo or DesktopSurface.Todo) WidgetOfflinePages.Attach(core);
            core.NewWindowRequested += (_, e) =>
            {
                e.Handled = true;
                if (opensWebLinks && connected && firebase.Uid == AccountUid && IsWorkspacePage(core.Source) &&
                    e.IsUserInitiated && Uri.TryCreate(e.Uri, UriKind.Absolute, out var link) && link.Scheme is "http" or "https")
                    OpenWebLink(link);
                else if (surface == DesktopSurface.Market ? connected && IsWorkspacePage(core.Source) && marketBridge?.IsCurrent != false
                    : surface is DesktopSurface.Dashboard or DesktopSurface.Workspace)
                    PublicWidgetView.OpenMarketSource(e);
            };
            if (currentMenuChanged != null) core.SourceChanged += (_, _) => currentMenuChanged();
            core.NavigationStarting += OnNavigationStarting;
            core.NavigationCompleted += (_, e) =>
            {
                if (!e.IsSuccess && e.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled)
                    Fail("그뚠뎃 화면을 불러오지 못했습니다.");
            };
            core.ProcessFailed += (_, _) => Fail("그뚠뎃 화면 연결이 끊겼습니다.");
            core.WebMessageReceived += OnWebMessage;
            if (pcWidgets != null)
            {
                pcWidgetWindow = Window.GetWindow(this) as ProPigWindow;
                if (pcWidgetWindow != null) pcWidgetWindow.WidgetCollapseChanged += PostPcVisibility;
                await core.AddScriptToExecuteOnDocumentCreatedAsync(
                    """
                    if (window === window.top) {
                        Object.defineProperty(window, '__geuttunCaptionSettings', {value: true});
                        Object.defineProperty(window, '__geuttunPcWidgetVisibility', {value: true});
                        Object.defineProperty(window, '__geuttunPcWidgetActionIds', {value: true});
                    }
                    """);
                if (lifetime.IsCancellationRequested) return;
            }
            if (openWidget != null)
            {
                await core.AddScriptToExecuteOnDocumentCreatedAsync(
                    "if (window === window.top) Object.defineProperty(window, '__geuttunMenuWidgets', {value: true});");
                if (lifetime.IsCancellationRequested) return;
            }
            if (surface == DesktopSurface.Market)
            {
                await core.AddScriptToExecuteOnDocumentCreatedAsync(
                    "if (window === window.top) Object.defineProperty(window, '__geuttunMarketProfile', {value: 'persistent'});");
                if (lifetime.IsCancellationRequested) return;
                if (marketBridge != null)
                {
                    core.WebMessageReceived += (_, args) =>
                    {
                        if (!disposed && !failed && connected && !lifetime.IsCancellationRequested)
                            marketBridge.Receive(entry, core.Source, args.Source, args.WebMessageAsJson);
                    };
                    await core.AddScriptToExecuteOnDocumentCreatedAsync(marketBridge.Script);
                    if (lifetime.IsCancellationRequested) return;
                }
            }
            if (surface == DesktopSurface.Todo)
            {
                await core.AddScriptToExecuteOnDocumentCreatedAsync(
                    "if (window === window.top) Object.defineProperty(window, '__geuttunTodoCache', {value: true});");
                if (lifetime.IsCancellationRequested) return;
            }
            web.Source = entry;
        }
        catch (WebView2RuntimeNotFoundException)
        {
            Fail("그뚠뎃 화면을 열려면 Microsoft Edge WebView2 Runtime이 필요합니다.");
        }
        catch (Exception error) when (error is InvalidOperationException or IOException or UnauthorizedAccessException or COMException)
        {
            Fail("그뚠뎃 화면을 시작하지 못했습니다.");
        }
    }

    // The dashboard switches menus in the loaded client. Require the exact entry for new documents and bridge sign-in.
    private static void OpenWebLink(Uri link)
    {
        try { Process.Start(new ProcessStartInfo(link.AbsoluteUri) { UseShellExecute = true }); }
        catch (Win32Exception) { }
    }

    private bool IsWorkspacePage(string? value) => WidgetWebHost.IsEntry(entry, value);

    // The habit tracker window switches between 기록·통계·관리·설명서 in place (desktop/menu/page.tsx listens).
    internal void ShowHabitView(string view)
    {
        if (surface != DesktopSurface.HabitDaily || !WidgetEntry.IsHabitView(view)) return;
        pendingHabitView = view;
        _ = ShowPendingHabitViewAsync();
    }

    private async Task ShowPendingHabitViewAsync()
    {
        var core = web.CoreWebView2;
        if (pendingHabitView is not { } view || core == null || !connected || failed || disposed || firebase.Uid != AccountUid ||
            !IsWorkspacePage(core.Source)) return;
        pendingHabitView = null;
        var detail = JsonSerializer.Serialize(view);
        // The global covers a screen that mounts after this script runs.
        var script = $"window.__geuttunHabitView = {detail}; window.dispatchEvent(new CustomEvent('geuttun-habit-view', {{ detail: {detail} }}))";
        try { await core.ExecuteScriptAsync(script); }
        catch (Exception error) when (error is InvalidOperationException or COMException) { }
    }

    internal void OpenPcSettings()
    {
        pcSettingsPending = true;
        _ = ShowPendingPcSettingsAsync();
    }

    private async Task ShowPendingPcSettingsAsync()
    {
        var core = web.CoreWebView2;
        if (!pcSettingsPending || pcWidgets == null || core == null || !connected || failed || firebase.Uid != AccountUid ||
            !IsWorkspacePage(core.Source)) return;
        pcSettingsPending = false;
        const string eventName = "geuttun-pc-connection-settings";
        var script = $"window.dispatchEvent(new Event('{eventName}'))";
        try { await core.ExecuteScriptAsync(script); }
        catch (Exception error) when (error is InvalidOperationException or COMException) { }
    }

    private void OnNavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs args)
    {
        if (connected && !failed && firebase.Uid == AccountUid && openWidget != null &&
            PcWidgetWindows.FromCommandLine([args.Uri]) is string target)
        {
            args.Cancel = true;
            // Device commands come from the registered protocol only, never from script in the dashboard page.
            if (target.StartsWith(HabitApp.XLRemotePrefix, StringComparison.Ordinal)) return;
            if (PcWidgetWindows.SettingsEntry(target) is { } settingsEntry)
            {
                if (args.IsUserInitiated && openPcPanel != null && CurrentMenu == settingsEntry) openPcPanel(target);
            }
            else if (openPcPanel != null && CurrentMenu != null) openPcPanel(target);
            else if (IsWorkspacePage(web.CoreWebView2?.Source) && WidgetEntry.ById(target) is { } widget) openWidget(widget);
            return;
        }
        if (!IsWorkspacePage(args.Uri) || failed || (marketBridge != null && !marketBridge.AllowNavigation(args.NavigationId)))
        {
            args.Cancel = true;
            return;
        }
        memoFlush?.Cancel();
        localRetry.Stop();
        localReady = memoDurable = false;
        memoRevision = -1;
        memoReportedState = memoReportedLegacyStorage = false;
        if (memo != null) web.Visibility = Visibility.Hidden;
        navigation++;
        quickTools?.Availability(false);
        requestId = null;
        lastActionId = 0;
        tokenDelivered = false;
        connected = false;
        offlineTodoSupported = false;
        currentMenuChanged?.Invoke();
        host.ShowLoading();
        timeout.Stop();
        timeout.Start();
    }

    private async Task ConnectRenderer(string id, int document)
    {
        try
        {
            if (AccountUid == null || marketBridge?.IsCurrent == false) return;
            using var todoDeadline = offlineTodoSupported || localReady ? CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token) : null;
            todoDeadline?.CancelAfter(TimeSpan.FromSeconds(18));
            var customToken = await createWorkspaceSession(AccountUid, todoDeadline?.Token ?? lifetime.Token);
            var core = web.CoreWebView2;
            if (lifetime.IsCancellationRequested || navigation != document || requestId != id
                || firebase.Uid != AccountUid || marketBridge?.IsCurrent == false || core == null || !IsWorkspacePage(core.Source)) return;
            var payload = JsonSerializer.Serialize(new { type = "workspace-session", version = ProtocolVersion, requestId = id, uid = AccountUid, customToken });
            core.PostWebMessageAsJson(payload);
            tokenDelivered = true;
        }
        catch (HttpRequestException error) when (error.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized)
        {
            if (navigation == document) Fail("그뚠뎃 화면을 열려면 Windows 앱 연결을 다시 승인해 주세요.", renewConnection: true);
        }
        catch (Exception error) when (localReady && (error is HttpRequestException { StatusCode: null or >= HttpStatusCode.InternalServerError } ||
            error is OperationCanceledException && !lifetime.IsCancellationRequested))
        {
            if (!disposed && navigation == document && requestId == id && firebase.Uid == AccountUid) localRetry.Start();
        }
        catch (Exception error) when (offlineTodoSupported &&
            (error is HttpRequestException { StatusCode: null or >= HttpStatusCode.InternalServerError } ||
             error is OperationCanceledException && !lifetime.IsCancellationRequested))
        {
            ShowOfflineTodo(id, document);
        }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException or InvalidOperationException or IOException or JsonException or COMException)
        {
            if (navigation == document) Fail("ProPig 계정에 연결하지 못했습니다.");
        }
    }

    private void ShowOfflineTodo(string id, int document)
    {
        if (disposed || failed || !offlineTodoSupported || navigation != document || requestId != id || firebase.Uid != AccountUid ||
            web.CoreWebView2 is not { } core || !IsWorkspacePage(core.Source)) return;
        try
        {
            core.PostWebMessageAsJson(JsonSerializer.Serialize(new
            {
                type = "workspace-todo-offline", version = ProtocolVersion, requestId = id, uid = AccountUid
            }));
            timeout.Stop();
            host.ShowContent();
        }
        catch (Exception error) when (error is COMException or InvalidOperationException)
        {
            Fail("할 일 화면에 연결하지 못했습니다.");
        }
    }

    private void Fail(string message, bool renewConnection = false)
    {
        if (failed || disposed) return;
        failed = true;
        quickTools?.Availability(false, failure: true);
        marketBridge?.Fail();
        if (renewConnection)
        {
            localReady = connected = memoDurable = false;
            memoWasConnected = false;
            memoFlush?.Cancel();
            web.Visibility = Visibility.Hidden;
            if (memoRecovery != null) memoRecovery.Visibility = Visibility.Collapsed;
        }
        localRetry.Stop();
        currentMenuChanged?.Invoke();
        lifetime.Cancel();
        timeout.Stop();
        reconnectRequired = renewConnection;
        if (showOfflineRecords != null && !renewConnection && !connected)
        {
            Dispatcher.InvokeAsync(() =>
            {
                if (!disposed && firebase.Uid == AccountUid) showOfflineRecords();
            });
            return;
        }
        if (memo != null && !memoWasConnected) SetMemoState(MemoState with { Status = MemoSaveStatus.Attention });
        if (memoWasConnected) ShowMemoRecovery();
        else host.ShowFailure(message, renewConnection ? "Windows 앱 연결 갱신" : "다시 열기");
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        quickTools?.Dispose();
        localRetry.Stop();
        Loaded -= Start;
        if (pcWidgetWindow != null) pcWidgetWindow.WidgetCollapseChanged -= PostPcVisibility;
        lifetime.Cancel();
        timeout.Stop();
        host.Dispose();
        lifetime.Dispose();
    }
}
