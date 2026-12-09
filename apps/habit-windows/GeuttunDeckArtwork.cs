using System.Buffers.Binary;
using System.Buffers.Text;
using System.IO;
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

    // Only the rendered thumbnail is stored. A saved deck never follows an image path or loads a remote image.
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
            using var saved = new MemoryStream();
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(pixels));
            encoder.Save(saved);
            if (saved.Length > MaxPngBytes) throw new InvalidDataException("아이콘을 저장할 수 있는 크기를 초과했습니다.");
            return Convert.ToBase64String(saved.GetBuffer(), 0, (int)saved.Length);
        }
        catch (Exception e) when (e is FormatException or NotSupportedException or COMException or ArgumentException)
        {
            throw new InvalidDataException("이미지를 열 수 없습니다. 다른 그림을 선택해 주세요.", e);
        }
    }

    internal static bool IsThumbnail(string? encoded)
    {
        if (encoded is not { Length: >= 32 and <= MaxPngBytes * 4 / 3 } ||
            !Base64.IsValid(encoded, out var length) || length is < 45 or > MaxPngBytes) return false;
        Span<byte> header = stackalloc byte[24];
        return Convert.TryFromBase64Chars(encoded.AsSpan(0, 32), header, out var read) && read == header.Length &&
            header.StartsWith(PngHeader) && BinaryPrimitives.ReadUInt32BigEndian(header[16..]) is >= 1 and <= Pixels &&
            BinaryPrimitives.ReadUInt32BigEndian(header[20..]) is >= 1 and <= Pixels;
    }

    internal static BitmapSource? Preview(string? encoded)
    {
        if (!IsThumbnail(encoded)) return null;
        try
        {
            using var input = new MemoryStream(Convert.FromBase64String(encoded!), writable: false);
            var frame = new PngBitmapDecoder(input, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad).Frames[0];
            frame.Freeze();
            return frame;
        }
        catch (Exception e) when (e is IOException or FormatException or NotSupportedException or COMException or ArgumentException)
        {
            return null;
        }
    }
}
