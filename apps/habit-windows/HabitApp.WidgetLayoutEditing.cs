using System.Windows;

namespace ProPig.Habits;

internal sealed partial class HabitApp
{
    private readonly record struct WidgetGeometry(Rect Bounds, WidgetMonitorAnchor? Monitor)
    {
        internal static WidgetGeometry? Read(ProPigWindow window)
        {
            if (window.SurfaceName == WidgetEntry.ForSurface(DesktopSurface.GeuttunXL).Label && DeckView(window)?.InspectorHome is { } home)
                return new(home.Bounds, home.Monitor);
            var bounds = window.WidgetBounds;
            return bounds.IsEmpty || !double.IsFinite(bounds.Left) || !double.IsFinite(bounds.Top) ||
                !double.IsFinite(bounds.Width) || !double.IsFinite(bounds.Height) ||
                bounds.Width <= 0 || bounds.Height <= 0 ? null : new(bounds, window.CaptureMonitorAnchor(bounds));
        }
    }

    private sealed class TrackedPlacement(string id)
    {
        internal string Id { get; } = id;
        internal WidgetGeometry? Observed;
        internal WidgetGeometry? BeforeEdit;
        internal Rect OriginalWork;
        internal bool WasMaximized;
    }

    private readonly Dictionary<ProPigWindow, TrackedPlacement> trackedPlacements = [];
    private bool editingLayout;

    private void QueueBounds(TrackedPlacement placement, WidgetGeometry geometry)
    {
        changedBounds[placement.Id] = (geometry.Bounds, geometry.Monitor);
        changedSizes.Remove(placement.Id);
    }

    private bool RememberBounds(ProPigWindow window)
    {
        if (activeDeckPlacement?.Holds(window) == true || applyingSavedLayout || HoldsSummonPlacement(window) || !trackedPlacements.TryGetValue(window, out var placement) ||
            WidgetGeometry.Read(window) is not { } geometry || placement.Observed == geometry) return false;
        placement.Observed = geometry;
        if (editingLayout) return false;
        QueueBounds(placement, geometry);
        return true;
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
                    save = window.RestoreWidgetGeometry(original.Bounds, original.Monitor, placement.OriginalWork, placement.WasMaximized);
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
