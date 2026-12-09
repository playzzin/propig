using System.Buffers.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ProPig.Habits;

// Page backgrounds: one picture spread across all 8x4 keys, like a Stream Deck full-screen background.
internal static partial class GeuttunDeckArtwork
{
    private const int BackgroundWidth = 1920, BackgroundHeight = 960;
    private const int MaxBackgroundInput = 16 * 1024 * 1024;
    internal const int MaxBackgroundBytes = 720 * 1024;
    private static readonly int[] Qualities = [84, 74, 64, 54];

    // Only the re-encoded JPEG is stored. A saved deck never follows the picture's path.
    internal static string ImportBackground(string path)
    {
        if (path is not { Length: >= 3 and <= 2048 } || !char.IsAsciiLetter(path[0]) || path[1] != ':' ||
            path[2] is not ('\\' or '/') || path.AsSpan(2).Contains(':') ||
            Path.GetExtension(path).ToLowerInvariant() is not (".png" or ".jpg" or ".jpeg" or ".bmp"))
            throw new InvalidDataException("PNG, JPEG 또는 BMP 그림을 선택해 주세요.");
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return ImportBackground(file);
    }

    internal static string ImportBackground(Stream file)
    {
        if (!file.CanRead || !file.CanSeek || file.Length is < 8 or > MaxBackgroundInput)
            throw new InvalidDataException("배경 그림은 16MB까지 선택할 수 있습니다.");
        file.Position = 0;
        var data = new byte[(int)file.Length];
        file.ReadExactly(data);
        if (file.ReadByte() != -1) throw new InvalidDataException("읽는 동안 그림 파일의 크기가 변경되었습니다.");
        try
        {
            using var input = new MemoryStream(data, writable: false);
            var decoder = BitmapDecoder.Create(input, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnDemand);
            var frame = decoder.Frames[0];
            if (frame.PixelWidth is <= 0 or > 12_000 || frame.PixelHeight is <= 0 or > 12_000 ||
                (long)frame.PixelWidth * frame.PixelHeight > 64_000_000)
                throw new InvalidDataException("그림 크기는 6,400만 픽셀, 한 변은 12,000픽셀까지 지원합니다.");
            // Decode just large enough to cover 1920x960, then keep the centred 2:1 part the 8x4 keys show.
            var scale = Math.Min(1, Math.Max((double)BackgroundWidth / frame.PixelWidth, (double)BackgroundHeight / frame.PixelHeight));
            input.Position = 0;
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            image.StreamSource = input;
            image.DecodePixelWidth = Math.Max(1, (int)Math.Round(frame.PixelWidth * scale));
            image.EndInit();
            int width = image.PixelWidth, height = image.PixelHeight;
            int cropWidth = Math.Min(width, Math.Max(1, height * 2)), cropHeight = Math.Min(height, Math.Max(1, width / 2));
            var source = new System.Windows.Rect((width - cropWidth) / 2, (height - cropHeight) / 2, cropWidth, cropHeight);
            // Flatten transparency onto black so a transparent PNG cannot turn white behind light text.
            var visual = new DrawingVisual();
            using (var context = visual.RenderOpen())
            {
                context.DrawRectangle(Brushes.Black, null, new System.Windows.Rect(0, 0, cropWidth, cropHeight));
                context.PushTransform(new TranslateTransform(-source.X, -source.Y));
                context.DrawImage(image, new System.Windows.Rect(0, 0, width, height));
                context.Pop();
            }
            var flat = new RenderTargetBitmap(cropWidth, cropHeight, 96, 96, PixelFormats.Pbgra32);
            flat.Render(visual);
            foreach (var quality in Qualities)
            {
                using var saved = new MemoryStream();
                var encoder = new JpegBitmapEncoder { QualityLevel = quality };
                encoder.Frames.Add(BitmapFrame.Create(flat));
                encoder.Save(saved);
                if (saved.Length <= MaxBackgroundBytes) return Convert.ToBase64String(saved.GetBuffer(), 0, (int)saved.Length);
            }
            throw new InvalidDataException("배경 그림이 너무 복잡해 저장할 수 없습니다. 다른 그림을 선택해 주세요.");
        }
        catch (Exception e) when (e is FormatException or NotSupportedException or COMException or ArgumentException or OverflowException)
        {
            throw new InvalidDataException("그림을 열 수 없습니다. 다른 그림을 선택해 주세요.", e);
        }
    }

    internal static bool IsBackground(string? encoded)
    {
        if (encoded is not { Length: >= 16 } || encoded.Length > (MaxBackgroundBytes + 2) / 3 * 4 ||
            !Base64.IsValid(encoded, out var length) || length is < 8 or > MaxBackgroundBytes) return false;
        Span<byte> header = stackalloc byte[3];
        return Convert.TryFromBase64Chars(encoded.AsSpan(0, 4), header, out var read) && read == 3 &&
            header[0] == 0xff && header[1] == 0xd8 && header[2] == 0xff;
    }

    internal static BitmapSource? BackgroundPreview(string? encoded)
    {
        if (!IsBackground(encoded)) return null;
        try
        {
            using var input = new MemoryStream(Convert.FromBase64String(encoded!), writable: false);
            var frame = new JpegBitmapDecoder(input, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad).Frames[0];
            frame.Freeze();
            return frame;
        }
        catch (Exception e) when (e is IOException or FormatException or NotSupportedException or COMException or ArgumentException)
        {
            return null;
        }
    }

    // Average relative luminance (0-1) behind each key when the picture fills an area of this aspect
    // ratio, cropped at the centre like ImageBrush UniformToFill. Slots are numbered row by row.
    internal static double[] SlotLuminance(BitmapSource picture, int columns, int rows, double areaAspect)
    {
        var small = new FormatConvertedBitmap(picture, PixelFormats.Bgra32, null, 0);
        int width = small.PixelWidth, height = small.PixelHeight;
        var pixels = new byte[width * height * 4];
        small.CopyPixels(pixels, width * 4, 0);
        var aspect = double.IsFinite(areaAspect) && areaAspect > 0 ? areaAspect : (double)columns / rows;
        double cropWidth = width, cropHeight = height;
        if ((double)width / height > aspect) cropWidth = height * aspect; else cropHeight = width / aspect;
        double left = (width - cropWidth) / 2, top = (height - cropHeight) / 2;
        var result = new double[columns * rows];
        for (var slot = 0; slot < result.Length; slot++)
        {
            int column = slot % columns, row = slot / columns;
            int x0 = (int)(left + cropWidth * column / columns), x1 = (int)(left + cropWidth * (column + 1) / columns);
            int y0 = (int)(top + cropHeight * row / rows), y1 = (int)(top + cropHeight * (row + 1) / rows);
            int stepX = Math.Max(1, (x1 - x0) / 12), stepY = Math.Max(1, (y1 - y0) / 12);
            double sum = 0; var count = 0;
            for (var y = y0; y < Math.Max(y0 + 1, y1) && y < height; y += stepY)
                for (var x = x0; x < Math.Max(x0 + 1, x1) && x < width; x += stepX)
                {
                    var i = (y * width + x) * 4;
                    sum += Luminance(Color.FromRgb(pixels[i + 2], pixels[i + 1], pixels[i]));
                    count++;
                }
            result[slot] = count == 0 ? 0 : sum / count;
        }
        return result;
    }

    internal static double Luminance(Color color)
    {
        static double Channel(byte value)
        {
            var c = value / 255d;
            return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Channel(color.R) + 0.7152 * Channel(color.G) + 0.0722 * Channel(color.B);
    }

    internal static double Contrast(double a, double b) => (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
}
