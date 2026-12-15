using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace ProPig.Habits;

// Keep the retired habit views and Bucket members so serialized layouts retain their original enum values.
internal enum DesktopSurface
{
    Workspace,
    Memo,
    Todo, System, Clock, Calendar, Usage, MiraBox, Dock,
    Market,
    Dashboard, Store, MemoWorkspace, StickyNotes, TodoPlanner, HabitDaily, HabitStats, HabitManage,
    HabitManual, Bucket, Calculator, Bookmarks, Guide, MiraBoxN4, GeuttunXL,
    // Legacy widget.json dictionaries serialize this name. It has no entry, renderer or route.
    GeuttunN4,
    QuickLauncher
}

internal sealed class MarketWidgetBridge(bool snapshotOnly, Func<bool> isCurrent, Action<NativeMarketSnapshot> received,
    string? section = null)
{
    private sealed record Message(string Type, int Version, Guid Id, NativeMarketSnapshot? Snapshot);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = false,
        NumberHandling = JsonNumberHandling.Strict,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 6
    };
    private readonly Guid id = Guid.NewGuid();
    private ulong? document;
    private bool completed;

    internal bool IsCurrent => isCurrent();
    internal string Script => "if (window === window.top) Object.defineProperty(window, '__geuttunNativeMarket', {value: Object.freeze(" +
        JsonSerializer.Serialize(new { id, snapshotOnly, section }) + ")});";

    internal void Command(Uri entry, Microsoft.Web.WebView2.Core.CoreWebView2? core, string action)
    {
        if (snapshotOnly || !IsCurrent || document == null || core == null || !WidgetWebHost.IsEntry(entry, core.Source)) return;
        try { core.PostWebMessageAsJson(JsonSerializer.Serialize(new { type = "market-command", version = 1, id, action })); }
        catch (Exception error) when (error is InvalidOperationException or COMException) { }
    }

    internal bool AllowNavigation(ulong navigationId)
    {
        if (!IsCurrent || (document != null && document != navigationId)) return false;
        document = navigationId;
        return true;
    }

    internal void Receive(Uri entry, string? currentEntry, string source, string json)
    {
        if (document == null || !IsCurrent || completed || json.Length > 4096 ||
            !WidgetWebHost.IsEntry(entry, source) || !WidgetWebHost.IsEntry(entry, currentEntry)) return;
        Message? message;
        try { message = JsonSerializer.Deserialize<Message>(json, Json); }
        catch (JsonException) { return; }
        if (message is not { Type: "market-snapshot", Version: 1, Snapshot: { } snapshot } ||
            message.Id != id || !snapshot.IsValid()) return;
        Publish(snapshot);
    }

    internal void Fail() => Publish(new() { Status = "failed" });

    private void Publish(NativeMarketSnapshot snapshot)
    {
        if (completed || !IsCurrent) return;
        completed = snapshotOnly;
        received(snapshot);
    }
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
