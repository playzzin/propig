using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using ProPig.Habits;

internal static partial class WidgetSessionChecks
{
    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint window);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint CreateToolhelp32Snapshot(uint flags, uint processId);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Process32First(nint snapshot, ref ProcessEntry entry);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Process32Next(nint snapshot, ref ProcessEntry entry);
    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(nint handle);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ProcessEntry
    {
        internal uint Size, Usage, ProcessId;
        internal nuint DefaultHeapId;
        internal uint ModuleId, Threads, ParentProcessId;
        internal int BasePriority;
        internal uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] internal string Executable;
    }

    private static uint[] WebViewDescendants(IEnumerable<uint> roots)
    {
        var snapshot = CreateToolhelp32Snapshot(2, 0); // TH32CS_SNAPPROCESS
        if (snapshot == new nint(-1)) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        try
        {
            var children = new Dictionary<uint, List<ProcessEntry>>();
            var entry = new ProcessEntry { Size = (uint)Marshal.SizeOf<ProcessEntry>() };
            if (!Process32First(snapshot, ref entry)) throw new InvalidOperationException("Could not sample the fixture process tree.");
            do
            {
                if (!children.TryGetValue(entry.ParentProcessId, out var siblings)) children[entry.ParentProcessId] = siblings = [];
                siblings.Add(entry);
            } while (Process32Next(snapshot, ref entry));
            var tracked = new HashSet<uint>(roots);
            var web = new List<uint>();
            var pending = new Queue<uint>(tracked);
            while (pending.TryDequeue(out var parent))
            {
                if (!children.TryGetValue(parent, out var processes)) continue;
                foreach (var child in processes)
                {
                    if (!tracked.Add(child.ProcessId)) continue;
                    pending.Enqueue(child.ProcessId);
                    if (child.Executable.Equals("msedgewebview2.exe", StringComparison.OrdinalIgnoreCase)) web.Add(child.ProcessId);
                }
            }
            return web.ToArray();
        }
        finally { CloseHandle(snapshot); }
    }
    private const string ResidentAccountUid = "fixture-resident-account";
    private sealed record ResidentWindow(string Id, string Renderer, double ReadyMs, int[] Bounds, string? Display, uint Dpi);
    private sealed record IdleSample(double Timestamp, int Processes, int WebViewProcesses, double CpuMs,
        long WorkingSetBytes, long PrivateBytes);

    // This file can also build against the baseline. It uses the same application startup and saved-layout paths.
    internal static void RunResidentPerformance(string setup, string directory, string output)
    {
        bool memoOnly = setup is "memo-create" or "memo-restore";
        bool account = setup is "catalog-account-create" or "catalog-account-restore";
        bool restoring = setup is "catalog-restore" or "memo-restore" or "catalog-account-restore";
        Check(account || memoOnly || setup is "catalog-create" or "catalog-restore", "Unknown resident performance setup.");
        var sessionPath = Path.Combine(directory, "session.bin");
        if (account && restoring)
        {
            var saved = ProtectedData.Unprotect(File.ReadAllBytes(sessionPath), null, DataProtectionScope.CurrentUser);
            Check(JsonSerializer.Deserialize<Session>(saved) == new Session(ResidentAccountUid, "unused-fixture"),
                "The account measurement must restore its own synthetic session.");
        }
        else Check(!File.Exists(sessionPath), "Use a disposable profile.");
        Check(Directory.Exists(Path.Combine(AppContext.BaseDirectory, "WidgetWeb")), "Stage the actual packaged editor pages.");
        var layout = new WidgetLayoutStore(directory, null);
        var hasSeparateCalendarAndDock = WidgetEntry.All.Any(entry => entry.Id == "dock");
        var entries = memoOnly ? [WidgetEntry.ById("memo")!] : account
            ? new[] { "habit-daily", "todo", "calendar", "clock", "system", "dock", "market", "geuttun-xl" }
                .Where(id => hasSeparateCalendarAndDock || id is not ("dock" or "calendar"))
                .Select(id => WidgetEntry.ById(id)!).ToArray()
            : WidgetEntry.All.Where(entry => !entry.IsFullScreenTool && entry.CanOpen(null)).ToArray();
        var noteIds = memoOnly ? Enumerable.Range(1, 9).Select(i => $"benchmark-note-{i}").ToArray() : [];
        var windowCount = entries.Length + noteIds.Length;
        Check(windowCount > 0 && entries.Select(entry => entry.Id).Concat(noteIds).Distinct().Count() == windowCount,
            "Each supported resident window needs a distinct identity.");
        if (!restoring)
        {
            Check(!Directory.EnumerateFileSystemEntries(directory).Any(only => Path.GetFileName(only) != ".benchmark-owner"),
                "The create phase requires a fresh profile.");
            layout.ReadOrUpdate(state =>
            {
                foreach (var entry in entries) entry.SetOpen(state, account ? ResidentAccountUid : null, true);
                foreach (var note in noteIds) state.ChangeMemo(null, note, MemoWindowChange.OpenNew);
            });
            if (account) File.WriteAllBytes(sessionPath, ProtectedData.Protect(
                JsonSerializer.SerializeToUtf8Bytes(new Session(ResidentAccountUid, "unused-fixture")), null, DataProtectionScope.CurrentUser));
        }

        using var guard = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { ExclusiveAddressUse = true };
        guard.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        var proxy = "http://" + guard.LocalEndPoint;
        HttpClient.DefaultProxy = new WebProxy(proxy);
        Environment.SetEnvironmentVariable("WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS",
            $"--disable-background-networking --disable-quic --proxy-bypass-list=<-loopback> --proxy-server={proxy}");
        Environment.SetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER", Path.Combine(directory, "WidgetBrowser"));

        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                HabitApp.EnablePerMonitorDpi();
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                app.Resources.MergedDictionaries.Add(new ResourceDictionary
                    { Source = new Uri("pack://application:,,,/ProPig.Habits;component/HabitTheme.xaml") });
                ServeResidentPublicPages();
                var displays = ProPigWindow.WidgetMonitors();
                if (account && !restoring && displays.Count != 0)
                    layout.ReadOrUpdate(state =>
                    {
                        for (var index = 0; index < entries.Length; index++)
                        {
                            var display = displays[index % displays.Count];
                            var offset = 46 + 28 * (index / displays.Count);
                            var placement = state.Placement(entries[index].Id);
                            placement.MonitorAnchor = new(display.Device, offset, offset);
                            placement.Left = display.Work.Left + offset;
                            placement.Top = display.Work.Top + offset;
                        }
                    });
                var elapsed = new Stopwatch();
                var foreground = GetForegroundWindow();
                var ready = new Dictionary<string, ResidentWindow>();
                var browsers = new Dictionary<uint, CoreWebView2Environment>();
                var expected = entries.Select(entry => entry.Id).Concat(noteIds).ToHashSet();
                var controller = new HabitApp(directory, account ? (_, _) => Task.FromResult("fixture-resident-session") : null, widgetCatalog: LegacyWidgetFixtures.Catalog);
                controller.Attach(app, startup: true);
                app.Startup += (_, _) => app.Dispatcher.InvokeAsync(async () =>
                {
                    try
                    {
                        var deadline = TimeSpan.FromSeconds(35);
                        while (ready.Count < expected.Count && elapsed.Elapsed < deadline)
                        {
                            foreach (var window in app.Windows.OfType<ProPigWindow>().Where(window => window != app.MainWindow && window.IsVisible))
                            {
                                var id = entries.FirstOrDefault(entry => entry.Label == window.SurfaceName)?.Id;
                                var nativeContent = (window.Content as ContentControl)?.Content;
                                if (id == null && memoOnly)
                                {
                                    id = nativeContent?.GetType().GetProperty("NoteId",
                                        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.GetValue(nativeContent) as string;
                                }
                                if (id != null && ready.ContainsKey(id)) continue;
                                var web = Visuals<WebView2>(window).SingleOrDefault();
                                var renderer = web == null ? "WPF" : "WPF + WebView2";
                                if (web != null)
                                {
                                    if (!web.IsVisible || web.CoreWebView2 is not { } core) continue;
                                    if (!Path.GetFullPath(core.Environment.UserDataFolder)
                                            .Equals(Path.Combine(directory, "WidgetBrowser"), StringComparison.OrdinalIgnoreCase))
                                        throw new InvalidOperationException("A browser escaped the isolated profile.");
                                    browsers[core.BrowserProcessId] = core.Environment;
                                    if (id == null && memoOnly) id = System.Web.HttpUtility.ParseQueryString(new Uri(core.Source).Query)["note"];
                                    string? condition = id switch
                                    {
                                        "memo" or "memo-workspace" => "!!document.querySelector('[data-memo-heading]') && !!Array.from(document.querySelectorAll('button')).find(b=>b.textContent.trim()==='새 메모'&&!b.disabled)",
                                        "todo" or "todo-planner" => "!!document.querySelector('form[aria-label=\"오늘 할 일 추가\"] input:not(:disabled)')",
                                        "calendar" or "market" => "!!document.querySelector('[data-resident-fixture]')",
                                        "habit-daily" => "window.residentWorkspaceReady === true",
                                        _ when id != null && noteIds.Contains(id) => "!!document.querySelector('textarea[data-memo-editor]')",
                                        _ => null
                                    };
                                    if (condition == null || await core.ExecuteScriptAsync(condition).WaitAsync(TimeSpan.FromSeconds(3)) != "true")
                                        continue;
                                }
                                else if ((id is "memo" or "memo-workspace" or "market" || id != null && noteIds.Contains(id)) &&
                                    nativeContent?.GetType().GetProperty("IsReady",
                                        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.GetValue(nativeContent) is not true)
                                    continue;
                                var handle = new WindowInteropHelper(window).Handle;
                                if (id == null || !expected.Contains(id) || ready.ContainsKey(id) || !GetWindowRect(handle, out var bounds)) continue;
                                ready[id] = new(id, renderer, elapsed.Elapsed.TotalMilliseconds,
                                    [bounds.Left, bounds.Top, bounds.Right - bounds.Left, bounds.Bottom - bounds.Top],
                                    displays.FirstOrDefault(display => display.Handle == ProPigWindow.GetMonitor(window))?.Device,
                                    GetDpiForWindow(handle));
                            }
                            if (ready.Count < expected.Count) await Task.Delay(35);
                        }
                        Check(ready.Count == expected.Count, "No complete measurement. Ready windows: " + string.Join(", ", ready.Keys));
                        var unchanged = GetForegroundWindow() == foreground;
                        var noWidgetHasFocus = !app.Windows.OfType<ProPigWindow>().Any(window => window.IsActive);
                        var ordered = ready.Values.OrderBy(window => window.Id).ToArray();
                        if (restoring)
                        {
                            var first = JsonSerializer.Deserialize<ResidentWindow[]>(File.ReadAllText(Path.Combine(directory, "benchmark-bounds.json")))!;
                            Check(first.Length == ordered.Length && first.Zip(ordered).All(pair =>
                                pair.First.Id == pair.Second.Id && pair.First.Bounds.SequenceEqual(pair.Second.Bounds) &&
                                pair.First.Display == pair.Second.Display && pair.First.Dpi == pair.Second.Dpi),
                                "The same widget rectangles must restore on their original displays and DPI.");
                        }
                        else File.WriteAllText(Path.Combine(directory, "benchmark-bounds.json"), JsonSerializer.Serialize(ordered));

                        await Task.Delay(5000);
                        var samples = new List<IdleSample>();
                        using var host = Process.GetCurrentProcess();
                        var observed = new Dictionary<(int Pid, long Start), double>();
                        double exitedCpu = 0;
                        for (int count = 0; count <= 8; count++)
                        {
                            host.Refresh();
                            long workingSet = host.WorkingSet64, privateBytes = host.PrivateMemorySize64;
                            var current = new HashSet<(int Pid, long Start)>();
                            var processIds = browsers.Keys.Concat(WebViewDescendants(browsers.Keys.Append((uint)host.Id)))
                                .Concat(browsers.Values.Distinct()
                                .SelectMany(environment => environment.GetProcessInfos().Select(info => (uint)info.ProcessId))).Distinct();
                            int web = 0;
                            foreach (var pid in processIds)
                            {
                                try
                                {
                                    using var process = Process.GetProcessById(checked((int)pid));
                                    if (!process.ProcessName.Equals("msedgewebview2", StringComparison.OrdinalIgnoreCase)) continue;
                                    var key = (process.Id, process.StartTime.ToUniversalTime().Ticks);
                                    if (key.Item2 < host.StartTime.ToUniversalTime().Ticks) continue;
                                    observed[key] = process.TotalProcessorTime.TotalMilliseconds;
                                    current.Add(key);
                                    workingSet += process.WorkingSet64;
                                    privateBytes += process.PrivateMemorySize64;
                                    web++;
                                }
                                catch (Exception error) when (error is ArgumentException or InvalidOperationException) { }
                            }
                            foreach (var key in observed.Keys.Where(key => !current.Contains(key)).ToArray())
                            {
                                exitedCpu += observed[key];
                                observed.Remove(key);
                            }
                            samples.Add(new(elapsed.Elapsed.TotalMilliseconds, 1 + web, web,
                                host.TotalProcessorTime.TotalMilliseconds + observed.Values.Sum() + exitedCpu, workingSet, privateBytes));
                            if (count < 8) await Task.Delay(1000);
                        }
                        Check(browsers.Count != 0 || samples.All(sample => sample.WebViewProcesses == 0),
                            "A native-only setup unexpectedly created a WebView2 child process.");
                        File.WriteAllText(output, JsonSerializer.Serialize(new
                        {
                            Setup = setup, HostPid = host.Id, ReadyMs = ordered.Max(window => window.ReadyMs), Windows = ordered,
                            Displays = displays.Select(display => new { display.Device, display.Scale, Work = display.WorkPixels.ToString() }),
                            MixedDisplayDpi = displays.Select(display => display.Scale).Distinct().Count() > 1,
                            FocusUnchanged = unchanged, NoWidgetActive = noWidgetHasFocus, LayoutRestored = restoring,
                            BrowserRoots = browsers.Keys.ToArray(), Samples = samples,
                            AverageCpuPercentOfOneCore = (samples[^1].CpuMs - samples[0].CpuMs) /
                                (samples[^1].Timestamp - samples[0].Timestamp) * 100,
                            AverageWorkingSetMiB = samples.Average(item => item.WorkingSetBytes) / 1048576,
                            AveragePrivateMiB = samples.Average(item => item.PrivateBytes) / 1048576,
                        }, new JsonSerializerOptions { WriteIndented = true }));
                        Console.WriteLine($"PASS {setup}, PID {host.Id}: {windowCount} ready, {browsers.Count} browser root(s), focus unchanged={unchanged}.");
                    }
                    catch (Exception error) { failure = error; }
                    finally { app.Shutdown(); }
                }, DispatcherPriority.ApplicationIdle);
                elapsed.Start();
                app.Run();
            }
            catch (Exception error) { failure = error; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private static void ServeResidentPublicPages()
    {
        EventManager.RegisterClassHandler(typeof(WebView2), FrameworkElement.LoadedEvent, new RoutedEventHandler((sender, _) =>
        {
            var view = (WebView2)sender;
            if (Window.GetWindow(view) is not ProPigWindow { SurfaceName: "달력" or "국내 증시" or "증시·코인" or "습관 트래커" } window) return;
            var uri = window.SurfaceName switch
            {
                "달력" => FirebaseHabits.WebOrigin + "/propig/desktop/pc-widgets?public=calendar",
                "습관 트래커" => FirebaseHabits.WebOrigin + "/propig/desktop/menu?widget=habit-daily",
                "증시·코인" => "https://m.stock.naver.com/domestic/home/capitalization/total?domesticStockExchange=KRX",
                _ => FirebaseHabits.WebOrigin + "/propig/desktop/market",
            };
            view.CoreWebView2InitializationCompleted += (_, initialization) =>
            {
                if (!initialization.IsSuccess) return;
                var core = view.CoreWebView2;
                var filter = new Uri(uri).GetLeftPart(UriPartial.Authority) + "/*";
                core.AddWebResourceRequestedFilter(filter, CoreWebView2WebResourceContext.Document);
                core.WebResourceRequested += (_, request) =>
                {
                    if (request.Request.Uri != uri) return;
                    var html = "<!doctype html><meta charset=utf-8><main data-resident-fixture>Offline timing fixture</main>";
                    if (window.SurfaceName == "습관 트래커") html += """
                        <script>
                        const requestId = crypto.randomUUID();
                        chrome.webview.addEventListener('message', ({data}) => {
                            if (data.type !== 'workspace-session' || data.requestId !== requestId) return;
                            window.residentWorkspaceReady = true;
                            chrome.webview.postMessage({type:'workspace-connected', version:1, requestId});
                        });
                        chrome.webview.postMessage({type:'workspace-ready', version:1, requestId});
                        </script>
                        """;
                    request.Response = core.Environment.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes(html)),
                        200, "OK", "Content-Type: text/html; charset=utf-8\r\nCache-Control: no-store");
                };
            };
        }));
    }
}
