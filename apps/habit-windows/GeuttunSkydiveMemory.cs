using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace ProPig.Habits;

// The official app 26.1218.5643.0 began to listen as soon as it was opened. 26.1218.6710.0 comes up with an idle
// microphone, however often it is opened, and waits for a click there that nothing from here can make. The next update
// can change that again. So the keys find it out by trying, and remember the version that did not listen. The deck and
// the hardware keys share the file, so only one of them has to try. It names that version, or is empty.
internal sealed class GeuttunSkydiveMemory(Func<SkydiveWindow, string?> version, Func<string?> read, Action<string?> write)
{
    // true: this version came up without listening. false: an earlier one did, this one is new. null: none is known.
    internal bool? Silent(SkydiveWindow seen) =>
        read() is not { Length: > 0 } known ? null : version(seen) is { } installed && installed == known;

    internal void Learn(SkydiveWindow seen, bool silent)
    {
        var known = read();
        if (!silent && known is { Length: > 0 }) write(null);
        else if (silent && version(seen) is { } installed && installed != known) write(installed);
    }

    // Six openings of six, on the day it was installed here.
    internal const string First = "OpenAI.Codex_26.1218.6710.0_x64__2p2nqsd0c76g0";
    private static string FilePath { get; } = Path.Combine(Environment.GetFolderPath(
        Environment.SpecialFolder.LocalApplicationData), "ProPig", "skydive-silent.txt");

    internal static GeuttunSkydiveMemory Shared { get; } =
        new(w => WindowsLaunchMonitor.SkydiveVersion(w.ProcessId), () => Load(FilePath), value => Save(value, FilePath));

    // What cannot be read or written is not known. The key then tries once more than it has to.
    internal static string? Load(string path)
    {
        try
        {
            return new FileInfo(path) is not { Exists: true } file ? First : file.Length < 200 ? File.ReadAllText(path).Trim() : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    internal static void Save(string? value, string path)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, value ?? "");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}

internal partial class WindowsLaunchMonitor
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetPackageFullName(nint process, ref uint size, StringBuilder name);

    // The full name of its package, which contains the version.
    internal static string? SkydiveVersion(uint pid)
    {
        if (pid == 0) return null;
        var process = OpenProcess(0x1000, false, pid); // PROCESS_QUERY_LIMITED_INFORMATION
        if (process == 0) return null;
        try
        {
            var name = new StringBuilder(128); // PACKAGE_FULL_NAME_MAX_LENGTH and the end
            uint size = (uint)name.Capacity;
            return GetPackageFullName(process, ref size, name) == 0 ? name.ToString() : null;
        }
        finally { CloseHandle(process); }
    }

    // The pointer is on the input panel, where a click on the microphone starts a session.
    internal static bool SkydivePointed(SkydiveWindow w)
    {
        var dpi = SetThreadDpiAwarenessContext(-4);
        try { return InputPanel(w) is { } panel && PhysicalPointer() is { } at && panel.Contains(at); }
        finally { if (dpi != 0) SetThreadDpiAwarenessContext(dpi); }
    }
}
