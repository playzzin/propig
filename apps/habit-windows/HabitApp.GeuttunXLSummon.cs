using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace ProPig.Habits;

// A summoned XL is a temporary visit: it appears beside the pointer and then returns to what the
// user had before. The saved placement is never overwritten by the temporary position.
internal sealed partial class HabitApp
{
    private GeuttunXLSummonHotkey? xlSummonHotkey;
    private XLSummon? xlSummon;

    private sealed class XLSummon(ProPigWindow window, bool opened, bool visible, bool minimized, bool collapsed, bool topmost,
        bool maximized, bool groupHidden)
    {
        internal bool WasMaximized { get; } = maximized;
        internal bool WasGroupHidden { get; } = groupHidden;
        internal ProPigWindow Window { get; } = window;
        internal bool Opened { get; } = opened;
        internal bool WasVisible { get; } = visible;
        internal bool WasMinimized { get; } = minimized;
        internal bool WasCollapsed { get; } = collapsed;
        internal bool WasTopmost { get; } = topmost;
        internal bool Moving;
        internal bool Ending;
        internal bool KeepPosition;
    }

    private void StartXLSummonHotkey() => xlSummonHotkey ??= new GeuttunXLSummonHotkey(ToggleXLSummon);

    internal string XLSummonDescription => xlSummonHotkey?.Describe() ?? $"{GeuttunXLSummonHotkey.Shortcut} · 커서 옆에 그뚠XL 부르기";

    private bool IsSummoned(ProPigWindow window) => xlSummon is { Ending: false } summon && summon.Window == window;

    // The temporary spot beside the pointer is never recorded as the XL's saved placement.
    private bool HoldsSummonPlacement(ProPigWindow window) => xlSummon is { KeepPosition: false } summon && summon.Window == window;

    internal void ToggleXLSummon() => ToggleXLSummon(null);

    // Checks pass a physical pointer position because only the input desktop owns the real cursor.
    internal void ToggleXLSummon((int X, int Y)? pointer)
    {
        if (exiting || suspendingWidgets || !SessionRestored || editingLayout || ActiveCleanupPending()) return;
        if (xlSummon is { } active)
        {
            if (active.Window.IsVisible && active.Window.IsActive) { EndXLSummon(restore: true); return; }
            EndXLSummon(restore: true);
        }
        var entry = WidgetEntry.ForSurface(DesktopSurface.GeuttunXL);
        if (WidgetWindow(entry) is ProPigWindow existing && (Editing(existing) || existing.IsLayoutLocked))
        {
            // Never move a window holding an edit draft or a locked position. Bring it forward instead.
            RevealStartWindow(existing);
            return;
        }
        var window = WidgetWindow(entry) as ProPigWindow;
        var opened = window == null;
        if (window == null)
        {
            // restore: true keeps the saved open-widget list unchanged; a plain Close later leaves it alone too.
            OpenDesktopWidget(DesktopSurface.GeuttunXL, entry.Label, activate: true, restore: true);
            if (WidgetWindow(entry) is not ProPigWindow created) return;
            window = created;
        }
        var summon = new XLSummon(window, opened, !opened && window.IsVisible, window.WindowState == WindowState.Minimized,
            window.IsWidgetCollapsed, window.Topmost, window.WidgetWasMaximized, groupHiddenWidgets.Contains(window));
        xlSummon = summon;
        summon.Moving = true;
        try
        {
            if (!window.IsVisible) window.Show();
            if (window.WindowState != WindowState.Normal) window.WindowState = WindowState.Normal;
            window.SetWidgetCollapsed(false);
            MoveBesidePointer(window, pointer);
            window.Topmost = true;
        }
        finally { summon.Moving = false; }
        window.Deactivated += SummonDeactivated;
        window.LocationChanged += SummonMoved;
        window.KeyDown += SummonKeyDown;
        window.Closed += SummonClosed;
        RevealStartWindow(window);
    }

    private static bool Editing(ProPigWindow window) =>
        window.OwnedWindows.OfType<Window>().Any(owned => owned.IsVisible) || DeckView(window)?.IsEditing == true;

    private static GeuttunDeckView? DeckView(DependencyObject root)
    {
        if (root is GeuttunDeckView view) return view;
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
            if (DeckView(child) is { } found) return found;
        return null;
    }

    private static void MoveBesidePointer(ProPigWindow window, (int X, int Y)? requested)
    {
        NativePoint pointer;
        if (requested is { } given) pointer = new NativePoint { X = given.X, Y = given.Y };
        else if (!GetCursorPos(out pointer)) return;
        var monitors = ProPigWindow.WidgetMonitors();
        var handle = MonitorFromPoint(pointer, 2); // MONITOR_DEFAULTTONEAREST
        if (monitors.FirstOrDefault(m => m.Handle == handle) is not { } monitor) return;
        var work = monitor.Work;
        double width = double.IsFinite(window.Width) ? window.Width : window.ActualWidth;
        double height = double.IsFinite(window.Height) ? window.Height : window.ActualHeight;
        var size = new Size(Math.Min(width, work.Width), Math.Min(height, work.Height));
        // Centre the deck on the pointer so the nearest keys are one short move away.
        var bounds = WidgetMonitor.Fit(work, new Rect(new Point(pointer.X / monitor.Scale - size.Width / 2,
            pointer.Y / monitor.Scale - size.Height / 2), size));
        window.MoveToWidgetMonitor(monitor, bounds);
    }

    private void SummonDeactivated(object? sender, EventArgs e)
    {
        if (sender is not ProPigWindow window || !IsSummoned(window)) return;
        // Owned editors and menus take focus from the XL. Keep the visit open while they are in use.
        window.Dispatcher.BeginInvoke(() =>
        {
            // A confirmation box from a key disables the XL until it is answered.
            if (!IsSummoned(window) || window.IsActive || Editing(window) || System.Windows.Interop.ComponentDispatcher.IsThreadModal ||
                !IsWindowEnabled(new System.Windows.Interop.WindowInteropHelper(window).Handle)) return;
            EndXLSummon(restore: true);
        }, System.Windows.Threading.DispatcherPriority.Input);
    }

    private void SummonMoved(object? sender, EventArgs e)
    {
        // A drag by the user turns the visit into the XL's new home.
        if (sender is ProPigWindow window && IsSummoned(window) && !xlSummon!.Moving && Mouse.LeftButton == MouseButtonState.Pressed)
            EndXLSummon(restore: false);
    }

    private void SummonKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Handled || e.Key != Key.Escape || sender is not ProPigWindow window || !IsSummoned(window) || Editing(window)) return;
        e.Handled = true;
        EndXLSummon(restore: true);
    }

    private void SummonClosed(object? sender, EventArgs e)
    {
        if (sender is ProPigWindow window && xlSummon?.Window == window) Detach(xlSummon);
    }

    private void Detach(XLSummon summon)
    {
        summon.Window.Deactivated -= SummonDeactivated;
        summon.Window.LocationChanged -= SummonMoved;
        summon.Window.KeyDown -= SummonKeyDown;
        summon.Window.Closed -= SummonClosed;
        if (xlSummon == summon) xlSummon = null;
    }

    private void EndXLSummon(bool restore)
    {
        if (xlSummon is not { Ending: false } summon) return;
        summon.Ending = true;
        var window = summon.Window;
        try
        {
            window.Topmost = summon.WasTopmost;
            if (!restore)
            {
                // Keep the user's chosen spot. The placement tracker saves it like any other move.
                summon.KeepPosition = true;
                Detach(summon);
                if (RememberBounds(window)) SchedulePlacementSave(TimeSpan.FromMilliseconds(450));
                return;
            }
            if (summon.Opened)
            {
                // Close while the visit still holds the placement, so Closing cannot record the temporary spot.
                window.Close();
                return;
            }
            summon.Moving = true;
            if (trackedPlacements.GetValueOrDefault(window)?.Observed is { } home)
            {
                var monitors = ProPigWindow.WidgetMonitors();
                var saved = WidgetMonitor.Restore(new DesktopWidgetPlacement { Left = home.Bounds.Left, Top = home.Bounds.Top,
                    MonitorAnchor = home.Monitor }, monitors);
                window.RestoreWidgetGeometry(home.Bounds, home.Monitor, saved?.Monitor.Work ?? Rect.Empty, summon.WasMaximized);
            }
            if (summon.WasCollapsed) window.SetWidgetCollapsed(true);
            if (!summon.WasVisible)
            {
                window.Hide();
                // Showing the XL took it out of the group hidden by Ctrl+Alt+Shift+F11. Put it back.
                if (summon.WasGroupHidden && groupHiddenWidgets.Add(window)) RefreshWidgetVisibility();
            }
            else if (summon.WasMinimized) window.WindowState = WindowState.Minimized;
        }
        finally
        {
            summon.Moving = false;
            Detach(summon);
        }
    }

    [StructLayout(LayoutKind.Sequential)] private struct NativePoint { public int X, Y; }
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out NativePoint point);
    [DllImport("user32.dll")] private static extern bool IsWindowEnabled(nint window);
    [DllImport("user32.dll")] private static extern nint MonitorFromPoint(NativePoint point, uint flags);
}
