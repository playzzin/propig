using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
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
            Check(phase is "online" or "offline" or "reconnect" or "other-account" or "watch-web" && DesktopLayerChecks.OnFixtureDesktop() &&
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
                    _ => Task.FromResult(fixture.Token ?? "offline"), guard));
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

    private sealed class MemoTestTransport : DelegatingHandler
    {
        internal bool Offline, LoseNextCommit;
        internal int LostCommits, SuccessfulCommits, SuccessfulQueries;

        internal MemoTestTransport() : base(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false }) { }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            if (Offline) throw new HttpRequestException("Synthetic offline boundary.");
            var response = await base.SendAsync(request, cancel);
            if (response.IsSuccessStatusCode && request.RequestUri!.AbsolutePath.EndsWith(":runQuery", StringComparison.Ordinal))
                SuccessfulQueries++;
            if (!response.IsSuccessStatusCode || !request.RequestUri!.AbsolutePath.EndsWith(":commit", StringComparison.Ordinal)) return response;
            SuccessfulCommits++;
            if (!LoseNextCommit) return response;
            LoseNextCommit = false;
            LostCommits++;
            response.Dispose();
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
        core.NavigationCompleted += (_, args) => loaded.TrySetResult(args.IsSuccess && core.Source == address);
        core.Navigate(address);
        Check(await loaded.Task.WaitAsync(TimeSpan.FromSeconds(10)), "The isolated real account WebView2 profile did not navigate.");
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
        ProPigWindow List() => app.Windows.OfType<ProPigWindow>().Single(w => w.SurfaceName == "빠른 메모");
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
        await WaitFor(() => MemoView(list).IsReady, "Native account memo list was not ready.");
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
                var online = await Open(WebNote);
                Check(MemoText(online).Text == "Web created memo", "The native editor must display the same document.");
                transport.LoseNextCommit = true;
                MemoText(online).Text = "Windows write with lost receipt";
                await WaitFor(() => transport.LostCommits == 1, "Firestore must apply the first patch before its reply is lost.");
                MemoText(online).Text = "Windows edit after lost receipt";
                await Close(online);
                ClickButton(Command(list, "새로고침"));
                await WaitFor(() => Synced(WebNote) && HasBody(WebNote, "Windows edit after lost receipt"), "Retry must acknowledge and settle both pending versions.");
                Check(transport.SuccessfulCommits == 2, "A lost acknowledgment must not add an extra remote write.");
                Console.WriteLine("PASS Auth emulator account, web to WPF display, lost successful reply, and two Windows updates on the same document.");
                return;
            case "offline":
                var stale = await Open(WebNote);
                Check(MemoText(stale).Text == "Windows edit after lost receipt", "The previous process must have written the account cache.");
                MemoText(stale).Text = "Offline changed existing memo";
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
                ClickButton(Command(conflict, "새 메모로 저장"));
                await WaitFor(() => store.Read().Values.Any(note => note.Id != WebNote &&
                    note.Content == "Offline changed existing memo" && Synced(note.Id)), "An explicit recovery copy must reach Firestore.");
                Check(HasBody(WebNote, "Web changed while Windows was offline"), "The web edit must be retained at the original ID.");
                Console.WriteLine("PASS reopened account queues, independent offline creation and explicit conflict copy on reconnect.");
                return;
            case "other-account":
                await WaitFor(() => store.Read().ContainsKey("other-account-only"), "The second account's authorized memo must arrive.");
                Check(store.Read().Count == 1 && !store.Read().ContainsKey(WebNote), "A different account must not see the previous account's cache.");
                controller.ActivatePanel("main");
                await WaitFor(() => Visuals<Button>(app.MainWindow).Any(button => button.IsVisible && button.IsEnabled &&
                    Equals(button.Content, "로그아웃")), "The account controls must be available before sign-out.");
                ClickButton(Visuals<Button>(app.MainWindow).Single(button => button.IsVisible && Equals(button.Content, "로그아웃")));
                await WaitFor(() => !list.IsVisible, "Signing out must close the account list.");
                controller.ActivatePanel("memo");
                await WaitFor(() => MemoView(List()).IsReady, "The guest list must open on its own profile after sign-out.");
                Check(new GuestMemoStore(profile).Read().Count == 0, "Account notes must not enter the guest journal.");
                Console.WriteLine("PASS second Auth account and signed-out guest have isolated native memo journals.");
                return;
            case "watch-web":
                await WaitFor(() => HasBody(OpenWebNote, "Before web edit"), "The watched web memo must be cached.");
                var watched = await Open(OpenWebNote);
                var watchedInput = MemoText(watched);
                var active = watched.IsActive;
                var listActive = list.IsActive;
                File.WriteAllText(Path.Combine(profile, "watch-ready"), "");
                await WaitFor(() => watchedInput.Text == "Changed from web" &&
                    Visuals<Button>(MemoView(list)).Any(b => AutomationProperties.GetName(b) == "Changed from web 열기"),
                    "The WPF list and editor must show the web update without a refresh or focus change.", seconds: 36);
                File.WriteAllText(Path.Combine(profile, "watch-updated"), "");
                await WaitFor(() => !store.Read().ContainsKey(OpenWebNote) && watchedInput.IsReadOnly &&
                    watchedInput.Text.Length == 0 && !Visuals<Button>(MemoView(list))
                        .Any(b => AutomationProperties.GetName(b) == "Changed from web 열기"),
                    "Both WPF views must reflect web deletion without a refresh or focus change.", seconds: 36);
                Check(watched.IsActive == active && list.IsActive == listActive,
                    "Neither operation may need focus changes to reconcile.");
                Check(transport.SuccessfulQueries == 3, "The two open Windows must share the initial refresh and the two automatic polls.");
                Console.WriteLine("PASS web edit and delete reached both open WPF windows without manual refresh or focus changes.");
                return;
            default: throw new ArgumentException("Unknown account fixture phase.");
        }
    }
}
