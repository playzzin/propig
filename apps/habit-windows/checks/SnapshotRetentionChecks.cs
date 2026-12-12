using System.Globalization;
using System.IO;
using ProPig.Habits;

internal static class SnapshotRetentionChecks
{
    // Start with a populated folder from an earlier release. Never derive the expected
    // count from the production constant: lowering it must break this regression.
    internal static void CheckExisting17(string path, int previousVersion, Action<int> save)
    {
        var archive = Directory.CreateDirectory(GeuttunDeckSnapshots.FolderFor(path));
        var dir = archive.CreateSubdirectory("recent");
        var original = File.ReadAllBytes(path);
        var permanent = Path.Combine(archive.FullName, $"{Path.GetFileName(path)}.v{previousVersion}.bak");
        var expected = new List<(string File, byte[] Bytes)>();
        for (int i = 0; i < 17; ++i)
        {
            var time = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddDays(i);
            var stamp = time.ToString("yyyyMMdd'T'HHmmss'.'fffffff'Z'", CultureInfo.InvariantCulture);
            var file = Path.Combine(dir.FullName, stamp + ".json");
            File.WriteAllBytes(file, original);
            File.WriteAllBytes(Path.Combine(archive.FullName, stamp + ".json"), original);
            File.SetLastWriteTimeUtc(file, time);
            expected.Add((file, original));
        }

        var reader = new GeuttunDeckSnapshots(path, TimeProvider.System);
        for (int number = 18; number <= 21; number++)
        {
            var before = File.ReadAllBytes(path);
            save(number);
            var present = dir.GetFiles("*.json").OrderBy(f => f.LastWriteTimeUtc).ToArray();
            if (present.Length != Math.Min(number, 20))
                throw new InvalidOperationException($"{Path.GetFileName(path)} snapshot {number}: found {present.Length}, expected {Math.Min(number, 20)}.");
            if (number == 21 && File.Exists(expected[0].File))
                throw new InvalidOperationException("Only the oldest timestamped copy should expire at 21.");
            if (number == 21) expected.RemoveAt(0);
            expected.Add((present[^1].FullName, before));
            if (reader.Dates().Length != present.Length + 17 ||
                !present.Select(f => f.FullName).SequenceEqual(expected.Select(item => item.File)) ||
                expected.Any(item => !File.ReadAllBytes(item.File).AsSpan().SequenceEqual(item.Bytes)) ||
                archive.GetFiles("*.json").Length != 17 ||
                archive.GetFiles("*.json").Any(f => !File.ReadAllBytes(f.FullName).AsSpan().SequenceEqual(original)) ||
                !File.ReadAllBytes(permanent).AsSpan().SequenceEqual(original))
                throw new InvalidOperationException($"Unexpected replacement or loss at snapshot {number} of {Path.GetFileName(path)}.");
        }
        Console.WriteLine($"PASS {Path.GetFileName(path)}: 17 legacy originals intact, only the oldest recent entry expires at 21, permanent v{previousVersion} copy unchanged.");
    }
}
