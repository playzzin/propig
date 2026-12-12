using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Security;

namespace ProPig.Habits;

internal readonly record struct BackupPoint(DateTimeOffset Stamp, DateOnly? Day = null)
{
    internal string Label => Day is { } day ? $"일별 · {day:yyyy-MM-dd}" :
        Stamp.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
}

internal sealed record GeuttunDeckSnapshot(DateTimeOffset SavedAt, string ProfileName, int PageCount, int KeyCount)
{
    internal string ProfileId { get; init; } = "default";
    internal bool IsActive { get; init; } = true;
    internal DateOnly? Day { get; init; }
    internal string LocalTime => new BackupPoint(SavedAt, Day).Label;
    internal string RestoredName => "복원 · " + SavedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
    internal string Counts => $"페이지 {PageCount}개 · 키 {KeyCount}개";
}

internal sealed class GeuttunDeckSnapshots
{
    // The root is read-only for pre-upgrade JSON and permanent version copies.
    // Only the two new subdirectories participate in rotation.
    internal const int Limit = 20, DailyLimit = 14;
    private static readonly TimeSpan LayoutIdle = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan TemporaryLifetime = TimeSpan.FromMinutes(5);
    private const string TimestampFormat = "yyyyMMdd'T'HHmmss'.'fffffff'Z'";
    private static readonly ConcurrentDictionary<string, Session> Sessions = new(StringComparer.OrdinalIgnoreCase);

    private sealed class Session
    {
        internal long? LastAttempt, LastLayout;
        internal DateOnly? SavedDay;
        internal bool WarningPending;
        internal bool WarningReported;
    }

    private readonly string filePath;
    private readonly string directory;
    private readonly string recent, daily;
    private readonly Session session;
    private readonly TimeProvider clock;

    internal GeuttunDeckSnapshots(string path, TimeProvider clock)
    {
        filePath = Path.GetFullPath(path);
        directory = FolderFor(filePath);
        recent = Path.Combine(directory, "recent");
        daily = Path.Combine(directory, "daily");
        session = Sessions.GetOrAdd(filePath, _ => new());
        this.clock = clock;
    }

    internal static string FolderFor(string deckFile) => Path.Combine(Path.GetDirectoryName(deckFile)!, "snapshots");

    internal static void Forget(string deckFilePath)
    {
        if (!Sessions.TryGetValue(Path.GetFullPath(deckFilePath), out var session)) return;
        lock (session)
        {
            session.LastAttempt = session.LastLayout = null;
            session.SavedDay = null;
            session.WarningPending = session.WarningReported = false;
        }
    }

    internal void OpenFolder()
    {
        CheckDirectory();
        Directory.CreateDirectory(directory);
        CheckDirectory();
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(directory) { UseShellExecute = true })?.Dispose();
    }

    // Called under the live file's mutex. Version copies are permanent, separate
    // from the rolling restore list. Never promote a file if its copy fails.
    internal void ProtectUpgrade(int previous, int next)
    {
        if (next <= previous || !File.Exists(filePath)) return;
        CheckDirectory();
        RejectRedirect(filePath);
        Directory.CreateDirectory(directory);
        var copy = Path.Combine(directory, $"{Path.GetFileName(filePath)}.v{previous}.bak");
        RejectRedirect(copy);
        if (File.Exists(copy))
        {
            using var existing = File.OpenRead(copy);
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(existing);
                if (doc.RootElement.TryGetProperty("Version", out var value) && value.TryGetInt32(out var v) && v == previous) return;
            }
            catch (System.Text.Json.JsonException) { }
            throw new IOException("이전 버전 백업을 확인할 수 없어 저장을 중단했습니다. 백업 폴더를 확인해 주세요.");
        }
        Publish(directory, copy);
    }

    // The caller holds the source file mutex until the replacement has finished.
    internal void BeforeWrite(bool whileEditing, bool force = false, bool layout = false)
    {
        if (!File.Exists(filePath)) return;
        lock (session)
        {
            var now = clock.GetTimestamp();
            var stamp = clock.GetUtcNow();
            var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(stamp, clock.LocalTimeZone).DateTime);
            bool inBurst = layout && session.LastLayout is { } last && clock.GetElapsedTime(last, now) < LayoutIdle;
            bool periodic = session.LastAttempt is not { } prior ||
                whileEditing && clock.GetElapsedTime(prior, now) >= TimeSpan.FromHours(1);
            bool capture = force || (layout ? !inBurst : periodic);
            if (whileEditing || force) session.LastLayout = layout && !force ? now : null;
            if (!capture && (!whileEditing || session.SavedDay == day)) return;
            try
            {
                CheckDirectory();
                RejectRedirect(filePath);
                if (capture)
                {
                    WriteRecent(stamp);
                    session.LastAttempt = now;
                }
            }
            catch (Exception error) when (BackupFailure(error))
            {
                session.LastLayout = null;
                if (force) throw new IOException("삭제 직전 백업을 만들 수 없어 변경을 중단했습니다. 저장 공간과 권한을 확인하세요.", error);
                if (!session.WarningReported) session.WarningPending = true;
            }

            if (session.SavedDay == day) return;
            try
            {
                CheckDirectory();
                RejectRedirect(filePath);
                WriteDaily(stamp, day);
                session.SavedDay = day;
            }
            catch (Exception error) when (BackupFailure(error))
            {
                if (!session.WarningReported) session.WarningPending = true;
            }
        }
    }

    private static bool BackupFailure(Exception error) =>
        error is IOException or UnauthorizedAccessException or NotSupportedException or SecurityException;

    private void WriteRecent(DateTimeOffset wallTime)
    {
        RejectRedirect(recent);
        Directory.CreateDirectory(recent);
        var existing = OrderedSnapshots(recent);
        var stamp = wallTime;
        while (File.Exists(PathFor(recent, stamp)) || File.Exists(PathFor(directory, stamp))) stamp = stamp.AddTicks(1);
        // Monotonic write order even on coarse file systems or after the clock goes backwards.
        var writtenAt = wallTime.UtcDateTime;
        if (existing.Length > 0 && writtenAt < existing[0].File.LastWriteTimeUtc.AddSeconds(2))
            writtenAt = existing[0].File.LastWriteTimeUtc.AddSeconds(2);
        Publish(recent, PathFor(recent, stamp), writtenAt);
        foreach (var expired in existing.Skip(Limit - 1)) TryDelete(expired.File.FullName);
        CleanupTemps(recent, wallTime);
    }

    private void WriteDaily(DateTimeOffset stamp, DateOnly day)
    {
        RejectRedirect(daily);
        Directory.CreateDirectory(daily);
        var previous = DailyPoints();
        // The first pre-edit copy for a local date wins, including after a restart.
        if (!previous.Any(point => point.Day == day))
            Publish(daily, DailyPath(stamp, day), stamp.UtcDateTime);
        foreach (var old in previous.Where(p => p.Day != day).Skip(DailyLimit - 1))
            TryDelete(DailyPath(old.Stamp, old.Day!.Value));
        CleanupTemps(daily, stamp);
    }

    private void Publish(string folder, string target, DateTime? writtenAt = null)
    {
        var temporary = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var input = File.OpenRead(filePath))
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                input.CopyTo(output);
                output.Flush(flushToDisk: true);
            }
            if (writtenAt.HasValue) File.SetLastWriteTimeUtc(temporary, writtenAt.Value);
            File.Move(temporary, target);
        }
        finally { TryDelete(temporary); }
    }

    private static void CleanupTemps(string folder, DateTimeOffset now)
    {
        var cutoff = now.UtcDateTime - TemporaryLifetime;
        foreach (var orphan in new DirectoryInfo(folder).EnumerateFiles("*.tmp"))
            if (orphan.LastWriteTimeUtc < cutoff) TryDelete(orphan.FullName);
    }

    internal bool TakeWarning()
    {
        lock (session)
        {
            if (!session.WarningPending) return false;
            session.WarningPending = false;
            session.WarningReported = true;
            return true;
        }
    }

    internal DateTimeOffset[] Dates()
    {
        CheckDirectory();
        return OrderedSnapshots(recent).Concat(OrderedSnapshots(directory)).Select(snapshot => snapshot.Stamp).ToArray();
    }

    internal BackupPoint[] History()
    {
        CheckDirectory();
        return OrderedSnapshots(recent).Select(s => new BackupPoint(s.Stamp))
            .Concat(DailyPoints()).Concat(OrderedSnapshots(directory).Select(s => new BackupPoint(s.Stamp))).ToArray();
    }

    private BackupPoint[] DailyPoints()
    {
        RejectRedirect(daily);
        if (!Directory.Exists(daily)) return [];
        var points = new List<BackupPoint>();
        foreach (var file in Directory.EnumerateFiles(daily, "*.json"))
        {
            string name = Path.GetFileNameWithoutExtension(file);
            if (name.Length > 9 && name[8] == '-' && DateOnly.TryParseExact(name[..8], "yyyyMMdd",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) && TryStamp(name[9..], out var stamp))
                points.Add(new(stamp, day));
        }
        return points.OrderByDescending(p => p.Day).ToArray();
    }

    private static bool TryStamp(string name, out DateTimeOffset stamp) =>
        DateTimeOffset.TryParseExact(name, TimestampFormat, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out stamp);

    private static (DateTimeOffset Stamp, FileInfo File)[] OrderedSnapshots(string folder)
    {
        RejectRedirect(folder);
        if (!Directory.Exists(folder)) return [];
        var files = new List<(DateTimeOffset Stamp, FileInfo File)>();
        foreach (var file in new DirectoryInfo(folder).EnumerateFiles("*.json"))
            if (TryStamp(Path.GetFileNameWithoutExtension(file.Name), out var stamp)) files.Add((stamp, file));
        return files.OrderByDescending(snapshot => snapshot.File.LastWriteTimeUtc)
            .ThenByDescending(snapshot => snapshot.File.Name, StringComparer.Ordinal).ToArray();
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException or SecurityException)
        {
            // A menu can still be reading a snapshot. Retry on the next rotation.
        }
    }

    internal FileStream Open(DateTimeOffset stamp, DateOnly? day = null)
    {
        CheckDirectory();
        RejectRedirect(day == null ? recent : daily);
        string path = day is { } date ? DailyPath(stamp, date) : PathFor(recent, stamp);
        if (day == null && !File.Exists(path)) path = PathFor(directory, stamp);
        RejectRedirect(path);
        return File.OpenRead(path);
    }

    private string DailyPath(DateTimeOffset stamp, DateOnly day) => Path.Combine(daily,
        day.ToString("yyyyMMdd", CultureInfo.InvariantCulture) + "-" + FileName(stamp));

    private static string FileName(DateTimeOffset stamp) =>
        stamp.UtcDateTime.ToString(TimestampFormat, CultureInfo.InvariantCulture) + ".json";

    private static string PathFor(string folder, DateTimeOffset stamp) => Path.Combine(folder, FileName(stamp));

    private void CheckDirectory()
    {
        var root = Path.GetPathRoot(filePath)!;
        if (root.StartsWith(@"\\", StringComparison.Ordinal) || new DriveInfo(root).DriveType == DriveType.Network)
            throw new IOException("자동 백업은 로컬 디스크에서만 사용할 수 있습니다.");
        var accountDirectory = Path.GetDirectoryName(filePath)!;
        RejectRedirect(Path.GetDirectoryName(accountDirectory)!);
        RejectRedirect(accountDirectory);
        RejectRedirect(directory);
    }

    private static void RejectRedirect(string path)
    {
        try
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("자동 백업 경로가 다른 위치로 연결되어 있습니다.");
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException) { }
    }
}
