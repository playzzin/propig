using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace ProPig.Habits;

internal sealed class WidgetHoverTracker : IDisposable
{
    private readonly HashSet<ProPigWindow> windows = [];
    private readonly HashSet<ProPigWindow> eligible = [];
    private readonly DispatcherTimer timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(125) };
    private ProPigWindow? hovered;
    internal bool IsSampling => timer.IsEnabled;

    internal WidgetHoverTracker(Func<Point?>? cursor = null)
    {
        cursor ??= ReadCursor;
        timer.Tick += (_, _) =>
        {
            if (cursor() is { } point) UpdateAt(point);
            else ClearHover();
        };
    }

    private static Point? ReadCursor() => GetCursorPos(out var point) ? new Point(point.X, point.Y) : null;

    internal void Track(ProPigWindow window)
    {
        windows.Add(window);
        window.HoverTrackingChanged += Refresh;
        window.Closed += Closed;
        Refresh(window);
    }

    private void Refresh(ProPigWindow window)
    {
        if (window.TracksHover) eligible.Add(window);
        else
        {
            eligible.Remove(window);
            if (hovered == window) ClearHover();
        }
        timer.IsEnabled = eligible.Count > 0;
    }

    private void Closed(object? sender, EventArgs e) => Untrack((ProPigWindow)sender!);

    private void Untrack(ProPigWindow window)
    {
        window.HoverTrackingChanged -= Refresh;
        window.Closed -= Closed;
        windows.Remove(window);
        eligible.Remove(window);
        if (hovered == window) hovered = null;
        timer.IsEnabled = eligible.Count > 0;
    }

    public void Dispose()
    {
        ClearHover();
        foreach (var window in windows.ToArray()) Untrack(window);
    }

    internal void UpdateAt(Point screen)
    {
        nint? hit = null;
        nint nearestHwnd = 0;
        ProPigWindow? nearest = null;
        foreach (var window in eligible)
        {
            if (!ProPigWindow.WidgetScreenBounds(window).Contains(screen)) continue;
            var hwnd = new WindowInteropHelper(window).Handle;
            hit ??= GetAncestor(WindowFromPoint(new((int)screen.X, (int)screen.Y)), 2); // GA_ROOT
            // WindowFromPoint skips a layered click-through window and reports what is under it.
            if (hit != hwnd && (!window.PassesPointerInput || !IsAbove(hwnd, hit.Value))) continue;
            if (nearest != null && !IsAbove(hwnd, nearestHwnd)) continue;
            nearest = window;
            nearestHwnd = hwnd;
        }

        if (hovered != nearest)
        {
            ClearHover();
            hovered = nearest;
        }
        hovered?.SetHoverDim(true);
    }

    private void ClearHover()
    {
        var previous = hovered;
        hovered = null;
        previous?.SetHoverDim(false);
    }

    private static bool IsAbove(nint upper, nint lower)
    {
        for (var window = GetWindow(upper, 2); window != 0; window = GetWindow(window, 2))
            if (window == lower) return true;
        return false;
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct NativePoint(int X, int Y);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out NativePoint point);
    [DllImport("user32.dll")] private static extern nint WindowFromPoint(NativePoint point);
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint hwnd, uint flags);
    [DllImport("user32.dll")] private static extern nint GetWindow(nint hwnd, uint command);
}
