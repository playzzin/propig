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
    private int launcherRows, launcherScale = 100;
    private string launcherPet = "tabby";
    private double launcherZoom = 1;

    internal static Thickness LauncherInsets(string mascot, bool folded) => QuickLauncherCompanion.Supports(mascot)
        ? QuickLauncherCompanion.Insets(mascot,folded)
        : mascot is "pig" or "star" ? new Thickness(0, folded ? 22 : 34, 2, 0) : new Thickness(0);

    private static double NaturalWidth(string mascot, bool folded)
    {
        var pad = LauncherInsets(mascot,folded);
        return 74 + pad.Left + pad.Right;
    }

    internal static Size LauncherDockSize(double width, int rows, bool folded = false, string mascot = "tabby")
    {
        var natural = NaturalWidth(mascot,folded);
        if (!double.IsFinite(width) || width < 42 || width > natural * 3.1) width = natural;
        var height = LauncherInsets(mascot,folded).Top + (folded ? 50 : 116 + 50 * Math.Clamp(rows,0,5));
        return new(width, height * width / natural);
    }

    // A saved rectangle describes the expanded window. Reuse its zoom when swapping animals
    // so a wide tail can extend past the shell without shrinking the clickable cells.
    internal void SetLauncherCompanion(string mascot)
    {
        if (mascot == launcherPet) return;
        var before = LauncherInsets(launcherPet, IsWidgetCollapsed);
        var after = LauncherInsets(mascot, IsWidgetCollapsed);
        if (IsLoaded && !IsLayoutLocked && double.IsFinite(Left) && double.IsFinite(Top))
        {
            Left += (before.Left - after.Left) * launcherZoom;
            Top += (before.Top - after.Top) * launcherZoom;
        }
        launcherPet = mascot;
        ApplyLauncherExtent();
    }

    internal void CaptureLauncherZoom(double width)
    {
        var size = LauncherDockSize(width,launcherRows,false,launcherPet);
        launcherZoom = Math.Clamp(size.Width / NaturalWidth(launcherPet,false),.66,3);
    }

    internal void RestoreLauncherZoom(double? savedWidth, int savedScale)
    {
        if (savedWidth is {} width)
        {
            CaptureLauncherZoom(width);
            launcherScale = WidgetPresentation.ValidScale(savedScale);
        }
        ApplyLauncherExtent();
    }

    internal Size LauncherPreset(Size requested) =>
        LauncherDockSize(requested.Width / 76 * NaturalWidth(launcherPet,false),launcherRows,false,launcherPet);

    internal void UseLauncherDock(string mascot = "tabby")
    {
        HasLauncherDock = true;
        launcherPet = mascot;
        WindowChrome.SetWindowChrome(this, null);
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        ResizeMode = ResizeMode.NoResize;
        MinWidth = 50;
        MinHeight = 26;
        MaxWidth = 508;
        Background = Brushes.Transparent;
        Template = (ControlTemplate)FindResource("QuickLauncherDockFrame");
    }

    internal void SetLauncherRows(int value)
    {
        launcherRows = Math.Clamp(value, 0, 5);
        ApplyLauncherExtent();
    }

    internal void SetLauncherScale(int value)
    {
        var next = Math.Clamp(WidgetPresentation.ValidScale(value), 50, 300);
        if (next == launcherScale) return;
        var before = launcherScale;
        launcherScale = next;
        launcherZoom = Math.Clamp(launcherZoom * next / before, .66, 3);
        ApplyLauncherExtent();
    }

    private void ApplyLauncherExtent()
    {
        var folded = IsWidgetCollapsed;
        var size = LauncherDockSize(Math.Max(MinWidth, NaturalWidth(launcherPet,folded) * launcherZoom), launcherRows, folded, launcherPet);
        Width = size.Width;
        Height = size.Height;
        if (folded) expandedHeight = LauncherDockSize(NaturalWidth(launcherPet,false) * launcherZoom, launcherRows, false, launcherPet).Height;
        if (!IsLoaded || WindowState != WindowState.Normal) return;
        var work = MonitorWorkArea();
        if (double.IsFinite(Left)) Left = Math.Clamp(Left, work.Left, Math.Max(work.Left, work.Right - Width));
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
