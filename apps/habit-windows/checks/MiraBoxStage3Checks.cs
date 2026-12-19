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
        CheckWindowsHotkeys(Directory.CreateDirectory(Path.Combine(root, "windows-hotkeys")).FullName);
        await CheckSync(root);
        await CheckMonitors(root);
        await CheckNativeTargets(Directory.CreateDirectory(Path.Combine(root, "native-targets")).FullName);
        Console.WriteLine("PASS MiraBox opt-in switching and same-XL read-back, stale/changed/vendor/timeout recovery, local preference isolation and explicit monitor placement.");
    }

    internal static void CheckWindowsHotkeys(string root)
    {
        var file = Path.Combine(Directory.CreateDirectory(Path.Combine(root, "profiles", "owned.sdProfile")).FullName, "manifest.json");
        var config = Directory.CreateDirectory(Path.Combine(root, "config"));
        File.WriteAllText(Path.Combine(config.FullName, "StreamDockConfig.ini"),
            "[StreamDockCurrentDevice]\nDevice=XL\nXL\\SerialNumber=TEST\n[XLTESTDeviceConfig]\nsdProfileName=owned\n");
        static object Shortcut(int code, bool win = true, bool shift = false, bool ctrl = false, bool sequence = false, bool alt = false)
        {
            object first = new { VKeyCode = code, VKeyCodes = new[] { code }, KeyCmd = win, KeyShift = shift, KeyCtrl = ctrl, KeyOption = alt };
            object second = sequence ? new { VKeyCode = 65, VKeyCodes = new[] { 65 } } : new { VKeyCode = -1, VKeyCodes = Array.Empty<int>() };
            return new { UUID = "com.hotspot.streamdock.system.hotkey", ActionID = Guid.NewGuid().ToString(), Controller = "Keypad",
                Settings = new { Coalesce = true, hotkeyRadioButtonIndex = 0, Hotkeys = new[] { first, second } } };
        }
        var actions = new Dictionary<string, object> {
            ["0,0"] = Shortcut(83), ["1,0"] = Shortcut(76), ["2,0"] = Shortcut(83, sequence: true),
            ["3,0"] = Shortcut(65, win: false, ctrl: true), ["4,0"] = Shortcut(27, win: false, shift: true, ctrl: true),
            ["5,0"] = Shortcut(13, win: false), ["6,0"] = Shortcut(112, win: false, shift: true, ctrl: true, alt: true),
            ["7,0"] = Shortcut(120, win: false, shift: true, ctrl: true, alt: true)
        };
        void Save() => File.WriteAllText(file, JsonSerializer.Serialize(new
            { DeviceUUID = "XL", DeviceSerialNumber = "TEST", Name = "Fixture", Actions = actions }));
        Save();
        var sent = new List<PcMiraBoxHotkey>();
        var reader = new PcMiraBoxDevice.Reader(root, _ => throw new InvalidOperationException("A hotkey tried to start a process."),
            local: true, presence: () => false, runHotkey: key => { sent.Add(key); return key.Name; });
        var initial = reader.ReadLocal();
        Check(initial.Slots.Where(key => key.Mode == "local").Select(key => key.Index).SequenceEqual([0, 4, 5, 6]) &&
            initial.Slots.Single(key => key.Index == 1).Mode == "confirm",
            "Known single chords are local, lock asks for confirmation, and sequences and unknown chords are hardware-only.");
        var revision = initial.LayoutId!.Value;
        Check(reader.PressLocal(revision, 1, () => true, _ => false) == "키 실행을 취소했습니다." && sent.Count == 0,
            "Declining a workstation lock must not dispatch it.");
        Check(reader.PressLocal(revision, 0, () => true, _ => false) == "Win+S" &&
            reader.PressLocal(revision, 4, () => true, _ => false) == "Ctrl+Shift+Esc" &&
            reader.PressLocal(revision, 5, () => true, _ => false) == "Enter" &&
            reader.PressLocal(revision, 6, () => true, _ => false) == "Ctrl+Alt+Shift+F1" &&
            reader.PressLocal(revision, 1, () => true, label => label.Contains("PC 잠금")) == "PC 잠금 (Win+L)" &&
            sent.Count == 5 && sent[2].Target == PcMiraBoxHotkey.Destination.Browser &&
            sent[3].Target == PcMiraBoxHotkey.Destination.Obs && sent[3].InputKeys().SequenceEqual(new ushort[] { 0xa2, 0xa4, 0xa0, 0x70 }) &&
            sent[4].Target == PcMiraBoxHotkey.Destination.WorkstationLock,
            "The virtual deck sends browser, OBS and confirmed lock actions to the intended native destinations.");
        var shared = new PcMiraBoxDevice.Reader(root, _ => throw new InvalidOperationException(), presence: () => true).Read();
        Check(shared?.Slots.All(key => !key.Runnable) == true, "The shared widget must never expose local hotkeys.");
        var readonlyView = new PcMiraBoxDevice.Reader(root, _ => throw new InvalidOperationException(), local: true, presence: () => true).ReadLocal();
        Check(readonlyView.Slots.All(key => key.Mode == "hardware"), "A reader without a shortcut runner must not offer a clickable shortcut.");
        actions["0,0"] = Shortcut(72);
        Save();
        Check(reader.PressLocal(initial.LayoutId.Value, 0, () => true, _ => false) != "Win+H" && sent.Count == 5,
            "A changed binding must not run until its new layout is read.");
        Console.WriteLine("PASS local MiraBox Windows shortcuts, unchanged layout validation, and hardware-only boundaries.");
    }

    private const string SettingsApp = "windows.immersivecontrolpanel_cw5n1h2txyewy!microsoft.windows.immersivecontrolpanel";
    private const string SettingsTarget = @"shell:AppsFolder\" + SettingsApp;
    private const string CalculatorApp = "Microsoft.WindowsCalculator_8wekyb3d8bbwe!App";

    private static async Task CheckNativeTargets(string root)
    {
        var folder = Directory.CreateDirectory(Path.Combine(root, "local folder")).FullName;
        var exe = Path.Combine(root, "fixture program.exe");
        File.Copy(Environment.ProcessPath!, exe);
        var appLink = Path.Combine(root, "program.lnk");
        var folderLink = Path.Combine(root, "folder.lnk");
        var appFolderLink = Path.Combine(root, "settings.lnk");
        var malformed = Path.Combine(root, "malformed.lnk");
        var badType = Path.Combine(root, "program.cmd");
        var explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        File.WriteAllText(malformed, new string('x', 100));
        File.WriteAllText(badType, "fixture");
        File.WriteAllText(Path.Combine(root, "not-an-app.exe"), "fixture");
        CreateFixtureShortcut(appLink, exe, "--label \"two words\" \"\" \"a & b\"", folder, group: true);
        CreateFixtureShortcut(folderLink, folder);
        CreateFixtureShortcut(appFolderLink, explorer, $"\"{SettingsTarget}\"");
        var config = Directory.CreateDirectory(Path.Combine(root, "config"));
        var profile = Directory.CreateDirectory(Path.Combine(root, "profiles", "owned.sdProfile"));
        var configFile = Path.Combine(config.FullName, "StreamDockConfig.ini");
        void Select(string model) => File.WriteAllText(configFile,
            $"[StreamDockCurrentDevice]\nDevice={model}\n{model}\\SerialNumber=TEST\n[{model}TESTDeviceConfig]\nsdProfileName=owned\n");
        const string variable = "PROPIG_MIRABOX_CHECK_TARGET";
        var saved = Environment.GetEnvironmentVariable(variable);
        Environment.SetEnvironmentVariable(variable, root);
        try
        {
            var paths = new[] { "%" + variable + "%/fixture program.exe", exe, appLink, folderLink, folder, Path.GetPathRoot(root)!,
                SettingsTarget, appFolderLink, malformed, badType, @"\\invalid.invalid\share\app.exe", @"ms-settings:display",
                @"shell:AppsFolder\Not.Installed_1234567890123!App", @"relative\missing.exe", Path.Combine(root, "not-an-app.exe"),
                @"shell:AppsFolder\windows.immersivecontrolpanel_cw5n1h2txyewy!NoSuchApp", @"%PROPIG_MIRABOX_UNSET%\app.exe" };
            var actions = paths.Select((path, i) => (Index: $"{i % 8},{i / 8}", Action: (object)new
                { UUID = "com.hotspot.streamdock.system.open", Settings = new { path } })).ToDictionary(row => row.Index, row => row.Action);
            actions["4,3"] = new { UUID = "com.local.mirabox.codex.desktop.open" };
            actions["5,3"] = new { UUID = "com.fixture.unknown.plugin" };
            actions["6,3"] = new { UUID = "com.hotspot.streamdock.system.website",
                States = new[] { new { Title = "  " } }, Settings = new { path = "https://www.example.invalid/hidden?key=fixture", openInBrowser = true } };
            actions["7,3"] = new { UUID = "com.hotspot.streamdock.system.hotkey" };
            void Save(string owner) => File.WriteAllText(Path.Combine(profile.FullName, "manifest.json"),
                JsonSerializer.Serialize(new { DeviceUUID = "XL", DeviceSerialNumber = owner, Name = "Fixture", Actions = actions }));
            Select("XL");
            Save("TEST");
            var starts = new List<ProcessStartInfo>();
            var reader = new PcMiraBoxDevice.Reader(root, starts.Add, local: true, presence: () => true);
            var view = reader.ReadLocal();
            var keys = view.Slots.ToDictionary(key => key.Index);
            Check(Enumerable.Range(0, 6).All(i => keys[i].Mode == "local") && keys[3].Kind == "폴더" && keys[5].Kind == "폴더",
                "A trusted XL supports existing direct, environment, shortcut, folder and drive targets.");
            Check(Enumerable.Range(8, paths.Length - 8).All(i => keys[i].UnavailableReason == "local-target-unavailable") &&
                keys[30].Title == "example.invalid" && new[] { 28, 29, 31 }.All(i => keys[i].UnavailableReason == "physical-only"),
                "Malformed, unsupported, unregistered and remote targets have a reason. Web labels use only the validated host.");
            var shared = new PcMiraBoxDevice.Reader(root, starts.Add, presence: () => true).Read()!;
            Check(shared.Slots.Where(slot => slot.Index is 0 or 1 or 2 or 3 or 6 or 7).All(slot => !slot.Runnable) &&
                !JsonSerializer.Serialize(shared, PcWidgetSampler.Json).Contains("example.invalid") &&
                !JsonSerializer.Serialize(view, PcWidgetSampler.Json).Contains("fixture program.exe"),
                "Broader targets stay out of shared command authority and both snapshot types keep execution details private.");
            var id = view.LayoutId!.Value;
            string Press(int i) => reader.PressLocal(id, i, () => true, _ => throw new InvalidOperationException("Unexpected confirmation."));
            Press(2);
            Check(starts is [var start] && start.FileName == exe && start.WorkingDirectory == folder && !start.UseShellExecute &&
                start.ArgumentList.SequenceEqual(["--label", "two words", "", "a & b"]) &&
                WindowsLaunchTarget.Resolve(appLink)?.AppId == FixtureGroup,
                "The shortcut launches its validated exe with an explicit argv, local working directory and authored window identity.");
            Press(3);
            Check(starts.Last().ArgumentList.SequenceEqual([folder]), "The folder shortcut launches the validated folder rather than the link.");
            if (keys[6].Mode == "local")
            {
                var namespaceLink = Path.Combine(root, "apps folder namespace.lnk");
                CreateAppsFolderShortcut(namespaceLink);
                Check(keys[7].Mode == "local", "A registered AppsFolder app can also be the target of an authored shortcut.");
                Check(WindowsLaunchTarget.Resolve(namespaceLink)?.AppId == SettingsApp, "A native shell-namespace shortcut resolves the exact registered app.");
                Press(6);
                Press(7);
                Check(starts.TakeLast(2).All(info => info.FileName == explorer && !info.UseShellExecute &&
                    info.ArgumentList.SequenceEqual([SettingsTarget])), "Packaged app activation uses only the validated registration.");
            }
            else Console.WriteLine("Windows Settings is not registered for the current fixture account; live package activation is a separate check.");
            var launched = starts.Count;
            Check(await reader.PressLocalOnMonitor(id, 30, () => true, _ => false, new(() => []), null, localOnly: true) ==
                PcMiraBoxDevice.Reader.OnlineRequired && starts.Count == launched, "The WPF path keeps external web offline.");
            CreateFixtureShortcut(appLink, exe, "--changed", folder);
            Check(Press(2) == PcMiraBoxDevice.Reader.LocalTargetChanged && starts.Count == launched, "An edited shortcut cannot run using a displayed revision.");
            id = reader.ReadLocal().LayoutId!.Value;
            var monitor = new PcMiraBoxMonitor(inventory: () => { File.Delete(exe); return []; });
            Check(await reader.PressLocalOnMonitor(id, 1, () => true, _ => false, monitor, null) ==
                PcMiraBoxDevice.Reader.LocalTargetChanged && starts.Count == launched, "The target is rechecked after monitor selection and before dispatch.");
            Check(reader.ReadLocal().Slots.Single(key => key.Index == 1).UnavailableReason == "local-target-unavailable",
                "The disappeared exe now displays its unavailable reason.");
            File.Copy(Environment.ProcessPath!, exe);
            id = reader.ReadLocal().LayoutId!.Value;
            File.Move(exe, Path.Combine(root, "previous-fixture.exe"));
            File.Copy(Environment.ProcessPath!, exe);
            Check(Press(1) == PcMiraBoxDevice.Reader.LocalTargetChanged && starts.Count == launched,
                "A replacement executable at the same path cannot run using the old revision.");
            Save("");
            Check(reader.ReadLocal().Slots.Single(key => key.Index == 1).Mode == "hardware", "Only explicitly owned profiles get the broader authority.");
            Save("TEST");
            id = reader.ReadLocal().LayoutId!.Value;
            Select("Mini");
            Check(Press(1) == PcMiraBoxDevice.Reader.UnsupportedDevice && reader.ReadLocal() is { UnavailableReason: "unsupported-device", Slots.Length: 0 },
                "A selected non-XL has a specific message and no executable keys.");
            Console.WriteLine("PASS MiraBox desktop Windows target identity, explicit shortcut arguments, unavailable reasons and shared/offline boundaries.");
        }
        finally { Environment.SetEnvironmentVariable(variable, saved); }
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
        var (display, primary) = PcMiraBoxMonitor.LabelDisplays([
            new(new string('2', 32), "FIXTURE_LEFT", "", 22, Bounds: new Rectangle(-1024, 0, 1024, 768)),
            new(new string('1', 32), "FIXTURE_PRIMARY", "", 11, true, new Rectangle(0, 0, 1920, 1080))
        ]) is [var first, var second] ? (first, second) : throw new InvalidOperationException("Expected two displays.");
        Check(display.Label == "1 · 왼쪽" && primary.Label == "2 · 기본", "Screen numbers follow desktop coordinates, with directions relative to the primary.");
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
        Check(await Press(display.Id) == PcMiraBoxMonitor.Disconnected && placed.Count == 3 && sent.Count == 0 &&
            reopened.Read().MonitorId == display.Id && monitor.Settings(false, display.Id, primary.Handle).EffectiveMonitorId == null,
            "A disconnected explicit display blocks the launch and preserves the selection for reconnection.");
        inventory = [];
        Check(await Press(display.Id) == PcMiraBoxMonitor.Disconnected && sent.Count == 0,
            "An explicit display is required even when Windows enumerates no trackable screens.");
        Check((await Press(null)).Contains("위치를 확인하지 못했습니다") && sent.Count == 1,
            "Automatic placement still uses a single normal launch if no trackable display exists.");
        inventory = [display, primary];
        var unsupported = new PcMiraBoxMonitor(() => inventory, _ => null);
        Check((await reader.PressLocalOnMonitor(revision, 0, () => true, _ => false, unsupported, display.Id)).Contains("지정한 모니터") &&
            sent.Count == 1, "An unsupported browser cannot silently ignore an explicit display.");
        Check((await reader.PressLocalOnMonitor(revision, 0, () => true, _ => false, unsupported, null)).Contains("기본 브라우저") &&
            sent.Count == 2, "Automatic placement allows one shell launch for an unsupported browser.");

        var disconnected = new PcMiraBoxMonitor(() => inventory, _ => executable, (_, _, _) =>
        {
            inventory = [];
            return Task.FromResult(false);
        });
        Check((await reader.PressLocalOnMonitor(revision, 0, () => true, _ => false, disconnected, display.Id)).Contains("실행 중 선택한 모니터 연결이 끊겼습니다") &&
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
        var page = new Uri("http://127.0.0.1:3002/propig");
        Check(PcMiraBoxMonitor.MatchesBrowserAddress(page, "127.0.0.1:3002/propig", allowElision: true) &&
            !PcMiraBoxMonitor.MatchesBrowserAddress(page, "127.0.0.1:3002/admin", allowElision: true) &&
            !PcMiraBoxMonitor.MatchesBrowserAddress(page, "127.0.0.1:3000/propig", allowElision: true) &&
            !PcMiraBoxMonitor.MatchesBrowserAddress(page, "https://127.0.0.1:3002/propig"),
            "An unfocused browser window can match its exact requested address without matching a different app or route.");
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

    internal static async Task VerifyLiveTargets()
    {
        HabitApp.EnablePerMonitorDpi();
        var token = Guid.NewGuid().ToString("N");
        var root = Directory.CreateTempSubdirectory("propig-mirabox-c-").FullName;
        var config = Directory.CreateDirectory(Path.Combine(root, "config"));
        var profile = Directory.CreateDirectory(Path.Combine(root, "profiles", "owned.sdProfile"));
        var folder = Directory.CreateDirectory(Path.Combine(root, "fixture folder")).FullName;
        var shortcut = Path.Combine(root, "fixture launcher.lnk");
        var target = PcMiraBoxMonitor.ReadDisplays().FirstOrDefault(display => !display.Primary) ?? PcMiraBoxMonitor.ReadDisplays().First();
        var monitor = new PcMiraBoxMonitor();
        var probe = Probe(token, "single");
        var args = string.Join(" ", probe.ArgumentList.Select(argument => $"\"{argument}\""));
        var appWindow = () => FindWindow(null, ProbeTitle(token, 1));
        var folderWindow = () => PcMiraBoxMonitor.ExplorerFolders().SingleOrDefault(item => item.Value == folder).Key;
        var package = new[] { SettingsApp, CalculatorApp }.FirstOrDefault(app =>
            WindowsLaunchTarget.Resolve(@"shell:AppsFolder\" + app) != null && PcMiraBoxMonitor.VisibleAppWindows(app).Length == 0);
        nint packagedWindow = 0;
        try
        {
            CreateFixtureShortcut(shortcut, probe.FileName, args);
            File.WriteAllText(Path.Combine(config.FullName, "StreamDockConfig.ini"),
                "[StreamDockCurrentDevice]\nDevice=XL\nXL\\SerialNumber=TEST\n[XLTESTDeviceConfig]\nsdProfileName=owned\n");
            var actions = new[] { shortcut, folder, @"shell:AppsFolder\" + package }.Select((path, i) => (Index: $"{i},0", Action: new
                { UUID = "com.hotspot.streamdock.system.open", Settings = new { path } })).ToDictionary(row => row.Index, row => row.Action);
            File.WriteAllText(Path.Combine(profile.FullName, "manifest.json"),
                JsonSerializer.Serialize(new { DeviceUUID = "XL", DeviceSerialNumber = "TEST", Name = "Live fixture", Actions = actions }));
            var reader = new PcMiraBoxDevice.Reader(root, _ => throw new InvalidOperationException("A display is required."),
                local: true, presence: () => true, activatePackage: WindowsLaunchTarget.ActivatePackage);
            async Task<string> Press(int index) => await reader.PressLocalOnMonitor(reader.ReadLocal().LayoutId!.Value, index,
                () => true, _ => false, monitor, target.Id);
            var appResult = await Press(0);
            Check(appResult == $"{target.Label}에서 창을 확인했습니다." && appWindow() != 0 &&
                System.Windows.Forms.Screen.FromHandle(appWindow()).DeviceName == target.DeviceName, "The real shortcut app window reached the planned monitor. " + appResult);
            var folderResult = await Press(1);
            Check(folderResult == $"{target.Label}에서 창을 확인했습니다." && folderWindow() != 0 &&
                System.Windows.Forms.Screen.FromHandle(folderWindow()).DeviceName == target.DeviceName, "The real exact Explorer folder reached the planned monitor. " + folderResult);
            Console.WriteLine($"PASS local shortcut and Explorer folder opened on {target.DeviceName}.");
            Check(WindowsLaunchTarget.Resolve(SettingsTarget)?.AppId == SettingsApp, "Windows Settings must resolve to its actual AppsFolder registration.");
            if (package != null)
            {
                var result = await Press(2);
                packagedWindow = PcMiraBoxMonitor.VisibleAppWindows(package).SingleOrDefault();
                Check(packagedWindow != 0, "The packaged app did not open from its exact registration. " + result);
                Check(result == $"{target.Label}에서 창을 확인했습니다." &&
                    System.Windows.Forms.Screen.FromHandle(packagedWindow).DeviceName == target.DeviceName, "The real packaged app reached the planned monitor. " + result);
                Console.WriteLine($"PASS registered {(package == SettingsApp ? "Windows Settings" : "Windows Calculator")} activated and observed on {target.DeviceName}.");
            }
            else Console.WriteLine("No closed, registered Settings or Calculator fixture was available; existing windows stayed in place.");
        }
        finally
        {
            foreach (var window in new[] { packagedWindow, appWindow(), folderWindow() }.Where(window => window != 0))
                PostMessage(window, 0x0010, 0, 0);
            Directory.Delete(root, recursive: true);
        }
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
            CreateFixtureShortcut(shortcut, Environment.ProcessPath!, group: true);
            Check(PcMiraBoxMonitor.ShortcutAppId(shortcut) == FixtureGroup, "The registered Windows shortcut exposes its own application group.");
            var grouped = await Launch(tokens[5], "delegate-group", shortcut);
            Check(grouped == $"{target.Label}에서 창을 확인했습니다." && ScreenOf(Window(tokens[5])) == target.DeviceName,
                "The shortcut AppUserModelID identifies the grouped window. " + grouped);

            bool disconnected = false;
            var changing = new PcMiraBoxMonitor(() => PcMiraBoxMonitor.ReadDisplays()
                .Where(screen => !disconnected || screen.Id != target.Id).ToArray());
            var refused = await changing.LaunchOnDisplay(Probe(tokens[6], "single"), "앱", target.Id, UnexpectedStart, () => true,
                () => { disconnected = true; return null; }, hostMonitor: primary.Handle);
            Check(refused == PcMiraBoxMonitor.Disconnected && Window(tokens[6]) == 0,
                "A simulated disconnect immediately before dispatch does not open a window elsewhere. " + refused);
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

    private static void CreateAppsFolderShortcut(string path)
    {
        Marshal.ThrowExceptionForHR(SHParseDisplayName(SettingsTarget, 0, out var idl, 0, out _));
        var link = new FixtureShellLink();
        try
        {
            ((FixtureShellLinkTarget)link).SetIdList(idl);
            ((System.Runtime.InteropServices.ComTypes.IPersistFile)link).Save(path, true);
        }
        finally
        {
            Marshal.FreeCoTaskMem(idl);
            Marshal.ReleaseComObject(link);
        }
    }

    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface FixtureShellLinkTarget
    {
        void GetPath(nint path, int length, nint data, uint flags);
        void GetIdList(out nint idl);
        void SetIdList(nint idl);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int SHParseDisplayName(string name, nint context, out nint idl, uint attributes, out uint outputAttributes);

    private static void CreateFixtureShortcut(string path, string target, string? arguments = null, string? working = null, bool group = false)
    {
        var shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
        object? shortcut = null;
        try
        {
            shortcut = ((dynamic)shell).CreateShortcut(path);
            ((dynamic)shortcut!).TargetPath = target;
            ((dynamic)shortcut).Arguments = arguments ?? "";
            ((dynamic)shortcut).WorkingDirectory = working ?? "";
            ((dynamic)shortcut).Save();
        }
        finally
        {
            if (shortcut != null) Marshal.ReleaseComObject(shortcut);
            Marshal.ReleaseComObject(shell);
        }
        if (!group) return;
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

    // Explicit local check only. Keep the vendor's current device selected.
    // No preference store, real UI controls, key dispatch or account connection.
    internal static async Task VerifyPairedReadOnly()
    {
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "HotSpot", "StreamDock");
        var controls = new Controls
        {
            Profile = _ => throw new InvalidOperationException("Unexpected profile switch."),
            Page = (_, _) => throw new InvalidOperationException("Unexpected page switch.")
        };
        PcMiraBoxDevice.Reader Create(MiraBoxFamily family) => new(root,
            _ => throw new InvalidOperationException("Unexpected application launch."), local: true,
            controls: controls, family: family);
        var xl = Create(MiraBoxFamily.XL);
        var n4 = Create(MiraBoxFamily.N4);
        var left = xl.ReadLocal();
        var right = n4.ReadLocal();
        static void Validate(PcLocalMiraBox snapshot, string model, int capacity)
        {
            Check(snapshot is { Online: true, HasPage: true, Following: true, DeviceActive: not null } &&
                snapshot.DeviceActive == snapshot.Selected, "Both registered physical decks and their active layouts are required.");
            Check(snapshot.Slots.All(k => k.Index >= 0 && k.Index < capacity) &&
                snapshot.Slots.Select(k => k.Index).Distinct().Count() == snapshot.Slots.Length,
                "Unexpected or duplicate key position.");
            Console.WriteLine($"INFO {model} profiles={snapshot.Profiles.Length} pages={snapshot.Profiles.Sum(p => p.Pages.Length)} " +
                $"keys={snapshot.Slots.Length} titled={snapshot.Slots.Count(k => k.Title != null)} art={snapshot.Slots.Count(k => k.Art != null)}");
        }
        Validate(left, "XL", 32);
        Validate(right, "N4", PcMiraBoxModel.N4Keys + PcMiraBoxModel.N4Knobs);
        Check((left.SyncRevision != null) != (right.SyncRevision != null), "Only the currently selected device may offer sync.");
        bool xlSelected = left.SyncRevision != null;
        var (current, other, active) = xlSelected ? (xl, n4, left) : (n4, xl, right);
        var page = active.DeviceActive!;
        string offer = active.SyncRevision!;
        var rejected = await other.SyncLocalPage(offer, page.ProfileId, page.PageId, () => true);
        Check(rejected == PcMiraBoxDevice.Reader.SyncChanged, "A sync offer crossed device families.");
        var accepted = await current.SyncLocalPage(offer, page.ProfileId, page.PageId, () => true);
        Check(accepted == PcMiraBoxDevice.Reader.SyncConfirmed, "The current device layout could not be confirmed unchanged.");
        static bool Same(PcLocalMiraBox a, PcLocalMiraBox b) => a.DeviceActive == b.DeviceActive && a.Following && b.Following &&
            b.Online == true && a.Slots.Select(k => k.Index).SequenceEqual(b.Slots.Select(k => k.Index));
        Check(Same(left, xl.ReadLocal(false)) && Same(right, n4.ReadLocal(false)), "A layout changed during readback.");
        Console.WriteLine($"PASS two connected MiraBoxes, active {(xlSelected ? "XL" : "N4")} verified, " +
            "cross-device sync rejected, physical UI and key dispatch disabled, both layouts retained.");
    }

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
