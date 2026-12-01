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
    internal string PlacementId(string? uid) => $"memo/{PublicWidgetView.AccountProfileName(uid)}/{Id}";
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

    internal bool Blocked { get; private set; }
    internal bool Reply(string? attemptId, string? status)
    {
        if (attemptId != Id) return false;
        if (status == "blocked") Blocked = true;
        return status switch
        {
            "unchanged" or "saved" or "draft" => result.TrySetResult(true),
            "blocked" => result.TrySetResult(false),
            _ => false
        };
    }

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
