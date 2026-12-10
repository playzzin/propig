using System.Globalization;
using System.IO;
using System.Text;

namespace ProPig.Habits;

// Called on an explicit drop/selection, never during DragOver. Constructing a draft performs no launch.
internal static class GeuttunDeckDropTargets
{
    // Shell/installation formats, macros and script files must not acquire the ordinary document open path.
    // Other data formats, including formats registered by the user's own Windows applications, remain supported.
    private static readonly HashSet<string> ActiveTypes = new((
        ".exe .com .bat .cmd .ps1 .psm1 .psd1 .ps1xml .ps2 .psc1 .psc2 .reg .inf .ins .isp .scr .pif .lnk .url " +
        ".js .jse .mjs .cjs .ts .jsx .tsx .vbs .vbe .vb .vba .ws .wsc .wsf .wsh .hta .chm .hlp .cpl .dll .ocx .sys .drv " +
        ".msi .msp .mst .msu .msix .msixbundle .appx .appxbundle .appinstaller .application .appref-ms .gadget " +
        ".sh .bash .zsh .fish .command .py .pyw .pyc .pyo .rb .pl .pm .php .phar .lua .tcl .awk .ahk .au3 .jar .jnlp .class " +
        ".vhd .vhdx .iso .img .scf .shb .shs .sct .diagcab .msc .settingcontent-ms .library-ms .search-ms .searchconnector-ms " +
        ".theme .themepack .deskthemepack .desktop .website .rdp .cer .pfx .p12 .xll .xlam .xla .docm .dotm .xlsm .xltm .pptm .potm .ppam .ppsm .sldm"
        ).Split(' ', StringSplitOptions.RemoveEmptyEntries), StringComparer.OrdinalIgnoreCase);

    internal static GeuttunDeckKey FromText(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Any(char.IsControl)) throw Bad("파일 경로, HTTP(S) 주소 또는 단축키 하나를 입력해 주세요.");
        value = value.Trim();
        if (Web(value) is { } uri) return Draft(uri.IdnHost, "web", uri.AbsoluteUri);
        if (value.StartsWith("http:", StringComparison.OrdinalIgnoreCase) || value.StartsWith("https:", StringComparison.OrdinalIgnoreCase))
            throw Bad("로그인 정보나 공백이 없는 HTTP(S) 주소 하나를 입력해 주세요.");
        if (GeuttunDeckHotkey.IsBlocked(value)) throw Bad(GeuttunDeckHotkey.BlockedShortcutWarning);
        if (GeuttunDeckHotkey.Named(value) is { } hotkey && (value.Length != 1 || hotkey.With != GeuttunDeckHotkey.Modifiers.None))
            return Draft(hotkey.Name, "hotkey", hotkey.Name);
        if (value is { Length: >= 2 } && value[0] == '"' && value[^1] == '"') value = value[1..^1];
        if (!IsLocalShape(value)) throw Bad("로컬 파일 경로, HTTP(S) 주소 또는 Ctrl+C 같은 단축키를 입력해 주세요.");
        return FromPath(value);
    }

    internal static GeuttunDeckKey FromPath(string path)
    {
        if (!IsLocalShape(path)) throw Bad("공유 경로, 명령문 또는 가상 경로 대신 이 PC의 파일이나 폴더를 선택해 주세요.");
        path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        var ext = Path.GetExtension(path);
        var target = WindowsLaunchTarget.ResolveDeckPath(path);
        if (target == null)
        {
            if (ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase)) throw Bad("바로가기 대상을 확인할 수 없습니다. 인수가 없는 로컬 앱·폴더·파일 바로가기를 선택해 주세요.");
            if (ext.Equals(".url", StringComparison.OrdinalIgnoreCase)) throw Bad("인터넷 바로가기에서 유효한 HTTP(S) 주소를 읽지 못했습니다.");
            if (ActiveTypes.Contains(ext) && !ext.Equals(".exe", StringComparison.OrdinalIgnoreCase) && WindowsLaunchTarget.ResolveContainingFolder(path) != null)
                return Draft(Path.GetFileName(path), "reveal", path);
            throw Bad("파일이 잠겨 있거나 이동했거나 이 PC에서 열 수 없는 대상입니다. 로컬에서 사용할 수 있는지 확인해 주세요.");
        }
        var title = target.Shortcut != null || target.InternetAddress != null || target.DeckAction == "app"
            ? Path.GetFileNameWithoutExtension(path) : Path.GetFileName(path);
        if (string.IsNullOrWhiteSpace(title)) title = path[..1] + " 드라이브";
        return GeuttunDeckRegistrationArtwork.Apply(Draft(title, target.DeckAction, target.InternetAddress ?? path), target);
    }

    private static ArgumentException Bad(string reason) => new(reason);
    private static GeuttunDeckKey Draft(string title, string action, string target)
    {
        var text = new StringBuilder();
        var elements = StringInfo.GetTextElementEnumerator(title);
        while (elements.MoveNext())
        {
            var element = elements.GetTextElement();
            if (text.Length + element.Length > GeuttunDeckTargets.LabelLimit) break;
            if (element.EnumerateRunes().Any(r => Rune.GetUnicodeCategory(r) is UnicodeCategory.Control or UnicodeCategory.Format or
                UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator)) continue;
            text.Append(element);
        }
        var name = text.ToString().Trim();
        var (color, icon) = action switch { "app" => ("#225248", "app"), "folder" or "reveal" => ("#51412C", "folder"),
            "web" => ("#23586A", "globe"), "hotkey" => ("#354869", "grid"), _ => ("#354869", "note") };
        return new(name.Length == 0 ? "바로가기" : name, action, target, color, icon);
    }

    internal static Uri? Web(string value) => value is { Length: > 0 and <= 2048 } && !value.Contains('\\') &&
        !value.Any(c => char.IsControl(c) || char.IsWhiteSpace(c)) &&
        (value.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || value.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) &&
        GeuttunDeckTargets.CanAdd("web", value) && Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.AbsoluteUri.Length <= 2048 ? uri : null;

    // Pure shape checks are suitable for reading saved layouts when a drive is absent. No file, registry or network access.
    internal static bool IsFileShape(string path) => IsLocalShape(path) && (Path.GetExtension(path).Equals(".lnk", StringComparison.OrdinalIgnoreCase) || IsDocumentShape(path));
    internal static bool IsDocumentShape(string path) => Path.GetFileName(path) is { Length: > 0 } && !ActiveTypes.Contains(Path.GetExtension(path));
    internal static bool IsLocalShape(string path)
    {
        if (path is not { Length: >= 3 and <= 2048 } || !char.IsAsciiLetter(path[0]) || path[1] != ':' || path[2] is not ('\\' or '/') ||
            path.AsSpan(2).ContainsAny(":\"<>|*?") || path.Any(c => char.IsControl(c) || char.GetUnicodeCategory(c) is UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator)) return false;
        foreach (var part in path[3..].Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (part is "." or ".." || part.EndsWith(' ') || part.EndsWith('.')) return false;
            var stem = part.Split('.')[0].TrimEnd(' ').ToUpperInvariant();
            if (stem is "AUX" or "CON" or "PRN" or "NUL" or "CONIN$" or "CONOUT$" ||
                stem.Length == 4 && (stem.StartsWith("COM", StringComparison.Ordinal) || stem.StartsWith("LPT", StringComparison.Ordinal)) &&
                (char.IsAsciiDigit(stem[3]) || stem[3] is '¹' or '²' or '³')) return false;
        }
        return true;
    }
}
