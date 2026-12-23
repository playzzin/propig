using System.IO;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using ProPig.Habits;

internal static class AccountDeletionChecks
{
    private sealed record Fixture(string Uid, string Refresh, string OtherUid, string OtherRefresh,
        string Project, int AuthPort, int FirestorePort);

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    internal static async Task Run(string phase, string root, string? installedFixture = null)
    {
        var folder = new DirectoryInfo(Path.GetFullPath(root));
        if (installedFixture == null)
            Check(folder.Parent?.FullName == Path.TrimEndingDirectorySeparator(Path.GetTempPath()) &&
                folder.Name.StartsWith("propig-win-delete-", StringComparison.Ordinal) &&
                !folder.Attributes.HasFlag(FileAttributes.ReparsePoint), "A dedicated temporary fixture is required.");
        else
            Check(DesktopShortcut.CurrentApplicationId()?.StartsWith("ProPig.Habits.Development_", StringComparison.Ordinal) == true &&
                root == FirebaseHabits.AppDirectory && phase is "consent-keep" or "consent-geuttun",
                "The update fixture must run under the installed development package identity.");
        var fixture = JsonSerializer.Deserialize<Fixture>(File.ReadAllText(installedFixture ?? Path.Combine(root, "fixture.json")))!;
        Check(fixture.Project == "demo-propig-windows-deletion" && fixture.AuthPort is > 0 and <= 65535 &&
            fixture.FirestorePort is > 0 and <= 65535, "Only the loopback demo emulator is supported.");
        var uid = fixture.Uid;
        var emulatorAuth = $"http://127.0.0.1:{fixture.AuthPort}";
        var origin = $"http://127.0.0.1:{fixture.FirestorePort}";
        var endpoints = new FirebaseEndpoints(origin, $"projects/{fixture.Project}/databases/pppp",
            emulatorAuth + "/identitytoolkit.googleapis.com", emulatorAuth + "/securetoken.googleapis.com", "synthetic-emulator");
        if (phase is "consent-geuttun" or "consent-account" or "consent-keep")
        {
            InstalledEdits? previous = null;
            if (installedFixture != null && phase == "consent-keep")
            {
                var token = new Session(fixture.Uid, fixture.Refresh);
                File.WriteAllBytes(Path.Combine(root, "session.bin"),
                    ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(token), null, DataProtectionScope.CurrentUser));
                var memoWindow = new AccountMemoStore(root, uid).ReadJournal();
                var todoWindow = new TodoStore(root, uid).Read();
                previous = new(memoWindow.Notes["old-memo"], memoWindow.AccountRevisions!["old-memo"],
                    todoWindow.ClientId, todoWindow.Pending.Single(), new HabitLedger(root, uid).Read().Pending.Single());
            }
            RunConsentWindow(root, fixture, endpoints, phase == "consent-account", phase == "consent-keep",
                installedFixture != null);
            if (previous != null) await VerifyInstalledWrites(root, uid, endpoints, previous);
            return;
        }
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(58));
        var cancel = deadline.Token;
        using var observer = new RestObserver(origin, emulatorAuth);
        using var client = new HttpClient(observer) { Timeout = TimeSpan.FromSeconds(20) };
        var firebase = new FirebaseHabits(root, endpoints: endpoints with { Functions = emulatorAuth }, transport: client);
        var store = firebase.Deletion;
        void SeedSession(string user, string refresh)
        {
            var bytes = JsonSerializer.SerializeToUtf8Bytes(new Session(user, refresh));
            File.WriteAllBytes(Path.Combine(root, "session.bin"), ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser));
        }
        if (phase == "seed") SeedSession(uid, fixture.Refresh);
        if (phase != "deleted") Check(await firebase.RestoreAsync() && firebase.Uid == uid, "The emulator session did not restore.");
        var guard = firebase.MemoSessionGuard(uid);
        var memo = firebase.OpenMemoFirestore(uid, guard);
        var todo = firebase.OpenTodoFirestore(uid, guard);
        var today = FirebaseHabits.Today;
        var habit = new Habit("native-habit", "Native habit", "Fixture", 0x42D392, 1, false);
        var memos = new AccountMemoStore(root, uid, () => firebase.ResetGeneration(uid));
        var todos = new TodoStore(root, uid, resetGeneration: () => firebase.ResetGeneration(uid));
        var ledger = new HabitLedger(root, uid, () => firebase.ResetGeneration(uid));
        void QueueMemo(string id, string content)
        {
            var original = LocalMemo.New(id);
            memos.Save(original, original with { Content = content }, creating: true);
        }
        TodoChange TaskChange(string label)
        {
            var stamp = DateTimeOffset.UtcNow.ToString("O");
            return TodoChange.Create(new QuickTodo(label, label, "", "", today.ToString("yyyy-MM-dd"), "",
                new("once", [], [], []), [], stamp, stamp));
        }
        async Task WriteHabit(DateTimeOffset? generation)
        {
            var snapshot = await firebase.LoadSnapshot([today]);
            Check(snapshot.Rows[today].Any(row => row.Id == habit.Id), "Fixture habit was missing.");
            await firebase.SaveCheckAsync(uid, today, habit, true, snapshot.Revision, generation);
        }
        async Task WriteWeather(string station, DateTimeOffset? generation)
        {
            var weather = new NativeWeatherForecast.Preference
            {
                Station = station, Client = Guid.NewGuid(), Revision = Guid.NewGuid(),
                Pending = true, ResetGeneration = generation,
            };
            Check(await firebase.SyncWeatherPreferenceAsync(uid, weather, () => true, () => true, cancel) == station,
                "Native weather write did not commit.");
        }
        Task WritePcSample(int cpu)
        {
            var sampledAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            return firebase.WritePcSnapshotAsync(uid, Guid.ParseExact("0123456789abcdef0123456789abcdef", "N"),
                new(1, sampledAt, new(sampledAt, cpu, null, null, null, null, null, [], null), null, null, null), cancel);
        }
        async Task RejectReset(Func<Task> write)
        {
            try { await write(); }
            catch (GeuttunResetException) { return; }
            throw new InvalidOperationException("An older generation was sent after reset.");
        }
        switch (phase)
        {
            case "seed":
                await firebase.CheckDeletionAsync(uid, cancel);
                await firebase.CheckDeletionAsync(uid, cancel);
                Check(observer.StatusCalls == 0, "Ordinary account observations must omit the deletion callable.");
                await firebase.CheckDeletionAsync(uid, cancel, forceAuth: true);
                await firebase.CheckDeletionAsync(uid, cancel);
                Check(observer.StatusCalls == 1, "The deletion page may ask for status without enabling normal polling.");
                Check(!(await memo.TryApplyAsync(LocalMemo.New("native-memo") with { Content = "Native memo" }, null, cancel)).Conflict,
                    "Native memo did not commit.");
                Check((await todo.ReplayAsync("native-check", new(1, TaskChange("native-task")), cancel)).Result == "applied",
                    "Native to-do did not commit.");
                await WriteHabit(null);
                await WriteWeather("47153", null);
                await firebase.WriteDeviceAsync(new(uid, "0123456789abcdef0123456789abcdef",
                    new("Native test PC", "1.4.4.0", "Windows 11", DeviceRegistry.Capabilities), [], true), cancel);
                await firebase.RunWindowsControls(uid, guard, async rest =>
                {
                    var device = rest.User(uid) + "/devices/0123456789abcdef0123456789abcdef";
                    var before = await rest.Read(device) ?? throw new InvalidOperationException("The native device was not persisted.");
                    await rest.Commit([WindowsControlRest.Write(device, new() { ["appVersion"] = "1.4.5.0" }, before, ["lastSeenAt"], ["appVersion"])]);
                }, cancel);
                await WritePcSample(17);
                memos.Initialize([], guard);
                QueueMemo("old-memo", "Local old memo");
                todos.Initialize(null);
                todos.Save(TaskChange("old-task"));
                ledger.Merge(new Dictionary<DateOnly, IReadOnlyList<Habit>> { [today] = [habit] });
                ledger.Set(today, habit, true);
                Check(memos.ReadJournal().AccountRevisions!["old-memo"].ResetGeneration == null &&
                    todos.Read().Pending.Single().ResetGeneration == null && ledger.Read().Pending.Single().ResetGeneration == null,
                    "Legacy-equivalent pending edits must have the oldest generation.");
                break;
            case "locked":
                observer.LockStatus = true;
                try
                {
                    await memo.TryApplyAsync(LocalMemo.New("locked-memo") with { Content = "Blocked by server lock" }, null, cancel);
                    throw new InvalidOperationException("The deletion lock allowed a Windows REST write.");
                }
                catch (HttpRequestException error) when (error.StatusCode == HttpStatusCode.Forbidden) { }
                Check(store.Read(uid).DeletedAt == null && store.Read(uid).ResetAt == null && memos.PendingIds(null).Length == 1,
                    "Write permission denial must not be treated as confirmed deletion.");
                await firebase.CheckDeletionAsync(uid, cancel);
                Check(observer.StatusCalls == 1 && firebase.DeletionInProgress(uid),
                    "A denied write must request status for only its UID.");
                observer.LockStatus = false;
                await firebase.CheckDeletionAsync(uid, cancel);
                await firebase.CheckDeletionAsync(uid, cancel);
                Check(observer.StatusCalls == 2 && !firebase.DeletionInProgress(uid),
                    "After the lock clears, ordinary observations must stop calling the function.");
                break;
            case "reset":
                observer.ResetBeforeMemoCommit = $"{origin}/v1/{endpoints.Database}/documents/users/{uid}/accountState/geuttunReset";
                await RejectReset(() => memo.TryApplyAsync(LocalMemo.New("old-memo") with { Content = "Local old memo" }, null, cancel));
                Check(observer.ResetBeforeMemoCommit == null, "The marker must land between the preflight read and the commit.");
                var reset = store.Read(uid).ResetAt ?? throw new InvalidOperationException("Reset detection must persist before consent.");
                var isolatedStatus = Directory.CreateDirectory(Path.Combine(root, "status-unavailable")).FullName;
                File.Copy(Path.Combine(root, "session.bin"), Path.Combine(isolatedStatus, "session.bin"));
                var observing = new FirebaseHabits(isolatedStatus, endpoints: endpoints with { Functions = emulatorAuth }, transport: client);
                Check(await observing.RestoreAsync(), "The independent status fixture did not restore.");
                observer.StatusUnavailable = true;
                try
                {
                    await observing.CheckDeletionAsync(uid, cancel, checkStatus: true);
                    throw new InvalidOperationException("The expected callable outage was ignored.");
                }
                catch (HttpRequestException error) when (error.InnerException is HttpRequestException
                    { StatusCode: HttpStatusCode.ServiceUnavailable }) { }
                Check(observing.Deletion.Read(uid).ResetAt == reset && observing.Uid == uid,
                    "The status service outage must still allow direct observation of the reset marker.");
                guard = firebase.MemoSessionGuard(uid);
                todo = firebase.OpenTodoFirestore(uid, guard);
                await RejectReset(() => todo.ReplayAsync(todos.Read().ClientId, todos.Read().Pending[0], cancel));
                await RejectReset(() => WriteHabit(null));
                Check(firebase.Uid == uid && memos.PendingIds(null).Length == 1 && todos.Read().Pending.Count == 1,
                    "The reset must keep authentication and preserve the local copy before consent.");
                store.Decide(uid, reset, keep: true);
                break;
            case "resume":
                var job = store.Read(uid).Cleanup.Single();
                var cleanup = new WindowsAccountCleanup(root);
                Check(cleanup.Run(job, anotherKnownOwner: true).Failed.Length == 0 && store.Complete(job), "The persisted cleanup did not resume.");
                Check(firebase.Uid == uid && memos.ReadJournal().AccountRevisions!["old-memo"].Retained &&
                    todos.Read().Retained.Count == 1 && ledger.Read().Retained.Count == 1,
                    "Keep must retire pending edits while retaining the local data.");
                var generation = firebase.ResetGeneration(uid) ?? throw new InvalidOperationException("Reset generation missing.");
                var memoId = "new-memo_r" + generation.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture);
                QueueMemo(memoId, "New generation");
                todos.Save(TaskChange("new-task"));
                ledger.Set(today, habit, true);
                memos.RetireBefore(job.ResetAt!.Value, includeCopies: false);
                todos.RetireBefore(job.ResetAt.Value);
                ledger.RetireBefore(job.ResetAt.Value);
                Check(memos.ReadJournal().AccountRevisions![memoId].ResetGeneration == generation &&
                    todos.Read().Pending.Single().ResetGeneration == generation && ledger.Read().Pending.Single().ResetGeneration == generation,
                    "The same reset must preserve later edits and their pinned generation.");
                var attempt = memos.TakeAttempt(memoId, null, guard)!.Value;
                var created = await memo.TryApplyAsync(attempt.Note, attempt.Revision.Base, cancel, attempt.Revision.ResetGeneration);
                var note = created.Remote ?? throw new InvalidOperationException("Generation memo was not written.");
                Check(!(await memo.TryApplyAsync(note with { Content = "New generation, revised" }, MemoFields.From(note), cancel, generation)).Conflict,
                    "The Windows-format generation memo did not update.");
                var todoState = todos.Read();
                var operation = todoState.Pending.Single();
                Check((await todo.ReplayAsync(todoState.ClientId, operation, cancel)).Result == "applied", "New to-do was not created.");
                var task = operation.Change.Task!;
                var done = TodoChange.Complete(task, task.StartDate, true);
                Check((await todo.ReplayAsync(todoState.ClientId, new(operation.Sequence + 1, done, ResetGeneration: generation), cancel)).Result == "applied",
                    "The completion transform was not applied.");
                var timestamp = generation.ToString("O");
                var category = TodoChange.Create(new QuickTodoCategory("native-category", "Native category", "blue", timestamp, timestamp));
                Check((await todo.ReplayAsync("native-category-check", new(1, category, ResetGeneration: generation), cancel)).Result == "applied",
                    "The category and its receipt were not written.");
                await WriteHabit(generation);
                await WriteWeather("47153", generation);
                await WriteWeather("47108", generation);
                await WritePcSample(21);
                await WritePcSample(22);
                break;
            case "switch":
                observer.FailRefreshTransiently = true;
                try
                {
                    await firebase.CheckDeletionAsync(uid, cancel, forceAuth: true);
                    throw new InvalidOperationException("The expected temporary Auth failure was ignored.");
                }
                catch (FirebaseRefreshException error) when (!error.RequiresSignIn && error.StatusCode == HttpStatusCode.ServiceUnavailable) { }
                Check(firebase.Uid == uid && store.Read(uid).DeletedAt == null,
                    "A temporary failure claiming USER_NOT_FOUND must leave the account intact.");
                var sessionFile = Path.Combine(root, "session.bin");
                var diskSession = File.ReadAllBytes(sessionFile);
                observer.PauseRefresh();
                var pending = firebase.CheckDeletionAsync(uid, cancel, forceAuth: true);
                await observer.Entered.Task.WaitAsync(cancel);
                firebase.SignOut();
                SeedSession(fixture.OtherUid, fixture.OtherRefresh);
                var activated = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var next = firebase.RestoreAsync(() => activated.SetResult());
                await activated.Task.WaitAsync(cancel);
                observer.Resume.TrySetResult();
                try { await pending; throw new InvalidOperationException("A retired account response was accepted."); }
                catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { }
                Check(await next && firebase.Uid == fixture.OtherUid && store.Read(fixture.OtherUid).DeletedAt == null,
                    "A late response changed the replacement account.");
                File.WriteAllBytes(sessionFile, diskSession);
                break;
            case "deleted":
                Check(!await firebase.RestoreAsync() && firebase.Uid == null && store.Read(uid).DeletedAt != null &&
                    observer.Lookups == 1 && !File.Exists(Path.Combine(root, "session.bin")),
                    "Deleted Auth user must be confirmed by lookup, end the session and leave a local decision.");
                break;
            case "cleanup-durability":
                CheckCleanupDurability(Path.Combine(root, "durability"));
                CheckRedirectedCleanup(Path.Combine(root, "redirects"));
                break;
            default: throw new InvalidOperationException("Unknown fixture phase.");
        }
        Check(observer.Commits == observer.GuardedCommits, "A product write did not commit with a marker read in the same transaction.");
        Console.WriteLine($"PASS Windows product REST ({phase}), {observer.Commits} guarded commits.");
    }

    private sealed record InstalledEdits(LocalMemo Memo, AccountMemoRevision MemoRevision, string Client,
        TodoOperation Todo, HabitLedger.Edit Habit);

    private static async Task VerifyInstalledWrites(string root, string uid, FirebaseEndpoints endpoints, InstalledEdits previous)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        var cancel = deadline.Token;
        var firebase = new FirebaseHabits(root, endpoints: endpoints);
        Check(await firebase.RestoreAsync() && firebase.Uid == uid, "The updated app must retain its account after keeping copies.");
        var reset = firebase.ResetGeneration(uid);
        Check(reset != null, "The installed app did not pin the reset generation.");
        var guard = firebase.MemoSessionGuard(uid);
        var memo = firebase.OpenMemoFirestore(uid, guard);
        var todo = firebase.OpenTodoFirestore(uid, guard);
        var day = previous.Habit.Day;
        var baseline = await firebase.LoadSnapshot([day]);
        var habit = baseline.Rows[day].Single(item => item.Id == previous.Habit.Id);
        async Task Blocked(Func<Task> action)
        {
            try { await action(); }
            catch (GeuttunResetException) { return; }
            throw new InvalidOperationException("An older edit left an installed Windows write boundary.");
        }
        await Blocked(() => memo.TryApplyAsync(previous.Memo, previous.MemoRevision.Base, cancel, previous.MemoRevision.ResetGeneration));
        await Blocked(() => todo.ReplayAsync(previous.Client, previous.Todo, cancel));
        await Blocked(() => firebase.SaveCheckAsync(uid, day, habit, previous.Habit.Value, baseline.Revision, previous.Habit.ResetGeneration));
        var memos = new AccountMemoStore(root, uid, () => firebase.ResetGeneration(uid));
        var note = LocalMemo.New("installed-new-memo");
        memos.Save(note, note with { Content = "Created after installed reset" }, creating: true);
        var queuedMemo = memos.TakeAttempt(note.Id, null, guard)!.Value;
        Check(queuedMemo.Revision.ResetGeneration == reset &&
            !(await memo.TryApplyAsync(queuedMemo.Note, queuedMemo.Revision.Base, cancel, queuedMemo.Revision.ResetGeneration)).Conflict,
            "A newly queued installed memo did not reach Firestore.");
        var todos = new TodoStore(root, uid, resetGeneration: () => firebase.ResetGeneration(uid));
        var target = previous.Todo.Change.Task! with { Id = "installed-new-task", Title = "Created after installed reset" };
        todos.Save(TodoChange.Create(target));
        var queue = todos.Read();
        var next = queue.Pending.Single();
        Check(next.ResetGeneration == reset && (await todo.ReplayAsync(queue.ClientId, next, cancel)).Result == "applied",
            "A newly queued installed to-do did not reach Firestore.");
        var ledger = new HabitLedger(root, uid, () => firebase.ResetGeneration(uid));
        ledger.Merge(baseline.Rows);
        var newHabit = baseline.Rows[day].Single(item => item.Id == "installed-new-habit");
        var queuedHabit = ledger.Set(day, newHabit, true).Pending.Single();
        Check(queuedHabit.ResetGeneration == reset, "The installed habit editor did not pin its reset.");
        await firebase.SaveCheckAsync(uid, day, newHabit, queuedHabit.Value, baseline.Revision, queuedHabit.ResetGeneration);
        Console.WriteLine("PASS installed REST paths reject the three captured legacy edits and commit new memo, to-do and habit edits.");
    }

    private sealed class RestObserver(string firestore, string auth)
        : DelegatingHandler(new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false })
    {
        private readonly HashSet<string> checkedTransactions = [];
        private bool pause;
        internal int Commits, GuardedCommits, Lookups;
        internal int StatusCalls;
        internal bool LockStatus;
        internal bool StatusUnavailable;
        internal string? ResetBeforeMemoCommit;
        internal bool FailRefreshTransiently;
        internal TaskCompletionSource Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Resume = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal void PauseRefresh() => pause = true;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            var url = request.RequestUri!;
            Check(url.GetLeftPart(UriPartial.Authority) == firestore || url.GetLeftPart(UriPartial.Authority) == auth,
                "The Windows REST test attempted to leave its emulator.");
            var path = url.AbsolutePath;
            if (path == "/accountDeletion")
            {
                StatusCalls++;
                if (StatusUnavailable) return new(HttpStatusCode.ServiceUnavailable);
                return new(HttpStatusCode.OK)
                {
                    Content = System.Net.Http.Json.JsonContent.Create(new { result = new
                    {
                        job = LockStatus ? new { scope = "geuttun", status = "running" } : null
                    } })
                };
            }
            if (path.EndsWith("/token") && FailRefreshTransiently)
            {
                FailRefreshTransiently = false;
                return new(HttpStatusCode.ServiceUnavailable)
                {
                    Content = System.Net.Http.Json.JsonContent.Create(new { error = new { message = "USER_NOT_FOUND" } })
                };
            }
            var holdResponse = path.EndsWith("/token") && pause;
            if (holdResponse) pause = false;
            if (path.EndsWith("accounts:lookup")) Lookups++;
            var body = request.Content?.Headers.ContentType?.MediaType == "application/json"
                ? JsonNode.Parse(await request.Content.ReadAsStringAsync(cancel)) : null;
            if (path.EndsWith(":batchGet") && body?["transaction"] is JsonValue read && body["documents"] is JsonArray docs &&
                docs.Any(doc => doc?.ToString().EndsWith("/accountState/geuttunReset", StringComparison.Ordinal) == true))
                checkedTransactions.Add(read.GetValue<string>());
            if (path.EndsWith(":commit"))
            {
                Commits++;
                if (body?["transaction"] is JsonValue tx && checkedTransactions.Remove(tx.GetValue<string>())) GuardedCommits++;
            }
            var response = await base.SendAsync(request, cancel);
            if (ResetBeforeMemoCommit is { } resetUrl && path.EndsWith("/stickyNotes/old-memo", StringComparison.Ordinal))
            {
                ResetBeforeMemoCommit = null;
                using var update = new HttpRequestMessage(HttpMethod.Patch, resetUrl)
                {
                    Content = System.Net.Http.Json.JsonContent.Create(new { fields = new
                    {
                        resetAt = new { timestampValue = DateTimeOffset.UtcNow.ToString("O") },
                        requestId = new { stringValue = "01010101010101010101010101010101" }
                    } })
                };
                update.Headers.Authorization = new("Bearer", "owner");
                using var committed = await base.SendAsync(update, cancel);
                committed.EnsureSuccessStatusCode();
            }
            if (holdResponse)
            {
                Entered.TrySetResult();
                await Resume.Task.WaitAsync(cancel);
            }
            return response;
        }
    }

    private static void CheckRedirectedCleanup(string directory)
    {
        void Junction(string link, string target)
        {
            var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe")) { UseShellExecute = false };
            foreach (var argument in new[] { "/d", "/c", "mklink", "/J", link, target }) start.ArgumentList.Add(argument);
            using var process = Process.Start(start)!;
            Check(process.WaitForExit(5_000) && process.ExitCode == 0, "Creating the isolated junction fixture failed.");
        }
        const string uid = "relocated-appdata";
        var actual = Directory.CreateDirectory(Path.Combine(directory, "disk", "Habits"));
        var redirected = Path.Combine(directory, "AppData");
        Junction(redirected, actual.Parent!.FullName);
        var root = Path.Combine(redirected, "Habits");
        var browser = Directory.CreateDirectory(Path.Combine(root, "WidgetBrowser", "EBWebView"));
        var account = PublicWidgetView.AccountProfileName(uid);
        var target = Path.Combine(browser.FullName, "WV2Profile_MemoWebView-" + account);
        var scope = new LocalCleanup(Guid.NewGuid(), uid, DateTimeOffset.UtcNow, Keep: false);
        var cleanup = new WindowsAccountCleanup(root);
        Directory.CreateDirectory(target);
        Check(cleanup.Run(scope, anotherKnownOwner: true).Failed.Length == 0 && !Directory.Exists(target),
            "A junction above the trusted data root must not prevent account profile cleanup.");
        var other = Directory.CreateDirectory(Path.Combine(directory, "unrelated"));
        File.WriteAllText(Path.Combine(other.FullName, "survives"), "fixture");
        Junction(target, other.FullName);
        Check(cleanup.Run(scope, anotherKnownOwner: true).Failed.Length == 1 &&
            File.Exists(Path.Combine(other.FullName, "survives")), "Never follow an account profile junction below the trusted root.");
        Directory.Delete(target);
        Directory.CreateDirectory(target);
        Check(cleanup.Run(scope, anotherKnownOwner: true).Failed.Length == 0 &&
            File.Exists(Path.Combine(other.FullName, "survives")), "Cleanup must resume after replacing the protected junction.");
        Directory.Delete(redirected);
        Console.WriteLine("PASS relocated AppData, protected nested junction, and cleanup retry.");
    }

    internal static void CheckCleanupDurability(string root)
    {
        const string a = "fixture-cleanup-a";
        const string b = "fixture-cleanup-b";
        var store = new AccountDeletionState(root);
        var cleanup = new WindowsAccountCleanup(root);
        var reset = DateTimeOffset.UtcNow;
        store.Track(a);
        store.Track(b);
        store.ObserveReset(a, reset);
        store.Decide(a, reset, keep: false);
        store.Decide(a, reset, keep: false);
        store.ObserveDeletion(a);
        store.Decide(a, null, keep: false);
        store.ObserveDeletion(b);
        store.Decide(b, null, keep: true);
        var first = store.Read(a).Cleanup.Single(job => !job.WholeAccount);
        var second = store.Read(a).Cleanup.Single(job => job.WholeAccount);
        var profile = PublicWidgetView.AccountProfileName(a);
        var habit = Path.Combine(root, "HabitRecords", profile + ".json");
        var mira = Path.Combine(root, "mirabox-" + profile + ".json");
        Directory.CreateDirectory(Path.GetDirectoryName(habit)!);
        File.WriteAllText(habit, "{}");
        File.WriteAllText(mira, "{}");
        string LauncherSnapshots(string uid) => GeuttunDeckSnapshots.FolderFor(QuickLauncherStore.PathFor(root,uid));
        Directory.CreateDirectory(LauncherSnapshots("backup-only"));
        Check(cleanup.HasCopies("backup-only"), "Launcher snapshots count as copies of that account.");
        string Snapshots(string uid) => GeuttunDeckSnapshots.FolderFor(GeuttunDeckStore.PathFor(root, uid, GeuttunDeckKind.XL));
        foreach (var uid in new[] { a, b })
        {
            Directory.CreateDirectory(LauncherSnapshots(uid));
            File.WriteAllText(Path.Combine(LauncherSnapshots(uid),"20261209T000000000Z.json"),"{}");
            Directory.CreateDirectory(Snapshots(uid));
            File.WriteAllText(Path.Combine(Snapshots(uid), "20261209T000000000Z.json"), "{}");
        }
        Check(cleanup.HasCopies(a), "XL layout snapshots count as local copies of the account.");
        using (File.Open(habit, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var failed = cleanup.Run(first, anotherKnownOwner: true).Failed;
            Check(failed.Length == 1 && failed[0].StartsWith("HabitRecords", StringComparison.Ordinal) &&
                File.Exists(habit) && store.Read(a).Cleanup.Contains(first),
                "A locked journal must be reported with its cleanup still pending.");
        }
        var resumed = new AccountDeletionState(root);
        Check(cleanup.Run(first, anotherKnownOwner: true).Failed.Length == 0 && resumed.Complete(first) &&
            !File.Exists(habit) && File.Exists(mira) && resumed.Read(a).Cleanup.SequenceEqual([second]) &&
            !Directory.Exists(Snapshots(a)) && Directory.Exists(Snapshots(b)) &&
            !Directory.Exists(LauncherSnapshots(a)) && Directory.Exists(LauncherSnapshots(b)) &&
            resumed.Read(b).Cleanup.Single().Keep,
            "Resuming one scope must preserve the wider consent, another owner's choice, and excluded files.");
        Check(cleanup.Run(second, anotherKnownOwner: true).Failed.Length == 0 && resumed.Complete(second) &&
            !File.Exists(mira) && resumed.Read(a).Kept == false && resumed.Read(b).Kept == null,
            "Only whole-account consent may clear the Stream Deck preference.");
        var kept = resumed.Read(b).Cleanup.Single();
        Check(resumed.Complete(kept) && resumed.Read(b).Kept == true &&
            resumed.Decide(b, null, keep: false, clearKept: true) && resumed.Read(b).Cleanup.Single() is { WholeAccount: true, Keep: false },
            "The owner can later agree to clear retained whole-account copies.");
        Console.WriteLine("PASS locked local file, duplicate consent, overlapping scopes and owner-specific resume.");
    }

    private static void RunConsentWindow(string root, Fixture fixture, FirebaseEndpoints endpoints, bool wholeAccount, bool keep, bool installed)
    {
        Check(installed || DesktopLayerChecks.OnFixtureDesktop(), "Account consent requires the isolated Windows desktop.");
        var uid = fixture.Uid;
        var profile = PublicWidgetView.AccountProfileName(uid);
        var other = PublicWidgetView.AccountProfileName(fixture.OtherUid);
        var store = new AccountDeletionState(root);
        var stateBefore = store.Read(uid);
        var past = stateBefore.Applied;
        var verifyRegistration = !installed && !keep && !wholeAccount;
        if (verifyRegistration) store.ResumeRegistration(uid);
        var layoutPath = Path.Combine(root, "widget-state.json");
        var identity = DesktopShortcut.CurrentApplicationId() ?? "unpackaged";
        var presetPath = Path.Combine(root, "WidgetPresets", identity + ".json");
        var browser = Path.Combine(root, "WidgetBrowser", "EBWebView");
        var oldBrowser = Path.Combine(root, "MemoWebView", "EBWebView");
        var market = Path.Combine(root, "market-native-v1", profile + ".json");
        var bucket = Path.Combine(root, "bucket-native-v1", profile + ".json");
        var mira = Path.Combine(root, "mirabox-n4-" + profile + ".json");
        var common = Path.Combine(browser, "Local State");
        const string oldDevice = "66c55972-d382-4d61-9841-0a7133e8b160";
        var oldRegistration = Guid.Parse(oldDevice);
        var touched = wholeAccount ? new[] { mira } : new[] { market, bucket, mira, common };
        foreach (var path in touched)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "{}");
        }
        if (!wholeAccount)
        {
            JsonObject Owners(string key, JsonNode value, string alternate) =>
                new() { [key] = value.DeepClone(), [alternate] = value.DeepClone() };
            var state = new JsonObject
            {
                ["Version"] = 1, ["Preferences"] = new JsonObject
                {
                    ["Habits"] = Owners(uid, new JsonArray("native-habit"), fixture.OtherUid),
                    ["PcDevices"] = Owners(uid, new JsonObject { ["Id"] = oldDevice }, fixture.OtherUid),
                },
                ["Layouts"] = new JsonObject { [identity] = new JsonObject
                {
                    ["OpenWidgets"] = Owners(uid, new JsonArray(), fixture.OtherUid),
                    ["OpenMemos"] = Owners(profile, new JsonObject(), other),
                    ["RemotePlacements"] = Owners(profile, new JsonObject(), other),
                    ["RemoteControls"] = Owners(profile, new JsonObject { ["DeviceId"] = "fixture-previous-device" }, other),
                } }
            };
            File.WriteAllText(layoutPath, state.ToJsonString());
            Directory.CreateDirectory(Path.GetDirectoryName(presetPath)!);
            File.WriteAllText(presetPath, new JsonObject { ["Profiles"] = Owners(profile, new JsonArray(), other) }.ToJsonString());
            foreach (var path in new[] { Path.Combine(browser, "WV2Profile_MemoWebView-" + profile),
                Path.Combine(oldBrowser, "WV2Profile_" + profile), Path.Combine(oldBrowser, "WV2Profile_Default"),
                Path.Combine(browser, "WV2Profile_MemoWebView-" + other), Path.Combine(browser, "WV2Profile_MemoWebView-guest") })
                Directory.CreateDirectory(path);
        }

        Exception? failure = null;
        var ui = new Thread(() =>
        {
            try
            {
                HabitApp.EnablePerMonitorDpi();
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                app.Resources.MergedDictionaries.Add(new() { Source = new("pack://application:,,,/ProPig.Habits;component/HabitTheme.xaml") });
                var controller = new HabitApp(root, firebaseEndpoints: endpoints, widgetCatalog: LegacyWidgetFixtures.Catalog);
                controller.Attach(app, startup: true);
                using var emulator = new HttpClient(new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false })
                    { Timeout = TimeSpan.FromSeconds(5) };
                async Task<bool> HasRegistration(Guid id)
                {
                    using var request = new HttpRequestMessage(HttpMethod.Get,
                        $"{endpoints.Firestore}/v1/{endpoints.Database}/documents/users/{uid}/devices/{id:N}");
                    request.Headers.Authorization = new("Bearer", "owner");
                    using var response = await emulator.SendAsync(request);
                    if (response.StatusCode == HttpStatusCode.NotFound) return false;
                    response.EnsureSuccessStatusCode();
                    return true;
                }
                var deadline = DateTimeOffset.UtcNow.AddSeconds(installed ? 80 : verifyRegistration ? 55 : 35);
                DateTimeOffset? registrationStarted = null;
                var checking = false;
                var pressed = false;
                var openedMemo = false;
                var openedTodo = false;
                var resetSent = false;
                var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
                timer.Tick += async (_, _) =>
                {
                    if (checking) return;
                    checking = true;
                    try
                    {
                        if (verifyRegistration && !resetSent && controller.SessionRestored && await HasRegistration(oldRegistration))
                        {
                            resetSent = true;
                            await SendReset(fixture, endpoints, oldRegistration);
                        }
                        if (installed && keep && controller.SessionRestored && !resetSent)
                        {
                            if (!openedMemo)
                            {
                                openedMemo = true;
                                controller.ActivatePanel("memo");
                            }
                            else if (!openedTodo && app.Windows.OfType<Window>().SelectMany(Descendants<NativeMemo>).Any(view => view.IsReady))
                            {
                                openedTodo = true;
                                controller.ActivatePanel("todo");
                            }
                            else if (openedTodo && app.Windows.OfType<Window>().SelectMany(Descendants<NativeTodo>).Any(view => view.IsReady))
                            {
                                resetSent = true;
                                await SendReset(fixture, endpoints);
                                Console.WriteLine("PASS actual memo and to-do windows loaded at different times before the installed reset.");
                            }
                        }
                        var dialog = app.Windows.OfType<Window>().FirstOrDefault(window => window.Title == "그뚠뎃 · 이 PC의 계정 데이터");
                        if (!pressed && dialog != null)
                        {
                            var choice = keep ? "남겨 두기" : "이 PC에서 지우기";
                            var button = Descendants<Button>(dialog).Single(item => Equals(item.Content, choice));
                            pressed = true;
                            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        }
                        var result = store.Read(uid);
                        var applied = result.Applied is { } now && (past == null || now > past);
                        if (pressed && (wholeAccount ? result.Kept == false : applied) && result.Cleanup.Count == 0)
                        {
                            if (verifyRegistration)
                            {
                                registrationStarted ??= DateTimeOffset.UtcNow;
                                var registration = new WidgetLayoutStore(root, identity).Preferences().PcDevices.GetValueOrDefault(uid);
                                if (registration == null || registration.Id == oldRegistration || !await HasRegistration(registration.Id))
                                {
                                    Check(DateTimeOffset.UtcNow - registrationStarted.Value < TimeSpan.FromSeconds(12),
                                        "The active PC did not register again before the next heartbeat.");
                                    return;
                                }
                                Check(!await HasRegistration(oldRegistration), "The retired device registration reappeared.");
                                Console.WriteLine("PASS the running app registers the PC in Firestore immediately after reset cleanup.");
                            }
                            timer.Stop();
                            app.Shutdown();
                        }
                        if (DateTimeOffset.UtcNow > deadline)
                            throw new InvalidOperationException("Account consent did not finish through the app window.");
                    }
                    catch (Exception error) { failure = error; timer.Stop(); app.Shutdown(); }
                    finally { checking = false; }
                };
                timer.Start();
                app.Run();
            }
            catch (Exception error) { failure = error; }
        });
        ui.SetApartmentState(ApartmentState.STA);
        ui.Start();
        ui.Join();
        if (failure != null) throw failure;
        if (keep)
        {
            var todo = new TodoStore(root, uid).Read();
            Check(store.Read(uid).RegistrationPaused && todo.Pending.Count == 0 && todo.RetainedCopies.Count > 0 &&
                File.Exists(market) && File.Exists(bucket) && File.Exists(mira) &&
                Directory.Exists(Path.Combine(browser, "WV2Profile_MemoWebView-" + profile)) &&
                Directory.Exists(Path.Combine(oldBrowser, "WV2Profile_" + profile)) &&
                File.Exists(Path.Combine(root, "session.bin")),
                "Keeping a copy must preserve it and keep the session while retiring the upload.");
            Console.WriteLine("PASS normal WPF keep choice, account session, existing profiles and retired journal.");
            return;
        }
        Check(File.Exists(common) && Directory.Exists(Path.Combine(browser, "WV2Profile_MemoWebView-" + other)) &&
            Directory.Exists(Path.Combine(browser, "WV2Profile_MemoWebView-guest")) &&
            Directory.Exists(Path.Combine(oldBrowser, "WV2Profile_Default")), "A different owner, guest or shared browser data was touched.");
        Check(!Directory.Exists(Path.Combine(browser, "WV2Profile_MemoWebView-" + profile)) &&
            !Directory.Exists(Path.Combine(oldBrowser, "WV2Profile_" + profile)) &&
            !File.Exists(market) && !File.Exists(bucket), "The selected account's browser profiles or legacy caches remain.");
        Check(File.Exists(mira) != wholeAccount, "The two cleanup scopes treat Stream Deck preferences differently.");
        Check(File.Exists(Path.Combine(root, "session.bin")) != wholeAccount, "The two scopes must handle the DPAPI session differently.");
        var layout = JsonNode.Parse(File.ReadAllText(layoutPath))!;
        Check(layout["Preferences"]?["Habits"]?[uid] == null && layout["Preferences"]?["Habits"]?[fixture.OtherUid] != null,
            "Only the UID's habit selections should be removed.");
        Check(layout["Preferences"]?["PcDevices"]?[uid]?["Id"]?.ToString() != oldDevice &&
            layout["Preferences"]?["PcDevices"]?[fixture.OtherUid]?["Id"]?.ToString() == oldDevice,
            "The old device identity must be cleared before normal re-registration, while the other owner keeps theirs.");
        foreach (var key in new[] { "OpenMemos", "RemotePlacements" })
            Check(layout["Layouts"]?[identity]?[key]?[profile] == null && layout["Layouts"]?[identity]?[key]?[other] != null,
                $"Only the hash's {key} record should be removed.");
        Check(layout["Layouts"]?[identity]?["RemoteControls"]?[profile]?["DeviceId"]?.ToString() != "fixture-previous-device" &&
            layout["Layouts"]?[identity]?["RemoteControls"]?[other]?["DeviceId"]?.ToString() == "fixture-previous-device",
            "The previous control state was not removed by profile hash.");
        var presets = JsonNode.Parse(File.ReadAllText(presetPath))!;
        Check(presets["Profiles"]?[profile] == null && presets["Profiles"]?[other] != null, "The other account's presets were affected.");
        Console.WriteLine($"PASS normal WPF consent ({(wholeAccount ? "whole account" : "Geuttun only")}), exact local paths and owners.");
    }

    private static async Task SendReset(Fixture fixture, FirebaseEndpoints endpoints, Guid? oldDevice = null)
    {
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        var database = endpoints.Database + "/documents";
        var marker = database + $"/users/{fixture.Uid}/accountState/geuttunReset";
        var lockPath = database + $"/accountDeletionLocks/{fixture.Uid}";
        var writes = new List<object>
        {
            new { delete = lockPath },
            new { update = new { name = marker, fields = new
            {
                resetAt = new { timestampValue = DateTimeOffset.UtcNow.ToString("O") },
                requestId = new { stringValue = Guid.NewGuid().ToString("N") }
            } } }
        };
        if (oldDevice is { } id) writes.Add(new { delete = database + $"/users/{fixture.Uid}/devices/{id:N}" });
        for (var attempt = 0; ; attempt++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"{endpoints.Firestore}/v1/{database}:commit");
            request.Headers.Authorization = new("Bearer", "owner");
            request.Content = System.Net.Http.Json.JsonContent.Create(new { writes });
            using var response = await client.SendAsync(request);
            if (attempt < 2 && response.StatusCode == HttpStatusCode.Conflict)
            {
                await Task.Delay(250);
                continue;
            }
            response.EnsureSuccessStatusCode();
            return;
        }
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T element) yield return element;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (var result in Descendants<T>(VisualTreeHelper.GetChild(root, i))) yield return result;
    }
}
