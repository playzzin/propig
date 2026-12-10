using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ProPig.Habits;

// The dock and the picker share these packaged drawings. No other program, account folder or network is consulted.
internal sealed class QuickLauncherCompanion : IDisposable
{
    private static readonly Dictionary<string, BitmapSource> Images = new(StringComparer.Ordinal);
    internal Canvas Back { get; } = Layer();
    internal Canvas Front { get; } = Layer();

    internal static bool Supports(string? id) => id is "geuttun-basic" or "geuttun-wave" or "geuttun-think" or "geuttun-cheer" or "geuttun-rest";
    internal static Thickness Insets(string? id, bool folded) => new(0, Supports(id) ? folded ? 34 : 56 : 0, 0, 0);
    internal static BitmapSource? Portrait(string? id)
    {
        if (id == null || !Supports(id)) return null;
        lock (Images)
        {
            if (Images.TryGetValue(id, out var image)) return image;
            var uri = new Uri($"pack://application:,,,/ProPig.Habits;component/Assets/Launcher/{id}.png");
            try
            {
                using var stream = Application.GetResourceStream(uri)?.Stream;
                if (stream == null) return null;
                var decoder = new PngBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                var frame = decoder.Frames[0];
                frame.Freeze();
                Images[id] = frame;
                return frame;
            }
            catch (Exception error) when (error is IOException or FormatException or NotSupportedException) { return null; }
        }
    }
    private static Canvas Layer() => new() { Width = 74, HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false, Focusable = false, ClipToBounds = false };

    internal QuickLauncherCompanion(string id, bool folded, bool dark, FrameworkElement interaction,
        Func<string,string,BitmapSource?>? readImage = null)
    {
        AutomationProperties.SetAutomationId(Back, "QuickLauncherSkinBack-" + id);
        AutomationProperties.SetAutomationId(Front, "QuickLauncherSkinFront-" + id);
        if (!Supports(id)) return;
        var get = readImage ?? ((key, _) => Portrait(key));
        var image = get(id, "portrait") ?? (id != QuickLauncherSkins.DefaultMascot ? get(QuickLauncherSkins.DefaultMascot,"portrait") : null);
        if (image == null) return;
        var scale = Math.Min((folded ? 46 : 66) / (double)image.PixelWidth, (folded ? 38 : 60) / (double)image.PixelHeight);
        var size = new Size(image.PixelWidth * scale, image.PixelHeight * scale);
        var edge = 8 + Insets(id,folded).Top;
        var top = edge + 4 - size.Height;
        // Split at the shell rim so the resting forearms sit in front of its border. Both slices share one frozen bitmap.
        double y = Math.Clamp(edge - top, 0, size.Height);
        Paint(Back, 0, y);
        Paint(Front, y, size.Height-y);
        void Paint(Canvas canvas, double start, double height)
        {
            if (height <= 0) return;
            var picture = new Image { Source = image, Width = size.Width, Height = size.Height, Stretch = Stretch.Fill,
                Clip = new RectangleGeometry(new Rect(0,start,size.Width,height)), IsHitTestVisible = false };
            RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
            Canvas.SetLeft(picture,(74-size.Width)/2); Canvas.SetTop(picture,top); canvas.Children.Add(picture);
        }
    }

    public void Dispose() { Back.Children.Clear(); Front.Children.Clear(); }
}
