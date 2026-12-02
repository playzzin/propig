using System.Buffers.Binary;
using System.Collections.Concurrent;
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
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Google.Cloud.Firestore.V1;
using Google.Protobuf;
using Timestamp = Google.Protobuf.WellKnownTypes.Timestamp;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using ProPig.Habits;

internal static partial class WidgetSessionChecks
{
    private const string BucketFixtureMarker = ".bucket-fixture";
    private const string BucketProject = "demo-propig-bucket";
    private const string BucketSampleTitle = "격리된 버킷 목표", BucketSampleCategory = "내 여행 분류";
    private sealed record BucketFixture(string Uid, string Origin, string Token);

    internal static void CheckNativeBucketWindows()
    {
        var date = new DateTimeOffset(2026, 3, 1, 2, 3, 4, TimeSpan.Zero);
        var row = new Document { Fields = { ["title"] = new() { StringValue = " 목표 " },
            ["createdAt"] = new() { StringValue = "2024-02-29T08:15:00Z" },
            ["extraWebField"] = new() { BooleanValue = true } } };
        Check(BucketFirestore.ReadItem("legacy-item", row, date) is { Id: "legacy-item", Title: "목표", Status: "planned", Priority: "medium" } legacy &&
            legacy.Created.Day == 29, "Legacy strings and missing optional fields must match the web contract.");
        row.Fields["title"] = new Value { StringValue = "   " };
        Check(BucketFirestore.ReadItem("legacy-item", row, date) is { Title: "" }, "An existing empty title still has a valid row and ID.");
        row.Fields["status"] = new Value { StringValue = "unknown" };
        Check(BucketFirestore.ReadItem("legacy-item", row, date) == null, "A bad row cannot turn into a native item.");
        row.Fields["label"] = new() { StringValue = "내 분류" };
        row.Fields["color"] = new() { StringValue = "invalid" };
        row.Fields["createdAt"] = new() { TimestampValue = Timestamp.FromDateTimeOffset(date) };
        Check(BucketFirestore.ReadCategory("category", row, date) is { Color: "#22c55e" } category && category.Created == date,
            "Malformed colors and server timestamps are interpreted consistently with the web client.");
        Console.WriteLine("PASS bucket web schema, legacy dates, optional fields, status and category defaults.");

        var profile = Directory.CreateTempSubdirectory("propig-bucket-check-");
        File.WriteAllText(Path.Combine(profile.FullName, BucketFixtureMarker), profile.Name);
        try
        {
            foreach (var phase in new[] { "open", "restore", "guest", "corrupt", "auth" }) RunBucketOnDesktop(phase, profile.FullName);
        }
        finally { profile.Delete(recursive: true); }
    }

    internal static void RunBucketOnDesktop(string phase, string profile)
    {
        var args = $"--widget-bucket-phase {phase} \"{profile}\"";
        if (phase == "open" && DesktopLayerChecks.CanUseInteractiveWebViewFixture)
            DesktopLayerChecks.RunOnInteractiveFixtureDesktop(args);
        else DesktopLayerChecks.RunOnFixtureDesktop(args, timeout: 125_000);
    }

    internal static void RunBucketPhase(string phase, string profile)
    {
        var path = new DirectoryInfo(Path.GetFullPath(profile));
        Check((DesktopLayerChecks.OnFixtureDesktop() || phase == "open" && DesktopLayerChecks.CanUseInteractiveWebViewFixture) &&
            path.Parent?.FullName == Path.TrimEndingDirectorySeparator(Path.GetTempPath()) &&
            path.Name.StartsWith("propig-bucket-check-", StringComparison.Ordinal) && !path.Attributes.HasFlag(FileAttributes.ReparsePoint) &&
            File.ReadAllText(Path.Combine(path.FullName, BucketFixtureMarker)) == path.Name,
            "Bucket checks require their own temporary profile on an unswitched desktop.");
        var emulator = phase is "cloud" or "offline" or "other" or "denied";
        var fixture = emulator ? JsonSerializer.Deserialize<BucketFixture>(File.ReadAllText(Path.Combine(profile, "bucket-fixture.json"))) : null;
        Check(emulator ? fixture is { Token.Length: > 0 } && TodoFirestore.ValidId(fixture.Uid) &&
            Uri.TryCreate(fixture.Origin, UriKind.Absolute, out var uri) && uri is
                { Host: "127.0.0.1", Scheme: "http", AbsolutePath: "/", Query: "", UserInfo: "", Fragment: "" }
            : phase is "open" or "restore" or "guest" or "corrupt" or "auth", "Only an isolated fixture or dedicated loopback emulator is allowed.");
        var uid = fixture?.Uid ?? FixtureUid;
        var layout = new WidgetLayoutStore(profile, null);
        var entry = WidgetEntry.ForSurface(DesktopSurface.Bucket);
        if (phase == "open")
        {
            var now = DateTimeOffset.UtcNow;
            var extra = Enumerable.Range(1, 34).Select(index => new BucketItem($"goal-{index}", index == 30 ? "" : $"목표 {index}",
                "", "my-category", "planned", "medium", "", now, null));
            new BucketCache(profile, uid).Write(new(now,
                [new("local-web-item", BucketSampleTitle, "메모와 목표일", "my-category", "done", "high", "2027-03-08", now, now), .. extra],
                [new("my-category", BucketSampleCategory, "#059669", now)]), () => { });
            new BucketCache(profile, "other-uid").Write(new(now,
                [new("other-item", "다른 계정 기록", "", "", "planned", "medium", "", now, null)], []), () => { });
            layout.ReadOrUpdate(state =>
            {
                state.GuestWidgets.Add("bucket");
                var placement = state.Placement("bucket");
                placement.Width = 240;
                placement.Height = 230;
                placement.ScalePercent = 125;
            });
        }
        if (phase == "corrupt")
        {
            var cache = Path.Combine(profile, "bucket-native-v1", PublicWidgetView.AccountProfileName(uid) + ".json");
            File.WriteAllText(cache, "{\"Owner\":\"other-uid\",\"Snapshot\":null}");
        }
        if (phase is "open" or "cloud" or "other" or "corrupt" or "denied")
            File.WriteAllBytes(Path.Combine(profile, "session.bin"), ProtectedData.Protect(
                JsonSerializer.SerializeToUtf8Bytes(new Session(uid, "synthetic-bucket-refresh")), null, DataProtectionScope.CurrentUser));
        using var offline = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { ExclusiveAddressUse = true };
        offline.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        var proxy = "http://" + offline.LocalEndPoint;
        HttpClient.DefaultProxy = new WebProxy(proxy);
        Environment.SetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER", Path.Combine(profile, "WidgetBrowser"));
        Environment.SetEnvironmentVariable("WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS",
            $"--disable-background-networking --disable-quic --proxy-bypass-list=<-loopback> --proxy-server={proxy}");

        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                HabitApp.EnablePerMonitorDpi();
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                app.Resources.MergedDictionaries.Add(new() { Source = new("pack://application:,,,/ProPig.Habits;component/HabitTheme.xaml") });
                if (phase == "open") ServeBucketEditor(uid);
                using var transport = new MemoTestTransport { Offline = phase is not ("cloud" or "other" or "denied") };
                TaskCompletionSource<string>? heldToken = null;
                var requestedOldToken = false;
                var opens = 0;
                var controller = new HabitApp(profile, (_, _) => Task.FromResult("fixture-bucket-editor"), openBucketFirestore: (account, guard) =>
                {
                    Check(account == uid && phase != "guest", "The fixture can only connect for the current account.");
                    opens++;
                    return new(fixture?.Origin ?? "http://" + offline.LocalEndPoint, $"projects/{BucketProject}/databases/pppp", account,
                        (_, _) =>
                        {
                            if (heldToken == null) return Task.FromResult(fixture?.Token ?? "synthetic-offline");
                            requestedOldToken = true;
                            return heldToken.Task; // Deliberately ignore cancellation to test the real generation guard.
                        }, guard, transport.NewWatchHandler);
                });
                if (phase != "auth") controller.Attach(app, startup: true);
                app.Startup += (_, _) => app.Dispatcher.InvokeAsync(async () =>
                {
                    try
                    {
                        if (phase == "auth") { await CheckBucketAuth(profile, uid); return; }
                        await WaitFor(() => controller.SessionRestored, "The isolated bucket session did not restore.");
                        ProPigWindow? Window() => app.Windows.OfType<ProPigWindow>().SingleOrDefault(window => window.SurfaceName == "버킷리스트");
                        if (phase == "guest")
                        {
                            controller.ActivatePanel("bucket");
                            Check(Window() == null && opens == 0 && !entry.CanOpen(null), "A guest layout must never start a bucket session.");
                            Console.WriteLine("PASS guest catalog and a stale guest layout cannot open account bucket data.");
                            return;
                        }
                        if (phase == "open")
                        {
                            controller.ActivatePanel("main");
                            Visuals<TextBox>(app.MainWindow).Single(input => input.IsVisible).Text = "버킷리스트";
                            app.MainWindow.UpdateLayout();
                            ClickButton(NamedButton(app.MainWindow, "버킷리스트 열기"));
                        }
                        else if (phase is "cloud" or "other") controller.ActivatePanel("bucket");
                        await WaitFor(() => Window() is { IsVisible: true } window && BucketView(window).IsReady,
                            "The bucket window did not open through the catalog or account restoration.");
                        var opened = Window()!;
                        var view = BucketView(opened);
                        Check(!Visuals<WebView2>(opened).Any(), "The resident bucket window must use WPF.");
                        if (phase is "open" or "restore") await CheckOfflineBucket(app, controller, opened, view, profile, uid, phase);
                        if (phase == "corrupt")
                        {
                            Check(BucketText(view, "이 PC에 저장된 목록을 읽지 못했어요") && !BucketText(view, BucketSampleTitle),
                                "A cache with a different owner must open the disconnected notice without displaying its data.");
                            Console.WriteLine("PASS mismatched bucket cache owner produces a recoverable offline notice.");
                        }
                        if (phase == "denied")
                        {
                            await WaitFor(() => BucketText(view, "계정 연결을 다시 확인해 주세요"), "The server's permission refusal must reach the window.");
                            Check(!BucketText(view, "웹 재연결 목표") && new BucketCache(profile, uid).Read() == null,
                                "An authenticated denial must remove visible and cached records for the denied account.");
                            Console.WriteLine("PASS actual demo permission denial hides the old view and atomically clears its cached records.");
                        }
                        if (phase == "offline")
                        {
                            Check(!opened.IsActive && BucketText(view, "웹 재연결 목표") && !BucketText(view, "처음 웹 목표") &&
                                BucketText(view, "저장된 목록"), "The next offline process must restore the last authenticated snapshot.");
                            Console.WriteLine("PASS a new offline Windows process restores only the last authenticated demo snapshot.");
                        }
                        if (phase == "other")
                        {
                            await WaitFor(() => BucketText(view, "두 번째 계정 목표"), "The second account did not receive its row.");
                            Check(!BucketText(view, "웹 재연결 목표") && new BucketCache(profile, uid).Read()?.Items.Length == 1,
                                "A different account must neither read nor replace the first account snapshot.");
                            Console.WriteLine("PASS a second demo account has its own native window and cache.");
                        }
                        if (phase != "cloud") return;
                        await WaitFor(() => BucketText(view, "처음 웹 목표") && BucketText(view, "진행 · 웹 분류") &&
                            BucketText(view, "제목 없는 버킷리스트"), "Web SDK data including an untitled row did not reach the WPF window.");
                        File.WriteAllText(Path.Combine(profile, "bucket-ready"), "ready");
                        await WaitFor(() => BucketText(view, "수정된 웹 목표") && BucketText(view, "달성 · 바뀐 웹 분류"),
                            "The active watch missed the web item and category update.");
                        Check(transport.WatchConnections == 1, "Both collections must share one connection.");
                        transport.DisconnectWatch();
                        await WaitFor(() => BucketText(view, "저장된 목록"), "A disconnect must keep the confirmed snapshot.");
                        File.WriteAllText(Path.Combine(profile, "bucket-disconnected"), "ready");
                        await WaitFor(() => File.Exists(Path.Combine(profile, "bucket-continue")), "The web fixture did not write its offline changes.");
                        transport.WatchOffline = false;
                        await WaitFor(() => BucketText(view, "웹 재연결 목표") && !BucketText(view, "수정된 웹 목표"),
                            "The resumed stream must include deletion and new rows.");
                        var confirmed = new BucketCache(profile, uid).Read()!;
                        Check(confirmed.Items.Select(item => item.Id).SequenceEqual(["after-reconnect"]), "Web document IDs must remain stable.");
                        opened.Close();
                        heldToken = new(TaskCreationOptions.RunContinuationsAsynchronously);
                        controller.ActivatePanel("bucket");
                        var retired = BucketView(Window()!);
                        await WaitFor(() => requestedOldToken, "The retired account must have a pending request.");
                        var connections = transport.WatchConnections;
                        var firebase = (FirebaseHabits)typeof(HabitApp).GetField("firebase", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(controller)!;
                        try { await firebase.RestoreAsync(); } catch (HttpRequestException) { }
                        heldToken.TrySetResult(fixture!.Token);
                        await WaitFor(() => BucketText(retired, "계정이 변경됐어요"), "A late old-generation token must be ignored.");
                        Check(firebase.Uid == uid && transport.WatchConnections == connections && !BucketText(retired, "웹 재연결 목표") &&
                            new BucketCache(profile, uid).Read()?.ReadAt == confirmed.ReadAt, "The retired response cannot show or rewrite the cache after same-UID restore.");
                        Console.WriteLine("PASS actual demo Firestore target sharing, live web changes, resumable deletion, and the same-UID generation fence.");
                    }
                    catch (Exception issue) { failure = issue; }
                    finally { app.Shutdown(); }
                }, DispatcherPriority.ApplicationIdle);
                app.Run();
            }
            catch (Exception issue) { failure = issue; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private static NativeBucket BucketView(Window parent) => (NativeBucket)((ContentControl)parent.Content).Content;
    private static bool BucketText(DependencyObject parent, string text) =>
        Visuals<TextBlock>(parent).Any(label => label.IsVisible && label.Text.Contains(text, StringComparison.Ordinal));

    private static async Task CheckOfflineBucket(Application app, HabitApp controller, ProPigWindow window, NativeBucket view,
        string profile, string uid, string phase)
    {
        window.UpdateLayout();
        Check(BucketText(view, BucketSampleTitle) && BucketText(view, BucketSampleCategory) && BucketText(view, "저장된 목록") &&
            !BucketText(view, "다른 계정 기록") && Math.Abs(window.ActualWidth - 240) < 2 && Math.Abs(window.ActualHeight - 230) < 2 &&
            ((FrameworkElement)view.Content).LayoutTransform is ScaleTransform { ScaleX: 1.25 },
            "The offline account cache must restore inside the narrow scaled WPF layout.");
        var bounds = Path.Combine(profile, "bucket-window-bounds");
        if (phase == "restore")
        {
            Check(!window.IsActive && File.ReadAllText(bounds) == window.WidgetBounds.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "Bucket coordinates must restore in a new process without stealing focus.");
            var signOut = typeof(HabitApp).GetMethod("SignOut", BindingFlags.Instance | BindingFlags.NonPublic)!;
            await (Task)signOut.Invoke(controller, null)!;
            Check(!app.Windows.OfType<ProPigWindow>().Contains(window) && !File.Exists(Path.Combine(profile, "session.bin")) &&
                new BucketCache(profile, uid).Read() != null,
                "Signing out closes the private view and preserves its scoped offline copy.");
            Console.WriteLine("PASS offline bucket coordinates, no focus on restore, and actual logout.");
            return;
        }
        File.WriteAllText(bounds, window.WidgetBounds.ToString(System.Globalization.CultureInfo.InvariantCulture));
        var edit = Visuals<Button>(view).Single(button => Equals(button.Content, "전체 편집 및 분류 관리"));
        SetCalendarFocus(new WindowInteropHelper(window).Handle);
        Keyboard.Focus(edit);
        foreach (var theme in Enum.GetValues<WidgetTheme>())
        {
            controller.ThemeResources.Apply(theme, theme == WidgetTheme.Paper ? "plum" : "sky", WidgetThemeChecks.FixtureFont);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Check(edit.IsKeyboardFocused && edit.ActualWidth < view.ActualWidth && edit.FontFamily.Source.StartsWith(WidgetThemeChecks.FixtureFont) &&
                BucketText(view, "달성률 3%") && BucketText(view, "목표일 2027-03-08"), "The real narrow view must remain readable and retain focus across four themes.");
        }
        var forward = NamedButton(view, "다음 목록");
        var back = NamedButton(view, "이전 목록");
        async Task ChangePage(Button source, Button destination, string firstItem)
        {
            Keyboard.Focus(source);
            view.ScrollToEnd();
            await WaitFor(() => view.VerticalOffset > 10, "The narrow account list must be scrollable.");
            Check(source.IsKeyboardFocused, "The keyboard test must start on the page navigation button.");
            ClickButton(source);
            await WaitFor(() => view.VerticalOffset < 1, "The new page must start at the top.");
            Check(destination.IsKeyboardFocused && BucketText(view, firstItem) && !source.IsEnabled,
                "The enabled navigation button must be focused and the page's first record must be available.");
        }
        await ChangePage(forward, back, "제목 없는 버킷리스트");
        await ChangePage(back, forward, BucketSampleTitle);
        Console.WriteLine("PASS at 240 x 230 and 125%: page starts, keyboard focus in both directions and an untitled saved record.");
        view.ApplyPresentation(new() { ScalePercent = 125, HiddenParts = ["progress", "dates"] });
        Check(!BucketText(view, "달성률 3%") && !BucketText(view, "목표일 2027-03-08") && BucketText(view, BucketSampleTitle),
            "The existing bucket display options must hide only their content.");
        ClickButton(edit);
        var editor = window.OwnedWindows.OfType<ProPigWindow>().Single();
        var workspace = (DesktopWorkspace)editor.Content;
        Check(workspace.AccountUid == uid, "The menu editor must be opened under the same account.");
        var web = Visuals<WebView2>(editor).Single();
        await WaitForAsync(async () => web.CoreWebView2 != null && await web.ExecuteScriptAsync("window.bucketEditorReady === true") == "true",
            "The isolated WebView2 did not reach the authenticated bucket editor route.");
        Check(web.CoreWebView2.Profile.IsInPrivateModeEnabled && web.CoreWebView2.Source == FirebaseHabits.WebOrigin +
            DesktopWorkspace.EntryPath(DesktopSurface.Bucket), "The original account menu route must use its private WebView2 profile.");
        editor.Close();
        Console.WriteLine("PASS bucket catalog, narrow native view, Korean font, four themes, display options, keyboard focus and authenticated web editor route.");
    }

    private static async Task CheckBucketAuth(string profile, string uid)
    {
        var refresh = new TodoRefreshFixture(uid);
        var directory = Directory.CreateDirectory(Path.Combine(profile, "bucket-auth")).FullName;
        var firebase = new FirebaseHabits(directory, refresh.RespondAsync);
        var cache = new BucketCache(directory, uid);
        var initial = new BucketSnapshot(DateTimeOffset.UtcNow.AddSeconds(-10),
            [new("saved-auth", "보존되는 버킷 목표", "", "", "planned", "medium", "", DateTimeOffset.UtcNow, null)], []);
        void WriteSession(string token) => File.WriteAllBytes(Path.Combine(directory, "session.bin"), ProtectedData.Protect(
            JsonSerializer.SerializeToUtf8Bytes(new Session(uid, token)), null, DataProtectionScope.CurrentUser));
        WriteSession("first-bucket-fixture");
        Check(await firebase.RestoreAsync(), "The synthetic bucket token must load into the shared Firebase session.");
        const string database = "projects/demo-propig-bucket/databases/pppp";
        var transport = new BucketListenFixture($"{database}/documents/users/{uid}");
        (ProPigWindow Window, NativeBucket View) Open(Task? sessionReady = null)
        {
            var check = firebase.MemoSessionGuard(uid);
            var cloud = new BucketFirestore("http://127.0.0.1:1", database, uid,
                (rejected, cancel) => firebase.WidgetTokenAsync(rejected, check, cancel), check, transport.Listen);
            var view = new NativeBucket(cache, cloud, check, () => { }, () => Task.CompletedTask, sessionReady);
            var window = new ProPigWindow("Synthetic bucket authorization", 280, 290) { Content = view, ShowActivated = false };
            window.Closed += (_, _) => view.Dispose();
            window.Show();
            return (window, view);
        }
        cache.Write(initial, () => { });
        transport.Errors.Enqueue(16);
        transport.Errors.Enqueue(16);
        var readiness = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var retry = Open(readiness.Task);
        await WaitFor(() => retry.View.IsReady && BucketText(retry.View, "보존되는 버킷 목표"), "Cached data must render while the initial session check is pending.");
        Check(transport.Rejections == 0 && transport.Accepted == 0 && refresh.Calls == 1,
            "An early restored window may not look up a token before app session restoration is ready.");
        readiness.SetResult();
        await WaitFor(() => transport.Rejections == 2 && BucketText(retry.View, "저장된 목록"), "Both Listen expiry responses must reach the backoff path.");
        Check(refresh.Calls == 2 && cache.Read()?.Items.Single().Id == "saved-auth" && BucketText(retry.View, "보존되는 버킷 목표"),
            "The second expiry after forced refresh must preserve both the visible and saved list.");
        transport.Errors.Enqueue(16);
        refresh.FailNext = HttpStatusCode.ServiceUnavailable;
        await WaitFor(() => refresh.Failures == 1, "A transient shared-token refresh error must occur during retry.");
        Check(cache.Read()?.Items.Single().Id == "saved-auth" && BucketText(retry.View, "보존되는 버킷 목표") && transport.Accepted == 0,
            "Transient token failure must neither hide the saved list nor create an accepted parallel Listen.");
        await WaitFor(() => transport.Accepted == 1 && BucketText(retry.View, "합성 Listen 목표") && BucketText(retry.View, "계정에 연결됐어요"),
            "Bounded backoff must reconnect and show the confirmed bucket data.");
        retry.Window.Close();

        var beforeDenial = refresh.Calls;
        transport.Errors.Enqueue(7);
        transport.Errors.Enqueue(7);
        var denied = Open();
        await WaitFor(() => BucketText(denied.View, "계정 연결을 다시 확인해 주세요"), "A permission refusal after refresh must stop the window's watch.");
        Check(refresh.Calls == beforeDenial + 1 && cache.Read() == null && !BucketText(denied.View, "합성 Listen 목표"),
            "A confirmed denial after one forced refresh must clear private rows.");
        denied.Window.Close();

        cache.Write(initial, () => { });
        transport.Errors.Enqueue(16);
        refresh.FailNext = HttpStatusCode.BadRequest;
        refresh.Reason = "USER_DISABLED";
        var disabled = Open();
        await WaitFor(() => BucketText(disabled.View, "계정 연결을 다시 확인해 주세요"), "The token endpoint must identify a disabled account.");
        Check(cache.Read() == null && !BucketText(disabled.View, "보존되는 버킷 목표"), "A signed-in user's confirmed disablement must hide cached data.");
        disabled.Window.Close();

        cache.Write(initial, () => { });
        transport.Errors.Enqueue(16);
        var pause = new TodoRefreshPause();
        refresh.Pause = pause;
        var retired = Open();
        await pause.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var beforeReplacement = transport.Accepted;
        firebase.SignOut();
        WriteSession("new-bucket-fixture");
        var loaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var replacement = firebase.RestoreAsync(() => loaded.SetResult());
        await loaded.Task.WaitAsync(TimeSpan.FromSeconds(10));
        pause.Release.SetResult();
        Check(await replacement, "The next same-UID Firebase session must finish loading.");
        await WaitFor(() => BucketText(retired.View, "계정이 변경됐어요"), "The retired view must reject the late token generation.");
        Check(transport.Accepted == beforeReplacement && cache.Read()?.Items.Single().Id == "saved-auth" &&
            !BucketText(retired.View, "보존되는 버킷 목표"), "A late refresh may neither reconnect the old view nor replace its disk cache.");
        retired.Window.Close();
        Console.WriteLine("PASS early cached display, deferred Listen, double expiry, transient refresh, confirmed denial and retired same-UID refresh.");
    }

    private sealed class BucketListenFixture(string parent)
    {
        internal readonly ConcurrentQueue<int> Errors = new();
        private int rejections, accepted;
        internal int Rejections => Volatile.Read(ref rejections);
        internal int Accepted => Volatile.Read(ref accepted);
        internal HttpMessageHandler Listen() => new Handler(this, parent);

        private sealed class Handler(BucketListenFixture fixture, string parent) : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
            {
                Check(request.RequestUri is { Host: "127.0.0.1" } && request.Headers.GetValues("authorization").Single().StartsWith("Bearer fixture-token-"),
                    "The isolated Listen accepts only its synthetic endpoint and tokens.");
                var response = new HttpResponseMessage(HttpStatusCode.OK) { Version = HttpVersion.Version20 };
                if (fixture.Errors.TryDequeue(out var error))
                {
                    Interlocked.Increment(ref fixture.rejections);
                    response.Content = new ByteArrayContent([]);
                    response.Headers.TryAddWithoutValidation("grpc-status", error.ToString(System.Globalization.CultureInfo.InvariantCulture));
                }
                else
                {
                    Interlocked.Increment(ref fixture.accepted);
                    _ = DrainRequest(request.Content!, cancel);
                    var now = Timestamp.FromDateTimeOffset(DateTimeOffset.UtcNow);
                    var row = new Document { Name = parent + "/bucketListItems/auth-confirmed", Fields =
                        { ["title"] = new() { StringValue = "합성 Listen 목표" }, ["createdAt"] = new() { TimestampValue = now } } };
                    var frames = new ListenResponse[]
                    {
                        new() { DocumentChange = new() { Document = row, TargetIds = { 1 } } },
                        new() { TargetChange = new() { TargetChangeType = TargetChange.Types.TargetChangeType.Current, TargetIds = { 1, 2 } } },
                        new() { TargetChange = new() { ReadTime = now } }
                    };
                    using var payload = new MemoryStream();
                    var length = new byte[4];
                    foreach (var frame in frames)
                    {
                        var bytes = frame.ToByteArray();
                        payload.WriteByte(0);
                        BinaryPrimitives.WriteInt32BigEndian(length, bytes.Length);
                        payload.Write(length);
                        payload.Write(bytes);
                    }
                    response.Content = new StreamContent(new ActiveStream(payload.ToArray()));
                }
                response.Content.Headers.ContentType = new("application/grpc");
                return Task.FromResult(response);
            }

            private static async Task DrainRequest(HttpContent content, CancellationToken cancel)
            {
                try { await content.CopyToAsync(Stream.Null, cancel); }
                catch (Exception error) when (cancel.IsCancellationRequested && error is OperationCanceledException or IOException or HttpRequestException) { }
            }
        }

        private sealed class ActiveStream(byte[] frames) : Stream
        {
            private readonly MemoryStream payload = new(frames);
            public override bool CanRead => true;
            public override bool CanSeek => false;
            public override bool CanWrite => false;
            public override long Length => throw new NotSupportedException();
            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
            public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
            public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancel) =>
                ReadAsync(buffer.AsMemory(offset, count), cancel).AsTask();
            public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancel = default)
            {
                var read = payload.Read(buffer.Span);
                if (read == 0 && !buffer.IsEmpty) await Task.Delay(Timeout.InfiniteTimeSpan, cancel);
                return read;
            }
            public override void Flush() => throw new NotSupportedException();
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
            protected override void Dispose(bool disposing) { if (disposing) payload.Dispose(); base.Dispose(disposing); }
        }
    }

    private static void ServeBucketEditor(string uid)
    {
        var route = FirebaseHabits.WebOrigin + DesktopWorkspace.EntryPath(DesktopSurface.Bucket);
        EventManager.RegisterClassHandler(typeof(WebView2), FrameworkElement.LoadedEvent, new RoutedEventHandler((sender, _) =>
        {
            var view = (WebView2)sender;
            if (Window.GetWindow(view) is not ProPigWindow { SurfaceName: "버킷리스트 전체 편집" }) return;
            view.CoreWebView2InitializationCompleted += (_, ready) =>
            {
                if (!ready.IsSuccess) return;
                var core = view.CoreWebView2;
                core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.Document);
                core.WebResourceRequested += (_, request) =>
                {
                    if (request.Request.Uri != route) return;
                    var html = $$"""
                        <!doctype html><meta charset=utf-8><script>
                        const requestId = crypto.randomUUID();
                        chrome.webview.addEventListener('message', ({data}) => {
                            if(data.type !== 'workspace-session' || data.requestId !== requestId || data.uid !== {{JsonSerializer.Serialize(uid)}}) return;
                            window.bucketEditorReady = true;
                            chrome.webview.postMessage({type:'workspace-connected', version:1, requestId});
                        });
                        chrome.webview.postMessage({type:'workspace-ready', version:1, requestId});
                        </script>
                        """;
                    request.Response = core.Environment.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes(html)), 200, "OK", "Content-Type: text/html; charset=utf-8");
                };
            };
        }));
    }
}
