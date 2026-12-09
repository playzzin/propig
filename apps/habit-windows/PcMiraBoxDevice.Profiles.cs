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
    private static Selection? ReadSelection(string root, bool local, MiraBoxFamily? family = null)
    {
        var configDirectory = Path.Combine(root, "config");
        if (local && (!PlainDirectory(root) || !PlainDirectory(configDirectory))) return null;
        var config = Encoding.UTF8.GetString(ReadBytes(Path.Combine(configDirectory, "StreamDockConfig.ini"), 131072)).TrimStart('\uFEFF');
        const string devices = "StreamDockCurrentDevice", serialKey = @"\SerialNumber";
        var model = Setting(config, devices, "Device");
        if (model == null || !Regex.IsMatch(model, @"\A[A-Za-z0-9 _\[\]-]{1,64}\z")) return null;
        var useRegistered = family != null && PcMiraBoxModel.Identify(model)?.Family != family;
        if (useRegistered)
        {
            // Each device keeps its own selected profile even while the vendor UI shows another dock.
            var registered = Section(config, devices)
                .Where(item => item.Key.EndsWith(serialKey, StringComparison.OrdinalIgnoreCase))
                .Select(item => item.Key[..^serialKey.Length])
                .Where(name => PcMiraBoxModel.Identify(name)?.Family == family)
                .Distinct(StringComparer.OrdinalIgnoreCase).Take(2).ToArray();
            if (registered.Length != 1)
                return local && registered.Length == 0 && PcMiraBoxModel.Identify(model) == null ? new(model, null, "") : null;
            model = registered[0];
        }
        if (local && !PlainDirectory(Path.Combine(root, "profiles"))) return null;
        var serial = Setting(config, devices, model + serialKey);
        if (serial == null && (useRegistered || PcMiraBoxModel.Identify(model)?.Family == MiraBoxFamily.N4)) return null;
        if (serial != null && !Regex.IsMatch(serial, @"\A[A-Za-z0-9_-]{1,80}\z")) return null;
        var section = model.Replace("[", "").Replace("]", "").Replace(" ", "") + serial + "DeviceConfig";
        var selected = ProfileId(Setting(config, section, "sdProfileName"));
        return selected == null ? null : new(model, serial, selected);
    }

    private static Selection? ReadLocalSelection(string root, MiraBoxFamily family)
    {
        var configDirectory = Path.Combine(root, "config");
        var profiles = Path.Combine(root, "profiles");
        if (!PlainDirectory(root) || !PlainDirectory(profiles)) return null;
        var configFile = Path.Combine(configDirectory, "StreamDockConfig.ini");
        var configured = PlainDirectory(configDirectory) && File.Exists(configFile)
            ? ReadSelection(root, true, family) : null;
        if (configured != null && PcMiraBoxModel.Identify(configured.Model)?.Family == family) return configured;

        const string serialSuffix = @"\SerialNumber";
        var config = PlainDirectory(configDirectory) && File.Exists(configFile)
            ? Encoding.UTF8.GetString(ReadBytes(configFile, 131072)).TrimStart('\uFEFF') : "";
        var registrations = Section(config, "StreamDockCurrentDevice")
            .Where(item => item.Key.EndsWith(serialSuffix, StringComparison.OrdinalIgnoreCase))
            .Select(item => (Model: item.Key[..^serialSuffix.Length], Serial: item.Value))
            .Where(item => PcMiraBoxModel.Identify(item.Model)?.Family == family)
            .Distinct().Take(2).ToArray();
        if (registrations.Length > 1) return configured;
        if (configured != null && Setting(config, "StreamDockCurrentDevice", configured.Model + serialSuffix) != null) return configured;

        // Stored profiles can outlive Stream Dock's active-device record. Only use an unambiguous device.
        Selection? saved = null;
        foreach (var directory in Directory.EnumerateDirectories(profiles, "*.sdProfile").Order(StringComparer.Ordinal).Take(256))
        {
            var id = ProfileId(Path.GetFileName(directory));
            using var manifest = Manifest(directory);
            if (id == null || manifest == null) continue;
            var profile = manifest.RootElement;
            var model = Str(profile, "DeviceUUID");
            var serial = Str(profile, "DeviceSerialNumber");
            if (model == null || PcMiraBoxModel.Identify(model)?.Family != family || serial == null ||
                !Regex.IsMatch(serial, @"\A[A-Za-z0-9_-]{1,80}\z") || CurrentPage(profile, id) == null) continue;
            if (registrations.Length == 1 && (model, serial) != registrations[0]) continue;
            var entry = new Selection(model, serial, id);
            if (saved != null && !saved.SameDevice(entry)) return configured;
            saved ??= entry;
        }
        return saved ?? configured;
    }

    private static bool OwnedProfile(JsonElement profile, Selection device, string id)
    {
        var owner = Str(profile, "DeviceSerialNumber");
        return Str(profile, "DeviceUUID") == device.Model && (string.IsNullOrEmpty(owner)
            ? device.Model == "XL" && id == device.Profile : owner == device.Serial);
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

    private static Layout? ReadLayout(Selection device, string page, string dir, JsonElement profile, bool local,
        bool withArt = false, bool withFaces = false)
    {
        var pageDir = PageDirectory(dir, device.Profile, page, local);
        if (pageDir == null) return null;
        using var child = pageDir == dir ? null : Manifest(pageDir);
        var actions = Field(pageDir == dir ? profile : child?.RootElement ?? default, "Actions");
        var ownedLocal = local && device.Serial != null && Str(profile, "DeviceSerialNumber") == device.Serial;
        return actions.ValueKind == JsonValueKind.Object ? BuildLayout(device, page, dir, pageDir, actions, local, ownedLocal, withArt, withFaces) : null;
    }

    private static Layout? BuildLayout(Selection device, string page, string dir, string pageDir, JsonElement actions, bool local,
        bool ownedLocal, bool withArt, bool withFaces = false)
    {
        if (PcMiraBoxModel.Identify(device.Model) is not { } model) return null;
        var keys = new List<Key>();
        var faces = new List<PcLocalMiraKey>();
        var seen = new HashSet<int>();
        foreach (var action in actions.EnumerateObject())
        {
            if (!Coordinate(action.Name, out var x, out var y) || action.Value.ValueKind != JsonValueKind.Object) continue;
            var index = PcMiraBoxModel.Slot(model.Family, x, y);
            if (index < 0 || !seen.Add(index)) return null;
            var key = model.Family == MiraBoxFamily.N4 && index >= PcMiraBoxModel.N4Keys
                ? KnobBinding(index, action.Value, ownedLocal)
                : Binding(index, action.Value, local, ownedLocal);
            key = key with { BindingHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(action.Value.GetRawText()))) };
            keys.Add(key);
            if (withFaces) faces.Add(Face(key, action.Value, dir, pageDir, withArt));
        }
        return new(device, page, keys.OrderBy(k => k.Index).ToArray()) { Faces = faces.ToArray() };
    }

    private static Observation? Observe(string root, MiraBoxFamily family, bool currentOnly = false, bool local = false, Func<bool?>? presence = null,
        bool activeOnly = false)
    {
        try
        {
            if (ReadSelection(root, local, family) is not { } device || PcMiraBoxModel.Identify(device.Model)?.Family != family) return null;
            var directory = Path.Combine(root, "profiles");
            var online = presence == null ? PhysicalPresence(device) : presence();
            if (activeOnly)
            {
                var dir = Path.Combine(directory, device.Profile);
                using var manifest = Manifest(dir);
                if (manifest == null || !OwnedProfile(manifest.RootElement, device, device.Profile) ||
                    CurrentPage(manifest.RootElement, device.Profile) is not { } page || !PageIds(manifest.RootElement, device.Profile).Contains(page))
                    return null;
                return new(0, 0, 0, online, ReadLayout(device, page, dir, manifest.RootElement, local));
            }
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
                        Coordinate(action.Name, out var x, out var y) && PcMiraBoxModel.Slot(family, x, y) >= 0 && action.Value.ValueKind == JsonValueKind.Object);
                    if (id == device.Profile && page == selectedPage)
                        current = BuildLayout(device, page, dir, pageDirectory, actions, local,
                            local && device.Serial != null && Str(profile, "DeviceSerialNumber") == device.Serial, withArt: false);
                }
            }
            return new(profileCount, pageCount, keyCount, online, current);
        }
        catch (Exception e) when (Unavailable(e)) { return null; }
    }

    private static IEnumerable<KeyValuePair<string, string>> Section(string ini, string section)
    {
        using var reader = new StringReader(ini);
        bool selected = false;
        while (reader.ReadLine()?.Trim() is string line)
        {
            if (line.StartsWith('[') && line.EndsWith(']')) selected = line[1..^1].Equals(section, StringComparison.OrdinalIgnoreCase);
            else if (selected && line.IndexOf('=') is var split && split > 0)
                yield return new(line[..split].Trim(), line[(split + 1)..].Trim().Trim('"'));
        }
    }

    private static string? Setting(string ini, string section, string key)
    {
        var values = Section(ini, section).Where(item => item.Key.Equals(key, StringComparison.OrdinalIgnoreCase))
            .Select(item => item.Value).Take(2).ToArray();
        return values is [{ Length: > 0 } value] ? value : null;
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

    private static PcLocalMiraKey Face(Key key, JsonElement action, string profile, string page, bool withArt)
    {
        if (key.Label is "GitHub" or "Codex") return new(key.Index, key.Label, null, null, "hardware", "physical-only");
        var states = Field(action, "States");
        var active = Field(action, "State");
        var index = 0;
        if (active.ValueKind == JsonValueKind.Number) active.TryGetInt32(out index);
        else if (active.ValueKind == JsonValueKind.String) int.TryParse(active.GetString(), NumberStyles.None, CultureInfo.InvariantCulture, out index);
        var state = states.ValueKind == JsonValueKind.Array && states.GetArrayLength() > 0
            ? states[index >= 0 && index < states.GetArrayLength() ? index : 0] : default;
        var name = Str(state, "Image");
        string? art = null;
        if (withArt && name is { Length: <= 160 } && Regex.IsMatch(name, @"\A[\p{L}\p{N} _.-]+\.(png|jpe?g|bmp|gif|ico)\z",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            art = ReadArt(Path.Combine(page, "Images"), name) ?? (profile == page ? null : ReadArt(Path.Combine(profile, "Images"), name));
        var animation = key.Label == "웹" ? name switch
        {
            "neon-web-google-spin.gif" => "google",
            "neon-web-youtube-play.gif" => "youtube",
            "propig-xl-motion.gif" => "propig",
            _ => null
        } : null;
        var webTitle = key.WebHost?.StartsWith("www.", StringComparison.OrdinalIgnoreCase) == true ? key.WebHost[4..] : key.WebHost;
        var localName = key.Command?.LocalTarget is { } target ? Path.GetFileNameWithoutExtension((target.Folder ?? target.Executable).TrimEnd('\\', '/')) : null;
        var title = DisplayTitle(Str(state, "Title")) ?? DisplayTitle(webTitle) ?? DisplayTitle(localName) ?? DisplayTitle(Str(action, "Name"));
        return new(key.Index, key.Label, title, art, key.Mode, key.UnavailableReason,
            Animation: animation, Detail: key.Hotkey?.Name, Knob: key.Knob);
    }

    private static string? DisplayTitle(string? value)
    {
        if (value == null) return null;
        var title = Regex.Replace(value, @"[\s\p{Cc}\p{Cf}]+", " ").Trim();
        const int limit = 96;
        if (title.Length > limit) title = title[..(char.IsHighSurrogate(title[limit - 1]) ? limit - 1 : limit)];
        return title.Length == 0 ? null : title;
    }

    internal static string? ReadArt(string images, string name)
    {
        try
        {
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
}
