using System.Windows;

namespace ProPig.Habits;

internal sealed partial class HabitApp
{
    private readonly record struct WidgetGeometry(Rect Bounds, WidgetMonitorAnchor? Monitor, double? LauncherZoom = null)
    {
        internal static WidgetGeometry? Read(ProPigWindow window)
        {
            if (window.ShowingLauncherRecovery) return null;
            if (window.SurfaceName == WidgetEntry.ForSurface(DesktopSurface.GeuttunXL).Label && DeckView(window)?.InspectorHome is { } home)
                return new(home.Bounds, home.Monitor);
            var bounds = window.WidgetBounds;
            return bounds.IsEmpty || !double.IsFinite(bounds.Left) || !double.IsFinite(bounds.Top) ||
                !double.IsFinite(bounds.Width) || !double.IsFinite(bounds.Height) ||
                bounds.Width <= 0 || bounds.Height <= 0 ? null : new(bounds, window.CaptureMonitorAnchor(bounds), window.LauncherZoom);
        }
    }

    private sealed class TrackedPlacement(string id, bool followDisplay)
    {
        internal string Id { get; } = id;
        internal bool FollowDisplay { get; } = followDisplay;
        internal bool WaitingForDisplay;
        internal bool ResumeQueued;
        internal WidgetGeometry? Observed;
        internal WidgetGeometry? BeforeEdit;
        internal Rect OriginalWork;
        internal bool WasMaximized;
    }

    private readonly Dictionary<ProPigWindow, TrackedPlacement> trackedPlacements = [];
    private bool editingLayout;
    private bool displaySettling;
    private IReadOnlyList<WidgetMonitor>? knownWidgetDisplays;

    private WidgetGeometry IdentifyDisplay(WidgetGeometry geometry)
    {
        if (geometry.Monitor is not { IsValid: true, StableId: null } anchor) return geometry;
        knownWidgetDisplays ??= ProPigWindow.WidgetMonitors(identifyDisplays: true);
        return anchor.Match(knownWidgetDisplays)?.StableId is { } id
            ? geometry with { Monitor = anchor with { StableId = id } } : geometry;
    }

    private void QueueBounds(TrackedPlacement placement, WidgetGeometry geometry)
    {
        placement.WaitingForDisplay = false;
        if (placement.FollowDisplay) geometry = IdentifyDisplay(geometry);
        changedBounds[placement.Id] = geometry;
        changedSizes.Remove(placement.Id);
    }

    private bool RememberBounds(ProPigWindow window, bool userMove = false)
    {
        if (activeDeckPlacement?.Holds(window) == true || applyingSavedLayout || HoldsSummonPlacement(window) || !trackedPlacements.TryGetValue(window, out var placement) ||
            WidgetGeometry.Read(window) is not { } geometry) return false;
        if (placement.FollowDisplay && !editingLayout)
        {
            if (userMove)
            {
                placement.WaitingForDisplay = false;
                knownWidgetDisplays = null;
            }
            else if (displaySettling || placement.WaitingForDisplay) return false;
            else if (placement.Observed?.Monitor is { IsValid: true } home &&
                (home.Device != geometry.Monitor?.Device || home.StableId != null))
            {
                // Location can precede WM_DISPLAYCHANGE. A KVM may even reuse the
                // original DISPLAY number. Cache same-screen checks while dragging.
                if (home.Device != geometry.Monitor?.Device) knownWidgetDisplays = null;
                knownWidgetDisplays ??= ProPigWindow.WidgetMonitors(identifyDisplays: true);
                if (home.WaitingForHome(geometry.Monitor?.Device, knownWidgetDisplays))
                {
                    placement.WaitingForDisplay = true;
                    return false;
                }
            }
            geometry = IdentifyDisplay(geometry);
        }
        if (placement.Observed == geometry) return false;
        placement.Observed = geometry;
        if (editingLayout) return false;
        QueueBounds(placement, geometry);
        return true;
    }

    private void ResumeWaitingPlacement(ProPigWindow window, TrackedPlacement track)
    {
        if (!track.WaitingForDisplay || track.ResumeQueued || displaySettling || exiting) return;
        track.ResumeQueued = true;
        _ = window.Dispatcher.InvokeAsync(() =>
        {
            track.ResumeQueued = false;
            if (!track.WaitingForDisplay || displaySettling || workspaceSuspended || exiting ||
                !window.IsVisible || window.WindowState == WindowState.Minimized || window.IsDeckFullscreen ||
                !trackedPlacements.ContainsKey(window)) return;
            try { RestoreConnectedWidgets(window); }
            catch (Exception error) when (WorkspaceRestore.Recoverable(error))
            {
                System.Diagnostics.Trace.TraceWarning("Deferred display restore failed ({0}).", error.GetType().Name);
            }
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private bool RestoreConnectedWidgets(ProPigWindow? resumed = null)
    {
        displaySettling = false;
        knownWidgetDisplays = null;
        if (editingLayout || applyingSavedLayout || suspendingWidgets || !SessionRestored) return true;
        bool settled = true;
        foreach (var (window, track) in trackedPlacements.ToArray())
        {
            if (resumed != null && window != resumed) continue;
            if (!track.FollowDisplay || !window.IsLoaded || HoldsSummonPlacement(window) ||
                activeDeckPlacement?.Holds(window) == true || track.Observed is not { Monitor: { IsValid: true } home } saved)
                continue;
            knownWidgetDisplays ??= ProPigWindow.WidgetMonitors(identifyDisplays: true);
            var display = home.Match(knownWidgetDisplays);
            if (display == null || home.StableId is { Length: 32 } && display.StableId == null)
            {
                track.WaitingForDisplay = true;
                settled = false;
                continue;
            }
            if (!track.WaitingForDisplay && display.Device == home.Device && ProPigWindow.GetMonitor(window) == display.Handle)
                continue;
            track.WaitingForDisplay = true;
            if (!window.IsVisible || window.WindowState == WindowState.Minimized || window.IsDeckFullscreen) continue;
            var anchor = home with { Device = display.Device, StableId = display.StableId ?? home.StableId };
            window.RestoreWidgetGeometry(saved.Bounds, anchor, Rect.Empty, window.WidgetWasMaximized, saved.LauncherZoom);
            if (ProPigWindow.GetMonitor(window) != display.Handle) { settled = false; continue; }
            track.WaitingForDisplay = false;
            if (RememberBounds(window, userMove: true)) SchedulePlacementSave(TimeSpan.FromMilliseconds(450));
        }
        return settled;
    }

    private void BeginLayoutEdit()
    {
        RetireXLSummon();
        RestoreGroupVisibility();
        if (editingLayout || trackedPlacements.Count == 0) return;
        foreach (var window in trackedPlacements.Keys) RememberBounds(window);
        FlushPlacement();
        editingLayout = true;
        foreach (var (window, placement) in trackedPlacements) EnrollInEdit(window, placement);
        RefreshLayoutControls();
    }

    private static void EnrollInEdit(ProPigWindow window, TrackedPlacement placement)
    {
        placement.BeforeEdit = WidgetGeometry.Read(window);
        placement.OriginalWork = window.MonitorWorkArea();
        placement.WasMaximized = window.WidgetWasMaximized;
        window.IsEditingLayout = true;
    }

    private void FinishLayoutEdit(bool commit)
    {
        if (!editingLayout) return;
        // Keep autosave suspended through synchronous WPF and DPI callbacks during rollback.
        foreach (var (window, placement) in trackedPlacements.ToArray())
        {
            if (placement.BeforeEdit is { } original && WidgetGeometry.Read(window) is { } current &&
                (current != original || window.WidgetWasMaximized != placement.WasMaximized))
            {
                bool save = commit;
                if (!commit)
                {
                    var minimized = window.WindowState == WindowState.Minimized;
                    save = window.RestoreWidgetGeometry(original.Bounds, original.Monitor, placement.OriginalWork,
                        placement.WasMaximized, original.LauncherZoom);
                    if (minimized) window.WindowState = WindowState.Minimized;
                }
                if (save && WidgetGeometry.Read(window) is { } final && final != original)
                    QueueBounds(placement, final);
            }
            placement.Observed = WidgetGeometry.Read(window);
            placement.BeforeEdit = null;
            window.IsEditingLayout = false;
        }
        editingLayout = false;
        FlushPlacement();
        RefreshLayoutControls();
    }

    private void ApplyWidgetPreset(bool monitoring)
    {
        if (catalog.Compact) return;
        if (editingLayout || !SessionRestored || exiting) return;
        if (groupHiddenWidgets.Count != 0)
        {
            MessageBox.Show(main, ShowHiddenBeforeApplying, "그뚠뎃 · 위젯 조합", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var ids = monitoring ? new[] { "system", "clock" } : new[] { "memo-workspace", "todo-planner", "clock" };
        var entries = ids.Select(id => WidgetEntry.ById(id)!).Where(entry => entry.CanOpen(firebase.Uid)).ToArray();
        foreach (var entry in entries) OpenManagedWidget(entry, restore: false, activate: true);
        var monitor = ProPigWindow.WidgetMonitors().FirstOrDefault(screen => screen.Handle == ProPigWindow.GetMonitor(main));
        if (monitor == null) return;
        var work = monitor.Work;
        var occupied = WidgetWindows().OfType<ProPigWindow>().Where(window => window.IsVisible &&
            (window.IsLayoutLocked || !entries.Any(entry => WidgetWindow(entry) == window)) &&
            ProPigWindow.GetMonitor(window) == monitor.Handle).Select(window => window.WidgetBounds).ToList();
        BeginLayoutEdit();
        try
        {
            foreach (var entry in entries)
            {
                if (WidgetWindow(entry) is not ProPigWindow window || window.IsLayoutLocked) continue;
                var size = WidgetPresentation.FitSize(entry, WidgetPresentation.DefaultSize(entry), work.Size);
                var bounds = WidgetMonitor.Fit(work, new Rect(InitialWidgetPosition(work, size, occupied), size));
                window.RestoreWidgetGeometry(bounds, new(monitor.Device, bounds.Left - work.Left, bounds.Top - work.Top), work, false);
                occupied.Add(bounds);
            }
            FinishLayoutEdit(true);
        }
        finally { if (editingLayout) FinishLayoutEdit(false); }
    }

    private void RefreshLayoutControls()
    {
        ScheduleWidgetTabRefresh();
        if (starterLayout != null && !CanShowStarterLayout) starterLayout.Visibility = Visibility.Collapsed;
        manager.ShowLayoutActions(editingLayout, trackedPlacements.Count != 0);
        manager.Refresh();
        if (settingsTarget != null) RefreshSettings(settingsTarget);
    }
}
