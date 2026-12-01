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

internal enum DesktopSurface
{
    Workspace,
    Memo,
    Todo, System, Clock, Calendar, Usage, MiraBox, Dock,
    Market,
    Dashboard, Store, MemoWorkspace, StickyNotes, TodoPlanner, HabitDaily, HabitStats, HabitManage,
    HabitManual, Bucket, Calculator, Bookmarks, Guide, MiraBoxN4
}

internal sealed record MemoWindowTarget(string Id, bool Creation)
{
    internal string RestoreKey => "memo-note/" + Id + (Creation ? "/new" : "");
    internal string Query => "?note=" + Id + (Creation ? "&new=1" : "");
    internal string PlacementId(string uid) => $"memo/{PublicWidgetView.AccountProfileName(uid)}/{Id}";
    internal static bool IsValidId(string? id) => id is { Length: >= 1 and <= 128 }
        && id.All(value => char.IsAsciiLetterOrDigit(value) || value is '-' or '_');

    internal static MemoWindowTarget? Parse(string target)
    {
        const string prefix = "memo-note/", newSuffix = "/new";
        if (!target.StartsWith(prefix, StringComparison.Ordinal)) return null;
        var id = target[prefix.Length..];
        var creation = id.EndsWith(newSuffix, StringComparison.Ordinal);
        if (creation) id = id[..^newSuffix.Length];
        return IsValidId(id) ? new MemoWindowTarget(id, creation) : null;
    }
}

internal enum MemoSaveStatus { Normal, Local, Attention }

internal sealed record MemoEditorState(string Title, MemoSaveStatus Status, bool HasAccountCopy)
{
    internal string? Warning => Status switch
    {
        MemoSaveStatus.Local => "이 PC에만 저장됨",
        MemoSaveStatus.Attention => "저장 확인 필요",
        _ => null
    };

    internal static MemoEditorState? Read(JsonElement message, string expectedId)
    {
        if (!message.TryGetProperty("noteId", out var id) || id.ValueKind != JsonValueKind.String || id.GetString() != expectedId ||
            !message.TryGetProperty("title", out var rawTitle) || rawTitle.ValueKind != JsonValueKind.String ||
            !message.TryGetProperty("status", out var rawStatus) || rawStatus.ValueKind != JsonValueKind.String ||
            !message.TryGetProperty("hasAccountCopy", out var copy) || copy.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) return null;
        var title = rawTitle.GetString()!;
        if (title.Length > 80 || title.Any(c => char.IsControl(c) || c is '\u2028' or '\u2029')) return null;
        var status = rawStatus.GetString() switch
        {
            "ok" => MemoSaveStatus.Normal, "local" => MemoSaveStatus.Local, "attention" => MemoSaveStatus.Attention,
            _ => (MemoSaveStatus?)null
        };
        return status is { } valid ? new(title.Trim(), valid, copy.GetBoolean()) : null;
    }
}

internal sealed class MemoCloseAttempt
{
    internal string Id { get; } = Guid.NewGuid().ToString("D");
    private readonly TaskCompletionSource<bool> result = new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal bool Reply(string? attemptId, string? status) => attemptId == Id && status switch
    {
        "unchanged" or "saved" or "draft" => result.TrySetResult(true),
        "blocked" => result.TrySetResult(false),
        _ => false
    };

    internal void Cancel() => result.TrySetResult(false);

    internal async Task<bool> WaitAsync(TimeSpan timeout, CancellationToken cancel)
    {
        try { return await result.Task.WaitAsync(timeout, cancel); }
        catch (Exception error) when (error is TimeoutException or OperationCanceledException)
        {
            Cancel();
            return false;
        }
    }
}

internal sealed class DesktopWorkspace : DockPanel, IDisposable
{
    private const int ProtocolVersion = 1;
    private readonly Uri entry;
    private readonly DesktopSurface surface;
    private readonly (string Folder, string? Profile) storage;
    private readonly WidgetWebHost host;
    private WebView2 web => host.View;
    private readonly DispatcherTimer timeout = new() { Interval = TimeSpan.FromSeconds(40) };
    private readonly CancellationTokenSource lifetime = new();
    private readonly FirebaseHabits firebase;
    private readonly Func<string, CancellationToken, Task<string>> createWorkspaceSession;
    private readonly PcWidgetHub? pcWidgets;
    private readonly LocalPcWidgetView? localPcView;
    private ProPigWindow? pcWidgetWindow;
    private readonly PcMiraBoxDevice.Reader? localMiraBox;
    private readonly PcMiraBoxPreferenceStore? miraPreferences;
    private readonly PcMiraBoxMonitor? miraMonitors;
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
    private bool offlineTodoSupported;

    internal string AccountUid { get; }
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

    internal static (string Folder, string? Profile) StorageFor(DesktopSurface surface, string uid) => surface switch
    {
        DesktopSurface.Market => ("MarketWebView", PublicWidgetView.AccountProfileName(uid)),
        DesktopSurface.Memo => ("MemoWebView", PublicWidgetView.AccountProfileName(uid)),
        DesktopSurface.Todo => ("TodoWebView", PublicWidgetView.AccountProfileName(uid)),
        // Doodles, planner defaults and offline calculator records live on this PC.
        DesktopSurface.MemoWorkspace or DesktopSurface.TodoPlanner or DesktopSurface.Calculator =>
            ("MenuWebView", PublicWidgetView.AccountProfileName(uid)),
        _ => ("WorkspaceWebView", null)
    };

    internal DesktopWorkspace(FirebaseHabits firebase, string uid, DesktopSurface surface, Action retry, Func<Task> reconnect,
        Action? recordsChanged = null, Action<WidgetEntry>? openWidget = null, PcWidgetHub? pcWidgets = null,
        Action<string>? openPcPanel = null, Action? currentMenuChanged = null,
        Action<MemoWindowTarget>? openMemo = null, MemoWindowTarget? memo = null,
        Func<string, CancellationToken, Task<string>>? createWorkspaceSession = null,
        Func<PcMiraBoxPreferenceStore, PcMiraBoxDevice.Reader>? createMiraReader = null,
        PcMiraBoxMonitor? miraMonitor = null)
    {
        entry = new Uri(FirebaseHabits.WebOrigin + (memo == null ? EntryPath(surface) : "/propig/desktop/memo" + memo.Query));
        this.firebase = firebase;
        this.createWorkspaceSession = createWorkspaceSession ?? firebase.CreateWorkspaceSessionAsync;
        this.surface = surface;
        storage = StorageFor(surface, uid);
        this.pcWidgets = surface != DesktopSurface.Market && PcWidgetWindows.PanelId(surface) != null ? pcWidgets : null;
        if (PcMiraBoxModel.IsDeck(surface) && this.pcWidgets != null)
        {
            var family = PcMiraBoxModel.ForSurface(surface);
            miraPreferences = new(firebase.DataDirectory, uid, family);
            localMiraBox = createMiraReader?.Invoke(miraPreferences) ?? PcMiraBoxDevice.CreateLocalReader(miraPreferences, family);
            miraMonitors = miraMonitor ?? new();
        }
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
        if (LocalPcWidgetView.Supports(surface))
        {
            timeout.Interval = TimeSpan.FromSeconds(15);
            localPcView = new(surface, RunLocalPcAction, CanUseLocal,
                localMiraBox == null ? null : () => ReadLocalMira(includeArt: true)!, localMiraBox,
                surface == DesktopSurface.Dock && this.pcWidgets != null ? () => this.pcWidgets.Dock(AccountUid) : null);
            localPcView.MiraFilesChanged += RefreshOnlineMira;
            host.UseLocalRenderer(localPcView);
            host.ContentShown += () => { PostPcVisibility(); _ = ShowPendingPcSettingsAsync(); };
        }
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
        Children.Add(host);

        timeout.Tick += (_, _) => Fail("그뚠뎃 화면 연결에 시간이 걸리고 있습니다.");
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
            if (PcMiraBoxModel.IsDeck(surface))
            {
                await core.AddScriptToExecuteOnDocumentCreatedAsync("Object.defineProperty(window, '__geuttunMiraSkinFrame', {value:true});");
            }
            core.NewWindowRequested += (_, e) =>
            {
                e.Handled = true;
                if (opensWebLinks && connected && firebase.Uid == AccountUid && IsWorkspacePage(core.Source) &&
                    e.IsUserInitiated && Uri.TryCreate(e.Uri, UriKind.Absolute, out var link) && link.Scheme is "http" or "https")
                {
                    try { Process.Start(new ProcessStartInfo(link.AbsoluteUri) { UseShellExecute = true }); }
                    catch (Win32Exception) { }
                }
                else if (surface is DesktopSurface.Market or DesktopSurface.Dashboard or DesktopSurface.Workspace)
                    PublicWidgetView.OpenMarketSource(e);
            };
            if (currentMenuChanged != null) core.SourceChanged += (_, _) => currentMenuChanged();
            core.NavigationStarting += OnNavigationStarting;
            core.NavigationCompleted += (_, e) =>
            {
                if ((!e.IsSuccess && e.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled) ||
                    (localPcView != null && e.IsSuccess && e.HttpStatusCode != 200))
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
    private bool IsWorkspacePage(string? value) => WidgetWebHost.IsEntry(entry, value);

    internal void ApplyNativePresentation(DesktopWidgetPlacement placement) => host.ApplyPresentation(placement);

    internal void OpenPcSettings()
    {
        if (host.ShowingLocal && localPcView?.IsVisible == true && pcWidgetWindow?.IsWidgetCollapsed != true)
        { host.OpenLocalSettings(); return; }
        pcSettingsPending = true;
        _ = ShowPendingPcSettingsAsync();
    }

    private async Task ShowPendingPcSettingsAsync()
    {
        var core = web.CoreWebView2;
        if (!pcSettingsPending || pcWidgets == null || core == null || !connected || host.ShowingLocal || failed || firebase.Uid != AccountUid ||
            !IsWorkspacePage(core.Source)) return;
        pcSettingsPending = false;
        const string eventName = "geuttun-pc-connection-settings";
        var script = PcMiraBoxModel.IsDeck(surface)
            ? $"window.dispatchEvent(new CustomEvent('{eventName}', {{ detail: 'mirabox-local' }}))"
            : $"window.dispatchEvent(new Event('{eventName}'))";
        try { await core.ExecuteScriptAsync(script); }
        catch (Exception error) when (error is InvalidOperationException or COMException) { }
    }

    internal async Task<bool> FlushMemoAsync()
    {
        if (!memoWasConnected) return true;
        if (memoFlush != null) return false;
        var id = requestId;
        var document = navigation;
        if (id == null || !IsConnectedDocument(id, document) || web.CoreWebView2 is not { } core)
        {
            ShowMemoRecovery(closing: true);
            return false;
        }
        var attempt = new MemoCloseAttempt();
        memoFlush = attempt;
        var safe = false;
        void Post(string type) => core.PostWebMessageAsJson(JsonSerializer.Serialize(
            new { type, version = ProtocolVersion, requestId = id, attemptId = attempt.Id }));
        try
        {
            Post("workspace-memo-flush");
            safe = await attempt.WaitAsync(TimeSpan.FromSeconds(3), lifetime.Token) && IsConnectedDocument(id, document);
            return safe;
        }
        catch (Exception error) when (error is InvalidOperationException or COMException) { return false; }
        finally
        {
            memoFlush = null;
            if (!safe)
            {
                if (IsConnectedDocument(id, document))
                {
                    try { Post("workspace-memo-flush-cancel"); }
                    catch (Exception error) when (error is InvalidOperationException or COMException) { }
                }
                ShowMemoRecovery(closing: true);
            }
        }
    }

    private void ShowMemoRecovery(bool closing = false)
    {
        if (disposed || memoRecovery == null || memoRecoveryMessage == null || firebase.Uid != AccountUid) return;
        if (closing && Window.GetWindow(this) is ProPigWindow window)
            window.RevealWidget();
        SetMemoState(MemoState with { Status = MemoSaveStatus.Attention });
        memoRecoveryMessage.Text = "메모 저장을 확인하지 못했어요. 다시 저장하거나 내용을 복사해 주세요.";
        memoRecovery.Visibility = Visibility.Visible;
    }

    private void SetMemoState(MemoEditorState next)
    {
        if (MemoState.HasAccountCopy) next = next with { HasAccountCopy = true };
        if (MemoState == next) return;
        MemoState = next;
        MemoStateChanged?.Invoke();
    }

    internal void OpenMemoRecovery()
    {
        if (disposed || memo == null || firebase.Uid != AccountUid || MemoState.Warning == null) return;
        if ((memoReportedState || memoReportedLegacyStorage) && requestId is { } id && IsConnectedDocument(id, navigation) && web.CoreWebView2 is { } core)
        {
            try
            {
                core.PostWebMessageAsJson(JsonSerializer.Serialize(new
                    { type = "workspace-memo-show-recovery", version = ProtocolVersion, requestId = id, noteId = memo.Id }));
                return;
            }
            catch (Exception error) when (error is InvalidOperationException or COMException) { }
        }
        ShowMemoRecovery();
    }

    private async Task CopyMemoAsync()
    {
        if (memoRecoveryMessage == null || disposed || firebase.Uid != AccountUid) return;
        const string copyFailure = "내용을 복사하지 못했어요. 편집기에서 내용을 선택하고 Ctrl+C를 눌러 주세요.";
        if (requestId is not { } id || !IsConnectedDocument(id, navigation) || web.CoreWebView2 is not { } core)
        {
            memoRecoveryMessage.Text = copyFailure;
            return;
        }
        var document = navigation;
        try
        {
            var copy = await core.ExecuteScriptAsync(
                "document.querySelector('textarea[data-memo-editor]')?.value ?? null").WaitAsync(TimeSpan.FromSeconds(2));
            if (!IsConnectedDocument(id, document)) return;
            if (JsonSerializer.Deserialize<string>(copy) is { Length: > 0 } content)
            {
                Clipboard.SetText(content);
                memoRecoveryMessage.Text = "메모 내용을 복사했어요.";
                return;
            }
        }
        catch (Exception error) when (error is InvalidOperationException or COMException or JsonException or TimeoutException) { }
        if (IsConnectedDocument(id, document))
            memoRecoveryMessage.Text = copyFailure;
    }

    private void OnNavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs args)
    {
        if (connected && !failed && firebase.Uid == AccountUid && openWidget != null &&
            PcWidgetWindows.FromCommandLine([args.Uri]) is string target)
        {
            args.Cancel = true;
            if (PcWidgetWindows.SettingsEntry(target) is { } settingsEntry)
            {
                if (args.IsUserInitiated && openPcPanel != null && CurrentMenu == settingsEntry) openPcPanel(target);
            }
            else if (openPcPanel != null && CurrentMenu != null) openPcPanel(target);
            else if (IsWorkspacePage(web.CoreWebView2?.Source) && WidgetEntry.ById(target) is { } widget) openWidget(widget);
            return;
        }
        if (!IsWorkspacePage(args.Uri) || failed)
        {
            args.Cancel = true;
            return;
        }
        memoFlush?.Cancel();
        memoReportedState = memoReportedLegacyStorage = false;
        if (memo != null) web.Visibility = Visibility.Hidden;
        navigation++;
        requestId = null;
        lastActionId = 0;
        tokenDelivered = false;
        connected = false;
        offlineTodoSupported = false;
        var refreshVisibleDeck = localMiraBox != null && localPcView is { IsRunning: false, IsVisible: true };
        if (localPcView?.IsRunning != true) localMiraBox?.ResetLocalView();
        currentMenuChanged?.Invoke();
        host.ShowLoading();
        // Invalidate commands from the previous document, then repopulate the catalogue
        // behind the native keys that remain on screen during navigation.
        if (refreshVisibleDeck) localPcView!.Refresh();
        timeout.Stop();
        timeout.Start();
    }

    private async void OnWebMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs args)
    {
        if (failed || lifetime.IsCancellationRequested || firebase.Uid != AccountUid) return;
        var atEntry = IsWorkspacePage(args.Source) && IsWorkspacePage(web.CoreWebView2?.Source);
        var atHabitPage = connected && recordsChanged != null && args.Source == web.CoreWebView2?.Source
            && Uri.TryCreate(args.Source, UriKind.Absolute, out var page)
            && page.GetLeftPart(UriPartial.Authority) == entry.GetLeftPart(UriPartial.Authority)
            && page.AbsolutePath.TrimEnd('/') is "/habit-tracker" or "/habit-tracker/stats" or "/habit-tracker/manage";
        if (!atEntry && !atHabitPage) return;

        var json = args.WebMessageAsJson;
        if (json.Length > 2048) return;
        string? type;
        string? id;
        string? target = null;
        int? actionId = null;
        string? attemptId = null;
        string? memoStatus = null;
        MemoEditorState? editorState = null;
        string? memoTitle = null;
        var supportsOfflineTodo = false;
        var supportsMiraPresentation = false;
        try
        {
            using var payload = JsonDocument.Parse(json);
            var message = payload.RootElement;
            if (message.ValueKind != JsonValueKind.Object ||
                !message.TryGetProperty("version", out var version) ||
                version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out var number) || number != ProtocolVersion ||
                !message.TryGetProperty("type", out var rawType) || rawType.ValueKind != JsonValueKind.String ||
                !message.TryGetProperty("requestId", out var rawId) || rawId.ValueKind != JsonValueKind.String)
                return;
            type = rawType.GetString();
            if (json.Length > 512 && type != "workspace-memo-state") return;
            id = rawId.GetString();
            if (!Guid.TryParseExact(id, "D", out _)) return;
            if (type == "workspace-memo-state" && atEntry && connected && memo != null && id == requestId)
                editorState = MemoEditorState.Read(message, memo.Id);
            if (type == "workspace-memo-storage" && message.TryGetProperty("status", out var storage) &&
                storage.ValueKind == JsonValueKind.String) memoStatus = storage.GetString();
            if (type == "workspace-memo-title" && message.TryGetProperty("title", out var rawTitle) &&
                rawTitle.ValueKind == JsonValueKind.String && rawTitle.GetString() is { Length: <= 64 } title &&
                !title.Any(c => char.IsControl(c) || c is '\u2028' or '\u2029')) memoTitle = title.Trim();
            if (type is "workspace-open" or "pc-widget-action" && message.TryGetProperty("target", out var rawTarget)
                && rawTarget.ValueKind == JsonValueKind.String) target = rawTarget.GetString();
            if (type == "pc-widget-action" && message.TryGetProperty("actionId", out var rawActionId))
            {
                if (rawActionId.ValueKind != JsonValueKind.Number || !rawActionId.TryGetInt32(out var ordinal) || ordinal <= 0) return;
                actionId = ordinal;
            }
            if (type == "workspace-memo-flushed" && message.TryGetProperty("attemptId", out var rawAttempt)
                && rawAttempt.ValueKind == JsonValueKind.String && message.TryGetProperty("status", out var rawStatus)
                && rawStatus.ValueKind == JsonValueKind.String)
            {
                attemptId = rawAttempt.GetString();
                memoStatus = rawStatus.GetString();
            }
            supportsOfflineTodo = surface == DesktopSurface.Todo && type == "workspace-ready" &&
                message.TryGetProperty("offlineTodo", out var offlineTodo) && offlineTodo.ValueKind == JsonValueKind.True;
            supportsMiraPresentation = type == "workspace-ready" &&
                message.TryGetProperty("miraFluidLayout", out var miraFluidLayout) && miraFluidLayout.ValueKind == JsonValueKind.True &&
                (surface != DesktopSurface.MiraBoxN4 ||
                    message.TryGetProperty("miraN4Layout", out var n4Layout) && n4Layout.ValueKind == JsonValueKind.True &&
                    message.TryGetProperty("miraN4Swipe", out var n4Swipe) && n4Swipe.ValueKind == JsonValueKind.True);
        }
        catch (JsonException) { return; }

        if (!atEntry && type != "workspace-records-changed") return;
        if (type == "workspace-ready" && requestId == null)
        {
            requestId = id;
            if (PcMiraBoxModel.IsDeck(surface) && !supportsMiraPresentation && localPcView != null)
            {
                timeout.Stop();
                host.KeepLocal("이 PC의 MiraBox 화면");
                return;
            }
            offlineTodoSupported = supportsOfflineTodo;
            await ConnectRenderer(id!, navigation);
        }
        else if (id == requestId)
        {
            switch (type)
            {
                case "workspace-connected" when tokenDelivered:
                    connected = true;
                    if (memo != null) memoWasConnected = true;
                    currentMenuChanged?.Invoke();
                    timeout.Stop();
                    host.ShowContent();
                    if (localPcView == null)
                    {
                        PostPcVisibility();
                        await ShowPendingPcSettingsAsync();
                    }
                    break;
                case "workspace-todo-network-failed" when atEntry && tokenDelivered && !connected && offlineTodoSupported:
                    ShowOfflineTodo(id!, navigation);
                    break;
                case "workspace-sign-in-failed":
                    Fail("ProPig 계정에 연결하지 못했습니다.");
                    break;
                case "workspace-records-changed" when connected:
                    recordsChanged?.Invoke();
                    break;
                case "workspace-memo-flushed" when atEntry && connected:
                    if (memoFlush?.Reply(attemptId, memoStatus) == true && memoStatus != "blocked")
                        SetMemoState(MemoState with
                        {
                            Status = memoStatus == "draft" ? MemoSaveStatus.Local : MemoSaveStatus.Normal,
                            HasAccountCopy = MemoState.HasAccountCopy || memoStatus == "saved"
                        });
                    break;
                case "workspace-memo-state" when editorState != null:
                    memoReportedState = true;
                    if (editorState.Status == MemoSaveStatus.Normal && memoRecovery != null)
                        memoRecovery.Visibility = Visibility.Collapsed;
                    SetMemoState(editorState);
                    break;
                case "workspace-memo-title" when atEntry && connected && !memoReportedState && memo != null && memoTitle != null:
                    SetMemoState(MemoState with { Title = memoTitle });
                    break;
                case "workspace-memo-storage" when atEntry && connected && !memoReportedState && memo != null && memoStatus is "ok" or "local-only" or "needs-check":
                    memoReportedLegacyStorage = true;
                    var legacyStatus = memoStatus switch { "local-only" => MemoSaveStatus.Local, "needs-check" => MemoSaveStatus.Attention, _ => MemoSaveStatus.Normal };
                    SetMemoState(MemoState with { Status = legacyStatus });
                    if (memoStatus == "ok" && memoRecovery != null) memoRecovery.Visibility = Visibility.Collapsed;
                    break;
                case "workspace-open" when connected && openMemo != null && target != null && MemoWindowTarget.Parse(target) is { } note:
                    openMemo(note);
                    break;
                case "workspace-open" when connected && openWidget != null && target != null:
                    var destination = target.StartsWith('/') ? WidgetEntry.ForMenu(target) :
                        WidgetEntry.ById(target == "pc-widgets" ? "system" : target);
                    if (destination != null) openWidget(destination);
                    break;
                case "pc-widget-read" when connected && !host.ShowingLocal && pcWidgetWindow?.IsWidgetCollapsed != true && pcWidgets != null:
                    PostPcReply(id!, navigation);
                    break;
                case "pc-widget-visibility-ready" when connected:
                    PostPcVisibility();
                    break;
                case "pc-widget-action" when connected && !host.ShowingLocal && pcWidgets != null:
                    if (PcMiraBoxModel.IsDeck(surface) && target is "mira-window-close" or "mira-window-settings"
                        && pcWidgetWindow is { HasMiraSkinFrame: true } skinWindow)
                    {
                        var document = navigation;
                        await Dispatcher.Yield(DispatcherPriority.Normal);
                        if (!host.ShowingLocal && IsConnectedDocument(id!, document))
                        {
                            if (target == "mira-window-close") skinWindow.RequestClose();
                            else ProPigWindow.WidgetSettingsCommand.Execute(null, skinWindow);
                        }
                        break;
                    }
                    if (actionId is int ordinal)
                    {
                        if (ordinal <= lastActionId) break;
                        lastActionId = ordinal;
                    }
                    if (actionDocument == null) await PcAction(id!, navigation, target, actionId);
                    else if (actionId != null || actionDocument != navigation)
                        PostPcActionResult(id!, navigation, actionId, "이전 Windows 요청을 처리 중입니다. 이전 동작의 결과를 먼저 확인해 주세요.");
                    break;
            }
        }
    }

    private void PostPcVisibility()
    {
        if (pcWidgets == null || requestId is not { } id || !IsConnectedDocument(id, navigation) || web.CoreWebView2 is not { } core)
            return;
        var json = JsonSerializer.Serialize(new { type = "pc-widget-visibility", version = ProtocolVersion, requestId = id,
            expanded = !host.ShowingLocal && pcWidgetWindow?.IsWidgetCollapsed != true });
        try { core.PostWebMessageAsJson(json); }
        catch (Exception e) when (e is COMException or InvalidOperationException) { }
    }

    private void RefreshOnlineMira()
    {
        if (requestId is { } id && IsVisible && !host.ShowingLocal && pcWidgetWindow?.IsWidgetCollapsed != true)
            PostPcReply(id, navigation);
    }

    private void PostPcReply(string id, int document, string? result = null)
    {
        if (!IsConnectedDocument(id, document) || pcWidgets == null || web.CoreWebView2 is not { } core) return;
        var mira = ReadLocalMira(includeArt: true);
        var json = JsonSerializer.Serialize(new { type = "pc-widget-state", version = ProtocolVersion, requestId = id,
            data = pcWidgets.Read(AccountUid, includeHardware: surface == DesktopSurface.System, includeDock: surface == DesktopSurface.Dock),
            localMiraBox = mira, result }, PcWidgetSampler.Json);
        if (!IsConnectedDocument(id, document)) return;
        try { core.PostWebMessageAsJson(json); }
        catch (Exception e) when (e is COMException or InvalidOperationException) { }
    }

    private void PostPcActionResult(string id, int document, int? actionId, string result)
    {
        if (actionId == null)
        {
            PostPcReply(id, document, result);
            return;
        }
        if (!IsConnectedDocument(id, document) || web.CoreWebView2 is not { } core) return;
        var json = JsonSerializer.Serialize(new { type = "pc-widget-action-result", version = ProtocolVersion, requestId = id, actionId, result });
        try { core.PostWebMessageAsJson(json); }
        catch (Exception e) when (e is COMException or InvalidOperationException) { }
    }

    private bool IsConnectedDocument(string id, int document)
    {
        if (!connected || disposed || failed || lifetime.IsCancellationRequested || id != requestId ||
            document != navigation || firebase.Uid != AccountUid) return false;
        try { return IsWorkspacePage(web.CoreWebView2?.Source); }
        catch (Exception error) when (error is InvalidOperationException or COMException) { return false; }
    }

    private PcLocalMiraBox? ReadLocalMira(bool includeArt)
    {
        var authorized = firebase.Uid == AccountUid && !reconnectRequired;
        var mira = localMiraBox?.ReadLocal(includeArt, allowSpecial: authorized);
        if (mira == null || miraPreferences == null || miraMonitors == null || !authorized) return mira;
        var preferences = miraPreferences.Read();
        var window = Window.GetWindow(this);
        return mira with { Settings = miraMonitors.Settings(preferences.SyncDevice, preferences.MonitorId,
            window == null ? 0 : ProPigWindow.GetMonitor(window)) };
    }

    private bool CanUseLocal() => !disposed && !reconnectRequired && host.ShowingLocal &&
        firebase.Uid == AccountUid && actionDocument == null && pcWidgets != null &&
        Window.GetWindow(this) is ProPigWindow { IsWidgetCollapsed: false, IsVisible: true };

    private bool OnDispatcher(Func<bool> current, CancellationToken cancel = default)
    {
        if (cancel.IsCancellationRequested) return false;
        if (Dispatcher.CheckAccess()) return current();
        try { return Dispatcher.Invoke(current, DispatcherPriority.Normal, cancel, TimeSpan.FromMilliseconds(500)); }
        catch (Exception e) when (e is TimeoutException or OperationCanceledException or InvalidOperationException) { return false; }
    }

    private async Task<string> RunLocalPcAction(string target)
    {
        bool Current() => OnDispatcher(CanUseLocal);
        if (!Current()) return "계정 또는 위젯 연결이 변경되어 요청을 취소했습니다.";
        if (surface == DesktopSurface.Dock)
        {
            if (target == "dock-edit") return pcWidgets!.EditDock(AccountUid, Window.GetWindow(this), Current);
            if (target.Split('/') is ["dock-item", var id])
                return await pcWidgets!.ExecuteDock(id, Window.GetWindow(this), AccountUid, Current, localOnly: true);
            if (PcWidgetActions.IsLocalDockAction(target))
                return await pcWidgets!.Execute(target, Window.GetWindow(this), AccountUid, Current);
        }
        if (PcMiraBoxModel.IsDeck(surface))
        {
            if (target == "mira-controls") return PcMiraBoxDevice.OpenControls();
            return await RunMiraAction(target, Current) ?? "지원하지 않는 로컬 동작입니다.";
        }
        return "지원하지 않는 로컬 동작입니다.";
    }

    private async Task<string?> RunMiraAction(string? target, Func<bool> current)
    {
        if (localMiraBox == null || miraPreferences == null || miraMonitors == null) return null;
        if (target == "mira-follow") return localMiraBox.FollowLocalPage();
        if (target?.Split('/') is ["mira-view", var profile, var page])
            return localMiraBox.BrowseLocalPage(profile, page);
        if (target is "mira-sync-on" or "mira-sync-off")
        {
            var enabled = target == "mira-sync-on";
            miraPreferences.SetSync(enabled);
            localMiraBox.ClearSyncOffer();
            return enabled ? "기기 동기화를 켰습니다. 다음 프로필 또는 페이지 선택부터 적용됩니다."
                : "기기 동기화를 껐습니다. 위젯에서 프로필과 페이지를 둘러볼 수 있습니다.";
        }
        if (target?.Split('/') is ["mira-sync", var offer, var syncProfile, var syncPage])
            return await localMiraBox.SyncLocalPage(offer, syncProfile, syncPage, () => current() && miraPreferences.Read().SyncDevice);
        if (surface == DesktopSurface.MiraBoxN4 && target?.Split('/') is ["mira-swipe", var revision, var direction])
            return await localMiraBox.SwipeLocal(revision, direction, current);
        if (target?.Split('/') is ["mira-monitor", var monitor])
        {
            if (monitor != "default" && !miraMonitors.HasDisplay(monitor)) return "선택한 모니터를 찾지 못했습니다. 목록에서 다시 선택해 주세요.";
            miraPreferences.SetMonitor(monitor == "default" ? null : monitor);
            return "실행 모니터 설정을 저장했습니다.";
        }
        if (target?.Split('/') is ["mira-key", var version, var slot] && PcWidgetWindows.ValidKey(version, slot, out var layout, out var index))
            return await pcWidgets!.PressLocalMiraKey(localMiraBox, Window.GetWindow(this), layout, index,
                current, miraMonitors, miraPreferences.Read().MonitorId);
        return null;
    }

    private async Task PcAction(string id, int document, string? target, int? actionId)
    {
        if (!IsConnectedDocument(id, document)) return;
        var cancel = lifetime.Token;
        bool Connected() => OnDispatcher(() => !host.ShowingLocal && IsConnectedDocument(id, document), cancel);
        void Reply(string result)
        {
            if (actionId != null) PostPcReply(id, document);
            PostPcActionResult(id, document, actionId, result);
        }
        actionDocument = document;
        try
        {
            // These widgets can open an owned dialog. Leave the WebView2 callback before entering a modal loop.
            if (PcMiraBoxModel.IsDeck(surface) || surface == DesktopSurface.Dock)
            {
                await Dispatcher.Yield(DispatcherPriority.Normal);
                if (!Connected()) return;
            }
            if (target is "share-on" or "share-off" or "share-delete-retry")
            {
                var result = pcWidgets!.ChangeSharing(AccountUid, target);
                Reply(result);
            }
            else if (await RunMiraAction(target, Connected) is string localResult)
                Reply(localResult);
            else if (target?.Split('/') is ["key", var version, var slot] && PcWidgetWindows.ValidKey(version,slot,out var layout,out var index))
                Reply(localMiraBox?.IsBrowsing == true ? PcMiraBoxDevice.Reader.FollowToRun
                    : pcWidgets!.PressKey(Window.GetWindow(this), AccountUid, layout, index, connected: Connected, family: PcMiraBoxModel.ForSurface(surface)));
            else if (target == "dock-edit" && surface == DesktopSurface.Dock)
                Reply(pcWidgets!.EditDock(AccountUid, Window.GetWindow(this), Connected));
            else if (surface == DesktopSurface.Dock && target?.Split('/') is ["dock-item", var dockId])
                Reply(await pcWidgets!.ExecuteDock(dockId, Window.GetWindow(this), AccountUid, Connected, localOnly: false));
            else Reply(await pcWidgets!.Execute(target, Window.GetWindow(this), AccountUid, Connected));
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or UnauthorizedAccessException or JsonException)
        {
            PostPcActionResult(id, document, actionId, actionId == null ? "설정을 저장하지 못했습니다."
                : "Windows 요청의 결과를 확인하지 못했습니다. 화면에서 상태를 확인해 주세요.");
        }
        finally { actionDocument = null; localPcView?.UpdateCommands(); }
    }

    private async Task ConnectRenderer(string id, int document)
    {
        try
        {
            using var todoDeadline = offlineTodoSupported ? CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token) : null;
            todoDeadline?.CancelAfter(TimeSpan.FromSeconds(18));
            var customToken = await createWorkspaceSession(AccountUid, todoDeadline?.Token ?? lifetime.Token);
            var core = web.CoreWebView2;
            if (lifetime.IsCancellationRequested || navigation != document || requestId != id
                || firebase.Uid != AccountUid || core == null || !IsWorkspacePage(core.Source)) return;
            var payload = JsonSerializer.Serialize(new { type = "workspace-session", version = ProtocolVersion, requestId = id, uid = AccountUid, customToken });
            core.PostWebMessageAsJson(payload);
            tokenDelivered = true;
        }
        catch (HttpRequestException error) when (error.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized)
        {
            if (navigation == document) Fail("그뚠뎃 화면을 열려면 Windows 앱 연결을 다시 승인해 주세요.", renewConnection: true);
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
        currentMenuChanged?.Invoke();
        lifetime.Cancel();
        timeout.Stop();
        reconnectRequired = renewConnection;
        if (memo != null && !memoWasConnected) SetMemoState(MemoState with { Status = MemoSaveStatus.Attention });
        if (memoWasConnected) ShowMemoRecovery();
        else if (PcMiraBoxModel.IsDeck(surface) && localPcView != null && !renewConnection)
            host.KeepLocal("이 PC의 MiraBox 화면");
        else host.ShowFailure(message, renewConnection ? "Windows 앱 연결 갱신" : "다시 열기", retryRemote, renewConnection);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        Loaded -= Start;
        if (pcWidgetWindow != null) pcWidgetWindow.WidgetCollapseChanged -= PostPcVisibility;
        lifetime.Cancel();
        timeout.Stop();
        host.Dispose();
        lifetime.Dispose();
    }
}
