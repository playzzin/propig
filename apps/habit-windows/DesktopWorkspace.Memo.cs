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

internal interface IMemoWindowEditor
{
    MemoEditorState MemoState { get; }
    event Action? MemoStateChanged;
    event Action? CloseMemoWithoutSaving;
    Task<bool> FlushMemoAsync();
    void OpenMemoRecovery();
}

internal sealed partial class DesktopWorkspace : IMemoWindowEditor
{
    MemoEditorState IMemoWindowEditor.MemoState => MemoState;
    event Action? IMemoWindowEditor.MemoStateChanged
    {
        add => MemoStateChanged += value;
        remove => MemoStateChanged -= value;
    }
    event Action? IMemoWindowEditor.CloseMemoWithoutSaving
    {
        add => CloseMemoWithoutSaving += value;
        remove => CloseMemoWithoutSaving -= value;
    }
    Task<bool> IMemoWindowEditor.FlushMemoAsync() => FlushMemoAsync();
    void IMemoWindowEditor.OpenMemoRecovery() => OpenMemoRecovery();

    internal async Task<bool> FlushMemoAsync()
    {
        if (!memoWasConnected) return true;
        if (memoFlush != null) return false;
        var id = requestId;
        var document = navigation;
        if (id == null || !IsEditorDocument(id, document) || web.CoreWebView2 is not { } core)
        {
            if (LocalCheckpoint) return true;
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
            safe = await attempt.WaitAsync(TimeSpan.FromSeconds(3), lifetime.Token) && IsEditorDocument(id, document);
            safe |= !attempt.Blocked && navigation == document && LocalCheckpoint;
            return safe;
        }
        catch (Exception error) when (error is InvalidOperationException or COMException) { return safe = navigation == document && LocalCheckpoint; }
        finally
        {
            memoFlush = null;
            if (!safe)
            {
                if (IsEditorDocument(id, document))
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
        if (disposed || reconnectRequired || memo == null || firebase.Uid != AccountUid || MemoState.Warning == null) return;
        if ((memoReportedState || memoReportedLegacyStorage) && requestId is { } id && IsEditorDocument(id, navigation) && web.CoreWebView2 is { } core)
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
        if (requestId is not { } id || !IsEditorDocument(id, navigation) || web.CoreWebView2 is not { } core)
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
}
