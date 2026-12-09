using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Security;

namespace ProPig.Habits;

internal sealed record GeuttunDeckSnapshot(DateTimeOffset SavedAt, string ProfileName, int PageCount, int KeyCount)
{
    internal string LocalTime => SavedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
    internal string RestoredName => "복원 · " + SavedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
    internal string Counts => $"페이지 {PageCount}개 · 키 {KeyCount}개";
}

internal sealed class GeuttunDeckSnapshots
{
    private const int Limit = 20;
    private const string TimestampFormat = "yyyyMMdd'T'HHmmss'.'fffffff'Z'";
    private static readonly ConcurrentDictionary<string, Session> Sessions = new(StringComparer.OrdinalIgnoreCase);

    private sealed class Session
    {
        internal long? LastAttempt;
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

    // Called under the deck file mutex, before replacing the live file.
    internal void BeforeWrite(bool whileEditing)
    {
        if (!File.Exists(filePath)) return;
        lock (session)
        {
            var now = clock.GetTimestamp();
            if (session.LastAttempt is { } previous &&
                (!whileEditing || clock.GetElapsedTime(previous, now) < TimeSpan.FromHours(1))) return;
            session.LastAttempt = now;
            try
            {
                CheckDirectory();
                RejectRedirect(filePath);
                Directory.CreateDirectory(directory);
                var stamp = clock.GetUtcNow();
                while (File.Exists(PathFor(stamp))) stamp = stamp.AddTicks(1);
                var temporary = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".tmp");
                try
                {
                    File.Copy(filePath, temporary);
                    File.Move(temporary, PathFor(stamp));
                }
                finally { File.Delete(temporary); }
                foreach (var expired in Dates().Skip(Limit)) File.Delete(PathFor(expired));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException or SecurityException)
            {
                if (!session.WarningReported) session.WarningPending = true;
            }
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
        if (!Directory.Exists(directory)) return [];
        return Directory.EnumerateFiles(directory, "*.json")
            .Select(path => DateTimeOffset.TryParseExact(Path.GetFileNameWithoutExtension(path), TimestampFormat,
                CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var stamp)
                ? stamp : (DateTimeOffset?)null)
            .OfType<DateTimeOffset>().OrderDescending().ToArray();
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
            throw new IOException("XL 배치 백업은 로컬 디스크에서만 사용할 수 있습니다.");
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
                throw new IOException("XL 배치 백업 경로가 다른 위치로 연결되어 있습니다.");
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException) { }
    }
}
