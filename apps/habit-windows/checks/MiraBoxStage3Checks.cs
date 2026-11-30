using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using ProPig.Habits;

internal static class MiraBoxStage3Checks
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed class Controls : IPcMiraBoxControls
    {
        internal Func<string, Action?>? Profile { get; set; }
        internal Func<int, int, Action?>? Page { get; set; }
        public Action? FindProfile(string title) => Profile?.Invoke(title);
        public Action? FindPage(int number, int count) => Page?.Invoke(number, count);
    }

    internal static async Task Run(string root)
    {
        await CheckSync(root);
        await CheckMonitors(root);
        Console.WriteLine("PASS MiraBox opt-in switching and same-XL read-back, stale/changed/vendor/timeout recovery, local preference isolation and monitor placement fallbacks.");
    }

    private static async Task CheckSync(string root)
    {
        const string serial = "STAGE3_FIXTURE";
        const string source = "alpha", target = "beta";
        var config = Directory.CreateDirectory(Path.Combine(root, "config"));
        var profiles = Directory.CreateDirectory(Path.Combine(root, "profiles"));
        var controls = new Controls();
        bool? online = true;
        var ticks = 0L;
        var observed = new List<string>();
        var actions = new List<ProcessStartInfo>();
        var reader = new PcMiraBoxDevice.Reader(root, actions.Add, local: true, presence: () => online, clock: () => ticks,
            controls: controls);

        void Select(string profile, string owner = serial) => File.WriteAllText(Path.Combine(config.FullName, "StreamDockConfig.ini"),
            $"[StreamDockCurrentDevice]\nDevice=XL\nXL\\SerialNumber={owner}\n[XL{owner}DeviceConfig]\nsdProfileName={profile}\n");
        string ProfileDirectory(string id) => Path.Combine(profiles.FullName, id + ".sdProfile");
        void SaveProfile(string id, string current, string[]? pages = null, string? title = null, string owner = serial) =>
            File.WriteAllText(Path.Combine(Directory.CreateDirectory(ProfileDirectory(id)).FullName, "manifest.json"),
                JsonSerializer.Serialize(new { DeviceUUID = "XL", DeviceSerialNumber = owner, Name = title ?? id,
                    Pages = new { Current = current, Pages = pages ?? ["one", "two"] } }));
        void SavePage(string id, string page, string value = "fixture")
        {
            var dir = Directory.CreateDirectory(Path.Combine(ProfileDirectory(id), "profiles", page + ".sdProfile"));
            var actions = new Dictionary<string, object> { ["0,0"] = new
                { UUID = "com.hotspot.streamdock.system.website", Settings = new { path = "https://example.invalid/" + value, openInBrowser = true } } };
            File.WriteAllText(Path.Combine(dir.FullName, "manifest.json"), JsonSerializer.Serialize(new { Actions = actions }));
        }

        foreach (var id in new[] { source, target })
        {
            SaveProfile(id, "one");
            SavePage(id, "one");
            SavePage(id, "two");
        }
        Select(source);
        var initial = reader.ReadLocal();
        var start = initial.Profiles.Single(item => item.Title == source);
        var destination = initial.Profiles.Single(item => item.Title == target);
        Task<string> Switch(PcLocalMiraBox snapshot, PcLocalMiraProfile profile, int page, Func<bool>? enabled = null) =>
            reader.SyncLocalPage(snapshot.SyncRevision ?? "missing", profile.Id, profile.Pages[page - 1].Id, enabled ?? (() => true));

        Check(await Switch(initial, destination, 2, () => false) == PcMiraBoxDevice.Reader.SyncUnavailable && observed.Count == 0,
            "An unapproved native request cannot touch the controls.");
        reader.BrowseLocalPage(destination.Id, destination.Pages[1].Id);
        var preview = reader.ReadLocal();
        Check(preview.Selected?.PageId == destination.Pages[1].Id && preview.DeviceActive == initial.DeviceActive && preview.LayoutId == null &&
            observed.Count == 0 && actions.Count == 0, "Browse selects local presentation only.");

        controls.Profile = title => () => { observed.Add("profile " + title); Select(title); };
        controls.Page = (number, count) => () => { observed.Add($"page {number}/{count}"); SaveProfile(target, "two"); };
        Check(await Switch(preview, destination, 2) == PcMiraBoxDevice.Reader.SyncConfirmed, "Switch requires profile and page read-back.");
        var switched = reader.ReadLocal();
        Check(switched.Following && switched.DeviceActive == switched.Selected && switched.DeviceActive?.PageId == destination.Pages[1].Id &&
            observed.SequenceEqual(["profile beta", "page 2/2"]) && actions.Count == 0, "Only the requested vendor controls run in order.");
        Check(await Switch(switched, destination, 2) == PcMiraBoxDevice.Reader.SyncConfirmed && observed.Count == 2,
            "A confirmed current page has no vendor side effect.");

        ticks += 16_000;
        var expired = reader.ReadLocal();
        ticks += 15_001;
        Check(await Switch(expired, start, 1) == PcMiraBoxDevice.Reader.SyncChanged && observed.Count == 2,
            "The offer expires even when the selected profile is valid.");
        var wrongDevice = reader.ReadLocal();
        Select(target, "DIFFERENT_DEVICE");
        Check(await Switch(wrongDevice, start, 1) == PcMiraBoxDevice.Reader.SyncChanged && observed.Count == 2,
            "The active device changes before a profile switch.");
        Select(target);
        var lost = reader.ReadLocal();
        online = null;
        Check(await Switch(lost, start, 1) == PcMiraBoxDevice.Reader.SyncChanged && reader.ReadLocal().SyncRevision == null,
            "Only independently confirmed physical presence can produce or use a switch offer.");
        online = true;

        controls.Profile = _ => null;
        Check(await Switch(reader.ReadLocal(), start, 1) == PcMiraBoxDevice.Reader.SyncUnavailable,
            "Missing or ambiguous vendor controls produce actionable recovery.");
        SaveProfile("duplicate", "one", title: source);
        controls.Profile = _ => { observed.Add("unexpected lookup"); return null; };
        Check(await Switch(reader.ReadLocal(), start, 1) == PcMiraBoxDevice.Reader.SyncUnavailable && observed.Count == 2,
            "An ambiguous installed profile cannot be selected by title.");
        SaveProfile("duplicate", "one", title: "wrong owner", owner: "DIFFERENT_DEVICE");

        controls.Page = (_, _) =>
        {
            SavePage(target, "one", "binding-edited");
            return () => observed.Add("unexpected click");
        };
        Check(await Switch(reader.ReadLocal(), destination, 1) == PcMiraBoxDevice.Reader.SyncChanged && observed.Count == 2,
            "Revalidate the destination layout after locating the page control.");
        controls.Page = (_, _) => () => Select(target, "DIFFERENT_DEVICE");
        Check(await Switch(reader.ReadLocal(), destination, 1) == PcMiraBoxDevice.Reader.SyncChanged,
            "Read-back from a different device cannot confirm success.");
        Select(target);
        controls.Page = (_, _) => () => { };
        Check(await Switch(reader.ReadLocal(), destination, 1) == PcMiraBoxDevice.Reader.SyncTimedOut &&
            reader.ReadLocal().DeviceActive?.PageId == destination.Pages[1].Id, "An Invoke without a page change must time out.");

        foreach (var action in new[] { "mira-sync-on", "mira-sync-off", $"mira-sync/{initial.SyncRevision}/{destination.Id}/{destination.Pages[0].Id}", "mira-monitor/default" })
            Check(PcWidgetWindows.FromCommandLine([$"propig-widgets:{action}"]) == null, "New features are limited to the authenticated native widget.");
        var shared = JsonSerializer.Serialize(new PcMiraBoxDevice.Reader(root, actions.Add, presence: () => online).Read(), PcWidgetSampler.Json);
        Check(!shared.Contains("syncRevision") && !shared.Contains("monitorId") && !shared.Contains(serial), "The shared sample omits local preferences and the switch offer.");
    }

    private static async Task CheckMonitors(string root)
    {
        var store = new PcMiraBoxPreferenceStore(root, "fixture-user");
        var other = new PcMiraBoxPreferenceStore(root, "another-fixture-user");
        Check(!store.Read().SyncDevice && store.Read().MonitorId == null, "New preferences start in local browse and Windows placement mode.");
        var display = new PcMiraBoxMonitor.Display(new string('1', 32), "DISPLAY_FIXTURE", "Fixture display");
        store.SetMonitor(display.Id);
        store.SetSync(true);
        var reopened = new PcMiraBoxPreferenceStore(root, "fixture-user");
        Check(reopened.Read().SyncDevice && reopened.Read().MonitorId == display.Id && !other.Read().SyncDevice && other.Read().MonitorId == null,
            "Preferences are durable per local account, independent of widget placement.");
        reopened.SetSync(false);
        Check(reopened.Read().MonitorId == display.Id, "Changing synchronization preserves monitor selection.");

        var inventory = new[] { display };
        var executable = Path.Combine(root, "msedge.exe");
        var sent = new List<ProcessStartInfo>();
        var placed = new List<(ProcessStartInfo, PcMiraBoxMonitor.Display)>();
        var confirmed = true;
        var monitor = new PcMiraBoxMonitor(() => inventory, _ => executable, (request, screen, _) =>
        {
            placed.Add((request, screen));
            return Task.FromResult(confirmed);
        });
        var reader = new PcMiraBoxDevice.Reader(root, sent.Add, local: true, presence: () => true);
        var revision = reader.ReadLocal().LayoutId!.Value;
        Task<string> Press(string? id) => reader.PressLocalOnMonitor(revision, 0, () => true, _ => false, monitor, id);
        Check((await Press(null)).Contains("기본 브라우저") && sent.Count == 1 && placed.Count == 0, "Default placement uses the existing shell action.");
        Check((await Press(display.Id)).Contains(display.Label) && placed is [{ Item2: var selected }] && selected == display &&
            placed[0].Item1.ArgumentList.SequenceEqual(["--new-window", sent[0].FileName]), "Configured placement routes a validated URL in a new window.");
        confirmed = false;
        Check((await Press(display.Id)).Contains("확인하지 못했습니다") && placed.Count == 2 && sent.Count == 1,
            "Unverified window placement reports status without launching twice.");
        inventory = [];
        Check((await Press(display.Id)).Contains("연결이 끊겼습니다") && sent.Count == 2 && reopened.Read().MonitorId == display.Id,
            "Disconnected monitor falls back to default and keeps the selection for reconnection.");
        inventory = [display];
        var unsupported = new PcMiraBoxMonitor(() => inventory, _ => null);
        Check((await reader.PressLocalOnMonitor(revision, 0, () => true, _ => false, unsupported, display.Id)).Contains("지정할 수 없습니다") &&
            sent.Count == 3, "An unsupported browser falls back to the existing shell handler exactly once.");

        var disconnected = new PcMiraBoxMonitor(() => inventory, _ => executable, (_, _, _) =>
        {
            inventory = [];
            return Task.FromResult(false);
        });
        Check((await reader.PressLocalOnMonitor(revision, 0, () => true, _ => false, disconnected, display.Id)).Contains("열린 창의 위치") &&
            sent.Count == 3, "A display removed after launch reports uncertain placement without relaunching.");
        inventory = [display];
        var edited = new PcMiraBoxMonitor(() => inventory, _ =>
        {
            File.Delete(Path.Combine(root, "config", "StreamDockConfig.ini"));
            return executable;
        }, (_, _, _) => throw new InvalidOperationException("The changed layout must block process start."));
        Check((await reader.PressLocalOnMonitor(revision, 0, () => true, _ => false, edited, display.Id)).Contains("키 배치가 변경") &&
            sent.Count == 3, "Revalidate the deck after resolving monitor and browser and immediately before launch.");
    }

    private static string ProbeTitle(string id, int number) => $"ProPig MiraBox display fixture {id}/{number}";

    internal static void RunMonitorProbe(string id, string mode)
    {
        if (mode == "exit") return;
        var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        Window Create(int number)
        {
            var probe = new Window { Title = ProbeTitle(id, number), Width = 420, Height = 180, ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual, Left = 32, Top = 32 };
            probe.Loaded += (_, _) => probe.WindowState = WindowState.Maximized;
            return probe;
        }
        var window = Create(1);
        if (mode == "multiple") window.Loaded += (_, _) => Create(2).Show();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(12) };
        timer.Tick += (_, _) => { timer.Stop(); window.Close(); };
        timer.Start();
        app.Run(window);
    }

    internal static async Task VerifyLiveMonitor()
    {
        var monitor = new PcMiraBoxMonitor();
        var options = monitor.Options();
        Console.WriteLine($"Execution monitor options={options.Length}.");
        var target = options.FirstOrDefault(screen => !screen.Label.Contains("주 모니터"));
        Check(target != null && System.Windows.Forms.Screen.PrimaryScreen is not null, "A primary and a secondary display are required.");
        var primary = System.Windows.Forms.Screen.PrimaryScreen!.DeviceName;
        var id = Guid.NewGuid().ToString("N");
        ProcessStartInfo Probe(string token, string mode)
        {
            var launch = new ProcessStartInfo(Environment.ProcessPath!);
            if (Path.GetFileNameWithoutExtension(launch.FileName) == "dotnet")
                launch.ArgumentList.Add(typeof(MiraBoxStage3Checks).Assembly.Location);
            launch.ArgumentList.Add("--mira-stage3-display-probe");
            launch.ArgumentList.Add(token);
            launch.ArgumentList.Add(mode);
            return launch;
        }
        nint Window(string token, int number = 1) => FindWindow(null, ProbeTitle(token, number));
        string? ScreenOf(nint handle) => handle == 0 ? null : System.Windows.Forms.Screen.FromHandle(handle).DeviceName;
        Task<string> Launch(string token, string mode) => monitor.LaunchOnDisplay(Probe(token, mode), "앱", target!.Id,
            _ => throw new InvalidOperationException("Live target disappeared."), () => true);
        using var existing = Process.Start(Probe(id, "single"))!;
        var newId = id + "-new";
        var multipleId = id + "-multiple";
        try
        {
            for (var i = 0; i < 40 && !IsZoomed(Window(id)); i++) await Task.Delay(100);
            Check(IsZoomed(Window(id)) && ScreenOf(Window(id)) == primary, "The fixture starts maximized on the primary display.");
            Check((await Launch(id + "-exit", "exit")).Contains("확인하지 못했습니다") && ScreenOf(Window(id)) == primary,
                "A launched process that provides no window must not move an existing window of the same executable.");
            var result = await Launch(newId, "single");
            Check(result.Contains(target!.Label) && IsZoomed(Window(newId)) && ScreenOf(Window(newId)) != primary && ScreenOf(Window(id)) == primary,
                "A new window alone must move to the chosen secondary screen and remain maximized. " + result);
            Check((await Launch(multipleId, "multiple")).Contains("확인하지 못했습니다") &&
                ScreenOf(Window(multipleId)) == primary && ScreenOf(Window(multipleId, 2)) == primary &&
                IsZoomed(Window(multipleId)) && IsZoomed(Window(multipleId, 2)),
                "Simultaneous windows of the launched process must stay in place.");
            Console.WriteLine("PASS isolated Windows fixtures: maximized placement on the selected secondary monitor, existing window and simultaneous windows preserved.");
        }
        finally
        {
            foreach (var handle in new[] { Window(id), Window(newId), Window(multipleId) }.Where(handle => handle != 0))
                PostMessage(handle, 0x0010, 0, 0); // WM_CLOSE, targeted only to the uniquely titled fixture windows.
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint FindWindow(string? className, string title);
    [DllImport("user32.dll")] private static extern bool IsZoomed(nint window);
    [DllImport("user32.dll")] private static extern bool PostMessage(nint window, uint message, nint wParam, nint lParam);

    internal static async Task VerifyLiveDeviceReadBack()
    {
        var reader = PcMiraBoxDevice.CreateLocalReader();
        var deck = reader.ReadLocal();
        Check(deck is { Online: true, SyncRevision: not null, DeviceActive: not null }, "Connected XL and current vendor layout are required.");
        var active = deck.DeviceActive!;
        var result = await reader.SyncLocalPage(deck.SyncRevision!, active.ProfileId, active.PageId, () => true);
        Check(result == PcMiraBoxDevice.Reader.SyncConfirmed && reader.ReadLocal().DeviceActive == active, result);
        Console.WriteLine("PASS attached XL identity and unchanged current profile/page confirmed by native sync read-back.");
    }
}
