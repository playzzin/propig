using System.IO;
using System.Text;
using System.Windows;

namespace ProPig.Habits;

// Copies only known OS/browser formats while the drop object is still on its STA.
// The caller resolves the resulting strings later and never obtains an arbitrary managed object.
internal static class GeuttunDeckDropData
{
    internal sealed record Entry(bool IsPath, string Value);
    internal const int Limit = 32;
    private const int MaxChars = 4096 * GeuttunDeckGrid.Maximum + 128;
    private const string UriList = "text/uri-list", UriListUtf8 = "text/uri-list;charset=utf-8", UrlW = "UniformResourceLocatorW";
    private static readonly string[] Formats = [DataFormats.FileDrop, UriList, UriListUtf8, UrlW, DataFormats.UnicodeText, DataFormats.Text];
    private static readonly Encoding Utf8 = new UTF8Encoding(false, true), Utf16 = new UnicodeEncoding(false, false, true);

    internal static bool Advertised(IDataObject data) => Formats.Any(format => data.GetDataPresent(format, false));

    internal static Entry[] Capture(IDataObject data, int capacity = Limit)
    {
        if (capacity is < 1 or > GeuttunDeckGrid.Maximum) throw new ArgumentOutOfRangeException(nameof(capacity));
        // Explorer and browsers often advertise Unicode, text/uri-list, and a shell URL for the very same item.
        var format = Formats.FirstOrDefault(f => data.GetDataPresent(f, false));
        if (format == null) throw Invalid();
        if (format == DataFormats.FileDrop)
        {
            if (!data.TryGetData<string[]>(format, false, out var paths) || paths == null || paths.Length == 0) throw Invalid();
            if (paths.Length > capacity) throw TooMany(capacity);
            return paths.Select(p => new Entry(true, Field(p))).ToArray();
        }

        var text = ReadText(data, format, capacity);
        var list = format is UriList or UriListUtf8;
        var result = new List<Entry>();
        using var reader = new StringReader(text);
        while (reader.ReadLine() is { } raw)
        {
            var line = raw.Trim();
            if (line.Length == 0 || list && line.StartsWith('#')) continue;
            if (result.Count >= capacity) throw TooMany(capacity);
            if (format == UrlW && result.Count != 0) throw Invalid();
            if (!list && line.Length >= 2 && line[0] == '"' && line[^1] == '"') line = line[1..^1];
            var value = Field(line);
            if (!list && value.Length >= 3 && char.IsAsciiLetter(value[0]) && value[1] == ':' && value[2] is '\\' or '/')
                result.Add(new(true, value));
            else if (Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.IsFile)
            {
                if (uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0) throw Invalid();
                if (uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase))
                {
                    var local = Uri.UnescapeDataString(uri.AbsolutePath.TrimStart('/')).Replace('/', '\\');
                    if (local.Length < 3 || !char.IsAsciiLetter(local[0]) || local[1] != ':' || local[2] != '\\') throw Invalid();
                    result.Add(new(true, Field(local)));
                }
                else
                {
                    if (uri.IsUnc || uri.Host.Length != 0) throw Invalid();
                    result.Add(new(true, Field(uri.LocalPath)));
                }
            }
            else if (Uri.TryCreate(value, UriKind.Absolute, out uri) && uri.Scheme is "https" or "http") result.Add(new(false, value));
            else if (format == DataFormats.UnicodeText || format == DataFormats.Text) result.Add(new(false, value));
            else throw Invalid();
        }
        return result.Count > 0 ? result.ToArray() : throw Invalid();
    }

    private static string ReadText(IDataObject data, string format, int capacity)
    {
        string? text;
        if (!data.TryGetData<string>(format, false, out text) || text == null)
        {
            byte[] bytes;
            if (data.TryGetData<MemoryStream>(format, false, out var stream) && stream != null && stream.Length is > 0 and <= MaxChars * 2 + 2)
                bytes = stream.ToArray();
            else if (data.TryGetData<byte[]>(format, false, out var payload) && payload is { Length: > 0 and <= MaxChars * 2 + 2 })
                bytes = payload;
            else throw Invalid();
            text = (format == UrlW || format == DataFormats.UnicodeText ? Utf16 : Utf8).GetString(bytes);
        }
        if (text.Length > 4096 * capacity + 128) throw TooMany(capacity);
        text = text.TrimStart('\uFEFF').TrimEnd('\0');
        if (text.Contains('\0')) throw Invalid();
        return text;
    }

    private static string Field(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 4096 || value.Any(char.IsControl)) throw Invalid();
        return value;
    }

    internal static GeuttunDeckSlotChange[] Plan(IReadOnlyList<GeuttunDeckKey> keys, bool batch, int slot, int capacity,
        IReadOnlyDictionary<int, GeuttunDeckKey> previous, ulong unavailable = 0)
    {
        if (keys.Count == 0 || slot < 0 || slot >= capacity) throw Invalid();
        if (!batch && keys.Count == 1) return [new(slot, previous.GetValueOrDefault(slot), keys[0])];
        var empty = Enumerable.Range(slot, capacity - slot)
            .Where(i => !previous.ContainsKey(i) && (unavailable & (1UL << i)) == 0).Take(keys.Count).ToArray();
        if (empty.Length < keys.Count) throw new ArgumentException($"{slot + 1}번 키부터 빈 자리가 {empty.Length}개입니다. {keys.Count}개를 놓으려면 앞쪽 키나 다른 페이지를 선택하세요.");
        return keys.Select((key, i) => new GeuttunDeckSlotChange(empty[i], null, key)).ToArray();
    }

    private static ArgumentException TooMany(int capacity) => new($"한 번에 키 {capacity}개까지 등록할 수 있습니다.");
    private static ArgumentException Invalid() => new("이 PC의 파일·폴더, 웹 주소 또는 Ctrl+C 같은 단축키를 선택하세요.");
}
