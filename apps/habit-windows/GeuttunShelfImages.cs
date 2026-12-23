using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ProPig.Habits;

internal sealed record ShelfImport(ShelfPicture Info, byte[] Data, BitmapSource Preview, int? RestoreAt = null);

internal static class GeuttunShelfImages
{
    internal const int MaxBytes = 16 * 1024 * 1024;
    internal const int BatchSize = 8;
    internal const string FileFilter = "이미지 (*.png;*.jpg;*.jpeg;*.bmp)|*.png;*.jpg;*.jpeg;*.bmp";

    private static void CheckSize(BitmapSource image)
    {
        if (image.PixelWidth is < 1 or > 16384 || image.PixelHeight is < 1 or > 16384 ||
            (long)image.PixelWidth * image.PixelHeight > 24_000_000)
            throw new InvalidOperationException("이미지가 너무 커요. 2,400만 화소 이하로 줄여 주세요.");
    }

    private static void CheckLength(long bytes)
    {
        if (bytes is < 1 or > MaxBytes) throw new InvalidOperationException("사진 한 장의 크기는 16MB 이하여야 해요.");
    }

    private static byte[] Png(BitmapSource source)
    {
        CheckSize(source);
        using var stream = new MemoryStream();
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(source));
        encoder.Save(stream);
        return stream.ToArray();
    }

    internal static BitmapSource Decode(byte[] data, int edge = 0)
    {
        CheckLength(data.Length);
        using var stream = new MemoryStream(data, writable: false);
        BitmapDecoder decoder = data.AsSpan().StartsWith(PngHeader)
            ? new PngBitmapDecoder(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None)
            : data.AsSpan().StartsWith(JpegHeader)
                ? new JpegBitmapDecoder(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None)
                : data.AsSpan().StartsWith("BM"u8)
                    ? new BmpBitmapDecoder(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None)
                    : throw new InvalidOperationException("PNG, JPG, BMP 이미지만 추가할 수 있어요.");
        var frame = decoder.Frames[0];
        CheckSize(frame);
        var result = new BitmapImage();
        result.BeginInit();
        result.CacheOption = BitmapCacheOption.OnLoad;
        result.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
        if (edge > 0 && Math.Max(frame.PixelWidth, frame.PixelHeight) > edge)
        {
            if (frame.PixelWidth > frame.PixelHeight) result.DecodePixelWidth = edge;
            else result.DecodePixelHeight = edge;
        }
        stream.Position = 0;
        result.StreamSource = stream;
        result.EndInit();
        result.Freeze();
        return result;
    }

    private static ReadOnlySpan<byte> PngHeader => [137, 80, 78, 71, 13, 10, 26, 10];
    private static ReadOnlySpan<byte> JpegHeader => [0xff, 0xd8, 0xff];

    internal static ShelfImport Import(byte[] data, string name)
    {
        var source = Decode(data);
        var caption = string.IsNullOrWhiteSpace(name) ? "이미지" : name.Trim();
        if (caption.Length > 80) caption = caption[..79] + "…";
        var item = new ShelfPicture(Guid.NewGuid(), caption, source.PixelWidth, source.PixelHeight, data.Length);
        return new(item, data, Decode(data, 320));
    }

    internal static ShelfImport FromBitmap(BitmapSource bitmap, string name) => Import(Png(bitmap), name);

    internal static ShelfImport[] FromFiles(string[] paths)
    {
        if (paths.Length is 0 or > BatchSize)
            throw new InvalidOperationException($"한 번에 최대 {BatchSize}장씩 넣어 주세요.");
        return paths.Select(path =>
        {
            if (Path.GetExtension(path).ToLowerInvariant() is not (".png" or ".jpg" or ".jpeg" or ".bmp"))
                throw new InvalidOperationException("PNG, JPG, BMP 이미지만 추가할 수 있어요.");
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            CheckLength(stream.Length);
            var data = new byte[stream.Length];
            stream.ReadExactly(data);
            return Import(data, Path.GetFileNameWithoutExtension(path));
        }).ToArray();
    }

    // Snapshot OLE data on the dispatcher; file IO, encoding and decoding run off the UI thread.
    internal static Func<ShelfImport[]> FromClipboard(IDataObject? data)
    {
        var name = DateTime.Now.ToString("'캡처' HH:mm:ss");
        if (data?.GetDataPresent("PNG", false) == true && data.GetData("PNG", false) is MemoryStream png)
        {
            CheckLength(png.Length);
            var bytes = png.ToArray();
            return () => [Import(bytes, name)];
        }
        if (data?.GetDataPresent(DataFormats.FileDrop, false) == true && data.GetData(DataFormats.FileDrop, false) is string[] files)
            return () => FromFiles(files);
        if (data?.GetData(DataFormats.Bitmap, true) is BitmapSource source)
        {
            CheckSize(source);
            var bitmap = new CachedBitmap(source, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            bitmap.Freeze();
            return () => [FromBitmap(bitmap, name)];
        }
        throw new InvalidOperationException("이미지를 복사하거나 캡처한 뒤 다시 눌러 주세요.");
    }

    internal static (BitmapSource Bitmap, byte[] Png) ForPaste(byte[] bytes)
    {
        var bitmap = Decode(bytes);
        return (bitmap, bytes.AsSpan().StartsWith(PngHeader) ? bytes : Png(bitmap));
    }

    internal static DataObject ClipboardImage(BitmapSource bitmap, byte[] png)
    {
        var result = new DataObject();
        result.SetData("PNG", new MemoryStream(png, writable: false), autoConvert: false);
        result.SetImage(bitmap);
        return result;
    }
}
