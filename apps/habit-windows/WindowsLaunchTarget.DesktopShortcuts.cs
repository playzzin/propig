using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace ProPig.Habits;

internal sealed partial record WindowsLaunchTarget
{
    // Kept only on the resolved target. Layouts store the original .lnk path, never a command line.
    internal string? ShortcutIcon { get; private init; }

    internal static WindowsLaunchTarget? ResolveRegistrationPath(string path)
    {
        if (!Path.GetExtension(path).Equals(".lnk", StringComparison.OrdinalIgnoreCase))
            return ResolveDeckPath(path);

        string? problem = null;
        return ResolveCore(path, deck: true, reason => problem = reason) ??
            throw new ArgumentException(problem ??
                "바로가기의 원본 앱이나 폴더를 찾을 수 없어요. 바로가기 속성에서 ‘대상’을 확인해 주세요.");
    }

    // Only local shell links may supply these switches. Text drops and imported raw command lines
    // are not shortcuts. Never execute the link through the shell or accept arbitrary switches.
    private static bool DesktopAppOptions(WindowsLaunchTarget target, string[] args)
    {
        if (target.DeckAction != "app" || target.Packaged || target.Alias != null ||
            IsLauncherInterpreter(target.Executable) || target.Executable.Equals(Explorer, StringComparison.OrdinalIgnoreCase))
            return false;

        const string source = "--source-shortcut-location=desktop";
        if (args is [source]) return true;
        var executable = Path.GetFileNameWithoutExtension(target.Executable).ToLowerInvariant();
        if (executable is not ("chrome" or "chrome_proxy" or "msedge" or "msedge_proxy" or "brave" or
            "brave_proxy" or "whale" or "whale_proxy" or "vivaldi" or "vivaldi_proxy" or "chromium")) return false;

        bool profile = false, app = false, marker = false;
        foreach (var arg in args)
        {
            const string profilePrefix = "--profile-directory=", appPrefix = "--app-id=";
            if (!profile && arg.StartsWith(profilePrefix, StringComparison.Ordinal))
            {
                var name = arg[profilePrefix.Length..];
                if (name != "Default" && !(name.StartsWith("Profile ", StringComparison.Ordinal) &&
                    name.Length is >= 9 and <= 16 && name[8..].All(char.IsAsciiDigit))) return false;
                profile = true;
            }
            else if (!app && arg.StartsWith(appPrefix, StringComparison.Ordinal))
            {
                var id = arg[appPrefix.Length..];
                if (id.Length != 32 || !id.All(c => c is >= 'a' and <= 'p')) return false;
                app = true;
            }
            else if (!marker && arg == source) marker = true;
            else return false;
        }
        return app || profile;
    }

    private static string? LocalShortcutIcon(IShellLink link)
    {
        // Chromium web apps share an executable but often have distinct, local .ico files.
        // Never load icon DLLs, shell thumbnail providers or network paths supplied by a shortcut.
        var buffer = new StringBuilder(2049);
        if (link.GetIconLocation(buffer, buffer.Capacity, out var index) != 0 || index != 0) return null;
        var path = buffer.ToString();
        return GeuttunDeckDropTargets.IsLocalShape(path) && Path.GetExtension(path).Equals(".ico", StringComparison.OrdinalIgnoreCase)
            ? path : null;
    }

    // Several buttons can point to the same web app. Reuse the converted PNG only while the
    // local file (including its change time) is identical and can still be opened for reading.
    private static readonly Dictionary<FileIdentity, string> shortcutImages = new();

    internal string? ShortcutArtwork()
    {
        if (ShortcutIcon is not { } path) return null;
        try
        {
            if (LocalPath(path, allowPercent: true) == null ||
                ReadFileIdentity(path) is not { Size: >= 8 and <= 4 * 1024 * 1024 } identity) return null;
            using var file = OpenMetadataFile(path, identity);
            if (file == null || file.ReadByte() != 0 || file.ReadByte() != 0 ||
                file.ReadByte() != 1 || file.ReadByte() != 0) return null;
            lock (shortcutImages) if (shortcutImages.TryGetValue(identity, out var image)) return image;
            var encoded = GeuttunDeckArtwork.Import(file, legacyFormats: true);
            lock (shortcutImages)
            {
                if (shortcutImages.Count >= 24) shortcutImages.Remove(shortcutImages.Keys.First());
                shortcutImages[identity] = encoded;
            }
            return encoded;
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or
            ArgumentException or NotSupportedException or InvalidOperationException or ExternalException or System.Security.SecurityException)
        { return null; }
    }
}
