using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ProPig.Habits;

internal sealed record ShelfText(Guid Id, string Text, DateTimeOffset At, bool Pinned = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Category = null);
internal sealed record ShelfPicture(Guid Id, string Name, int Width, int Height, int Bytes,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Favorite = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Category = null);
internal sealed record ShelfState(bool Record, ShelfText[] Texts, ShelfPicture[] Pictures, bool CopyOnly = false)
{
    internal static readonly ShelfState Empty = new(false, [], []);
    internal const int MaxRecent = 100, MaxPinned = 30, MaxChars = 16_384;
    internal const int MaxPictures = 64, LifetimeDays = 30;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ExcludedApps { get; init; }

    internal static bool Matches(string value, string? category, string query) =>
        query.StartsWith('#') ? category?.Contains(query[1..], StringComparison.OrdinalIgnoreCase) == true :
        value.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            category?.Contains(query, StringComparison.OrdinalIgnoreCase) == true;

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
        var entry = new ShelfText(match?.Id ?? Guid.NewGuid(), text, at, Category: match?.Category);
        return this with { Texts = [.. Texts.Where(t => t.Pinned), entry,
            .. Texts.Where(t => !t.Pinned && t.Id != entry.Id).Take(MaxRecent - 1)] };
    }

    internal ShelfState TogglePin(Guid id, DateTimeOffset now)
    {
        var found = Texts.FirstOrDefault(t => t.Id == id) ?? throw new InvalidOperationException("이미 지워진 항목입니다.");
        return SetFavorites([found], !found.Pinned, now);
    }

    internal static Guid IdOf(object item) => item is ShelfText t ? t.Id : ((ShelfPicture)item).Id;
    internal static bool Starred(object item) => item is ShelfText t ? t.Pinned : ((ShelfPicture)item).Favorite;

    // Use the exact version that was selected, including the capture time of a recent copy.
    internal void RequireCurrent(IReadOnlyList<object> items)
    {
        if (items.Count == 0 || items.Any(item => item is ShelfText t ? !Texts.Contains(t) :
                item is not ShelfPicture p || !Pictures.Contains(p)))
            throw new InvalidOperationException("목록이 바뀌었어요. 항목을 다시 선택해 주세요.");
    }

    internal ShelfState SetFavorites(object[] items, bool favorite, DateTimeOffset now)
    {
        RequireCurrent(items);
        var ids = items.Select(IdOf).ToHashSet();
        if (items[0] is ShelfPicture)
        {
            var next = Pictures.Select(p => ids.Contains(p.Id) ? p with { Favorite = favorite } : p);
            return this with { Pictures = next.OrderByDescending(p => p.Favorite).ToArray() };
        }
        var changed = Texts.Where(t => ids.Contains(t.Id) && t.Pinned != favorite)
            .Select(t => t with { Pinned = favorite, At = now }).ToArray();
        var rest = Texts.Where(t => !ids.Contains(t.Id) || t.Pinned == favorite);
        var texts = rest.Where(t => t.Pinned).Concat(changed).Concat(rest.Where(t => !t.Pinned)).ToArray();
        if (texts.Count(t => t.Pinned) > MaxPinned)
            throw new InvalidOperationException($"즐겨찾기 문구는 {MaxPinned}개까지 보관할 수 있어요.");
        if (texts.Count(t => !t.Pinned) > MaxRecent)
            throw new InvalidOperationException("최근 기록이 가득 찼어요. 기록을 일부 지운 후 즐겨찾기를 해제하세요.");
        return this with { Texts = texts };
    }

    internal ShelfState MoveCards(object[] items, object target, bool after)
    {
        RequireCurrent([.. items, target]);
        if (items.Any(item => item.GetType() != target.GetType() || Starred(item) != Starred(target)))
            throw new InvalidOperationException("같은 영역 안에서 옮겨 주세요. 별을 누르면 즐겨찾기를 바꿀 수 있어요.");
        var ids = items.Select(IdOf).ToHashSet();
        if (ids.Contains(IdOf(target))) return this;
        T[] Move<T>(T[] sequence) where T : class
        {
            var list = sequence.Where(x => !ids.Contains(IdOf(x))).ToList();
            int position = list.IndexOf((T)target) + (after ? 1 : 0);
            list.InsertRange(position, sequence.Where(x => ids.Contains(IdOf(x))));
            return list.ToArray();
        }
        return target is ShelfPicture ? this with { Pictures = Move(Pictures) } : this with { Texts = Move(Texts) };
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

    // Compare only same-size candidates, on a worker. Unreadable originals are never discarded.
    internal ShelfImport[] NewPictures(ShelfPicture[] existing, ShelfImport[] incoming)
    {
        var unique = new List<ShelfImport>();
        foreach (var image in incoming)
        {
            if (unique.Any(x => x.Data.AsSpan().SequenceEqual(image.Data))) continue;
            bool matches = false;
            foreach (var saved in existing.Where(x => x.Bytes == image.Data.Length &&
                x.Width == image.Info.Width && x.Height == image.Info.Height))
            {
                try
                {
                    if (!ReadPicture(saved).AsSpan().SequenceEqual(image.Data)) continue;
                    matches = true;
                    break;
                }
                catch (Exception error) when (error is IOException or InvalidDataException or CryptographicException)
                { /* Allow re-import if the only matching original is unreadable. */ }
            }
            if (!matches) unique.Add(image);
        }
        return unique.ToArray();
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

    internal ShelfState ReadForSearch()
    {
        CheckFolder();
        // A read-only search must not prune history or save settings.
        var snapshot = ReadIndex();
        return snapshot with { Texts = snapshot.Texts.Where(t => t.Pinned).ToArray() };
    }

    private ShelfState ReadIndex()
    {
        try
        {
            var state = JsonSerializer.Deserialize<ShelfState>(ReadBytes(index, MaxIndex));
            if (state?.Texts == null || state.Pictures == null || state.Texts.Length > ShelfState.MaxRecent + ShelfState.MaxPinned ||
                state.ExcludedApps is { Length: > 512 } ||
                state.Texts.Any(t => t == null || !ShelfState.ValidText(t.Text) || t.Category is { Length: > 32 }) ||
                state.Pictures.Length > ShelfState.MaxPictures || state.Pictures.Any(p => p == null ||
                    string.IsNullOrWhiteSpace(p.Name) || p.Name.Length > 80 || p.Category is { Length: > 32 } ||
                    p.Bytes is < 1 or > GeuttunShelfImages.MaxBytes))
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
                state = state with { Pictures = pictures.OrderByDescending(p => p.Favorite).ToArray() };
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
