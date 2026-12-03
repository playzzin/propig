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

internal sealed partial class DesktopWorkspace
{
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
        var supportsLocal = false;
        var supportsOfflineTodo = false;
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
            if (type == "workspace-memo-state" && atEntry && CanUsePersonalDocument && memo != null && id == requestId)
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
            if (atEntry && type == "workspace-memo-checkpoint" && CanUsePersonalDocument && memo != null && id == requestId &&
                message.TryGetProperty("noteId", out var noteId) && noteId.ValueKind == JsonValueKind.String && noteId.GetString() == memo.Id &&
                message.TryGetProperty("revision", out var revision) && revision.ValueKind == JsonValueKind.Number &&
                revision.TryGetInt64(out var next) && next >= 0 && next >= memoRevision &&
                message.TryGetProperty("durable", out var durable) && durable.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                memoRevision = next;
                memoDurable = durable.GetBoolean();
                return;
            }
            supportsLocal = surface is DesktopSurface.Todo or DesktopSurface.Memo && type == "workspace-ready" &&
                message.TryGetProperty("localWorkspace", out var local) && local.ValueKind == JsonValueKind.True;
            supportsOfflineTodo = surface == DesktopSurface.Todo && type == "workspace-ready" &&
                message.TryGetProperty("offlineTodo", out var offlineTodo) && offlineTodo.ValueKind == JsonValueKind.True;
        }
        catch (JsonException) { return; }

        if (!atEntry && type != "workspace-records-changed") return;
        if (type == "workspace-ready" && requestId == null)
        {
            requestId = id;
            if (supportsLocal)
            {
                if (web.CoreWebView2 is not { } localCore) return;
                localReady = true;
                memoWasConnected |= memo != null;
                localCore.PostWebMessageAsJson(JsonSerializer.Serialize(new { type = "workspace-local", version = ProtocolVersion, requestId = id, uid = AccountUid }));
                timeout.Stop();
                host.ShowContent();
                if (AccountUid == null) return;
            }
            else if (AccountUid == null) { Fail("이 화면은 앱 업데이트 후 사용할 수 있습니다."); return; }
            offlineTodoSupported = !supportsLocal && supportsOfflineTodo;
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
                    PostPcVisibility();
                    await ShowPendingPcSettingsAsync();
                    await ShowPendingHabitViewAsync();
                    break;
                case "workspace-todo-network-failed" when atEntry && tokenDelivered && !connected && offlineTodoSupported:
                    ShowOfflineTodo(id!, navigation);
                    break;
                case "workspace-local-retry" when localReady && !connected && AccountUid != null:
                    tokenDelivered = false;
                    localRetry.Start();
                    break;
                case "workspace-sign-in-failed":
                    Fail("ProPig 계정에 연결하지 못했습니다. Windows 앱 연결을 갱신해 주세요.", renewConnection: true);
                    break;
                case "workspace-records-changed" when connected:
                    recordsChanged?.Invoke();
                    break;
                case "workspace-memo-flushed" when atEntry && CanUsePersonalDocument:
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
                case "workspace-open" when CanUsePersonalDocument && openMemo != null && target != null && MemoWindowTarget.Parse(target) is { } note:
                    openMemo(note);
                    break;
                case "workspace-open" when localReady && !connected && target == "memo" && openWidget != null:
                    openWidget(WidgetEntry.ForSurface(DesktopSurface.Memo));
                    break;
                case "workspace-open" when connected && openWidget != null && target != null:
                    var destination = target.StartsWith('/') ? WidgetEntry.ForMenu(target) :
                        WidgetEntry.ById(target == "pc-widgets" ? "system" : target);
                    if (destination != null) openWidget(destination);
                    else if (target == "/bucket-list" && surface is DesktopSurface.Workspace or DesktopSurface.Dashboard or DesktopSurface.Store)
                        OpenWebLink(new Uri(FirebaseHabits.WebOrigin + "/bucket-list"));
                    break;
                case "pc-widget-read" when connected && pcWidgetWindow?.IsWidgetCollapsed != true && pcWidgets != null:
                    PostPcReply(id!, navigation);
                    break;
                case "pc-widget-visibility-ready" when connected:
                    PostPcVisibility();
                    break;
                case "pc-widget-action" when connected && pcWidgets != null:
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
            expanded = pcWidgetWindow?.IsWidgetCollapsed != true });
        try { core.PostWebMessageAsJson(json); }
        catch (Exception e) when (e is COMException or InvalidOperationException) { }
    }

    private void PostPcReply(string id, int document, string? result = null)
    {
        if (!IsConnectedDocument(id, document) || pcWidgets == null || web.CoreWebView2 is not { } core) return;
        if (AccountUid == null) return;
        var json = JsonSerializer.Serialize(new { type = "pc-widget-state", version = ProtocolVersion, requestId = id,
            data = pcWidgets.Read(AccountUid, includeHardware: surface == DesktopSurface.System, includeDock: surface == DesktopSurface.Dock, includeUsage: surface == DesktopSurface.Usage),
            result }, PcWidgetSampler.Json);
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

    private bool IsEditorDocument(string id, int document) =>
        (localReady || connected) && IsCurrentDocument(id, document);

    private bool IsConnectedDocument(string id, int document) =>
        connected && IsCurrentDocument(id, document);

    private bool IsCurrentDocument(string id, int document)
    {
        if (disposed || failed || lifetime.IsCancellationRequested || id != requestId ||
            document != navigation || firebase.Uid != AccountUid) return false;
        try { return IsWorkspacePage(web.CoreWebView2?.Source); }
        catch (Exception error) when (error is InvalidOperationException or COMException) { return false; }
    }

    private bool OnDispatcher(Func<bool> current, CancellationToken cancel = default)
    {
        if (cancel.IsCancellationRequested) return false;
        if (Dispatcher.CheckAccess()) return current();
        try { return Dispatcher.Invoke(current, DispatcherPriority.Normal, cancel, TimeSpan.FromMilliseconds(500)); }
        catch (Exception e) when (e is TimeoutException or OperationCanceledException or InvalidOperationException) { return false; }
    }

    private async Task PcAction(string id, int document, string? target, int? actionId)
    {
        if (!IsConnectedDocument(id, document) || AccountUid == null) return;
        var cancel = lifetime.Token;
        bool Connected() => OnDispatcher(() => IsConnectedDocument(id, document), cancel);
        void Reply(string result)
        {
            if (actionId != null) PostPcReply(id, document);
            PostPcActionResult(id, document, actionId, result);
        }
        actionDocument = document;
        try
        {
            if (target is "share-on" or "share-off" or "share-delete-retry")
            {
                var result = pcWidgets!.ChangeSharing(AccountUid, target);
                Reply(result);
            }
            else if (surface == DesktopSurface.Usage && target != null &&
                (target.StartsWith("statusline/", StringComparison.Ordinal) || target.StartsWith("note/", StringComparison.Ordinal) ||
                 target.StartsWith("pc-personalize/", StringComparison.Ordinal)))
                Reply(await pcWidgets!.Execute(target, Window.GetWindow(this), AccountUid, Connected));
            else if (target?.StartsWith("pc-personalize/", StringComparison.Ordinal) == true)
                Reply(await pcWidgets!.Execute(target, Window.GetWindow(this), AccountUid, Connected));
            else Reply("이 화면에서 지원하지 않는 동작입니다.");
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or UnauthorizedAccessException or JsonException)
        {
            PostPcActionResult(id, document, actionId, actionId == null ? "설정을 저장하지 못했습니다."
                : "Windows 요청의 결과를 확인하지 못했습니다. 화면에서 상태를 확인해 주세요.");
        }
        finally { actionDocument = null; }
    }
}
