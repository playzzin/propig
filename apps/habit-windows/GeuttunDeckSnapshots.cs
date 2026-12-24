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

// Its own type, so the deck and the launcher can show why a deletion stopped.
internal sealed class BackupRequiredException(Exception cause) :
    IOException("삭제 직전 백업을 만들지 못해 변경을 중단했어요. 저장 공간과 폴더 권한을 확인하세요.", cause);

internal sealed partial class GeuttunDeckSnapshots
{
    // Shared by the deck and the launcher. The root keeps the JSON copies made before the
    // split and the permanent .v<version>.bak files; both stay restorable and are never
    // rotated. Only the two subdirectories take part in rotation.
    internal const int Limit = 20, DailyLimit = 14;
    private static readonly TimeSpan LayoutIdle = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan TemporaryLifetime = TimeSpan.FromMinutes(5);
    private const string TimestampFormat = "yyyyMMdd'T'HHmmss'.'fffffff'Z'";
    private static readonly ConcurrentDictionary<string, Session> Sessions = new(StringComparer.OrdinalIgnoreCase);

    private sealed class Session
    {
        internal long? LastSuccess, LastFailure, LastLayout, DailyFailure;
        internal DateOnly? SavedDay;
        internal bool WarningPending;
        internal bool WarningReported;
        internal void Warn() { if (!WarningReported) WarningPending = true; }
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
            session.LastSuccess = session.LastFailure = session.LastLayout = session.DailyFailure = null;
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
    internal void ProtectUpgrade(int previous, int next, Func<Stream, int> readValidatedVersion)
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
                // A version field alone does not make a usable recovery file.
                if (readValidatedVersion(existing) == previous) return;
            }
            catch (Exception error) when (error is System.Text.Json.JsonException or InvalidDataException or ArgumentException) { }
            throw new IOException("이전 버전 백업을 확인할 수 없어 저장을 중단했습니다. 백업 폴더를 확인해 주세요.");
        }
        Publish(directory, copy);
    }

    // The caller holds the live file's mutex until the replacement has finished.
    // force: always take a recent copy. layout: a run of grid or shape changes keeps only the
    // state before it began. required: refuse the edit (a deletion) if that copy fails.
    internal void BeforeWrite(bool whileEditing, bool force = false, bool layout = false, bool required = false)
    {
        if (Save(whileEditing, force || required, layout, out var failure) != null || !required || failure == null) return;
        // The refusal says why. The general warning would only replace it on screen.
        lock (session) session.WarningPending = false;
        throw new BackupRequiredException(failure);
    }

    internal DateTimeOffset SaveNow() => Save(whileEditing: true, force: true, layout: false, out var failure) ??
        throw new IOException("백업을 확인할 수 없어요. 저장 공간과 폴더 권한을 확인하세요.", failure);

    private DateTimeOffset? Save(bool whileEditing, bool force, bool layout, out Exception? failure)
    {
        failure = null;
        if (!File.Exists(filePath)) return null;
        lock (session)
        {
            var now = clock.GetTimestamp();
            var wallTime = clock.GetUtcNow();
            var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(wallTime, clock.LocalTimeZone).DateTime);
            bool Passed(long? since, TimeSpan wait) => since is not { } start || clock.GetElapsedTime(start, now) >= wait;

            bool due = session.LastFailure != null ? Passed(session.LastFailure, RetryDelay) :
                session.LastSuccess == null || whileEditing && Passed(session.LastSuccess, TimeSpan.FromHours(1));
            bool capture = force || (layout ? Passed(session.LastLayout, LayoutIdle) : due);
            // Any other edit ends a run of layout changes. Turning a page does not.
            if (whileEditing || force) session.LastLayout = layout && !force ? now : null;

            DateTimeOffset? verified = null;
            if (capture)
            {
                try
                {
                    CheckDirectory();
                    RejectRedirect(filePath);
                    var (stamp, expired) = WriteRecent(wallTime);
                    verified = stamp;
                    session.LastSuccess = now;
                    session.LastFailure = null;
                    // Only a verified copy may push out an earlier recovery point.
                    foreach (var old in expired) TryDelete(old.FullName);
                    CleanupTemps(recent, wallTime);
                    CleanupTemps(directory, wallTime);
                }
                catch (Exception error) when (BackupFailure(error))
                {
                    if (verified == null)
                    {
                        failure = error;
                        session.LastFailure = now;
                        // The state before this run was not kept, so the next change tries again.
                        session.LastLayout = null;
                    }
                    session.Warn();
                }
            }

            // Tracked apart from the recent copies: a failing daily folder must not
            // make every edit add, and so rotate, a recent copy.
            if (session.SavedDay != day && (capture || whileEditing) && (force || Passed(session.DailyFailure, RetryDelay)))
            {
                try
                {
                    CheckDirectory();
                    RejectRedirect(filePath);
                    WriteDaily(wallTime, day);
                    session.SavedDay = day;
                    session.DailyFailure = null;
                }
                catch (Exception error) when (BackupFailure(error))
                {
                    session.DailyFailure = now;
                    session.Warn();
                }
            }
            return verified;
        }
    }

    private static bool BackupFailure(Exception error) =>
        error is IOException or UnauthorizedAccessException or NotSupportedException or SecurityException;

    private (DateTimeOffset Stamp, FileInfo[] Expired) WriteRecent(DateTimeOffset wallTime)
    {
        RejectRedirect(recent);
        Directory.CreateDirectory(recent);
        var existing = OrderedSnapshots(recent);
        var stamp = wallTime;
        while (File.Exists(PathFor(recent, stamp)) || File.Exists(PathFor(directory, stamp))) stamp = stamp.AddTicks(1);
        // Persist the creation order separately from the displayed wall time.
        // Leave a gap even on file systems with coarse time resolution.
        var writtenAt = wallTime.UtcDateTime;
        foreach (var (_, file) in existing.Take(1).Concat(OrderedSnapshots(directory).Take(1)))
            if (writtenAt < file.LastWriteTimeUtc.AddSeconds(2)) writtenAt = file.LastWriteTimeUtc.AddSeconds(2);
        Publish(recent, PathFor(recent, stamp), writtenAt);
        return (stamp, existing.Skip(Limit - 1).Select(snapshot => snapshot.File).ToArray());
    }

    private void WriteDaily(DateTimeOffset stamp, DateOnly day)
    {
        RejectRedirect(daily);
        Directory.CreateDirectory(daily);
        var previous = DailyPoints();
        // The first pre-edit copy for a local date wins, including after a restart.
        if (!previous.Any(point => point.Day == day))
            Publish(daily, DailyPath(stamp, day), stamp.UtcDateTime);
        foreach (var old in previous.Where(point => point.Day != day).Skip(DailyLimit - 1))
            TryDelete(DailyPath(old.Stamp, old.Day!.Value));
        CleanupTemps(daily, stamp);
    }

    private void Publish(string folder, string target, DateTime? writtenAt = null)
    {
        var temporary = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var source = File.OpenRead(filePath))
            {
                using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    source.CopyTo(output);
                    output.Flush(flushToDisk: true);
                }
                // Read the copy back before it counts as a recovery point.
                using var copy = File.OpenRead(temporary);
                if (source.Length != copy.Length || Digest(source) != Digest(copy))
                    throw new IOException("백업 파일이 원본과 다릅니다.");
            }
            if (writtenAt is { } time) File.SetLastWriteTimeUtc(temporary, time);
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

    // Newest first, including root copies an older build may have added since.
    internal DateTimeOffset[] Dates()
    {
        CheckDirectory();
        return OrderedSnapshots(recent).Concat(OrderedSnapshots(directory))
            .OrderByDescending(snapshot => snapshot.File.LastWriteTimeUtc).Select(snapshot => snapshot.Stamp).ToArray();
    }

    // For the restore lists: recent copies, one per day, then the copies made before the split.
    internal BackupPoint[] History()
    {
        CheckDirectory();
        return OrderedSnapshots(recent).Select(snapshot => new BackupPoint(snapshot.Stamp)).Concat(DailyPoints())
            .Concat(OrderedSnapshots(directory).Select(snapshot => new BackupPoint(snapshot.Stamp))).ToArray();
    }

    // Every copy, newest first. A damaged file can still fall back to a daily or older one.
    private BackupPoint[] RecoveryPoints()
    {
        CheckDirectory();
        return OrderedSnapshots(recent).Concat(OrderedSnapshots(directory))
            .Select(snapshot => (Point: new BackupPoint(snapshot.Stamp), Time: snapshot.File.LastWriteTimeUtc))
            .Concat(DailyPoints().Select(point => (Point: point, Time: point.Stamp.UtcDateTime)))
            .OrderByDescending(item => item.Time).Select(item => item.Point).ToArray();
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
        return points.OrderByDescending(point => point.Day).ToArray();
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
        catch (Exception error) when (BackupFailure(error))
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
