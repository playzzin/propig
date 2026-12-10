using System.Buffers.Binary;
using System.Buffers.Text;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ProPig.Habits;

internal static partial class GeuttunDeckArtwork
{
    private const int Pixels = 96;
    private const int MaxInputBytes = 4 * 1024 * 1024;
    private const int MaxPngBytes = 48 * 1024;
    private static ReadOnlySpan<byte> PngHeader => [137, 80, 78, 71, 13, 10, 26, 10, 0, 0, 0, 13, 73, 72, 68, 82];

    internal const string MissingArtworkHint = "키 이미지를 읽을 수 없어 기본 아이콘을 표시합니다.";

    // Bound both the encoded strings and the decoded frames kept across deserializations.
    private sealed record CacheValue(string Encoded, KeyImage? Face, long Bytes);
    private static readonly Dictionary<string, LinkedListNode<CacheValue>> cache = new(StringComparer.Ordinal);
    private static readonly LinkedList<CacheValue> recent = new();
    private static long cacheBytes;
    private const long MaxCacheBytes = 24 * 1024 * 1024;
    private sealed record Verdict(bool Valid);
    private static readonly Verdict good = new(true), bad = new(false);
    private static readonly ConditionalWeakTable<string, Verdict> inspected = new();

    // Artwork is embedded. A saved deck never follows an image path or loads a remote image.
    internal static string Import(string path, bool legacyFormats = false)
    {
        if (path is not { Length: >= 3 and <= 2048 } || !char.IsAsciiLetter(path[0]) || path[1] != ':' ||
            path[2] is not ('\\' or '/') || path.AsSpan(2).Contains(':') ||
            !CanImportExtension(Path.GetExtension(path), legacyFormats))
            throw new InvalidDataException("이 PC에서 지원하는 이미지 파일을 선택해 주세요.");
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Import(file, legacyFormats);
    }

    // Called with an already verified local file handle or a fixed resource from this assembly.
    // No file or URL is opened here and the caller retains ownership of the input stream.
    internal static string Import(Stream file, bool legacyFormats = false)
    {
        if (!file.CanRead || !file.CanSeek || file.Length is < 8 or > MaxInputBytes)
            throw new InvalidDataException("이미지는 4MB까지 선택할 수 있습니다.");
        file.Position = 0;
        byte[] data = new byte[(int)file.Length];
        file.ReadExactly(data);
        if (file.ReadByte() != -1) throw new InvalidDataException("읽는 동안 이미지 파일의 크기가 변경되었습니다.");
        var bytes = data.AsSpan();
        if (bytes.StartsWith("GIF87a"u8) || bytes.StartsWith("GIF89a"u8))
        {
            if (!legacyFormats) throw new InvalidDataException("PNG 또는 JPEG 형식의 이미지를 선택해 주세요.");
            var encoded = Convert.ToBase64String(data);
            if (LoadKeyImage(encoded) is not { } gif)
                throw new InvalidDataException("손상되었거나 지원 범위(한 변 1024픽셀, 120프레임)를 넘는 GIF입니다.");
            return gif.Animation != null ? encoded : EncodePng(gif.Poster);
        }
        if (bytes.StartsWith(PngHeader) && !CompletePng(bytes)) throw InvalidLegacyImage();
        if (!bytes.StartsWith(PngHeader) && !bytes.StartsWith((ReadOnlySpan<byte>)[0xff, 0xd8, 0xff]))
            data = legacyFormats ? LegacyStill(data) : throw new InvalidDataException("PNG 또는 JPEG 형식의 이미지를 선택해 주세요.");
        using var input = new MemoryStream(data, writable: false);

        try
        {
            input.Position = 0;
            var decoder = BitmapDecoder.Create(input, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnDemand);
            var frame = decoder.Frames[0];
            if (frame.PixelWidth is <= 0 or > 8192 || frame.PixelHeight is <= 0 or > 8192 ||
                (long)frame.PixelWidth * frame.PixelHeight > 24_000_000)
                throw new InvalidDataException("이미지 크기는 2,400만 픽셀, 한 변은 8192픽셀까지 지원합니다.");
            input.Position = 0;
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            image.StreamSource = input;
            if (frame.PixelWidth >= frame.PixelHeight) image.DecodePixelWidth = Math.Min(frame.PixelWidth, Pixels);
            else image.DecodePixelHeight = Math.Min(frame.PixelHeight, Pixels);
            image.EndInit();
            var pixels = new WriteableBitmap(new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0));
            return EncodePng(pixels);
        }
        catch (Exception e) when (e is FormatException or NotSupportedException or COMException or ArgumentException)
        {
            throw new InvalidDataException("이미지를 열 수 없습니다. 다른 그림을 선택해 주세요.", e);
        }
    }

    private static string EncodePng(BitmapSource image)
    {
        using var saved = new MemoryStream();
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        encoder.Save(saved);
        if (saved.Length > MaxPngBytes) throw new InvalidDataException("아이콘을 저장할 수 있는 크기를 초과했습니다.");
        return Convert.ToBase64String(saved.GetBuffer(), 0, (int)saved.Length);
    }

    internal static bool IsThumbnail(string? encoded) =>
        encoded != null && (inspected.TryGetValue(encoded, out var verdict) ? verdict.Valid : LoadKeyImage(encoded) != null);

    internal static bool IsAnimatedIcon(string? encoded) =>
        encoded != null && HasGifHeader(encoded) && IsThumbnail(encoded);

    internal static BitmapSource? Preview(string? encoded) => LoadKeyImage(encoded)?.Poster;

    internal static KeyImage? LoadKeyImage(string? encoded)
    {
        if (encoded == null) return null;
        bool gif = HasGifHeader(encoded);
        int limit = gif ? MaxInputBytes : MaxPngBytes;
        if (encoded.Length < 20 || encoded.Length > (limit + 2) / 3 * 4 ||
            !gif && !encoded.StartsWith("iVBORw0KGgo", StringComparison.Ordinal) ||
            inspected.TryGetValue(encoded, out var known) && !known.Valid) return null;

        lock (cache)
        {
            if (cache.TryGetValue(encoded, out var hit))
            {
                recent.Remove(hit);
                recent.AddLast(hit);
                inspected.AddOrUpdate(encoded, hit.Value.Face == null ? bad : good);
                return hit.Value.Face;
            }
        }

        // A store read and a visible tile can request the same artwork on different threads.
        // Decode outside the lock. Only frozen frame data is shared with the WPF thread.
        KeyImage? face = Decode(encoded, gif, limit);
        inspected.AddOrUpdate(encoded, face == null ? bad : good);
        lock (cache)
        {
            if (cache.TryGetValue(encoded, out var existing)) return existing.Value.Face;
            long bytes = encoded.Length * 2L;
            if (face != null) bytes += (long)face.Poster.PixelWidth * face.Poster.PixelHeight * 4 * (face.Animation?.KeyFrames.Count ?? 1);
            var node = recent.AddLast(new CacheValue(encoded, face, bytes));
            cache.Add(encoded, node);
            cacheBytes += bytes;
            while (cache.Count > 128 || cacheBytes > MaxCacheBytes)
            {
                var oldest = recent.First!.Value;
                recent.RemoveFirst();
                cache.Remove(oldest.Encoded);
                cacheBytes -= oldest.Bytes;
            }
        }
        return face;
    }

    private static KeyImage? Decode(string encoded, bool gif, int limit)
    {
        try
        {
            if (!Base64.IsValid(encoded, out var size) || size > limit) return null;
            var bytes = Convert.FromBase64String(encoded);
            if (gif) return GifLayoutOf(bytes) is { } layout ? DecodeGif(bytes, layout) : null;
            if (bytes.Length < 45 || !bytes.AsSpan().StartsWith(PngHeader) ||
                BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(16)) is < 1 or > Pixels ||
                BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(20)) is < 1 or > Pixels || !CompletePng(bytes)) return null;
            using var input = new MemoryStream(bytes, writable: false);
            var frame = new PngBitmapDecoder(input, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad).Frames[0];
            // Materialize pixels now so a delayed decoder failure cannot escape during painting.
            var picture = new WriteableBitmap(new FormatConvertedBitmap(frame, PixelFormats.Pbgra32, null, 0));
            picture.Freeze();
            return new(picture);
        }
        catch (Exception e) when (e is IOException or FormatException or NotSupportedException or ExternalException
            or InvalidOperationException or ArgumentException or OverflowException or OutOfMemoryException)
        {
            return null;
        }
    }

    private static readonly uint[] pngCrc = BuildCrcTable();

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint i = 0; i < table.Length; i++)
        {
            uint crc = i;
            for (int bit = 0; bit < 8; bit++) crc = (crc >> 1) ^ ((crc & 1) != 0 ? 0xedb88320u : 0);
            table[i] = crc;
        }
        return table;
    }

    // WIC can return pixels from an incomplete PNG. Require intact chunks through IEND before decoding.
    private static bool CompletePng(ReadOnlySpan<byte> data)
    {
        bool pixels = false;
        int offset = 8;
        while (data.Length - offset >= 12)
        {
            uint length = BinaryPrimitives.ReadUInt32BigEndian(data[offset..]);
            if (length > data.Length - offset - 12) return false;
            var chunk = data.Slice(offset + 4, 4 + (int)length);
            uint crc = uint.MaxValue;
            foreach (byte b in chunk) crc = pngCrc[(byte)(crc ^ b)] ^ (crc >> 8);
            if (~crc != BinaryPrimitives.ReadUInt32BigEndian(data[(offset + 8 + (int)length)..])) return false;
            offset += 12 + (int)length;
            if (chunk.StartsWith("IDAT"u8)) pixels |= length > 0;
            if (chunk.StartsWith("IEND"u8)) return pixels && length == 0 && offset == data.Length;
        }
        return false;
    }
}
