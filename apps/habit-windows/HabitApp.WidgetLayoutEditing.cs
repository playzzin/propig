using System.Windows;

namespace ProPig.Habits;

internal sealed partial class HabitApp
{
    private readonly record struct WidgetGeometry(Rect Bounds, WidgetMonitorAnchor? Monitor)
    {
        internal static WidgetGeometry? Read(ProPigWindow window)
        {
            var bounds = window.WidgetBounds;
            return bounds.IsEmpty || !double.IsFinite(bounds.Left) || !double.IsFinite(bounds.Top) ||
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
        if (!trackedPlacements.TryGetValue(window, out var placement) ||
            WidgetGeometry.Read(window) is not { } geometry || placement.Observed == geometry) return false;
        placement.Observed = geometry;
        if (editingLayout) return false;
        QueueBounds(placement, geometry);
        return true;
    }

    private void BeginLayoutEdit()
    {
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

    private void RefreshLayoutControls()
    {
        manager.ShowLayoutActions(editingLayout, trackedPlacements.Count != 0);
        if (settingsTarget != null) RefreshSettings(settingsTarget);
    }
}
