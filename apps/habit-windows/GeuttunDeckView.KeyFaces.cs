using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ProPig.Habits;

internal sealed partial class GeuttunDeckView
{
    // A slot may offer a more specific paste gesture than the generic drop hint.
    // Keep the mode-specific one. Never treat a key title as a shortcut.
    private static string CompactPasteHint(string text, int start, string common, string replacement)
    {
        const string paste = "Ctrl+V";
        int first = text.IndexOf(paste, start, StringComparison.Ordinal);
        return first >= 0 && text.IndexOf(paste, first + paste.Length, StringComparison.Ordinal) >= 0
            ? text[..start] + text[start..].Replace(common, replacement, StringComparison.Ordinal) : text;
    }

    // Reuse only the current button tree. Readings update separately, but links
    // and folder mosaics can change without a key edit and are always rebuilt.
    private readonly record struct FaceStamp(GeuttunDeckKey? Key, bool Editing, bool ShowLabel, bool Classic,
        bool Add, bool Hint, bool Moving, bool Wide, bool Zoomed, int Band, double Scale);

    private readonly Dictionary<string, SolidColorBrush> faceColors = new(StringComparer.OrdinalIgnoreCase);
    private bool wideKeys;

    private Thickness KeyInset => new(keySize switch { 0 => 1, 1 => 2, _ => 3.5 });

    private SolidColorBrush KeyColor(string color)
    {
        if (faceColors.TryGetValue(color, out var brush)) return brush;
        if (faceColors.Count >= GeuttunDeckGrid.Maximum) faceColors.Clear();
        brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color)!);
        brush.Freeze();
        return faceColors[color] = brush;
    }

    private bool UseWideKeys()
    {
        double height = Keys.ActualHeight / Math.Max(1, Keys.Rows);
        double width = Keys.ActualWidth / Math.Max(1, Keys.Columns);
        // Hysteresis avoids alternating layouts at a fractional DPI boundary.
        return height >= 44 && height < (wideKeys ? 110 : 106) && width >= (wideKeys ? 108 : 112) &&
            width >= height * (wideKeys ? 1.72 : 1.8);
    }

    private FaceStamp? CurrentFace(int slot, GeuttunDeckKey? key, int hint)
    {
        if (state == null || Page is not { IsGroup: false, Background: null } page || page.IsReserved(slot) || SystemParameters.HighContrast ||
            key is { Action: "group" or "app" or "launcher-group" or GeuttunDeckActions.Profile }) return null;
        return new(key, editing, showLabels, appearance.Classic, slot == addSlot, slot == hint,
            moving?.Slot == slot, wideKeys, Layout.LayoutTransform.Value.M11 > 1, keySize, scale);
    }

    private string FaceTitle(GeuttunDeckKey key)
    {
        // The editor reserves extra space for slot numbers and selection rings.
        // Keep its stock navigation labels on one line. Custom names stay intact.
        bool brief = keySize < 2 || key.Title.EndsWith(" 전체 보기", StringComparison.Ordinal) ||
            editing && key.Action is "next-page" or "previous-page";
        return LinkedCaption(key, brief ? CompactTitle(key) : key.Title);
    }

    private static bool OnlyTitleChanged(FaceStamp? previous, FaceStamp? updated) =>
        previous is { Key: { Action: not "web" } old } before && updated is { Key: { } key } after &&
        before == (after with { Key = old }) && old == (key with { Title = old.Title });

    private bool TryUpdateStill(SlotButton button, FaceStamp? previous, FaceStamp? updated)
    {
        // Retain just the active visual tree. A page switch must never re-use a
        // running animation, a live reading, an editor overlay or an error badge.
        if (button.StillPicture is not { } image || previous is not { Key: { Image: not null } old } before ||
            updated is not { Editing: false, Classic: false, Key: { Image: { } data } key } after ||
            before != (after with { Key = old }) || old.Action != key.Action || old.Look != key.Look ||
            old.ButtonLocked != key.ButtonLocked || GeuttunDeckLiveFace.Supports(key) ||
            key.KeyWarning() != null || GeuttunDeckArtwork.LoadKeyImage(data) is not { Animation: null } picture)
            return false;
        // Some domain labels explicitly suppress wrapping. Recreate if either
        // caption could use a different line-break rule on a wide or zoomed key.
        if (key.Action == "web" && (after.Wide || after.Zoomed)) return false;
        image.Source = picture.Poster;
        if (button.Caption != null) button.Caption.Text = FaceTitle(key);
        return true;
    }

    private static void SyncSelector(ComboBox list, IEnumerable<(string Id, string Name)> choices, string? current, bool profile)
    {
        // Keep focus, the drop-down and automation peers intact during an unrelated edit.
        int index = 0, selected = -1;
        foreach (var (id, name) in choices)
        {
            var choice = index < list.Items.Count ? (ComboBoxItem)list.Items[index] : null;
            if (choice == null) list.Items.Add(choice = new ComboBoxItem());
            if (!Equals(choice.Tag, id)) choice.Tag = id;
            if (!Equals(choice.Content, name))
            {
                choice.Content = name;
                if (profile) { choice.ToolTip = name; choice.MinWidth = 140; }
            }
            if (id == current) selected = index;
            index++;
        }
        while (list.Items.Count > index) list.Items.RemoveAt(list.Items.Count - 1);
        if (list.SelectedIndex != selected) list.SelectedIndex = selected;
    }

    private void PlaceKeyCaption(Grid grid, TextBlock caption, FrameworkElement picture, Border? plate = null)
    {
        if (wideKeys && !editing && !appearance.Classic && backdropPicture == null && !SystemParameters.HighContrast)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(.41, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(.59, GridUnitType.Star) });
            picture.Margin = new Thickness(4, 3, 2, 3);
            if (plate != null) plate.Margin = picture.Margin;
            caption.Margin = new Thickness(3, 1, 5, 1);
            caption.TextAlignment = TextAlignment.Left;
            caption.VerticalAlignment = VerticalAlignment.Center;
            caption.FontSize = (keySize < 2 ? 12 : 13) * scale;
            caption.TextWrapping = TextWrapping.Wrap;
            caption.MaxHeight = 36 * scale;
            Grid.SetColumn(caption, 1);
        }
        else Grid.SetRow(caption, 1);
        grid.Children.Add(caption);
    }
}
