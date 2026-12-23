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
    internal bool ShowingLauncherRecovery { get; private set; }
    private Size? launcherSavedFrame;
    private int launcherScale = 100;
    internal event EventHandler? LauncherZoomChanged;
    private double launcherZoom
    {
        get;
        set
        {
            if (Math.Abs(field - value) < 1e-7) return;
            field = value;
            // Two presets can be fitted to the same pixels on a short screen.
            // The input surface still needs to follow the chosen zoom.
            LauncherZoomChanged?.Invoke(this, EventArgs.Empty);
        }
    } = 1;
    private Size[] launcherKnownOpenSizes = [];
    private bool launcherStartedVertical;
    private Size launcherOpen = LauncherBaseSize(), launcherFold = QuickLauncherArrangement.Desired("vertical",4,QuickLauncherSkins.DefaultMascot,true);

    internal static Size LauncherBaseSize(double scale = 1) =>
        Scaled(QuickLauncherArrangement.Desired("vertical",4,QuickLauncherSkins.DefaultMascot),scale);
    private static Size Scaled(Size s,double z) => new(s.Width*z,s.Height*z);
    private static bool FiniteSize(Size s) => double.IsFinite(s.Width) && double.IsFinite(s.Height) && s.Width>0 && s.Height>0;
    internal static Size FitLauncherRectangle(Size size,Size work)
    {
        if (!FiniteSize(size)) size=LauncherBaseSize();
        return FiniteSize(work) ? Scaled(size, Math.Min(1, Math.Min(work.Width/size.Width, work.Height/size.Height))) : size;
    }
    internal Size LauncherExpandedFor(Size work) => FitLauncherRectangle(Scaled(launcherOpen,launcherZoom),work);
    internal static double LauncherPresetScale(Size requested) => MatchLauncherSize(LauncherBaseSize(), requested) ?? 1;
    internal Size LauncherPreset(Size requested) => Scaled(launcherOpen, LauncherPresetScale(requested));
    internal Size LauncherViewport => Scaled(MonitorWorkArea().Size, 1 / launcherZoom);
    // Recover the wide preset even when Windows rounded its saved physical pixels.
    internal const double LauncherTouchThreshold = 1.28;
    internal bool LauncherTouchSize => launcherZoom >= LauncherTouchThreshold;
    internal double? LauncherZoom => HasLauncherDock ? launcherZoom : null;

    internal void ReportLauncherContent(bool recovery, Size open)
    {
        // A failed startup read had to use a placeholder layout. Only infer
        // zoom from the saved rectangle once we know the actual profile.
        if (!recovery && ShowingLauncherRecovery && launcherSavedFrame is { } saved &&
            MatchLauncherSize(open, saved) is { } zoom)
        {
            launcherZoom = zoom;
            if (open == launcherOpen) ApplyLauncherExtent();
        }
        if (!recovery) launcherSavedFrame = null;
        ShowingLauncherRecovery = recovery;
    }

    internal void SetLauncherExtent(Size open,Size folded)
    {
        if (!FiniteSize(open) || !FiniteSize(folded) || (open == launcherOpen && folded == launcherFold)) return;
        launcherOpen=open; launcherFold=folded;
        ApplyLauncherExtent();
    }

    // Placement dimensions are WPF DIPs. HWND/monitor conversions can round the saved rectangle
    // by a physical pixel. Require both dimensions to confirm one scale before trusting it.
    private static double? MatchLauncherSize(Size natural, Size saved)
    {
        if (!FiniteSize(natural) || !FiniteSize(saved)) return null;
        var zoom = (saved.Width * natural.Width + saved.Height * natural.Height) /
            (natural.Width * natural.Width + natural.Height * natural.Height);
        if (!double.IsFinite(zoom)) return null;
        zoom = Math.Clamp(zoom, .5, 3);
        return Math.Abs(saved.Width - natural.Width * zoom) <= 1.5 && Math.Abs(saved.Height - natural.Height * zoom) <= 1.5 ? zoom : null;
    }

    // Profiles did not have a separately saved window-zoom value in v1/v2. Only use an
    // identifiable expanded frame. A manager, folded handle or different layout may share its width.
    internal void RestoreLauncherZoom(double? savedWidth, int savedScale, bool legacy = false, double? savedHeight = null,
        int previousGroups = 0, LauncherSizing? sizing = null)
    {
        launcherScale = Math.Clamp(WidgetPresentation.ValidScale(savedScale), 50, 300);
        launcherZoom = launcherScale / 100d;
        launcherSavedFrame = null;
        if (sizing?.For(savedWidth, savedHeight) is double chosen)
            launcherZoom = chosen;
        else if (savedWidth is double w && savedHeight is double h && w > 0 && h > 0 && double.IsFinite(w) && double.IsFinite(h))
        {
            var saved = new Size(w, h);
            launcherSavedFrame = saved;
            var candidates = launcherKnownOpenSizes.Prepend(launcherOpen);
            if (legacy && launcherStartedVertical)
            {
                var rows = Math.Clamp(previousGroups, 0, 5);
                (int Width, int Top)[] silhouettes = [(76,34),(83,29),(79,19),(97,48),(167,68),(74,0)];
                candidates = candidates.Concat(silhouettes.Select(d => new Size(d.Width, 116 + d.Top + 50 * rows)))
                    .Append(new Size(80, 151 + 49 * Math.Max(1, rows)));
            }
            // Two earlier characters can have nearly the same aspect. In the event of a tie the
            // current frame, first in the sequence, wins. This keeps exact zooms on a round trip.
            double error = double.PositiveInfinity;
            foreach (var before in candidates)
            {
                if (MatchLauncherSize(before, saved) is not double scale) continue;
                double distance = Math.Pow(w - before.Width * scale, 2) + Math.Pow(h - before.Height * scale, 2);
                if (distance >= error) continue;
                (error, launcherZoom) = (distance, scale);
                if (error < 1e-10) break;
            }
        }
        ApplyLauncherExtent();
    }

    private static Size[] PreviousLauncherStripSizes(string layout, int buttonCount, string mascot)
    {
        if (layout is not ("vertical" or "horizontal")) return [];
        int count = Math.Clamp(buttonCount, 1, 12);
        double cell = count > 8 ? 40 : 46, span = (cell + 6) * count - 6;
        double w = Math.Max(138, (layout == "vertical" ? cell : span) + 16) + 16;
        double h = (layout == "vertical" ? span : cell) + 84;
        double top = mascot == "none" ? 0 : 56;
        return [new(w, h + top), new(w, h + 56 - top)];
    }

    internal void UseLauncherDock(string mascot = QuickLauncherSkins.DefaultMascot, string layout = "vertical", int buttonCount = 4,
        bool multipleProfiles = false, bool overflow = false)
    {
        HasLauncherDock = true;
        launcherStartedVertical = layout == "vertical";
        launcherOpen = QuickLauncherArrangement.Desired(layout, buttonCount, mascot, false, multipleProfiles, overflow);
        launcherFold = QuickLauncherArrangement.Desired(layout, buttonCount, mascot, true, multipleProfiles, overflow);
        // A profile selector or a page control can appear while the dock is closed. Preserve an
        // intentional zoom across these known expanded shapes without guessing from width alone.
        launcherKnownOpenSizes = (from profile in new[] { false, true } from more in new[] { false, true }
            select QuickLauncherArrangement.Desired(layout, buttonCount, mascot, false, profile, more))
            .Concat(new[] { false, true }.Select(more =>
                QuickLauncherArrangement.PreviousHeaderSize(layout, buttonCount, mascot, true, more)))
            .Concat(new[] { false, true }.Select(profile =>
                QuickLauncherArrangement.PreviousToolbarSize(layout, buttonCount, mascot, profile)))
            .Where(size => size != launcherOpen).Concat(PreviousLauncherStripSizes(layout, buttonCount, mascot)).Distinct().ToArray();
        if (QuickLauncherArrangement.IsStrip(layout))
        {
            var adapted = from count in Enumerable.Range(1, Math.Clamp(buttonCount, 1, 12))
                          from profiles in new[] { true, false }
                          from pages in new[] { true, false }
                          from touch in new[] { false, true }
                          select QuickLauncherArrangement.Desired(layout, count, mascot, false, profiles, pages, touch);
            launcherKnownOpenSizes = launcherKnownOpenSizes.Concat(adapted).Distinct().ToArray();
        }
        WindowChrome.SetWindowChrome(this, null);
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        ResizeMode = ResizeMode.NoResize;
        // Half-sized linear strips can be 22 DIPs on the short axis.
        MinWidth = 20;
        MinHeight = 20;
        Background = Brushes.Transparent;
        Template = (ControlTemplate)FindResource("QuickLauncherDockFrame");
        ApplyLauncherExtent();
    }

    // Control placements have already been fitted and rounded on the target display.
    // Setting WPF Left/Top/Width first can move the HWND through a different DPI and
    // rescale the accepted size a second time. Keep the monitor and rectangle together.
    internal bool TryApplyLauncherPlacement(DesktopWidgetPlacement placement)
    {
        if (!HasLauncherDock || IsWidgetCollapsed || WindowState != WindowState.Normal ||
            placement.Width is not double width || placement.Height is not double height ||
            WidgetMonitor.Restore(placement, WidgetMonitors(identifyDisplays: placement.MonitorAnchor?.StableId != null))
                is not { } saved) return false;
        var requested = new Size(width, height);
        launcherZoom = placement.LauncherSizing?.For(width, height) ?? LauncherPresetScale(requested);
        var work = saved.Monitor.Work;
        var size = launcherOpen == LauncherBaseSize() ? requested : LauncherExpandedFor(work.Size);
        PositionOnMonitor(saved.Monitor, WidgetMonitor.Fit(work, new Rect(saved.Position, size)));
        return true;
    }

    internal void SetLauncherScale(int value)
    {
        var next = Math.Clamp(WidgetPresentation.ValidScale(value), 50, 300);
        if (next == launcherScale) return;
        launcherZoom = Math.Clamp(launcherZoom * next / launcherScale, .5, 3);
        launcherScale = next;
        ApplyLauncherExtent();
    }

    private void CaptureLauncherZoom(double width)
    {
        if (double.IsFinite(width) && width > 0) launcherZoom = Math.Clamp(width / launcherOpen.Width, .5, 3);
    }
    private void ApplyLauncherExtent()
    {
        using var coordinates = HabitApp.UseMonitorDpi();
        var folded=IsWidgetCollapsed;
        var work=IsLoaded && WindowState==WindowState.Normal ? MonitorWorkArea() : Rect.Empty;
        var size=Scaled(folded ? launcherFold : launcherOpen,launcherZoom);
        if (!work.IsEmpty) size=FitLauncherRectangle(size,work.Size);
        // Generic folded widget chrome has a 26-DIP floor. The launcher has no caption;
        // at 50% its 44 × 44 handle still needs to remain square.
        if (folded) MinHeight = Math.Clamp(size.Height, 20, 26);
        Width=Math.Max(MinWidth,size.Width);
        Height=Math.Max(MinHeight,size.Height);
        if(folded) expandedHeight=work.IsEmpty ? launcherOpen.Height*launcherZoom : LauncherExpandedFor(work.Size).Height;
        if(work.IsEmpty) return;
        if(double.IsFinite(Left)) Left=Math.Clamp(Left,work.Left,Math.Max(work.Left,work.Right-Width));
        if(double.IsFinite(Top)) Top=Math.Clamp(Top,work.Top,Math.Max(work.Top,work.Bottom-Height));
    }

    internal void DragWidgetFromHandle()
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
