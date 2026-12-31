using System.Diagnostics;
using System.Text;
using System.Text.Json;
using ProPig.Habits;

if (DeckProductChecks.TryRun(args)) return;
if (GeuttunProfileRecoveryChecks.TryRun(args)) return;
if (DeckProductUsageChecks.TryRun(args)) return;
if (DeckLifecycleChecks.TryRun(args)) return;
if (LauncherProductChecks.TryRun(args)) return;
if (QuickLauncherChecks.TryProduct(args)) return;
if (GeuttunShelfChecks.TryRun(args)) return;
if (LauncherFeatureChecks.TryRun(args)) return;
if (QuickLauncherChecks.TryRunStability(args)) return;
if (QuickLauncherChecks.TryRun(args)) return;
if (QuickLauncherFrameChecks.TryRun(args)) return;
if (WidgetChromePolishChecks.TryRun(args)) return;
if (WidgetCatalogComfortChecks.TryRun(args)) return;
if (NativeMarketFlowChecks.TryRun(args)) return;
if (WorkspaceQuickToolsChecks.TryRun(args)) return;
if (WidgetManagerNavigationChecks.TryRun(args)) return;
if (NativeInformationChecks.TryRun(args)) return;
if (ProductivityWidgetChecks.TryRun(args)) return;
if (XLStartScreenChecks.TryRun(args)) return;
if (GeuttunDeckInspectorChecks.TryRun(args)) return;
if (GeuttunDeckGroupChecks.TryRun(args)) return;
if (GeuttunDeckArtworkCompatibilityChecks.TryRun(args)) return;
if (WidgetSessionChecks.TryRunXLSettings(args)) return;
if (GeuttunDeckCatalogDragChecks.TryRun(args)) return;
if (GeuttunDeckMonitorChecks.TryRun(args)) return;
if (GeuttunDeckHistoryChecks.TryRun(args)) return;
if (GeuttunDeckSelectionChecks.TryRun(args)) return;
if (GeuttunDeckLiveChecks.TryRun(args)) return;
if (GeuttunDeckLiveFaceChecks.TryRun(args)) return;
if (GeuttunDeckLiveRecordChecks.TryRun(args)) return;
if (GeuttunDeckBackgroundChecks.TryRun(args)) return;
if (GeuttunXLRemoteChecks.TryRun(args)) return;
if (GeuttunDeckKeyLogicChecks.Run(args)) return;
if (GeuttunDeckPressLogicChecks.Run(args)) return;
if (GeuttunDeckSignalChecks.TryRun(args)) return;
if (GeuttunDeckSkydiveViewChecks.TryRun(args)) return;
if (GeuttunDeckAudioKeysChecks.Run(args)) return;
if (GeuttunDeckActionsChecks.TryRun(args)) return;
if (GeuttunDeckAutoProfilesChecks.TryRun(args)) return;
if (args is ["--xl-editor-flow"] or ["--xl-editor-flow-child", "grid" or "navigation" or "editing"])
{
    if (args.Length == 2) DesktopLayerChecks.RunSta(() => GeuttunDeckEditorFlowChecks.RunPart(args[1]));
    else GeuttunDeckEditorFlowChecks.Run();
    return;
}
if (args is ["--xl-registration-view" or "--xl-registration-view-child" or "--xl-shortcut-view" or "--xl-shortcut-view-child"])
{
    Action<bool> run = args[0].StartsWith("--xl-shortcut", StringComparison.Ordinal) ? GeuttunDeckShortcutViewChecks.Run : GeuttunDeckRegistrationViewChecks.Run;
    if (args[0].EndsWith("-child", StringComparison.Ordinal)) DesktopLayerChecks.RunSta(() => run(true)); else run(false);
    return;
}

static async Task CheckMiraBoxFixtures(string directory)
{
    CheckLayout(directory);
    await MiraBoxN4Checks.Run(Directory.CreateDirectory(Path.Combine(directory, "n4")).FullName);
    CheckLocalDeck(Directory.CreateDirectory(Path.Combine(directory, "local")).FullName);
    CheckMiraBrowsing(Directory.CreateDirectory(Path.Combine(directory, "mira-browsing")).FullName);
    await MiraBoxStage3Checks.Run(Directory.CreateDirectory(Path.Combine(directory, "mira-stage3")).FullName);
    await MiraBoxSpecialChecks.Run(Directory.CreateDirectory(Path.Combine(directory, "mira-special")).FullName);
}

if (args is ["--mirabox-fixtures"])
{
    var miraFixture = Directory.CreateTempSubdirectory("propig-mirabox-");
    try { await CheckMiraBoxFixtures(miraFixture.FullName); }
    finally { miraFixture.Delete(recursive: true); }
    return;
}

if (args is ["--mirabox-hotkeys"])
{
    var shortcutFixture = Directory.CreateTempSubdirectory("mirabox-shortcut-");
    try { MiraBoxStage3Checks.CheckWindowsHotkeys(shortcutFixture.FullName); }
    finally { shortcutFixture.Delete(recursive: true); }
    return;
}

if (args is ["--widget-interactions-isolated", var interactionPhase, var interactionProfile])
{
    WidgetInteractionChecks.RunIsolated(interactionPhase, interactionProfile);
    return;
}
if (args is ["--widget-interactions"])
{
    WidgetInteractionChecks.Run();
    return;
}
if (args is ["--widget-interaction-webview"])
{
    WidgetInteractionChecks.RunWebViewProbe();
    return;
}
if (args is ["--widget-placement-isolated"])
{
    DesktopLayerChecks.RunOnFixtureDesktop("--widget-placement-live");
    return;
}
if (args is ["--widget-layout-presets"])
{
    WidgetPlacementChecks.Run();
    WidgetSessionChecks.CheckSavedLayouts();
    return;
}

if (args is ["--widget-theme-isolated", var themePhase, var themeProfile])
{
    WidgetThemeChecks.RunIsolated(themePhase, themeProfile);
    return;
}
if (args is ["--widget-themes"] or ["--widget-themes", _])
{
    WidgetThemeChecks.Run(args.Length == 2 ? args[1] : null);
    return;
}

static void Check(bool condition, string description)
{
    if (!condition) throw new InvalidOperationException(description);
}

static void CheckLayout(string root)
{
    var requests = new List<ProcessStartInfo>();
    var reader = new PcMiraBoxDevice.Reader(root, requests.Add);
    Check(reader.Read() == null, "An empty user profile must work without a deck.");
    var config = Directory.CreateDirectory(Path.Combine(root, "config"));
    var profile = Directory.CreateDirectory(Path.Combine(root, "profiles", "PRIMARY.sdProfile"));
    File.WriteAllText(Path.Combine(config.FullName, "StreamDockConfig.ini"),
        "[StreamDockCurrentDevice]\nDevice=XL\nXL\\SerialNumber=DEMO\n[XLDEMODeviceConfig]\nsdProfileName=PRIMARY.sdProfile\n");
    void Save(string url)
    {
        var actions = new Dictionary<string, object>
        {
            ["0,0"] = new { UUID = "com.hotspot.streamdock.system.website", ActionID = "1", Settings = new { path = url, browser = "", openInBrowser = true } },
            ["1,0"] = new { UUID = "com.hotspot.streamdock.system.hotkey", ActionID = "2", Settings = new { } },
        };
        File.WriteAllText(Path.Combine(profile.FullName, "manifest.json"), JsonSerializer.Serialize(new { DeviceUUID = "XL", DeviceSerialNumber = "DEMO", Actions = actions }));
    }
    Save("https://example.com/");
    var state = reader.Read();
    Check(state?.LayoutId is > 0 && state.Slots.Length == 2, "Read the selected profile without an exporter.");
    var layout = state!.LayoutId!.Value;
    Check(state.Slots[0].Runnable && !state.Slots[1].Runnable, "Only locally supported keys can run.");
    reader.Press(layout, 1);
    Check(requests.Count == 0, "Vendor-only keys must remain on the physical deck.");
    reader.Press(layout, 0);
    Check(requests.Count == 1 && requests[0].FileName == "https://example.com/", "Dispatch the expected URL through the mock launcher.");
    Save("https://example.org/");
    reader.Press(layout, 0);
    Check(requests.Count == 1, "Reject a changed layout, even if label and position are identical.");
    var next = reader.Read();
    Check(next?.LayoutId != layout, "Changing a target must invalidate all old key links.");
    Check(!JsonSerializer.Serialize(next).Contains("example.org", StringComparison.Ordinal), "Published snapshots contain no private targets.");
}

static void CheckLocalDeck(string root)
{
    var requests = new List<ProcessStartInfo>();
    bool? online = true;
    long ticks = 100;
    var reader = new PcMiraBoxDevice.Reader(root, requests.Add, local: true, presence: () => online, clock: () => ticks);
    Check(reader.ReadLocal() is { HasPage: false, Slots.Length: 0, LayoutId: null }, "An unconfigured deck has no actionable page.");
    var config = Directory.CreateDirectory(Path.Combine(root, "config"));
    var profile = Directory.CreateDirectory(Path.Combine(root, "profiles", "demo.sdProfile"));
    var page = Directory.CreateDirectory(Path.Combine(profile.FullName, "profiles", "page.sdProfile"));
    var pageImages = Directory.CreateDirectory(Path.Combine(page.FullName, "Images"));
    var profileImages = Directory.CreateDirectory(Path.Combine(profile.FullName, "Images"));
    using (var icon = new System.Drawing.Bitmap(2, 3))
    {
        icon.SetPixel(0, 0, System.Drawing.Color.Blue);
        icon.Save(Path.Combine(pageImages.FullName, "page.png"), System.Drawing.Imaging.ImageFormat.Png);
        icon.Save(Path.Combine(profileImages.FullName, "root.png"), System.Drawing.Imaging.ImageFormat.Png);
        icon.Save(Path.Combine(root, "outside.png"), System.Drawing.Imaging.ImageFormat.Png);
    }
    File.WriteAllText(Path.Combine(pageImages.FullName, "corrupt.png"), "invalid PNG");
    using (var ico = File.Create(Path.Combine(pageImages.FullName, "fixture.ico")))
        System.Drawing.SystemIcons.Application.Save(ico);
    void WriteDevice(string serial) => File.WriteAllText(Path.Combine(config.FullName, "StreamDockConfig.ini"),
        $"[StreamDockCurrentDevice]\nDevice=XL\nXL\\SerialNumber={serial}\n[XL{serial}DeviceConfig]\nsdProfileName=demo.sdProfile\n");
    void WriteProfile(string current) => File.WriteAllText(Path.Combine(profile.FullName, "manifest.json"),
        JsonSerializer.Serialize(new
        {
            DeviceUUID = "XL", DeviceSerialNumber = "FIXTURE", Name = "로컬 테스트 프로필",
            Pages = new { Current = current, Pages = new[] { "demo", "page" } }, Actions = new { }
        }));
    void WritePage(string url, string inactiveTitle = "Unused")
    {
        var actions = new Dictionary<string, object>
        {
            ["7,0"] = new { UUID = "com.hotspot.streamdock.system.website", ActionID = "1", State = "1",
                States = new[] { new { Title = inactiveTitle, Image = "" }, new { Title = "테스트 링크\n제목", Image = "page.png" } },
                Settings = new { path = url, browser = "", openInBrowser = true } },
            ["0,1"] = new { UUID = "com.hotspot.streamdock.system.open", ActionID = "2",
                States = new[] { new { Title = "테스트 폴더", Image = "root.png" } }, Settings = new { path = root } },
            ["5,2"] = new { UUID = "com.hotspot.streamdock.system.hotkey", ActionID = "3",
                States = new[] { new { Title = "물리 단축키", Image = "../../../../../outside.png" } } },
            ["6,3"] = new { UUID = "com.local.mirabox.github.notifications", ActionID = "4",
                States = new[] { new { Title = "테스트 알림", Image = "corrupt.png" } } },
            ["7,3"] = new { UUID = "com.hotspot.streamdock.system.open",
                States = new[] { new { Title = "테스트 앱", Image = "" } },
                Settings = new { path = Path.Combine(Environment.SystemDirectory, "notepad.exe") } },
            ["1,2"] = new { UUID = "com.hotspot.streamdock.system.open", Settings = new { path = Path.Combine(root, "outside.exe") },
                States = new[] { new { Title = "허용되지 않은 앱", Image = "fixture.ico" } } }
        };
        File.WriteAllText(Path.Combine(page.FullName, "manifest.json"), JsonSerializer.Serialize(new { Actions = actions }));
    }
    File.WriteAllText(Path.Combine(root, "outside.exe"), "fixture only");
    WriteDevice("FIXTURE");
    WriteProfile("page");
    WritePage("https://example.test/?value=private-fixture");
    var local = reader.ReadLocal();
    Check(local is { HasPage: true, Online: true, ProfileTitle: "로컬 테스트 프로필" } && local.LayoutId is > 0,
        "Use the selected child page and its profile title.");
    var slots = local.Slots.ToDictionary(slot => slot.Index);
    Check(slots[7] is { Mode: "local", Kind: "웹", Title: "테스트 링크 제목", Art: not null } &&
        slots[8] is { Mode: "local", Kind: "폴더", Title: "테스트 폴더", Art: not null },
        "Use column,row and read the active state, with art on the page and in the profile root.");
    Check(Convert.FromBase64String(slots[7].Art!).AsSpan().StartsWith(new byte[] { 137, 80, 78, 71 }) &&
        slots[21] is { Mode: "hardware", Title: "물리 단축키", Art: null } &&
        slots[30] is { Mode: "hardware", Art: null, Title: null } && slots[17] is { Mode: "hardware", Art: not null },
        "Only decoded profile-owned art is sent. Unsupported destinations stay on the hardware.");
    var native = JsonSerializer.Serialize(local, PcWidgetSampler.Json);
    var shared = JsonSerializer.Serialize(new PcMiraBoxDevice.Reader(root, requests.Add, presence: () => online).Read(), PcWidgetSampler.Json);
    Check(!native.Contains("private-fixture") && !native.Contains("outside.exe") && !native.Contains("FIXTURE") &&
        !shared.Contains("title", StringComparison.OrdinalIgnoreCase) && !shared.Contains("\"art\"") && !shared.Contains("private-fixture"),
        "The local response has no launch details and the shared response has no presentation data.");
    var id = local.LayoutId!.Value;
    var approvals = 0;
    string Run(int index, bool connected = true, bool approve = false) =>
        reader.PressLocal(id, index, () => connected, _ => { approvals++; return approve; });
    Run(7, connected: false);
    Run(21);
    Run(17);
    Run(7);
    Run(8);
    Check(requests.Count == 2 && requests[0].FileName == "https://example.test/?value=private-fixture" &&
        requests[1].ArgumentList.Single() == root && approvals == 0, "Only the allowed local website and folder run without approval.");
    if (File.Exists(Path.Combine(Environment.SystemDirectory, "notepad.exe")))
    {
        Run(31);
        Check(requests.Last().FileName == Path.Combine(Environment.SystemDirectory, "notepad.exe") && approvals == 0,
            "An allowlisted Windows app runs through the fixture launcher.");
    }
    Check(reader.ReadLocal(includeArt: false).Slots.All(slot => slot.Art == null), "The native key list needs no image decoding.");
    var offlineCount = requests.Count;
    var monitor = new PcMiraBoxMonitor(() => []);
    foreach (var index in new[] { 7, 30 })
        reader.PressLocalOnMonitor(id, index, () => true, _ => throw new InvalidOperationException("Offline web keys cannot request approval."),
            monitor, null, localOnly: true).GetAwaiter().GetResult();
    Check(requests.Count == offlineCount, "Offline MiraBox must reject fixed or configured web targets before dispatch.");
    reader.PressLocalOnMonitor(id, 8, () => true, _ => false, monitor, null, localOnly: true).GetAwaiter().GetResult();
    Check(requests.Count == offlineCount + 1 && requests.Last().ArgumentList.Single() == root,
        "A local folder action can run with the current layout and account.");
    var count = requests.Count;
    Run(30, approve: true);
    Check(requests.Count == count && approvals == 0, "A local reader without plugin authorization leaves GitHub on the device.");

    var sharedReader = new PcMiraBoxDevice.Reader(root, requests.Add, presence: () => online, clock: () => ticks);
    var sharedLayout = sharedReader.Read()!.LayoutId!.Value;
    sharedReader.PressConfirmed(sharedLayout, 7, () => true, _ => { ticks += 16_000; return true; });
    Check(requests.Count == ++count, "An approved shared request also revalidates after the prompt exceeds 15 seconds.");
    sharedLayout = sharedReader.Read()!.LayoutId!.Value;
    sharedReader.PressConfirmed(sharedLayout, 7, () => true, _ =>
    {
        WritePage("https://example.test/?value=private-fixture", "Changed shared key binding");
        return true;
    });
    Check(requests.Count == count, "The web confirmation cannot authorize an edited binding even if the resolved destination is unchanged.");
    WritePage("https://example.test/?value=private-fixture");
    id = reader.ReadLocal().LayoutId!.Value;
    WritePage("https://example.test/?value=private-fixture", "Binding changed");
    Run(7);
    Check(requests.Count == count, "A changed binding invalidates the local revision even when its resolved command matches.");
    id = reader.ReadLocal().LayoutId!.Value;
    WriteDevice("DIFFERENT");
    Run(7);
    Check(requests.Count == count, "A changed selected device invalidates the local revision.");
    WriteDevice("FIXTURE");
    id = reader.ReadLocal().LayoutId!.Value;
    ticks += 15_001;
    Run(7);
    Check(requests.Count == ++count, "An older local layout still launches after its device and binding are revalidated.");
    WritePage("https://example.test/?value=private-fixture", "Binding changed after the last observation");
    Run(7);
    Check(requests.Count == count, "An older layout cannot launch after the binding changes.");
    id = reader.ReadLocal().LayoutId!.Value;
    online = null;
    Run(7);
    online = false;
    Run(7);
    Check(requests.Count == count + 2 && reader.ReadLocal() is { HasPage: true, Online: false, LayoutId: > 0 },
        "Known local profiles continue to launch in virtual mode with unknown or disconnected USB hardware.");
}

static void CheckMiraBrowsing(string root)
{
    var launches = new List<ProcessStartInfo>();
    const string serial = "fixture-only-serial";
    var config = Directory.CreateDirectory(Path.Combine(root, "config"));
    var profiles = Directory.CreateDirectory(Path.Combine(root, "profiles"));
    var settings = Path.Combine(root, "widget-settings");
    var store = new PcMiraBoxPreferenceStore(settings, "first-account");
    var plugins = new MiraBoxSpecialChecks.Fixture(Path.Combine(root, "integration"));
    PcMiraBoxDevice.Reader Open(string account = "first-account") => new(root, launches.Add, local: true, presence: () => true,
        preferences: new PcMiraBoxPreferenceStore(settings, account), special: plugins.Special);
    var reader = Open();
    var sharedReader = new PcMiraBoxDevice.Reader(root, launches.Add, presence: () => true);
    void Activate(string id, string device = serial) => File.WriteAllText(Path.Combine(config.FullName, "StreamDockConfig.ini"),
        $"[StreamDockCurrentDevice]\nDevice=XL\nXL\\SerialNumber={device}\n[XL{device}DeviceConfig]\nsdProfileName={id}\n");
    string PathFor(string id) => Path.Combine(profiles.FullName, id + ".sdProfile");
    void SaveProfile(string id, string name, string current, string[] pages, string owner = serial) =>
        File.WriteAllText(Path.Combine(Directory.CreateDirectory(PathFor(id)).FullName, "manifest.json"),
            JsonSerializer.Serialize(new { DeviceUUID = "XL", DeviceSerialNumber = owner, Name = name, Pages = new { Current = current, Pages = pages } }));
    void SavePage(string profile, string id, string coordinate, string title)
    {
        var page = Directory.CreateDirectory(Path.Combine(PathFor(profile), "profiles", id + ".sdProfile"));
        var actions = new Dictionary<string, object> { [coordinate] = new
        {
            UUID = "com.hotspot.streamdock.system.website", States = new[] { new { Title = title } },
            Settings = new { path = $"https://example.test/fixture-only-target/{profile}/{id}", openInBrowser = true }
        } };
        if (id == "c")
        {
            actions["0,1"] = new { UUID = "com.hotspot.streamdock.system.open", Settings = new { path = root } };
            actions["1,1"] = new { UUID = "com.local.mirabox.github.notifications", ActionID = title };
        }
        File.WriteAllText(Path.Combine(page.FullName, "manifest.json"), JsonSerializer.Serialize(new { Actions = actions }));
    }
    SaveProfile("first", "Fixture One", "a", ["a", "b", "../outside", "A"]);
    SaveProfile("second", "Fixture Two", "d", ["c", "d", "missing", "bad"]);
    SaveProfile("other-device", "Other device", "a", ["a"], "different");
    SaveProfile("unowned", "No serial", "a", ["a"], "");
    SavePage("first", "a", "7,3", "First last key");
    SavePage("first", "b", "0,1", "First second page");
    SavePage("second", "c", "7,0", "Private inactive key");
    SavePage("second", "d", "0,0", "Second active key");
    SavePage("second", "bad", "8,0", "Outside XL grid");
    Activate("first");

    var initial = reader.ReadLocal();
    var first = initial.Profiles.Single(profile => profile.Title == "Fixture One");
    var second = initial.Profiles.Single(profile => profile.Title == "Fixture Two");
    var initialRevision = initial.LayoutId!.Value;
    Check(initial is { Following: true, HasPage: true, Profiles.Length: 2 } && initial.Selected == initial.DeviceActive &&
        first.Pages.Select(page => page.Number).SequenceEqual([1, 2]) && second.PreferredPageId == second.Pages[1].Id &&
        initial.Slots is [{ Index: 31, Title: "First last key" }], "Catalogue and default selection use the configured XL and column,row indexing.");
    Check(reader.BrowseLocalPage(first.Id, second.Pages[0].Id).Length > 0 &&
        reader.BrowseLocalPage("../first", first.Pages[0].Id).Length > 0 && reader.ReadLocal().LayoutId == initialRevision,
        "Reject unlisted, cross-profile and path-shaped requests without changing a valid view.");

    SaveProfile("first", "Fixture One", "b", ["a", "b"]);
    reader.PressLocal(initialRevision, 31, () => true, _ => false);
    var moved = reader.ReadLocal();
    Check(launches.Count == 0 && moved.Selected == moved.DeviceActive && moved.DeviceActive?.PageId == first.Pages[1].Id &&
        moved.Slots is [{ Index: 8, Title: "First second page" }] && moved.LayoutId != initialRevision,
        "Following moves with the physical page and a stale revision cannot run before polling.");

    var followRevision = moved.LayoutId!.Value;
    Check(reader.BrowseLocalPage(second.Id, second.Pages[0].Id) == "", "Open an inactive profile and page from the catalogue.");
    var manual = reader.ReadLocal();
    Check(manual is { Following: false, HasPage: true, LayoutId: > 0 } && manual.Selected == new PcLocalMiraLocation(second.Id, second.Pages[0].Id) &&
        manual.DeviceActive == moved.DeviceActive && manual.Slots.Any(slot => slot is { Index: 7, Title: "Private inactive key" }),
        "The selected page has an independent launch revision and uses the same XL slot indexing.");
    reader.PressLocal(followRevision, 8, () => true, _ => true);
    Check(launches.Count == 0, "Pinning invalidates the previously displayed active layout.");
    reader.PressLocal(manual.LayoutId!.Value, 7, () => true, _ => false);
    Check(launches.Count == 1 && launches[0].FileName == "https://example.test/fixture-only-target/second/c",
        "A browsed key resolves to its displayed local page while the device's active profile is unchanged.");
    var monitor = new PcMiraBoxMonitor(() => []);
    foreach (var index in new[] { 7, 8, 9 })
        reader.PressLocalOnMonitor(manual.LayoutId.Value, index, () => true, _ => false, monitor, null, localOnly: true).GetAwaiter().GetResult();
    Check(launches.Count == 2 && launches[1].ArgumentList.Single() == root, "Offline browsing runs only the permitted local folder.");
    string PressGitHub(long layout, Func<bool> connected, Func<string, bool> confirm) =>
        reader.PressLocalOnMonitor(layout, 9, connected, confirm, monitor, null).GetAwaiter().GetResult();
    var linked = true;
    PressGitHub(manual.LayoutId.Value, () => linked, _ => { linked = false; return true; });
    PressGitHub(manual.LayoutId.Value, () => true, _ =>
    {
        SavePage("second", "c", "7,0", "Edited binding");
        return true;
    });
    var edited = reader.ReadLocal();
    PressGitHub(edited.LayoutId!.Value, () => true, _ =>
    {
        var otherView = Open();
        var otherDeck = otherView.ReadLocal();
        var profile = otherDeck.Profiles.Single(scene => scene.Title == "Fixture Two");
        Check(!otherDeck.Following && otherView.BrowseLocalPage(profile.Id, profile.Pages[1].Id) == "",
            "A second reader restores and updates the pin.");
        return true;
    });
    Check(launches.Count == 2 && plugins.Launches.Count == 0, "Changing the account, binding or selected scene during confirmation aborts launch.");
    reader.BrowseLocalPage(second.Id, second.Pages[0].Id);
    var beforeSync = reader.ReadLocal();
    store.SetSync(true);
    reader.PressLocal(beforeSync.LayoutId!.Value, 7, () => true, _ => false);
    Check(launches.Count == 2 && reader.ReadLocal() is { Following: false, LayoutId: null },
        "An externally changed sync preference closes authorization for the pinned page.");
    store.SetSync(false);
    var restoredPin = Open().ReadLocal();
    Check(restoredPin is { Following: false, HasPage: true, ProfileTitle: "Fixture Two" } &&
        restoredPin.Slots.Any(slot => slot.Title == "Edited binding") && Open("other-account").ReadLocal().Following &&
        !store.Read().SyncDevice, "A new reader restores the pinned page and saved sync-off preference only for this account.");
    var beforeDevice = reader.ReadLocal().LayoutId!.Value;
    SaveProfile("other-device", "Other device", "a", ["a"], "different");
    SavePage("other-device", "a", "7,0", "Other device key");
    PressGitHub(beforeDevice, () => true, _ => { Activate("other-device", "different"); return true; });
    Check(launches.Count == 2 && Open().ReadLocal() is { Following: true, ProfileTitle: "Other device" },
        "A different selected device cannot run or restore the original device's pin.");
    Activate("second");
    SaveProfile("second", "Fixture Two", "c", ["c", "d", "missing", "bad"]);
    var caughtUp = reader.ReadLocal();
    Check(caughtUp.Selected == manual.Selected && caughtUp.DeviceActive == manual.Selected && caughtUp.LayoutId is > 0 &&
        caughtUp.LayoutId != followRevision && launches.Count == 2,
        "A hardware profile or page change updates only the active marker while browsing, even when the hardware catches up.");
    SaveProfile("second", "Fixture Two", "d", ["c", "d", "missing", "bad"]);
    var movedAway = reader.ReadLocal();
    Check(movedAway.Selected == manual.Selected && movedAway.DeviceActive?.PageId == second.Pages[1].Id,
        "Physical page changes do not overwrite the manually selected page.");
    foreach (var unavailable in second.Pages[2..])
    {
        reader.BrowseLocalPage(second.Id, unavailable.Id);
        var blank = reader.ReadLocal();
        Check(blank is { Following: false, HasPage: false, LayoutId: null, Slots.Length: 0 } && blank.Selected?.PageId == unavailable.Id,
            "A missing manifest or an out-of-grid coordinate gives a read-only unavailable page.");
    }
    SaveProfile("second", "Fixture Two", "d", ["c", "d"]);
    Check(reader.ReadLocal() is { Following: true, HasPage: true, Slots: [{ Index: 0 }] },
        "Removing a browsed page safely falls back to the current device page.");
    reader.BrowseLocalPage(first.Id, first.Pages[0].Id);
    Check(reader.ReadLocal() is { Following: false, HasPage: true }, "Pin a different profile.");
    File.Delete(Path.Combine(PathFor("first"), "manifest.json"));
    Check(Open().ReadLocal() is { Following: true, ProfileTitle: "Fixture Two" } && store.Read().PinnedScenes?.Count == 0,
        "A removed profile is cleared from the saved selection.");
    reader.ReadLocal();
    reader.BrowseLocalPage(second.Id, second.Pages[0].Id);
    Check(reader.FollowLocalPage() == "" && Open().ReadLocal().Following && !store.Read().SyncDevice,
        "Follow active removes the saved pin without changing sync.");
    reader.FollowLocalPage();
    var returned = reader.ReadLocal();
    Check(returned is { Following: true, HasPage: true, LayoutId: > 0, Slots: [{ Index: 0 }] } && returned.Selected == returned.DeviceActive,
        "Return to device rejoins the newest hardware profile and page.");
    reader.PressLocal(returned.LayoutId!.Value, 0, () => false, _ => true);
    Check(launches.Count == 2, "A disconnected session cannot use the new revision.");
    reader.PressLocal(returned.LayoutId.Value, 0, () => true, _ => false);
    Check(launches.Count == 3, "The newly displayed active page retains its allowlisted action.");
    reader.ResetLocalView();
    Check(reader.BrowseLocalPage(second.Id, second.Pages[0].Id).Length > 0 &&
        reader.ReadLocal().LayoutId != returned.LayoutId, "Navigation clears the previous document's choices and execution revision.");
    var localJson = JsonSerializer.Serialize(manual, PcWidgetSampler.Json);
    var sharedJson = JsonSerializer.Serialize(sharedReader.Read(), PcWidgetSampler.Json);
    Check(!localJson.Contains(serial) && !localJson.Contains(".sdProfile") && !localJson.Contains("fixture-only-target") &&
        !sharedJson.Contains("Fixture Two") && !sharedJson.Contains("Private inactive key") && !sharedJson.Contains("deviceActive") &&
        !sharedJson.Contains("\"following\"") && !sharedJson.Contains(second.Id),
        "Navigation, titles, local addresses and key presentation are limited to the local reply.");
    Check(PcWidgetWindows.FromCommandLine(["propig-widgets:mira-follow"]) == null &&
        PcWidgetWindows.FromCommandLine([$"propig-widgets:mira-view/{second.Id}/{second.Pages[0].Id}"]) == null,
        "MiraBox navigation is unavailable to the public Windows activation protocol.");

    for (var i = 0; i < 20; i++) SaveProfile($"extra-{i}", $"Scene {20 - i:D2}", "p0", Enumerable.Range(0, 270).Select(i => $"p{i}").ToArray());
    var bounded = reader.ReadLocal();
    Check(bounded.Profiles.Length == 21 && bounded.Profiles.Max(profile => profile.Pages.Length) == 256 &&
        bounded.DeviceActive?.ProfileId == second.Id && bounded.Selected == bounded.DeviceActive &&
        bounded.Profiles.Select(profile => profile.Title).SequenceEqual(bounded.Profiles.Select(profile => profile.Title).Order(StringComparer.CurrentCultureIgnoreCase)),
        "The catalogue returns more than 16 scenes sorted by visible name and retains the active profile.");
}

static async Task CheckProviders(string root)
{
    var settings = Path.Combine(root, "settings.json");
    var data = Path.Combine(root, "usage");
    using var auth = JsonDocument.Parse("""[{"loggedIn":true},{"loggedIn":false},{"loggedIn":null},{}]""");
    Check(auth.RootElement.EnumerateArray().Select(PcClaudeAccount.ParseLogin).SequenceEqual(
        new[] { "connected", "signed-out", "unavailable", "unavailable" }), "A CLI login is independent of quota availability.");
    var oldLink = JsonSerializer.Deserialize<PcDeviceLink>("""{"flow":{"balance":42},"share":true}""", PcWidgetSampler.Json);
    Check(oldLink?.Share == true && !JsonSerializer.Serialize(oldLink, PcWidgetSampler.Json).Contains("flow", StringComparison.OrdinalIgnoreCase),
        "Older device settings still load and omit the retired Flow record.");
    var original = Encoding.UTF8.GetBytes("{\r\n  // 사용자의 기존 설정\r\n  \"language\": \"한국어\",\r\n}\r\n");
    var asset = Path.Combine(AppContext.BaseDirectory, PcAiStatusLine.ScriptName);
    File.WriteAllBytes(settings, original);
    string Setup(bool remove) => PcAiStatusLine.Configure("claude", remove, settings, data, asset);
    Setup(false);
    Check(File.ReadAllText(settings).Contains("statusLine"), "Explicit opt-in publishes a statusLine command.");
    Setup(true);
    Check(File.ReadAllBytes(settings).SequenceEqual(original), "Removing the integration restores existing settings byte-for-byte.");
    const string custom = """{"statusLine":{"type":"command","command":"my-existing-status"}}""";
    File.WriteAllText(settings, custom);
    Setup(false);
    Check(File.ReadAllText(settings) == custom, "Keep custom user status lines intact.");
    var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    File.WriteAllText(Path.Combine(data, "claude.json"), JsonSerializer.Serialize(new {status="OK", measuredAt=now, @short=0, weekly=93}));
    File.WriteAllText(Path.Combine(data, "antigravity.json"), JsonSerializer.Serialize(new {status="OK", measuredAt=now-86_400_000, weekly=64}));
    using var isolated = new PcAiUsage(data, Path.Combine(root, "no-codex-installed.exe"),
        new PcClaudeUsage(root), _ => Task.FromResult("connected"), new PcCodexLogs(Path.Combine(root, "no-codex-home")));
    var sample = isolated.Sample();
    for (var i = 0; i < 25 && sample.Providers.Any(p => p.Status == "WAIT"); i++)
    {
        await Task.Delay(100);
        sample = isolated.Sample();
    }
    Check(sample.Providers.Any(p => p.Id == "codex" && p.Status == "INSTALL"), "Missing Codex has a distinct status.");
    Check(sample.Providers.Any(p => p.Id == "claude" && p.Status == "OK" && p.Short == 0 && p.Weekly == 93 && p.MeasuredAt == now), "Keep real zero readings and their source timestamp.");
    Check(sample.Providers.Any(p => p.Id == "antigravity" && p.Status == "STALE" && p.Weekly == null), "Expired observations cannot appear current.");
}

if (args is ["--ai-usage-live"])
{
    using var usage = new PcAiUsage();
    var timer = Stopwatch.StartNew();
    var sample = usage.Sample();
    while (timer.Elapsed < TimeSpan.FromSeconds(22) && (sample.Providers.Any(x => x.Id == "codex" && x.Status == "WAIT") ||
        sample.Providers.Any(x => x.Id == "claude" && x.AuthStatus == "checking") || sample.ClaudeDaily == null))
    {
        await Task.Delay(300);
        sample = usage.Sample();
    }
    foreach (var provider in sample.Providers.Where(x => x.Id is "codex" or "claude"))
    {
        Console.WriteLine($"{provider.Id} login={provider.AuthStatus ?? "n/a"} quota={provider.Status} source={provider.Source ?? "n/a"} remaining5h={provider.Short?.ToString() ?? "n/a"} remaining7d={provider.Weekly?.ToString() ?? "n/a"}");
        foreach (var limit in provider.Limits ?? [])
            Console.WriteLine($"  {limit.Id} {limit.Model ?? ""} remaining={limit.Remaining} reset={limit.ResetsAt?.ToString() ?? "n/a"} eta={limit.Eta?.ToString() ?? "n/a"} expired={limit.Expired}");
        Console.WriteLine($"  today={NativeUsageModel.Spend(provider.Today)}");
    }
    Console.WriteLine($"Claude local observed days={sample.ClaudeDaily?.Length ?? 0} observed tokens={(sample.ClaudeDaily?.Sum(x => x.Tokens))?.ToString() ?? "n/a"}");
    return;
}
if (args is ["--ai-usage-preview", var previewSeconds] && int.TryParse(previewSeconds, out var previewLimit) && previewLimit is > 0 and <= 900)
{
    // Manual check: the real AI usage widget with this PC's live values, without an account,
    // without publishing and without touching any status-line setting.
    var ui = new Thread(() =>
    {
        ProPig.Habits.HabitApp.EnablePerMonitorDpi();
        var app = new System.Windows.Application { ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new System.Windows.ResourceDictionary
            { Source = new Uri("pack://application:,,,/ProPig.Habits;component/HabitTheme.xaml", UriKind.Absolute) });
        using var lifetime = new CancellationTokenSource();
        var devices = new Dictionary<string, PcDeviceLink>();
        using var hub = new PcWidgetHub(() => "preview", (_, _, _, _) => Task.CompletedTask, () => devices,
            (account, change) => { var link = devices.GetValueOrDefault(account) ?? new(); change(link); return devices[account] = link; },
            _ => { }, lifetime.Token, canPublish: _ => false,
            configureStatusLine: (_, _) => "미리보기에서는 상태줄 설정을 바꾸지 않습니다.");
        var window = new ProPigWindow("AI 사용량 미리보기", 340, 640, "usage");
        using var usage = new NativeUsage(window, hub, "preview", () => { }, () => true);
        window.Content = new System.Windows.Controls.ContentControl
        {
            Content = usage, HorizontalContentAlignment = System.Windows.HorizontalAlignment.Stretch,
            VerticalContentAlignment = System.Windows.VerticalAlignment.Stretch
        };
        window.ApplyNativePresentation = usage.ApplyPresentation;
        window.Closed += (_, _) => app.Shutdown();
        var close = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(previewLimit) };
        close.Tick += (_, _) => { close.Stop(); window.Close(); };
        close.Start();
        window.Show();
        app.Run();
    });
    ui.SetApartmentState(ApartmentState.STA);
    ui.Start();
    ui.Join();
    return;
}
if (args is ["--ai-usage-checks"])
{
    // The AI usage collection without the desktop session checks.
    var usageFixture = Directory.CreateTempSubdirectory("propig-ai-usage-check-");
    try
    {
        ClaudeUsageChecks.Run(Directory.CreateDirectory(Path.Combine(usageFixture.FullName, "claude-history")).FullName);
        await AiUsageChecks.Run(Directory.CreateDirectory(Path.Combine(usageFixture.FullName, "ai-usage")).FullName);
        await CheckProviders(usageFixture.FullName);
        Console.WriteLine("PASS AI usage checks.");
    }
    finally { usageFixture.Delete(recursive: true); }
    return;
}
if (args is ["--desktop-layer-live"])
{
    DesktopLayerChecks.Run();
    return;
}
if (args is ["--desktop-layer-isolated"])
{
    DesktopLayerChecks.Run(exerciseExplorer: false);
    return;
}
if (args is ["--widget-placement-live"])
{
    WidgetPlacementChecks.RunWindows();
    return;
}
if (args is ["--mira-stage3-display-probe", var probeId, var probeMode])
{
    var probe = new Thread(() => MiraBoxStage3Checks.RunMonitorProbe(probeId, probeMode));
    probe.SetApartmentState(ApartmentState.STA);
    probe.Start();
    probe.Join();
    return;
}
if (args is ["--mira-stage3-monitor-live"])
{
    await MiraBoxStage3Checks.VerifyLiveMonitor();
    return;
}
if (args is ["--mira-targets-live"])
{
    await MiraBoxStage3Checks.VerifyLiveTargets();
    return;
}
if (args is ["--mira-stage3-device-readback"])
{
    await MiraBoxStage3Checks.VerifyLiveDeviceReadBack();
    return;
}
if (args is ["--mirabox-paired-readonly"])
{
    await MiraBoxStage3Checks.VerifyPairedReadOnly();
    return;
}
if (args is ["--mirabox-readonly"])
{
    var reader = PcMiraBoxDevice.CreateLocalReader();
    var deck = reader.ReadLocal();
    Console.WriteLine($"XL page={deck.HasPage}, connected={deck.Online}, filled={deck.Slots.Length}, titled={deck.Slots.Count(key => key.Title != null)}, art={deck.Slots.Count(key => key.Art != null)}");
    foreach (var group in deck.Slots.GroupBy(key => (key.Kind, key.Mode, key.UnavailableReason)))
        Console.WriteLine($"Key kind={group.Key.Kind}, mode={group.Key.Mode}, reason={group.Key.UnavailableReason ?? "-"}, count={group.Count()}");
    Console.WriteLine($"XL catalog profiles={deck.Profiles.Length}, pages={deck.Profiles.Sum(profile => profile.Pages.Length)}, following={deck.Following && deck.Selected == deck.DeviceActive}");
    var alternate = deck.Profiles.SelectMany(profile => profile.Pages.Select(page => new PcLocalMiraLocation(profile.Id, page.Id)))
        .FirstOrDefault(location => location != deck.DeviceActive);
    if (alternate != null)
    {
        reader.BrowseLocalPage(alternate.ProfileId, alternate.PageId);
        var manual = reader.ReadLocal();
        reader.FollowLocalPage();
        var following = reader.ReadLocal();
        Console.WriteLine($"XL browsed={manual.Selected == alternate}, page readable={manual.HasPage}, read-only={manual.LayoutId == null}, resumed={following.Following && following.Selected == following.DeviceActive}");
    }
    return;
}
if (await WidgetOfflinePageChecks.TryRunAsync(args)) return;
if (args is ["--widget-native-guest-memo"])
{
    WidgetSessionChecks.RunNativeGuestMemos();
    return;
}
if (args is ["--widget-native-account-memo"])
{
    WidgetSessionChecks.CheckAccountMemoWindows();
    return;
}
if (args is ["--widget-native-todo"])
{
    WidgetSessionChecks.CheckNativeTodoWindows();
    return;
}
if (args is ["--widget-native-calendar"])
{
    WidgetSessionChecks.CheckNativeCalendarWindows();
    return;
}
if (args is ["--widget-native-market"])
{
    WidgetSessionChecks.CheckNativeMarketWindows();
    return;
}
if (args is ["--widget-native-usage"])
{
    WidgetSessionChecks.CheckNativeUsageWindows();
    return;
}
if (args is ["--widget-todo-phase", var todoPhase, var todoProfile])
{
    WidgetSessionChecks.RunNativeTodoPhase(todoPhase, todoProfile);
    return;
}
if (args is ["--widget-todo-emulator", var todoEmulatorPhase, var todoEmulatorProfile])
{
    WidgetSessionChecks.RunNativeTodoOnDesktop(todoEmulatorPhase, todoEmulatorProfile);
    return;
}
if (args is ["--widget-account-memo-phase", var accountMemoPhase, var memoProfile])
{
    WidgetSessionChecks.RunAccountMemoPhase(accountMemoPhase, memoProfile);
    return;
}
if (args is ["--widget-account-memo-emulator", var memoEmulatorPhase, var memoEmulatorProfile])
{
    WidgetSessionChecks.RunAccountMemoOnIsolatedDesktop(memoEmulatorPhase, memoEmulatorProfile);
    return;
}
if (args is ["--resident-performance", var setup, var profile, var result])
{
    WidgetSessionChecks.RunResidentPerformance(setup, profile, result);
    return;
}
if (args is ["--widget-session-live", var phase, var directory, ..] &&
    (args.Length == 3 || args is [_, _, _, "--account"]))
{
    WidgetSessionChecks.RunWindowsPhase(phase, directory, account: args.Length == 4);
    return;
}
if (args is ["--device-registry-emulator", var emulatorHost, var emulatorProject])
{
    await DeviceRegistryChecks.RunEmulator(emulatorHost, emulatorProject);
    return;
}
if (args is ["--windows-account-deletion", var deletionPhase, var deletionRoot])
{
    if (deletionPhase is "consent-geuttun" or "consent-account" or "consent-keep")
        DesktopLayerChecks.RunOnFixtureDesktop($"--windows-account-consent-live {deletionPhase} \"{deletionRoot}\"", timeout: 65_000);
    else await AccountDeletionChecks.Run(deletionPhase, deletionRoot);
    return;
}
if (args is ["--windows-account-consent-live", var consentPhase, var consentRoot])
{
    await AccountDeletionChecks.Run(consentPhase, consentRoot);
    return;
}
if (args is ["--windows-account-installed", var installedPhase, var installedFixture])
{
    await AccountDeletionChecks.Run(installedPhase, FirebaseHabits.AppDirectory, installedFixture);
    return;
}
if (args is ["--windows-control-fixture", var controlRoot])
{
    DesktopLayerChecks.RunOnFixtureDesktop($"--windows-control-fixture-live \"{controlRoot}\"", timeout: 180000);
    return;
}
if (args is ["--windows-control-fixture-live", var controlLiveRoot])
{
    WindowsControlChecks.Run(controlLiveRoot);
    return;
}
if (args is ["--windows-control-planning"])
{
    WindowsControlChecks.RunPlanning();
    return;
}
if (args is ["--device-registry-payload", var devicePayload])
{
    DeviceRegistryChecks.WritePayload(devicePayload);
    return;
}
if (args is ["--mirabox-special-live"])
{
    await MiraBoxSpecialChecks.CheckInstalled();
    return;
}
StartupChecks.Run();
if (args.Length == 0) WidgetThemeChecks.Run();
if (args.Length == 0) WidgetInteractionChecks.Run();
if (args.Length == 0)
{
    WidgetSessionChecks.CheckSavedLayouts();
    WidgetSessionChecks.CheckAccountMemoWindows();
    WidgetSessionChecks.CheckNativeTodoWindows();
    WidgetSessionChecks.CheckNativeCalendarWindows();
    WidgetSessionChecks.CheckNativeMarketWindows();
    WidgetSessionChecks.CheckNativeUsageWindows();
}
WidgetSessionChecks.CheckPreferences();
await WidgetLocalFirstChecks.Run();
WidgetPlacementChecks.Run();
await DeviceRegistryChecks.Run();
WidgetSessionChecks.CheckMenuWidgets();
TemperatureChecks.CheckReadings();
var adapter = Guid.NewGuid();
var counters = new PcSystemResources.NetworkCounters(adapter, 1000, 100, 200);
var next = counters with { AtMilliseconds = 3000, Received = 2100, Sent = 700 };
Check(PcSystemResources.Rate(counters, next) == new PcNetworkRate(1000, 250) &&
    PcSystemResources.Rate(next, next with { AtMilliseconds = 5000 }) == new PcNetworkRate(0, 0),
    "Derive both byte rates from elapsed time and preserve an idle link.");
Check(PcSystemResources.Rate(null, next) == null &&
    PcSystemResources.Rate(counters, next with { Adapter = Guid.NewGuid() }) == null &&
    PcSystemResources.Rate(counters, next with { Received = 0 }) == null &&
    PcSystemResources.Rate(counters, next with { AtMilliseconds = 1000 }) == null &&
    PcSystemResources.Rate(counters, next with { AtMilliseconds = 300000 }) == null,
    "Do not compare counters across adapters, counter resets or sleep.");
Check(PcWidgetWindows.PanelId(DesktopSurface.Market) == "market" &&
    PcWidgetWindows.FromCommandLine(["propig-widgets:market"]) == null &&
    PcWidgetWindows.FromCommandLine(["propig-widgets:market/other"]) == null,
    "The historical stock identifier is readable but can no longer activate a window.");
var marketProfile = PublicWidgetView.AccountProfileName("member");
Check(marketProfile == PublicWidgetView.AccountProfileName("member") && marketProfile.Length == 32
    && marketProfile.All(char.IsAsciiHexDigitLower)
    && marketProfile != PublicWidgetView.AccountProfileName("Member")
    && marketProfile != PublicWidgetView.AccountProfileName(null),
    "The stock widget must reopen the same persistent profile and isolate accounts and guests.");
if (args.Contains("--temperature-live"))
{
    await TemperatureChecks.CheckLive();
    return;
}
var fixture = Directory.CreateTempSubdirectory("propig-widget-check-");
try
{
    GeuttunDeckChecks.Run();
    if (args.Length == 0)
    {
        BackupHistoryChecks.Run();
        GeuttunDeckArtworkCompatibilityChecks.Run();
        GeuttunDeckLiveChecks.Run();
        GeuttunDeckRegistrationViewChecks.Run(false);
        GeuttunDeckShortcutViewChecks.Run(false);
        GeuttunDeckEditorFlowChecks.Run();
        XLStartScreenChecks.Run();
        XLStartScreenChecks.TryRun(["--deck-edge"]);
        XLStartScreenChecks.TryRun(["--deck-launcher-only"]);
        LauncherFeatureChecks.All();
        GeuttunProfileRecoveryChecks.TryRun(["--deck-recovery"]);
        DeckProductUsageChecks.TryRun(["--deck-usage"]);
        DeckLifecycleChecks.TryRun(["--deck-transitions"]);
        QuickLauncherChecks.TryProduct(["--launcher-ux"]);
        QuickLauncherChecks.TryProduct(["--launcher-touch"]);
        QuickLauncherChecks.Run();
        QuickLauncherFrameChecks.Run();
        WidgetChromePolishChecks.Run();
        WidgetCatalogComfortChecks.Run();
        NativeMarketFlowChecks.Run();
        WorkspaceQuickToolsChecks.Run();
        WidgetManagerNavigationChecks.Run();
        NativeInformationChecks.Run();
        ProductivityWidgetChecks.Run();
    }
    await CheckMiraBoxFixtures(fixture.FullName);
    ClaudeUsageChecks.Run(Directory.CreateDirectory(Path.Combine(fixture.FullName, "claude-history")).FullName);
    await AiUsageChecks.Run(Directory.CreateDirectory(Path.Combine(fixture.FullName, "ai-usage")).FullName);
    await ClaudeStatusRelayChecks.Run();
    await CheckProviders(fixture.FullName);
    await WidgetDataSafetyChecks.Run(fixture.FullName);
    await MemoCategoryChecks.Run(fixture.FullName);
}
finally { fixture.Delete(recursive: true); }

using var sampler = new PcWidgetSampler();
// The default suite verifies providers with CheckProviders' isolated fixtures.
var liveProviders = args.Contains("--live");
var first = sampler.Sample(includeHardware: true, includeUsage: liveProviders);
await Task.Delay(1700);
var live = sampler.Sample(includeUsage: liveProviders);
Check(live.Source == "windows" && live.SampledAt > first.SampledAt, "The standalone native sampler must advance.");
Check(live.System.Cpu is >= 0 and <= 100 && live.System.Ram is >= 0 and <= 100 && live.System.Disk is >= 0 and <= 100, "Read CPU, memory and disk directly from Windows.");
Check((live.Usage != null) == liveProviders, "Installed provider queries must be restricted to the explicit live check.");
Check(PcHardware.MemoryType(34, 0) == "DDR5" && PcHardware.MemoryType(35, 26) == "LPDDR5" &&
    PcHardware.MemoryType(2, 26) == "DDR4" && PcHardware.MemoryType(255, 0) == null,
    "Decode current memory types and retain a fallback for older providers.");
var local = sampler.Sample(includeHardware: true, includeUsage: liveProviders);
Check(local.System.Hardware is { MemoryUsableBytes: > 0, MemoryUsedBytes: >= 0, OsBuild: > 0 },
    "Attach live physical memory and Windows information to the local snapshot.");
Check(!JsonSerializer.Serialize(sampler.Sample(includeUsage: liveProviders).System, PcWidgetSampler.Json).Contains("\"hardware\"", StringComparison.Ordinal),
    "Sampling for web sharing after a local read must omit the hardware inventory.");
if (args.Contains("--hardware-live"))
{
    Console.WriteLine("Local hardware: " + JsonSerializer.Serialize(PcHardware.Read(), PcWidgetSampler.Json));
}
if (liveProviders)
{
    for (var i = 0; i < 12 && (live.Usage?.Providers.Any(p => p.Id == "codex" && p.Status == "WAIT") == true || live.Sensors?.Gpu == null); i++)
    {
        await Task.Delay(2000);
        live = sampler.Sample();
    }
    Console.WriteLine("Providers: " + string.Join(", ", live.Usage!.Providers.Select(p => p.Id + "=" + p.Status)));
    Console.WriteLine($"GPU temperature={live.Sensors?.GpuTemp}, GPU load={live.Sensors?.Gpu}, CPU temperature={live.Sensors?.CpuTemp}");
    Console.WriteLine($"MiraBox connected={live.Mirabox?.Online}, visible keys={live.Mirabox?.Slots.Length}, supported keys={live.Mirabox?.Slots.Count(s => s.Runnable)}");
    Console.WriteLine("System resources: " + JsonSerializer.Serialize(new { live.System.Drives, live.System.Network }, PcWidgetSampler.Json));
}
Console.WriteLine("PASS CPU temperature providers, stock widget activation, native sampling, MiraBox layout and browsing, optional quota connections and expiry.");
