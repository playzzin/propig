using System.Buffers.Binary;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ProPig.Habits;

// Layers are siblings of the shell. All points are WPF DIPs measured from the shell's upper left.
// The transparent window has 8 DIPs outside the character's asymmetric insets.
internal sealed class QuickLauncherCompanion : IDisposable
{
    private const double Margin = 8;
    private sealed record Part(string Name, Rect Bounds);
    private sealed record Frame(Part Body, Part Paws, int Hold = 0);
    private sealed record Animal(Thickness Insets, bool StaysFolded, Frame[] Frames,
        Part? Tail = null, Point Pivot = default, Part? Breath = null);
    private static Part Piece(string name, double x, double y, double w, double h) => new(name, new(x, y, w, h));
    private static readonly Dictionary<string, Animal> Animals = new(StringComparer.Ordinal)
    {
        ["tabby"] = new(new(0, 34, 2, 0), true,
            [new(Piece("back", 1.5, -34, 54, 34), Piece("front", 2.6, -2.1, 49.2, 15.6))],
            Piece("tail", 36.1, -9.4, 23, 21.1), new(.799, .287)),
        ["angora"] = new(new(9, 29, 0, 0), true,
            [new(Piece("back", -1.6, -28.7, 56, 39.8), Piece("front", 1.1, -1.8, 46.2, 9.4))],
            Piece("tail", -8.9, -.3, 36.7, 49), new(.222, .077)),
        ["dino"] = new(new(33, 68, 60, 0), false,
            [new(Piece("back", -32.1, -68, 149.7, 193), Piece("front", -1.9, -2, 62, 124.3))],
            Breath: Piece("snort", 1.5, .2, 55.2, 20)),
        ["croc"] = new(new(4, 48, 19, 0), false,
            [new(Piece("base_back", -3.2, -47.6, 79.6, 92.7), Piece("base_front", 6.2, -2, 53.8, 45)),
             new(Piece("tongue_back", -3, -46.5, 79.2, 90.1), Piece("tongue_front", 6.2, -2, 53.9, 43.7), 500),
             new(Piece("yawn_back", -.6, -47.5, 77.1, 92.5), Piece("yawn_front", 6.9, -2, 53.2, 44.8), 1400)]),
        ["croc_lie"] = new(new(0, 19, 5, 0), true,
            [new(Piece("back", 3.9, -19.1, 58.9, 22.5), Piece("front", 4.9, -2, 55.1, 8.1))])
    };

    internal static bool Supports(string? id) => id != null && Animals.ContainsKey(id);
    internal static Thickness Insets(string? id, bool folded) =>
        id != null && Animals.TryGetValue(id, out var animal) && (!folded || animal.StaysFolded) ? animal.Insets : new Thickness();

    internal Canvas Back { get; } = new() { IsHitTestVisible = false, Focusable = false };
    internal Canvas Front { get; } = new() { IsHitTestVisible = false, Focusable = false };
    internal bool UsesBitmap { get; }

    private readonly string id;
    private readonly Animal animal;
    private readonly bool folded;
    private readonly FrameworkElement interaction;
    private readonly Dictionary<string, ImageSource> images = new(StringComparer.Ordinal);
    private readonly List<int> idleFrames = [];
    private readonly Image body = Sprite("QuickLauncherSkinBody"), paws = Sprite("QuickLauncherSkinPaws");
    private Image? tail, breath;
    private readonly RotateTransform rotation = new();
    private DispatcherTimer? idle;
    private Window? host;
    private int turn;
    private bool attached, disposed, wagging, expression;

    internal QuickLauncherCompanion(string id, bool folded, bool dark, FrameworkElement interaction,
        Func<string, string, BitmapSource?>? readImage = null)
    {
        if (!Animals.TryGetValue(id, out var entry)) throw new ArgumentOutOfRangeException(nameof(id));
        this.id = id;
        this.folded = folded;
        this.interaction = interaction;
        animal = entry;
        AutomationProperties.SetAutomationId(Back, "QuickLauncherSkinBack-" + id);
        AutomationProperties.SetAutomationId(Front, "QuickLauncherSkinFront-" + id);
        if (folded && !animal.StaysFolded) return;
        readImage ??= ReadLocal;
        var rest = animal.Frames[0];
        bool AddBitmap(Part part)
        {
            if (images.ContainsKey(part.Name)) return true;
            var bitmap = readImage(id, part.Name);
            if (bitmap == null) return false;
            images.Add(part.Name, bitmap);
            return true;
        }
        UsesBitmap = AddBitmap(rest.Body) && AddBitmap(rest.Paws) && (animal.Tail == null || AddBitmap(animal.Tail));
        if (!UsesBitmap) images.Clear();
        bool Enable(Part part)
        {
            if (UsesBitmap) return AddBitmap(part);
            images.TryAdd(part.Name, Vector(part));
            return true;
        }
        Enable(rest.Body);
        Enable(rest.Paws);
        Back.Children.Add(body);
        Front.Children.Add(paws);
        PaintFrame(0);
        var shadow = new DropShadowEffect { Direction = 270, ShadowDepth = 1, BlurRadius = 3,
            Color = Colors.Black, Opacity = dark ? .30 : .18, RenderingBias = RenderingBias.Performance };
        shadow.Freeze();
        if (!SystemParameters.HighContrast) paws.Effect = shadow;
        if (animal.Breath is { } puff && Enable(puff))
        {
            breath = Sprite("QuickLauncherSkinBreath");
            Place(breath, puff);
            breath.Visibility = Visibility.Hidden;
            Front.Children.Add(breath);
        }
        if (animal.Tail is { } fur && Enable(fur))
        {
            tail = Sprite("QuickLauncherSkinTail");
            Place(tail, fur);
            tail.RenderTransformOrigin = animal.Pivot;
            tail.RenderTransform = rotation;
            if (!SystemParameters.HighContrast) tail.Effect = shadow;
            Front.Children.Add(tail);
        }
        for (int i = 1; i < animal.Frames.Length; i++)
        {
            var candidate = animal.Frames[i];
            if (Enable(candidate.Body) && Enable(candidate.Paws)) idleFrames.Add(i);
        }
        Front.Loaded += Loaded;
        Front.Unloaded += Unloaded;
        Front.IsVisibleChanged += VisibilityChanged;
    }

    private static Image Sprite(string automationId)
    {
        var sprite = new Image { Stretch = Stretch.Fill, IsHitTestVisible = false, Focusable = false };
        RenderOptions.SetBitmapScalingMode(sprite, BitmapScalingMode.HighQuality);
        AutomationProperties.SetAutomationId(sprite, automationId);
        return sprite;
    }

    private void Place(Image image, Part part)
    {
        image.Source = images[part.Name];
        image.Width = part.Bounds.Width;
        image.Height = part.Bounds.Height;
        Canvas.SetLeft(image, Margin + animal.Insets.Left + part.Bounds.Left);
        Canvas.SetTop(image, Margin + animal.Insets.Top + part.Bounds.Top);
    }

    private void PaintFrame(int index)
    {
        Place(body, animal.Frames[index].Body);
        Place(paws, animal.Frames[index].Paws);
    }

    private void Loaded(object sender, RoutedEventArgs args)
    {
        if (attached || disposed) return;
        attached = true;
        interaction.MouseEnter += PointerChanged;
        interaction.MouseLeave += PointerChanged;
        interaction.IsVisibleChanged += VisibilityChanged;
        host = Window.GetWindow(Front);
        if (host != null) host.StateChanged += StateChanged;
        SystemParameters.StaticPropertyChanged += MotionChanged;
        UpdateMotion();
    }

    private void Unloaded(object sender, RoutedEventArgs args) => Detach();
    private void Detach()
    {
        if (!attached) return;
        attached = false;
        interaction.MouseEnter -= PointerChanged;
        interaction.MouseLeave -= PointerChanged;
        interaction.IsVisibleChanged -= VisibilityChanged;
        if (host != null) host.StateChanged -= StateChanged;
        host = null;
        SystemParameters.StaticPropertyChanged -= MotionChanged;
        StopExpression();
        Wag(false);
    }

    private void PointerChanged(object sender, System.Windows.Input.MouseEventArgs args) => UpdateMotion();
    private void VisibilityChanged(object sender, DependencyPropertyChangedEventArgs args) => UpdateMotion();
    private void StateChanged(object? sender, EventArgs args) => UpdateMotion();
    private void MotionChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is null or "" or nameof(SystemParameters.ClientAreaAnimation) or nameof(SystemParameters.HighContrast))
            UpdateMotion();
    }

    private bool CanAnimate => attached && !disposed && Front.IsVisible && interaction.IsVisible &&
        host?.WindowState != WindowState.Minimized && SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast;

    private void UpdateMotion()
    {
        bool playing = CanAnimate;
        bool over = interaction.IsMouseOver;
        Wag(playing && over);
        if (!playing || over || folded)
        {
            StopExpression();
            return;
        }
        if ((breath != null || idleFrames.Count != 0) && idle?.IsEnabled != true) Schedule(RestDuration());
    }

    private TimeSpan RestDuration() => TimeSpan.FromSeconds(Random.Shared.Next(60, breath == null ? 181 : 121));

    private void Schedule(TimeSpan interval)
    {
        if (idle == null)
        {
            idle = new DispatcherTimer(DispatcherPriority.Background, Front.Dispatcher);
            idle.Tick += IdleTick;
        }
        idle.Stop();
        idle.Interval = interval;
        idle.Start();
    }

    private void IdleTick(object? sender, EventArgs args)
    {
        idle?.Stop();
        if (!CanAnimate || interaction.IsMouseOver || folded) { StopExpression(); return; }
        if (expression)
        {
            StopExpression();
            Schedule(RestDuration());
            return;
        }
        expression = true;
        if (breath != null)
        {
            breath.Visibility = Visibility.Visible;
            Schedule(TimeSpan.FromMilliseconds(1600));
        }
        else if (idleFrames.Count != 0)
        {
            var frame = idleFrames[turn];
            turn = (turn + 1) % idleFrames.Count;
            PaintFrame(frame);
            Schedule(TimeSpan.FromMilliseconds(animal.Frames[frame].Hold));
        }
    }

    private void StopExpression()
    {
        idle?.Stop();
        if (!expression) return;
        expression = false;
        if (breath != null) breath.Visibility = Visibility.Hidden;
        PaintFrame(0);
    }

    private void Wag(bool value)
    {
        if (tail == null || wagging == value) return;
        wagging = value;
        if (!value) { rotation.BeginAnimation(RotateTransform.AngleProperty, null); return; }
        var cycle = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(1150),
            RepeatBehavior = RepeatBehavior.Forever };
        foreach (var (at, angle) in new[] { (0d, 0d), (.35d, 11d), (.70d, -7d), (1d, 0d) })
            cycle.KeyFrames.Add(new SplineDoubleKeyFrame(angle, KeyTime.FromPercent(at), new KeySpline(.42, 0, .58, 1)));
        cycle.Freeze();
        rotation.BeginAnimation(RotateTransform.AngleProperty, cycle);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        Detach();
        Front.Loaded -= Loaded;
        Front.Unloaded -= Unloaded;
        Front.IsVisibleChanged -= VisibilityChanged;
        if (idle != null) { idle.Tick -= IdleTick; idle.Stop(); idle = null; }
    }

    private sealed record CacheEntry(long Size, long Stamp, BitmapSource? Source);
    private static readonly Dictionary<string, CacheEntry> Bitmaps = new(StringComparer.OrdinalIgnoreCase);

    // The filenames and subdirectories are chosen by our finite sprite catalog. No supplied path, URL,
    // executable directory or third-party installation is opened. Try the high-DPI image first.
    private static BitmapSource? ReadLocal(string skin, string stem)
    {
        string directory = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!Path.IsPathFullyQualified(directory)) return null;
        try
        {
            foreach (string name in new[] { "ProPig", "Habits", "LauncherSkins", "char", skin })
            {
                directory = Path.Combine(directory, name);
                var folder = new DirectoryInfo(directory);
                if (!folder.Exists || (folder.Attributes & FileAttributes.ReparsePoint) != 0) return null;
            }
            return DecodeLocal(Path.Combine(directory, stem + "@2x.png")) ?? DecodeLocal(Path.Combine(directory, stem + ".png"));
        }
        catch (Exception error) when (ImageError(error)) { return null; }
    }

    private static bool ImageError(Exception error) => error is IOException or UnauthorizedAccessException or SecurityException or
        FormatException or ExternalException or NotSupportedException or InvalidOperationException or ArgumentException or OverflowException;

    private static BitmapSource? DecodeLocal(string path)
    {
        var file = new FileInfo(path);
        if (!file.Exists || (file.Attributes & FileAttributes.ReparsePoint) != 0 || file.Length is < 45 or > 2 * 1024 * 1024) return null;
        var (size, stamp) = (file.Length, file.LastWriteTimeUtc.Ticks);
        lock (Bitmaps)
            if (Bitmaps.TryGetValue(path, out var found) && found.Size == size && found.Stamp == stamp) return found.Source;
        BitmapSource? source = null;
        try
        {
            using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (input.Length != size) return null;
            Span<byte> header = stackalloc byte[24];
            Span<byte> end = stackalloc byte[12];
            input.ReadExactly(header);
            input.Position = size - end.Length;
            input.ReadExactly(end);
            ReadOnlySpan<byte> png = [137,80,78,71,13,10,26,10,0,0,0,13,73,72,68,82];
            ReadOnlySpan<byte> trailer = [0,0,0,0,73,69,78,68,174,66,96,130];
            if (header.StartsWith(png) && end.SequenceEqual(trailer) &&
                BinaryPrimitives.ReadUInt32BigEndian(header[16..]) is >= 1 and <= 512 &&
                BinaryPrimitives.ReadUInt32BigEndian(header[20..]) is >= 1 and <= 512)
            {
                input.Position = 0;
                var frame = new PngBitmapDecoder(input, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad).Frames[0];
                var pixels = new WriteableBitmap(new FormatConvertedBitmap(frame, PixelFormats.Pbgra32, null, 0));
                pixels.Freeze();
                source = pixels;
            }
        }
        catch (Exception error) when (ImageError(error) || error is OutOfMemoryException) { }
        lock (Bitmaps) Bitmaps[path] = new(size, stamp, source);
        return source;
    }

    private static readonly Dictionary<(string Skin, string Part), DrawingImage> Drawings = new();

    // Original, resolution-independent illustrations for devices without this optional local art.
    // The same empty space over the shell is cut out of the rear drawing as in the layered layout.
    private DrawingImage Vector(Part part)
    {
        lock (Drawings) if (Drawings.TryGetValue((id, part.Name), out var cached)) return cached;
        var group = new DrawingGroup();
        using (var dc = group.Open())
        {
            var page = new Rect(0, 0, 100, 100);
            dc.DrawRectangle(Brushes.Transparent, null, page);
            bool back = part.Name.EndsWith("back", StringComparison.Ordinal);
            if (back)
            {
                var box = part.Bounds;
                var shell = new Rect(-100 * box.X / box.Width, -100 * box.Y / box.Height,
                    5800 / box.Width, 100 + Math.Abs(100 * box.Y / box.Height));
                dc.PushClip(Geometry.Combine(new RectangleGeometry(page), new RectangleGeometry(shell), GeometryCombineMode.Exclude, null));
            }
            var pen = new Sketch(dc);
            if (id is "tabby" or "angora") DrawCat(pen, id == "angora", part.Name);
            else if (id == "dino") DrawDino(pen, part.Name);
            else DrawCroc(pen, id == "croc_lie", part.Name);
            if (back) dc.Pop();
        }
        var image = new DrawingImage(group);
        image.Freeze();
        lock (Drawings) Drawings[(id, part.Name)] = image;
        return image;
    }

    private sealed class Sketch(DrawingContext dc)
    {
        private readonly Dictionary<uint, Brush> inks = [];
        private Brush Ink(uint value)
        {
            if (inks.TryGetValue(value, out var ink)) return ink;
            var brush = new SolidColorBrush(Color.FromRgb((byte)(value >> 16), (byte)(value >> 8), (byte)value));
            brush.Freeze();
            return inks[value] = brush;
        }
        internal void Shape(string curve, uint? fill, uint? stroke = null, double thickness = 2)
        {
            var geometry = Geometry.Parse(curve);
            var line = stroke == null ? null : new Pen(Ink(stroke.Value), thickness)
                { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
            dc.DrawGeometry(fill == null ? null : Ink(fill.Value), line, geometry);
        }
        internal void Line(string curve, uint color, double width = 2) => Shape(curve, null, color, width);
        internal void Oval(double x, double y, double rx, double ry, uint color) =>
            dc.DrawEllipse(Ink(color), null, new(x, y), rx, ry);
    }

    private static void DrawCat(Sketch p, bool white, string layer)
    {
        uint outline = white ? 0x5a5354u : 0x4c3939u;
        uint fur = white ? 0xf0e8dau : 0xd79563u;
        uint shade = white ? 0xd0c3b5u : 0xa96749u;
        uint cream = white ? 0xfff9edu : 0xf6dbafu;
        const uint ear = 0xd99991;
        if (layer == "tail")
        {
            if (white)
            {
                p.Shape("M22 4 C9 4 4 16 5 27 C3 42 15 55 26 59 L20 57 Q26 69 36 72 L31 72 Q51 91 69 91 Q90 98 96 83 Q98 76 90 72 L91 69 Q72 72 64 64 C46 53 48 36 44 24 Q39 6 22 4 Z", fur, outline, 2.8);
                p.Shape("M11 28 Q14 48 35 57 Q42 63 47 68 L42 66 Q53 82 76 86 L90 82 Q83 91 70 89 Q48 87 32 69 Q14 63 11 44Z", shade);
                p.Line("M22 25 Q24 40 33 45 M56 69 Q65 78 76 78", cream, 3);
            }
            else
            {
                p.Shape("M82 15 Q97 15 96 32 C97 52 80 81 57 91 Q31 101 14 85 Q3 75 10 64 Q15 56 24 60 L35 67 Q45 72 56 62 Q69 49 67 32 Q66 21 74 17Z", fur, outline, 3.4);
                p.Shape("M85 34 Q73 36 67 32 L66 42 Q72 47 88 45Z M80 56 Q69 57 60 52 L54 61 Q62 68 72 68Z M55 78 Q46 76 39 70 L30 70 Q31 81 39 89 Q48 88 55 85Z", shade);
                p.Shape("M12 66 Q18 57 24 63 L35 70 Q41 74 45 72 Q40 82 30 84 Q14 83 11 76Z", cream);
            }
            return;
        }
        if (layer == "front")
        {
            p.Shape("M5 0 Q29 8 47 1 Q64 -1 82 6 Q98 12 95 29 Q92 44 75 42 L57 36 Q53 33 47 39 L32 47 Q23 49 15 37 Q6 25 5 0Z", fur, outline, 2.2);
            if (white)
            {
                p.Shape("M6 6 C11 2 24 7 24 19 Q23 33 17 59 Q15 85 10 92 Q5 96 3 83 L3 43Z M81 11 Q92 6 96 23 Q95 45 88 64 Q81 77 77 62 L75 44Z", cream, outline, 2.7);
            }
            else
            {
                p.Shape("M5 10 Q13 5 17 17 Q21 32 15 46 Q8 56 4 48 Q1 38 4 22Z M59 14 Q72 9 76 28 Q79 53 71 79 Q63 98 55 88 Q50 80 53 63 L55 34Z", cream, outline, 2.8);
                p.Shape("M56 29 Q69 34 77 27 L77 36 Q65 43 55 37Z M54 46 Q65 50 75 44 L73 55 Q64 62 54 56Z", shade);
                p.Line("M59 84 L61 74 M65 83 L66 76", shade, 1.5);
            }
            return;
        }
        p.Shape("M24 90 C16 77 22 56 33 47 C40 25 57 14 74 18 C90 20 99 45 99 66 L99 95 Q86 101 68 96 Q47 101 24 90Z", fur, outline, 2.5);
        if (white)
        {
            p.Shape("M60 25 Q76 21 85 31 Q94 43 92 55 L95 57 Q89 61 86 59 L91 64 Q80 65 76 55Z", cream);
            p.Line("M66 35 Q76 31 81 36 M72 75 Q84 79 91 74", shade, 1.4);
        }
        else
        {
            p.Shape("M58 22 Q66 22 69 26 L64 44 Q63 49 61 43Z M72 22 L78 26 Q78 43 72 52 Q72 38 72 22Z M83 31 L88 36 Q89 51 82 61 Q82 44 83 31Z", shade);
            p.Shape("M51 77 Q69 82 81 77 Q91 71 95 68 L95 91 Q81 98 66 94Z", shade);
        }
        p.Shape("M6 54 L8 13 Q9 8 13 11 L28 28 Q34 25 44 28 L57 13 Q61 10 61 15 L61 55 Q65 63 60 78 L63 80 L56 84 Q48 100 32 98 Q13 98 7 87 L2 84 L7 79 Q1 68 6 54Z", fur, outline, 2.7);
        p.Shape("M11 21 L13 44 L22 32Z M48 32 L58 20 L57 44Z", ear);
        p.Shape("M7 70 Q16 74 23 69 Q31 63 37 70 Q46 72 57 65 Q59 84 47 93 Q33 102 19 93 Q10 87 7 70Z", cream);
        if (!white)
            p.Shape("M24 30 L29 30 L30 46Z M32 29 L37 29 L34 47Z M40 30 L44 31 L38 46Z M7 57 L17 60 L6 63Z M60 55 L51 61 L61 62Z", shade);
        p.Line("M13 59 Q19 66 25 59 M39 59 Q46 66 52 57", outline, 2.5);
        p.Shape("M28 69 Q32 65 36 69 L32 75Z", 0xb47576);
        p.Line("M32 75 Q29 80 25 76 M32 75 Q35 80 39 75 M16 74 L5 70 M16 78 L4 80 M48 73 L60 67 M48 77 L61 77", outline, 1.4);
    }

    private static void DrawDino(Sketch p, string layer)
    {
        const uint line = 0x324a45, green = 0x82b49b, dark = 0x527f72, mint = 0xcfe6b5, light = 0xa2cbb0;
        if (layer == "snort")
        {
            p.Shape("M7 82 Q1 75 8 63 Q13 56 24 61 Q23 47 33 42 Q46 37 53 49 Q53 31 66 31 Q80 23 85 42 Q94 43 96 55 Q97 70 86 74 Q77 83 61 74 L44 86 Q32 93 25 84Z",
                0xe1f2f2, 0x98babe, 2);
            p.Line("M19 66 Q26 68 35 57 M59 57 Q68 48 78 50", 0xffffff, 3);
            return;
        }
        if (layer == "front")
        {
            p.Shape("M2 3 Q8 -1 21 0 Q39 4 55 2 Q79 0 96 1 L98 9 Q93 15 83 15 L76 13 Q53 22 37 18 Q13 17 4 12Z", light, line, 1.9);
            p.Oval(21, 5, 3, 1.5, line); p.Oval(78, 5, 3, 1.5, line);
            p.Shape("M97 25 Q84 24 80 34 Q82 46 98 48Z M2 26 Q10 25 12 33 Q12 41 1 44Z", green, line);
            p.Line("M86 38 L90 41 M91 35 L96 39", dark, 1.3);
            p.Shape("M1 55 Q7 65 4 87 L1 96Z M98 55 L98 94 Q94 90 94 77Z", mint);
            return;
        }
        p.Shape("M39 19 Q38 9 44 7 Q49 2 53 6 L59 14 Q62 6 67 8 L74 17 Q78 12 82 18 L85 33 L77 47 L50 43Z", dark, line, 1.8);
        p.Shape("M22 46 Q19 39 20 31 Q19 16 33 12 Q45 7 60 10 Q76 12 83 25 Q91 40 81 48 Q85 58 84 70 Q87 76 98 72 Q94 83 78 86 L77 95 Q74 100 66 95 Q48 101 33 96 Q26 101 21 93 L16 77 Q7 75 5 67 Q4 54 16 49Z", green, line, 2.3);
        p.Shape("M28 26 Q36 16 48 16 Q64 15 72 26 Q59 20 52 24 Q40 20 28 26Z", light);
        p.Shape("M22 44 Q32 39 38 44 Q52 47 63 41 Q69 39 77 43 Q76 50 64 55 Q45 63 26 52Z", mint, line, 1.6);
        p.Shape("M27 65 Q21 74 25 83 Q35 99 55 94 Q68 91 72 72 Q62 63 52 64Z", mint);
        p.Oval(34, 34, 2.4, 3.2, line); p.Oval(66, 33, 2.4, 3.2, line);
        p.Oval(34.5, 33, .6, 1, 0xffffff); p.Oval(66.5, 32, .6, 1, 0xffffff);
        p.Oval(28, 41, 4, 1.7, 0xd5a894); p.Oval(72, 40, 4, 1.7, 0xd5a894);
        p.Line("M83 76 Q91 80 97 74 M24 90 L23 94 M29 91 L28 95", dark, 1.6);
    }

    private static void DrawCroc(Sketch p, bool lying, string layer)
    {
        const uint line = 0x344d43, green = 0x8aa881, moss = 0x5d8267, gold = 0xddd39a;
        bool tongue = layer.StartsWith("tongue", StringComparison.Ordinal);
        bool yawn = layer.StartsWith("yawn", StringComparison.Ordinal);
        if (layer.EndsWith("front", StringComparison.Ordinal))
        {
            if (lying)
            {
                p.Shape("M3 1 Q25 12 51 6 Q73 0 96 8 L99 28 Q98 48 78 47 L60 40 Q51 40 45 54 Q40 76 30 80 Q18 83 15 65 L14 46 Q5 37 3 21Z", green, line, 2);
                p.Line("M20 66 L22 55 M26 72 L28 60 M75 40 Q84 30 92 34", moss, 2.6);
            }
            else
            {
                p.Shape("M2 0 Q16 4 27 1 Q33 13 27 24 Q18 28 13 19 L7 24 Q3 19 2 9Z M53 1 Q68 0 75 5 Q84 11 86 19 Q82 28 74 26 L66 22 Q59 29 54 22 Q48 15 53 1Z M96 11 Q100 45 97 96 L93 91 L93 42Z", green, line, 2.1);
                p.Line("M14 17 L12 10 M21 20 L19 13 M63 19 L61 13 M72 19 L69 12", moss, 2);
            }
            return;
        }
        if (lying)
        {
            p.Shape("M22 72 Q26 32 41 29 L47 12 L53 24 L61 7 L67 28 L74 18 L76 38 Q88 49 96 78 Q97 91 99 94 Q83 94 71 78 Q60 95 42 95Z", green, line, 2.1);
            p.Shape("M3 62 Q4 55 12 53 L21 51 Q24 29 33 26 Q43 25 48 41 Q55 52 53 70 Q48 87 34 88 L13 86 Q1 84 3 62Z", green, line, 2.2);
            p.Shape("M4 72 Q15 78 27 74 Q39 73 48 63 Q47 84 32 85 L14 84 Q6 83 4 79Z", gold);
            p.Line("M7 69 Q18 75 32 68 M27 45 Q32 51 36 43", line, 2);
            p.Oval(12, 60, 1.8, 2.6, line);
            p.Shape("M52 37 L56 50 L59 39 M64 44 L69 57 L71 46", moss);
            return;
        }
        p.Shape("M50 33 L53 16 L58 17 L64 7 L70 12 L77 7 L81 20 L85 18 L87 32Z", moss, line, 2);
        p.Shape("M45 51 Q53 31 69 33 Q81 35 84 51 Q90 72 86 81 Q88 90 98 92 Q91 100 75 94 Q63 92 59 85 L46 81 Q29 76 32 63Z", green, line, 2.1);
        p.Shape("M5 33 Q8 28 22 28 L32 25 Q37 12 48 11 Q61 3 72 17 Q83 26 78 39 Q76 54 62 56 L27 56 Q10 55 5 46Z", green, line, 2.5);
        if (yawn)
        {
            p.Shape("M8 41 Q24 43 39 38 L61 34 Q60 51 46 57 Q24 62 11 53Z", 0x8d5c62, line, 1.7);
            p.Shape("M18 52 Q29 44 43 45 Q48 48 43 54 Q28 59 18 52Z", 0xd49188);
        }
        else
        {
            p.Shape("M7 43 Q22 47 38 43 Q50 40 62 36 Q56 52 43 54 Q21 60 9 51Z", gold, line, 1.5);
            if (tongue) p.Shape("M12 49 Q15 48 14 52 Q11 59 5 58 Q3 56 7 54Z", 0xd9868a, line, 1);
        }
        p.Oval(48, 23, 2, 2.2, line); p.Oval(65, 21, 2, 2.2, line);
        p.Oval(12, 35, 1.5, 1.3, line); p.Oval(23, 33, 1.4, 1.1, line);
        p.Line("M77 85 Q88 94 96 92", moss, 1.8);
    }
}
