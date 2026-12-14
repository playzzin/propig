using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Web.WebView2.Wpf;
using ProPig.Habits;

internal static partial class WidgetSessionChecks
{
    private const string TodoPhase = "--widget-todo-phase";
    private const string TodoTitle = "한국어 오프라인 할 일";
    private const string TodoCategory = "지역 분류";
    private const string TodoMarker = ".todo-fixture";
    private const string TodoProject = "demo-propig-todo";
    private const string LegacyTodoId = "fixture-legacy-todo";
    private const string LegacyCategoryId = "fixture-legacy-category";
    private const string LegacyConflictId = "fixture-previous-conflict";
    private const string WebTodoId = "fixture-web-task";
    private sealed record TodoFixture(string Uid, string? Origin = null, string? Project = null, string? Token = null);

    internal static void CheckNativeTodoWindows()
    {
        var profile = Directory.CreateTempSubdirectory("propig-todo-check-");
        File.WriteAllText(Path.Combine(profile.FullName, TodoMarker), profile.Name);
        try
        {
            RunNativeTodoOnDesktop("guest-write", profile.FullName);
            RunNativeTodoOnDesktop("guest-resume", profile.FullName);
            CheckTodoJournalOrdering(profile.FullName);
        }
        finally { profile.Delete(recursive: true); }
    }

    internal static void RunNativeTodoOnDesktop(string phase, string profile)
    {
        DesktopLayerChecks.RunOnFixtureDesktop($"{TodoPhase} {phase} \"{profile}\"", timeout: 115_000);
        if (phase is "seed" or "verify" or "seed-damaged" or "verify-damaged")
        {
            var browser = JsonSerializer.Deserialize<BrowserProof>(File.ReadAllText(Path.Combine(profile, $"todo-{phase}-browser.json")))!;
            WidgetOfflinePageChecks.WaitForBrowserExit(browser.Id, browser.Started).GetAwaiter().GetResult();
        }
    }

    internal static void RunNativeTodoPhase(string phase, string profile)
    {
        var path = new DirectoryInfo(Path.GetFullPath(profile));
        Check(path.Parent?.FullName == Path.TrimEndingDirectorySeparator(Path.GetTempPath()) &&
            path.Name.StartsWith("propig-todo-check-", StringComparison.Ordinal) &&
            !path.Attributes.HasFlag(FileAttributes.ReparsePoint) && File.ReadAllText(Path.Combine(profile, TodoMarker)) == path.Name,
            "Todo checks require a dedicated temporary fixture.");
        var guest = phase is "guest-write" or "guest-resume";
        var fixture = guest ? null : JsonSerializer.Deserialize<TodoFixture>(File.ReadAllText(Path.Combine(profile, "todo-fixture.json")));
        Check(guest || fixture is { Token.Length: > 0, Project: TodoProject, Origin: not null } &&
            Uri.TryCreate(fixture.Origin, UriKind.Absolute, out var uri) && uri is { Host: "127.0.0.1", Scheme: "http", AbsolutePath: "/", Query: "", UserInfo: "", Fragment: "" } &&
            phase is "seed" or "verify" or "offline" or "reconnect" or "other" or "refresh" or "watch" or "generation" or "auth" or
                "seed-damaged" or "verify-damaged" or "damaged" or "damaged-reopen" or "damaged-resume" or "damaged-final",
            "Only a dedicated loopback Auth/Firestore emulator fixture is supported.");
        Check(DesktopLayerChecks.OnFixtureDesktop(), "Todo fixture must use an isolated desktop.");
        using var blocked = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { ExclusiveAddressUse = true };
        blocked.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        var proxy = "http://" + blocked.LocalEndPoint;
        HttpClient.DefaultProxy = new WebProxy(proxy);
        Environment.SetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER", Path.Combine(profile, "WidgetBrowser"));
        Environment.SetEnvironmentVariable("WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS",
            $"--disable-background-networking --disable-quic --proxy-bypass-list=<-loopback> --proxy-server={proxy}");
        bool sessionWindow = phase is not ("seed" or "verify" or "generation" or "seed-damaged" or "verify-damaged" or "auth");
        if (fixture != null && sessionWindow)
            File.WriteAllBytes(Path.Combine(profile, "session.bin"), ProtectedData.Protect(
                JsonSerializer.SerializeToUtf8Bytes(new Session(fixture.Uid, "synthetic-unusable-refresh-token")), null, DataProtectionScope.CurrentUser));

        Exception? problem = null;
        var ui = new Thread(() =>
        {
            try
            {
                HabitApp.EnablePerMonitorDpi();
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                app.Resources.MergedDictionaries.Add(new() { Source = new("pack://application:,,,/ProPig.Habits;component/HabitTheme.xaml") });
                using var transport = new MemoTestTransport { Offline = phase is "offline" or "damaged" or "damaged-reopen", LoseNextCommit = phase is "reconnect" or "damaged-resume" };
                using var writes = new TodoWriteGate(transport);
                using var client = new HttpClient(writes) { Timeout = TimeSpan.FromSeconds(6) };
                TodoFirestore Open(string uid, Action guard) => fixture == null ? throw new InvalidOperationException("Unexpected account.") :
                    new(client, fixture.Origin!, $"projects/{fixture.Project}/databases/pppp", uid, (_, _) => Task.FromResult(fixture.Token!), guard, transport.NewWatchHandler);
                var controller = new HabitApp(profile, openTodoFirestore: Open, widgetCatalog: LegacyWidgetFixtures.Catalog);
                if (sessionWindow) controller.Attach(app, startup: true);
                app.Startup += (_, _) => app.Dispatcher.InvokeAsync(async () =>
                {
                    try
                    {
                        if (phase is "seed" or "verify" or "seed-damaged" or "verify-damaged")
                            await CheckLegacyTodoProfile(profile, fixture!.Uid, phase);
                        else if (phase == "generation") await CheckTodoGeneration(profile, fixture!, Open);
                        else if (phase == "auth") await CheckTodoAuthentication(profile, fixture!);
                        else
                        {
                            await WaitFor(() => controller.SessionRestored, "Todo fixture session did not restore.");
                            if (guest) await CheckGuestTodo(app, controller, profile, phase == "guest-write");
                            else if (phase == "refresh") await CheckTodoRefresh(app, controller, profile, fixture!.Uid, writes);
                            else await CheckTodoEmulator(app, controller, profile, fixture!.Uid, phase, transport);
                        }
                    }
                    catch (Exception error) { problem = error; }
                    finally { app.Shutdown(); }
                });
                app.Run();
            }
            catch (Exception error) { problem = error; }
        });
        ui.SetApartmentState(ApartmentState.STA);
        ui.Start();
        ui.Join();
        if (problem != null) ExceptionDispatchInfo.Capture(problem).Throw();
    }

    private static async Task<ProPigWindow> OpenTodo(Application app, HabitApp controller)
    {
        controller.ActivatePanel("todo");
        var window = app.Windows.OfType<ProPigWindow>().Single(item => item.SurfaceName == "할 일 일정표 전체 보기");
        OpenLocalRecords(window);
        await WaitFor(() => TodoView(window).IsReady, "The production WPF Todo entry point did not open.");
        window.UpdateLayout();
        Check(!Visuals<WebView2>(window).Any(), "The ready Todo window still hosts WebView2.");
        return window;
    }

    private static NativeTodo TodoView(ProPigWindow window) => Visuals<NativeTodo>(window).Single();
    private static TextBox TodoField(ProPigWindow window, string name) => Visuals<TextBox>(TodoView(window))
        .Single(input => AutomationProperties.GetName(input) == name);
    private static CheckBox? TodoRow(ProPigWindow window, string title)
    {
        window.UpdateLayout();
        return Visuals<CheckBox>(TodoView(window)).FirstOrDefault(item => AutomationProperties.GetName(item) == title);
    }
    private static void TodoPress(ProPigWindow window, string label, int? index = null)
    {
        window.UpdateLayout();
        var matching = Visuals<Button>(TodoView(window)).Where(item => Equals(item.Content, label));
        (index is { } position ? matching.ElementAt(position) : matching.Single()).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    private static async Task CheckGuestTodo(Application app, HabitApp controller, string profile, bool write)
    {
        var store = new TodoStore(profile, null);
        if (write)
        {
            store.Initialize(null);
            store.Save(TodoChange.Create(FixtureTodo("guest-repeat", "반복 완료", daily: true)));
        }
        var window = await OpenTodo(app, controller);
        var dates = Visuals<DatePicker>(TodoView(window)).Single();
        if (!write)
        {
            Check(store.Read().Tasks.Single(item => item.Title == TodoTitle) is { Time: "08:15", IsAnytime: true } task &&
                task.CategoryId == store.Read().Categories.Single(cat => cat.Label == TodoCategory).Id &&
                store.Read().Tasks.Single(item => item.Id == "guest-repeat").CompletedDates.SequenceEqual(["2026-04-10"]),
                "Guest task fields and a single repeated date must survive a new Windows process.");
            Check(TodoRow(window, TodoTitle) != null && !File.Exists(Path.Combine(profile, "session.bin")), "Guest restore must have no account session.");
            Console.WriteLine("PASS native guest Todo cold process and persisted category, time and single occurrence.");
            return;
        }
        TodoField(window, "분류 이름").Text = TodoCategory;
        TodoPress(window, "분류 추가");
        var input = TodoField(window, "할 일 제목");
        RaiseMemoComposition(input, TextCompositionManager.PreviewTextInputStartEvent, "ㅎ");
        input.Text = "ㅎ";
        TodoPress(window, "추가");
        Check(store.Read().Tasks.Count == 1, "Synthetic unconfirmed Korean text must not submit as a task.");
        RaiseMemoComposition(input, TextCompositionManager.PreviewTextInputUpdateEvent);
        await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        input.Text = TodoTitle;
        TodoField(window, "시간 (HH:mm)").Text = "08:15";
        Visuals<CheckBox>(TodoView(window)).Single(item => Equals(item.Content, "날짜 미정")).IsChecked = true;

        var blocked = Directory.CreateDirectory(Path.Combine(profile, "NativeTodo", "guest.json.tmp"));
        TodoPress(window, "추가");
        window.RequestClose();
        Check(window.IsVisible && input.Text == TodoTitle && store.Read().Tasks.Count == 1 && !controller.SaveMemoViews(),
            "A failed atomic write must keep the task, input, and close/transition retry available.");
        blocked.Delete();
        TodoPress(window, "저장 다시 시도");
        Check(store.Read().Tasks.Count(item => item.Title == TodoTitle) == 1, "Retry after disk failure must create exactly one task.");
        dates.SelectedDate = new(2026, 4, 10);
        var repeat = TodoRow(window, "반복 완료")!;
        repeat.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
        dates.SelectedDate = new(2026, 4, 11);
        Check(TodoRow(window, "반복 완료")?.IsChecked == false, "A different occurrence must stay open.");
        var query = TodoField(window, "할 일 검색");
        query.Text = TodoCategory;
        Check(TodoRow(window, TodoTitle) != null && TodoRow(window, "반복 완료") == null, "Search includes category but hides unrelated tasks.");
        query.Clear();
        foreach (var theme in Enum.GetValues<WidgetTheme>())
        {
            controller.ThemeResources.Apply(theme, theme == WidgetTheme.Paper ? "plum" : "sky", WidgetThemeChecks.FixtureFont);
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Check(input.FontFamily.Source.StartsWith(WidgetThemeChecks.FixtureFont + ",", StringComparison.OrdinalIgnoreCase) &&
                ReferenceEquals(input.Foreground, input.FindResource("HabitText")) && TodoRow(window, TodoTitle) != null,
                "Todo must follow the shared theme and Korean font without losing its filtered schedule.");
        }
        var appearance = new DesktopWidgetPlacement { ScalePercent = 120, HiddenParts = ["todo-anytime", "todo-details"],
            Window = new(ClickThrough: true) };
        window.ApplyPresentation(appearance);
        TodoView(window).ApplyPresentation(appearance);
        Check(window.PassesPointerInput && TodoRow(window, TodoTitle) == null, "Native Todo must honor standard hit testing and visible parts.");
        controller.ToggleWidgetVisibility();
        Check(!window.IsVisible, "Group hide should include native Todo.");
        controller.EditWidgetsFromTray();
        Check(window.IsVisible && window.IsEditingLayout && !window.PassesPointerInput, "Layout editing must temporarily restore Todo pointer input.");
        app.MainWindow.Close();
        Check(!window.IsEditingLayout, "Finishing layout mode must return Todo's host to resident mode.");
        window.RequestClose();
        Check(!window.IsVisible, "A saved native Todo must close normally.");
        Console.WriteLine("PASS native guest Todo offline, synthetic Korean composition/cancel, search, date completion, failed-write retry, visibility and layout.");
    }

    private static QuickTodo FixtureTodo(string id, string title, string category = "", bool daily = false) =>
        new(id, title, "", category, "2026-04-01", "", new(daily ? "daily" : "once", [], [], []), [], "2026-04-01T12:00:00Z", "2026-04-01T12:00:00Z");

    private static void CheckTodoJournalOrdering(string profile)
    {
        var store = new TodoStore(profile, "ordering-fixture");
        store.Initialize(null);
        var task = FixtureTodo("order", "cached", daily: true);
        var clock = DateTimeOffset.UnixEpoch;
        store.Receive([task], [], clock);
        store.Save(TodoChange.Complete(task, "2026-04-05", true));
        var pending = store.Read();
        var current = task with { Title = "web edit" };
        store.Receive([current], [], clock.AddSeconds(2));
        store.Acknowledge(pending.ClientId, pending.Pending[0], new("applied", TodoChange.Create(task.SetCompleted("2026-04-05", true)), clock.AddSeconds(1)));
        Check(!store.Receive([task], [], clock.AddSeconds(1)) && store.Read().Tasks.Single().Title == current.Title,
            "A late ack and older snapshot must preserve the newer observed web edit.");
        store.Receive([], [], clock.AddSeconds(3));
        Check(store.Read().Tasks.Count == 0, "A verified newer deletion must remove the task.");

        var legacy = new TodoJournal { ClientId = "old-todo", Sequence = 1, Tasks = [task], Pending = [new(1, TodoChange.Create(task))] };
        var source = JsonSerializer.SerializeToNode(legacy, TodoStore.WebJson)!.AsObject();
        source["tasks"]!.AsArray().Add(new System.Text.Json.Nodes.JsonObject { ["id"] = "unreadable" });
        var imported = TodoProfileMigration.ParseLegacy(source.ToJsonString(), "ordering-fixture")!;
        Check(imported is { LegacyPendingHeld: false, Tasks.Count: 1, Pending.Count: 1, ExcludedLegacyRows.Count: 1 },
            "A malformed confirmed row alone must not hold a valid, internally ordered pending queue.");
        source["clientId"] = null;
        try
        {
            TodoProfileMigration.ParseLegacy(source.ToJsonString(), "ordering-fixture");
            throw new InvalidOperationException("Migration must stop when the original receipt identity is unreadable.");
        }
        catch (InvalidDataException) { }
        var guest = new TodoJournal { Tasks = [task] };
        var guestSource = JsonSerializer.SerializeToNode(guest, TodoStore.WebJson)!.AsObject();
        guestSource["conflicts"]!.AsArray().Add(new System.Text.Json.Nodes.JsonObject { ["sequence"] = 0 });
        Check(TodoProfileMigration.ParseLegacy(guestSource.ToJsonString(), null) is { Tasks.Count: 1, ExcludedLegacyRows.Count: 1 },
            "An unreadable guest conflict cannot prevent valid guest items from opening.");
        guestSource["pending"] = JsonSerializer.SerializeToNode(legacy.Pending, TodoStore.WebJson);
        try
        {
            TodoProfileMigration.ParseLegacy(guestSource.ToJsonString(), null);
            throw new InvalidOperationException("A guest profile cannot import even a well-formed account queue.");
        }
        catch (InvalidDataException) { }
    }

    private static async Task CheckLegacyTodoProfile(string profile, string uid, string phase)
    {
        var seed = phase.StartsWith("seed", StringComparison.Ordinal);
        var damaged = phase.EndsWith("damaged", StringComparison.Ordinal);
        var window = new ProPigWindow("Synthetic old Todo profile", 300, 250) { ShowActivated = false };
        window.Show();
        if (seed)
        {
            var (folder, name) = DesktopWorkspace.StorageFor(DesktopSurface.Todo, uid);
            using var legacyBrowser = WidgetBrowserEnvironment.Acquire(profile, folder, name, out var selected);
            var environment = await legacyBrowser.Environment;
            var options = environment.CreateCoreWebView2ControllerOptions();
            options.ProfileName = selected;
            var browser = await environment.CreateCoreWebView2ControllerAsync(new System.Windows.Interop.WindowInteropHelper(window).Handle, options);
            browser.Close();
        }
        var cached = FixtureTodo(WebTodoId, "이전 웹 사본", daily: true);
        var task = FixtureTodo(LegacyTodoId, "오프라인에서 작성한 이전 할 일", LegacyCategoryId, daily: true);
        var category = new QuickTodoCategory(LegacyCategoryId, "이전 오프라인 분류", "#a78bfa", task.CreatedAt, task.UpdatedAt);
        var fixture = new TodoJournal
        {
            ClientId = "previous-web-client", Sequence = 4, Revision = 5, VerifiedAt = 1000, Tasks = [cached],
            Conflicts = [new(1, TodoChange.Create(FixtureTodo(LegacyConflictId, "이전에 보관한 충돌 사본")))],
            Pending = [new(2, TodoChange.Create(category)), new(3, TodoChange.Create(task)), new(4, TodoChange.Complete(task, "2026-04-10", true))]
        };
        var serialized = JsonSerializer.Serialize(fixture, TodoStore.WebJson);
        var fingerprint = await LegacyWidgetProfile.ReadAsync(profile, DesktopSurface.Todo, uid, window, "", async (core, address, marker) =>
        {
            var (folder, account) = DesktopWorkspace.StorageFor(DesktopSurface.Todo, uid);
            var expected = Path.Combine(profile, "WidgetBrowser", "EBWebView", "WV2Profile_" + folder + "-" + account);
            Check(Path.TrimEndingDirectorySeparator(Path.GetFullPath(core.Profile.ProfilePath)).Equals(expected, StringComparison.OrdinalIgnoreCase),
                "Fixture can only write the synthetic legacy account profile.");
            using (var browser = Process.GetProcessById(checked((int)core.BrowserProcessId)))
                File.WriteAllText(Path.Combine(profile, $"todo-{phase}-browser.json"),
                    JsonSerializer.Serialize(new { browser.Id, Started = browser.StartTime.ToUniversalTime().Ticks }));
            var owner = JsonSerializer.Serialize("account:" + uid);
            var begin = await core.ExecuteScriptAsync($$"""
                (() => {
                  if (location.href !== '{{address}}' || document.title !== '{{marker}}') return false;
                  const open = indexedDB.open('geuttun-desktop-todos', 1);
                  open.onupgradeneeded = () => open.result.createObjectStore('owners');
                  open.onerror = () => window.fixtureResult = 'error';
                  open.onsuccess = () => {
                    const db = open.result;
                    const seed = {{(seed ? "true" : "false")}};
                    const tx = db.transaction('owners', seed ? 'readwrite' : 'readonly', {durability:'strict'});
                    const store = tx.objectStore('owners');
                    const keys = [{{owner}}, 'guest', 'account:foreign'];
                    const fixture = {{serialized}};
                    if ({{(damaged ? "true" : "false")}}) {
                      fixture.tasks.push({...fixture.tasks[0], id:'bad-surrogate', title:'\ud800'});
                      fixture.categories.push({id:'no-label'});
                      fixture.conflicts.push({ sequence: 0, change: { type: 'unknown' } });
                      fixture.pending.forEach(item => item.sequence++);
                      fixture.sequence++;
                      fixture.pending.unshift({ sequence: 2, change: { type: 'task', task: {...fixture.tasks[0], id:'already-applied-task', title:'이미 처리한 이전 할 일'} } });
                      fixture.pending.splice(2, 0, { change: { type: 'unknown' } });
                    }
                    if (seed) keys.forEach((key, index) => store.put(index === 0 ? fixture : {...fixture,clientId:key}, key));
                    const reads = keys.map(key => store.get(key));
                    tx.onabort = () => window.fixtureResult = 'error';
                    tx.oncomplete = () => {window.fixtureResult = JSON.stringify(reads.map(read => read.result)); db.close();};
                  };
                  return true;
                })()
                """);
            Check(begin == "true", "Only the offline legacy origin may be used.");
            string? raw = null;
            for (var count = 0; count < 100 && raw == null; count++)
            {
                await Task.Delay(50);
                raw = JsonSerializer.Deserialize<string>(await core.ExecuteScriptAsync("window.fixtureResult ?? null"));
            }
            Check(raw is { Length: > 10 }, "The actual legacy IndexedDB fixture did not finish.");
            return Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(raw!)));
        }, CancellationToken.None);
        window.Close();
        var proof = Path.Combine(profile, damaged ? "todo-damaged-source-sha256" : "todo-source-sha256");
        if (seed) File.WriteAllText(proof, fingerprint);
        else Check(fingerprint == File.ReadAllText(proof), "Native Todo changed its source, guest, or foreign IndexedDB record.");
        Console.WriteLine(seed ? "PASS real account IndexedDB seed with an ordered queue and two foreign keys." : "PASS legacy IndexedDB rows unchanged in a fresh WebView2 process.");
    }

    private static async Task CheckTodoEmulator(Application app, HabitApp controller, string profile, string uid, string phase, MemoTestTransport transport)
    {
        var window = await OpenTodo(app, controller);
        var store = new TodoStore(profile, uid);
        var date = Visuals<DatePicker>(TodoView(window)).Single();
        date.SelectedDate = new(2026, 4, 11);
        if (phase is "damaged" or "damaged-reopen")
        {
            var journal = store.Read();
            Check(journal.LegacyPendingHeld && journal.Tasks.Single().Id == WebTodoId && TodoRow(window, "이전 웹 사본") != null &&
                journal.Conflicts.Single().Change.Task?.Id == LegacyConflictId && journal.ExcludedLegacyRows.Count == 8 &&
                journal.ExcludedLegacyRows["tasks[1]"].Contains("\\ud800", StringComparison.Ordinal) &&
                journal.ExcludedLegacyRows["pending[0]"].Contains("already-applied-task", StringComparison.Ordinal) &&
                journal.ExcludedLegacyRows["pending[1]"].Contains(LegacyCategoryId, StringComparison.Ordinal) &&
                journal.ExcludedLegacyRows["pending[4]"].Contains("2026-04-10", StringComparison.Ordinal),
                "Valid confirmed and conflict rows must open while the exact unreadable rows and the entire dependency chain are held.");
            var notice = Visuals<Expander>(TodoView(window)).Single(item => item.Header is string heading && heading.Contains("8개"));
            notice.IsExpanded = true;
            window.UpdateLayout();
            Check(notice.IsVisible && Visuals<TextBlock>(notice).Any(location => location.Text.Contains(store.FilePath, StringComparison.Ordinal)),
                "The user must be able to see the number and file location of kept legacy rows.");
            if (phase == "damaged")
            {
                TodoField(window, "할 일 제목").Text = "보류 중에도 이 PC에 저장";
                TodoPress(window, "추가");
                window.RequestClose();
            }
            Check(store.Read().Pending.Single().Change.Task?.Title == "보류 중에도 이 PC에 저장", "New offline change must survive close and reopen.");
            if (phase == "damaged-reopen")
            {
                transport.Offline = false;
                TodoPress(window, "동기화 다시 시도");
                await WaitFor(() => transport.WatchConnections > 0, "The damaged profile should still observe the account.");
                await Task.Delay(1500);
                Check(store.Read().Pending.Count == 1 && transport.SuccessfulCommits == 0, "No receipt may advance past the held legacy queue.");
            }
            Console.WriteLine("PASS mixed real IndexedDB rows, unpaired surrogate, preserved queue dependencies and local writes without advancing the receipt.");
            return;
        }
        if (phase is "damaged-resume" or "damaged-final")
        {
            const string Before = "보류 중에도 이 PC에 저장", After = "재개 직후 편집";
            if (phase == "damaged-resume")
            {
                var initial = store.Read();
                Check(initial.LegacyPendingHeld && initial.Pending.Single().Change.Task?.Title == Before,
                    "An already-migrated held journal must keep its native edit across process restart.");
                var notice = Visuals<Expander>(TodoView(window)).Single(item => item.Header is string heading && heading.Contains("8개"));
                notice.IsExpanded = true;
                TodoPress(window, "원문 보관 후 새 변경 동기화");
                await WaitFor(() => !store.Read().LegacyPendingHeld, "Authorizing resume did not verify and retire the previous receipt.");
                var switched = store.Read();
                var recovery = switched.Conflicts.Single(item => item.LegacyCopy);
                Check(switched.ClientId != initial.ClientId && switched.ExcludedLegacyRows.SequenceEqual(initial.ExcludedLegacyRows) &&
                    recovery.Change.Category is { Label: "이전 오프라인 분류", Color: "#a78bfa" } &&
                    recovery.DependentTasks?.Single() is { CategoryId: LegacyCategoryId } task && task.Id != LegacyTodoId &&
                    task.CompletedDates.SequenceEqual(["2026-04-10"]), "Resume must preserve source rows and category dependency in a separate review copy.");
                TodoField(window, "할 일 제목").Text = After;
                TodoPress(window, "추가");
                TodoPress(window, "새 항목으로 복구", index: 1);
                await WaitFor(() => transport.LostCommits == 1,
                    "The new receipt flow needs a committed write whose acknowledgement is lost.");
                Check(store.Read().Pending.Count > 0, "The acknowledgement must still be unresolved at process close.");
                window.RequestClose();
            }
            else await WaitFor(() => store.Read().Pending.Count == 0 && store.Read().Tasks.Any(item => item.Title == Before) &&
                store.Read().Tasks.Any(item => item.Title == After), "The cold process must drain pending native edits through the same new receipt.");
            var resumed = store.Read();
            Check(resumed.ArchivedLegacyReceipt is { ClientId: "previous-web-client", PreviousSequence: 5, ConfirmedSequence: 3, Result: "conflict" } &&
                resumed.ClientId != "previous-web-client" && !resumed.LegacyPendingHeld && resumed.ExcludedLegacyRows.Count == 8,
                "The raw archive, old receipt, and both native writes must survive the new flow and another process.");
            Console.WriteLine($"PASS {phase}: explicit new receipt flow, old receipt and archive frozen, dependency copy and native edits retained.");
            return;
        }
        if (phase == "offline")
        {
            var journal = store.Read();
            Check(journal.ClientId == "previous-web-client" && journal.Pending.Select(row => row.Sequence).SequenceEqual([2L, 3L, 4L]) &&
                journal.Conflicts.Single().Change.Task?.Id == LegacyConflictId &&
                TodoRow(window, "이전 웹 사본") != null && !new TodoStore(profile, null).Exists,
                "Offline migration should import only the current UID and keep client ID, queue order, existing conflict and confirmed copy.");
            TodoRow(window, "이전 웹 사본")!.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
            TodoField(window, "할 일 제목").Text = "네이티브 오프라인 생성";
            TodoPress(window, "추가");
            window.RequestClose();
            Check(!window.IsVisible && store.Read().Pending.Select(row => row.Sequence).SequenceEqual([2L, 3L, 4L, 5L, 6L]),
                "Offline completion and creation must be durably queued before close.");
            Console.WriteLine("PASS native account Todo: actual IndexedDB migration and offline close with ordered edits.");
            return;
        }
        if (phase == "other")
        {
            await WaitFor(() => TodoRow(window, "별도 계정의 할 일") != null, "Account B did not receive its remote list.");
            Check(store.Read().Pending.Count == 0 && store.Read().Tasks.Single().Id == "account-b-only" && !new TodoStore(profile, null).Exists,
                "Account B must not inherit A or guest tasks or pending writes.");
            Console.WriteLine("PASS account B, account A and guest isolation.");
            return;
        }
        if (phase == "reconnect")
        {
            await WaitFor(() => store.Read().Pending.Count == 0 && store.Read().Conflicts.Count == 2 && transport.LostCommits == 1,
                "A lost acknowledgement must settle against the same conflict receipt.", seconds: 32);
            var conflicts = store.Read().Conflicts;
            Check(conflicts[0].Sequence == 1 && conflicts[0].Change.Task?.Id == LegacyConflictId &&
                conflicts[1].Sequence == 2 && conflicts[1].DependentTasks?.Single().CompletedDates.SequenceEqual(["2026-04-10"]) == true,
                "Category collision must retain the dependent task and its specific occurrence.");
            TodoPress(window, "계정 상태 사용", index: 0);
            Check(store.Read().Conflicts.Single().Sequence == 2, "The user may dismiss the already preserved legacy conflict without syncing its task.");
            TodoPress(window, "새 항목으로 복구");
            await WaitFor(() => store.Read().Pending.Count == 0 && store.Read().Conflicts.Count == 0, "The restored fork must drain normally.");
            Console.WriteLine("PASS reconnect: preexisting account category preserved, dependent recovery and lost receipt converge exactly once.");
            return;
        }
        if (phase != "watch") throw new InvalidOperationException("Unknown Todo emulator phase.");
        void Stage(string name) => File.WriteAllText(Path.Combine(profile, "todo-" + name), "ready");
        await WaitFor(() => TodoRow(window, "웹에서 수정하기 전") != null, "Initial Firestore subscription did not reach native Todo.");
        var connections = transport.WatchConnections;
        Check(connections == 1 && transport.CollectionQueries == 0, "The task and category targets must share one gRPC connection.");
        await Task.Delay(TimeSpan.FromSeconds(32));
        Check(transport.CollectionQueries == 0 && transport.WatchConnections == connections,
            "A stable interval longer than the old polling period must do no collection queries and keep one connection.");
        Stage("watch-ready");
        await WaitFor(() => TodoRow(window, "웹에서 수정한 할 일") != null, "Web edit did not reach the open WPF window automatically.");
        Stage("watch-updated");
        await WaitFor(() => TodoRow(window, "웹에서 수정한 할 일") == null, "Web deletion did not reach the open WPF window automatically.");
        transport.DisconnectWatch();
        Stage("watch-offline");
        await WaitFor(() => File.Exists(Path.Combine(profile, "todo-watch-restore")), "Web SDK did not finish its offline edits.");
        transport.WatchOffline = false;
        await WaitFor(() => TodoRow(window, "다시 연결한 다음 웹 할 일") != null, "Automatic watch reconnect did not resume the stream.");
        var afterReconnect = transport.WatchConnections;
        transport.LoseNextCommit = true;
        TodoField(window, "할 일 제목").Text = "마지막 창을 닫기 전에 쓴 할 일";
        TodoPress(window, "추가");
        window.RequestClose();
        Check(!window.IsVisible, "Todo change was already saved locally, so the last window may close.");
        await WaitFor(() => transport.LostCommits == 1 && store.Read().Pending.Count == 0,
            "After last close, a successful write with a lost acknowledgement must drain via its receipt.", seconds: 28);
        Stage("watch-closed");
        await WaitFor(() => File.Exists(Path.Combine(profile, "todo-watch-after-close")), "Web SDK did not write after the last window closed.");
        await Task.Delay(TimeSpan.FromSeconds(2));
        Check(transport.WatchConnections == afterReconnect && transport.CollectionQueries == 0 &&
            store.Read().Tasks.All(item => item.Id != "watch-after-close"), "Closing the last window must release remote reads.");
        Console.WriteLine("PASS open native Todo: 32s unchanged with zero collection queries, web edit/delete, reconnect without focus and last-close write drain after a lost success response.");
    }

    private static async Task CheckTodoRefresh(Application app, HabitApp controller, string profile, string uid, TodoWriteGate writes)
    {
        const string Retry = "동기화 다시 시도";
        var window = await OpenTodo(app, controller);
        var store = new TodoStore(profile, uid);
        void Add(string title)
        {
            TodoField(window, "할 일 제목").Text = title;
            TodoPress(window, "추가");
        }
        // Keeps the save in flight until the user's action is done, then lets it fail.
        async Task FailDuring(string title, int failures, Action action)
        {
            var attempts = writes.Attempts;
            writes.Fail(failures);
            Add(title);
            await WaitFor(() => writes.Attempts == attempts + 1, "The new to-do must start a save.");
            action();
            writes.Release();
            await WaitFor(() => writes.Attempts >= attempts + 2, "A failed save must be attempted again.", seconds: 25);
        }
        void PressRetry()
        {
            window.UpdateLayout();
            Check(Visuals<Button>(TodoView(window)).Single(item => Equals(item.Content, Retry)).IsVisible, "The user must be able to refresh while a save is pending.");
            TodoPress(window, Retry);
        }
        Task Settled() => WaitFor(() => store.Read().Pending.Count == 0, "The pending to-dos must settle once the connection works.");

        await FailDuring("저장 중 새로고침", failures: 1, PressRetry);
        Check(writes.Waited < TimeSpan.FromSeconds(10), $"A refresh during a failing save must retry at once, not after {writes.Waited.TotalSeconds:0.0}s.");
        await Settled();

        await FailDuring("새로고침도 실패", failures: 2, PressRetry);
        Check(writes.Waited < TimeSpan.FromSeconds(10), $"The refresh must retry at once, not after {writes.Waited.TotalSeconds:0.0}s.");
        var refreshed = writes.Attempts;
        await WaitFor(() => writes.Attempts == refreshed + 1, "A failed refresh must fall back to the automatic retry.", seconds: 25);
        Check(writes.Waited > TimeSpan.FromSeconds(14), $"One refresh must not retry repeatedly; the next attempt came after {writes.Waited.TotalSeconds:0.0}s.");
        await Settled();

        await FailDuring("저장 중 편집", failures: 1, () => Add("저장 중 추가한 할 일"));
        Check(writes.Waited > TimeSpan.FromSeconds(14), $"An edit during a failing save must keep the automatic delay, not retry after {writes.Waited.TotalSeconds:0.0}s.");
        await Settled();
        Console.WriteLine("PASS refresh during a failing save retries once at once; a second failure and an ordinary edit keep the 15s delay.");
    }

    private sealed class TodoWriteGate(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        private volatile TaskCompletionSource release = new();
        private volatile int failures, attempts;
        private long failedAt;
        // The time from the last failure to the first attempt after it. Later to-dos in the same save do not change it.
        internal TimeSpan Waited { get; private set; }
        internal int Attempts => attempts;

        internal void Fail(int count)
        {
            release = new(TaskCreationOptions.RunContinuationsAsynchronously);
            failures = count;
        }

        internal void Release() => release.SetResult();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            // Every attempt to save a to-do begins with one transaction.
            if (!request.RequestUri!.AbsolutePath.EndsWith(":beginTransaction", StringComparison.Ordinal)) return await base.SendAsync(request, cancel);
            if (failedAt != 0) Waited = Stopwatch.GetElapsedTime(failedAt);
            failedAt = 0;
            var fail = failures > 0;
            if (fail) failures--;
            attempts++;
            if (!fail) return await base.SendAsync(request, cancel);
            try { await release.Task.WaitAsync(cancel); }
            finally { failedAt = Stopwatch.GetTimestamp(); }
            throw new HttpRequestException("Synthetic failure of a to-do save.");
        }
    }

    private static async Task CheckTodoGeneration(string profile, TodoFixture fixture, Func<string, Action, TodoFirestore> open)
    {
        var firebase = new FirebaseHabits(profile);
        var uid = fixture.Uid;
        var path = Path.Combine(profile, "session.bin");
        var session = ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(new Session(uid, "synthetic-unusable-refresh-token")),
            null, DataProtectionScope.CurrentUser);
        async Task Restore()
        {
            File.WriteAllBytes(path, session);
            try { await firebase.RestoreAsync(); }
            catch (HttpRequestException) { }
            Check(firebase.Uid == uid, "The same synthetic account must be restored.");
        }
        await Restore();
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stale = false;
        var previous = open(uid, firebase.MemoSessionGuard(uid)).WatchAsync(new(), (tasks, _, _) =>
        { stale |= tasks.Any(item => item.Id == "new-generation-todo"); return true; }, () => ready.TrySetResult(), limit.Token);
        await ready.Task.WaitAsync(limit.Token);
        firebase.SignOut();
        await Restore();
        File.WriteAllText(Path.Combine(profile, "todo-generation-replaced"), "ready");
        try { await previous; throw new InvalidOperationException("A stale gRPC stream remained active."); }
        catch (OperationCanceledException) when (!limit.IsCancellationRequested) { }
        var sawNew = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var replacement = open(uid, firebase.MemoSessionGuard(uid)).WatchAsync(new(), (tasks, _, _) =>
        { if (tasks.Any(item => item.Id == "new-generation-todo")) sawNew.TrySetResult(); return true; }, () => { }, limit.Token);
        await sawNew.Task.WaitAsync(limit.Token);
        limit.Cancel();
        try { await replacement; }
        catch (Exception error) when (error is OperationCanceledException or Grpc.Core.RpcException && limit.IsCancellationRequested) { }
        Check(!stale, "The logged-out generation must discard late stream events, even when the next login has the same UID.");
        foreach (var endpoint in new[] { ":batchGet", ":commit" })
        {
            using var transport = new TodoReplyPause(endpoint);
            using var client = new HttpClient(transport) { Timeout = TimeSpan.FromSeconds(8) };
            var old = new TodoFirestore(client, fixture.Origin!, $"projects/{fixture.Project}/databases/pppp", uid,
                (_, _) => Task.FromResult(fixture.Token!), firebase.MemoSessionGuard(uid));
            var key = endpoint == ":commit" ? "commit" : "read";
            var operation = new TodoOperation(1, TodoChange.Create(FixtureTodo("generation-" + key, "Synthetic late " + key)));
            var attempt = old.ReplayAsync("generation-" + key, operation, CancellationToken.None);
            await transport.Reached.Task.WaitAsync(TimeSpan.FromSeconds(8));
            firebase.SignOut();
            await Restore();
            transport.Release.TrySetResult();
            try { await attempt; throw new InvalidOperationException("The previous login returned an acknowledgement."); }
            catch (OperationCanceledException) { }
            Check(transport.Commits == (key == "commit" ? 1 : 0), "Only a transaction already delivered may reach the server before logout.");
            if (key == "commit")
                Check((await open(uid, firebase.MemoSessionGuard(uid)).ReplayAsync("generation-commit", operation, CancellationToken.None)).Result == "already-applied",
                    "The new generation may finish the previous delivered write only via its durable receipt.");
        }
        Console.WriteLine("PASS logout and same-UID relogin reject a late watch update, transactional read and commit acknowledgement.");
    }

    private sealed class TodoReplyPause(string endpoint) : DelegatingHandler(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false })
    {
        internal TaskCompletionSource Reached { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal int Commits { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path.EndsWith(":commit", StringComparison.Ordinal)) Commits++;
            var response = await base.SendAsync(request, cancel);
            if (!path.EndsWith(endpoint, StringComparison.Ordinal)) return response;
            Reached.TrySetResult();
            try { await Release.Task.WaitAsync(cancel); }
            catch { response.Dispose(); throw; }
            return response;
        }
    }
}
