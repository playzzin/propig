using System.Diagnostics;
using System.IO;
using System.Text.Json;
using ProPig.Habits;

internal static class MiraBoxN4Checks
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed class Controls : IPcMiraBoxControls
    {
        internal Func<string, Action?>? Profile { get; set; }
        internal Func<int, int, Action?>? Page { get; set; }
        public Action? FindProfile(string title) => Profile?.Invoke(title) ?? throw new InvalidOperationException("Unexpected vendor profile switch.");
        public Action? FindPage(int number, int count) => Page?.Invoke(number, count) ?? throw new InvalidOperationException("Unexpected vendor page switch.");
    }

    internal static async Task Run(string root)
    {
        var ini = Path.Combine(Directory.CreateDirectory(Path.Combine(root, "config")).FullName, "StreamDockConfig.ini");
        void Select(string active, string extraRegistration = "", string n4Profile = "narrow") => File.WriteAllText(ini,
            $"[StreamDockCurrentDevice]\nDevice={active}\nXL\\SerialNumber=X\nN4ProE\\SerialNumber=N\n{extraRegistration}\n" +
            $"[XLXDeviceConfig]\nsdProfileName=wide\n[N4ProENDeviceConfig]\nsdProfileName={n4Profile}\n");
        void Profile(string id, string model, string serial, Dictionary<string, object> actions)
        {
            var dir = Directory.CreateDirectory(Path.Combine(root, "profiles", id + ".sdProfile"));
            File.WriteAllText(Path.Combine(dir.FullName, "manifest.json"),
                JsonSerializer.Serialize(new { DeviceUUID = model, DeviceSerialNumber = serial, Name = id, Actions = actions }));
        }
        static object Website(string path) => new { UUID = "com.hotspot.streamdock.system.website",
            Settings = new { path = $"https://example.invalid/{path}", openInBrowser = true } };
        Select("XL");
        Profile("wide", "XL", "X", new() { ["0,0"] = Website("wide") });
        var actions = new Dictionary<string, object> { ["0,2"] = Website("upper"), ["0,1"] = Website("lower"),
            ["3,0"] = Website("knob"), ["touchbar"] = Website("overlay"), ["-1,-1"] = Website("gesture") };
        Profile("narrow", "N4ProE", "N", actions);
        Profile("other", "N4ProE", "N", new() { ["4,2"] = Website("alternate") });
        Profile("foreign", "N4ProE", "another-unit", actions);
        var requests = new List<ProcessStartInfo>();
        var online = true;
        var controls = new Controls();
        var settings = new PcMiraBoxPreferenceStore(root, "account", MiraBoxFamily.N4);
        var n4 = new PcMiraBoxDevice.Reader(root, requests.Add, local: true, presence: () => online,
            controls: controls, preferences: settings, family: MiraBoxFamily.N4);
        var xl = new PcMiraBoxDevice.Reader(root, requests.Add, local: true, presence: () => true);
        var narrow = n4.ReadLocal(false);
        var wide = xl.ReadLocal(false);
        Check(narrow is { Model: "n4", Online: true, LayoutId: > 0, Profiles.Length: 2, SyncRevision: null } &&
            narrow.Slots.Select(key => key.Index).Order().SequenceEqual([0, 5, 13]) &&
            narrow.Slots.Single(key => key.Index == 13) is { Mode: "hardware", UnavailableReason: "physical-only" } &&
            wide is { Model: "xl", Profiles.Length: 1, Slots.Length: 1, LayoutId: > 0 },
            "The N4 must show only its serial's profiles, with upper/lower LCD keys and physical-only knobs, while XL stays on its own page.");
        long revision = narrow.LayoutId!.Value;
        n4.PressLocal(revision, 13, () => true, _ => true);
        n4.PressLocal(wide.LayoutId!.Value, 0, () => true, _ => true);
        Check(requests.Count == 0, "Knobs and another dock's token must not launch.");
        n4.PressLocal(revision, 0, () => true, _ => true);
        Check(requests.Count == 1 && requests[0].FileName == "https://example.invalid/upper", "Run the N4 top-left key while XL is selected.");
        var other = narrow.Profiles.Single(p => p.Title == "other");
        Check(n4.BrowseLocalPage(other.Id, other.PreferredPageId) == "" && n4.ReadLocal(false).Slots.Single().Index == 4 &&
            xl.ReadLocal(false).Following, "Browsing the N4 must not pin XL.");
        settings.SetMonitor("test-display");
        var xlPrefs = new PcMiraBoxPreferenceStore(root, "account").Read();
        Check(xlPrefs.MonitorId == null && xlPrefs.PinnedScenes == null, "Each model keeps its own account preferences.");
        n4.FollowLocalPage();
        Select("N4ProE");
        var active = n4.ReadLocal(false);
        var page = active.Selected!;
        Check(active.SyncRevision != null && await n4.SyncLocalPage(active.SyncRevision, page.ProfileId, page.PageId, () => true)
            == PcMiraBoxDevice.Reader.SyncConfirmed, "The selected N4 must support same-device sync read-back.");
        controls.Profile = title => title == "other" ? () => Select("N4ProE", n4Profile: "other") : null;
        active = n4.ReadLocal(false);
        Check(await n4.SyncLocalPage(active.SyncRevision!, other.Id, other.PreferredPageId, () => true) == PcMiraBoxDevice.Reader.SyncConfirmed &&
            n4.ReadLocal(false).ProfileTitle == "other" && xl.ReadLocal(false).ProfileTitle == "wide",
            "Switch and read back an N4 profile without moving the XL page.");
        Select("N4ProE");
        active = n4.ReadLocal(false);
        Select("XL");
        Check(await n4.SyncLocalPage(active.SyncRevision!, page.ProfileId, page.PageId, () => true) == PcMiraBoxDevice.Reader.SyncChanged,
            "Changing the foreground vendor device must retire the N4 sync offer.");
        var shared = new PcMiraBoxDevice.Reader(root, requests.Add, presence: () => online, family: MiraBoxFamily.N4);
        var sample = shared.Read()!;
        Check(sample is { Profiles: 2, Pages: 2, Keys: 4, Slots.Length: 3 } && !sample.Slots.Single(k => k.Index == 13).Runnable &&
            !JsonSerializer.Serialize(sample).Contains("example.invalid"), "Sharing includes only public counts and key kinds for this model.");
        var snapshot = new PcSnapshot(1, 1, new(1, null, null, null, null, null, null, [], null), null, null, sample) { MiraboxN4 = sample };
        Check(snapshot.ForSharing(null, new(true, true, false)) is { Mirabox: null, MiraboxN4: null }, "Share-off must clear both decks.");
        var link = "propig-widgets:press-n4/" + Guid.NewGuid().ToString("N") + "/42/";
        Check(PcWidgetWindows.FromCommandLine([link + "9"]) != null && PcWidgetWindows.FromCommandLine([link + "10"]) == null,
            "Only N4 LCD positions are eligible for protocol activation.");
        online = false;
        n4.PressLocal(n4.ReadLocal(false).LayoutId ?? revision, 0, () => true, _ => true);
        Check(requests.Count == 1 && shared.Read() is { Online: false, LayoutId: null }, "A disconnected N4 must not dispatch.");
        Select("XL", "N4\\SerialNumber=second");
        Check(!n4.ReadLocal(false).HasPage && shared.Read() == null, "An ambiguous inactive N4 family must not pick a device silently.");
        await CheckSwipe(Path.Combine(root, "swipe"));
        Console.WriteLine("PASS N4 upper/lower LCD mapping, hardware knobs, same-device sync, simultaneous XL, sharing and independent preferences.");
    }

    private static async Task CheckSwipe(string root)
    {
        var config = Path.Combine(Directory.CreateDirectory(Path.Combine(root, "config")).FullName, "StreamDockConfig.ini");
        var prefs = new PcMiraBoxPreferenceStore(root, "test", MiraBoxFamily.N4);
        string scene = "a", mode = "0", vendorDevice = "N4ProE";
        bool slider = true, controlBar = false, online = true;
        int changes = 0;
        long ticks = 1;
        void SaveConfig() => File.WriteAllText(config,
            $"[StreamDockCurrentDevice]\nDevice={vendorDevice}\nN4ProE\\SerialNumber=N\nXL\\SerialNumber=X\n[N4ProENDeviceConfig]\nsdProfileName={scene}\n[XLXDeviceConfig]\nsdProfileName=wide\n" +
            $"[MBoxN4]\nenableTouchSlide={slider}\nenableTouchBarMode=true\n[N4ProEN]\nenableTouchBarMode={controlBar}\n[MBoxN4%2Bforeign%2B]\nSlideSwitchMode=1\n[MBoxN4%2BN%2B]\nSlideSwitchMode={mode}\n");
        void SaveScene(string name, string current, params string[] pages)
        {
            var dir = Directory.CreateDirectory(Path.Combine(root, "profiles", name + ".sdProfile")).FullName;
            File.WriteAllText(Path.Combine(dir, "manifest.json"), JsonSerializer.Serialize(new
                { DeviceUUID = "N4ProE", DeviceSerialNumber = "N", Name = name, Pages = new { Current = current, Pages = pages } }));
            foreach (var page in pages)
            {
                var sub = Directory.CreateDirectory(Path.Combine(dir, "profiles", page + ".sdProfile"));
                File.WriteAllText(Path.Combine(sub.FullName, "manifest.json"), """{"Actions":{}}""");
            }
        }
        SaveScene("a", "one", "one", "two");
        SaveScene("b", "only", "only");
        SaveScene("c", "only", "only");
        SaveConfig();
        var controls = new Controls
        {
            Profile = name => () => { changes++; scene = name; SaveConfig(); },
            Page = (page, count) => () => { Check(count == 2, "Expected the current scene's pages."); changes++; SaveScene(scene, page == 1 ? "one" : "two", "one", "two"); }
        };
        var reader = new PcMiraBoxDevice.Reader(root, _ => throw new InvalidOperationException("A swipe ran a key."),
            local: true, presence: () => online, clock: () => ticks, controls: controls, preferences: prefs, family: MiraBoxFamily.N4);
        PcLocalMiraBox Deck() => reader.ReadLocal(false);
        string Token() => Deck().Swipe!.Revision!;
        Task<string> Swipe(string token, string direction) => reader.SwipeLocal(token, direction, () => true);
        var token = Token();
        Check(Deck().Swipe is { Mode: "scene", Revision: not null } && await Swipe(token, "previous") == "" &&
            Deck().ProfileTitle == "c" && await Swipe(token, "next") == PcMiraBoxDevice.Reader.SyncChanged && changes == 0,
            "Scene swipes wrap in widget-only mode without writing the vendor state; a consumed offer cannot replay.");
        reader.FollowLocalPage();
        prefs.SetSync(true);
        token = Token();
        mode = "1"; SaveConfig();
        Check(await Swipe(token, "next") == PcMiraBoxDevice.Reader.SyncChanged && changes == 0, "A vendor mode change must cancel an in-progress gesture.");
        Check(Deck().Swipe?.Mode == "page" && await Swipe(Token(), "next") == PcMiraBoxDevice.Reader.SyncConfirmed &&
            Deck().Selected?.PageId == Deck().Profiles[0].Pages[1].Id && changes == 1, "Read back page 2 on the same N4.");
        Check(await Swipe(Token(), "previous") == PcMiraBoxDevice.Reader.SyncConfirmed && changes == 2, "Read back page 1.");
        mode = "0"; SaveConfig();
        Check(await Swipe(Token(), "next") == PcMiraBoxDevice.Reader.SyncConfirmed && scene == "b" && changes == 3, "Read back the adjacent device scene.");
        mode = "1"; SaveConfig();
        Check((await Swipe(Token(), "next")).Contains("다른 페이지가 없습니다") && changes == 3, "A single page has no transition.");
        token = Token();
        vendorDevice = "XL"; SaveConfig();
        Check(await Swipe(token, "next") == PcMiraBoxDevice.Reader.SyncChanged && Deck().Swipe?.Revision == null, "Never switch XL from the N4 strip.");
        vendorDevice = "N4ProE"; slider = false; SaveConfig();
        Check(Deck().Swipe is { Mode: "disabled", Revision: null }, "Respect the vendor's gesture switch.");
        controlBar = true; slider = true; SaveConfig();
        Check(Deck().Swipe is { Mode: "control-bar", Revision: null }, "Custom control bars must not change scenes.");
        controlBar = false; mode = "7"; SaveConfig();
        Check(Deck().Swipe is { Mode: "unknown", Revision: null }, "Never guess an unrecognised mode.");
        mode = "0"; SaveConfig();
        token = Token(); ticks += 16_000;
        Check(await Swipe(token, "next") == PcMiraBoxDevice.Reader.SyncChanged, "Refuse an expired gesture.");
        online = false;
        Check(Deck().Swipe?.Revision == null && changes == 3, "Disconnected N4 strips cannot dispatch.");
        Console.WriteLine("PASS N4 scene/page swipes, selection read-back, stale/replayed gestures, opt-in, alternate control bar and one-page handling.");
    }
}
