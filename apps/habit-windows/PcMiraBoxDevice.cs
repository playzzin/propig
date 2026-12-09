using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Automation;

namespace ProPig.Habits;

internal static partial class PcMiraBoxDevice
{
    private static string Folder(Environment.SpecialFolder id) => Environment.GetFolderPath(id);
    private static readonly string VendorHome = Path.Combine(Folder(Environment.SpecialFolder.ApplicationData), "HotSpot", "StreamDock");
    private static readonly string Windows = Folder(Environment.SpecialFolder.Windows);
    private static readonly string[] ProgramRoots = [Folder(Environment.SpecialFolder.ProgramFilesX86), Folder(Environment.SpecialFolder.ProgramFiles)];
    private static readonly string[] VendorApps = ProgramRoots.Select(p => Path.Combine(p, "StreamDock", "StreamDock.exe")).ToArray();
    private static readonly Reader InstalledXL = new(VendorHome, Start);
    private static readonly Reader InstalledN4 = new(VendorHome, Start, family: MiraBoxFamily.N4);
    private static readonly SemaphoreSlim SyncOperation = new(1, 1);

    private static Reader Shared(MiraBoxFamily family) => family == MiraBoxFamily.N4 ? InstalledN4 : InstalledXL;
    internal static PcMiraBox? Read(MiraBoxFamily family = MiraBoxFamily.XL) => Shared(family).Read();
    internal static string PressConfirmed(MiraBoxFamily family, long layout, int index, Func<bool> connected, Func<string, bool> confirm) =>
        Shared(family).PressConfirmed(layout, index, connected, confirm);
    internal static Reader CreateLocalReader(PcMiraBoxPreferenceStore? preferences = null, MiraBoxFamily family = MiraBoxFamily.XL,
        Func<PcMiraBoxHotkey, string>? runHotkey = null) =>
        new(VendorHome, Start, local: true, controls: new PcMiraBoxStreamDock(VendorApps), preferences: preferences,
            activatePackage: WindowsLaunchTarget.ActivatePackage, special: preferences == null ? null : new(VendorHome,
                Folder(Environment.SpecialFolder.LocalApplicationData), Folder(Environment.SpecialFolder.ApplicationData)), family: family, runHotkey: runHotkey);
    internal static string OpenControls()
    {
        try { return new PcMiraBoxStreamDock(VendorApps).Open(); }
        catch (Exception e) when (Unavailable(e) || e is InvalidOperationException or ArgumentException) { return "Stream Dock 제어판을 열지 못했습니다."; }
    }

    private sealed record Selection(string Model, string? Serial, string Profile)
    {
        internal bool SameDevice(Selection? other) => other != null && Model == other.Model && Serial == other.Serial;
        internal string? PinKey => Serial == null ? null :
            Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{Model}/{Serial}")));
    }
    private sealed record Command(string Target, string? Argument = null, bool Shell = false, string? Shortcut = null, WindowsLaunchTarget? LocalTarget = null)
    {
        internal ProcessStartInfo StartInfo()
        {
            if (LocalTarget != null) return LocalTarget.StartInfo();
            var info = new ProcessStartInfo(Target) { UseShellExecute = Shell };
            if (Argument != null) info.ArgumentList.Add(Argument);
            return info;
        }
    }
    private sealed record Key(int Index, string Label, string Id, string Type, Command? Command)
    {
        public string? BindingHash { get; init; }
        public string? UnavailableReason { get; init; }
        public string? WebHost { get; init; }
        public PcMiraBoxSpecial.Binding? Special { get; init; }
        public PcMiraBoxHotkey? Hotkey { get; init; }
        public MiraBoxKnob Knob { get; init; }
        public string Mode => Special != null || Hotkey?.NeedsConfirmation == true ? "confirm"
            : Command != null || Hotkey != null || Knob != MiraBoxKnob.None ? "local" : "hardware";
    }
    private sealed record Layout(Selection Device, string Page, Key[] Keys)
    {
        public PcLocalMiraKey[] Faces { get; init; } = [];
        internal bool Matches(Layout? other) => other != null && Device == other.Device && Page == other.Page && Keys.SequenceEqual(other.Keys);
    }
    private sealed record Observation(int Profiles, int Pages, int Keys, bool? Online, Layout? Layout);
    private sealed record LocalProfile(string Id, string? Name, string? Current, string[] PageIds, PcLocalMiraProfile Record)
    {
        internal PcLocalMiraLocation? Location(string? page)
        {
            var index = Array.IndexOf(PageIds, page);
            return index >= 0 ? new(Record.Id, Record.Pages[index].Id) : null;
        }
    }

    internal sealed class Reader(string root, Action<ProcessStartInfo> dispatch, bool local = false,
        Func<bool?>? presence = null, Func<long>? clock = null, IPcMiraBoxControls? controls = null,
        PcMiraBoxPreferenceStore? preferences = null, Func<string, uint>? activatePackage = null, PcMiraBoxSpecial? special = null,
        MiraBoxFamily family = MiraBoxFamily.XL, Func<PcMiraBoxHotkey, string>? runHotkey = null)
    {
        private readonly object gate = new();
        private readonly byte[] viewSalt = local ? RandomNumberGenerator.GetBytes(16) : [];
        private LocalProfile[] catalogue = [];
        private readonly Dictionary<string, string> pageChoices = new();
        private Selection? catalogueDevice;
        private PcMiraBoxPin? pinned;
        private (Selection Device, PcMiraBoxPin Pin)? transientPin;
        private Layout? displayed;
        private long revision, observedAt;
        private int running;
        private Dictionary<string, PcMiraBoxSpecial.Offer> specialOffers = [];
        private (long Layout, int Index, long Until, string? State, string? Problem)? specialFeedback;
        private SyncOffer? syncOffer;
        private sealed record SyncOffer(string Id, long At, Layout Active);
        private sealed record SwitchTarget(string Profile, string Page, string Name, string[] Pages, string? Current, Layout Layout)
        {
            internal bool Matches(SwitchTarget? other) => other != null && Name == other.Name && Pages.SequenceEqual(other.Pages) && Layout.Matches(other.Layout);
        }
        private const string Changed = "키 배치가 변경되었습니다. 현재 페이지를 다시 확인해 주세요.";
        internal const string LocalTargetUnavailable = "이 키의 로컬 대상을 찾거나 확인할 수 없습니다.";
        internal const string LocalTargetChanged = "이 키의 로컬 대상이 변경되었거나 사라졌습니다. 새로고침해 주세요.";
        internal const string OnlineRequired = "이 키는 온라인 화면에서 실행할 수 있습니다.";
        internal const string UnsupportedDevice = "Stream Dock에서 이 위젯에 해당하는 기기와 프로필을 확인해 주세요.";
        internal const string FollowToRun = "기기 활성 페이지로 돌아간 뒤 키를 실행해 주세요.";
        internal const string SyncConfirmed = "이 Stream Dock에서 요청한 프로필과 페이지를 확인했습니다.";
        internal const string SyncChanged = "기기 또는 페이지가 변경되었거나 측정값이 오래되었습니다. 새로고침한 뒤 다시 선택해 주세요.";
        internal const string SyncUnavailable = "Stream Dock에서 프로필 전환을 사용할 수 없습니다. 트레이에서 제어판을 열고 이 기기와 프로필을 확인해 주세요.";
        internal const string SyncPageUnavailable = "Stream Dock에서 페이지 전환 버튼을 사용할 수 없습니다. 트레이에서 제어판을 열고 이 기기 미리보기 아래에 페이지 버튼이 보이는지 확인해 주세요.";
        internal const string SyncTimedOut = "제한 시간 안에 전환 결과를 확인하지 못했습니다. Stream Dock에서 활성 페이지를 확인하고 새로고침해 주세요.";
        private const int SyncDeadlineMs = 8500, ReadBackMs = 2800;
        internal bool IsBrowsing { get { lock (gate) return pinned != null; } }

        private long Ticks() => clock?.Invoke() ?? Environment.TickCount64;
        private bool? Connection(Selection device) => presence == null ? PhysicalPresence(device) : presence();

        private void Authorize(Layout? available)
        {
            if (available == null || !available.Matches(displayed))
            {
                revision = available == null ? 0 : Math.Max(1L, BitConverter.ToInt64(RandomNumberGenerator.GetBytes(8)) & ((1L << 53) - 1));
                specialOffers.Clear();
                specialFeedback = null;
            }
            displayed = available;
            observedAt = Ticks();
        }

        internal PcMiraBox? Read()
        {
            lock (gate)
            {
                var sample = Observe(root, family, currentOnly: local, local: local, presence: presence);
                Authorize(!local && sample?.Online != false ? sample?.Layout : null);
                return sample == null ? null : new(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), sample.Profiles, sample.Pages,
                    sample.Keys, sample.Layout?.Keys.Select(k => new PcSlot(k.Index, k.Label, k.Command != null && sample.Online != false)).ToArray() ?? [],
                    sample.Online, displayed == null ? null : revision);
            }
        }

        internal FileSystemWatcher? WatchFiles(Action changed)
        {
            try
            {
                if (!PlainDirectory(root)) return null;
                var watcher = new FileSystemWatcher(root)
                {
                    IncludeSubdirectories = true,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite
                };
                bool Relevant(string path)
                {
                    var relative = Path.GetRelativePath(root, path);
                    return relative.Equals("config", StringComparison.OrdinalIgnoreCase) ||
                        relative.Equals(Path.Combine("config", "StreamDockConfig.ini"), StringComparison.OrdinalIgnoreCase) ||
                        relative.Equals("profiles", StringComparison.OrdinalIgnoreCase) ||
                        relative.StartsWith("profiles" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
                }
                void Changed(object sender, FileSystemEventArgs e)
                {
                    if (Relevant(e.FullPath) || e is RenamedEventArgs rename && Relevant(rename.OldFullPath)) changed();
                }
                watcher.Changed += Changed;
                watcher.Created += Changed;
                watcher.Deleted += Changed;
                watcher.Renamed += Changed;
                watcher.Error += (_, _) => changed();
                try { watcher.EnableRaisingEvents = true; }
                catch { watcher.Dispose(); throw; }
                return watcher;
            }
            catch (Exception e) when (Unavailable(e)) { return null; }
        }

        internal PcLocalMiraBox ReadLocal() => ReadLocal(includeArt: true);

        internal PcLocalMiraBox ReadLocal(bool includeArt, bool allowSpecial = true)
        {
            lock (gate)
            {
                return ReadLocalView(includeArt, allowSpecial) with { Model = family == MiraBoxFamily.N4 ? "n4" : "xl" };
            }
        }

        internal string BrowseLocalPage(string profileId, string pageId)
        {
            lock (gate)
            {
                var profile = catalogue.FirstOrDefault(candidate => candidate.Record.Id == profileId);
                var index = profile == null ? -1 : Array.FindIndex(profile.Record.Pages, page => page.Id == pageId);
                if (profile == null || index < 0)
                    return "이 페이지를 찾을 수 없습니다. 새로고침해 주세요.";
                var device = ReadLocalSelection(root, family);
                if (device == null || !device.SameDevice(catalogueDevice)) return SyncChanged;
                var syncDevice = preferences?.Read().SyncDevice == true;
                if (syncDevice && Connection(device) == true) return SyncChanged;
                if (profile.PageIds[index] == profile.Current) pageChoices.Remove(profile.Record.Id);
                else pageChoices[profile.Record.Id] = profile.PageIds[index];
                var pin = new PcMiraBoxPin(profile.Id, profile.PageIds[index], Guid.NewGuid(), Virtual: syncDevice);
                if (preferences != null && device.PinKey is { } key) preferences.SetPin(key, pin);
                else transientPin = (device, pin);
                pinned = pin;
                Authorize(null);
                return "";
            }
        }

        internal string FollowLocalPage()
        {
            lock (gate)
            {
                if (catalogueDevice == null || !catalogueDevice.SameDevice(ReadLocalSelection(root, family))) return SyncChanged;
                if (catalogue.FirstOrDefault(profile => profile.Id == catalogueDevice.Profile) is { } active)
                    pageChoices.Remove(active.Record.Id);
                ClearPin(catalogueDevice);
                return "";
            }
        }

        private PcMiraBoxPin? PinFor(Selection device, PcMiraBoxPreferences? settings) =>
            preferences != null && device.PinKey is { } key ? settings?.PinnedScenes?.GetValueOrDefault(key)
            : transientPin is { } saved && device.SameDevice(saved.Device) ? saved.Pin : null;

        private void ClearPin(Selection device, PcMiraBoxPin? expected = null)
        {
            if (preferences != null && device.PinKey is { } key) preferences.ClearPin(key, expected);
            if (transientPin is { } saved && device.SameDevice(saved.Device)) transientPin = null;
            pinned = null;
            Authorize(null);
        }

        internal void ResetLocalView()
        {
            lock (gate)
            {
                Authorize(null);
                catalogueDevice = null;
                catalogue = [];
                syncOffer = null;
            }
        }

        internal void ClearSyncOffer()
        {
            lock (gate)
            {
                syncOffer = null;
                Authorize(null);
            }
        }

        private PcLocalMiraBox ReadLocalView(bool includeArt, bool allowSpecial)
        {
            var time = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            bool? online = null;
            var previousOffer = syncOffer;
            var previousCatalogue = catalogue;
            syncOffer = null;
            catalogueDevice = null;
            catalogue = [];
            try
            {
                var device = local ? ReadLocalSelection(root, family) : null;
                if (device != null && PcMiraBoxModel.Identify(device.Model)?.Family == family)
                {
                    online = Connection(device);
                    var directory = Path.Combine(root, "profiles");
                    var settings = preferences?.Read();
                    var saved = PinFor(device, settings);
                    if (saved is { Virtual: true } && online == true && settings?.SyncDevice == true)
                    {
                        ClearPin(device, saved);
                        saved = null;
                    }
                    catalogue = ReadCatalogue(directory, device, saved?.Profile);
                    catalogueDevice = device;
                    var activeProfile = catalogue.FirstOrDefault(profile => profile.Id == device.Profile);
                    var active = activeProfile?.Location(activeProfile.Current);
                    var pinnedProfile = saved == null ? null : catalogue.FirstOrDefault(profile => profile.Id == saved.Profile);
                    var pinnedLocation = pinnedProfile?.Location(saved?.Page);
                    if (pinnedLocation != null && pinnedProfile!.Current != saved!.Page) pageChoices[pinnedLocation.ProfileId] = saved.Page;
                    if (saved != null && pinnedLocation == null)
                    {
                        // Keep a saved scene across a temporarily unavailable catalogue.
                        if (active != null) ClearPin(device, saved);
                        saved = null;
                    }
                    if (pinned != saved) Authorize(null);
                    pinned = saved;
                    var selected = pinned == null ? activeProfile : pinnedProfile;
                    var page = pinned?.Page ?? activeProfile?.Current;
                    var layout = selected != null && page != null
                        ? ReadBoundPage(device, selected.Id, page, pinned == null, includeArt, withFaces: true) : null;
                    Authorize((allowSpecial || special == null) && (pinned == null || online != true || settings?.SyncDevice == false) ? layout : null);
                    var (faces, status) = SpecialFaces(layout, allowSpecial, active != null && (pinnedLocation ?? active) == active && online == true, online == true, includeArt);
                    if (controls != null && online == true && device.Serial != null && device.SameDevice(ReadSelection(root, true)))
                    {
                        var activeLayout = pinned == null ? layout : Observe(root, family, currentOnly: true, local: true, presence: presence)?.Layout;
                        if (activeLayout != null && activeLayout.Device == device)
                        {
                            var unchanged = previousOffer != null && Ticks() - previousOffer.At < 8_000 && activeLayout.Matches(previousOffer.Active)
                                && previousCatalogue.Length == catalogue.Length && previousCatalogue.Zip(catalogue).All(pair =>
                                    pair.First.Id == pair.Second.Id && pair.First.Name == pair.Second.Name && pair.First.Current == pair.Second.Current &&
                                    pair.First.PageIds.SequenceEqual(pair.Second.PageIds));
                            syncOffer = unchanged ? previousOffer : new(Guid.NewGuid().ToString("N"), Ticks(), activeLayout);
                        }
                    }
                    return new(time, online, layout != null, displayed == null ? null : revision, selected?.Record.Title, faces,
                        catalogue.Select(profile => profile.Record).ToArray(), active, pinnedLocation ?? active, pinned == null)
                        { SyncRevision = syncOffer?.Id, Status = status };
                }
                if (device != null)
                {
                    Authorize(null);
                    return new(time, null, false, null, null, [], [], null, null, true) { UnavailableReason = "unsupported-device" };
                }
            }
            catch (Exception e) when (Unavailable(e)) { }
            Authorize(null);
            return new(time, online, false, null, null, [], [], null, null, pinned == null);
        }

        private (PcLocalMiraKey[] Keys, PcLocalMiraStatus? Status) SpecialFaces(Layout? layout, bool allowed, bool live, bool connected, bool includeArt)
        {
            var faces = layout?.Faces ?? [];
            if (runHotkey == null)
                faces = faces.Select(face => (face.Kind == "단축키" || face.Knob == MiraBoxKnob.Volume) && face.Mode != "hardware"
                    ? face with { Mode = "hardware", UnavailableReason = "physical-only" }
                    : face).ToArray();
            var bindings = layout?.Keys.Where(key => key.Special != null).ToArray() ?? [];
            if (!allowed || special == null || bindings.Length == 0)
            {
                specialOffers.Clear();
                specialFeedback = null;
                return (faces, null);
            }
            specialOffers = special.Offers(bindings.Select(key => key.Special!));
            var presentation = special.ReadPresentation(bindings.Where(key => specialOffers[key.Type].Problem == null ||
                    key.Label == "Codex" && specialOffers[key.Type].Problem == PcMiraBoxSpecial.Unresponsive)
                .Select(key => key.Special!).Distinct(), live, connected);
            var unique = bindings.GroupBy(key => key.Type).Where(group => group.Count() == 1).Select(group => group.Key).ToHashSet();
            return (faces.Select(face =>
            {
                var key = bindings.FirstOrDefault(key => key.Index == face.Index);
                if (key?.Special is not { } binding) return face;
                var problem = specialOffers[key.Type].Problem;
                var state = problem == null && unique.Contains(key.Type) ? presentation.States.GetValueOrDefault(key.Type) : null;
                var detail = presentation.Labels.GetValueOrDefault(key.Type);
                if (specialFeedback is { } feedback && feedback.Layout == revision && feedback.Index == key.Index && feedback.Until > Ticks())
                {
                    if (feedback.State != PcMiraBoxSpecial.Running || state != PcMiraBoxSpecial.Completed) state = feedback.State ?? state;
                    // A slow request can be tried again manually. A missing or unchecked endpoint must be re-detected first.
                    if (feedback.Problem != null && problem == null) problem = feedback.Problem;
                }
                var design = binding.Kind == "Codex" ? PcMiraBoxSpecial.CodexDesign(binding.Action) : null;
                var art = includeArt ? design?.Art : null;
                if (includeArt && binding.Kind == "GitHub" && problem == null) art = special.ReadGitHubIcon(binding.Action);
                return face with {
                    Title = design?.Caption ?? (binding.Kind == "GitHub" ? detail : null) ?? binding.Title,
                    Art = art, Accent = design?.Accent, Group = design?.Group,
                    Mode = problem == null || problem == PcMiraBoxSpecial.Unresponsive && specialOffers[key.Type].Problem == null ? "confirm" : "hardware",
                    UnavailableReason = problem, State = state, Detail = binding.Kind == "Codex" ? detail : null
                };
            }).ToArray(), presentation.Status);
        }

        private Layout? ReadBoundPage(Selection device, string profile, string page, bool follow, bool withArt = false, bool withFaces = false)
        {
            var dir = Path.Combine(root, "profiles", profile);
            using var manifest = Manifest(dir);
            if (manifest == null || !OwnedProfile(manifest.RootElement, device, profile) ||
                !PageIds(manifest.RootElement, profile).Contains(page) ||
                follow && CurrentPage(manifest.RootElement, profile) != page) return null;
            return ReadLayout(device with { Profile = profile }, page, dir, manifest.RootElement, local: true, withArt, withFaces);
        }

        private LocalProfile[] ReadCatalogue(string directory, Selection device, string? savedProfile)
        {
            IEnumerable<string> ProfilePaths()
            {
                yield return Path.Combine(directory, device.Profile);
                if (savedProfile != null && ProfileId(savedProfile) == savedProfile)
                    yield return Path.Combine(directory, savedProfile);
                foreach (var path in Directory.EnumerateDirectories(directory, "*.sdProfile",
                    new EnumerationOptions { AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = true }).Take(128))
                    yield return path;
            }

            string ViewId(string value) =>
                Convert.ToHexStringLower(HMACSHA256.HashData(viewSalt, Encoding.UTF8.GetBytes($"{device.Model}/{device.Serial}/{value}")).AsSpan(0, 16));

            var result = new List<LocalProfile>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var path in ProfilePaths())
            {
                var id = ProfileId(Path.GetFileName(path));
                if (id == null || !seen.Add(id)) continue;
                using var manifest = Manifest(path);
                if (manifest == null || !OwnedProfile(manifest.RootElement, device, id)) continue;
                var profile = manifest.RootElement;
                var pages = PageIds(profile, id);
                var current = CurrentPage(profile, id);
                var options = pages.Select((page, index) => new PcLocalMiraPage(ViewId(id + "/" + page), index + 1)).ToArray();
                var profileId = ViewId(id);
                var preferred = Array.IndexOf(pages, pageChoices.GetValueOrDefault(profileId));
                if (preferred < 0) preferred = Array.IndexOf(pages, current);
                var name = Str(profile, "Name");
                result.Add(new(id, name, current, pages, new(profileId, DisplayTitle(name),
                    options[preferred >= 0 ? preferred : 0].Id, options)));
                if (result.Count == 128) break;
            }
            var visibleIds = result.Select(profile => profile.Record.Id).ToHashSet();
            foreach (var missing in pageChoices.Keys.Where(id => !visibleIds.Contains(id)).ToArray()) pageChoices.Remove(missing);
            return result.OrderBy(profile => profile.Record.Title ?? "", WindowsSceneNames)
                .ThenBy(profile => profile.Id, StringComparer.Ordinal).ToArray();
        }

        // The original .NET Framework helper sorts with Windows NLS. .NET's ICU order
        // places Hangul before Latin on a Korean PC, swapping the visible profile tabs.
        private static readonly IComparer<string> WindowsSceneNames = Comparer<string>.Create((left, right) =>
        {
            var result = CompareStringEx(CultureInfo.CurrentCulture.Name, 1, left, left.Length, right, right.Length, 0, 0, 0);
            return result == 0 ? StringComparer.CurrentCultureIgnoreCase.Compare(left, right) : result - 2;
        });

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int CompareStringEx(string locale, uint flags, string left, int leftLength,
            string right, int rightLength, nint version, nint reserved, nint parameter);

        internal async Task<string> SyncLocalPage(string offerId, string profileId, string pageId, Func<bool> allowed)
        {
            if (controls == null || !allowed()) return SyncUnavailable;
            SyncOffer offer;
            LocalProfile profile;
            string page;
            lock (gate)
            {
                if (syncOffer is not { } latest || latest.Id != offerId || Ticks() - latest.At > 15_000) return SyncChanged;
                var selected = catalogue.SingleOrDefault(candidate => candidate.Record.Id == profileId);
                var index = selected == null ? -1 : Array.FindIndex(selected.Record.Pages, item => item.Id == pageId);
                if (selected == null || index < 0) return SyncChanged;
                offer = latest;
                profile = selected;
                page = profile.PageIds[index];
                if (!SyncOperation.Wait(0)) return "Stream Dock의 이전 요청을 처리 중입니다. 잠시 뒤 다시 선택해 주세요.";
                syncOffer = null;
                Authorize(null);
            }

            var elapsed = Stopwatch.StartNew();
            bool MayContinue() => elapsed.ElapsedMilliseconds < SyncDeadlineMs && allowed() && elapsed.ElapsedMilliseconds < SyncDeadlineMs;
            var operation = Task.Run(() =>
            {
                try { return SwitchPage(offer.Active, profile, page, controls, MayContinue); }
                catch (Exception e) when (Unavailable(e) || e is ElementNotAvailableException or ElementNotEnabledException) { return SyncUnavailable; }
                finally { SyncOperation.Release(); }
            });
            string result;
            try { result = await operation.WaitAsync(TimeSpan.FromMilliseconds(SyncDeadlineMs)); }
            catch (TimeoutException) { return SyncTimedOut; }
            if (result == SyncConfirmed)
            {
                lock (gate)
                {
                    if (allowed() && offer.Active.Device.SameDevice(ReadSelection(root, true)))
                    {
                        pageChoices.Remove(profile.Record.Id);
                        ClearPin(offer.Active.Device);
                    }
                }
            }
            return result;
        }

        private string SwitchPage(Layout source, LocalProfile profile, string page, IPcMiraBoxControls ui, Func<bool> allowed)
        {
            var device = source.Device;
            bool SameDevice(Selection? current) => current != null && current.Model == device.Model && current.Serial == device.Serial;
            Layout? ReadActive()
            {
                var sample = Observe(root, family, currentOnly: true, local: true, presence: presence);
                return sample?.Online == true && sample.Layout is { } layout && SameDevice(layout.Device) &&
                    layout.Device == CurrentSelection() ? layout : null;
            }
            Selection? CurrentSelection()
            {
                try { return ReadSelection(root, true); }
                catch (Exception e) when (Unavailable(e)) { return null; }
            }

            SwitchTarget? Target() => ReadSwitchTarget(device, profile.Id, page);
            var target = Target();
            if (!allowed() || !source.Matches(ReadActive()) || target == null || target.Name != profile.Name ||
                target.Current != profile.Current || !target.Pages.SequenceEqual(profile.PageIds)) return SyncChanged;

            string? WaitFor(Layout expected, Func<Layout, bool> completed, bool waitForProfile)
            {
                var wait = Stopwatch.StartNew();
                while (wait.ElapsedMilliseconds < ReadBackMs && allowed())
                {
                    var current = CurrentSelection();
                    if (current != null && (!SameDevice(current) || current.Profile != expected.Device.Profile &&
                        (!waitForProfile || current.Profile != target.Profile))) return SyncChanged;
                    if ((presence == null ? PhysicalPresence(device) : presence()) != true) return SyncChanged;
                    var active = ReadActive();
                    if (active != null)
                    {
                        var latest = Target();
                        if (!target.Matches(latest)) return SyncChanged;
                        if (completed(active)) return latest?.Current == active.Page && allowed() ? null : SyncChanged;
                        if (!expected.Matches(active)) return SyncChanged;
                    }
                    Thread.Sleep(90);
                }
                return SyncTimedOut;
            }

            var active = source;
            if (source.Device.Profile != target.Profile)
            {
                if (!UniqueProfileName(device, target)) return SyncUnavailable;
                var select = ui.FindProfile(target.Name);
                if (select == null) return SyncUnavailable;
                var next = Target();
                if (!source.Matches(ReadActive()) || !target.Matches(next) || target.Current != next?.Current || !allowed()) return SyncChanged;
                select();
                var result = WaitFor(source, layout => layout.Device.Profile == target.Profile, waitForProfile: true);
                if (result != null) return result;
                if (ReadActive() is not { } switched || switched.Device.Profile != target.Profile) return SyncChanged;
                active = switched;
            }

            if (target.Layout.Matches(active))
            {
                var latest = Target();
                return allowed() && target.Layout.Matches(ReadActive()) && target.Matches(latest) && latest?.Current == target.Page
                    ? SyncConfirmed : SyncChanged;
            }
            var invoke = ui.FindPage(Array.IndexOf(target.Pages, target.Page) + 1, target.Pages.Length);
            if (invoke == null) return SyncPageUnavailable;
            var latestTarget = Target();
            if (!active.Matches(ReadActive()) || !target.Matches(latestTarget) || latestTarget?.Current != active.Page || !allowed())
                return SyncChanged;
            invoke();
            return WaitFor(active, target.Layout.Matches, waitForProfile: false) ?? SyncConfirmed;
        }

        private bool UniqueProfileName(Selection device, SwitchTarget target)
        {
            var directory = Path.Combine(root, "profiles");
            var scanned = 0;
            foreach (var path in Directory.EnumerateDirectories(directory, "*.sdProfile",
                new EnumerationOptions { AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = true }))
            {
                if (++scanned > 4096) return false;
                var id = ProfileId(Path.GetFileName(path));
                if (id == null || id == target.Profile) continue;
                using var profile = Manifest(path);
                if (profile != null && OwnedProfile(profile.RootElement, device, id) && Str(profile.RootElement, "Name") == target.Name)
                    return false;
            }
            return true;
        }

        private SwitchTarget? ReadSwitchTarget(Selection device, string profileId, string page)
        {
            var dir = Path.Combine(root, "profiles", profileId);
            using var manifest = Manifest(dir);
            if (manifest == null) return null;
            var profile = manifest.RootElement;
            var name = Str(profile, "Name");
            if (Str(profile, "DeviceSerialNumber") != device.Serial || Str(profile, "DeviceUUID") != device.Model ||
                name is not { Length: > 0 and <= 256 } || name.Any(char.IsControl)) return null;
            var pages = PageIds(profile, profileId);
            var rawPages = Field(Field(profile, "Pages"), "Pages");
            if (!pages.Contains(page) || rawPages.ValueKind == JsonValueKind.Array && rawPages.GetArrayLength() != pages.Length) return null;
            var layout = ReadLayout(device with { Profile = profileId }, page, dir, profile, local: true);
            return layout == null ? null : new(profileId, page, name, pages, CurrentPage(profile, profileId), layout);
        }

        internal string Press(long layout, int index) => Run(layout, index, null, null, null).GetAwaiter().GetResult();

        internal string PressConfirmed(long layout, int index, Func<bool> connected, Func<string, bool> confirm) =>
            Run(layout, index, connected, confirm, null).GetAwaiter().GetResult();

        internal string PressLocal(long layout, int index, Func<bool> connected, Func<string, bool> confirm) =>
            Run(layout, index, connected, confirm, null).GetAwaiter().GetResult();

        internal Task<string> PressLocalOnMonitor(long layout, int index, Func<bool> connected, Func<string, bool> confirm,
            PcMiraBoxMonitor monitor, string? monitorId, bool localOnly = false, nint hostMonitor = 0) => Run(layout, index, connected, confirm,
                (command, kind, validate) => monitor.LaunchOnDisplay(command.StartInfo(), kind, monitorId, dispatch, connected,
                    validate, hostMonitor, command.Shortcut, command.LocalTarget?.AppId, command.LocalTarget?.Packaged == true ? activatePackage : null),
                localOnly, () => monitor.ResolveTarget(preferences == null ? monitorId : preferences.Read().MonitorId, hostMonitor));

        internal Task<string> PressLocalVolume(long layout, int index, string operation, Func<bool> connected)
        {
            PcMiraBoxHotkey? volume = operation switch
            {
                "down" => new("볼륨 낮추기", 0xae, PcMiraBoxHotkey.Modifiers.None),
                "mute" => new("음소거 전환", 0xad, PcMiraBoxHotkey.Modifiers.None),
                "up" => new("볼륨 높이기", 0xaf, PcMiraBoxHotkey.Modifiers.None),
                _ => null
            };
            return volume == null ? Task.FromResult("지원하지 않는 볼륨 동작입니다.")
                : Run(layout, index, connected, null, null, volume: volume);
        }

        private async Task<string> Run(long layout, int index, Func<bool>? connected, Func<string, bool>? confirm,
            Func<Command, string, Func<string?>, Task<string>>? route, bool localOnly = false,
            Func<PcMiraBoxMonitor.Display?>? target = null, PcMiraBoxHotkey? volume = null)
        {
            if (Interlocked.Exchange(ref running, 1) != 0) return "이전 MiraBox 키 요청을 처리 중입니다.";
            try
            {
                Key? key;
                PcMiraBoxSpecial.Offer? offered;
                lock (gate)
                {
                    var error = Revalidate(layout, index, connected, confirmed: false, out key);
                    if (error != null) return error;
                    offered = specialOffers.GetValueOrDefault(key!.Type);
                }
                var approvedKey = key!;
                if ((volume != null) != (approvedKey.Knob == MiraBoxKnob.Volume))
                    return "이 위치의 볼륨 노브를 확인해 주세요.";
                if (approvedKey.Special != null && (special == null || target == null || offered == null))
                    return "이 키의 동작은 Stream Dock에서 사용할 수 있습니다.";
                if (offered?.Problem is { } pluginProblem) return PcMiraBoxSpecial.Explain(pluginProblem);
                if (localOnly && approvedKey.Special == null && approvedKey.Label is not ("앱" or "폴더"))
                    return OnlineRequired;
                var needsConfirmation = local ? approvedKey.Mode == "confirm" : confirm != null;
                if (needsConfirmation && confirm?.Invoke(approvedKey.Special is { } selected
                    ? $"{selected.Kind} · {selected.Title}" : approvedKey.Hotkey?.Name ?? approvedKey.Label) != true) return "키 실행을 취소했습니다.";

                string? ValidateLaunch()
                {
                    lock (gate)
                    {
                        var error = Revalidate(layout, index, connected, needsConfirmation, out var current);
                        return error ?? (current != approvedKey ? Changed : null);
                    }
                }

                if (approvedKey.Special is { } binding)
                {
                    lock (gate)
                    {
                        if (ValidateLaunch() is string error) return error;
                        specialFeedback = (layout, index, long.MaxValue, PcMiraBoxSpecial.Running, null);
                    }
                    var response = await special!.Press(binding, offered!, target!, ValidateLaunch);
                    lock (gate)
                    {
                        if (revision == layout && specialFeedback is { } feedback && feedback.Index == index && connected?.Invoke() == true)
                            specialFeedback = (layout, index, Ticks() + 15_000, response.State, response.Problem);
                    }
                    return response.Message;
                }

                if ((volume ?? approvedKey.Hotkey) is { } hotkey)
                    return ValidateLaunch() ?? runHotkey!(hotkey);

                Task<string> placement;
                lock (gate)
                {
                    var command = approvedKey.Command!;
                    if (route != null && approvedKey.Label is "앱" or "웹" or "폴더") placement = route(command, approvedKey.Label, ValidateLaunch);
                    else
                    {
                        if (ValidateLaunch() is string error) return error;
                        if (command.LocalTarget is { Packaged: true, AppId: { } appId } && activatePackage != null) activatePackage(appId);
                        else dispatch(command.StartInfo());
                        return approvedKey.Label switch
                        {
                            "웹" => "기본 브라우저에 이 키의 웹 페이지 열기를 요청했습니다.",
                            "폴더" => "파일 탐색기에 이 키의 폴더 열기를 요청했습니다.",
                            _ => "Windows에 이 키의 앱 실행을 요청했습니다."
                        };
                    }
                }
                return await placement;
            }
            catch (Exception e) when (Unavailable(e)) { return "Windows에서 이 키의 동작을 시작하지 못했습니다."; }
            finally { Volatile.Write(ref running, 0); }
        }

        private string? Revalidate(long layout, int index, Func<bool>? connected, bool confirmed, out Key? key)
        {
            key = null;
            const string disconnected = "계정 또는 위젯 연결이 변경되어 요청을 취소했습니다.";
            if ((local || connected != null) && connected?.Invoke() != true) return disconnected;
            var capacity = family == MiraBoxFamily.N4 ? PcMiraBoxModel.N4Keys + PcMiraBoxModel.N4Knobs : 32;
            if (layout <= 0 || layout != revision || index < 0 || index >= capacity || !local && !confirmed && Ticks() - observedAt > 15_000) return Changed;
            Layout? current;
            bool? online;
            if (local)
            {
                var device = ReadLocalSelection(root, family);
                if (device == null) return Changed;
                if (PcMiraBoxModel.Identify(device.Model)?.Family != family) return UnsupportedDevice;
                if (!device.SameDevice(catalogueDevice)) return Changed;
                online = Connection(device);
                var settings = preferences?.Read();
                if (pinned is { } pin)
                {
                    if ((online == true && settings?.SyncDevice != false) || PinFor(device, settings) != pin)
                    {
                        Authorize(null);
                        return Changed;
                    }
                    current = ReadBoundPage(device, pin.Profile, pin.Page, follow: false);
                    if (!device.SameDevice(ReadLocalSelection(root, family))) current = null;
                }
                else
                {
                    current = displayed is { } visible && visible.Device == device
                        ? ReadBoundPage(device, device.Profile, visible.Page, follow: true) : null;
                    if (device != ReadLocalSelection(root, family)) current = null;
                }
            }
            else
            {
                var fresh = Observe(root, family, currentOnly: false, local: false, presence: presence, activeOnly: true);
                online = fresh?.Online;
                current = fresh?.Layout;
                if (current != null && current.Device != ReadSelection(root, false, family)) current = null;
            }
            key = current?.Keys.FirstOrDefault(k => k.Index == index);
            if ((!local && online == false) || current == null || !current.Matches(displayed))
            {
                var changedTarget = local && current != null && displayed != null && current.Device == displayed.Device && current.Page == displayed.Page &&
                    displayed.Keys.FirstOrDefault(k => k.Index == index)?.Command?.LocalTarget is { } previous &&
                    key?.Command?.LocalTarget != previous;
                displayed = null;
                revision = 0;
                return !local && online == false ? "선택한 MiraBox가 이 PC에서 분리되었습니다." : changedTarget ? LocalTargetChanged : Changed;
            }
            if (key == null) return "이 위치에는 등록된 키가 없습니다.";
            if (key.Command == null && key.Special == null &&
                (runHotkey == null || key.Hotkey == null && key.Knob != MiraBoxKnob.Volume))
                return key.UnavailableReason == "local-target-unavailable" ? LocalTargetUnavailable
                : "이 키의 동작은 Stream Dock에서 사용할 수 있습니다.";
            if (!local && confirmed && online != true)
                return "MiraBox 연결을 확인한 뒤 다시 시도해 주세요.";
            return connected?.Invoke() == false ? disconnected : null;
        }
    }

    private static bool? PhysicalPresence(Selection device)
    {
        if (device.Serial == null || PcMiraBoxModel.Identify(device.Model) is not { } model) return null;
        // Query the physical USB parent by the selected device's own serial, including a separate disconnected-device lookup.
        var instance = $@"USB\{model.UsbId}\{device.Serial}";
        var result = CM_Locate_DevNodeW(out _, instance, 0);
        if (result == 0) return true;
        const uint noSuchDevice = 13, includeDisconnected = 1;
        return result == noSuchDevice && CM_Locate_DevNodeW(out _, instance, includeDisconnected) == 0 ? false : null;
    }

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint CM_Locate_DevNodeW(out uint device, string instance, uint flags);
    private static JsonElement Field(JsonElement j, string key) => j.ValueKind == JsonValueKind.Object && j.TryGetProperty(key, out var v) ? v : default;
    private static string? Str(JsonElement j, string key) => Field(j, key) is { ValueKind: JsonValueKind.String } v ? v.GetString() : null;
    private static void Start(ProcessStartInfo info) => Process.Start(info)?.Dispose();
    private static bool Unavailable(Exception e) => e is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or Win32Exception
        or ArgumentException or InvalidOperationException or NotSupportedException or COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException or System.Security.SecurityException;
}
