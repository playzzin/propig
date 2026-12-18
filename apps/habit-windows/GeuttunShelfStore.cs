using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ProPig.Habits;

internal sealed record ShelfText(Guid Id, string Text, DateTimeOffset At, bool Pinned = false);
internal sealed record ShelfPicture(Guid Id, string Name, int Width, int Height, int Bytes);
internal sealed record ShelfState(bool Record, ShelfText[] Texts, ShelfPicture[] Pictures, bool CopyOnly = false)
{
    internal static readonly ShelfState Empty = new(false, [], []);
    internal const int MaxRecent = 100, MaxPinned = 30, MaxChars = 16_384;
    internal const int MaxPictures = 64, LifetimeDays = 30;

    internal ShelfState WithoutExpired(DateTimeOffset now)
    {
        if (Texts.All(t => t.Pinned || t.At > now.AddDays(-LifetimeDays))) return this;
        return this with { Texts = Texts.Where(t => t.Pinned || t.At > now.AddDays(-LifetimeDays)).ToArray() };
    }

    internal ShelfState Capture(string text, DateTimeOffset at)
    {
        if (!Record || !ValidText(text)) return this;
        var match = Texts.FirstOrDefault(t => t.Text == text);
        if (match?.Pinned == true) return this;
        var entry = new ShelfText(match?.Id ?? Guid.NewGuid(), text, at);
        return this with { Texts = [.. Texts.Where(t => t.Pinned), entry,
            .. Texts.Where(t => !t.Pinned && t.Id != entry.Id).Take(MaxRecent - 1)] };
    }

    internal ShelfState TogglePin(Guid id, DateTimeOffset now)
    {
        var found = Texts.FirstOrDefault(t => t.Id == id) ?? throw new InvalidOperationException("이미 지워진 항목입니다.");
        if (!found.Pinned && Texts.Count(t => t.Pinned) >= MaxPinned)
            throw new InvalidOperationException($"고정 문구는 {MaxPinned}개까지 보관할 수 있어요.");
        var rest = Texts.Where(t => t.Id != id);
        var changed = found with { Pinned = !found.Pinned, At = now };
        return this with { Texts = [.. rest.Where(t => t.Pinned), changed,
            .. rest.Where(t => !t.Pinned).Take(changed.Pinned ? MaxRecent : MaxRecent - 1)] };
    }

    internal static bool ValidText(string? value) =>
        value is { Length: > 0 and <= MaxChars } && !string.IsNullOrWhiteSpace(value) && !value.Contains('\0');
}

// One local shelf per account, outside the profile JSON, exports and undo snapshots.
// The index references only completely written pictures. No path comes from clipboard data.
internal sealed class GeuttunShelfStore
{
    internal static string FolderFor(string profilePath) => Path.Combine(Path.GetDirectoryName(profilePath)!, "Shelves-v1");
    private readonly string folder, index, mutexName;
    private readonly byte[] entropy;
    private readonly TimeProvider clock;
    private const int MaxIndex = 16 * 1024 * 1024;
    private const long TotalBytes = 256L * 1024 * 1024;

    internal GeuttunShelfStore(string profilePath, TimeProvider? time = null)
    {
        folder = FolderFor(profilePath);
        index = Path.Combine(folder, "library.bin");
        entropy = SHA256.HashData(Encoding.UTF8.GetBytes("Geuttun.Shelves.1/" + Path.GetFileName(Path.GetDirectoryName(profilePath))));
        mutexName = "ProPig.Shelves." + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(folder).ToUpperInvariant())));
        clock = time ?? TimeProvider.System;
    }

    private string PicturePath(Guid id) => Path.Combine(folder, id.ToString("N") + ".pic");

    private static void Guard(string path)
    {
        try
        {
            if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("보관함 경로를 확인해 주세요.");
        }
        catch (FileNotFoundException) { }
        catch (DirectoryNotFoundException) { }
    }

    private void CheckFolder()
    {
        Guard(Path.GetDirectoryName(folder)!);
        Guard(folder);
    }

    private byte[] ReadBytes(string path, int limit)
    {
        Guard(path);
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        if (stream.Length < 1 || stream.Length > limit + 8192L) throw new InvalidDataException();
        var cipher = new byte[stream.Length];
        stream.ReadExactly(cipher);
        var data = ProtectedData.Unprotect(cipher, entropy, DataProtectionScope.CurrentUser);
        if (data.Length > limit) throw new InvalidDataException();
        return data;
    }

    internal byte[] ReadPicture(ShelfPicture picture)
    {
        CheckFolder();
        var data = ReadBytes(PicturePath(picture.Id), GeuttunShelfImages.MaxBytes);
        if (data.Length != picture.Bytes) throw new InvalidDataException();
        return data;
    }

    private void Write(string path, byte[] data)
    {
        var cipher = ProtectedData.Protect(data, entropy, DataProtectionScope.CurrentUser);
        Directory.CreateDirectory(folder);
        CheckFolder();
        Guard(path);
        var temp = path + ".tmp";
        Guard(temp);
        if (File.Exists(temp)) File.Delete(temp);
        using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            stream.Write(cipher);
            stream.Flush(true);
        }
        File.Move(temp, path, overwrite: true);
    }

    private ShelfState ReadIndex()
    {
        try
        {
            var state = JsonSerializer.Deserialize<ShelfState>(ReadBytes(index, MaxIndex));
            if (state?.Texts == null || state.Pictures == null || state.Texts.Length > ShelfState.MaxRecent + ShelfState.MaxPinned ||
                state.Texts.Any(t => t == null || !ShelfState.ValidText(t.Text)) ||
                state.Pictures.Length > ShelfState.MaxPictures || state.Pictures.Any(p => p == null ||
                    string.IsNullOrWhiteSpace(p.Name) || p.Name.Length > 80 || p.Bytes is < 1 or > GeuttunShelfImages.MaxBytes))
                throw new InvalidDataException();
            return state;
        }
        catch (FileNotFoundException) { return ShelfState.Empty; }
        catch (DirectoryNotFoundException) { return ShelfState.Empty; }
    }

    internal ShelfState Update(Func<ShelfState, ShelfState>? change = null, IReadOnlyList<ShelfImport>? add = null)
    {
        using var mutex = new Mutex(false, mutexName);
        try { if (!mutex.WaitOne(2500)) throw new IOException("보관함을 사용 중입니다."); }
        catch (AbandonedMutexException) { }
        try
        {
            CheckFolder();
            var prior = ReadIndex();
            var state = prior.WithoutExpired(clock.GetUtcNow());
            if (change != null) state = change(state);
            var imports = add ?? [];
            if (imports.Count > 0)
            {
                // A restore reuses the ID that linked keys point to. Never overwrite another
                // picture or remove it in the write-failure cleanup below.
                if (imports.Select(i => i.Info.Id).Distinct().Count() != imports.Count ||
                    imports.Any(i => prior.Pictures.Any(p => p.Id == i.Info.Id) || File.Exists(PicturePath(i.Info.Id))))
                    throw new InvalidOperationException("같은 이미지 항목이 이미 있어요. 보관함을 다시 확인해 주세요.");
                if (state.Pictures.Length + imports.Count > ShelfState.MaxPictures ||
                    state.Pictures.Sum(p => (long)p.Bytes) + imports.Sum(p => (long)p.Data.Length) > TotalBytes)
                    throw new InvalidOperationException("이미지는 최대 64장, 합계 256MB까지 보관할 수 있어요.");
                var pictures = state.Pictures.ToList();
                foreach (var item in imports)
                    pictures.Insert(Math.Clamp(item.RestoreAt ?? pictures.Count, 0, pictures.Count), item.Info);
                state = state with { Pictures = pictures.ToArray() };
            }
            if (ReferenceEquals(state, prior)) return state;
            var bytes = JsonSerializer.SerializeToUtf8Bytes(state);
            if (bytes.Length > MaxIndex) throw new InvalidDataException();
            try
            {
                foreach (var item in imports) Write(PicturePath(item.Info.Id), item.Data);
                Write(index, bytes);
            }
            catch
            {
                foreach (var item in imports) RemovePicture(item.Info.Id);
                throw;
            }
            foreach (var old in prior.Pictures)
                if (!state.Pictures.Any(p => p.Id == old.Id)) RemovePicture(old.Id);
            return state;
        }
        finally { mutex.ReleaseMutex(); }
    }

    private void RemovePicture(Guid id)
    {
        try { File.Delete(PicturePath(id)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* Index already committed. */ }
    }
}
