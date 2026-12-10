using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;

namespace ProPig.Habits;

// The launcher's silhouette and its draggable surface belong to its native view. The HWND still
// participates in normal widget placement, snap, the tray, account transitions and lock settings.
internal sealed partial class ProPigWindow
{
    internal bool HasLauncherDock { get; private set; }
    private int launcherRows = 1, launcherScale = 100;

    internal static Size LauncherDockSize(double width, int rows, bool folded = false)
    {
        // Old versions persisted the editor window at 340–620 DIP. Retain its monitor and position,
        // but start the new strip at its natural width. Preset and accessibility widths stay intact.
        width = double.IsFinite(width) && width is >= 50 and <= 256 ? width : 80;
        return new(width, width / 80d * (folded ? 46 : 151 + 49 * Math.Clamp(rows, 1, 5)));
    }

    internal void UseLauncherDock()
    {
        HasLauncherDock = true;
        WindowChrome.SetWindowChrome(this, null);
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        ResizeMode = ResizeMode.NoResize;
        MinWidth = 50;
        MinHeight = 26;
        MaxWidth = 256;
        Background = Brushes.Transparent;
        Template = (ControlTemplate)FindResource("QuickLauncherDockFrame");
    }

    internal void SetLauncherRows(int value)
    {
        launcherRows = Math.Clamp(value, 1, 5);
        if (IsWidgetCollapsed) expandedHeight = LauncherDockSize(Width, launcherRows).Height;
        else ApplyLauncherExtent();
    }

    internal void SetLauncherScale(int value)
    {
        var next = Math.Clamp(WidgetPresentation.ValidScale(value), 50, 300);
        if (next == launcherScale) return;
        var before = launcherScale;
        launcherScale = next;
        Width = Math.Clamp(Width * next / before, MinWidth, MaxWidth);
        ApplyLauncherExtent();
    }

    private void ApplyLauncherExtent()
    {
        var size = LauncherDockSize(Width, launcherRows, IsWidgetCollapsed);
        if (IsWidgetCollapsed) expandedHeight = LauncherDockSize(Width, launcherRows).Height;
        Height = size.Height;
        if (!IsLoaded || WindowState != WindowState.Normal) return;
        var work = MonitorWorkArea();
        if (double.IsFinite(Top)) Top = Math.Clamp(Top, work.Top, Math.Max(work.Top, work.Bottom - Height));
    }

    internal void DragLauncher()
    {
        if (IsLayoutLocked || !IsVisible || Mouse.LeftButton != MouseButtonState.Pressed) return;
        try { DragMove(); }
        catch (InvalidOperationException) { /* Pointer was released before entering the native move loop. */ }
    }

    internal void CenterLauncher()
    {
        if (!HasLauncherDock || IsLayoutLocked || !IsVisible) return;
        var work = MonitorWorkArea();
        Left = work.Left + Math.Max(0, (work.Width - ActualWidth) / 2);
        Top = work.Top + Math.Max(0, (work.Height - ActualHeight) / 2);
    }
}
