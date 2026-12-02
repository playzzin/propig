using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Windows.Threading;

namespace ProPig.Habits;

// One worker per native account session. A closed editor leaves its durable queue with this worker.
internal sealed class AccountMemoSync : IDisposable
{
    private readonly MemoFirestore remote;
    private readonly Action checkSession;
    private readonly CancellationTokenSource lifetime = new();
    private readonly DispatcherTimer timer = new();
    private readonly DispatcherTimer poll = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(30) };
    private readonly HashSet<ProPigWindow> visibleWindows = [];
    private DateTimeOffset lastRefresh;
    private bool disposed, running, refresh, queued, refreshFailed;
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
            _ = RunAsync();
        };
        poll.Tick += (_, _) =>
        {
            if (!NeedsReconnect && !running && !refreshFailed) Refresh();
        };
    }

    internal void CheckAccount()
    {
        if (disposed) throw new OperationCanceledException("The memo account session ended.");
        checkSession();
    }

    internal void Start()
    {
        if (!Store.Exists) return;
        // Only fetch account documents when a memo view requests them.
        Schedule(TimeSpan.FromMilliseconds(450));
    }

    internal void SetVisible(ProPigWindow window, bool visible)
    {
        if (disposed) return;
        if (visible)
        {
            if (!visibleWindows.Add(window) || visibleWindows.Count != 1) return;
            poll.Start();
            Refresh();
        }
        else if (visibleWindows.Remove(window) && visibleWindows.Count == 0)
        {
            poll.Stop();
            refresh = refreshFailed = false;
        }
    }

    internal void Refresh(bool force = false, string? retry = null)
    {
        if (!Store.Exists || disposed ||
            !force && (refresh || DateTimeOffset.UtcNow - lastRefresh < TimeSpan.FromSeconds(10))) return;
        refresh = queued = true;
        if (retry != null) retryId = retry;
        Schedule(TimeSpan.FromMilliseconds(75));
    }

    private void OnChanged()
    {
        queued = true;
        if (!running && !timer.IsEnabled) Schedule(TimeSpan.FromMilliseconds(450));
    }

    private void Schedule(TimeSpan delay)
    {
        if (disposed || running) return;
        timer.Stop();
        timer.Interval = delay;
        timer.Start();
    }

    private async Task RunAsync()
    {
        if (disposed || running) return;
        running = true;
        queued = false;
        var cancel = lifetime.Token;
        var pull = refresh || refreshFailed;
        refresh = refreshFailed = false;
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
                var outcome = await remote.TryApplyAsync(attempt.Note, attempt.Revision.Base, cancel);
                Store.FinishAttempt(id, attempt.Note, outcome, CheckAccount);
            }
            if (pull)
            {
                var notes = await remote.ListAsync(cancel);
                Store.CacheRemote(notes, CheckAccount);
                lastRefresh = DateTimeOffset.UtcNow;
            }
            if (pull || pending.Length != 0) SetStatus("계정 메모 연결됨");
        }
        catch (OperationCanceledException error) when (error is not TaskCanceledException || disposed || cancel.IsCancellationRequested) { }
        catch (Exception error) when (error is HttpRequestException or TaskCanceledException or
            IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or InvalidDataException)
        {
            var auth = error is HttpRequestException { StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden };
            retryConnection = !auth;
            refreshFailed = pull && !auth && visibleWindows.Count != 0;
            SetStatus(auth ? "계정 연결을 확인해 주세요. 변경은 이 PC에 저장됩니다." :
                "계정 동기화를 기다리고 있어요. 변경은 이 PC에 저장됩니다.", auth);
        }
        finally
        {
            running = false;
            if (retryConnection) Schedule(TimeSpan.FromSeconds(30));
            else if (queued) Schedule(TimeSpan.FromMilliseconds(450));
        }
    }

    private void SetStatus(string status, bool needsReconnect = false)
    {
        if (disposed || Status == status && NeedsReconnect == needsReconnect) return;
        Status = status;
        NeedsReconnect = needsReconnect;
        StatusChanged?.Invoke();
    }

    public void Dispose()
    {
        disposed = true;
        timer.Stop();
        poll.Stop();
        visibleWindows.Clear();
        Store.Changed -= OnChanged;
        lifetime.Cancel();
        lifetime.Dispose();
    }
}
