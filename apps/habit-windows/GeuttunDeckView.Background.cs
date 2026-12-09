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
    private double[]? slotLight;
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
            slotLight = GeuttunDeckArtwork.SlotLuminance(picture, 8, 4, aspect);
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

    private void ApplyBackgroundTile(int slot, GeuttunDeckKey? key)
    {
        if (slotLight == null || backdropPicture == null || slot >= slotLight.Length) return;
        var button = buttons[slot];
        var under = slotLight[slot] * (1 - backdropDim);
        if (key == null)
        {
            // In edit mode a light veil keeps the "+" of empty keys readable on any picture.
            button.Background = editing ? new SolidColorBrush(Color.FromArgb(0x55, 0, 0, 0)) : Brushes.Transparent;
            return;
        }
        if (!TileColor(key.Color, out var color)) return;
        var solid = !CaptionReadable(color, under);
        if (solid) SolidBackgroundTiles++;
        button.Background = new SolidColorBrush(solid ? color : Color.FromArgb(TileAlpha, color.R, color.G, color.B));
    }

    // The caption colour is chosen for the solid key colour; check it still reads on the blended tile.
    internal static bool CaptionReadable(Color key, double luminanceUnder)
    {
        var ink = GeuttunDeckEditor.OnColor(new SolidColorBrush(key)) == Brushes.Black ? 0 : 1;
        var alpha = TileAlpha / 255d;
        var tile = alpha * GeuttunDeckArtwork.Luminance(key) + (1 - alpha) * Math.Clamp(luminanceUnder, 0, 1);
        return GeuttunDeckArtwork.Contrast(ink, tile) >= MinimumCaptionContrast;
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
        AddMenuItem(menu, page.Background == null ? "페이지 배경 그림…" : "배경 그림 바꾸기…", () => _ = ChoosePageBackground(owner, page));
        if (page.Background is not { } background) return;
        var dim = new MenuItem { Header = "배경 어둡게" };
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
            var solid = SolidTilesFor(page, value);
            ApplyDeckChange(() => store.SetPageBackground(page.Id, page.Background, value),
                solid == 0 ? "✓ 페이지 배경을 설정했습니다." : $"✓ 페이지 배경을 설정했습니다. 글씨가 잘 보이도록 키 {solid}개는 배경을 가립니다.");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            if (current()) Say("! " + error.Message, warning: true);
        }
        finally { choosingBackground = false; }
    }

    internal static int SolidTilesFor(GeuttunDeckPage page, GeuttunDeckBackground background)
    {
        if (GeuttunDeckArtwork.BackgroundPreview(background.Image) is not { } picture) return 0;
        var light = GeuttunDeckArtwork.SlotLuminance(picture, 8, 4, 2);
        return page.Keys.Count(pair => pair.Key < light.Length && TileColor(pair.Value.Color, out var color) &&
            !CaptionReadable(color, light[pair.Key] * (1 - background.Dim)));
    }
}
