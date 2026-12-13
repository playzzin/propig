using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Windows.Threading;
using Grpc.Core;

namespace ProPig.Habits;

// One watch and one durable write queue per Windows account session.
internal sealed class AccountMemoSync : IDisposable
{
    private static readonly TimeSpan WriteDelay = TimeSpan.FromMilliseconds(75);
    private static readonly long EditorIdleTicks = Stopwatch.Frequency * 450 / 1000;
    private readonly MemoFirestore remote;
    private readonly Action checkSession;
    private readonly CancellationTokenSource lifetime = new();
    private readonly DispatcherTimer timer = new();
    private readonly HashSet<ProPigWindow> visibleWindows = [];
    private readonly Dictionary<string, long> lastEditorInput = new(StringComparer.Ordinal);
    private readonly HashSet<string> revertedEdits = new(StringComparer.Ordinal);
    private readonly long sessionStarted = Stopwatch.GetTimestamp();
    private readonly MemoFirestore.Cursor cursor = new();
    private CancellationTokenSource? watchCancellation;
    private Task watchTask = Task.CompletedTask;
    private Task writeTask = Task.CompletedTask;
    private Task categoryTask = Task.CompletedTask;
    private bool disposed, running, queued, backingOff, refreshRequested, categoryRunning, categoryQueued;
    private long timerStarted;
    private string? retryId;

    internal AccountMemoStore Store { get; }
    internal event Action? StatusChanged;
    internal string Status { get; private set; } = "계정 연결을 확인하는 중입니다.";
    internal bool NeedsReconnect { get; private set; }

    internal AccountMemoSync(AccountMemoStore store, Action checkSession,
        Func<string, Action, MemoFirestore> openRemote)
    {
        Store = store;
        this.checkSession = checkSession;
        remote = openRemote(store.Uid, CheckAccount);
        store.Changed += OnChanged;
        store.PendingEditReverted += OnPendingEditReverted;
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            writeTask = FlushAsync();
        };
    }

    internal void CheckAccount()
    {
        if (disposed) throw new OperationCanceledException("The memo account session ended.");
        checkSession();
    }

    internal void Start()
    {
        if (Store.Exists) Schedule(WriteDelay);
    }

    internal void RecordEditorInput(string id)
    {
        if (!disposed) lastEditorInput[id] = Stopwatch.GetTimestamp();
    }

    internal void SetVisible(ProPigWindow window, bool visible)
    {
        if (disposed) return;
        if (visible)
        {
            if (visibleWindows.Add(window)) EnsureWatch();
        }
        else if (visibleWindows.Remove(window) && visibleWindows.Count == 0) watchCancellation?.Cancel();
    }

    internal void Refresh(bool force = false, string? retry = null)
    {
        if (!Store.Exists || disposed) return;
        if (force) watchCancellation?.Cancel();
        EnsureWatch();
        if (retry != null) retryId = retry;
        queued = true;
        if (force)
        {
            backingOff = false;
            refreshRequested = true;
        }
        if (!backingOff || !timer.IsEnabled) Schedule(WriteDelay);
    }

    /// <summary>Sends an unconfirmed rename on this PC, otherwise adopts the account's category names.
    /// A failure keeps the names on this PC; the next refresh tries again.</summary>
    internal void SyncCategoryNames(MemoCategoryNames names)
    {
        if (disposed) return;
        if (categoryRunning)
        {
            categoryQueued = true;
            return;
        }
        categoryTask = SyncCategoryNamesAsync(names, lifetime.Token);
    }

    private async Task SyncCategoryNamesAsync(MemoCategoryNames names, CancellationToken cancel)
    {
        categoryRunning = true;
        try
        {
            do
            {
                categoryQueued = false;
                CheckAccount();
                if (names.Pending)
                {
                    var sent = names.WireNames();
                    await remote.WriteCategoryNamesAsync(sent, cancel, Store.AppliedGeneration);
                    CheckAccount();
                    names.MarkUploaded(sent);
                }
                else
                {
                    var current = await remote.ReadCategoryNamesAsync(cancel);
                    CheckAccount();
                    names.ApplyRemote(current);
                }
            } while (categoryQueued && !disposed);
        }
        catch (GeuttunResetException) when (!disposed) { names.Discard(); }
        catch (OperationCanceledException) { }
        catch (Exception error) when (IsSyncError(error)) { /* The names on this PC stay in use. */ }
        finally { categoryRunning = false; }
    }

    private void EnsureWatch()
    {
        if (disposed || visibleWindows.Count == 0 || watchCancellation != null) return;
        var connection = watchCancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        watchTask = WatchAsync(connection);
    }

    private async Task WatchAsync(CancellationTokenSource connection)
    {
        var cancel = connection.Token;
        var delay = 1;
        try
        {
            await Task.Yield();
            while (!cancel.IsCancellationRequested)
            {
                try
                {
                    await remote.ListenChangesAsync(cursor, async (notes, changedIds, readTime) =>
                    {
                        CheckAccount();
                        cancel.ThrowIfCancellationRequested();
                        if (notes != null)
                        {
                            if (Store.HasRemovedCopies(notes, readTime, changedIds)) await remote.CheckCacheRemovalAsync(cancel);
                            cancel.ThrowIfCancellationRequested();
                            Store.CacheRemote(notes, CheckAccount, readTime, changedIds);
                        }
                        delay = 1;
                        SetStatus("계정 메모 연결됨");
                    }, cancel);
                }
                catch (OperationCanceledException) when (cancel.IsCancellationRequested) { return; }
                catch (RpcException) when (cancel.IsCancellationRequested) { return; }
                catch (OperationCanceledException error) when (error is not TaskCanceledException) { return; }
                catch (Exception error) when (IsSyncError(error) || error is RpcException)
                {
                    if (cursor.ReadTime != null && error is RpcException { StatusCode: StatusCode.InvalidArgument or StatusCode.FailedPrecondition })
                        cursor.Reset();
                    ReportError(error);
                }
                await Task.Delay(TimeSpan.FromSeconds(delay), cancel);
                delay = Math.Min(delay * 2, 30);
            }
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
        finally
        {
            watchCancellation = null;
            connection.Dispose();
            if (cancel.IsCancellationRequested) EnsureWatch();
        }
    }

    private void OnChanged()
    {
        queued = true;
        if (!backingOff) Schedule(WriteDelay);
    }

    private void OnPendingEditReverted(string id) => revertedEdits.Add(id);

    private void Schedule(TimeSpan delay)
    {
        if (disposed || running) return;
        if (delay < TimeSpan.FromMilliseconds(1)) delay = TimeSpan.FromMilliseconds(1);
        if (timer.IsEnabled && timer.Interval - Stopwatch.GetElapsedTime(timerStarted) <= delay) return;
        timer.Stop();
        timer.Interval = delay;
        timerStarted = Stopwatch.GetTimestamp();
        timer.Start();
    }

    private async Task FlushAsync()
    {
        if (disposed || running) return;
        running = true;
        backingOff = false;
        queued = false;
        refreshRequested = false;
        var cancel = lifetime.Token;
        var retry = retryId;
        retryId = null;
        var retryConnection = false;
        long? nextSend = null;
        try
        {
            CheckAccount();
            foreach (var id in revertedEdits.ToArray())
            {
                revertedEdits.Remove(id);
                try { await ReconcileWatchAsync(id, cancel); }
                catch { revertedEdits.Add(id); throw; }
            }
            var pending = Store.PendingIds(retry);
            var sent = false;
            foreach (var id in pending)
            {
                // A new session gives the durable queue the same short grace period.
                // Only an explicit retry of this memo can skip the automatic idle check.
                var sendAt = Math.Max(sessionStarted, lastEditorInput.GetValueOrDefault(id)) + EditorIdleTicks;
                if (id != retry && sendAt > Stopwatch.GetTimestamp())
                {
                    nextSend = Math.Min(nextSend ?? sendAt, sendAt);
                    continue;
                }
                if (Store.TakeAttempt(id, retry, CheckAccount) is not { } attempt) continue;
                try
                {
                    var outcome = await remote.TryApplyAsync(attempt.Note, attempt.Revision.Base, cancel, attempt.Revision.ResetGeneration);
                    Store.FinishAttempt(id, attempt.Note, outcome, CheckAccount);
                    if (!outcome.Conflict) await ReconcileWatchAsync(id, cancel);
                    sent = true;
                }
                catch (GeuttunResetException reset) when (Store.AppliedGeneration >= reset.ResetAt)
                {
                    CheckAccount();
                    Store.RetireBefore(reset.ResetAt, includeCopies: false);
                }
            }
            if (sent) SetStatus("계정 메모 연결됨");
        }
        catch (OperationCanceledException error) when (error is not TaskCanceledException || disposed || cancel.IsCancellationRequested) { }
        catch (Exception error) when (IsSyncError(error))
        {
            retryConnection = !IsAuthError(error);
            ReportError(error);
        }
        finally
        {
            running = false;
            var now = Stopwatch.GetTimestamp();
            foreach (var id in lastEditorInput.Where(pair => pair.Value + EditorIdleTicks <= now).Select(pair => pair.Key).ToArray())
                lastEditorInput.Remove(id);
            // A refresh pressed while this write was failing asks for another attempt now, not after the automatic delay.
            if (retryConnection && !refreshRequested)
            {
                backingOff = true;
                Schedule(TimeSpan.FromSeconds(30));
            }
            else
            {
                if (queued) Schedule(WriteDelay);
                if (nextSend is { } sendAt) Schedule(Stopwatch.GetElapsedTime(now, sendAt));
            }
        }
    }

    private async Task ReconcileWatchAsync(string id, CancellationToken cancel)
    {
        if (cursor.ReadTime is not { } time) return;
        string[] changedIds = [id];
        var readTime = new DateTimeOffset(time.ToDateTime());
        if (Store.HasRemovedCopies(cursor.Notes, readTime, changedIds))
        {
            await remote.CheckCacheRemovalAsync(cancel);
            if (cursor.ReadTime is not { } current) return;
            readTime = new DateTimeOffset(current.ToDateTime());
        }
        // The previous snapshot may have skipped this memo while the edit was protected.
        Store.CacheRemote(cursor.Notes, CheckAccount, readTime, changedIds);
    }

    private static bool IsSyncError(Exception error) => error is HttpRequestException or TaskCanceledException or
        IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or InvalidDataException;

    private static bool IsAuthError(Exception error) =>
        error is FirebaseRefreshException { RequiresSignIn: true } or HttpRequestException { StatusCode: HttpStatusCode.Unauthorized } or
            RpcException { StatusCode: StatusCode.Unauthenticated or StatusCode.PermissionDenied };

    private void ReportError(Exception error)
    {
        var auth = IsAuthError(error);
        SetStatus(auth ? "계정 연결을 확인해 주세요. 변경은 이 PC에 저장됩니다." :
            "계정 동기화를 기다리고 있어요. 변경은 이 PC에 저장됩니다.", auth);
    }

    private void SetStatus(string status, bool needsReconnect = false)
    {
        if (disposed || Status == status && NeedsReconnect == needsReconnect) return;
        Status = status;
        NeedsReconnect = needsReconnect;
        StatusChanged?.Invoke();
    }

    internal Task StopAsync()
    {
        Dispose();
        return Task.WhenAll(watchTask, writeTask, categoryTask);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        timer.Stop();
        visibleWindows.Clear();
        Store.Changed -= OnChanged;
        Store.PendingEditReverted -= OnPendingEditReverted;
        lifetime.Cancel();
        lifetime.Dispose();
    }
}
