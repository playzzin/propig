using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace ProPig.Habits;

internal sealed partial class GeuttunDeckView
{
    private DeckAppearance appearance = new();
    private ProPigWindow? host;
    private string? packedPage;
    private int packedFree = -1;
    private int addSlot = -1;
    private bool Gathered => appearance.Gather && !appearance.Classic && !editing && Page is { Background: null };
    internal void FullscreenChanged()
    {
        if (IsLoaded && state != null) FitXL();
    }

    // Only the visual flow changes. The same button and slot number keep their click, drop,
    // hold and device bindings. Editing and pages with a background always use the real grid.
    private void ArrangeRunKeys()
    {
        var compact = Gathered;
        packedFree = -1;
        // Prefer the free slot just after the last populated key instead of a hole above it.
        var page = Page;
        if (compact && page != null)
        {
            var trailing = page.Keys.Keys.Where(i => i < buttons.Count).DefaultIfEmpty(-1).Max() + 1;
            packedFree = trailing < buttons.Count && !IsBackSlot(trailing) && !page.IsReserved(trailing) ? trailing : FirstFreeSlot();
        }
        addSlot = !editing && !appearance.Classic && page is { Background: null }
            ? compact ? packedFree : FirstFreeSlot() : -1;
        for (var i = 0; i < buttons.Count; i++)
        {
            var visible = !compact || i == packedFree || IsBackSlot(i) || page?.Keys.ContainsKey(i) == true;
            buttons[i].Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        }
        FitRunKeys();
        KeyViewport.VerticalScrollBarVisibility = compact ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
        if (compact) KeyViewport.PanningMode = PanningMode.VerticalOnly;
        else KeyViewport.PanningMode = KeyViewport.HorizontalScrollBarVisibility == ScrollBarVisibility.Auto
            ? PanningMode.HorizontalOnly : PanningMode.None;
        var next = compact ? page?.Id : null;
        if (next != packedPage) KeyViewport.ScrollToTop();
        packedPage = next;
    }

    private void FitRunKeys()
    {
        if (!Gathered)
        {
            Keys.Columns = boundGrid.Columns;
            Keys.Rows = boundGrid.Rows;
            Keys.Height = Keys.Width = double.NaN;
            Keys.HorizontalAlignment = HorizontalAlignment.Stretch;
            Keys.VerticalAlignment = VerticalAlignment.Stretch;
            return;
        }
        var count = Math.Max(1, buttons.Count(b => b.Visibility == Visibility.Visible));
        var zoom=Layout.LayoutTransform.Value.M11;
        var width = Math.Max(1, ActualWidth/zoom - 38);
        var columns = Math.Clamp((int)(width / (76 * scale)), 2, 10);
        // Balance the last row without adding rows. Ten entries become five plus five instead of eight plus two.
        var rows = (count + columns - 1) / columns;
        columns = (count + rows - 1) / rows;
        Keys.Columns = columns;
        Keys.Rows = rows;
        var pitch = Math.Clamp((ActualHeight/zoom - 132) / rows, 82 * scale, 102 * scale);
        Keys.Height = rows * Math.Floor(pitch);
        Keys.Width = Math.Min(width, Math.Round(columns * 118 * scale));
        Keys.HorizontalAlignment = HorizontalAlignment.Center;
        Keys.VerticalAlignment = VerticalAlignment.Center;
    }

    private void AttachHost()
    {
        if (Window.GetWindow(this) is not ProPigWindow window || host != null) return;
        host = window;
        window.CurrentDeck = this;
    }

    private void DetachHost()
    {
        if (host?.CurrentDeck == this) host.CurrentDeck = null;
        host = null;
    }

    internal void QuickEdit() => SetEditing(!editing);

    internal void AddFromFlyout()
    {
        if (Page == null || !current() || InWidgetSettings) return;
        var slot = packedFree >= 0 ? packedFree : FirstFreeSlot();
        if (slot < 0) { Say("빈 키가 없어요. 페이지를 추가하거나 키를 비워 주세요.", warning: true); return; }
        EditSlot(slot, focusSearch: true);
    }
}
