using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using ProPig.Habits;

internal static partial class WidgetSessionChecks
{
    private static async Task CheckTodoAuthentication(string profile, TodoFixture fixture)
    {
        var directory = Directory.CreateDirectory(Path.Combine(profile, "todo-auth")).FullName;
        var uid = fixture.Uid;
        var refresh = new TodoRefreshFixture(uid);
        var firebase = new FirebaseHabits(directory, refresh.RespondAsync);
        void WriteSession(string refreshToken) => File.WriteAllBytes(Path.Combine(directory, "session.bin"), ProtectedData.Protect(
            JsonSerializer.SerializeToUtf8Bytes(new Session(uid, refreshToken)), null, DataProtectionScope.CurrentUser));
        WriteSession("first-fixture-session");
        Check(await firebase.RestoreAsync(), "The shared Firebase token path should load the synthetic session.");
        var transport = new TodoAuthTransport(fixture.Token!);
        using var client = new HttpClient(transport.Rest()) { Timeout = TimeSpan.FromSeconds(6) };
        var sync = new AccountTodoSync(directory, uid, firebase.MemoSessionGuard(uid), (account, guard) =>
            new(client, fixture.Origin!, $"projects/{fixture.Project}/databases/pppp", account,
                (rejected, cancel) => firebase.WidgetTokenAsync(rejected, guard, cancel), guard, transport.Listen));
        sync.Store.Initialize(null);
        bool Cached() => sync.Store.Read().Tasks.Any(item => item.Id == WebTodoId);
        sync.AddView();
        try
        {
            await WaitFor(Cached, "The authenticated Listen did not populate the fixture cache.");
            var originalToken = transport.LatestListenToken;
            var loaded = transport.AcceptedListens;
            transport.ListenErrors.Enqueue(16);
            sync.Retry();
            await WaitFor(() => transport.AcceptedListens > loaded && transport.LatestListenToken != originalToken && Cached(),
                "Listen must renew a rejected ID token and immediately reconnect with the renewed token.");
            Check(!sync.Denied && refresh.Calls == 2, "An expiry must refresh once and preserve the existing account journal.");

            loaded = transport.AcceptedListens;
            refresh.FailNext = HttpStatusCode.ServiceUnavailable;
            transport.ListenErrors.Enqueue(16);
            sync.Retry();
            await WaitFor(() => refresh.Failures == 1 && sync.Status.Contains("기다리는", StringComparison.Ordinal), "Transient refresh failure was not surfaced.");
            Check(!sync.Denied && !sync.Store.Read().Revoked && Cached() && transport.AcceptedListens == loaded,
                "A transient refresh failure may not clear the local cache or start a parallel Listen.");
            await WaitFor(() => transport.AcceptedListens > loaded && Cached(), "The regular retry delay must recover a failed refresh.");

            transport.LoseWriteAsExpired = true;
            refresh.FailNext = HttpStatusCode.ServiceUnavailable;
            var beforeWrite = refresh.Calls;
            sync.Store.Save(TodoChange.Create(FixtureTodo("auth-refresh-receipt", "Token refresh after lost acknowledgement")));
            await WaitFor(() => transport.LostWrites == 1 && refresh.Failures == 2,
                "The expired write should exercise the temporary refresh failure after a committed receipt.");
            Check(!sync.Denied && Cached() && sync.Store.Read().Pending.Count == 1,
                "A temporarily failed write refresh must keep the cache and pending receipt identity.");
            await WaitFor(() => transport.LostWrites == 1 && sync.Store.Read().Pending.Count == 0,
                "A lost successful write followed by token refresh must finish via the same receipt.", seconds: 26);
            Check(refresh.Calls == beforeWrite + 2 && transport.Commits == 1,
                "Replay after authentication expiry must keep the receipt and avoid a second commit.");

            transport.BlockWrites = true;
            sync.Store.Save(TodoChange.Create(FixtureTodo("auth-permission-pending", "Local while permission is being checked")));
            var retries = refresh.Calls;
            transport.ListenErrors.Enqueue(7);
            transport.ListenErrors.Enqueue(7);
            sync.Retry();
            await WaitFor(() => sync.Denied, "Confirmed permission denial after refresh must show the reconnect status.");
            Check(refresh.Calls == retries + 1 && sync.Store.Read() is { Revoked: true, Tasks.Count: 0, Pending.Count: 1 },
                "Confirmed denial hides cached rows and retains the pending operation.");
            transport.BlockWrites = false;
            sync.Retry();
            await WaitFor(() => !sync.Denied && Cached() && sync.Store.Read().Pending.Count == 0, "Renewed authorization did not resume both Listen and writes.");

            transport.BlockWrites = true;
            sync.Store.Save(TodoChange.Create(FixtureTodo("auth-disabled-pending", "Only local for disabled account fixture")));
            refresh.FailNext = HttpStatusCode.BadRequest;
            refresh.Reason = "USER_DISABLED";
            transport.ListenErrors.Enqueue(16);
            sync.Retry();
            await WaitFor(() => sync.Denied, "Server-confirmed disabled account did not show the reconnect status.");
            Check(firebase.Uid == null && new TodoStore(directory, uid).Read() is { Revoked: false, Tasks.Count: > 0, Pending.Count: 1 } &&
                firebase.Deletion.Read(uid).DeletedAt == null,
                "A disabled account must sign out while keeping its local copy and pending edit.");
        }
        finally
        {
            sync.RemoveView();
            await sync.StopAsync();
        }

        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        WriteSession("before-switch-fixture-session");
        Check(await firebase.RestoreAsync(), "The account must reconnect before exercising concurrent refresh.");
        var previous = firebase.MemoSessionGuard(uid);
        var blocker = new TodoRefreshPause();
        refresh.Pause = blocker;
        var retired = firebase.WidgetTokenAsync(refresh.LatestId, previous, limit.Token);
        await blocker.Entered.Task.WaitAsync(limit.Token);
        firebase.SignOut();
        WriteSession("next-fixture-session");
        var loadedSession = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var replacement = firebase.RestoreAsync(() => loadedSession.SetResult());
        await loadedSession.Task.WaitAsync(limit.Token);
        blocker.Release.TrySetResult();
        try { await retired; throw new InvalidOperationException("A previous generation's late refresh was returned."); }
        catch (OperationCanceledException) when (!limit.IsCancellationRequested) { }
        Check(await replacement && refresh.LastRefreshToken == "next-fixture-session" &&
            await firebase.WidgetTokenAsync(null, firebase.MemoSessionGuard(uid), limit.Token) == refresh.LatestId,
            "Only the new generation's refresh may update the shared Firebase session.");
        Console.WriteLine("PASS synthetic Listen and commit expiry, temporary refresh failure, confirmed permission/disabled account, durable receipts and retired same-UID refresh.");
    }

    private sealed class TodoRefreshPause
    {
        internal TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class TodoRefreshFixture(string uid)
    {
        internal int Calls, Failures;
        internal HttpStatusCode? FailNext;
        internal string? Reason;
        internal TodoRefreshPause? Pause;
        internal string LatestId = "", LastRefreshToken = "";

        internal async Task<HttpResponseMessage> RespondAsync(string refreshToken, CancellationToken cancel)
        {
            var sequence = ++Calls;
            LastRefreshToken = refreshToken;
            if (Pause is { } pending)
            {
                Pause = null;
                pending.Entered.SetResult();
                await pending.Release.Task.WaitAsync(cancel);
            }
            if (FailNext is { } status)
            {
                var reason = Reason ?? "SERVICE_UNAVAILABLE";
                FailNext = null;
                Reason = null;
                Failures++;
                return new(status) { Content = JsonContent.Create(new { error = new { message = reason } }) };
            }
            LatestId = "fixture-token-" + sequence;
            return new(HttpStatusCode.OK) { Content = JsonContent.Create(new { user_id = uid, id_token = LatestId, refresh_token = refreshToken, expires_in = "3600" }) };
        }
    }

    private sealed class TodoAuthTransport(string emulatorToken)
    {
        internal readonly System.Collections.Concurrent.ConcurrentQueue<int> ListenErrors = new();
        internal volatile string LatestListenToken = "";
        internal volatile bool LoseWriteAsExpired, BlockWrites;
        internal int AcceptedListens, LostWrites, Commits;
        internal HttpMessageHandler Listen() => new Handler(this, emulatorToken, listen: true);
        internal HttpMessageHandler Rest() => new Handler(this, emulatorToken, listen: false);

        private sealed class Handler(TodoAuthTransport record, string emulatorToken, bool listen)
            : DelegatingHandler(new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false })
        {
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
            {
                var authorization = request.Headers.GetValues("authorization").Single();
                if (!authorization.StartsWith("Bearer fixture-token-", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Only synthetic lease tokens are permitted in this fixture.");
                request.Headers.Authorization = new("Bearer", emulatorToken);
                if (listen)
                {
                    if (record.ListenErrors.TryDequeue(out var status))
                    {
                        var denied = new HttpResponseMessage(HttpStatusCode.OK) { Version = HttpVersion.Version20, Content = new ByteArrayContent([]) };
                        denied.Content.Headers.ContentType = new("application/grpc");
                        denied.Headers.TryAddWithoutValidation("grpc-status", status.ToString(System.Globalization.CultureInfo.InvariantCulture));
                        return denied;
                    }
                    record.LatestListenToken = authorization[7..];
                    Interlocked.Increment(ref record.AcceptedListens);
                }
                else if (record.BlockWrites) throw new HttpRequestException("Synthetic write transport unavailable.");
                var response = await base.SendAsync(request, cancel);
                if (listen || !response.IsSuccessStatusCode || !request.RequestUri!.AbsolutePath.EndsWith(":commit", StringComparison.Ordinal)) return response;
                Interlocked.Increment(ref record.Commits);
                if (!record.LoseWriteAsExpired) return response;
                record.LoseWriteAsExpired = false;
                Interlocked.Increment(ref record.LostWrites);
                response.Dispose();
                return new(HttpStatusCode.Unauthorized);
            }
        }
    }
}
