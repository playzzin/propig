using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using ProPig.Habits;

// Stage the package's WidgetWeb next to ProPig.WidgetChecks.dll, then run ProPig.WidgetChecks --widget-offline-pages.
internal static class WidgetOfflinePageChecks
{
    private const string Command = "--widget-offline-pages";
    private const string Child = "--widget-offline-pages-child";
    private const string Prefix = "propig-guest-page-check-";
    private const string Marker = ".widget-check-owner";
    private sealed record Evidence(string NoteId, int HostId, int BrowserId, long BrowserStarted);

    internal static async Task<bool> TryRunAsync(string[] args)
    {
        if (args is [Child, var phase, var key])
        {
            if (phase is not ("seed" or "blocked-source" or "blocked-write" or "write" or "reopen" or "verify-source") ||
                !Guid.TryParseExact(key, "N", out var id))
                throw new ArgumentException("Expected an internally generated guest page phase and profile ID.");
            var profile = Fixture(id);
            if (!Directory.Exists(profile) || File.GetAttributes(profile).HasFlag(FileAttributes.ReparsePoint) ||
                File.ReadAllText(Path.Combine(profile, Marker)) != key || File.Exists(Path.Combine(profile, "session.bin")))
                throw new InvalidOperationException("Refusing a profile outside this guest test.");
            CheckPackage();
            try { RunWindowPhase(phase, profile, id); }
            catch (Exception error) { Console.Error.WriteLine(error); Environment.ExitCode = 1; }
            return true;
        }
        if (args is not [Command]) return false;
        CheckPackage();
        var owner = Guid.NewGuid();
        var root = Fixture(owner);
        if (Directory.Exists(root)) throw new IOException("The requested test directory is in use.");
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, Marker), owner.ToString("N"));
        try
        {
            await RunChild("seed", owner);
            await WaitForBrowserExit(ReadEvidence(root, "seed"));
            await RunChild("blocked-source", owner);
            await RunChild("blocked-write", owner);
            await RunChild("write", owner);
            var first = ReadEvidence(root, "write");
            await WaitForBrowserExit(first);
            await RunChild("reopen", owner);
            var second = ReadEvidence(root, "reopen");
            if (first.HostId == second.HostId || first.BrowserId == second.BrowserId && first.BrowserStarted == second.BrowserStarted)
                throw new InvalidOperationException("Expected a fresh application and WebView2 browser.");
            await WaitForBrowserExit(second);
            await RunChild("verify-source", owner);
            await WaitForBrowserExit(ReadEvidence(root, "verify-source"));
            await DeleteFixture(root, owner);
            Console.WriteLine("PASS packaged memo upgrade and Todo offline: atomic failures, preserved unreadable rows and source, native close and cold persistence.");
        }
        catch
        {
            Console.Error.WriteLine("Failed synthetic guest fixture retained at " + root);
            throw;
        }
        return true;
    }

    private static string Fixture(Guid id) => Path.GetFullPath(Path.Combine(Path.GetTempPath(), Prefix + id.ToString("N")));
    private static Evidence ReadEvidence(string root, string phase) => JsonSerializer.Deserialize<Evidence>(
        File.ReadAllText(Path.Combine(root, phase + ".json"))) ?? throw new InvalidDataException("Missing process evidence.");

    private static async Task DeleteFixture(string root, Guid id)
    {
        if (!string.Equals(Path.GetFullPath(root), Fixture(id), StringComparison.OrdinalIgnoreCase) ||
            File.GetAttributes(root).HasFlag(FileAttributes.ReparsePoint) ||
            File.ReadAllText(Path.Combine(root, Marker)) != id.ToString("N")) throw new IOException("Unexpected fixture owner.");
        for (int i = 0; ; i++)
        {
            try { Directory.Delete(root, recursive: true); return; }
            catch (IOException) when (i < 20) { await Task.Delay(150); }
        }
    }

    private static void CheckPackage()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "WidgetWeb");
        foreach (var name in new[] { "memo", "todo" })
        {
            var basename = Path.Combine(root, "propig", "desktop", name);
            if (!File.Exists(basename + ".html") && !File.Exists(Path.Combine(basename, "index.html")))
                throw new FileNotFoundException("Stage the exported package's memo and todo pages into WidgetWeb next to the checks executable.", basename);
        }
        var assets = Path.Combine(root, "_next", "static");
        if (!Directory.Exists(assets) || !Directory.EnumerateFiles(assets, "*.js", SearchOption.AllDirectories).Any())
            throw new InvalidDataException("The package must contain its compiled Next client scripts.");
    }

    private static async Task RunChild(string phase, Guid id)
    {
        var executable = Environment.ProcessPath ?? throw new InvalidOperationException("Could not resolve the checks executable.");
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
        };
        if (Path.GetFileNameWithoutExtension(executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            start.ArgumentList.Add(typeof(WidgetOfflinePageChecks).Assembly.Location);
        start.ArgumentList.Add(Child);
        start.ArgumentList.Add(phase);
        start.ArgumentList.Add(id.ToString("N"));
        using var child = Process.Start(start) ?? throw new InvalidOperationException("Could not start the checks child.");
        var stdout = child.StandardOutput.ReadToEndAsync();
        var stderr = child.StandardError.ReadToEndAsync();
        try { await child.WaitForExitAsync().WaitAsync(TimeSpan.FromMinutes(3)); }
        catch (TimeoutException) { if (!child.HasExited) child.Kill(entireProcessTree: true); throw; }
        Console.Write(await stdout);
        Console.Error.Write(await stderr);
        if (child.ExitCode != 0) throw new InvalidOperationException($"Guest page {phase} process exited with code {child.ExitCode}.");
    }

    private static Task WaitForBrowserExit(Evidence saved) => WaitForBrowserExit(saved.BrowserId, saved.BrowserStarted);

    internal static async Task WaitForBrowserExit(int browserId, long browserStarted)
    {
        Process browser;
        try { browser = Process.GetProcessById(browserId); }
        catch (ArgumentException) { return; }
        using (browser)
        {
            // PIDs can be reused after a clean browser exit.
            try { if (browser.StartTime.ToUniversalTime().Ticks != browserStarted) return; }
            catch (InvalidOperationException) { return; }
            await browser.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30));
        }
    }

    private static void RunWindowPhase(string phase, string profile, Guid id)
    {
        if (DesktopShortcut.CurrentApplicationId() != null)
            throw new InvalidOperationException("Launch the unpackaged checks executable so no desktop shortcut or package profile is involved.");
        using var guard = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { ExclusiveAddressUse = true };
        guard.Bind(new IPEndPoint(IPAddress.Loopback, 0)); // Bound and never listening.
        string proxy = "http://" + guard.LocalEndPoint;
        HttpClient.DefaultProxy = new WebProxy(proxy);
        // Failure injections use separate fixture directories so the seeded browser profile stays
        // intact and the test does not depend on WebView2 runtime profile override precedence.
        var directory = phase is "blocked-source" or "blocked-write"
            ? Directory.CreateDirectory(Path.Combine(profile, phase)).FullName : profile;
        Environment.SetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER", Path.Combine(directory, "WidgetBrowser"));
        Environment.SetEnvironmentVariable("WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS",
            $"--disable-background-networking --disable-quic --proxy-bypass-list=<-loopback> --proxy-server={proxy}");
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                HabitApp.EnablePerMonitorDpi();
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                app.Resources.MergedDictionaries.Add(new ResourceDictionary
                    { Source = new Uri("pack://application:,,,/ProPig.Habits;component/HabitTheme.xaml") });
                var controller = new HabitApp(directory, widgetCatalog: LegacyWidgetFixtures.Catalog);
                controller.Attach(app, startup: true);
                app.Startup += (_, _) => app.Dispatcher.InvokeAsync(async () =>
                {
                    try
                    {
                        if (phase is "seed" or "verify-source") await CheckLegacyMemo(phase, profile, id);
                        else if (phase is "blocked-source" or "blocked-write") await CheckBlockedMigration(app, controller, phase, directory);
                        else await Exercise(app, controller, phase, profile, id);
                    }
                    catch (Exception error) { failure = error; }
                    finally { app.Shutdown(); }
                }, DispatcherPriority.ApplicationIdle);
                app.Run();
            }
            catch (Exception error) { failure = error; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private static IEnumerable<T> Children<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var item in Children<T>(child)) yield return item;
        }
    }

    private static async Task Until(Func<Task<bool>> condition, string reason)
    {
        var elapsed = Stopwatch.StartNew();
        while (!await condition())
        {
            if (elapsed.Elapsed > TimeSpan.FromSeconds(30)) throw new TimeoutException(reason);
            await Task.Delay(65);
        }
    }

    private static async Task<CoreWebView2> Ready(ProPigWindow window, string profile, string kind, string selector)
    {
        CoreWebView2? browser = null;
        await Until(async () =>
        {
            window.UpdateLayout();
            var view = Children<WebView2>(window).SingleOrDefault();
            if (view?.CoreWebView2 is not { } core) return false;
            browser = core;
            return view.IsVisible && await core.ExecuteScriptAsync(selector) == "true";
        }, $"The packaged {kind} UI did not become usable in its guest window.");
        var folder = Path.Combine(profile, "WidgetBrowser");
        var expectedName = kind + "WebView-guest";
        var core = browser!;
        if (!Path.GetFullPath(core.Environment.UserDataFolder).Equals(folder, StringComparison.OrdinalIgnoreCase) ||
            !Path.GetFullPath(core.Profile.ProfilePath).StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
            core.Profile.ProfileName != expectedName || core.Profile.IsInPrivateModeEnabled)
            throw new InvalidOperationException("The renderer must use only the fixture's persistent " + expectedName + " profile.");
        var address = new Uri(core.Source);
        if (address.GetLeftPart(UriPartial.Authority) != FirebaseHabits.WebOrigin ||
            address.AbsolutePath != "/propig/desktop/" + kind.ToLowerInvariant())
            throw new InvalidOperationException("Unexpected widget document: " + address.AbsolutePath);
        var scriptUrls = JsonSerializer.Deserialize<string[]>(await core.ExecuteScriptAsync(
            "Array.from(document.scripts, s => s.src).filter(src => src && new URL(src).origin === location.origin && new URL(src).pathname.startsWith('/_next/static/')).map(src => new URL(src).pathname)"));
        if (scriptUrls is not { Length: > 0 } || scriptUrls.Any(url =>
            !File.Exists(Path.Combine(AppContext.BaseDirectory, "WidgetWeb", url.TrimStart('/').Replace('/', Path.DirectorySeparatorChar)))))
            throw new InvalidDataException("The live editor must load scripts present in the packaged Next export.");
        return core;
    }

    private static async Task<ProPigWindow> WindowFor(Application app, Func<ProPigWindow, bool> choose)
    {
        ProPigWindow? window = null;
        await Until(() => Task.FromResult((window = app.Windows.OfType<ProPigWindow>().SingleOrDefault(w => w.IsVisible && choose(w))) != null),
            "The requested guest widget window did not open.");
        return window!;
    }

    private static async Task CaptionClose(ProPigWindow window)
    {
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        window.Closed += (_, _) => closed.TrySetResult();
        window.UpdateLayout();
        var button = Children<Button>(window).Single(b => b.IsVisible && AutomationProperties.GetName(b) == "닫기");
        ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)).Invoke();
        await closed.Task.WaitAsync(TimeSpan.FromSeconds(12));
    }

    private static void Click(Button button) =>
        ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)).Invoke();

    private static string Label(Guid id) => "게스트 메모 " + id.ToString("N")[..8];
    private const string LegacyBody = "\n이전 WebView2에 저장된 본문";
    private const string UpdatedBody = "\n인터넷 없이 저장한 두 번째 줄";

    private static async Task CheckBlockedMigration(Application app, HabitApp controller, string phase, string profile)
    {
        await Until(() => Task.FromResult(controller.SessionRestored), "Guest workspace did not start.");
        var store = new GuestMemoStore(profile);
        var blockedTemp = store.FilePath + ".tmp";
        if (phase == "blocked-write") Directory.CreateDirectory(blockedTemp);
        else
        {
            var legacy = Directory.CreateDirectory(Path.Combine(profile, "MemoWebView", "EBWebView"));
            File.WriteAllBytes(Path.Combine(legacy.FullName, "WV2Profile_guest"), []);
        }
        try
        {
            controller.ActivatePanel("memo");
            var list = await WindowFor(app, w => w.SurfaceName == "메모장 전체 보기" && w.Content is ContentControl { Content: NativeMemo });
            await Until(() =>
            {
                list.UpdateLayout();
                return Task.FromResult(Children<NativeMemo>(list).Single().IsReady ||
                    Children<Button>(list).Any(button => button.IsVisible && Equals(button.Content, "다시 열기")));
            },
                "A failed migration must show that it could not open.");
            if (store.Exists || Children<NativeMemo>(list).Single().IsReady ||
                Children<Expander>(list).Any(item => item.IsVisible && AutomationProperties.GetAutomationId(item) == "GuestMemoUnreadableLegacy"))
                throw new InvalidOperationException("A source or journal access failure must not publish a migration or a preservation notice.");
            var todoBlockedTemp = Path.Combine(profile, "NativeTodo", "guest.json.tmp");
            if (phase == "blocked-write") Directory.CreateDirectory(todoBlockedTemp);
            else
            {
                var todoLegacy = Directory.CreateDirectory(Path.Combine(profile, "TodoWebView", "EBWebView"));
                File.WriteAllBytes(Path.Combine(todoLegacy.FullName, "WV2Profile_guest"), []);
            }
            try
            {
                controller.ActivatePanel("todo");
                var todoWindow = await WindowFor(app, w => w.SurfaceName == "할 일 일정표 전체 보기" && w.Content is ContentControl { Content: NativeTodo });
                await Until(() =>
                {
                    todoWindow.UpdateLayout();
                    return Task.FromResult(Children<NativeTodo>(todoWindow).Single().IsReady ||
                        Children<Button>(todoWindow).Any(button => button.IsVisible && Equals(button.Content, "다시 열기")));
                }, "Failed Todo migration must show a retry.");
                if (new TodoStore(profile, null).Exists || Children<NativeTodo>(todoWindow).Single().IsReady)
                    throw new InvalidOperationException("A Todo source or save access failure must not initialize an empty journal.");
            }
            finally { if (phase == "blocked-write") Directory.Delete(todoBlockedTemp); }
            Console.WriteLine($"PASS {phase} shows migration failure and leaves no completed memo or Todo journal.");
        }
        finally
        {
            if (phase == "blocked-write") Directory.Delete(blockedTemp);
        }
    }

    private static async Task CheckLegacyMemo(string phase, string profile, Guid id)
    {
        bool seeding = phase == "seed";
        var target = new MemoWindowTarget(id.ToString("N"), seeding);
        var webWindow = new ProPigWindow("그뚠뎃 메모 마이그레이션 테스트", 330, 410, "이전 메모") { ShowActivated = false };
        using var legacy = new DesktopWorkspace(new FirebaseHabits(profile), null, DesktopSurface.Memo,
            () => { }, () => Task.CompletedTask, memo: target);
        webWindow.Content = legacy;
        webWindow.Show();
        var core = await Ready(webWindow, profile, "Memo", "!!document.querySelector('textarea[data-memo-editor]')");
        const string selector = "textarea[data-memo-editor]";
        const string prefix = GuestMemoStore.LegacyKeyPrefix;
        var validKey = prefix + target.Id;
        var accountKey = "geuttun-local-memo:v1:account:other:" + target.Id;
        string[] keys = [validKey, prefix + "broken-json", prefix + "bad-schema", prefix + "bad-row",
            prefix + "bad-escape", prefix + "bad-code-unit", accountKey];
        if (seeding)
        {
            await InsertText(core, selector, Label(id) + LegacyBody);
            var key = JsonSerializer.Serialize(validKey);
            await Until(async () => await core.ExecuteScriptAsync($"!!localStorage.getItem({key})") == "true",
                "The previous packaged editor must create the actual guest journal record.");
            await core.ExecuteScriptAsync($$"""
                (([key, brokenJson, badSchema, badRow, badEscape, badCodeUnit, accountKey]) => {
                  const row = JSON.parse(localStorage.getItem(key));
                  row.note.color = 'sky';
                  row.note.isPinned = true;
                  row.note.tags = ['마이그레이션 태그'];
                  row.note.updatedAt += 0.5;
                  localStorage.setItem(key, JSON.stringify(row));
                  localStorage.setItem(brokenJson, '{broken');
                  localStorage.setItem(badSchema, JSON.stringify({...row, note: {...row.note, id:'bad-schema', color: 'unknown'} }));
                  localStorage.setItem(badRow, JSON.stringify({...row, note: {...row.note, id:'bad-row'}, pending:'true'}));
                  const highSurrogate = String.fromCharCode(0xd83d);
                  localStorage.setItem(badEscape, JSON.stringify({...row, note: {...row.note, id:'bad-escape', content: highSurrogate} }));
                  const malformed = JSON.stringify({...row, note: {...row.note, id:'bad-code-unit', content: highSurrogate} });
                  localStorage.setItem(badCodeUnit, malformed.replace('\\ud83d', highSurrogate));
                  localStorage.setItem(accountKey, JSON.stringify({...row, note: {...row.note, content: 'other-profile-fixture'} }));
                })({{JsonSerializer.Serialize(keys)}})
                """);
        }
        var raw = await core.ExecuteScriptAsync($$"""
            ((keys) => Object.fromEntries(keys.map(key => {
              const value = localStorage.getItem(key);
              if (value === null) return [key, null];
              const bytes = Array.from({length: value.length}, (_, i) => value.charCodeAt(i))
                .map(unit => String.fromCharCode(unit % 256, Math.floor(unit / 256))).join('');
              return [key, btoa(bytes)];
            })))({{JsonSerializer.Serialize(keys)}})
            """);
        var actual = JsonSerializer.Deserialize<Dictionary<string, string>>(raw)!;
        if (actual.Count != keys.Length || actual.Values.Any(value => value == null))
            throw new InvalidOperationException("The disposable legacy profile must still contain every seeded record.");
        var sourceFile = Path.Combine(profile, "legacy-source.json");
        if (seeding)
        {
            File.WriteAllText(sourceFile, JsonSerializer.Serialize(actual));
            VerifyMismatchedMemoId(profile, validKey, actual[validKey]);
        }
        else
        {
            var expected = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(sourceFile))!;
            if (expected.Count != actual.Count || expected.Any(pair => actual.GetValueOrDefault(pair.Key) != pair.Value))
                throw new InvalidOperationException("The write and reopen phases must retain the original WebView2 rows byte for byte.");
        }
        using var browser = Process.GetProcessById(checked((int)core.BrowserProcessId));
        var evidence = new Evidence(target.Id, Environment.ProcessId, browser.Id, browser.StartTime.ToUniversalTime().Ticks);
        File.WriteAllText(Path.Combine(profile, phase + ".json"), JsonSerializer.Serialize(evidence));
        webWindow.Close();
        Console.WriteLine(seeding
            ? $"PASS actual mixed guest journal seeded in WebView2 PID {evidence.BrowserId}."
            : $"PASS all original WebView2 rows retained byte for byte in fresh browser PID {evidence.BrowserId}.");
    }

    private static void VerifyMismatchedMemoId(string profile, string key, string encoded)
    {
        var store = new GuestMemoStore(Path.Combine(profile, "mismatch-fixture"));
        try
        {
            store.Initialize(new() { [key] = encoded, [GuestMemoStore.LegacyKeyPrefix + "different-id"] = encoded });
        }
        catch (InvalidDataException) when (!store.Exists)
        {
            Console.WriteLine("PASS a valid legacy row under a different ID blocks the entire migration without writing a new journal.");
            return;
        }
        throw new InvalidOperationException("A valid legacy note under a different ID must block migration atomically.");
    }

    private static async Task InsertText(CoreWebView2 core, string selector, string text)
    {
        var target = JsonSerializer.Serialize(selector);
        if (await core.ExecuteScriptAsync($"(() => {{ const el = document.querySelector({target}); el?.focus(); return !!el && document.activeElement === el; }})()") != "true")
            throw new InvalidOperationException("Could not focus the real editor input.");
        await core.CallDevToolsProtocolMethodAsync("Input.insertText", JsonSerializer.Serialize(new { text }));
    }

    private static async Task Exercise(Application app, HabitApp controller, string phase, string profile, Guid id)
    {
        await Until(() => Task.FromResult(controller.SessionRestored), "Guest workspace did not start.");
        var first = phase == "write";
        var label = Label(id);
        var body = label + UpdatedBody;
        var task = "게스트 할 일 " + id.ToString("N")[..8];
        string title = JsonSerializer.Serialize(task);
        string taskInput = "Array.from(document.querySelectorAll('input[type=checkbox]')).find(el => el.ariaLabel === " + title + " || el.ariaLabel?.startsWith(" + title + " + ' · '))";
        const string todoGuest = "document.body.innerText.includes('게스트 · 이 PC에 저장') && !!document.querySelector('form[aria-label=\"오늘 할 일 추가\"] input:not(:disabled)')";
        controller.ActivatePanel("memo");
        var list = await WindowFor(app, w => w.SurfaceName == "메모장 전체 보기" && w.Content is ContentControl { Content: NativeMemo });
        await Until(() => Task.FromResult(Children<NativeMemo>(list).Single().IsReady), "The offline native memo was not ready.");
        list.UpdateLayout();
        var store = new GuestMemoStore(profile);
        var journal = store.ReadJournal();
        var rows = journal.Notes;
        if (rows.Count != 1 || !rows.TryGetValue(id.ToString("N"), out var imported) || !imported.IsPinned || imported.Color != "sky" ||
            !imported.ExtraItems("tags").Any(tag => tag.GetString() == "마이그레이션 태그") || first && imported.UpdatedAt % 1 != 0.5)
            throw new InvalidOperationException("The migration must retain the valid guest note's color, pin, tags and timestamp and skip invalid rows.");
        const string prefix = GuestMemoStore.LegacyKeyPrefix;
        string[] excluded = ["broken-json", "bad-schema", "bad-row", "bad-escape", "bad-code-unit"];
        var source = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(profile, "legacy-source.json")))!;
        if (journal.UnreadableLegacyUtf16.Count != excluded.Length ||
            excluded.Any(id => journal.UnreadableLegacyUtf16.GetValueOrDefault(prefix + id) != source[prefix + id]))
            throw new InvalidOperationException("Every excluded guest row must remain byte-exact in the local journal, including unpaired surrogates.");
        var notice = Children<Expander>(list).Single(item => AutomationProperties.GetAutomationId(item) == "GuestMemoUnreadableLegacy");
        notice.IsExpanded = true;
        list.UpdateLayout();
        if (!notice.IsVisible || notice.Header is not string heading || !heading.Contains($"{excluded.Length}개", StringComparison.Ordinal) ||
            notice.Content is not TextBlock { IsVisible: true } location || location.Text != store.FilePath)
            throw new InvalidOperationException("The launcher must show the preserved exclusion count and the local journal location.");
        notice.IsExpanded = false;
        Click(Children<Button>(list).Single(button => AutomationProperties.GetName(button) == label + " 열기"));
        var note = await WindowFor(app, w => w.Title.EndsWith(" · 그뚠뎃 메모 위젯", StringComparison.Ordinal));
        note.UpdateLayout();
        var native = Children<NativeMemo>(note).Single();
        var editor = Children<TextBox>(native).Single(input => AutomationProperties.GetName(input) == "메모 내용");
        var noteId = native.NoteId!;
        if (noteId != id.ToString("N") || Children<WebView2>(list).Any() || Children<WebView2>(note).Any() ||
            editor.Text != label + (first ? LegacyBody : UpdatedBody))
            throw new InvalidOperationException("The native editor must display the exact migrated note without a WebView.");
        if (first) editor.Text = body;
        await CaptionClose(note);
        if (new GuestMemoStore(profile).Read()[noteId].Content != body ||
            new WidgetLayoutStore(profile, null).ReadOrUpdate().MemosToRestore(null).Any())
            throw new InvalidOperationException("Caption close must flush the native editor and unregister the guest note.");

        var legacyTodo = new ProPigWindow("이전 빠른 할 일 이관 검사", 350, 470, "이전 빠른 할 일") { ShowActivated = false };
        using var legacy = new DesktopWorkspace(new FirebaseHabits(profile), null, DesktopSurface.Todo, () => { }, () => Task.CompletedTask);
        legacyTodo.Content = legacy;
        legacyTodo.Show();
        var todoCore = await Ready(legacyTodo, profile, "Todo", todoGuest);
        legacyTodo.SetWidgetCollapsed(true);
        await Until(() => Task.FromResult(todoCore.MemoryUsageTargetLevel == CoreWebView2MemoryUsageTargetLevel.Low),
            "Folding Todo must lower its memory target.");
        legacyTodo.SetWidgetCollapsed(false);
        await Until(() => Task.FromResult(todoCore.MemoryUsageTargetLevel == CoreWebView2MemoryUsageTargetLevel.Normal),
            "Expanding Todo restores its active memory target.");
        if (first)
        {
            await InsertText(todoCore, "input[aria-label='할 일 제목']", task);
            await todoCore.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent",
                """{"type":"keyDown","key":"Enter","code":"Enter","text":"\r","unmodifiedText":"\r","windowsVirtualKeyCode":13,"nativeVirtualKeyCode":13}""");
            await todoCore.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent",
                """{"type":"keyUp","key":"Enter","code":"Enter","windowsVirtualKeyCode":13,"nativeVirtualKeyCode":13}""");
        }
        await Until(async () => await todoCore.ExecuteScriptAsync("!!(" + taskInput + ") && !(" + taskInput + ").checked && !(" + taskInput + ").disabled") == "true",
            "The guest task was not committed or was absent after a cold restart.");
        var key = Guid.NewGuid().ToString("N");
        await todoCore.ExecuteScriptAsync($$"""
            (() => {
              const database = indexedDB.open('geuttun-desktop-todos');
              database.onsuccess = () => {
                const db = database.result;
                const first = {{(first ? "true" : "false")}};
                const tx = db.transaction('owners', first ? 'readwrite' : 'readonly');
                const owners = tx.objectStore('owners');
                const get = owners.get('guest');
                let original;
                get.onsuccess = () => {
                  original = get.result;
                  if (first) {
                    original.conflicts.push({ sequence: 0 });
                    owners.put(original, 'guest');
                  }
                };
                tx.oncomplete = () => { window['{{key}}'] = JSON.stringify(original); db.close(); };
              };
            })()
            """);
        string? original = null;
        await Until(async () => (original = JsonSerializer.Deserialize<string?>(
            await todoCore.ExecuteScriptAsync($"window['{key}'] ?? null"))) != null, "Old packaged Todo must commit an IndexedDB journal.");
        var originalPath = Path.Combine(profile, "legacy-todo-source.json");
        if (first) File.WriteAllText(originalPath, original!);
        else if (original != File.ReadAllText(originalPath)) throw new InvalidOperationException("The old Todo journal was changed after migration.");
        using var browser = Process.GetProcessById(checked((int)todoCore.BrowserProcessId));
        var saved = new Evidence(noteId, Environment.ProcessId, browser.Id, browser.StartTime.ToUniversalTime().Ticks);
        File.WriteAllText(Path.Combine(profile, phase + ".json"), JsonSerializer.Serialize(saved));
        legacy.Dispose();
        legacyTodo.Close();

        controller.ActivatePanel("todo");
        var todo = await WindowFor(app, w => w.SurfaceName == "할 일 일정표 전체 보기" && w.Content is ContentControl { Content: NativeTodo });
        await Until(() => Task.FromResult(Children<NativeTodo>(todo).Single().IsReady), "The native guest Todo was not ready.");
        todo.UpdateLayout();
        if (Children<WebView2>(todo).Any() || !Children<CheckBox>(todo).Any(box => AutomationProperties.GetName(box) == task))
            throw new InvalidOperationException("Native Todo must render the actual migrated guest task without a WebView.");
        var todoStore = new TodoStore(profile, null);
        var previous = JsonSerializer.Deserialize<TodoJournal>(original!, TodoStore.WebJson)!;
        if (previous.Tasks.Single().Id != todoStore.Read().Tasks.Single(item => item.Title == task).Id)
            throw new InvalidOperationException("Migration changed the guest task ID.");
        if (todoStore.Read().ExcludedLegacyRows.Single() is not { Key: "conflicts[0]", Value: "{\"sequence\":0}" } ||
            !Children<Expander>(todo).Any(item => item.IsVisible && item.Header is string header && header.Contains("1개")))
            throw new InvalidOperationException("An unreadable guest conflict must remain locally quarantined beside the valid guest task.");
        const string offline = "오프라인에서 WPF로 추가한 할 일";
        if (first)
        {
            Children<TextBox>(todo).Single(input => AutomationProperties.GetName(input) == "할 일 제목").Text = offline;
            Click(Children<Button>(todo).Single(button => Equals(button.Content, "추가")));
        }
        await Until(() => Task.FromResult(todoStore.Read().Tasks.Any(item => item.Title == offline)),
            "The WPF offline task was not saved across restart.");
        await CaptionClose(todo);
        await CaptionClose(list);
        if (File.Exists(Path.Combine(profile, "session.bin"))) throw new InvalidOperationException("Guest phase created an account session.");
        Console.WriteLine($"PASS guest {phase}, native PID {saved.HostId}, WebView2 PID {saved.BrowserId}: memo and task available offline and closed.");
    }
}
