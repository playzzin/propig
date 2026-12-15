using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace ProPig.Habits;

internal sealed partial class GeuttunDeckView
{
    private DeckAppearance appearance = new();
    private Func<(int X, int Y), Size?, bool>? edgeOpen;
    private Action? edgePark;
    private ProPigWindow? host;
    private WidgetMonitor? edgeScreen;
    private readonly Dictionary<bool, DeckEdgeRail> rails = new();
    private bool visitingEdge;
    private string? packedPage;
    private int packedFree = -1;
    private int addSlot = -1;
    private bool Gathered => appearance.Gather && !appearance.Classic && !editing && Page is { Background: null };
    private bool Packed => CompactVisit || Gathered;
    private bool CompactVisit => visitingEdge && host?.IsDeckFullscreen != true && !editing && !appearance.Classic && Page is { Background: null };

    private Size? EdgeSize(string pageId)
    {
        if (appearance.Classic || state?.Pages.FirstOrDefault(p => p.Id == pageId) is not { Background: null } page) return null;
        var count = page.Keys.Keys.Count(slot => slot < buttons.Count);
        var rows = Math.Clamp((Math.Min(buttons.Count, count + 1) + 3) / 4, 1, 6);
        return new Size(376, 147 + 83 * rows);
    }

    internal void SetEdgeVisit(bool value)
    {
        if (visitingEdge == value) return;
        visitingEdge = value;
        RefreshVisitLayout();
    }

    internal void FullscreenChanged()
    {
        RefreshEdges();
        // Keep the visit alive while showing the original key grid, then pack the same slots on return.
        if (visitingEdge) RefreshVisitLayout();
        else if (IsLoaded && state != null) FitXL();
    }

    private void RefreshVisitLayout()
    {
        if (!IsLoaded || state == null) return;
        var oldFree = addSlot;
        ArrangeRunKeys();
        FitXL();
        if (addSlot == oldFree) return;
        foreach (var slot in new[] { oldFree, addSlot })
            if (slot >= 0 && slot < buttons.Count && Page?.Keys.ContainsKey(slot) == false && !IsBackSlot(slot))
            {
                buttons[slot].Content = XLFace(slot, null, null);
                AutomationProperties.SetName(buttons[slot], SlotName(slot) + EmptyCaption(slot));
            }
    }

    // Only the visual flow changes. The same button and slot number keep their click, drop,
    // hold and device bindings. Editing and pages with a background always use the real grid.
    private void ArrangeRunKeys()
    {
        var compact = Packed;
        packedFree = -1;
        // Prefer the free slot just after the last populated key instead of a hole above it.
        var page = Page;
        if (compact && page != null)
        {
            var trailing = page.Keys.Keys.Where(i => i < buttons.Count).DefaultIfEmpty(-1).Max() + 1;
            packedFree = trailing < buttons.Count && !IsBackSlot(trailing) ? trailing : FirstFreeSlot();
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
        if (!Packed)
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
        var columns = CompactVisit ? 4 : Math.Clamp((int)(width / (76 * scale)), 2, 10);
        // Balance the last row without adding rows. Ten entries become five plus five instead of eight plus two.
        var rows = (count + columns - 1) / columns;
        if (!CompactVisit) columns = (count + rows - 1) / rows;
        Keys.Columns = columns;
        Keys.Rows = rows;
        var pitch = Math.Clamp((ActualHeight/zoom - 132) / rows, 82 * scale, 102 * scale);
        Keys.Height = rows * (CompactVisit ? 83 : Math.Floor(pitch));
        Keys.Width = CompactVisit ? double.NaN : Math.Min(width, Math.Round(columns * 118 * scale));
        Keys.HorizontalAlignment = CompactVisit ? HorizontalAlignment.Stretch : HorizontalAlignment.Center;
        Keys.VerticalAlignment = CompactVisit ? VerticalAlignment.Top : VerticalAlignment.Center;
    }

    internal void ConnectEdge(Func<(int X, int Y), Size?, bool> open, Action park)
    {
        edgeOpen = open;
        edgePark = park;
        RefreshEdges();
    }

    private void AttachEdges()
    {
        if (Window.GetWindow(this) is not ProPigWindow window || host != null) return;
        host = window;
        window.CurrentDeck = this;
        window.Closed += HostClosed;
        window.IsVisibleChanged += HostVisibility;
        window.LocationChanged += MonitorChanged;
        window.StateChanged += MonitorChanged;
        RefreshEdges();
    }

    private void HostClosed(object? sender, EventArgs e) => DetachEdges();
    private void HostVisibility(object sender, DependencyPropertyChangedEventArgs args) => RefreshEdges();

    private void DetachEdges()
    {
        if (host is not { } window) return;
        window.Closed -= HostClosed;
        window.IsVisibleChanged -= HostVisibility;
        window.LocationChanged -= MonitorChanged;
        window.StateChanged -= MonitorChanged;
        if (window.CurrentDeck == this) window.CurrentDeck = null;
        host = null;
        CloseEdges();
    }

    private void CloseEdges()
    {
        edgeScreen = null;
        foreach (var rail in rails.Values) rail.Close();
        rails.Clear();
    }

    private void MonitorChanged(object? sender, EventArgs args)
    {
        if (edgeScreen != null && host is { WindowState: not WindowState.Minimized } &&
            ProPigWindow.GetMonitor(host) != edgeScreen.Handle) RefreshEdges();
    }

    private void RefreshEdges(bool force = false)
    {
        if (host is not { IsVisible: true, IsDeckFullscreen: false } window || !appearance.Enabled || edgeOpen == null || state == null || !IsLoaded)
        {
            CloseEdges();
            return;
        }
        var monitor = ProPigWindow.GetMonitor(window);
        if (edgeScreen == null || force || monitor != edgeScreen.Handle && window.WindowState != WindowState.Minimized)
        {
            var screens = ProPigWindow.WidgetMonitors();
            var found = screens.FirstOrDefault(s => s.Handle == monitor) ?? screens.FirstOrDefault(s => s.Primary);
            if (found == null) { CloseEdges(); return; }
            edgeScreen = found;
        }

        var profile = store.ActiveProfile(state);
        var active = GeuttunDeckStore.GroupOwner(state, state.ActivePageId)?.Page.Id ?? state.ActivePageId;
        var pages = GeuttunDeckStore.VisiblePages(state).Select((p, i) =>
            new DeckTab(profile, p.Id, showPageName ? p.Name : $"페이지 {i+1}", p.Id == active,
                p.Keys.Keys.Count(index => index < buttons.Count))).ToArray();
        if (pages.Length == 0) { CloseEdges(); return; }
        SetSide(false);
        SetSide(true);

        void SetSide(bool right)
        {
            if (!appearance.Includes(right))
            {
                if (rails.Remove(right, out var old)) old.Close();
                return;
            }
            if (!rails.TryGetValue(right, out var rail)) rails[right] = rail = new(right, Visit);
            rail.Present(edgeScreen, appearance, pages);
        }
    }

    private void Visit(DeckTab tab, (int X, int Y) point)
    {
        bool Valid() => host is { IsVisible: true, IsEditingLayout: false } && IsLoaded && state != null &&
            store.ActiveProfile(state) == tab.ProfileId && GeuttunDeckStore.VisiblePages(state).Any(p => p.Id == tab.Id) &&
            !FinderPopup.IsOpen && !editorDialogOpen && !RegistrationInProgress && !IsSequenceRunning && !launching && !InWidgetSettings;
        if (!Valid() || edgeOpen?.Invoke(point, EdgeSize(tab.Id)) != true || !current() || !Valid()) return;
        if (Page?.Id != tab.Id) SelectPageFromView(tab.Id);
    }

    internal void Park()
    {
        if (editing || !current() || !appearance.Enabled || rails.Count == 0 || IsSequenceRunning || launching ||
            editorDialogOpen || RegistrationInProgress || host?.IsEditingLayout != false) return;
        edgePark?.Invoke();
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
