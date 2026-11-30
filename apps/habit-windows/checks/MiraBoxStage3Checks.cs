using System.Diagnostics;
using System.Drawing;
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
        Check(!shared.Contains("syncRevision") && !shared.Contains("monitorId", StringComparison.OrdinalIgnoreCase) &&
            !shared.Contains("monitors") && !shared.Contains(serial), "The shared sample omits local preferences and the switch offer.");
    }

    private static async Task CheckMonitors(string root)
    {
        var store = new PcMiraBoxPreferenceStore(root, "fixture-user");
        var other = new PcMiraBoxPreferenceStore(root, "another-fixture-user");
        Check(!store.Read().SyncDevice && store.Read().MonitorId == null, "New preferences start in local browse and automatic placement mode.");
        var (primary, display) = PcMiraBoxMonitor.LabelDisplays([
            new(new string('2', 32), "FIXTURE_LEFT", "", 22, Bounds: new Rectangle(-1024, 0, 1024, 768)),
            new(new string('1', 32), "FIXTURE_PRIMARY", "", 11, true, new Rectangle(0, 0, 1920, 1080))
        ]) is [var first, var second] ? (first, second) : throw new InvalidOperationException("Expected two displays.");
        Check(primary.Label == "1 · 기본" && display.Label == "2 · 왼쪽", "Labels describe physical positions relative to the primary screen.");
        store.SetMonitor(display.Id);
        store.SetSync(true);
        var reopened = new PcMiraBoxPreferenceStore(root, "fixture-user");
        Check(reopened.Read().SyncDevice && reopened.Read().MonitorId == display.Id && !other.Read().SyncDevice && other.Read().MonitorId == null,
            "Preferences are durable per local account, independent of widget placement.");
        reopened.SetSync(false);
        Check(reopened.Read().MonitorId == display.Id, "Changing synchronization preserves monitor selection.");

        var inventory = new[] { primary, display };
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
        Check((await Press(null)).Contains(primary.Label) && sent.Count == 0 && placed.Count == 1, "Automatic placement falls back to primary without a widget host.");
        Check((await Press(display.Id)).Contains(display.Label) && placed.Count == 2 && placed[1].Item2 == display &&
            placed[1].Item1.ArgumentList.SequenceEqual(["--new-window", "https://example.invalid/fixture"]),
            "Configured placement routes a validated URL in a new window.");
        Check(monitor.Settings(false, null, display.Handle).EffectiveMonitorId == display.Id &&
            monitor.Settings(false, primary.Id, display.Handle).EffectiveMonitorId == primary.Id &&
            monitor.Settings(false, display.Id, primary.Handle).MonitorId == display.Id,
            "A stable selection overrides the widget-host display.");
        confirmed = false;
        Check((await Press(display.Id)).Contains("확인하지 못했습니다") && placed.Count == 3 && sent.Count == 0,
            "Unverified window placement reports status without launching twice.");
        confirmed = true;
        inventory = [primary];
        Check((await Press(display.Id)).Contains(primary.Label) && placed.Count == 4 && reopened.Read().MonitorId == display.Id,
            "A disconnected saved display routes to the fallback while preserving its stable ID.");
        inventory = [];
        Check((await Press(display.Id)).Contains("위치를 확인하지 못했습니다") && sent.Count == 1,
            "No trackable screens leaves Windows placement and a single dispatch.");
        inventory = [display];
        var unsupported = new PcMiraBoxMonitor(() => inventory, _ => null);
        Check((await reader.PressLocalOnMonitor(revision, 0, () => true, _ => false, unsupported, display.Id)).Contains("이 브라우저에서는") &&
            sent.Count == 2, "An unsupported browser falls back to the existing shell handler exactly once.");

        var disconnected = new PcMiraBoxMonitor(() => inventory, _ => executable, (_, _, _) =>
        {
            inventory = [];
            return Task.FromResult(false);
        });
        Check((await reader.PressLocalOnMonitor(revision, 0, () => true, _ => false, disconnected, display.Id)).Contains("열린 창의 위치") &&
            sent.Count == 2, "A display removed after launch reports uncertain placement without relaunching.");
        inventory = [display];
        var edited = new PcMiraBoxMonitor(() => inventory, _ =>
        {
            File.Delete(Path.Combine(root, "config", "StreamDockConfig.ini"));
            return executable;
        }, (_, _, _) => throw new InvalidOperationException("The changed layout must block process start."));
        Check((await reader.PressLocalOnMonitor(revision, 0, () => true, _ => false, edited, display.Id)).Contains("키 배치가 변경") &&
            sent.Count == 2, "Revalidate the deck after resolving monitor and browser and immediately before launch.");

        const string image = @"C:\fixture\Messenger.exe", otherImage = @"D:\fixture\Messenger.exe", group = "ProPig.MiraBox.Fixture";
        Check(PcMiraBoxMonitor.MatchesIdentity(image, null, image, null, () => null, false) &&
            !PcMiraBoxMonitor.MatchesIdentity(image, null, otherImage, null, () => null, false) &&
            PcMiraBoxMonitor.MatchesIdentity(image, group, otherImage, null, () => group, false) &&
            PcMiraBoxMonitor.MatchesIdentity(image, group, otherImage, group, () => null, false) &&
            !PcMiraBoxMonitor.MatchesIdentity(image, group, image, group, () => "Different.Group", true),
            "Full executable paths and explicit window/process groups distinguish lookalikes and unrelated shortcut windows.");
    }

    private static string ProbeTitle(string id, int number) => $"ProPig MiraBox display fixture {id}/{number}";

    internal static void RunMonitorProbe(string id, string mode)
    {
        if (mode == "exit") return;
        if (mode is "delegate" or "delegate-group")
        {
            using var child = Process.Start(Probe(id, mode == "delegate" ? "single" : "group"));
            return;
        }
        if (mode is "reuse" or "browser-reuse")
        {
            var title = ProbeTitle(id, 1);
            var target = FindWindow(null, title);
            if (target != 0)
                PostMessage(target, mode == "reuse" ? 0x8001u : 0x8002u, 0, 0);
            return;
        }
        HabitApp.EnablePerMonitorDpi();
        var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        Window Create(int number)
        {
            var probe = new Window { Title = ProbeTitle(id, number), Width = 420, Height = 180, ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual, Left = 32, Top = 32 };
            probe.Loaded += (_, _) =>
            {
                probe.WindowState = WindowState.Maximized;
                if (mode == "minimized") probe.WindowState = WindowState.Minimized;
            };
            probe.SourceInitialized += (_, _) =>
            {
                var source = (System.Windows.Interop.HwndSource)PresentationSource.FromVisual(probe)!;
                source.AddHook((nint handle, int message, nint wParam, nint lParam, ref bool handled) =>
                {
                    if (message == 0x8001)
                    {
                        probe.Title = ProbeTitle(id + "-activated", number);
                        if (probe.WindowState == WindowState.Minimized) probe.WindowState = WindowState.Maximized;
                        handled = true;
                    }
                    else if (message == 0x8002)
                    {
                        Create(3).Show();
                        handled = true;
                    }
                    return 0;
                });
                if (mode == "group") SetFixtureGroup(source.Handle);
            };
            return probe;
        }
        var window = Create(1);
        if (mode == "multiple") window.Loaded += (_, _) => Create(2).Show();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(40) };
        timer.Tick += (_, _) => { timer.Stop(); window.Close(); };
        timer.Start();
        app.Run(window);
    }

    private static ProcessStartInfo Probe(string token, string mode)
    {
        var launch = new ProcessStartInfo(Environment.ProcessPath!);
        if (Path.GetFileNameWithoutExtension(launch.FileName) == "dotnet")
            launch.ArgumentList.Add(typeof(MiraBoxStage3Checks).Assembly.Location);
        launch.ArgumentList.Add("--mira-stage3-display-probe");
        launch.ArgumentList.Add(token);
        launch.ArgumentList.Add(mode);
        return launch;
    }

    internal static async Task VerifyLiveMonitor()
    {
        HabitApp.EnablePerMonitorDpi();
        var monitor = new PcMiraBoxMonitor();
        var displays = PcMiraBoxMonitor.ReadDisplays();
        uint Dpi(PcMiraBoxMonitor.Display display) => GetDpiForMonitor(display.Handle, 0, out var x, out _) == 0 ? x : 0;
        foreach (var screen in displays) Console.WriteLine($"{screen.Label} {screen.DeviceName} {screen.Bounds} {Dpi(screen)} DPI");
        var target = displays.FirstOrDefault(screen => screen.Bounds.Left < 0) ?? displays.FirstOrDefault(screen => !screen.Primary);
        var primary = displays.Single(screen => screen.Primary);
        Check(target != null, "A primary and a secondary display are required.");
        var id = Guid.NewGuid().ToString("N");
        nint Window(string token, int number = 1) => FindWindow(null, ProbeTitle(token, number));
        string? ScreenOf(nint handle) => handle == 0 ? null : System.Windows.Forms.Screen.FromHandle(handle).DeviceName;
        void UnexpectedStart(ProcessStartInfo _) => throw new InvalidOperationException("Live target disappeared.");
        Task<string> Launch(string token, string mode, string? shortcut = null) => monitor.LaunchOnDisplay(Probe(token, mode),
            "앱", target!.Id, UnexpectedStart, () => true, shortcut: shortcut);
        using var existing = Process.Start(Probe(id, "single"))!;
        var folderRoot = Directory.CreateTempSubdirectory("propig-mirabox-b-").FullName;
        var firstFolder = Directory.CreateDirectory(Path.Combine(folderRoot, "old", "MiraBox folder")).FullName;
        var secondFolder = Directory.CreateDirectory(Path.Combine(folderRoot, "new", "MiraBox folder")).FullName;
        var shortcut = Path.Combine(folderRoot, "MiraBox group.lnk");
        string[] tokens = [id, id + "-delegated", id + "-multiple", id + "-minimized", id + "-activated", id + "-group", id + "-disconnect", id + "-mixed"];
        nint FolderWindow(string folder) => PcMiraBoxMonitor.ExplorerFolders().SingleOrDefault(entry =>
            string.Equals(entry.Value, folder, StringComparison.OrdinalIgnoreCase)).Key;
        async Task<string> OpenFolder(string folder, string display)
        {
            var launch = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"));
            launch.ArgumentList.Add(folder);
            return await monitor.LaunchOnDisplay(launch, "폴더", display, UnexpectedStart, () => true);
        }
        try
        {
            for (var i = 0; i < 40 && !IsZoomed(Window(id)); i++) await Task.Delay(100);
            var primaryDpi = GetDpiForWindow(Window(id));
            Check(IsZoomed(Window(id)) && ScreenOf(Window(id)) == primary.DeviceName, "The fixture starts maximized on the primary display.");
            var observedActivation = 0;
            var unrelated = new PcMiraBoxMonitor(activation: () =>
                (Interlocked.Increment(ref observedActivation) == 1 ? 0 : Window(id), 1));
            var noWindow = await unrelated.LaunchOnDisplay(Probe(id + "-exit", "exit"), "앱", target!.Id, UnexpectedStart, () => true);
            Check(noWindow.Contains("확인하지 못했습니다") && ScreenOf(Window(id)) == primary.DeviceName,
                "A launcher that provides no window must not move an unrelated foreground window of the same executable.");
            var delegated = await Launch(tokens[1], "delegate");
            var delegatedWindow = Window(tokens[1]);
            Check(delegated == $"{target!.Label}에서 창을 확인했습니다." && IsZoomed(delegatedWindow) &&
                ScreenOf(delegatedWindow) == target.DeviceName && ScreenOf(Window(id)) == primary.DeviceName,
                "An exact-path window after launcher exit must move to the target and remain maximized. " + delegated);
            Console.WriteLine($"Verified actual {primary.DeviceName} ({primaryDpi} DPI) → {target.DeviceName} ({GetDpiForWindow(delegatedWindow)} DPI), maximized.");
            Check((await Launch(tokens[2], "multiple")).Contains("여러 후보 창") &&
                ScreenOf(Window(tokens[2])) == primary.DeviceName && ScreenOf(Window(tokens[2], 2)) == primary.DeviceName,
                "Simultaneous windows of the launched process must stay in place.");
            var minimized = await Launch(tokens[3], "minimized");
            Check(minimized == $"{target.Label}에서 창을 확인했습니다." && !IsIconic(Window(tokens[3])) &&
                IsZoomed(Window(tokens[3])) && ScreenOf(Window(tokens[3])) == target.DeviceName,
                "A minimized target that restores maximized is routed with its maximization preserved. " + minimized);
            CreateFixtureShortcut(shortcut);
            Check(PcMiraBoxMonitor.ShortcutAppId(shortcut) == FixtureGroup, "The registered Windows shortcut exposes its own application group.");
            var grouped = await Launch(tokens[5], "delegate-group", shortcut);
            Check(grouped == $"{target.Label}에서 창을 확인했습니다." && ScreenOf(Window(tokens[5])) == target.DeviceName,
                "The shortcut AppUserModelID identifies the grouped window. " + grouped);

            bool disconnected = false;
            var changing = new PcMiraBoxMonitor(() => PcMiraBoxMonitor.ReadDisplays()
                .Where(screen => !disconnected || screen.Id != target.Id).ToArray());
            var fallback = await changing.LaunchOnDisplay(Probe(tokens[6], "single"), "앱", target.Id, UnexpectedStart, () => true,
                () => { disconnected = true; return null; }, hostMonitor: primary.Handle);
            Check(fallback == $"{primary.Label}에서 창을 확인했습니다." && ScreenOf(Window(tokens[6])) == primary.DeviceName,
                "A simulated disconnect after dispatch routes to the actual fallback screen. " + fallback);
            var firstResult = await OpenFolder(firstFolder, primary.Id);
            Check(firstResult == $"{primary.Label}에서 창을 확인했습니다." && ScreenOf(FolderWindow(firstFolder)) == primary.DeviceName,
                "The first isolated Explorer folder opens on the primary screen. " + firstResult);
            var secondResult = await OpenFolder(secondFolder, target.Id);
            Check(secondResult == $"{target.Label}에서 창을 확인했습니다." && ScreenOf(FolderWindow(secondFolder)) == target.DeviceName &&
                ScreenOf(FolderWindow(firstFolder)) == primary.DeviceName,
                "Only the Explorer frame showing the exact requested folder moves, even with the same folder name. " + secondResult);

            if (displays.FirstOrDefault(screen => Dpi(screen) is var dpi && dpi != 0 && dpi != primaryDpi) is { } mixed)
            {
                var result = await monitor.LaunchOnDisplay(Probe(tokens[7], "single"), "앱", mixed.Id, UnexpectedStart, () => true);
                var window = Window(tokens[7]);
                Check(result == $"{mixed.Label}에서 창을 확인했습니다." && ScreenOf(window) == mixed.DeviceName &&
                    GetDpiForWindow(window) == Dpi(mixed), "The mixed-DPI target reports its actual monitor and window DPI. " + result);
                Console.WriteLine($"PASS physical mixed-DPI move {primaryDpi} → {Dpi(mixed)} DPI.");
            }
            else Console.WriteLine("Physical monitors use the same scaling. Mixed DPI is covered by geometry fixtures.");

            // Model the activation edge with the actual observed fixture HWND. Directly taking
            // foreground from the user's desktop would invalidate the no-user-input check.
            var browserReuse = new PcMiraBoxMonitor(activation: () => (Window(id, 3), 1));
            var browserResult = await browserReuse.LaunchOnDisplay(Probe(id, "browser-reuse"), "앱", target.Id, UnexpectedStart, () => true);
            Check(browserResult == $"{target.Label}에서 창을 확인했습니다." &&
                ScreenOf(Window(id, 3)) == target.DeviceName && ScreenOf(Window(id)) == primary.DeviceName,
                "A newly created window in a reused process is routed while its pre-existing window stays put. " + browserResult);
            var messengerReuse = new PcMiraBoxMonitor(activation: () => (Window(tokens[4]), 1));
            var reused = await messengerReuse.LaunchOnDisplay(Probe(id, "reuse"), "앱", target.Id, UnexpectedStart, () => true);
            Check(reused == $"{target.Label}에서 창을 확인했습니다." && ScreenOf(Window(tokens[4])) == target.DeviceName &&
                ScreenOf(Window(id, 3)) == target.DeviceName,
                "An activated existing fixture window is reused after launcher exit. " + reused);
            Console.WriteLine("PASS physical placement for delegated, restored, grouped, and exact Explorer windows; ambiguous windows preserved and simulated disconnect resolved.");
            Console.WriteLine("PASS browser-style process and messenger-style window reuse on physical monitors with fixture activation evidence.");
        }
        finally
        {
            foreach (var handle in tokens.Select(token => Window(token)).Concat([Window(id, 3), Window(tokens[2], 2), FolderWindow(firstFolder), FolderWindow(secondFolder)])
                .Where(handle => handle != 0))
                PostMessage(handle, 0x0010, 0, 0); // WM_CLOSE, targeted only to the uniquely titled fixture windows.
            Directory.Delete(folderRoot, recursive: true);
        }
    }

    private const string FixtureGroup = "ProPig.MiraBox.WindowRoutingFixture";

    private static void CreateFixtureShortcut(string path)
    {
        var shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
        object? shortcut = null;
        try
        {
            shortcut = ((dynamic)shell).CreateShortcut(path);
            ((dynamic)shortcut!).TargetPath = Environment.ProcessPath!;
            ((dynamic)shortcut).Save();
        }
        finally
        {
            if (shortcut != null) Marshal.ReleaseComObject(shortcut);
            Marshal.ReleaseComObject(shell);
        }
        var link = new FixtureShellLink();
        try
        {
            var file = (System.Runtime.InteropServices.ComTypes.IPersistFile)link;
            file.Load(path, 2); // STGM_READWRITE
            WriteFixtureGroup((FixturePropertyStore)link);
            file.Save(path, true);
        }
        finally { Marshal.ReleaseComObject(link); }
    }

    private static void SetFixtureGroup(nint handle)
    {
        var iid = typeof(FixturePropertyStore).GUID;
        Marshal.ThrowExceptionForHR(SHGetPropertyStoreForWindow(handle, ref iid, out var store));
        try { WriteFixtureGroup(store); }
        finally { Marshal.ReleaseComObject(store); }
    }

    private static void WriteFixtureGroup(FixturePropertyStore store)
    {
        var key = new FixturePropertyKey { Format = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), Id = 5 };
        var value = new FixturePropertyValue { Type = 31, Text = Marshal.StringToCoTaskMemUni(FixtureGroup) };
        try { store.SetValue(ref key, ref value); }
        finally { Marshal.FreeCoTaskMem(value.Text); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FixturePropertyKey { public Guid Format; public uint Id; }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct FixturePropertyValue { [FieldOffset(0)] public ushort Type; [FieldOffset(8)] public nint Text; }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    private class FixtureShellLink;

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface FixturePropertyStore
    {
        void GetCount(out uint count);
        void GetAt(uint index, out FixturePropertyKey key);
        void GetValue(ref FixturePropertyKey key, out FixturePropertyValue value);
        void SetValue(ref FixturePropertyKey key, ref FixturePropertyValue value);
    }

    [DllImport("shell32.dll")] private static extern int SHGetPropertyStoreForWindow(nint window, ref Guid iid, out FixturePropertyStore store);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint FindWindow(string? className, string title);
    [DllImport("user32.dll")] private static extern bool IsZoomed(nint window);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint window);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint window);
    [DllImport("user32.dll")] private static extern bool PostMessage(nint window, uint message, nint wParam, nint lParam);
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(nint monitor, int type, out uint x, out uint y);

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
