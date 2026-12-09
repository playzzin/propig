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
        public Action? FindProfile(string title) => Profile?.Invoke(title) ?? throw new InvalidOperationException("Unexpected vendor profile switch.");
        public Action? FindPage(int number, int count) => throw new InvalidOperationException("Unexpected vendor page switch.");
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
            ["0,0"] = new { UUID = "com.hotspot.streamdock.profile.rotate", ActionID = "scene", Controller = "Knob",
                Settings = new { DeviceUUID = "", ProfileUUID = "" } },
            ["2,0"] = new { UUID = "com.hotspot.streamdock.system.volume", ActionID = "volume", Controller = "Knob",
                Settings = new { actionIdx = 0 } },
            ["3,0"] = Website("knob"), ["touchbar"] = Website("overlay"), ["-1,-1"] = Website("gesture") };
        Profile("narrow", "N4ProE", "N", actions);
        Profile("other", "N4ProE", "N", new() { ["4,2"] = Website("alternate") });
        Profile("foreign", "N4ProE", "another-unit", actions);
        var requests = new List<ProcessStartInfo>();
        var mediaKeys = new List<ushort>();
        var online = true;
        var controls = new Controls();
        var settings = new PcMiraBoxPreferenceStore(root, "account", MiraBoxFamily.N4);
        var n4 = new PcMiraBoxDevice.Reader(root, requests.Add, local: true, presence: () => online,
            controls: controls, preferences: settings, family: MiraBoxFamily.N4,
            runHotkey: key => { mediaKeys.Add(key.Key); return key.Name; });
        var xl = new PcMiraBoxDevice.Reader(root, requests.Add, local: true, presence: () => true);
        var narrow = n4.ReadLocal(false);
        var wide = xl.ReadLocal(false);
        Check(narrow is { Model: "n4", Online: true, LayoutId: > 0, Profiles.Length: 2, SyncRevision: null } &&
            narrow.Slots.Select(key => key.Index).Order().SequenceEqual([0, 5, 10, 12, 13]) &&
            narrow.Slots.Single(key => key.Index == 10) is { Knob: MiraBoxKnob.Scene, Mode: "local" } &&
            narrow.Slots.Single(key => key.Index == 12) is { Knob: MiraBoxKnob.Volume, Mode: "local" } &&
            narrow.Slots.Single(key => key.Index == 13) is { Mode: "hardware", UnavailableReason: "physical-only" } &&
            wide is { Model: "xl", Profiles.Length: 1, Slots.Length: 1, LayoutId: > 0 },
            "The N4 must show only its serial's profiles, with upper/lower LCD keys and physical-only knobs, while XL stays on its own page.");
        long revision = narrow.LayoutId!.Value;
        n4.PressLocal(revision, 13, () => true, _ => true);
        n4.PressLocal(wide.LayoutId!.Value, 0, () => true, _ => true);
        await n4.PressLocalVolume(revision, 0, "mute", () => true);
        await n4.PressLocalVolume(revision, 13, "up", () => true);
        Check(requests.Count == 0 && mediaKeys.Count == 0, "Unsupported knobs, wrong action kinds and another dock's token must not launch.");
        await n4.PressLocalVolume(revision, 12, "down", () => true);
        await n4.PressLocalVolume(revision, 12, "mute", () => true);
        await n4.PressLocalVolume(revision, 12, "up", () => true);
        Check(mediaKeys.SequenceEqual(new ushort[] { 0xae, 0xad, 0xaf }), "The N4 volume knob only dispatches the selected media key.");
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
        Check(sample is { Profiles: 2, Pages: 2, Keys: 6, Slots.Length: 5 } && !sample.Slots.Single(k => k.Index == 13).Runnable &&
            !JsonSerializer.Serialize(sample).Contains("example.invalid"), "Sharing includes only public counts and key kinds for this model.");
        var snapshot = new PcSnapshot(1, 1, new(1, null, null, null, null, null, null, [], null), null, null, sample) { MiraboxN4 = sample };
        Check(snapshot.ForSharing(null, new(true, true, false)) is { Mirabox: null, MiraboxN4: null }, "Share-off must clear both decks.");
        var link = "propig-widgets:press-n4/" + Guid.NewGuid().ToString("N") + "/42/";
        Check(PcWidgetWindows.FromCommandLine([link + "9"]) == null && PcWidgetWindows.FromCommandLine([link + "10"]) == null,
            "Old hardware key URLs cannot dispatch to the independent N4.");
        online = false;
        n4.PressLocal(n4.ReadLocal(false).LayoutId ?? revision, 0, () => true, _ => true);
        Check(requests.Count == 2 && shared.Read() is { Online: false, LayoutId: null },
            "The saved N4 layout launches locally without USB and remains unavailable to the remote widget.");
        await n4.PressLocalVolume(n4.ReadLocal(false).LayoutId!.Value, 12, "up", () => true);
        Check(mediaKeys.Count == 4 && mediaKeys[^1] == 0xaf, "The saved volume control also works in virtual mode.");
        Select("XL", "N4\\SerialNumber=second");
        Check(!n4.ReadLocal(false).HasPage && shared.Read() == null, "An ambiguous inactive N4 family must not pick a device silently.");
        // Remove the temporary vendor config and the unrelated device from this fixture.
        Directory.Move(Path.Combine(root, "profiles", "foreign.sdProfile"), Path.Combine(root, "held-foreign"));
        File.Move(ini, Path.Combine(root, "held-config.ini"));
        settings.SetSync(true);
        var virtualDeck = n4.ReadLocal(false);
        Check(virtualDeck is { Online: false, HasPage: true, LayoutId: > 0, Profiles.Length: 2 } &&
            n4.BrowseLocalPage(other.Id, other.PreferredPageId) == "" && n4.ReadLocal(false).ProfileTitle == "other",
            "Stored profiles support browsing without a vendor config even when hardware sync is preferred.");
        Select("N4ProE");
        online = true;
        var restored = n4.ReadLocal(false);
        Check(restored is { Online: true, HasPage: true, Following: true, ProfileTitle: "narrow", LayoutId: > 0 } &&
            xl.ReadLocal(false).ProfileTitle == "wide", "Reconnecting returns an opted-in widget to its hardware page without switching XL.");
        Console.WriteLine("PASS N4 LCD mapping, supported knobs, virtual startup, hardware reconnect, XL isolation and sharing.");
    }
}
