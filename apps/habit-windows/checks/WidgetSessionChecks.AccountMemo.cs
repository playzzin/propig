using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using ProPig.Habits;

internal static partial class WidgetSessionChecks
{
    private sealed record MemoFixture(string Uid, string? Origin, string? Project, string? Token);
    private sealed record BrowserProof(int Id, long Started);
    private const string AccountCommand = "--widget-account-memo-phase";
    private const string WebNote = "web-note_2026";
    private const string OpenWebNote = "watched-web-note";
    private const string LocalNote = "offline-native-note";
    private const string LegacyPending = "legacy-pending";
    private const string LegacyCached = "legacy-cached";

    internal static void CheckAccountMemoWindows()
    {
        var directory = Directory.CreateTempSubdirectory("propig-account-memo-check-");
        File.WriteAllText(Path.Combine(directory.FullName, "memo-fixture.json"), JsonSerializer.Serialize(new MemoFixture(FixtureUid, null, null, null)));
        void Run(string phase, bool usesWebView = false)
        {
            var args = $"{AccountCommand} {phase} \"{directory.FullName}\"";
            if (usesWebView && DesktopLayerChecks.CanUseInteractiveWebViewFixture) DesktopLayerChecks.RunOnInteractiveFixtureDesktop(args);
            else DesktopLayerChecks.RunOnFixtureDesktop(args);
        }
        try
        {
            CheckWatchWriteOrdering(directory.FullName);
            Run("profile-seed", usesWebView: true);
            var seeded = ReadBrowserProof(directory.FullName, seed: true);
            WidgetOfflinePageChecks.WaitForBrowserExit(seeded.Id, seeded.Started).GetAwaiter().GetResult();
            Run("profile-import", usesWebView: true);
            Run("profile-cold");
            Run("profile-session-guard");
            Run("profile-verify", usesWebView: true);
            var verified = ReadBrowserProof(directory.FullName, seed: false);
            Check(seeded != verified, "The post-upgrade source check must start a fresh browser.");
            WidgetOfflinePageChecks.WaitForBrowserExit(verified.Id, verified.Started).GetAwaiter().GetResult();
        }
        finally
        {
            for (var attempt = 0; ; attempt++)
            {
                try { directory.Delete(recursive: true); break; }
                catch (IOException) when (attempt < 50) { Thread.Sleep(100); }
                catch (IOException)
                {
                    Console.WriteLine("Temporary synthetic memo profile retained while browser files are held: " + directory.FullName);
                    break;
                }
            }
        }
    }

    private static string BrowserProofPath(string profile, bool seed) =>
        Path.Combine(profile, seed ? "seed-browser.json" : "verify-browser.json");

    private static BrowserProof ReadBrowserProof(string profile, bool seed) =>
        JsonSerializer.Deserialize<BrowserProof>(File.ReadAllText(BrowserProofPath(profile, seed)))!;

    private static void CheckWatchWriteOrdering(string directory)
    {
        var store = new AccountMemoStore(Path.Combine(directory, "ordering"), FixtureUid);
        static void Current() { }
        store.Initialize([], Current);
        var note = LocalMemo.New("watch-write-order") with { Content = "first" };
        var first = DateTimeOffset.UnixEpoch;
        var committed = first.AddSeconds(1);
        var newer = committed.AddSeconds(1);
        Dictionary<string, LocalMemo?> Snapshot(LocalMemo item) => new() { [note.Id] = item };
        store.CacheRemote(Snapshot(note), Current, first);
        var saved = store.Save(note, note with { Content = "native edit" }, creating: false);
        Check(store.TakeAttempt(note.Id, null, Current) != null, "The local write needs an attempt before acknowledging it.");
        var changed = note with { Content = "later web edit" };
        store.CacheRemote(Snapshot(changed), Current, newer);
        Check(store.Read()[note.Id].Content == saved.Content, "A pending local edit is protected from the watch.");
        store.FinishAttempt(note.Id, saved, new(saved, false, Version: committed), Current);
        store.CacheRemote(Snapshot(note), Current, first);
        Check(store.Read()[note.Id].Content == saved.Content, "A delayed older snapshot must not revert an acknowledged write.");
        store.CacheRemote(Snapshot(changed), Current, newer);
        store.CacheRemote(new Dictionary<string, LocalMemo?>(), Current, first);
        Check(store.Read()[note.Id].Content == changed.Content, "An older absence cannot delete the new snapshot.");
        store.CacheRemote(new Dictionary<string, LocalMemo?>(), Current, newer.AddSeconds(1));
        Check(store.Read().Count == 0, "A newer confirmed deletion removes a clean cached note.");
        var untouched = LocalMemo.New("untouched") with { Content = "outside this watch update" };
        store.CacheRemote(new Dictionary<string, LocalMemo?> { [note.Id] = note, [untouched.Id] = untouched }, Current, newer);
        var delta = new Dictionary<string, LocalMemo?> { [note.Id] = changed };
        string[] edited = [note.Id];
        Check(!store.HasRemovedCopies(delta, newer, edited), "A delta without a deletion must not check unrelated copies.");
        store.CacheRemote(delta, Current, newer, edited);
        Check(store.Read()[untouched.Id] == untouched && store.Read()[note.Id] == changed,
            "A watch update only changes the document covered by its delta.");
        delta.Clear();
        Check(!store.HasRemovedCopies(delta, first, edited) && store.HasRemovedCopies(delta, newer, edited),
            "Only a current deletion of a cached note needs the account removal guard.");
        store.CacheRemote(delta, Current, newer, edited);
        Check(store.Read().Values.Single() == untouched, "A watch deletion leaves other cached notes intact.");
        Console.WriteLine("PASS watch and write acknowledgments converge in server read-time order.");
    }

    internal static void RunAccountMemoOnIsolatedDesktop(string phase, string profile) =>
        DesktopLayerChecks.RunOnFixtureDesktop($"{AccountCommand} {phase} \"{profile}\"", timeout: 90_000);

    internal static void RunAccountMemoPhase(string phase, string profile)
    {
        var fullPath = Path.GetFullPath(profile);
        var data = new DirectoryInfo(fullPath);
        Check(data.Parent?.FullName == Path.TrimEndingDirectorySeparator(Path.GetTempPath()) &&
            data.Name.StartsWith("propig-account-memo-check-", StringComparison.Ordinal) &&
            !data.Attributes.HasFlag(FileAttributes.ReparsePoint), "Account memo tests require their own temporary profile.");
        var fixture = JsonSerializer.Deserialize<MemoFixture>(File.ReadAllText(Path.Combine(profile, "memo-fixture.json")))!;
        if (fixture.Origin != null)
        {
            Check(phase is "online" or "offline" or "reconnect" or "other-account" or "watch-web" or "watch-generation" &&
                DesktopLayerChecks.OnFixtureDesktop() &&
                Uri.TryCreate(fixture.Origin, UriKind.Absolute, out var uri) && uri is { Scheme: "http", Host: "127.0.0.1",
                    AbsolutePath: "/", Query: "", Fragment: "", UserInfo: "" } &&
                fixture.Project?.StartsWith("demo-", StringComparison.Ordinal) == true && fixture.Project.All(c => char.IsAsciiLetterOrDigit(c) || c == '-') &&
                !string.IsNullOrEmpty(fixture.Token), "Only a loopback test emulator and a demo project may receive requests.");
        }
        else Check(fixture.Uid == FixtureUid && phase.StartsWith("profile-", StringComparison.Ordinal), "Invalid offline phase.");
        using var blocked = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { ExclusiveAddressUse = true };
        blocked.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        var proxy = "http://" + blocked.LocalEndPoint;
        HttpClient.DefaultProxy = new WebProxy(proxy);
        Environment.SetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER", Path.Combine(profile, "WidgetBrowser"));
        Environment.SetEnvironmentVariable("WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS",
            $"--disable-background-networking --disable-quic --proxy-bypass-list=<-loopback> --proxy-server={proxy}");
        if (phase is not ("profile-seed" or "profile-verify"))
        {
            var session = JsonSerializer.SerializeToUtf8Bytes(new Session(fixture.Uid, "synthetic-unusable-refresh-token"));
            var path = Path.Combine(profile, "session.bin");
            File.WriteAllBytes(path, ProtectedData.Protect(session, null, DataProtectionScope.CurrentUser));
        }

        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                HabitApp.EnablePerMonitorDpi();
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                app.Resources.MergedDictionaries.Add(new ResourceDictionary
                {
                    Source = new("pack://application:,,,/ProPig.Habits;component/HabitTheme.xaml")
                });
                var store = new AccountMemoStore(profile, fixture.Uid);
                if (phase == "profile-session-guard")
                {
                    app.Startup += async (_, _) =>
                    {
                        try { await CheckMemoSessionGeneration(profile, fixture.Uid); }
                        catch (Exception failure) { error = failure; }
                        finally { app.Shutdown(); }
                    };
                    app.Run();
                    return;
                }
                if (phase == "watch-generation")
                {
                    app.Startup += async (_, _) =>
                    {
                        try { await CheckWatchSessionGeneration(profile, fixture); }
                        catch (Exception failure) { error = failure; }
                        finally { app.Shutdown(); }
                    };
                    app.Run();
                    return;
                }
                if (phase is "profile-seed" or "profile-verify")
                {
                    app.Startup += async (_, _) =>
                    {
                        try { await TestLegacyAccountProfile(profile, store, seed: phase == "profile-seed"); }
                        catch (Exception failure) { error = failure; }
                        finally { app.Shutdown(); }
                    };
                    app.Run();
                    return;
                }
                using var transport = new MemoTestTransport { Offline = phase is "offline" or "profile-import" or "profile-cold" };
                using var client = new HttpClient(transport) { Timeout = TimeSpan.FromSeconds(4) };
                var controller = new HabitApp(profile, openMemoFirestore: (uid, guard) => new(client,
                    fixture.Origin ?? "http://127.0.0.1:1", $"projects/{fixture.Project ?? "demo-offline"}/databases/pppp", uid,
                    _ => Task.FromResult(fixture.Token ?? "offline"), guard, transport.NewWatchHandler), widgetCatalog: LegacyWidgetFixtures.Catalog);
                controller.Attach(app, startup: true);
                app.Startup += async (_, _) =>
                {
                    try
                    {
                        await WaitFor(() => controller.SessionRestored, "The synthetic saved account did not open.");
                        await CheckNativeAccountPhase(app, controller, phase, profile, store, transport);
                    }
                    catch (Exception failure) { error = failure; }
                    finally { app.Shutdown(); }
                };
                app.Run();
            }
            catch (Exception failure) { error = failure; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error != null) ExceptionDispatchInfo.Capture(error).Throw();
    }

    private sealed class DeferredMemoReply(bool deferWrite) : HttpMessageHandler
    {
        internal TaskCompletionSource Reached { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal int Commits { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            if (request.RequestUri!.AbsolutePath.EndsWith(":commit", StringComparison.Ordinal)) Commits++;
            if (!deferWrite || Commits != 0)
            {
                Reached.TrySetResult();
                await Release.Task.WaitAsync(cancel);
            }
            if (Commits == 0) return new(HttpStatusCode.NotFound);
            return new(HttpStatusCode.OK) { Content = new StringContent("""{"commitTime":"2020-01-01T00:00:00Z"}""",
                Encoding.UTF8, "application/json") };
        }
    }

    private static async Task CheckMemoSessionGeneration(string profile, string uid)
    {
        var firebase = new FirebaseHabits(profile);
        async Task Restore()
        {
            try { await firebase.RestoreAsync(); }
            catch (HttpRequestException) { /* Deliberately blocked proxy; the saved owner still loads. */ }
            Check(firebase.Uid == uid, "The same fixture UID must be available offline.");
        }
        await Restore();
        foreach (var deferWrite in new[] { false, true })
        {
            using var transport = new DeferredMemoReply(deferWrite);
            using var http = new HttpClient(transport);
            var guard = firebase.MemoSessionGuard(uid);
            var remote = new MemoFirestore(http, "http://127.0.0.1:1", "projects/demo-guard/databases/pppp", uid,
                _ => Task.FromResult("guard-fixture"), guard);
            var result = remote.TryApplyAsync(LocalMemo.New("late-memo") with { Content = "late write" }, null, CancellationToken.None);
            await transport.Reached.Task.WaitAsync(TimeSpan.FromSeconds(4));
            await Restore();
            transport.Release.TrySetResult();
            try { await result; throw new InvalidOperationException("A stale response escaped into the new login."); }
            catch (OperationCanceledException) { }
            Check(transport.Commits == (deferWrite ? 1 : 0),
                "A late read must not start a write; an already delivered write must not acknowledge into the new generation.");
        }
        Console.WriteLine("PASS late Firestore read and commit response rejected after reloading the same synthetic UID.");
    }

    private static async Task CheckWatchSessionGeneration(string profile, MemoFixture fixture)
    {
        var firebase = new FirebaseHabits(profile);
        async Task Restore()
        {
            try { await firebase.RestoreAsync(); }
            catch (HttpRequestException) { /* The real authentication endpoint is blocked. */ }
            Check(firebase.Uid == fixture.Uid, "Only the same synthetic owner may be loaded.");
        }
        using var transport = new MemoTestTransport();
        using var client = new HttpClient(transport);
        MemoFirestore NewWatch() => new(client, fixture.Origin!, $"projects/{fixture.Project}/databases/pppp", fixture.Uid,
            _ => Task.FromResult(fixture.Token!), firebase.MemoSessionGuard(fixture.Uid), transport.NewWatchHandler);
        using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await Restore();
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var staleApplied = false;
        var old = NewWatch().ListenAsync(new(), (notes, _) =>
        {
            staleApplied |= notes?.ContainsKey("new-generation-doc") == true;
            ready.TrySetResult();
        }, cancel.Token);
        await ready.Task.WaitAsync(cancel.Token);
        await Restore();
        File.WriteAllText(Path.Combine(profile, "watch-generation-replaced"), "");
        try
        {
            await old;
            throw new InvalidOperationException("The retired account watch was allowed to consume another snapshot.");
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { }
        Check(!staleApplied, "The previous generation's late stream event must not be applied.");
        var renewed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var replacement = NewWatch().ListenAsync(new(), (notes, _) =>
        {
            if (notes?.ContainsKey("new-generation-doc") == true) renewed.TrySetResult();
        }, cancel.Token);
        await renewed.Task.WaitAsync(cancel.Token);
        cancel.Cancel();
        try { await replacement; }
        catch (Exception error) when (error is OperationCanceledException or Grpc.Core.RpcException && cancel.IsCancellationRequested) { }
        Console.WriteLine("PASS a retired Firestore stream discards a late same-UID snapshot and only the new generation applies it.");
    }

    private sealed class MemoTestTransport : DelegatingHandler
    {
        internal volatile bool Offline, WatchOffline;
        internal bool LoseNextCommit;
        internal Task LostReply = Task.CompletedTask;
        internal int LostCommits, SuccessfulCommits, CollectionQueries, WatchConnections, WatchedNoteReads;
        private readonly List<Socket> watchSockets = [];

        internal MemoTestTransport() : base(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false }) { }

        internal HttpMessageHandler NewWatchHandler() => new SocketsHttpHandler
        {
            UseProxy = false,
            AllowAutoRedirect = false,
            ConnectCallback = async (context, cancel) =>
            {
                if (Offline || WatchOffline) throw new HttpRequestException("Synthetic watch offline boundary.");
                var socket = new Socket(SocketType.Stream, ProtocolType.Tcp);
                try
                {
                    await socket.ConnectAsync(context.DnsEndPoint, cancel);
                    lock (watchSockets) watchSockets.Add(socket);
                    Interlocked.Increment(ref WatchConnections);
                    return new NetworkStream(socket, ownsSocket: true);
                }
                catch { socket.Dispose(); throw; }
            }
        };

        internal void DisconnectWatch()
        {
            WatchOffline = true;
            lock (watchSockets)
            {
                foreach (var socket in watchSockets) socket.Dispose();
                watchSockets.Clear();
            }
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            if (request.RequestUri!.AbsolutePath.EndsWith(":runQuery", StringComparison.Ordinal)) CollectionQueries++;
            if (request.Method == HttpMethod.Get && request.RequestUri.AbsolutePath.EndsWith("/" + OpenWebNote, StringComparison.Ordinal))
                WatchedNoteReads++;
            if (Offline) throw new HttpRequestException("Synthetic offline boundary.");
            var response = await base.SendAsync(request, cancel);
            if (!response.IsSuccessStatusCode || !request.RequestUri!.AbsolutePath.EndsWith(":commit", StringComparison.Ordinal)) return response;
            SuccessfulCommits++;
            if (!LoseNextCommit) return response;
            LoseNextCommit = false;
            LostCommits++;
            response.Dispose();
            await LostReply.WaitAsync(cancel);
            throw new HttpRequestException("Synthetic loss of the successful commit response.");
        }
    }

    private static async Task TestLegacyAccountProfile(string profile, AccountMemoStore store, bool seed)
    {
        var window = new ProPigWindow("Isolated legacy account memo profile", 320, 280) { ShowActivated = false };
        var web = new WebView2();
        window.Content = web;
        window.Show();
        var (folder, previousProfile) = DesktopWorkspace.StorageFor(DesktopSurface.Memo, store.Uid);
        using var browser = WidgetBrowserEnvironment.Acquire(profile, folder, previousProfile, out var name);
        var environment = await browser.Environment;
        var options = environment.CreateCoreWebView2ControllerOptions();
        options.ProfileName = name;
        await web.EnsureCoreWebView2Async(environment, options);
        var core = web.CoreWebView2;
        var expectedPath = Path.Combine(profile, "WidgetBrowser", "EBWebView", "WV2Profile_" + name);
        Check(!core.Profile.IsInPrivateModeEnabled &&
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(core.Profile.ProfilePath)).Equals(expectedPath, StringComparison.OrdinalIgnoreCase),
            "Synthetic source writes require the isolated account WebView2 profile.");
        using var browserProcess = Process.GetProcessById(checked((int)core.BrowserProcessId));
        File.WriteAllText(BrowserProofPath(profile, seed),
            JsonSerializer.Serialize(new BrowserProof(browserProcess.Id, browserProcess.StartTime.ToUniversalTime().Ticks)));
        var address = FirebaseHabits.WebOrigin + "/propig/desktop/memo?fixture-account-profile";
        core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All, CoreWebView2WebResourceRequestSourceKinds.All);
        core.WebResourceRequested += (_, args) => args.Response = args.Request.Uri == address
            ? environment.CreateWebResourceResponse(new MemoryStream("<!doctype html><title>account fixture</title>"u8.ToArray()),
                200, "OK", "Content-Type: text/html\r\nContent-Security-Policy: default-src 'none'")
            : environment.CreateWebResourceResponse(null, 403, "Denied", "");
        var loaded = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        // Ignore an unrelated initialization navigation. Keep the fixture origin and block all external requests.
        ulong? navigation = null;
        core.NavigationStarting += (_, args) => { if (args.Uri == address) navigation = args.NavigationId; };
        core.NavigationCompleted += (_, args) =>
        {
            if (navigation != args.NavigationId) return;
            if (args.IsSuccess && core.Source == address) loaded.TrySetResult(true);
            else loaded.TrySetException(new InvalidOperationException($"Legacy fixture navigation failed ({args.WebErrorStatus})."));
        };
        core.ProcessFailed += (_, args) => loaded.TrySetException(new InvalidOperationException($"Legacy fixture WebView2 {args.ProcessFailedKind}."));
        core.Navigate(address);
        // A fresh Windows runner can spend over 10 s starting its first renderer.
        try { await loaded.Task.WaitAsync(TimeSpan.FromSeconds(35)); }
        catch (TimeoutException ex)
        {
            throw new TimeoutException($"Isolated account fixture navigation timed out (seed={seed}, started={navigation.HasValue}).", ex);
        }
        string[] keys = [store.JournalPrefix + LegacyCached, store.JournalPrefix + LegacyPending, store.JournalPrefix + "review-old",
            store.DraftPrefix + LegacyPending, store.JournalPrefix + "invalid", store.DraftPrefix + "mismatched-draft-address", "geuttun-local-memo:v1:guest:other",
            "geuttun-local-memo:v1:account:someone-else:other"];
        if (seed)
        {
            await core.ExecuteScriptAsync($$"""
                ((keys) => {
                  const state = {content:'confirmed before offline edit',color:'sun',isArchived:false,isPinned:false};
                  const row = (id, content, extra = {}) => ({
                    note: {...state,id,content,x:120,y:130,w:290,h:250,zIndex:2,tags:['fixture'],createdAt:1,updatedAt:2},
                    base:state,revision:'rev-' + id,pending:false,conflict:false,...extra,
                  });
                  const values = [
                    JSON.stringify(row('legacy-cached',state.content)),
                    JSON.stringify(row('legacy-pending','offline edit',{pending:true})),
                    JSON.stringify(row('review-old','recovery copy',{base:null,recovery:true,conflict:true})),
                    JSON.stringify({id:'legacy-pending',content:'different earlier draft',previousContent:state.content,color:'sky'}),
                    '{invalid', JSON.stringify({id:'different-draft-id',content:'mismatched old draft'}),
                    JSON.stringify(row('other','guest only')), JSON.stringify(row('other','other owner only')),
                  ];
                  keys.forEach((key,i) => localStorage.setItem(key,values[i]));
                })({{JsonSerializer.Serialize(keys)}})
                """);
        }
        var raw = await core.ExecuteScriptAsync($"({JsonSerializer.Serialize(keys)}).map(key => localStorage.getItem(key))");
        Check(JsonSerializer.Deserialize<string?[]>(raw)!.All(value => !string.IsNullOrEmpty(value)), "Every synthetic source row must be present.");
        var evidence = Path.Combine(profile, "profile-source-checksum");
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw)));
        if (seed) File.WriteAllText(evidence, hash);
        else Check(File.ReadAllText(evidence) == hash, "Migration and editing must leave all original WebView2 rows unchanged.");
        web.Dispose();
        window.Close();
        Console.WriteLine(seed ? "PASS seeded a real WebView2 account profile." : "PASS fresh WebView2 profile check matches all seeded rows.");
    }

    private static async Task CheckNativeAccountPhase(Application app, HabitApp controller, string phase,
        string profile, AccountMemoStore store, MemoTestTransport transport)
    {
        ProPigWindow List() => app.Windows.OfType<ProPigWindow>().Single(w => w.SurfaceName == "메모장 전체 보기");
        ProPigWindow? Find(string id) => app.Windows.OfType<ProPigWindow>().SingleOrDefault(w =>
            w.Content is ContentControl { Content: NativeMemo memo } && memo.NoteId == id);
        async Task<ProPigWindow> Open(string id, bool creation = false)
        {
            controller.OpenMemoWindow(new(id, creation));
            await WaitFor(() => Find(id) is { } window && MemoView(window).IsReady, "Native account memo was not ready.");
            return Find(id)!;
        }
        async Task Close(ProPigWindow window)
        {
            window.RequestClose();
            await WaitFor(() => !window.IsVisible, "The native memo must save locally and close.");
        }
        Button Command(Window window, string label) => Visuals<Button>(MemoView(window)).Single(b => Equals(b.Content, label));
        bool HasBody(string id, string content) => store.Exists && store.Read().GetValueOrDefault(id)?.Content == content;
        bool Synced(string id) => store.ReadJournal().AccountRevisions!.GetValueOrDefault(id) is { Pending: false, Conflict: false, Base: not null };
        controller.ActivatePanel("memo");
        var list = List();
        OpenLocalRecords(list);
        await WaitFor(() => Visuals<NativeMemo>(list).Any(view => view.IsReady), "Native account memo list was not ready.");
        Check(!Visuals<WebView2>(list).Any(), "The resident account list must be WPF.");
        switch (phase)
        {
            case "profile-import":
                var journal = store.ReadJournal();
                Check(journal.Notes.Count == 4 && journal.Notes.Values.Count(n => n.NeedsReview) == 2 &&
                    journal.UnreadableLegacyUtf16.Count == 2 &&
                    journal.UnreadableLegacyUtf16.ContainsKey(store.DraftPrefix + "mismatched-draft-address") &&
                    journal.AccountRevisions![LegacyPending].Pending &&
                    journal.AccountRevisions[LegacyPending].Base?.Content == "confirmed before offline edit" &&
                    !journal.AccountRevisions[LegacyCached].Pending && !new GuestMemoStore(profile).Exists,
                    "Account import must preserve the basis, pending changes, separate old draft, and rejected row in its own journal.");
                var pending = await Open(LegacyPending);
                var input = MemoText(pending);
                using (File.Open(store.FilePath, FileMode.Open, FileAccess.Read, FileShare.None))
                {
                    input.Text = "확정한 기록";
                    pending.RequestClose();
                    await WaitFor(() => MemoView(pending).MemoState.Status == MemoSaveStatus.Attention, "Blocked close must keep the account editor.");
                    Check(input.Text == "확정한 기록", "Failed journal writes must retain the editor input.");
                }
                var composition = new TextComposition(InputManager.Current, input, "ㅎ");
                input.RaiseEvent(new TextCompositionEventArgs(Keyboard.PrimaryDevice, composition) { RoutedEvent = TextCompositionManager.PreviewTextInputStartEvent });
                input.Text = "확정한 기록 ㅎ";
                Check(!controller.SaveMemoViews() && store.ReadJournal().CompositionDrafts[LegacyPending].Content == input.Text &&
                    HasBody(LegacyPending, "확정한 기록"), "Closing during IME must checkpoint composed input separately from the confirmed text.");
                Console.WriteLine("PASS account migration, local write failure and confirmed versus provisional WPF IME checkpoint.");
                return;
            case "profile-cold":
                await WaitFor(() => Find(LegacyPending) is { } w && MemoView(w).IsReady, "The account editor must restore after restart.");
                var restored = Find(LegacyPending)!;
                Check(MemoText(restored).IsReadOnly && MemoText(restored).Text == "확정한 기록", "Only the confirmed body may be shown after restart.");
                ClickButton(Command(restored, "조합 중 입력 복구"));
                await Close(restored);
                Check(HasBody(LegacyPending, "확정한 기록 ㅎ") && !store.ReadJournal().CompositionDrafts.ContainsKey(LegacyPending),
                    "Explicit composition recovery must save and close the account note.");
                Console.WriteLine("PASS account cold start restores and resolves the local composition without a WebView2 editor.");
                return;
            case "online":
                await WaitFor(() => HasBody(WebNote, "Web created memo"), "A memo written by the web SDK must be cached.");
                Check(Visuals<Button>(MemoView(list)).Any(b => AutomationProperties.GetName(b) == "Web created memo 열기") &&
                    Visuals<Button>(MemoView(list)).Any(b => AutomationProperties.GetName(b) == "Web checklist 메모장 전체에서 열기"),
                    "The native list must show web memo and checklist entry points.");
                Check(store.Read()[WebNote] is { NeedsReview: false, RemoteFields: { } fields } &&
                    fields["NeedsReview"].GetString() == "a web extension field" && fields["UpdatedAt"].ValueKind == JsonValueKind.String,
                    "Additional web fields must not change journal metadata even when their names match.");
                var sync = (AccountMemoSync)typeof(HabitApp).GetField("accountMemoSync", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(controller)!;
                var reported = false;
                sync.StatusChanged += () => reported |= sync.Status.StartsWith("계정 동기화를 기다리고 있어요.", StringComparison.Ordinal);
                var shown = "Web created memo";
                // Refresh both after the failure is reported and while the failing write is still in flight.
                foreach (var inFlight in new[] { false, true })
                {
                    var online = await Open(WebNote);
                    Check(MemoText(online).Text == shown, "The native editor must display the same document.");
                    var commits = transport.SuccessfulCommits;
                    var lost = transport.LostCommits;
                    var failure = new TaskCompletionSource();
                    if (!inFlight) failure.SetResult();
                    transport.LostReply = failure.Task;
                    transport.LoseNextCommit = true;
                    MemoText(online).Text = $"Windows write with lost receipt {lost}";
                    await WaitFor(() => transport.LostCommits == lost + 1, "Firestore must apply the first patch before its reply is lost.");
                    if (!inFlight) await WaitFor(() => reported, "The lost reply must be reported.");
                    MemoText(online).Text = shown = inFlight ? "Windows edit after lost receipt" : "Windows edit after reported failure";
                    await Close(online);
                    ClickButton(Command(list, "새로고침"));
                    failure.TrySetResult();
                    // The automatic retry takes 30 seconds, so only the refresh can settle this within the wait.
                    await WaitFor(() => Synced(WebNote) && HasBody(WebNote, shown),
                        $"Retry must acknowledge and settle both pending versions (refresh during the failing write: {inFlight}).");
                    Check(transport.SuccessfulCommits == commits + 2, "A lost acknowledgment must not add an extra remote write.");
                }
                Console.WriteLine("PASS Auth emulator account, web to WPF display, and refresh after or during a lost successful reply with no extra write.");
                return;
            case "offline":
                var stale = await Open(WebNote);
                Check(MemoText(stale).Text == "Windows edit after lost receipt", "The previous process must have written the account cache.");
                MemoText(stale).Text = "Offline intermediate input";
                MemoText(stale).Text = "Offline changed existing memo";
                Check(HasBody(WebNote, "Windows edit after lost receipt"), "A burst of input must remain batched before autosave.");
                await WaitFor(() => HasBody(WebNote, "Offline changed existing memo") && store.PendingIds(null).Contains(WebNote),
                    "Idle autosave must persist the final offline edit and queue it before the view closes.");
                await Close(stale);
                var created = await Open(LocalNote, creation: true);
                MemoText(created).Text = "Offline created memo";
                await Close(created);
                Check(store.PendingIds(null).ToHashSet().SetEquals([WebNote, LocalNote]), "Both offline writes must remain queued at close.");
                Console.WriteLine("PASS fresh offline process edits and creates account memos with local caption close.");
                return;
            case "reconnect":
                await WaitFor(() => Synced(LocalNote) && store.Read()[WebNote].NeedsReview,
                    "Replay must send the new note and flag the overlapping web edit.");
                var conflict = await Open(WebNote);
                Check(MemoText(conflict).Text == "Offline changed existing memo", "The conflicting offline text must be recoverable.");
                var protectedWatch = transport.WatchConnections;
                File.WriteAllText(Path.Combine(profile, "conflict-protected"), "");
                await WaitFor(() => HasBody("conflict-watch-proof", "Received alongside protected change"),
                    "The current stream must receive the batch containing a newer version of the protected note.");
                Check(transport.WatchConnections == protectedWatch && HasBody(WebNote, "Offline changed existing memo") &&
                    store.ReadJournal().AccountRevisions![WebNote].ObservedConflict?.Content == "Web changed while Windows was offline",
                    "The live delta must keep the conflict and its original comparison while the edit is protected.");
                ClickButton(Command(conflict, "새 메모로 저장"));
                await WaitFor(() => store.Read().Values.Any(note => note.Id != WebNote &&
                    note.Content == "Offline changed existing memo" && Synced(note.Id)) &&
                    HasBody(WebNote, "Web changed again while the conflict was open"),
                    "Saving a recovery copy must refresh the original from the watch and send the local text as a separate note.");
                Check(transport.WatchConnections > protectedWatch, "Conflict recovery must resume the watch to reconcile the skipped change.");
                var copiedId = store.Read().Values.Single(note => note.Content == "Offline changed existing memo").Id;
                await Close(Find(copiedId)!);
                Console.WriteLine("PASS offline queue replay and recovery copy, including the newer watch update skipped while the original was protected.");
                return;
            case "other-account":
                await WaitFor(() => store.Read().ContainsKey("other-account-only"), "The second account's authorized memo must arrive.");
                Check(store.Read().Count == 1 && !store.Read().ContainsKey(WebNote), "A different account must not see the previous account's cache.");
                controller.ActivatePanel("main");
                await WaitFor(() => Visuals<Button>(app.MainWindow).Any(button => button.IsVisible && button.IsEnabled &&
                    Equals(button.Content, "로그아웃")), "The account controls must be available before sign-out.");
                var signingOut = await Open("other-account-only");
                MemoText(signingOut).Text = "Local edit at sign-out";
                ClickButton(Visuals<Button>(app.MainWindow).Single(button => button.IsVisible && Equals(button.Content, "로그아웃")));
                await WaitFor(() => !list.IsVisible, "Signing out must close the account list.");
                Check(HasBody("other-account-only", "Local edit at sign-out") && store.PendingIds(null).Contains("other-account-only"),
                    "Sign-out must save the last text to the retiring account before the delayed upload can start.");
                controller.ActivatePanel("memo");
                await WaitFor(() => MemoView(List()).IsReady, "The guest list must open on its own profile after sign-out.");
                Check(new GuestMemoStore(profile).Read().Count == 0, "Account notes must not enter the guest journal.");
                Console.WriteLine("PASS sign-out saves pending input to the retiring account and opens a separate guest journal.");
                return;
            case "watch-web":
                await WaitFor(() => HasBody(OpenWebNote, "Before web edit"), "The watched web memo must be cached.");
                var watched = await Open(OpenWebNote);
                Check(app.Windows.OfType<ProPigWindow>().Count(w => w.IsVisible &&
                    w.Content is ContentControl { Content: NativeMemo }) == 2, "Only the subscribed list and watched editor should be open.");
                var watchedInput = MemoText(watched);
                var independent = await Open(WebNote);
                watchedInput.Text = "Protected Windows edit";
                Check(await MemoView(watched).FlushMemoAsync() && store.PendingIds(null).Contains(OpenWebNote),
                    "The watched note must be durable and pending before the other device edits.");
                MemoText(independent).Text = "Independent Windows edit";
                Check(await MemoView(independent).FlushMemoAsync() && store.PendingIds(null).Contains(WebNote),
                    "The second editor must put its own memo in the durable queue.");
                File.WriteAllText(Path.Combine(profile, "watch-ready"), "");
                await WaitFor(() =>
                {
                    if (HasBody("watch-revert-proof", "Delivered with the protected edit") && Synced(WebNote)) return true;
                    watchedInput.Text = watchedInput.Text.EndsWith(' ') ? "Protected Windows edit" : "Protected Windows edit ";
                    return false;
                }, "An idle memo must upload even while the watch observes a remote change to another memo being typed.");
                Check(transport.SuccessfulCommits == 1 && transport.WatchedNoteReads == 0 &&
                      store.Read()[OpenWebNote].Content.StartsWith("Protected Windows edit", StringComparison.Ordinal) &&
                      store.ReadJournal().AccountRevisions![OpenWebNote] is
                          { Pending: true, Attempt: null }, "The protected edit must remain local and the Watch must skip that one remote change.");
                watchedInput.Text = "Before web edit";
                Check(await MemoView(watched).FlushMemoAsync() && !store.PendingIds(null).Contains(OpenWebNote),
                    "Reverting to the original text must clear pending without sending it.");
                await Close(independent);
                var active = watched.IsActive;
                var listActive = list.IsActive;
                await WaitFor(() => HasBody(OpenWebNote, "Changed from web") && watchedInput.Text == "Changed from web",
                    "The journal and editor must catch up the skipped Watch change after reverting, without a refresh.", seconds: 36);
                // The proof document can put the changed card outside the virtualized viewport.
                Visuals<TextBox>(MemoView(list)).Single().Text = "Changed from web";
                Check(Visuals<Button>(MemoView(list)).Any(b => AutomationProperties.GetName(b) == "Changed from web 열기"),
                    "The launcher must show the caught-up card when it is in the viewport.");
                Check(transport.SuccessfulCommits == 1 && transport.WatchedNoteReads == 0 && transport.WatchConnections == 1,
                    "Catching up a reverted memo must reuse the current Watch without a REST attempt.");
                Console.WriteLine("PASS an independent memo uploads during typing, and a reverted memo catches up its Watch without a write.");
                File.WriteAllText(Path.Combine(profile, "watch-updated"), "");
                await WaitFor(() => !store.Read().ContainsKey(OpenWebNote) && watchedInput.IsReadOnly &&
                    watchedInput.Text.Length == 0 && !Visuals<Button>(MemoView(list))
                        .Any(b => AutomationProperties.GetName(b) == "Changed from web 열기"),
                    "Both WPF views must reflect web deletion without a refresh or focus change.", seconds: 36);
                Check(watched.IsActive == active && list.IsActive == listActive,
                    "Neither operation may need focus changes to reconcile.");
                await Task.Delay(TimeSpan.FromSeconds(31));
                Check(transport.WatchConnections == 1 && transport.CollectionQueries == 0,
                    "The open windows must share one stream and issue no RunQuery requests during idle or remote edits.");
                transport.DisconnectWatch();
                File.WriteAllText(Path.Combine(profile, "watch-disconnected"), "");
                await Task.Delay(TimeSpan.FromSeconds(3));
                Check(!store.Read().ContainsKey("while-watch-offline"), "The disconnected watch must keep only previously observed data.");
                transport.WatchOffline = false;
                await WaitFor(() => HasBody("while-watch-offline", "Saved while watch was offline"), "The watch must reconnect automatically.");
                Check(transport.WatchConnections == 2 && transport.CollectionQueries == 0, "The account stream reconnects once with no collection queries.");

                var writing = await Open(WebNote);
                var commitsBeforeTyping = transport.SuccessfulCommits;
                foreach (var partial in new[] { "Writes", "Writes survive", "Writes survive the last" })
                {
                    MemoText(writing).Text = partial;
                    await Task.Delay(275);
                    Check(HasBody(WebNote, partial) && transport.SuccessfulCommits == commitsBeforeTyping,
                        "Ordinary keys separated by local autosaves must not commit one at a time.");
                }
                MemoText(writing).Text = "Writes survive the last view";
                await Close(writing);
                await Close(watched);
                await Close(list);
                var connectionsAtClose = transport.WatchConnections;
                File.WriteAllText(Path.Combine(profile, "watch-closed"), "");
                await WaitFor(() => Synced(WebNote) && HasBody(WebNote, "Writes survive the last view"),
                    "Closing the last window must leave the durable write queue active.");
                await Task.Delay(TimeSpan.FromSeconds(3));
                Check(!store.Read().ContainsKey("after-last-close"), "A remote change after the last window closed reached the retired listener.");
                Check(transport.WatchConnections == connectionsAtClose && transport.CollectionQueries == 0,
                    $"The closed account view started another reader ({connectionsAtClose} to {transport.WatchConnections}).");
                Check(transport.SuccessfulCommits == commitsBeforeTyping + 1, "The entire typing sequence must produce one successful commit.");
                Console.WriteLine("PASS one shared Watch, same-time web edit and deletion, reconnect and one commit for the typing burst after last close.");
                return;
            default: throw new ArgumentException("Unknown account fixture phase.");
        }
    }
}
