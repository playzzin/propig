using System.Buffers.Binary;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using Drawing = System.Drawing;
using Imaging = System.Drawing.Imaging;

namespace ProPig.Habits;

internal static partial class GeuttunDeckArtwork
{
    internal sealed record KeyImage(BitmapSource Poster, ObjectAnimationUsingKeyFrames? Animation = null)
    {
        internal Image Create(double size)
        {
            var image = Animation == null ? new Image { Source = Poster } : new AnimatedFace(this);
            image.Width = image.Height = size;
            image.Stretch = Stretch.Uniform;
            image.IsHitTestVisible = false;
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            return image;
        }
    }

    private sealed class AnimatedFace : Image
    {
        private readonly ObjectAnimationUsingKeyFrames animation;
        private bool playing;
        private Window? host;

        internal AnimatedFace(KeyImage art)
        {
            Source = art.Poster;
            animation = art.Animation!;
            Loaded += (_, _) =>
            {
                host = Window.GetWindow(this);
                if (host != null) host.StateChanged += HostStateChanged;
                SystemParameters.StaticPropertyChanged += MotionChanged;
                UpdatePlayback();
            };
            Unloaded += (_, _) =>
            {
                SystemParameters.StaticPropertyChanged -= MotionChanged;
                if (host != null) host.StateChanged -= HostStateChanged;
                host = null;
                SetPlaying(false);
            };
            IsVisibleChanged += (_, _) => UpdatePlayback();
        }

        private void MotionChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
        {
            if (args.PropertyName is null or "" or nameof(SystemParameters.HighContrast) or nameof(SystemParameters.ClientAreaAnimation))
                UpdatePlayback();
        }

        private void HostStateChanged(object? sender, EventArgs args) => UpdatePlayback();

        private void UpdatePlayback() => SetPlaying(IsLoaded && IsVisible && host?.WindowState != WindowState.Minimized &&
            GeuttunDeckBrandFace.MotionAllowed(SystemParameters.HighContrast, SystemParameters.ClientAreaAnimation));

        private void SetPlaying(bool value)
        {
            if (playing == value) return;
            playing = value;
            BeginAnimation(SourceProperty, playing ? animation : null);
        }
    }

    private const int MaxGifFrames = 120;
    private const int MaxGifEdge = 1024;
    private const int MaxGifCanvasPixels = 24_000_000;

    private sealed record GifLayout(int Width, int Height, int[] Delays, int? Repeat, int[] MissingControls);

    private static bool HasGifHeader(string encoded) =>
        encoded.StartsWith("R0lGODlh", StringComparison.Ordinal) ||
        encoded.StartsWith("R0lGODdh", StringComparison.Ordinal);

    // Walk the bounded image blocks before giving the GIF to GDI+ to composite its delta frames.
    private static GifLayout? GifLayoutOf(ReadOnlySpan<byte> data)
    {
        if (data.Length is < 14 or > MaxInputBytes ||
            !data.StartsWith("GIF87a"u8) && !data.StartsWith("GIF89a"u8)) return null;
        int width = BinaryPrimitives.ReadUInt16LittleEndian(data[6..]);
        int height = BinaryPrimitives.ReadUInt16LittleEndian(data[8..]);
        if (width is < 1 or > MaxGifEdge || height is < 1 or > MaxGifEdge) return null;

        var delays = new List<int>();
        var missingControls = new List<int>();
        bool hasControl = false;
        int globalPaletteBytes = GifTableSize(data[10]);
        int offset = 13 + globalPaletteBytes, delay = 100;
        int? repeat = null;
        var lengths = new int[4096];
        while (offset < data.Length)
        {
            switch (data[offset++])
            {
                case 0x3b:
                    return delays.Count > 0 && offset == data.Length
                        ? new(width, height, [.. delays], repeat, [.. missingControls]) : null;
                case 0x21:
                    if (offset + 1 >= data.Length) return null;
                    byte label = data[offset++];
                    var extension = data[offset..];
                    if (label == 0xf9)
                    {
                        if (extension.Length < 6 || extension[0] != 4 || extension[5] != 0) return null;
                        int ms = BinaryPrimitives.ReadUInt16LittleEndian(extension[2..]) * 10;
                        delay = ms == 0 ? 100 : Math.Max(20, ms);
                        hasControl = true;
                    }
                    // A plain-text graphic also consumes a preceding graphics control extension.
                    if (label == 0x01) { hasControl = false; delay = 100; }
                    if (label == 0xff && extension.Length >= 16 && extension[0] == 11 &&
                        (extension.Slice(1, 11).SequenceEqual("NETSCAPE2.0"u8) ||
                            extension.Slice(1, 11).SequenceEqual("ANIMEXTS1.0"u8)) &&
                        extension[12] == 3 && extension[13] == 1)
                        repeat = BinaryPrimitives.ReadUInt16LittleEndian(extension[14..]);
                    if (!SkipGifBlocks(data, ref offset)) return null;
                    break;
                case 0x2c:
                    if (offset + 9 >= data.Length || delays.Count == MaxGifFrames ||
                        (long)(delays.Count + 1) * width * height > MaxGifCanvasPixels) return null;
                    int left = BinaryPrimitives.ReadUInt16LittleEndian(data[offset..]);
                    int top = BinaryPrimitives.ReadUInt16LittleEndian(data[(offset + 2)..]);
                    int frameWidth = BinaryPrimitives.ReadUInt16LittleEndian(data[(offset + 4)..]);
                    int frameHeight = BinaryPrimitives.ReadUInt16LittleEndian(data[(offset + 6)..]);
                    if (frameWidth == 0 || frameHeight == 0 || left + frameWidth > width || top + frameHeight > height) return null;
                    int localPaletteBytes = GifTableSize(data[offset + 8]);
                    int colors = (localPaletteBytes == 0 ? globalPaletteBytes : localPaletteBytes) / 3;
                    if (!hasControl) missingControls.Add(offset - 1);
                    offset += 9 + localPaletteBytes;
                    if (colors == 0 || !CompleteGifPixels(data, ref offset, frameWidth * frameHeight, colors, lengths)) return null;
                    delays.Add(delay);
                    delay = 100;
                    hasControl = false;
                    break;
                default:
                    return null;
            }
        }
        return null;
    }

    private static int GifTableSize(byte flags) => (flags & 128) != 0 ? 3 * (2 << (flags & 7)) : 0;

    private static bool SkipGifBlocks(ReadOnlySpan<byte> data, ref int offset)
    {
        while (offset < data.Length)
        {
            int size = data[offset++];
            if (size == 0) return true;
            if (size > data.Length - offset) return false;
            offset += size;
        }
        return false;
    }

    // Some decoders paint a partial image when its LZW stream ends early. Count the pixels described
    // by the codes without expanding them, and require an end code in every image block.
    private static bool CompleteGifPixels(ReadOnlySpan<byte> data, ref int offset, int expected, int colors, int[] lengths)
    {
        if (offset >= data.Length || data[offset] is < 2 or > 8) return false;
        int minimum = data[offset++], clear = 1 << minimum, end = clear + 1;
        int width = minimum + 1, next = end + 1, previousLength = 0, pixels = 0;
        int buffer = 0, bits = 0, inBlock = 0;
        while (true)
        {
            while (bits < width)
            {
                if (inBlock == 0)
                {
                    if (offset >= data.Length) return false;
                    inBlock = data[offset++];
                    if (inBlock == 0 || inBlock > data.Length - offset) return false;
                }
                buffer |= data[offset++] << bits;
                bits += 8;
                inBlock--;
            }
            int code = buffer & ((1 << width) - 1);
            buffer >>= width;
            bits -= width;
            if (code == end)
            {
                offset += inBlock;
                return pixels == expected && SkipGifBlocks(data, ref offset);
            }
            if (code == clear)
            {
                width = minimum + 1;
                next = end + 1;
                previousLength = 0;
                continue;
            }
            int length;
            if (code < clear)
            {
                if (code >= colors) return false;
                length = 1;
            }
            else if (code < next) length = lengths[code];
            else if (code == next && previousLength > 0) length = previousLength + 1;
            else return false;
            pixels += length;
            if (pixels > expected) return false;
            if (previousLength > 0 && next < lengths.Length)
            {
                lengths[next++] = previousLength + 1;
                if (next == (1 << width) && width < 12) width++;
            }
            previousLength = length;
        }
    }

    private static KeyImage? DecodeGif(byte[] bytes, GifLayout layout)
    {
        try
        {
            using var input = new MemoryStream(GifForDecoder(bytes, layout), writable: false);
            using var gif = Drawing.Image.FromStream(input, useEmbeddedColorManagement: false, validateImageData: true);
            if (gif.Width != layout.Width || gif.Height != layout.Height ||
                gif.GetFrameCount(Imaging.FrameDimension.Time) != layout.Delays.Length) return null;

            var scale = Math.Min(1.0, (double)Pixels / Math.Max(layout.Width, layout.Height));
            var bounds = new Drawing.Rectangle(0, 0,
                Math.Max(1, (int)Math.Round(layout.Width * scale)), Math.Max(1, (int)Math.Round(layout.Height * scale)));
            using var canvas = new Drawing.Bitmap(bounds.Width, bounds.Height, Imaging.PixelFormat.Format32bppPArgb);
            using var graphics = Drawing.Graphics.FromImage(canvas);
            graphics.CompositingMode = Drawing.Drawing2D.CompositingMode.SourceCopy;
            graphics.InterpolationMode = Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            var timeline = new ObjectAnimationUsingKeyFrames
            {
                RepeatBehavior = layout.Repeat == 0 ? RepeatBehavior.Forever : new RepeatBehavior((layout.Repeat ?? 0) + 1)
            };
            int elapsed = 0;
            BitmapSource? poster = null;
            for (int index = 0; index < layout.Delays.Length; index++)
            {
                gif.SelectActiveFrame(Imaging.FrameDimension.Time, index);
                graphics.DrawImage(gif, bounds, 0, 0, layout.Width, layout.Height, Drawing.GraphicsUnit.Pixel);
                var frame = CopyGifFrame(canvas, bounds);
                if (layout.Delays.Length == 1) return new(frame);
                poster ??= frame;
                timeline.KeyFrames.Add(new DiscreteObjectKeyFrame(frame, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(elapsed))));
                elapsed += layout.Delays[index];
            }
            timeline.Duration = TimeSpan.FromMilliseconds(elapsed);
            timeline.Freeze();
            return new(poster!, timeline);
        }
        catch (Exception e) when (e is IOException or ArgumentException or ExternalException or NotSupportedException
            or InvalidOperationException or OutOfMemoryException)
        {
            return null;
        }
    }

    private static byte[] GifForDecoder(byte[] original, GifLayout layout)
    {
        // WIC's GIF encoder can omit optional graphic controls. GDI+ then reports only one frame.
        // Give the compositor explicit defaults in its private copy and keep the original in the deck.
        if (layout.Delays.Length == 1 || layout.MissingControls.Length == 0) return original;
        ReadOnlySpan<byte> control = [0x21, 0xf9, 4, 0, 10, 0, 0, 0];
        var result = new byte[original.Length + control.Length * layout.MissingControls.Length];
        int source = 0, target = 0;
        foreach (int descriptor in layout.MissingControls)
        {
            original.AsSpan(source, descriptor - source).CopyTo(result.AsSpan(target));
            target += descriptor - source;
            control.CopyTo(result.AsSpan(target));
            target += control.Length;
            source = descriptor;
        }
        original.AsSpan(source).CopyTo(result.AsSpan(target));
        return result;
    }

    private static BitmapSource CopyGifFrame(Drawing.Bitmap canvas, Drawing.Rectangle bounds)
    {
        var image = canvas.LockBits(bounds, Imaging.ImageLockMode.ReadOnly, Imaging.PixelFormat.Format32bppPArgb);
        try
        {
            int stride = bounds.Width * 4;
            var pixels = new byte[stride * bounds.Height];
            for (int row = 0; row < bounds.Height; row++)
                Marshal.Copy(IntPtr.Add(image.Scan0, row * image.Stride), pixels, row * stride, stride);
            var frame = BitmapSource.Create(bounds.Width, bounds.Height, 96, 96, PixelFormats.Pbgra32, null, pixels, stride);
            frame.Freeze();
            return frame;
        }
        finally { canvas.UnlockBits(image); }
    }
}
