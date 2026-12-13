using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Windows.Threading;
using Grpc.Core;

namespace ProPig.Habits;

internal sealed class AccountTodoSync
{
    private readonly TodoFirestore cloud;
    private readonly Action checkSession;
    private readonly CancellationTokenSource lifetime = new();
    private readonly DispatcherTimer timer = new();
    private readonly TodoFirestore.WatchState cursor = new();
    private CancellationTokenSource? watch;
    private Task readTask = Task.CompletedTask, saveTask = Task.CompletedTask;
    private int views;
    private bool stopped, sending, requested, refreshRequested, denied;

    internal TodoStore Store { get; }
    internal bool Denied => denied;
    private const string ConnectedStatus = "계정 할 일 연결됨";
    internal string Status { get; private set; } = "계정 연결 확인 중";
    internal bool Connected => Status == ConnectedStatus;
    internal event Action? StatusChanged;

    internal AccountTodoSync(string root, string uid, Action checkSession, Func<string, Action, TodoFirestore> open,
        Func<DateTimeOffset?>? resetGeneration = null)
    {
        this.checkSession = checkSession;
        Store = new(root, uid, CheckAccount, resetGeneration);
        Store.Changed += RequestSave;
        cloud = open(uid, CheckAccount);
        timer.Tick += (_, _) => { timer.Stop(); saveTask = SendAsync(); };
    }

    private void CheckAccount()
    {
        if (stopped) throw new OperationCanceledException();
        checkSession();
    }

    internal void Start() { if (Store.Exists) RequestSave(); }

    internal void AddView()
    {
        views++;
        EnsureWatch();
        Start();
    }

    internal void RemoveView()
    {
        if (--views == 0) watch?.Cancel();
    }

    internal void Retry()
    {
        watch?.Cancel();
        EnsureWatch();
        timer.Stop();
        refreshRequested = true;
        RequestSave();
    }

    private void EnsureWatch()
    {
        if (stopped || views == 0 || watch != null) return;
        watch = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        readTask = ObserveAsync(watch);
    }

    private async Task ObserveAsync(CancellationTokenSource connection)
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
                    await cloud.WatchAsync(cursor, async (tasks, categories, readTime) =>
                    {
                        var local = Store.Read();
                        var taskIds = tasks.Select(task => task.Id).ToHashSet(StringComparer.Ordinal);
                        var categoryIds = categories.Select(category => category.Id).ToHashSet(StringComparer.Ordinal);
                        if (local.Tasks.Any(task => !taskIds.Contains(task.Id)) ||
                            local.Categories.Any(category => !categoryIds.Contains(category.Id)))
                            await cloud.CheckCacheRemovalAsync(cancel);
                        CheckAccount();
                        return Store.Receive(tasks, categories, readTime);
                    }, () =>
                    {
                        delay = 1;
                        Report(ConnectedStatus);
                    }, cancel);
                }
                catch (RpcException) when (cancel.IsCancellationRequested) { return; }
                catch (OperationCanceledException error) when (error is not TaskCanceledException) { return; }
                catch (Exception error) when (SyncError(error))
                {
                    if (error is RpcException { StatusCode: StatusCode.InvalidArgument or StatusCode.FailedPrecondition }) cursor.Reset();
                    if (HandleError(error)) return;
                }
                await Task.Delay(TimeSpan.FromSeconds(delay), cancel);
                delay = Math.Min(30, delay * 2);
            }
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
        finally
        {
            watch = null;
            connection.Dispose();
            if (cancel.IsCancellationRequested) EnsureWatch();
        }
    }

    private void RequestSave()
    {
        requested = true;
        if (!timer.IsEnabled) Schedule(TimeSpan.FromMilliseconds(400));
    }

    private void Schedule(TimeSpan delay)
    {
        if (stopped || sending || denied) return;
        timer.Interval = delay;
        timer.Start();
    }

    private async Task SendAsync()
    {
        if (stopped || sending || denied) return;
        sending = true;
        requested = refreshRequested = false;
        var retry = false;
        var cancel = lifetime.Token;
        try
        {
            CheckAccount();
            var state = Store.Read();
            if (state is { Revoked: false, LegacyPendingHeld: true, LegacyResumeRequested: true })
            {
                var old = await cloud.ReadReceiptAsync(state.ClientId, cancel);
                CheckAccount();
                Store.ResumeLegacy(state.ClientId, old);
                state = Store.Read();
            }
            while (!state.Revoked && !state.LegacyPendingHeld && state.Pending.FirstOrDefault() is { } next)
            {
                try
                {
                    var outcome = await cloud.ReplayAsync(state.ClientId, next, cancel);
                    CheckAccount();
                    Store.Acknowledge(state.ClientId, next, outcome);
                }
                catch (GeuttunResetException reset) when (Store.AppliedGeneration >= reset.ResetAt)
                {
                    CheckAccount();
                    Store.RetireBefore(reset.ResetAt);
                }
                state = Store.Read();
            }
        }
        catch (OperationCanceledException error) when (error is not TaskCanceledException || cancel.IsCancellationRequested) { }
        catch (Exception error) when (SyncError(error))
        {
            retry = !HandleError(error);
            if (!retry) watch?.Cancel();
        }
        finally
        {
            sending = false;
            // A refresh pressed while this save was failing asks for another attempt now; an ordinary edit keeps the automatic delay.
            if (retry && !refreshRequested) Schedule(TimeSpan.FromSeconds(15));
            else if (requested) Schedule(TimeSpan.FromMilliseconds(400));
        }
    }

    internal static bool StorageError(Exception error) => error is IOException or InvalidDataException or UnauthorizedAccessException or JsonException;
    private static bool SyncError(Exception error) => StorageError(error) || error is HttpRequestException or RpcException or
        TaskCanceledException or FormatException or InvalidOperationException;

    private bool HandleError(Exception error)
    {
        var unauthorized = error is FirebaseRefreshException { RequiresSignIn: true } ||
            error is RpcException { StatusCode: StatusCode.PermissionDenied };
        if (unauthorized)
        {
            cursor.Reset();
            try { if (error is not FirebaseRefreshException) Store.Deny(); }
            catch (OperationCanceledException) { return true; }
            catch (Exception disk) when (StorageError(disk)) { /* The live view must still hide the data. */ }
            Report("계정 연결을 다시 확인해 주세요. 대기 중인 변경은 이 PC에 있어요.", true);
        }
        else if (!denied) Report(StorageError(error) && error is not InvalidDataException
            ? "이 PC의 할 일을 저장하지 못했어요."
            : "연결을 기다리는 중이에요. 변경은 이 PC에 저장돼요.");
        return unauthorized;
    }

    private void Report(string status, bool unauthorized = false)
    {
        if (stopped || status == Status && unauthorized == denied) return;
        var resume = denied && !unauthorized;
        denied = unauthorized;
        Status = status;
        StatusChanged?.Invoke();
        if (resume) RequestSave();
    }

    internal Task StopAsync()
    {
        if (!stopped)
        {
            stopped = true;
            timer.Stop();
            Store.Changed -= RequestSave;
            lifetime.Cancel();
            lifetime.Dispose();
        }
        return Task.WhenAll(readTask, saveTask);
    }
}
