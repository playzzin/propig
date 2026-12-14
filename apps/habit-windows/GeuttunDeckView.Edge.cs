using System.Windows;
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
    private bool CompactVisit => visitingEdge && !editing && !appearance.Classic && Page is { Background: null };

    private Size? EdgeSize(string pageId)
    {
        if (appearance.Classic || state?.Pages.FirstOrDefault(p => p.Id == pageId) is not { Background: null } page) return null;
        var rows = Math.Clamp((Math.Min(buttons.Count, page.Keys.Count + 1) + 3) / 4, 1, 6);
        return new Size(376, 147 + 83 * rows);
    }

    internal void SetEdgeVisit(bool value)
    {
        if (visitingEdge == value) return;
        visitingEdge = value;
        if (!IsLoaded || state == null) return;
        var oldFree = packedFree;
        ArrangeRunKeys();
        FitXL();
        var slot = packedFree >= 0 ? packedFree : oldFree;
        if (slot >= 0 && slot < buttons.Count && Page?.Keys.ContainsKey(slot) == false && !IsBackSlot(slot))
            buttons[slot].Content = XLFace(slot, null, null);
    }

    // Only the visual flow changes. The same button and slot number keep their click, drop,
    // hold and device bindings. Editing and pages with a background always use the real grid.
    private void ArrangeRunKeys()
    {
        var compact = CompactVisit;
        packedFree = -1;
        // Prefer the free slot just after the last populated key instead of a hole above it.
        var page = Page;
        if (compact && page != null)
        {
            var trailing = page.Keys.Keys.DefaultIfEmpty(-1).Max() + 1;
            packedFree = trailing < buttons.Count && !IsBackSlot(trailing) ? trailing : FirstFreeSlot();
        }
        var shown = 0;
        for (var i = 0; i < buttons.Count; i++)
        {
            var visible = !compact || i == packedFree || IsBackSlot(i) || page?.Keys.ContainsKey(i) == true;
            buttons[i].Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            if (visible) shown++;
        }
        Keys.Columns = compact ? 4 : boundGrid.Columns;
        Keys.Rows = compact ? Math.Max(1, (shown + 3) / 4) : boundGrid.Rows;
        Keys.Height = compact ? 83 * Keys.Rows : double.NaN;
        Keys.VerticalAlignment = compact ? VerticalAlignment.Top : VerticalAlignment.Stretch;
        KeyViewport.VerticalScrollBarVisibility = compact ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
        if (compact) KeyViewport.PanningMode = PanningMode.VerticalOnly;
        else KeyViewport.PanningMode = KeyViewport.HorizontalScrollBarVisibility == ScrollBarVisibility.Auto
            ? PanningMode.HorizontalOnly : PanningMode.None;
        var next = compact ? page?.Id : null;
        if (next != packedPage) KeyViewport.ScrollToTop();
        packedPage = next;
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
        if (host is not { IsVisible: true } window || !appearance.Enabled || edgeOpen == null || state == null || !IsLoaded)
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
            new DeckTab(profile, p.Id, showPageName ? p.Name : $"페이지 {i+1}", p.Id == active)).ToArray();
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
            !editorDialogOpen && !RegistrationInProgress && !IsSequenceRunning && !launching && !InWidgetSettings;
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
