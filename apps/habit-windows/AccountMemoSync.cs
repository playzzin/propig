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
    private readonly MemoFirestore remote;
    private readonly Action checkSession;
    private readonly CancellationTokenSource lifetime = new();
    private readonly DispatcherTimer timer = new();
    private readonly HashSet<ProPigWindow> visibleWindows = [];
    private readonly MemoFirestore.Cursor cursor = new();
    private CancellationTokenSource? watchCancellation;
    private Task watchTask = Task.CompletedTask;
    private Task writeTask = Task.CompletedTask;
    private bool disposed, running, queued;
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
        if (force || !timer.IsEnabled) Schedule(WriteDelay);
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
        if (!running && !timer.IsEnabled) Schedule(WriteDelay);
    }

    private void Schedule(TimeSpan delay)
    {
        if (disposed || running) return;
        timer.Stop();
        timer.Interval = delay;
        timer.Start();
    }

    private async Task FlushAsync()
    {
        if (disposed || running) return;
        running = true;
        queued = false;
        var cancel = lifetime.Token;
        var retry = retryId;
        retryId = null;
        var retryConnection = false;
        try
        {
            CheckAccount();
            var pending = Store.PendingIds(retry);
            foreach (var id in pending)
            {
                if (Store.TakeAttempt(id, retry, CheckAccount) is not { } attempt) continue;
                try
                {
                    var outcome = await remote.TryApplyAsync(attempt.Note, attempt.Revision.Base, cancel, attempt.Revision.ResetGeneration);
                    Store.FinishAttempt(id, attempt.Note, outcome, CheckAccount);
                    // A watch update can arrive while this row is still protected by the queue.
                    // Reconcile only the settled row with the latest committed watch snapshot.
                    if (!outcome.Conflict && cursor.ReadTime is { } readTime)
                    {
                        string[] changedIds = [id];
                        var snapshotTime = new DateTimeOffset(readTime.ToDateTime());
                        if (Store.HasRemovedCopies(cursor.Notes, snapshotTime, changedIds))
                            await remote.CheckCacheRemovalAsync(cancel);
                        if (cursor.ReadTime == readTime)
                            Store.CacheRemote(cursor.Notes, CheckAccount, snapshotTime, changedIds);
                    }
                }
                catch (GeuttunResetException reset) when (Store.AppliedGeneration >= reset.ResetAt)
                {
                    CheckAccount();
                    Store.RetireBefore(reset.ResetAt, includeCopies: false);
                }
            }
            if (pending.Length != 0) SetStatus("계정 메모 연결됨");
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
            if (retryConnection) Schedule(TimeSpan.FromSeconds(30));
            else if (queued) Schedule(WriteDelay);
        }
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
        return Task.WhenAll(watchTask, writeTask);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        timer.Stop();
        visibleWindows.Clear();
        Store.Changed -= OnChanged;
        lifetime.Cancel();
        lifetime.Dispose();
    }
}
