using System.Globalization;
using System.IO;

namespace ProPig.Habits;

// The latest presses of the Skydive key, so that an occasional failure can be explained afterwards. Only
// the time, state codes, durations and counts; no speech, text, window titles or account data. The file
// stays on this PC and is limited in size. A press that was refused is on record as well.
internal static class GeuttunSkydiveLog
{
    internal const int Limit = 64 * 1024;
    private static string FilePath { get; } = Path.Combine(Environment.GetFolderPath(
        Environment.SpecialFolder.LocalApplicationData), "ProPig", "skydive-presses.log");

    internal static void Append(string surface, string line, string? path = null)
    {
        path ??= FilePath;
        for (int attempt = 0; attempt < 10; attempt++)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                if (new FileInfo(path) is { Exists: true, Length: > Limit })
                {
                    var lines = File.ReadAllLines(path);
                    File.WriteAllLines(path, lines[(lines.Length / 2)..]);
                }
                File.AppendAllText(path, string.Create(CultureInfo.InvariantCulture,
                    $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {surface} {line}{Environment.NewLine}"));
                return;
            }
            catch (IOException) { Thread.Sleep(Random.Shared.Next(3, 18)); } // the program behind another key is writing
            catch (UnauthorizedAccessException) { return; } // a diagnosis is never worth a failed press
        }
    }
}
