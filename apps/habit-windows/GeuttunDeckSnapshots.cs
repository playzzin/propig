using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Security;

namespace ProPig.Habits;

internal sealed record GeuttunDeckSnapshot(DateTimeOffset SavedAt, string ProfileName, int PageCount, int KeyCount)
{
    internal string ProfileId { get; init; } = "default";
    internal bool IsActive { get; init; } = true;
    internal string LocalTime => SavedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
    internal string RestoredName => "복원 · " + SavedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
    internal string Counts => $"페이지 {PageCount}개 · 키 {KeyCount}개";
}

internal sealed partial class GeuttunDeckSnapshots
{
    // Shared by XL and the launcher. Only timestamped JSON files count toward this
    // limit; the original .v<version>.bak saved on promotion is never rotated.
    internal const int Limit = 20;
    private static readonly TimeSpan TemporaryLifetime = TimeSpan.FromMinutes(5);
    private const string TimestampFormat = "yyyyMMdd'T'HHmmss'.'fffffff'Z'";
    private static readonly ConcurrentDictionary<string, Session> Sessions = new(StringComparer.OrdinalIgnoreCase);

    private sealed class Session
    {
        internal long? LastSuccess, LastFailure;
        internal bool WarningPending;
        internal bool WarningReported;
    }

    private readonly string filePath;
    private readonly string directory;
    private readonly Session session;
    private readonly TimeProvider clock;

    internal GeuttunDeckSnapshots(string path, TimeProvider clock)
    {
        filePath = Path.GetFullPath(path);
        directory = FolderFor(filePath);
        session = Sessions.GetOrAdd(filePath, _ => new());
        this.clock = clock;
    }

    internal static string FolderFor(string deckFile) => Path.Combine(Path.GetDirectoryName(deckFile)!, "snapshots");

    internal static void Forget(string deckFilePath)
    {
        if (!Sessions.TryGetValue(Path.GetFullPath(deckFilePath), out var session)) return;
        lock (session)
        {
            session.LastSuccess = session.LastFailure = null;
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
        var temporary = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var input = File.OpenRead(filePath))
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                input.CopyTo(output);
                output.Flush(flushToDisk: true);
            }
            File.Move(temporary, copy);
        }
        finally { TryDelete(temporary); }
    }

    internal void BeforeWrite(bool whileEditing, bool force = false) => Save(whileEditing,force);

    internal DateTimeOffset SaveNow() => Save(true,true) ??
        throw new IOException("백업을 확인할 수 없어요. 저장 공간과 폴더 권한을 확인하세요.");

    private DateTimeOffset? Save(bool whileEditing, bool force)
    {
        if (!File.Exists(filePath)) return null;
        lock (session)
        {
            var now = clock.GetTimestamp();
            bool written = false;
            if (!force)
            {
                if (session.LastFailure is { } failed)
                {
                    if (clock.GetElapsedTime(failed, now) < TimeSpan.FromMinutes(1)) return null;
                }
                else if (session.LastSuccess is { } previous &&
                    (!whileEditing || clock.GetElapsedTime(previous, now) < TimeSpan.FromHours(1))) return null;
            }
            DateTimeOffset? verified = null;
            try
            {
                CheckDirectory();
                RejectRedirect(filePath);
                Directory.CreateDirectory(directory);
                var existing = OrderedSnapshots();
                var wallTime = clock.GetUtcNow();
                var stamp = wallTime;
                while (File.Exists(PathFor(stamp))) stamp = stamp.AddTicks(1);
                var temporary = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".tmp");
                try
                {
                    File.Copy(filePath, temporary);
                    // Never rotate an earlier recovery point until the copy matches.
                    using (var source = File.OpenRead(filePath))
                    using (var copy = File.OpenRead(temporary))
                        if (source.Length != copy.Length ||
                            !System.Security.Cryptography.SHA256.HashData(source).AsSpan().SequenceEqual(System.Security.Cryptography.SHA256.HashData(copy)))
                            throw new IOException("백업 파일이 원본과 다릅니다.");
                    // Persist the creation order separately from the displayed wall time.
                    // Leave a gap even on file systems with coarse time resolution.
                    var writtenAt = wallTime.UtcDateTime;
                    if (existing.Length > 0 && writtenAt < existing[0].File.LastWriteTimeUtc.AddSeconds(2))
                        writtenAt = existing[0].File.LastWriteTimeUtc.AddSeconds(2);
                    File.SetLastWriteTimeUtc(temporary, writtenAt);
                    File.Move(temporary, PathFor(stamp));
                    written = true;
                    verified = stamp;
                    session.LastSuccess = now;
                    session.LastFailure = null;
                }
                finally { TryDelete(temporary); }

                // Rotation considers only the files present before this write.
                foreach (var expired in existing.Skip(Limit - 1)) TryDelete(expired.File.FullName);
                var cutoff = wallTime.UtcDateTime - TemporaryLifetime;
                foreach (var orphan in new DirectoryInfo(directory).EnumerateFiles("*.tmp"))
                    if (orphan.LastWriteTimeUtc < cutoff) TryDelete(orphan.FullName);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException or SecurityException)
            {
                if (!written) session.LastFailure = now;
                if (!session.WarningReported) session.WarningPending = true;
            }
            return verified;
        }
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
        return OrderedSnapshots().Select(snapshot => snapshot.Stamp).ToArray();
    }

    private (DateTimeOffset Stamp, FileInfo File)[] OrderedSnapshots()
    {
        if (!Directory.Exists(directory)) return [];
        var files = new List<(DateTimeOffset Stamp, FileInfo File)>();
        foreach (var file in new DirectoryInfo(directory).EnumerateFiles("*.json"))
            if (DateTimeOffset.TryParseExact(Path.GetFileNameWithoutExtension(file.Name), TimestampFormat,
                CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var stamp))
                files.Add((stamp, file));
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

    internal FileStream Open(DateTimeOffset stamp)
    {
        CheckDirectory();
        var path = PathFor(stamp);
        RejectRedirect(path);
        return File.OpenRead(path);
    }

    private string PathFor(DateTimeOffset stamp) =>
        Path.Combine(directory, stamp.UtcDateTime.ToString(TimestampFormat, CultureInfo.InvariantCulture) + ".json");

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
