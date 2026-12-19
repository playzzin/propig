using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

namespace ProPig.Habits;

// A native XL key face. The three sprite sheets are local resources shipped with the app.
internal sealed class GeuttunDeckBrandFace : Image
{
    private sealed class Strip(BitmapSource sheet, int edge)
    {
        internal BitmapSource Poster { get; } = Frame(sheet, edge, 0);
        private ObjectAnimationUsingKeyFrames? sequence;
        internal ObjectAnimationUsingKeyFrames Animation
        {
            get
            {
                if (sequence != null) return sequence;
                var result = new ObjectAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(48 * 40),
                    FillBehavior = FillBehavior.Stop, RepeatBehavior = new RepeatBehavior(1) };
                for (int i = 0; i < 48; i++)
                    result.KeyFrames.Add(new DiscreteObjectKeyFrame(i == 0 ? Poster : Frame(sheet, edge, i),
                        KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(i * 40))));
                result.Freeze();
                return sequence = result;
            }
        }

        private static BitmapSource Frame(BitmapSource source, int size, int index)
        {
            var frame = new CroppedBitmap(source, new Int32Rect(index % 8 * size, index / 8 * size, size, size));
            frame.Freeze();
            return frame;
        }
    }
    private static readonly Dictionary<string, Strip?> strips = new(StringComparer.Ordinal);
    private readonly Button owner;
    private readonly Strip strip;
    private AnimationClock? clock;
    private bool engaged;

    internal static string? Brand(GeuttunDeckKey key)
    {
        if (key is not { Action: "web", Icon: "globe", Image: null } ||
            !Uri.TryCreate(key.Target, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") ||
            !uri.IsDefaultPort || uri.UserInfo.Length != 0) return null;
        return uri.IdnHost.ToLowerInvariant() switch
        {
            "google.com" or "www.google.com" or "google.co.kr" or "www.google.co.kr" => "google",
            "youtube.com" or "www.youtube.com" or "m.youtube.com" or "youtu.be" => "youtube",
            "propig-63524.web.app" or "propig-63524.firebaseapp.com" => "propig",
            _ => null
        };
    }

    internal static GeuttunDeckBrandFace? Create(GeuttunDeckKey key, Button owner)
    {
        if (Brand(key) is not string name) return null;
        if (!strips.TryGetValue(name, out var art)) strips[name] = art = LoadStrip(name);
        return art == null ? null : new(owner, art);
    }

    private static Strip? LoadStrip(string name)
    {
        try
        {
            var resource = Application.GetResourceStream(new Uri($"pack://application:,,,/ProPig.Habits;component/Assets/MiraBox/{name}-frames.png"));
            if (resource == null) return null;
            using var source = resource.Stream;
            var sheet = new BitmapImage();
            sheet.BeginInit();
            sheet.CacheOption = BitmapCacheOption.OnLoad;
            sheet.DecodePixelWidth = 768; // 96 physical pixels per square key; bounded even on a populated XL.
            sheet.StreamSource = source;
            sheet.EndInit();
            sheet.Freeze();
            var edge = sheet.PixelWidth / 8;
            if (edge < 1 || sheet.PixelWidth != 8 * edge || sheet.PixelHeight != 6 * edge) return null;
            return new(sheet, edge);
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or NotSupportedException or FormatException or ArgumentException)
        { return null; } // The ordinary key glyph remains available if an optional art resource is missing.
    }

    private GeuttunDeckBrandFace(Button owner, Strip strip)
    {
        this.owner = owner;
        this.strip = strip;
        Source = strip.Poster;
        Width = Height = 64;
        Stretch = Stretch.Uniform;
        IsHitTestVisible = false;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        Loaded += (_, _) =>
        {
            owner.MouseEnter += Hover;
            owner.MouseLeave += Hover;
            owner.IsKeyboardFocusedChanged += StateChanged;
            owner.IsEnabledChanged += StateChanged;
            IsVisibleChanged += StateChanged;
            SystemParameters.StaticPropertyChanged += PreferencesChanged;
            CheckInteraction();
        };
        Unloaded += (_, _) =>
        {
            owner.MouseEnter -= Hover;
            owner.MouseLeave -= Hover;
            owner.IsKeyboardFocusedChanged -= StateChanged;
            owner.IsEnabledChanged -= StateChanged;
            IsVisibleChanged -= StateChanged;
            SystemParameters.StaticPropertyChanged -= PreferencesChanged;
            engaged = false;
            Stop();
        };
    }

    private void Hover(object sender, MouseEventArgs args) => CheckInteraction();
    private void StateChanged(object sender, DependencyPropertyChangedEventArgs args) => CheckInteraction();
    private void PreferencesChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName is null or "" or nameof(SystemParameters.HighContrast) or nameof(SystemParameters.ClientAreaAnimation))
            CheckInteraction();
    }

    internal static bool MotionAllowed(bool highContrast, bool clientAreaAnimation) => !highContrast && clientAreaAnimation;

    // Both surfaces use the same short press and release. Only the paint layer
    // scales, so a press near an edge and a drag keep the original hit target.
    internal static void PressSurface(FrameworkElement face, bool pressed, bool hover = false)
    {
        if (!MotionAllowed(SystemParameters.HighContrast, SystemParameters.ClientAreaAnimation))
        {
            face.RenderTransform = Transform.Identity;
            return;
        }
        var transform = face.RenderTransform as ScaleTransform;
        if (transform == null || transform.IsFrozen)
        {
            face.RenderTransformOrigin = new(.5, .5);
            face.RenderTransform = transform = new ScaleTransform();
        }
        double amount = pressed ? .96 : hover ? 1.035 : 1;
        var animation = new DoubleAnimation(transform.ScaleX, amount, TimeSpan.FromMilliseconds(pressed ? 65 : 110))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop
        };
        transform.ScaleX = transform.ScaleY = amount;
        transform.BeginAnimation(ScaleTransform.ScaleXProperty, animation);
        transform.BeginAnimation(ScaleTransform.ScaleYProperty, animation);
    }

    private void CheckInteraction()
    {
        if (!IsLoaded || !IsVisible || !owner.IsEnabled || !(owner.IsMouseOver || owner.IsKeyboardFocused) ||
            !MotionAllowed(SystemParameters.HighContrast, SystemParameters.ClientAreaAnimation))
        {
            engaged = false;
            Stop();
            return;
        }
        if (engaged) return;
        engaged = true;
        clock = (AnimationClock)strip.Animation.CreateClock(true);
        clock.Completed += Finished;
        ApplyAnimationClock(SourceProperty, clock);
    }

    private void Finished(object? sender, EventArgs args) { if (ReferenceEquals(sender, clock)) Stop(); }

    private void Stop()
    {
        if (clock == null) return;
        clock.Completed -= Finished;
        clock.Controller?.Remove();
        ApplyAnimationClock(SourceProperty, null);
        clock = null;
    }
}
