using System.IO;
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
            if (installedFixture != null && phase == "consent-keep")
            {
                var token = new Session(fixture.Uid, fixture.Refresh);
                File.WriteAllBytes(Path.Combine(root, "session.bin"),
                    ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(token), null, DataProtectionScope.CurrentUser));
                Check(new AccountMemoStore(root, fixture.Uid).PendingIds(null).Contains("old-memo") &&
                    new HabitLedger(root, fixture.Uid).Read().Pending.Count == 1 &&
                    new TodoStore(root, fixture.Uid).Read().Pending.Count == 1,
                    "The installed baseline's legacy journals were not readable after update.");
            }
            RunConsentWindow(root, fixture, endpoints, phase == "consent-account", phase == "consent-keep",
                installedFixture != null);
            return;
        }
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(58));
        var cancel = deadline.Token;
        using var observer = new RestObserver(origin, emulatorAuth);
        using var client = new HttpClient(observer) { Timeout = TimeSpan.FromSeconds(20) };
        var firebase = new FirebaseHabits(root, endpoints: endpoints, transport: client);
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
        async Task RejectReset(Func<Task> write)
        {
            try { await write(); }
            catch (GeuttunResetException) { return; }
            throw new InvalidOperationException("An older generation was sent after reset.");
        }
        switch (phase)
        {
            case "seed":
                Check(!(await memo.TryApplyAsync(LocalMemo.New("native-memo") with { Content = "Native memo" }, null, cancel)).Conflict,
                    "Native memo did not commit.");
                Check((await todo.ReplayAsync("native-check", new(1, TaskChange("native-task")), cancel)).Result == "applied",
                    "Native to-do did not commit.");
                await WriteHabit(null);
                var weather = new NativeWeatherForecast.Preference
                { Station = "47153", Client = Guid.NewGuid(), Revision = Guid.NewGuid(), Pending = true };
                Check(await firebase.SyncWeatherPreferenceAsync(uid, weather, () => true, () => true, cancel) == weather.Station,
                    "Native weather write did not commit.");
                await firebase.WriteDeviceAsync(new(uid, "0123456789abcdef0123456789abcdef",
                    new("Native test PC", "1.4.4.0", "Windows 11", DeviceRegistry.Capabilities), [], true), cancel);
                await firebase.RunWindowsControls(uid, guard, async rest =>
                {
                    var device = rest.User(uid) + "/devices/0123456789abcdef0123456789abcdef";
                    var before = await rest.Read(device) ?? throw new InvalidOperationException("The native device was not persisted.");
                    await rest.Commit([WindowsControlRest.Write(device, new() { ["appVersion"] = "1.4.5.0" }, before, ["lastSeenAt"], ["appVersion"])]);
                }, cancel);
                var sampledAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                await firebase.WritePcSnapshotAsync(uid, Guid.ParseExact("0123456789abcdef0123456789abcdef", "N"),
                    new(1, sampledAt, new(sampledAt, 17, null, null, null, null, null, [], null), null, null, null), cancel);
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
                try
                {
                    await memo.TryApplyAsync(LocalMemo.New("locked-memo") with { Content = "Blocked by server lock" }, null, cancel);
                    throw new InvalidOperationException("The deletion lock allowed a Windows REST write.");
                }
                catch (HttpRequestException error) when (error.StatusCode == HttpStatusCode.Forbidden) { }
                Check(store.Read(uid).DeletedAt == null && store.Read(uid).ResetAt == null && memos.PendingIds(null).Length == 1,
                    "Write permission denial must not be treated as confirmed deletion.");
                break;
            case "reset":
                observer.ResetBeforeMemoCommit = $"{origin}/v1/{endpoints.Database}/documents/users/{uid}/accountState/geuttunReset";
                await RejectReset(() => memo.TryApplyAsync(LocalMemo.New("old-memo") with { Content = "Local old memo" }, null, cancel));
                Check(observer.ResetBeforeMemoCommit == null, "The marker must land between the preflight read and the commit.");
                var reset = store.Read(uid).ResetAt ?? throw new InvalidOperationException("Reset detection must persist before consent.");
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
                var generation = firebase.ResetGeneration(uid);
                QueueMemo("new-memo", "New generation");
                todos.Save(TaskChange("new-task"));
                ledger.Set(today, habit, true);
                memos.RetireBefore(job.ResetAt!.Value, includeCopies: false);
                todos.RetireBefore(job.ResetAt.Value);
                ledger.RetireBefore(job.ResetAt.Value);
                Check(generation != null && memos.ReadJournal().AccountRevisions!["new-memo"].ResetGeneration == generation &&
                    todos.Read().Pending.Single().ResetGeneration == generation && ledger.Read().Pending.Single().ResetGeneration == generation,
                    "The same reset must preserve later edits and their pinned generation.");
                var attempt = memos.TakeAttempt("new-memo", null, guard)!.Value;
                await memo.TryApplyAsync(attempt.Note, attempt.Revision.Base, cancel, attempt.Revision.ResetGeneration);
                var todoState = todos.Read();
                await todo.ReplayAsync(todoState.ClientId, todoState.Pending.Single(), cancel);
                await WriteHabit(generation);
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
                break;
            default: throw new InvalidOperationException("Unknown fixture phase.");
        }
        Check(observer.Commits == observer.GuardedCommits, "A product write did not commit with a marker read in the same transaction.");
        Console.WriteLine($"PASS Windows product REST ({phase}), {observer.Commits} guarded commits.");
    }

    private sealed class RestObserver(string firestore, string auth)
        : DelegatingHandler(new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false })
    {
        private readonly HashSet<string> checkedTransactions = [];
        private bool pause;
        internal int Commits, GuardedCommits, Lookups;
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

    private static void CheckCleanupDurability(string root)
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
            resumed.Read(b).Cleanup.Single().Keep,
            "Resuming one scope must preserve the wider consent, another owner's choice, and excluded files.");
        Check(cleanup.Run(second, anotherKnownOwner: true).Failed.Length == 0 && resumed.Complete(second) &&
            !File.Exists(mira) && resumed.Read(a).Kept == false && resumed.Read(b).Kept == null,
            "Only whole-account consent may clear the Stream Deck preference.");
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
                var controller = new HabitApp(root, firebaseEndpoints: endpoints);
                controller.Attach(app, startup: true);
                var deadline = DateTimeOffset.UtcNow.AddSeconds(35);
                var pressed = false;
                var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
                timer.Tick += (_, _) =>
                {
                    try
                    {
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
                            timer.Stop();
                            app.Shutdown();
                        }
                        if (DateTimeOffset.UtcNow > deadline)
                            throw new InvalidOperationException("Account consent did not finish through the app window.");
                    }
                    catch (Exception error) { failure = error; timer.Stop(); app.Shutdown(); }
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

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T element) yield return element;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (var result in Descendants<T>(VisualTreeHelper.GetChild(root, i))) yield return result;
    }
}
