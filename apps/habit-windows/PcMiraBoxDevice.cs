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

namespace ProPig.Habits;

internal static class PcMiraBoxDevice
{
    private static string Folder(Environment.SpecialFolder id) => Environment.GetFolderPath(id);
    private static readonly string VendorHome = Path.Combine(Folder(Environment.SpecialFolder.ApplicationData), "HotSpot", "StreamDock");
    private static readonly string Windows = Folder(Environment.SpecialFolder.Windows);
    private static readonly string[] ProgramRoots = [Folder(Environment.SpecialFolder.ProgramFilesX86), Folder(Environment.SpecialFolder.ProgramFiles)];
    private static readonly string[] VendorApps = ProgramRoots.Select(p => Path.Combine(p, "StreamDock", "StreamDock.exe")).ToArray();
    private static readonly Reader Installed = new(VendorHome, Start);

    internal static PcMiraBox? Read() => Installed.Read();
    internal static string Press(long layout, int index) => Installed.Press(layout, index);
    internal static Reader CreateLocalReader() => new(VendorHome, Start, local: true);
    internal static string OpenControls()
    {
        try
        {
            var exe = VendorApps.FirstOrDefault(File.Exists);
            if (exe == null) return "이 PC에서 Stream Dock 제어판을 찾지 못했습니다.";
            foreach (var process in Process.GetProcessesByName("StreamDock"))
            {
                using (process)
                {
                    var window = process.MainWindowHandle;
                    if (window == IntPtr.Zero || !exe.Equals(process.MainModule?.FileName, StringComparison.OrdinalIgnoreCase)) continue;
                    ShowWindowAsync(window, IsIconic(window) ? 9 : 5);
                    if (SetForegroundWindow(window)) return "Stream Dock 제어판을 열었습니다.";
                }
            }
            Start(new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe)! });
            return "Windows에 Stream Dock 제어판 열기를 요청했습니다.";
        }
        catch (Exception e) when (Unavailable(e)) { return "Stream Dock 제어판을 열지 못했습니다."; }
    }

    private sealed record Selection(string Model, string? Serial, string Profile);
    private sealed record Command(string Target, string? Argument = null, bool Shell = false)
    {
        internal ProcessStartInfo StartInfo()
        {
            var info = new ProcessStartInfo(Target) { UseShellExecute = Shell };
            if (Argument != null) info.ArgumentList.Add(Argument);
            return info;
        }
    }
    private sealed record Key(int Index, string Label, string Id, string Type, Command? Command)
    {
        public string? BindingHash { get; init; }
        public string Mode => Command == null ? "hardware" : Label is "앱" or "웹" or "폴더" ? "local" : "confirm";
    }
    private sealed record Layout(Selection Device, string Page, Key[] Keys)
    {
        public PcLocalMiraKey[] Faces { get; init; } = [];
        internal bool Matches(Layout? other) => other != null && Device == other.Device && Page == other.Page && Keys.SequenceEqual(other.Keys);
    }
    private sealed record Observation(int Profiles, int Pages, int Keys, bool? Online, Layout? Layout);
    private sealed record LocalProfile(string Id, string? Current, string[] PageIds, PcLocalMiraProfile Record)
    {
        internal PcLocalMiraLocation? Active
        {
            get
            {
                var index = Array.IndexOf(PageIds, Current);
                return index >= 0 ? new(Record.Id, Record.Pages[index].Id) : null;
            }
        }
    }

    internal sealed class Reader(string root, Action<ProcessStartInfo> dispatch, bool local = false,
        Func<bool?>? presence = null, Func<long>? clock = null)
    {
        private readonly object gate = new();
        private readonly byte[] viewSalt = local ? RandomNumberGenerator.GetBytes(16) : [];
        private PcLocalMiraProfile[] profiles = [];
        private PcLocalMiraLocation? browse;
        private Layout? displayed;
        private long revision, observedAt;
        private const string Changed = "키 배치가 변경되었거나 확인 시간이 지났습니다. 현재 페이지를 다시 확인해 주세요.";
        internal const string FollowToRun = "기기 활성 페이지로 돌아간 뒤 키를 실행해 주세요.";
        internal bool IsBrowsing { get { lock (gate) return browse != null; } }

        private long Ticks() => clock?.Invoke() ?? Environment.TickCount64;

        private void Authorize(Layout? available)
        {
            if (available == null || !available.Matches(displayed))
                revision = available == null ? 0 : Math.Max(1L, BitConverter.ToInt64(RandomNumberGenerator.GetBytes(8)) & ((1L << 53) - 1));
            displayed = available;
            observedAt = Ticks();
        }

        internal PcMiraBox? Read()
        {
            lock (gate)
            {
                var sample = Observe(root, currentOnly: local, local: local, presence: presence);
                Authorize(!local && sample?.Online != false ? sample?.Layout : null);
                return sample == null ? null : new(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), sample.Profiles, sample.Pages,
                    sample.Keys, sample.Layout?.Keys.Select(k => new PcSlot(k.Index, k.Label, k.Command != null && sample.Online != false)).ToArray() ?? [],
                    sample.Online, displayed == null ? null : revision);
            }
        }

        internal PcLocalMiraBox ReadLocal()
        {
            lock (gate)
            {
                var sample = ReadLocalView();
                profiles = sample.Profiles;
                return sample;
            }
        }

        internal string BrowseLocalPage(string profileId, string pageId)
        {
            lock (gate)
            {
                if (!profiles.Any(profile => profile.Id == profileId && profile.Pages.Any(page => page.Id == pageId)))
                    return "이 페이지를 찾을 수 없습니다. 새로고침해 주세요.";
                browse = new(profileId, pageId);
                Authorize(null);
                return "";
            }
        }

        internal string FollowLocalPage()
        {
            lock (gate)
            {
                browse = null;
                Authorize(null);
                return "";
            }
        }

        internal void ResetLocalView()
        {
            lock (gate)
            {
                FollowLocalPage();
                profiles = [];
            }
        }

        private PcLocalMiraBox ReadLocalView()
        {
            var time = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            bool? online = null;
            try
            {
                if (local && ReadSelection(root, local: true) is { Model: "XL" } device)
                {
                    online = presence == null ? PhysicalPresence(device) : presence();
                    var directory = Path.Combine(root, "profiles");
                    var catalogue = ReadCatalogue(directory, device);
                    var active = catalogue.FirstOrDefault(profile => profile.Id == device.Profile)?.Active;
                    var selection = browse ?? active;
                    var selected = catalogue.FirstOrDefault(profile => profile.Record.Id == selection?.ProfileId);
                    Layout? layout = null;
                    var index = selected == null ? -1 : Array.FindIndex(selected.Record.Pages, page => page.Id == selection?.PageId);
                    if (selected != null && index >= 0)
                    {
                        var page = selected.PageIds[index];
                        var dir = Path.Combine(directory, selected.Id);
                        using var manifest = Manifest(dir);
                        if (manifest != null && OwnedProfile(manifest.RootElement, device, selected.Id) &&
                            PageIds(manifest.RootElement, selected.Id).Contains(page) &&
                            (browse != null || CurrentPage(manifest.RootElement, selected.Id) == page))
                            layout = ReadLayout(device with { Profile = selected.Id }, page, dir, manifest.RootElement, local: true, withArt: true);
                    }
                    else selection = null;

                    Authorize(browse == null && online != false ? layout : null);
                    return new(time, online, layout != null, displayed == null ? null : revision, selected?.Record.Title, layout?.Faces ?? [],
                        catalogue.Select(profile => profile.Record).ToArray(), active, selection, browse == null);
                }
            }
            catch (Exception e) when (Unavailable(e)) { }
            Authorize(null);
            return new(time, online, false, null, null, [], [], null, null, browse == null);
        }

        private LocalProfile[] ReadCatalogue(string directory, Selection device)
        {
            IEnumerable<string> ProfilePaths()
            {
                yield return Path.Combine(directory, device.Profile);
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
                var preferred = Array.IndexOf(pages, current);
                result.Add(new(id, current, pages, new(ViewId(id), DisplayTitle(Str(profile, "Name")),
                    options[preferred >= 0 ? preferred : 0].Id, options)));
                if (result.Count == 16) break;
            }
            return result.OrderBy(profile => profile.Id, StringComparer.Ordinal).ToArray();
        }

        internal string Press(long layout, int index) => Run(layout, index, null, null);

        internal string PressLocal(long layout, int index, Func<bool> connected, Func<string, bool> confirm) =>
            Run(layout, index, connected, confirm);

        private string Run(long layout, int index, Func<bool>? connected, Func<string, bool>? confirm)
        {
            lock (gate)
            {
                var error = Revalidate(layout, index, connected, out var key);
                if (error != null) return error;
                if (local && key!.Mode == "confirm")
                {
                    if (confirm?.Invoke(key.Label) != true) return "키 실행을 취소했습니다.";
                    error = Revalidate(layout, index, connected, out key);
                    if (error != null) return error;
                }
                if (local && connected?.Invoke() != true) return "기존 계정으로 다시 연결해 주세요.";
                try
                {
                    dispatch(key!.Command!.StartInfo());
                    return key.Label switch
                    {
                        "웹" => "기본 브라우저에 이 키의 웹 페이지 열기를 요청했습니다.",
                        "폴더" => "파일 탐색기에 이 키의 폴더 열기를 요청했습니다.",
                        "GitHub" => "기본 브라우저에 GitHub 알림 페이지 열기를 요청했습니다.",
                        _ => "Windows에 이 키의 앱 실행을 요청했습니다."
                    };
                }
                catch (Exception e) when (Unavailable(e)) { return "Windows에서 이 키의 동작을 시작하지 못했습니다."; }
            }
        }

        private string? Revalidate(long layout, int index, Func<bool>? connected, out Key? key)
        {
            key = null;
            if (local && connected?.Invoke() != true) return "기존 계정으로 다시 연결해 주세요.";
            if (local && browse != null) return FollowToRun;
            if (layout <= 0 || layout != revision || index is < 0 or >= 32 || Ticks() - observedAt > 15_000) return Changed;
            var fresh = Observe(root, currentOnly: true, local: local, presence: presence);
            if (fresh?.Online == false || fresh?.Layout is not { } current || !current.Matches(displayed))
            {
                displayed = null;
                revision = 0;
                return fresh?.Online == false ? "선택한 MiraBox가 이 PC에서 분리되었습니다." : Changed;
            }
            key = current.Keys.FirstOrDefault(k => k.Index == index);
            if (key == null) return "이 위치에는 등록된 키가 없습니다.";
            if (key.Command == null) return "이 키의 동작은 Stream Dock에서 사용할 수 있습니다.";
            return local && key.Mode == "local" && fresh.Online != true ? "MiraBox 연결을 확인한 뒤 다시 시도해 주세요." : null;
        }
    }

    private static Selection? ReadSelection(string root, bool local)
    {
        var configDirectory = Path.Combine(root, "config");
        if (local && (!PlainDirectory(root) || !PlainDirectory(configDirectory) || !PlainDirectory(Path.Combine(root, "profiles")))) return null;
        var config = Encoding.UTF8.GetString(ReadBytes(Path.Combine(configDirectory, "StreamDockConfig.ini"), 131072)).TrimStart('\uFEFF');
        var model = Setting(config, "StreamDockCurrentDevice", "Device");
        if (model == null || !Regex.IsMatch(model, @"\A[A-Za-z0-9 _\[\]-]{1,64}\z")) return null;
        var serial = Setting(config, "StreamDockCurrentDevice", model + @"\SerialNumber");
        if (serial != null && !Regex.IsMatch(serial, @"\A[A-Za-z0-9_-]{1,80}\z")) return null;
        var section = model.Replace("[", "").Replace("]", "").Replace(" ", "") + serial + "DeviceConfig";
        var selected = ProfileId(Setting(config, section, "sdProfileName"));
        return selected == null ? null : new(model, serial, selected);
    }

    private static bool OwnedProfile(JsonElement profile, Selection device, string id)
    {
        var owner = Str(profile, "DeviceSerialNumber");
        return Str(profile, "DeviceUUID") == device.Model &&
            (string.IsNullOrEmpty(owner) ? id == device.Profile : owner == device.Serial);
    }

    private static string[] PageIds(JsonElement profile, string id)
    {
        var listed = Field(Field(profile, "Pages"), "Pages");
        var ids = listed.ValueKind == JsonValueKind.Array
            ? listed.EnumerateArray().Take(256).Where(page => page.ValueKind == JsonValueKind.String).Select(page => ProfileId(page.GetString()))
                .OfType<string>().Distinct(StringComparer.Ordinal).ToArray() : [];
        return ids.Length == 0 ? [id] : ids;
    }

    private static string? CurrentPage(JsonElement profile, string id)
    {
        var pages = Field(profile, "Pages");
        return pages.ValueKind == JsonValueKind.Undefined ? id : ProfileId(Str(pages, "Current"));
    }

    private static string? PageDirectory(string profileDirectory, string profileId, string page, bool local)
    {
        if (page == profileId) return profileDirectory;
        var children = Path.Combine(profileDirectory, "profiles");
        return local && (!Directory.Exists(children) || !PlainDirectory(children)) ? null : Path.Combine(children, page);
    }

    private static Layout? ReadLayout(Selection device, string page, string dir, JsonElement profile, bool local, bool withArt = false)
    {
        var pageDir = PageDirectory(dir, device.Profile, page, local);
        if (pageDir == null) return null;
        using var child = pageDir == dir ? null : Manifest(pageDir);
        var actions = Field(pageDir == dir ? profile : child?.RootElement ?? default, "Actions");
        return actions.ValueKind == JsonValueKind.Object ? BuildLayout(device, page, dir, pageDir, actions, local, withArt) : null;
    }

    private static Layout? BuildLayout(Selection device, string page, string dir, string pageDir, JsonElement actions, bool local, bool withArt)
    {
        var keys = new List<Key>();
        var faces = new List<PcLocalMiraKey>();
        var seen = new HashSet<int>();
        foreach (var action in actions.EnumerateObject())
        {
            if (!Coordinate(action.Name, out var x, out var y) || action.Value.ValueKind != JsonValueKind.Object) continue;
            // The XL profile uses column,row. Its panel has 8 columns and 4 rows.
            if (x >= 8 || y >= 4 || !seen.Add(y * 8 + x)) return null;
            var key = Binding(y * 8 + x, action.Value);
            if (local)
                key = key with { BindingHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(action.Value.GetRawText()))) };
            keys.Add(key);
            if (withArt) faces.Add(Face(key, action.Value, dir, pageDir));
        }
        return new(device, page, keys.OrderBy(k => k.Index).ToArray()) { Faces = faces.ToArray() };
    }

    private static Observation? Observe(string root, bool currentOnly = false, bool local = false, Func<bool?>? presence = null)
    {
        try
        {
            if (ReadSelection(root, local) is not { } device) return null;
            var directory = Path.Combine(root, "profiles");
            var online = presence == null ? PhysicalPresence(device) : presence();
            var profileCount = 0;
            var pageCount = 0;
            var keyCount = 0;
            Layout? current = null;
            IEnumerable<string> paths = currentOnly ? [Path.Combine(directory, device.Profile)] : Directory.EnumerateDirectories(directory,
                "*.sdProfile", new EnumerationOptions { AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = true });
            foreach (var dir in paths.Take(4096))
            {
                var id = ProfileId(Path.GetFileName(dir));
                if (id == null) continue;
                using var manifest = Manifest(dir);
                if (manifest == null) continue;
                var profile = manifest.RootElement;
                if (!OwnedProfile(profile, device, id)) continue;
                profileCount++;
                var selectedPage = CurrentPage(profile, id);
                foreach (var page in PageIds(profile, id))
                {
                    if (currentOnly && page != selectedPage) continue;
                    var pageDirectory = PageDirectory(dir, id, page, local);
                    if (pageDirectory == null) continue;
                    using var child = page == id ? null : Manifest(pageDirectory);
                    var actions = Field(page == id ? profile : child?.RootElement ?? default, "Actions");
                    if (actions.ValueKind != JsonValueKind.Object) continue;
                    pageCount++;
                    keyCount += actions.EnumerateObject().Count(action =>
                        Coordinate(action.Name, out _, out _) && action.Value.ValueKind == JsonValueKind.Object);
                    if (id == device.Profile && page == selectedPage && device.Model == "XL")
                        current = BuildLayout(device, page, dir, pageDirectory, actions, local, withArt: false);
                }
            }
            return new(profileCount, pageCount, keyCount, online, current);
        }
        catch (Exception e) when (Unavailable(e)) { return null; }
    }

    private static string? Setting(string ini, string section, string key)
    {
        using var reader = new StringReader(ini);
        bool selected = false;
        string? result = null;
        while (reader.ReadLine()?.Trim() is string line)
        {
            if (line.StartsWith('[') && line.EndsWith(']')) selected = line[1..^1].Equals(section, StringComparison.OrdinalIgnoreCase);
            else if (selected && line.IndexOf('=') is var split && split > 0 && line[..split].Trim().Equals(key, StringComparison.OrdinalIgnoreCase))
            {
                if (result != null) return null;
                result = line[(split + 1)..].Trim().Trim('"');
            }
        }
        return string.IsNullOrEmpty(result) ? null : result;
    }

    private static string? ProfileId(string? value)
    {
        if (value == null || !Regex.IsMatch(value, @"\A[a-z0-9-]{1,96}(?:\.sdprofile)?\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) return null;
        return value.Split('.')[0].ToLowerInvariant() + ".sdprofile";
    }

    private static bool Coordinate(string field, out int x, out int y)
    {
        x = y = -1;
        var parts = field.Split(',');
        return parts.Length == 2 && int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out x)
            && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out y) && x < 64 && y < 64
            && field == FormattableString.Invariant($"{x},{y}");
    }

    private static byte[] ReadBytes(string path, int limit)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException();
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (stream.Length < 1 || stream.Length > limit) throw new InvalidDataException();
        var data = new byte[(int)stream.Length];
        stream.ReadExactly(data);
        return data;
    }

    private static JsonDocument? Manifest(string directory)
    {
        try
        {
            if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0) return null;
            var data = ReadBytes(Path.Combine(directory, "manifest.json"), 2 * 1024 * 1024);
            var offset = data.AsSpan().StartsWith(Encoding.UTF8.Preamble) ? Encoding.UTF8.Preamble.Length : 0;
            return JsonDocument.Parse(data.AsMemory(offset), new JsonDocumentOptions { MaxDepth = 32, AllowDuplicateProperties = false });
        }
        catch (Exception e) when (Unavailable(e)) { return null; }
    }

    private static bool PlainDirectory(string path) =>
        (File.GetAttributes(path) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) == FileAttributes.Directory;

    private static PcLocalMiraKey Face(Key key, JsonElement action, string profile, string page)
    {
        var states = Field(action, "States");
        var active = Field(action, "State");
        var index = 0;
        if (active.ValueKind == JsonValueKind.Number) active.TryGetInt32(out index);
        else if (active.ValueKind == JsonValueKind.String) int.TryParse(active.GetString(), NumberStyles.None, CultureInfo.InvariantCulture, out index);
        var state = states.ValueKind == JsonValueKind.Array && states.GetArrayLength() > 0
            ? states[index >= 0 && index < states.GetArrayLength() ? index : 0] : default;
        var name = Str(state, "Image");
        string? art = null;
        if (name is { Length: <= 160 } && Regex.IsMatch(name, @"\A[\p{L}\p{N} _.-]+\.(png|jpe?g|bmp|gif|ico)\z",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            art = ReadArt(page, name) ?? (profile == page ? null : ReadArt(profile, name));
        return new(key.Index, key.Label, DisplayTitle(Str(state, "Title")), art, key.Mode);
    }

    private static string? DisplayTitle(string? value)
    {
        if (value == null) return null;
        var title = Regex.Replace(value, @"[\s\p{Cc}\p{Cf}]+", " ").Trim();
        const int limit = 96;
        if (title.Length > limit) title = title[..(char.IsHighSurrogate(title[limit - 1]) ? limit - 1 : limit)];
        return title.Length == 0 ? null : title;
    }

    private static string? ReadArt(string directory, string name)
    {
        try
        {
            var images = Path.Combine(directory, "Images");
            if (!PlainDirectory(images)) return null;
            using var source = new MemoryStream(ReadBytes(Path.Combine(images, name), 512 * 1024));
            const int edge = 56;
            using var ico = name.EndsWith(".ico", StringComparison.OrdinalIgnoreCase) ? new Icon(source, edge, edge) : null;
            using var image = ico?.ToBitmap() ?? Image.FromStream(source);
            if (image.Width is < 1 or > 1024 || image.Height is < 1 or > 1024) return null;
            // A fixed-size raster strips metadata and keeps the entire 32-key reply bounded.
            var scale = edge / (double)Math.Max(image.Width, image.Height);
            var width = Math.Max(1, (int)Math.Round(image.Width * scale));
            var height = Math.Max(1, (int)Math.Round(image.Height * scale));
            using var icon = new Bitmap(width, height, PixelFormat.Format32bppArgb);
            using (var graphics = Graphics.FromImage(icon))
            {
                graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                graphics.DrawImage(image, 0, 0, width, height);
            }
            using var png = new MemoryStream();
            icon.Save(png, ImageFormat.Png);
            return png.Length <= 14 * 1024 ? Convert.ToBase64String(png.ToArray()) : null;
        }
        catch (Exception e) when (Unavailable(e) || e is ExternalException or OutOfMemoryException) { return null; }
    }

    private const string GitHubPrefix = "com.local.mirabox.github.";
    private static Key Binding(int index, JsonElement action)
    {
        var uuid = Str(action, "UUID") ?? "";
        var id = Str(action, "ActionID") ?? "";
        var settings = Field(action, "Settings");
        Command? command = null;
        string label;
        if (uuid == "com.hotspot.streamdock.system.website")
        {
            label = "웹";
            var path = Str(settings, "path");
            if (Field(settings, "openInBrowser").ValueKind == JsonValueKind.True && string.IsNullOrEmpty(Str(settings, "browser"))
                && path is { Length: > 0 and <= 8192 } && !path.Any(char.IsControl) && path.IndexOfAny(['"', '\\']) < 0
                && Uri.TryCreate(path, UriKind.Absolute, out var url) && url.Scheme is "http" or "https"
                && url.Host.Length > 0 && url.UserInfo.Length == 0)
                command = new(url.AbsoluteUri, Shell: true);
        }
        else if (uuid == "com.hotspot.streamdock.system.open")
        {
            label = "앱";
            try
            {
                var path = LocalPath(Str(settings, "path"));
                if (path != null && Directory.Exists(path))
                {
                    label = "폴더";
                    command = new(Path.Combine(Windows, "explorer.exe"), path);
                }
                else if (path != null && File.Exists(path)) command = App(path);
            }
            catch (Exception e) when (Unavailable(e)) { }
        }
        else if (uuid.StartsWith(GitHubPrefix, StringComparison.Ordinal))
        {
            label = "GitHub";
            if (uuid == GitHubPrefix + "notifications") command = new("https://github.com/notifications", Shell: true);
        }
        else if (uuid.StartsWith("com.local.mirabox.codex.desktop.", StringComparison.Ordinal)) label = "Codex";
        else if (uuid == "com.hotspot.streamdock.system.hotkey") label = "단축키";
        else label = "동작";
        if (Str(action, "Controller") is not (null or "" or "Keypad") || id.Length > 128 || uuid.Length > 200) command = null;
        return new(index, label, id, uuid, command);
    }

    private static string? LocalPath(string? text)
    {
        if (text is not { Length: >= 3 and <= 2048 } || !char.IsAsciiLetter(text[0]) || text[1] != ':'
            || text[2] is not ('\\' or '/') || text.AsSpan(2).Contains(':') || text.Contains('"') || text.Any(char.IsControl)) return null;
        return Path.GetFullPath(text);
    }

    private static readonly HashSet<string> AllowedApps = BuildAppPaths();
    private static HashSet<string> BuildAppPaths()
    {
        var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string local = Folder(Environment.SpecialFolder.LocalApplicationData), roaming = Folder(Environment.SpecialFolder.ApplicationData);
        foreach (var prefix in ProgramRoots)
            foreach (var relative in new[] { @"Google\Chrome\Application\chrome.exe", @"Microsoft\Edge\Application\msedge.exe",
                @"Mozilla Firefox\firefox.exe", @"Kakao\KakaoTalk\KakaoTalk.exe", @"Aside\Application\Aside.exe", @"Proton\VPN\ProtonVPN.Launcher.exe" })
                allowed.Add(Path.Combine(prefix, relative));
        foreach (var relative in new[] { @"GitHubDesktop\GitHubDesktop.exe", @"Google\Chrome\Application\chrome.exe", @"Aside\Application\Aside.exe",
            @"Slack\slack.exe", @"Programs\Microsoft VS Code\Code.exe", @"Programs\Antigravity\Antigravity.exe" })
            allowed.Add(Path.Combine(local, relative));
        allowed.Add(Path.Combine(roaming, @"Telegram Desktop\Telegram.exe"));
        foreach (var name in new[] { "Slack.exe", "Codex.exe", "Claude.exe" }) allowed.Add(Path.Combine(local, "Microsoft", "WindowsApps", name));
        allowed.UnionWith(VendorApps);
        allowed.Add(Path.Combine(Environment.SystemDirectory, "notepad.exe"));
        allowed.Add(Path.Combine(Environment.SystemDirectory, "Taskmgr.exe"));
        return allowed;
    }

    private static Command? App(string path)
    {
        string? argument = null;
        if (Path.GetExtension(path).Equals(".lnk", StringComparison.OrdinalIgnoreCase))
        {
            var type = Type.GetTypeFromProgID("WScript.Shell");
            if (type == null) return null;
            dynamic? shell = null, link = null;
            try
            {
                shell = Activator.CreateInstance(type);
                if (shell == null) return null;
                link = shell.CreateShortcut(path);
                if (LocalPath((string?)link.TargetPath) is not string target || !File.Exists(target)) return null;
                path = target;
                string args = (string?)link.Arguments ?? "";
                if (args != "")
                {
                    if (!Path.GetFileName(path).Equals("Aside.exe", StringComparison.OrdinalIgnoreCase)
                        || args is not ("--source-shortcut-location=start-menu" or "--source-shortcut-location=desktop" or "--source-shortcut-location=taskbar")) return null;
                    argument = args;
                }
            }
            finally
            {
                if (link != null) Marshal.FinalReleaseComObject((object)link);
                if (shell != null) Marshal.FinalReleaseComObject((object)shell);
            }
        }
        return AllowedApps.Contains(path) ? new(path, argument) : null;
    }

    private static bool? PhysicalPresence(Selection device)
    {
        if (device.Model != "XL" || device.Serial == null) return null;
        // Query the physical USB parent by the selected device's own serial, including a separate disconnected-device lookup.
        var instance = @"USB\VID_5548&PID_1028\" + device.Serial;
        var result = CM_Locate_DevNodeW(out _, instance, 0);
        if (result == 0) return true;
        const uint noSuchDevice = 13, includeDisconnected = 1;
        return result == noSuchDevice && CM_Locate_DevNodeW(out _, instance, includeDisconnected) == 0 ? false : null;
    }

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint CM_Locate_DevNodeW(out uint device, string instance, uint flags);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(IntPtr window, int command);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);
    private static JsonElement Field(JsonElement j, string key) => j.ValueKind == JsonValueKind.Object && j.TryGetProperty(key, out var v) ? v : default;
    private static string? Str(JsonElement j, string key) => Field(j, key) is { ValueKind: JsonValueKind.String } v ? v.GetString() : null;
    private static void Start(ProcessStartInfo info) => Process.Start(info)?.Dispose();
    private static bool Unavailable(Exception e) => e is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or Win32Exception
        or ArgumentException or InvalidOperationException or NotSupportedException or COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException or System.Security.SecurityException;
}
