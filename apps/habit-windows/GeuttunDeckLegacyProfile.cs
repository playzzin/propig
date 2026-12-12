using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;

namespace ProPig.Habits;

// Reads one profile explicitly chosen by the user. It does not inspect installed devices, invoke
// a vendor plugin, resolve a shortcut, probe app targets, or enumerate any other profile.
internal static class GeuttunDeckLegacyProfile
{
    private const int ManifestLimit = 1024 * 1024, TotalManifestLimit = 8 * 1024 * 1024;
    private const int ImageLimit = 4 * 1024 * 1024, TotalImageLimit = 32 * 1024 * 1024;
    private const string Prefix = "com.hotspot.streamdock.";
    private const string WidgetProtocol = "propig-widgets:", CodexPrefix = "com.local.mirabox.codex.desktop.", GitHubPrefix = "com.local.mirabox.github.";
    private static readonly HashSet<string> CommandHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "cmd", "powershell", "powershell_ise", "pwsh", "wsl", "bash", "sh", "wscript", "cscript", "mshta",
        "rundll32", "regsvr32", "wmic", "msiexec", "schtasks"
    };
    private sealed class Budget
    {
        internal long ManifestBytes, ImageBytes;
        internal Dictionary<string, string?> Images = new(StringComparer.OrdinalIgnoreCase);
    }
    private sealed record CodexFace(string Caption, string? Accent, Lazy<string?> Art);
    private static readonly Lazy<Dictionary<string, CodexFace>> CodexFaces = new(() =>
    {
        var assembly = typeof(GeuttunDeckLegacyProfile).Assembly;
        using var metadata = assembly.GetManifestResourceStream("MiraBox.Codex.desktop-design.json");
        var result = new Dictionary<string, CodexFace>(StringComparer.Ordinal);
        if (metadata == null) return result;
        using var doc = JsonDocument.Parse(metadata);
        foreach (var row in doc.RootElement.EnumerateObject())
        {
            if (row.Name.Length is < 1 or > 24 || !row.Name.All(char.IsAsciiLetterOrDigit) ||
                Text(row.Value, "caption") is not {Length: > 0} caption) continue;
            var fixedResource = "MiraBox.Codex." + row.Name + ".png";
            result.Add(CodexPrefix + row.Name, new(caption, Text(row.Value, "accent"), new(() =>
            {
                using var png = assembly.GetManifestResourceStream(fixedResource);
                return png == null ? null : GeuttunDeckArtwork.Import(png);
            })));
        }
        return result;
    });

    internal static GeuttunDeckTransferData Read(string directory)
    {
        if (!DrivePath(directory)) throw Bad("이 PC에서 .sdProfile 폴더 또는 manifest.json을 선택해 주세요.");
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        if (new DriveInfo(Path.GetPathRoot(root)!).DriveType is not (DriveType.Fixed or DriveType.Removable or DriveType.CDRom or DriveType.Ram))
            throw Bad("로컬 드라이브에서 프로필을 선택해 주세요.");
        if (Path.GetFileName(root).Equals("manifest.json", StringComparison.OrdinalIgnoreCase))
            root = Path.GetDirectoryName(root) ?? throw Bad("프로필 폴더가 없습니다.");
        var leaf = Path.GetFileName(root);
        if (!leaf.EndsWith(".sdProfile", StringComparison.OrdinalIgnoreCase)) throw Bad(".sdProfile 폴더를 선택해 주세요.");
        var profileId = SourceId(leaf);
        CheckPath(root);
        var budget = new Budget();
        using var document = Manifest(root, budget);
        var profile = document.RootElement;
        if (!string.Equals(Text(profile, "DeviceUUID"), "XL", StringComparison.OrdinalIgnoreCase))
            throw Bad("Stream Dock XL용 프로필만 가져올 수 있습니다.");
        var originalIds = new List<string>();
        var selection = Field(profile, "Pages");
        string active;
        if (selection.ValueKind == JsonValueKind.Undefined) { originalIds.Add(profileId); active = profileId; }
        else
        {
            var listed = Field(selection, "Pages");
            if (listed.ValueKind != JsonValueKind.Array || listed.GetArrayLength() is < 1 or > GeuttunDeckStore.MaxPages)
                throw Bad("페이지 목록은 1~16개여야 합니다.");
            foreach (var item in listed.EnumerateArray())
            {
                var id = SourceId(item.ValueKind == JsonValueKind.String ? item.GetString() : null);
                if (originalIds.Contains(id)) throw Bad("중복된 페이지가 있습니다.");
                originalIds.Add(id);
            }
            active = SourceId(Text(selection, "Current"));
            if (!originalIds.Contains(active)) throw Bad("현재 페이지가 목록에 없습니다.");
        }
        var ids = originalIds.Select((id, i) => (id, selected: $"page-{i + 1}")).ToDictionary(pair => pair.id, pair => pair.selected, StringComparer.Ordinal);
        var pages = new List<GeuttunDeckPage>();
        int unassigned = 0;
        foreach (var id in originalIds)
        {
            var folder = id == profileId ? root : Path.Combine(root, "profiles", id + ".sdProfile");
            using var child = folder == root ? null : Manifest(folder, budget);
            var page = child?.RootElement ?? profile;
            if (child != null && Field(page, "DeviceUUID").ValueKind != JsonValueKind.Undefined &&
                !string.Equals(Text(page, "DeviceUUID"), "XL", StringComparison.OrdinalIgnoreCase)) throw Bad("다른 기기의 페이지가 들어 있습니다.");
            if (child != null && Text(page, "DeviceSerialNumber") is {Length: > 0} childOwner &&
                Text(profile, "DeviceSerialNumber") is {Length: > 0} owner && childOwner != owner)
                throw Bad("다른 기기의 페이지가 들어 있습니다.");
            var actions = Field(page, "Actions");
            if (actions.ValueKind != JsonValueKind.Object) throw Bad("페이지 키 목록을 읽을 수 없습니다.");
            var keys = new Dictionary<int, GeuttunDeckKey>();
            foreach (var pair in actions.EnumerateObject())
            {
                if (pair.Name is not [>= '0' and <= '7', ',', >= '0' and <= '3'] || pair.Value.ValueKind != JsonValueKind.Object)
                    throw Bad("XL의 8×4 배치와 일치하지 않는 키가 있습니다.");
                var slot = (pair.Name[2] - '0') * 8 + pair.Name[0] - '0';
                var key = ReadKey(pair.Value, root, folder, profileId, ids, slot, budget);
                if (!keys.TryAdd(slot, key)) throw Bad("중복된 키가 있습니다.");
                if (key.Action == "none") ++unassigned;
            }
            var pageName = folder == root ? Text(page, "PageName") : Text(page, "PageName") ?? Text(page, "Name");
            pages.Add(new(ids[id], Label(pageName, $"페이지 {pages.Count + 1}", GeuttunDeckStore.PageNameLimit), keys));
        }
        return new(Label(Text(profile, "Name"), profileId, GeuttunDeckStore.ProfileNameLimit), pages, ids[active], unassigned);
    }

    private static GeuttunDeckKey ReadKey(JsonElement action, string root, string folder, string profileId,
        IReadOnlyDictionary<string, string> pages, int slot, Budget budget)
    {
        var states = Field(action, "States");
        int index = 0;
        if (Field(action, "State") is var chosen && chosen.ValueKind is JsonValueKind.String or JsonValueKind.Number)
            int.TryParse(chosen.ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out index);
        var state = states.ValueKind == JsonValueKind.Array && states.GetArrayLength() > 0
            ? states[index >= 0 && index < states.GetArrayLength() ? index : 0] : default;
        var uuid = Text(action, "UUID");
        var codex = uuid?.StartsWith(CodexPrefix, StringComparison.Ordinal) == true ? CodexFaces.Value.GetValueOrDefault(uuid) : null;
        string? color = Text(state, "BackgroundColor") ?? Text(action, "BackgroundColor") ?? codex?.Accent ?? Text(state, "Color");
        if (color is not {Length: 7} || color[0] != '#' || !color.Skip(1).All(char.IsAsciiHexDigit)) color = "#25413D";
        var settings = Field(action, "Settings");
        string kind = "none", target = "", icon = "grid";
        string? hint = null;
        bool keypad = Field(action, "Controller").ValueKind is JsonValueKind.Undefined or JsonValueKind.Null || Text(action, "Controller") is "" or "Keypad";
        bool compound = new[] {"Actions", "MultiActions", "Children", "LinkedActions"}.Any(key => Field(action, key).ValueKind != JsonValueKind.Undefined);
        if (keypad && !compound && settings.ValueKind is JsonValueKind.Object or JsonValueKind.Undefined)
        {
            var path = Text(settings, "path");
            switch (uuid)
            {
                case Prefix + "system.website" when path != null && string.IsNullOrEmpty(Text(settings, "browser")) &&
                    Field(settings, "openInBrowser").ValueKind is JsonValueKind.True or JsonValueKind.Undefined:
                    if (path.StartsWith(WidgetProtocol, StringComparison.OrdinalIgnoreCase) &&
                        GeuttunDeckStore.WidgetTargets.TryGetValue(path[WidgetProtocol.Length..], out var widget))
                        (kind, target, hint) = ("widget", path[WidgetProtocol.Length..], widget);
                    else if (GeuttunDeckTargets.CanAdd("web", path) && path.IndexOfAny(['\\', '"']) < 0)
                        (kind, target, icon, hint) = ("web", path, "globe", new Uri(path).Host);
                    break;
                case Prefix + "system.open" when DrivePath(path) && !HasArguments(settings):
                    var ext = Path.GetExtension(path);
                    var baseName = Path.GetFileNameWithoutExtension(Path.TrimEndingDirectorySeparator(path!));
                    if ((string.Equals(ext, ".exe", StringComparison.OrdinalIgnoreCase) || string.Equals(ext, ".lnk", StringComparison.OrdinalIgnoreCase)) &&
                        !CommandHosts.Contains(baseName))
                        (kind, target, icon, hint) = ("app", path!, "app", baseName);
                    else if (!string.IsNullOrEmpty(ext) && GeuttunDeckDropTargets.IsFileShape(path!))
                        (kind, target, icon, hint) = ("file", path!, "note", baseName);
                    else if (string.IsNullOrEmpty(ext))
                        (kind, target, icon, hint) = ("folder", path!, "folder", baseName);
                    break;
                case Prefix + "system.hotkey" when GeuttunDeckHotkey.Read(settings) is {} shortcut:
                    (kind, target, hint) = ("hotkey", shortcut.Name, shortcut.Name);
                    break;
                case Prefix + "profile.nextpage" when SameProfile(settings, profileId):
                    (kind, icon, hint) = ("next-page", "arrow", "다음 페이지"); break;
                case Prefix + "profile.previouspage" when SameProfile(settings, profileId):
                    (kind, icon, hint) = ("previous-page", "arrow", "이전 페이지"); break;
                case Prefix + "profile.page" or Prefix + "profile.switchpage" when SameProfile(settings, profileId):
                    var page = Text(settings, "PageUUID");
                    if (IdOrNull(page) is {} wanted && pages.TryGetValue(wanted, out var found))
                        (kind, target, icon, hint) = ("page", found, "arrow", "페이지 이동");
                    break;
            }
        }
        string? fallback = uuid?.StartsWith(CodexPrefix, StringComparison.Ordinal) == true ? "Codex · " + uuid[CodexPrefix.Length..]
            : uuid?.StartsWith(GitHubPrefix, StringComparison.Ordinal) == true ? "GitHub · " + uuid[GitHubPrefix.Length..] : null;
        var title = Label(new[] {Text(state, "Title"), hint, codex?.Caption, Text(action, "Name"), fallback}.FirstOrDefault(s => !string.IsNullOrWhiteSpace(s)),
            $"키 {slot + 1}", GeuttunDeckTargets.LabelLimit);
        var key = new GeuttunDeckKey(title, kind, target, color.ToUpperInvariant(), icon);
        var image = ReadImage(Text(state, "Image"), root, folder, budget, GeuttunDeckBrandFace.Brand(key));
        return key with { Image = image == "" ? null : image ?? codex?.Art.Value };
    }

    private static bool HasArguments(JsonElement settings)
    {
        foreach (var field in settings.EnumerateObject())
            if ((field.Name.Equals("arguments", StringComparison.OrdinalIgnoreCase) || field.Name.Equals("args", StringComparison.OrdinalIgnoreCase) ||
                field.Name.Equals("parameters", StringComparison.OrdinalIgnoreCase) || field.Name.Equals("command", StringComparison.OrdinalIgnoreCase)) &&
                field.Value.ValueKind != JsonValueKind.Null && !(field.Value.ValueKind == JsonValueKind.String && field.Value.GetString() == "")) return true;
        return false;
    }

    private static bool SameProfile(JsonElement settings, string root)
    {
        var device = Field(settings, "DeviceUUID");
        var profile = Field(settings, "ProfileUUID");
        return (device.ValueKind == JsonValueKind.Undefined || device.ValueKind == JsonValueKind.String && device.GetString() is "" or "XL") &&
            (profile.ValueKind == JsonValueKind.Undefined || profile.ValueKind == JsonValueKind.String && (profile.GetString() == "" || IdOrNull(profile.GetString()) == root));
    }

    private static string? ReadImage(string? image, string root, string folder, Budget budget, string? brand)
    {
        if (image is not {Length: > 0 and <= 160} || image is "." or ".." ||
            !image.All(c => char.IsLetterOrDigit(c) || c is ' ' or '_' or '.' or '-') ||
            !GeuttunDeckArtwork.CanImportExtension(Path.GetExtension(image), legacyFormats: true) || IsReserved(image)) return null;
        foreach (var location in folder == root ? new[] {folder} : new[] {folder, root})
        {
            var candidate = Path.Combine(location, "Images", image);
            string cacheKey = candidate + "\0" + brand;
            if (budget.Images.TryGetValue(cacheKey, out var known))
            {
                if (known != null) return known;
                continue;
            }
            FileStream file;
            try { file = OpenChecked(candidate); }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { budget.Images[cacheKey] = null; continue; }
            using (file)
            {
                if (file.Length is < 1 or > ImageLimit || (budget.ImageBytes += file.Length) > TotalImageLimit)
                    throw Bad("프로필의 이미지 용량을 초과했습니다.");
                try { budget.Images[cacheKey] = Path.GetExtension(image).Equals(".gif", StringComparison.OrdinalIgnoreCase) &&
                    GeuttunDeckArtwork.IsBundledGif(file, brand) ? "" : GeuttunDeckArtwork.Import(file, legacyFormats: true); }
                catch (InvalidDataException) { budget.Images[cacheKey] = null; continue; }
                return budget.Images[cacheKey];
            }
        }
        return null;
    }

    private static JsonDocument Manifest(string directory, Budget budget)
    {
        using var file = OpenChecked(Path.Combine(directory, "manifest.json"));
        if (file.Length is < 2 or > ManifestLimit || (budget.ManifestBytes += file.Length) > TotalManifestLimit)
            throw Bad("프로필 manifest 용량을 초과했습니다.");
        var doc = JsonDocument.Parse(file, new JsonDocumentOptions {MaxDepth = 32});
        try
        {
            if (doc.RootElement.ValueKind != JsonValueKind.Object) throw Bad("프로필 형식을 읽을 수 없습니다.");
            UniqueProperties(doc.RootElement);
            var version = Field(doc.RootElement, "Version");
            if (version.ValueKind != JsonValueKind.Undefined &&
                !(version.ValueKind == JsonValueKind.Number && version.TryGetInt32(out var major) && major == 1 ||
                  version.ValueKind == JsonValueKind.String && version.GetString() is "1" or "1.0"))
                throw Bad("지원하지 않는 프로필 버전입니다.");
            return doc;
        }
        catch { doc.Dispose(); throw; }
    }

    private static void UniqueProperties(JsonElement node)
    {
        if (node.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var prop in node.EnumerateObject())
            {
                if (!names.Add(prop.Name)) throw Bad("프로필에 같은 속성이 두 번 들어 있습니다.");
                UniqueProperties(prop.Value);
            }
        }
        else if (node.ValueKind == JsonValueKind.Array)
            foreach (var item in node.EnumerateArray()) UniqueProperties(item);
    }

    private static bool DrivePath(string? path)
    {
        if (path is not {Length: >= 3 and <= 2048} || !char.IsAsciiLetter(path[0]) || path[1] != ':' || path[2] is not ('\\' or '/') ||
            path.AsSpan(2).Contains(':') || path.Any(c => char.IsControl(c) || c is '"' or '<' or '>' or '|' or '?' or '*')) return false;
        return path[3..].Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries)
            .All(part => part is not ("." or "..") && !part.EndsWith('.') && !part.EndsWith(' ') && !IsReserved(part));
    }

    private static bool IsReserved(string fileName)
    {
        var stem = fileName.Split('.')[0].TrimEnd(' ').ToUpperInvariant();
        return stem is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$" ||
            stem.Length == 4 && (stem.StartsWith("COM", StringComparison.Ordinal) || stem.StartsWith("LPT", StringComparison.Ordinal)) &&
            "123456789¹²³".Contains(stem[3]);
    }

    private static void CheckPath(string path)
    {
        var parts = new Stack<string>();
        for (var current = Path.GetFullPath(path); current != null; current = Path.GetDirectoryName(current))
            parts.Push(current);
        while (parts.TryPop(out var current))
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) throw Bad("연결된 폴더 또는 파일은 가져올 수 없습니다.");
    }

    private static FileStream OpenChecked(string path)
    {
        CheckPath(path);
        var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        try
        {
            var final = new StringBuilder(4096);
            uint used = GetFinalPathNameByHandle(file.SafeFileHandle, final, (uint)final.Capacity, 0);
            var actual = final.ToString();
            if (used == 0 || used >= final.Capacity || !actual.StartsWith(@"\\?\", StringComparison.Ordinal) ||
                !actual[4..].Equals(Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase)) throw Bad("선택한 프로필 밖의 파일은 읽을 수 없습니다.");
            return file;
        }
        catch { file.Dispose(); throw; }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetFinalPathNameByHandleW", ExactSpelling = true)]
    private static extern uint GetFinalPathNameByHandle(SafeFileHandle handle, StringBuilder path, uint length, uint flags);

    private static JsonElement Field(JsonElement item, string key)
    {
        if (item.ValueKind != JsonValueKind.Object) return default;
        if (item.TryGetProperty(key, out var field)) return field;
        foreach (var property in item.EnumerateObject())
            if (property.Name.Equals(key, StringComparison.OrdinalIgnoreCase)) return property.Value;
        return default;
    }
    private static string? Text(JsonElement item, string key) =>
        Field(item, key) is {ValueKind: JsonValueKind.String} field ? field.GetString() : null;
    private static string SourceId(string? text) => IdOrNull(text) ?? throw Bad("프로필 또는 페이지 ID가 올바르지 않습니다.");
    private static string? IdOrNull(string? text)
    {
        if (text == null) return null;
        if (text.EndsWith(".sdProfile", StringComparison.OrdinalIgnoreCase)) text = text[..^10];
        return text is {Length: >= 1 and <= 96} && !IsReserved(text) && text.All(c => char.IsAsciiLetterOrDigit(c) || c == '-')
            ? text.ToLowerInvariant() : null;
    }

    private static string Label(string? text, string fallback, int limit)
    {
        string normalized = new((text ?? "").Select(c => char.IsControl(c) ||
            char.GetUnicodeCategory(c) is UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator ? ' ' : c)
            .ToArray());
        string result = string.Join(" ", normalized.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (result.Length == 0) result = fallback;
        return result.Length <= limit ? result : result[..(char.IsHighSurrogate(result[limit - 1]) ? limit - 1 : limit)].TrimEnd();
    }

    private static InvalidDataException Bad(string message) => new(message);
}
