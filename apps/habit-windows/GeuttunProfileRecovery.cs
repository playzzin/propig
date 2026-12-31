using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace ProPig.Habits;

// A recovery ticket contains no profile text and grants no access to arbitrary paths.
internal sealed record ProfileRecovery(DateTimeOffset Time, string CurrentHash, string BackupHash, DateOnly? Day = null);

internal sealed partial class GeuttunDeckSnapshots
{
    private static InvalidDataException RecoveryChanged() =>
        new("저장 파일이나 자동 백업이 바뀌었어요. 다시 읽은 뒤 확인해 주세요.");

    private static bool HasKnownHeader(FileStream stream, Func<int, bool> known)
    {
        // A valid JSON document may be from a newer release. Also check
        // truncated JSON before allowing replacement of a damaged old file.
        stream.Position = 0;
        using var mapped = new MemoryStream((int)stream.Length);
        stream.CopyTo(mapped);
        ReadOnlySpan<byte> bytes = mapped.GetBuffer().AsSpan(0, (int)mapped.Length);
        if (bytes.StartsWith(new byte[] { 0xef, 0xbb, 0xbf })) bytes = bytes[3..];
        var reader = new Utf8JsonReader(bytes);
        bool found = false;
        try
        {
            while (reader.Read())
            {
                if (reader.CurrentDepth != 1 || reader.TokenType != JsonTokenType.PropertyName ||
                    !reader.ValueTextEquals("Version"u8)) continue;
                if (found || !reader.Read() || reader.TokenType != JsonTokenType.Number ||
                    !reader.TryGetInt32(out var version) || !known(version)) return false;
                found = true;
            }
        }
        catch (JsonException) { /* Only recover a version we recognized before the break. */ }
        return found;
    }

    private string DamagedHash(int limit, Func<int, bool> known, Func<Stream, int> validate)
    {
        CheckDirectory();
        RejectRedirect(filePath);
        using var live = File.OpenRead(filePath);
        if (live.Length > limit || !HasKnownHeader(live, known))
            throw new InvalidDataException("저장 형식을 확인할 수 없어 원본을 유지했어요. 최신 버전에서 다시 열어 주세요.");
        live.Position = 0;
        try { validate(live); }
        catch (Exception error) when (error is JsonException or InvalidDataException or ArgumentException)
        {
            return Digest(live);
        }
        throw new InvalidOperationException("현재 저장 파일이 정상이에요. 다시 읽기를 눌러 주세요.");
    }

    private static string Digest(Stream stream)
    {
        stream.Position = 0;
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    internal ProfileRecovery FindRecovery(int limit, Func<int, bool> known, Func<Stream, int> validate)
    {
        var hash = DamagedHash(limit, known, validate);
        // Not every backup is complete. Skip bad records but keep their original files.
        foreach (var point in RecoveryPoints())
        {
            try
            {
                using var backup = Open(point.Stamp, point.Day);
                validate(backup);
                return new(point.Stamp, hash, Digest(backup), point.Day);
            }
            catch (Exception error) when (error is JsonException or InvalidDataException or IOException or ArgumentException) { }
        }
        throw new InvalidDataException("열 수 있는 자동 백업이 없어요. 원본 파일은 그대로 보관했어요.");
    }

    // The caller holds the same account-file mutex as ordinary saves. Only the
    // exact bytes the user reviewed may replace a still-damaged supported version.
    internal void Recover(ProfileRecovery ticket, int limit, Func<int, bool> known, Func<Stream, int> validate,
        CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        CheckDirectory();
        using var backup = Open(ticket.Time, ticket.Day);
        validate(backup);
        if (Digest(backup) != ticket.BackupHash) throw RecoveryChanged();
        var tag = Guid.NewGuid().ToString("N");
        var safeCopy = Path.Combine(directory, Path.GetFileName(filePath) + "." + tag + ".damaged");
        var staging = Path.Combine(directory, tag + ".tmp");
        bool created = false;
        try
        {
            using (var destination = new FileStream(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                backup.Position = 0;
                backup.CopyTo(destination);
                destination.Flush(true);
            }
            if (DamagedHash(limit, known, validate) != ticket.CurrentHash) throw RecoveryChanged();
            cancel.ThrowIfCancellationRequested();
            File.Replace(staging, filePath, safeCopy);
        }
        finally { if (created) TryDelete(staging); }
    }
}

internal sealed partial class GeuttunDeckStore
{
    private static bool RecoverableVersion(int version) => version == 1 || KnownVersion(version);

    internal ProfileRecovery FindRecovery() => snapshots.FindRecovery(MaxFileBytes, RecoverableVersion, ValidatedVersion);

    internal void Recover(ProfileRecovery ticket, CancellationToken cancel)
    {
        using (history.Enter())
        {
            file.Exclusive(() =>
            {
                snapshots.Recover(ticket, MaxFileBytes, RecoverableVersion, ValidatedVersion, cancel);
                return true;
            });
            history.Clear();
        }
    }
}

internal sealed partial class QuickLauncherStore
{
    private static int CheckRecovery(Stream input) => ReadBackupFile(input).Version;
    internal ProfileRecovery FindRecovery() => snapshots.FindRecovery(MaxFileBytes, version => version is 1 or 2, CheckRecovery);

    internal void Recover(ProfileRecovery ticket, CancellationToken cancel) => file.Exclusive(() =>
    {
        snapshots.Recover(ticket, MaxFileBytes, version => version is 1 or 2, CheckRecovery, cancel);
        return true;
    });
}
