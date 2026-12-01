using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace ProPig.Habits;

// The proposed rectangle, work area, neighbours and guides are all in physical screen pixels.
internal readonly record struct WidgetSnap(Rect Bounds, double? GuideX, double? GuideY)
{
    internal static WidgetSnap Calculate(Rect moving, Rect work, IEnumerable<Rect> peers)
    {
        const int reach = 12;
        double dx = 0, dy = 0;
        double? x = null, y = null;
        static void Consider(double edge, double target, ref double delta, ref double? guide)
        {
            var offset = target - edge;
            if (Math.Abs(offset) > reach || (guide.HasValue && Math.Abs(offset) >= Math.Abs(delta))) return;
            delta = offset;
            guide = target;
        }
        Consider(moving.Left, work.Left, ref dx, ref x);
        Consider(moving.Right, work.Right, ref dx, ref x);
        Consider(moving.Top, work.Top, ref dy, ref y);
        Consider(moving.Bottom, work.Bottom, ref dy, ref y);
        foreach (var other in peers)
        {
            if (other.IsEmpty) continue;
            if (moving.Top <= other.Bottom + reach && moving.Bottom >= other.Top - reach)
            {
                Consider(moving.Right, other.Left, ref dx, ref x);
                Consider(moving.Left, other.Right, ref dx, ref x);
            }
            if (moving.Left <= other.Right + reach && moving.Right >= other.Left - reach)
            {
                Consider(moving.Bottom, other.Top, ref dy, ref y);
                Consider(moving.Top, other.Bottom, ref dy, ref y);
            }
        }
        moving.Offset(dx, dy);
        return new(moving, x, y);
    }
}

internal sealed class WidgetSnapGuides : IDisposable
{
    private HwndSource? vertical, horizontal;
    internal void Show(WidgetSnap snap)
    {
        const int width = 2;
        var bounds = snap.Bounds;
        Update(ref vertical, snap.GuideX is double x
            ? new Rect(x == bounds.Right ? x - width : x, bounds.Top, width, bounds.Height) : Rect.Empty);
        Update(ref horizontal, snap.GuideY is double y
            ? new Rect(bounds.Left, y == bounds.Bottom ? y - width : y, bounds.Width, width) : Rect.Empty);
    }

    internal void Hide()
    {
        Update(ref vertical, Rect.Empty);
        Update(ref horizontal, Rect.Empty);
    }

    private static void Update(ref HwndSource? line, Rect pixels)
    {
        if (pixels.IsEmpty)
        {
            if (line != null) ShowWindow(line.Handle, 0);
            return;
        }
        // A layered, input-transparent tool window stays above HWND-hosted WebView2 without taking focus.
        line ??= new HwndSource(new HwndSourceParameters("ProPig widget snap guide", 1, 1)
        {
            WindowStyle = unchecked((int)0x80000000), // WS_POPUP
            ExtendedWindowStyle = 0x08000000 | 0x80 | 0x20, // NOACTIVATE | TOOLWINDOW | TRANSPARENT
            UsesPerPixelOpacity = true
        }) { RootVisual = new Border { Background = SystemParameters.HighContrast ? SystemColors.HighlightBrush :
            (Brush)Application.Current.FindResource("HabitMint"), IsHitTestVisible = false, Focusable = false } };
        SetWindowPos(line.Handle, -1, (int)pixels.X, (int)pixels.Y, (int)pixels.Width, (int)pixels.Height,
            0x0010 | 0x0040); // NOACTIVATE | SHOWWINDOW
    }

    public void Dispose() { vertical?.Dispose(); horizontal?.Dispose(); }

    [DllImport("user32.dll")] private static extern bool ShowWindow(nint window, int command);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int cx, int cy, uint flags);
}
