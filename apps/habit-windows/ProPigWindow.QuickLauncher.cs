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
    private int launcherScale = 100;
    private double launcherZoom = 1;
    private Size launcherOpen = LauncherBaseSize(), launcherFold = QuickLauncherArrangement.Desired("vertical",4,QuickLauncherSkins.DefaultMascot,true);

    internal static Size LauncherBaseSize(double scale = 1) =>
        Scaled(QuickLauncherArrangement.Desired("vertical",4,QuickLauncherSkins.DefaultMascot),scale);
    private static Size Scaled(Size s,double z) => new(s.Width*z,s.Height*z);
    private static bool FiniteSize(Size s) => double.IsFinite(s.Width) && double.IsFinite(s.Height) && s.Width>0 && s.Height>0;
    internal static Size FitLauncherRectangle(Size size,Size work)
    {
        if (!FiniteSize(size)) size=LauncherBaseSize();
        return Scaled(size,Math.Min(1,Math.Min(work.Width/size.Width,work.Height/size.Height)));
    }
    internal Size LauncherExpandedFor(Size work) => FitLauncherRectangle(Scaled(launcherOpen,launcherZoom),work);
    internal Size LauncherPreset(Size requested) => Scaled(launcherOpen,Math.Clamp(requested.Width/LauncherBaseSize().Width,.5,3));
    internal void SetLauncherExtent(Size open,Size folded)
    {
        if (!FiniteSize(open) || !FiniteSize(folded) || (open == launcherOpen && folded == launcherFold)) return;
        launcherOpen=open; launcherFold=folded;
        ApplyLauncherExtent();
    }

    internal void RestoreLauncherZoom(double? savedWidth, int savedScale, bool legacy = false, double? savedHeight = null, int previousGroups = 0)
    {
        launcherScale=WidgetPresentation.ValidScale(savedScale);
        launcherZoom=launcherScale/100d;
        if (savedWidth is > 0 and double w && double.IsFinite(w))
        {
            double ratio=w/launcherOpen.Width;
            // Older builds saved a strip that was 76 DIP wide at 100%, or the much larger manager rectangle.
            // An untouched v1 group file can coexist with a rectangle already saved by the new dock.
            bool sameShape=savedHeight is >0 and double h && Math.Abs(h/launcherOpen.Height-ratio) < Math.Max(.05,ratio*.06);
            if (sameShape) launcherZoom=ratio;
            else if(legacy && savedHeight is >0 and double oldHeight)
            {
                // Older transparent silhouettes had different widths. Match the prior rectangle
                // without loading any retired art. A former manager window keeps the user's scale setting.
                (int width,int top)[] former = [(76,34),(83,29),(79,19),(97,48),(167,68),(74,0)];
                var rows=Math.Clamp(previousGroups,0,5);
                var best=former.OrderBy(f=>Math.Abs(w/f.width-oldHeight/(116+f.top+50*rows))).First();
                var oldScale=w/best.width;
                if(oldScale is >= .49 and <= 3.05 && Math.Abs(oldScale-oldHeight/(116+best.top+50*rows)) < .07)
                    launcherZoom=oldScale;
            }
            else if(!legacy && ratio is >= .50 and <= 3) launcherZoom=ratio;
        }
        launcherZoom=Math.Clamp(launcherZoom,.5,3);
        ApplyLauncherExtent();
    }

    internal void UseLauncherDock(string mascot=QuickLauncherSkins.DefaultMascot,string layout="vertical",int buttonCount=4)
    {
        HasLauncherDock = true;
        launcherOpen=QuickLauncherArrangement.Desired(layout,buttonCount,mascot);
        launcherFold=QuickLauncherArrangement.Desired(layout,buttonCount,mascot,true);
        WindowChrome.SetWindowChrome(this, null);
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        ResizeMode = ResizeMode.NoResize;
        MinWidth = 32;
        MinHeight = 24;
        Background = Brushes.Transparent;
        Template = (ControlTemplate)FindResource("QuickLauncherDockFrame");
        ApplyLauncherExtent();
    }

    internal void SetLauncherScale(int value)
    {
        var next = Math.Clamp(WidgetPresentation.ValidScale(value), 50, 300);
        if (next == launcherScale) return;
        launcherZoom = Math.Clamp(launcherZoom * next / launcherScale, .5, 3);
        launcherScale = next;
        ApplyLauncherExtent();
    }

    private void CaptureLauncherZoom(double width) => launcherZoom=Math.Clamp(width/launcherOpen.Width,.5,3);
    private void ApplyLauncherExtent()
    {
        var folded=IsWidgetCollapsed;
        var work=IsLoaded && WindowState==WindowState.Normal ? MonitorWorkArea() : Rect.Empty;
        var size=Scaled(folded ? launcherFold : launcherOpen,launcherZoom);
        if (!work.IsEmpty) size=FitLauncherRectangle(size,work.Size);
        Width=Math.Max(MinWidth,size.Width);
        Height=Math.Max(MinHeight,size.Height);
        if(folded) expandedHeight=work.IsEmpty ? launcherOpen.Height*launcherZoom : LauncherExpandedFor(work.Size).Height;
        if(work.IsEmpty) return;
        if(double.IsFinite(Left)) Left=Math.Clamp(Left,work.Left,Math.Max(work.Left,work.Right-Width));
        if(double.IsFinite(Top)) Top=Math.Clamp(Top,work.Top,Math.Max(work.Top,work.Bottom-Height));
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
