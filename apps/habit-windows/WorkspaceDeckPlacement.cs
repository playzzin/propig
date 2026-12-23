using System.Windows.Interop;
using Screen = ProPig.Habits.WindowsLaunchMonitor.Display;

namespace ProPig.Habits;

// One instance belongs to one restore. History may outlive a closed deck, so it cannot own the window.
internal sealed class WorkspaceDeckPlacement(WorkspaceFrame? before, bool wasFolded)
{
    private WeakReference<ProPigWindow>? placed;
    private WorkspaceFrame? after;
    private bool temporary, applying;
    internal bool WaitingForDisplay => temporary && !Released;
    internal bool Released { get; private set; }

    internal static WorkspaceFrame? Capture(ProPigWindow window, Screen[] screens)
    {
        if (window.IsDeckFullscreen) return window.WindowedDeckFrame;
        var handle = new WindowInteropHelper(window).Handle;
        var frame = WindowsLaunchMonitor.Frame(handle, screens);
        if (frame == null || !window.IsWidgetCollapsed) return frame;
        var display = screens.First(d => d.Id == frame.Display);
        double height = window.WidgetBounds.Height * WindowsLaunchMonitor.GetDpiForWindow(handle) / 96d;
        var expanded = frame with { Height = height / display.Work.Height, Show = window.WidgetWasMaximized ? 3 : 1 };
        return expanded.Valid ? expanded : null;
    }

    private bool SameWindow(ProPigWindow window) => placed != null && placed.TryGetTarget(out var target) && target == window;
    internal bool Holds(ProPigWindow window) => (applying || WaitingForDisplay) && SameWindow(window);

    // Only a completed user move/resize or a deliberate unfold takes over a
    // temporary placement. DPI and system-generated layout events do not.
    internal void UserTookOver(ProPigWindow window)
    {
        if (!applying && WaitingForDisplay && SameWindow(window)) Released = true;
    }

    private bool Unchanged(ProPigWindow window, Screen[] screens)
    {
        if (Released || after == null || !SameWindow(window) || window.IsWidgetCollapsed != temporary) return false;
        var current = window.IsDeckFullscreen ? window.WindowedDeckFrame :
            WindowsLaunchMonitor.Frame(new WindowInteropHelper(window).Handle, screens);
        if (current == null) return false;
        var previous = screens.FirstOrDefault(d => d.Id == after.Display);
        return previous == null || current.Display == previous.Id && current.Show == after.Show &&
            WorkspaceFrame.Near(current.Fit(previous), after.Fit(previous));
    }

    internal bool Place(ProPigWindow window, Screen[] screens, WorkspaceFrame home)
    {
        if (applying || !window.IsVisible || window.IsLayoutLocked ||
            WorkspaceRestore.Target(screens, home) is not {} target || placed != null && !Unchanged(window, screens))
            return false;
        placed ??= new(window);
        bool fallback = target.Id != home.Display;
        if (temporary && fallback && after?.Display == target.Id) return true;
        var goal = fallback ? new WorkspaceFrame(target.Id, .08, .60, .84, .40, 1) : home;
        var handle = new WindowInteropHelper(window).Handle;
        applying = true;
        try
        {
            window.ExitDeckFullscreen();
            window.SetWidgetCollapsed(false);
            if (!WindowsLaunchMonitor.ApplyFrame(handle, target, goal)) return false;
            if (fallback)
            {
                window.SetWidgetCollapsed(true);
                if (WindowsLaunchMonitor.Frame(handle, screens) is not {} size || size.Display != target.Id) return false;
                goal = size with { Y = Math.Max(0, 1 - size.Height - .01) };
                if (!WindowsLaunchMonitor.ApplyFrame(handle, target, goal)) return false;
            }
            var observed = WindowsLaunchMonitor.Frame(handle, screens);
            if (observed?.Display != target.Id || observed.Show != goal.Show ||
                !WorkspaceFrame.Near(observed.Fit(target), goal.Fit(target))) return false;
            after = observed;
            temporary = fallback;
            return true;
        }
        finally { applying = false; }
    }

    internal bool Undo(ProPigWindow window, Screen[] screens)
    {
        if (before == null || applying || !window.IsVisible || window.IsLayoutLocked || !Unchanged(window, screens) ||
            screens.FirstOrDefault(d => d.Id == before.Display) is not {} target) return false;
        applying = true;
        try
        {
            window.ExitDeckFullscreen();
            window.SetWidgetCollapsed(false);
            if (!WindowsLaunchMonitor.ApplyFrame(new WindowInteropHelper(window).Handle, target, before)) return false;
            window.SetWidgetCollapsed(wasFolded);
            after = null;
            temporary = false;
            return true;
        }
        finally { applying = false; }
    }
}
