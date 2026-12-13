using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace ProPig.Habits;

// One picture behind all 8x4 keys of a page. Empty keys show their part of it; keys with a colour show it
// through a translucent tile unless their caption would become hard to read, in which case the tile stays solid.
internal sealed partial class GeuttunDeckView
{
    internal const double MinimumCaptionContrast = 4.5;
    private const byte TileAlpha = 0xC8;
    private static readonly double[] DimChoices = [0, 0.2, 0.4, 0.6];

    private Border? backdrop;
    private string? backdropImage;
    private BitmapSource? backdropPicture;
    private Color[][]? slotLight;
    private double slotAspect;
    private double backdropDim;
    private bool choosingBackground;

    // For checks: keys drawn solid because a translucent tile would make their caption hard to read.
    internal int SolidBackgroundTiles { get; private set; }
    internal bool ShowsPageBackground => backdrop is { Visibility: Visibility.Visible };

    // Called before the first key is built, so every key can be laid over the right part of the picture.
    private void PreparePageBackground()
    {
        SolidBackgroundTiles = 0;
        var background = SystemParameters.HighContrast ? null : Page?.Background;
        var picture = background == null ? null : backdropImage == background.Image ? backdropPicture : GeuttunDeckArtwork.BackgroundPreview(background.Image);
        if (background == null || picture == null)
        {
            if (backdrop != null) backdrop.Visibility = Visibility.Collapsed;
            backdropImage = null; backdropPicture = null; slotLight = null;
            return;
        }
        var aspect = Keys.ActualWidth > 0 && Keys.ActualHeight > 0 ? Keys.ActualWidth / Keys.ActualHeight : 2;
        if (backdropImage != background.Image || slotLight == null || Math.Abs(aspect - slotAspect) > 0.05)
        {
            slotLight = GeuttunDeckArtwork.SlotColors(picture, Keys.Columns, Keys.Rows, aspect);
            slotAspect = aspect;
        }
        backdropImage = background.Image;
        backdropPicture = picture;
        backdropDim = background.Dim;
        if (backdrop == null)
        {
            backdrop = new Border { CornerRadius = new CornerRadius(8), IsHitTestVisible = false, Focusable = false, ClipToBounds = true,
                Child = new Border { Background = Brushes.Black, CornerRadius = new CornerRadius(8) } };
            Panel.SetZIndex(backdrop, -1);
            DeckBody.Children.Insert(0, backdrop);
        }
        backdrop.Background = new ImageBrush(picture) { Stretch = Stretch.UniformToFill, AlignmentX = AlignmentX.Center, AlignmentY = AlignmentY.Center };
        backdrop.Child.Opacity = background.Dim;
        backdrop.Visibility = Visibility.Visible;
    }

    // The key template draws an opaque socket under each key cap. Over a picture it must let the picture through.
    private static void PaintSocket(Button button, bool overPicture)
    {
        button.ApplyTemplate();
        if (button.Template?.FindName("Socket", button) is not Border socket) return;
        if (overPicture) socket.Background = Brushes.Transparent;
        else if (socket.ReadLocalValue(Border.BackgroundProperty) == Brushes.Transparent)
            socket.SetResourceReference(Border.BackgroundProperty, "GeuttunBrushBackground");
    }

    // Window resizes that keep the key size band still change which part of the picture each key covers.
    private void RefreshBackgroundAspect()
    {
        if (slotLight == null || Page is not { } page || Keys.ActualWidth <= 0 || Keys.ActualHeight <= 0 ||
            Math.Abs(Keys.ActualWidth / Keys.ActualHeight - slotAspect) <= 0.05) return;
        PreparePageBackground();
        for (var slot = 0; slot < buttons.Count; slot++) ApplyBackgroundTile(slot, page.Keys.GetValueOrDefault(slot));
    }

    private void ApplyBackgroundTile(int slot, GeuttunDeckKey? key)
    {
        if (slot >= buttons.Count) return;
        var button = buttons[slot];
        var overPicture = slotLight != null && backdropPicture != null && slot < slotLight.Length;
        PaintSocket(button, overPicture);
        if (!overPicture) return;
        var under = slotLight![slot];
        if (key == null)
        {
            // In edit mode a light veil keeps the "+" of empty keys readable on any picture.
            button.Background = editing ? new SolidColorBrush(Color.FromArgb(0x55, 0, 0, 0)) : Brushes.Transparent;
            return;
        }
        if (!TileColor(key.Color, out var color)) return;
        var solid = !CaptionReadable(color, under, backdropDim);
        if (solid) SolidBackgroundTiles++;
        button.Background = new SolidColorBrush(solid ? color : Color.FromArgb(TileAlpha, color.R, color.G, color.B));
    }

    // The caption colour is chosen for the solid key colour; check it still reads wherever it may sit on the
    // blended tile. WPF blends in sRGB: the dark veil, then the translucent tile, then the key's sheen.
    internal static bool CaptionReadable(Color key, IReadOnlyList<Color> under, double dim)
    {
        var ink = GeuttunDeckEditor.OnColor(new SolidColorBrush(key)) == Brushes.Black ? 0d : 1d;
        var alpha = TileAlpha / 255d;
        foreach (var cell in under)
        {
            byte Blend(byte tile, byte picture) => (byte)Math.Round(alpha * tile + (1 - alpha) * picture * (1 - dim));
            var blended = Color.FromRgb(Blend(key.R, cell.R), Blend(key.G, cell.G), Blend(key.B, cell.B));
            // Sheen: up to #18FFFFFF at the top edge, #22000000 at the bottom edge.
            var light = GeuttunDeckArtwork.Luminance(Over(blended, 255, 0x18));
            var dark = GeuttunDeckArtwork.Luminance(Over(blended, 0, 0x22));
            if (Math.Min(GeuttunDeckArtwork.Contrast(ink, light), GeuttunDeckArtwork.Contrast(ink, dark)) < MinimumCaptionContrast)
                return false;
        }
        return true;

        static Color Over(Color color, byte paint, byte alpha)
        {
            byte Mix(byte value) => (byte)Math.Round(value + (paint - value) * alpha / 255d);
            return Color.FromRgb(Mix(color.R), Mix(color.G), Mix(color.B));
        }
    }

    private static bool TileColor(string text, out Color color)
    {
        color = default;
        if (text is not { Length: 7 } || text[0] != '#' || !uint.TryParse(text.AsSpan(1), System.Globalization.NumberStyles.HexNumber, null, out var rgb))
            return false;
        color = Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
        return true;
    }

    // Page menu entries. The picture is re-encoded on a worker thread; the write is one undoable change.
    private void AddPageBackgroundItems(ContextMenu menu, Window owner, GeuttunDeckPage page)
    {
        menu.Items.Add(new Separator());
        AddMenuItem(menu, page.Background == null ? "페이지 배경 그림…" : "배경 그림 바꾸기…", () => _ = ChoosePageBackground(owner, page), icon: "\uE91B");
        if (page.Background is not { } background) return;
        var dim = new MenuItem { Header = "배경 어둡게", Icon = WidgetFlyout.Icon("\uE708") };
        foreach (var choice in DimChoices)
        {
            var item = new MenuItem { Header = choice == 0 ? "원본 밝기" : $"{choice * 100:0}% 어둡게", IsCheckable = true,
                IsChecked = Math.Abs(background.Dim - choice) < 0.01 };
            item.Click += (_, _) =>
            {
                if (Math.Abs(background.Dim - choice) >= 0.01)
                    ApplyDeckChange(() => store.SetPageBackground(page.Id, background, background with { Dim = choice }),
                        choice == 0 ? "✓ 배경을 원본 밝기로 표시합니다." : $"✓ 배경을 {choice * 100:0}% 어둡게 표시합니다.");
            };
            dim.Items.Add(item);
        }
        menu.Items.Add(dim);
        AddMenuItem(menu, "배경 지우기", () => ApplyDeckChange(() => store.SetPageBackground(page.Id, background, null), "✓ 페이지 배경을 지웠습니다."));
    }

    private async Task ChoosePageBackground(Window owner, GeuttunDeckPage page)
    {
        if (choosingBackground || !current()) return;
        var dialog = new OpenFileDialog
        {
            Title = $"‘{page.Name}’ 페이지 배경 그림", Filter = "그림 (*.png;*.jpg;*.jpeg;*.bmp)|*.png;*.jpg;*.jpeg;*.bmp",
            CheckFileExists = true, Multiselect = false
        };
        if (dialog.ShowDialog(owner) != true || !current()) return;
        choosingBackground = true;
        Say("… 배경 그림을 준비하는 중");
        try
        {
            var path = dialog.FileName;
            var image = await Task.Run(() => GeuttunDeckArtwork.ImportBackground(path));
            if (!IsLoaded || !current()) return;
            var value = new GeuttunDeckBackground(image, page.Background?.Dim ?? 0.2);
            var solid = SolidTilesFor(page, value, Keys.Columns, Keys.Rows, Keys.ActualHeight > 0 ? Keys.ActualWidth / Keys.ActualHeight : 2);
            ApplyDeckChange(() => store.SetPageBackground(page.Id, page.Background, value),
                solid == 0 ? "✓ 페이지 배경을 설정했습니다." : $"✓ 페이지 배경을 설정했습니다. 글씨가 잘 보이도록 키 {solid}개는 배경을 가립니다.");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            if (current()) Say("! " + error.Message, warning: true);
        }
        finally { choosingBackground = false; }
    }

    internal static int SolidTilesFor(GeuttunDeckPage page, GeuttunDeckBackground background, int columns = 8, int rows = 4, double aspect = 2)
    {
        if (GeuttunDeckArtwork.BackgroundPreview(background.Image) is not { } picture) return 0;
        var under = GeuttunDeckArtwork.SlotColors(picture, columns, rows, aspect);
        return page.Keys.Count(pair => pair.Key < under.Length && TileColor(pair.Value.Color, out var color) &&
            !CaptionReadable(color, under[pair.Key], background.Dim));
    }
}
