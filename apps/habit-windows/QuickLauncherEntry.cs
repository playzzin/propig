using System.IO;

namespace ProPig.Habits;

internal static class QuickLauncherEntry
{
    internal const string Executable = "ProPig.Launcher.exe";

    // This second apphost runs the same bundled WPF program and joins its normal single instance.
    // Only open the tool. External arguments can never select or run a saved group.
    internal static bool IsEntry(string? path) =>
        string.Equals(Path.GetFileName(path), Executable, StringComparison.OrdinalIgnoreCase);

    // Existing XL readers understand a normal .exe key. A key from a previous immutable dev build
    // should still open this instance on the selected monitor after the user updates.
    internal static bool IsBundledKey(string path)
    {
        if (!IsEntry(path) || !Path.IsPathFullyQualified(path)) return false;
        var dir = Path.GetDirectoryName(path);
        if (string.Equals(dir, Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory), StringComparison.OrdinalIgnoreCase)) return true;
        var preview = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ProPig", "Preview");
        return dir != null && Path.GetFileName(dir).StartsWith("geuttun-launcher-", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(Path.GetDirectoryName(dir), preview, StringComparison.OrdinalIgnoreCase);
    }
}
