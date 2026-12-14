using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace ProPig.Habits;

// One small host, independent of the two open-window lists. Only the resting anchor is saved.
internal sealed partial class DesktopPet : Window
{
    private const double RestSize = 76, OpenWidth = 236, OpenHeight = 202;
    private readonly Action<WidgetMonitorAnchor> save;
    private readonly Action<WidgetEntry> open;
    private readonly Func<(string Label, bool Enabled)> windows;
    private readonly string pose;
    private WidgetMonitorAnchor? home;
    private bool moving, expanded, closed;

    internal DesktopPet(WidgetMonitorAnchor? anchor, string? mascot, Action<WidgetMonitorAnchor> save,
        Action<WidgetEntry> open, Func<(string Label, bool Enabled)> windows, Action visibility, Action hide)
    {
        InitializeComponent();
        home = anchor;
        this.save = save;
        this.open = open;
        this.windows = windows;
        pose = QuickLauncherCompanion.Supports(mascot) ? mascot! : QuickLauncherSkins.DefaultMascot;
        Face.MoveHandle = DragFace;
        Face.Click += (_, _) => Expand(!expanded);
        Face.MouseEnter += (_, _) => DrawPose(true);
        Face.MouseLeave += (_, _) => DrawPose(false);
        Deck.Click += (_, _) => Launch(DesktopSurface.GeuttunXL);
        Launcher.Click += (_, _) => Launch(DesktopSurface.QuickLauncher);
        VisibilityAction.Click += (_, _) =>
        {
            if (!expanded || !windows().Enabled) return;
            Expand(false);
            visibility();
        };
        Dismiss.Click += (_, _) => { if (expanded) hide(); };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.System && e.SystemKey == Key.F4 && Keyboard.Modifiers == ModifierKeys.Alt)
            {
                e.Handled = true;
                if (!e.IsRepeat) hide();
            }
            else OnPetKey(e);
        };
        Deactivated += (_, _) => { if (expanded && !moving) Expand(false); };
        Closed += (_, _) =>
        {
            closed = true;
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= DisplaysChanged;
        };
        SourceInitialized += (_, _) =>
        {
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged += DisplaysChanged;
            Place();
        };
        Place();
        DrawPose(false);
    }

    private void DrawPose(bool hover)
    {
        Portrait.Source = QuickLauncherCompanion.Portrait(expanded || hover ? "geuttun-wave" : pose);
        if (!SystemParameters.ClientAreaAnimation || SystemParameters.HighContrast || !IsVisible) return;
        var grow = new DoubleAnimation(expanded ? .84 : .93, 1, TimeSpan.FromMilliseconds(150))
            { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop };
        Zoom.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
        Zoom.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
    }

    private void Expand(bool show)
    {
        if (closed || expanded == show) return;
        expanded = show;
        Palette.Visibility = Dismiss.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        Mark.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
        Face.ToolTip = show ? "접기 (Esc)" : "그뚠이 · 클릭해서 열기 · 끌어서 이동";
        Place();
        DrawPose(false);
        if (show)
        {
            (VisibilityAction.Content, VisibilityAction.IsEnabled) = windows();
            Activate();
            Deck.Focus();
        }
        else if (IsActive) Face.Focus();
    }

    private void Launch(DesktopSurface surface)
    {
        if (!expanded || closed) return;
        Expand(false);
        open(WidgetEntry.ForSurface(surface));
    }

    private void DisplaysChanged(object? sender, EventArgs args) =>
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => { if (!closed && !moving) Place(); });

    internal static Rect FitPet(WidgetMonitor monitor, WidgetMonitorAnchor? anchor, bool show)
    {
        var work = monitor.Work;
        var rest = anchor is { IsValid: true } && anchor.Device == monitor.Device
            ? new Point(work.Left + anchor.X!.Value, work.Top + anchor.Y!.Value)
            : new Point(work.Right - RestSize - 28, work.Bottom - RestSize - 28);
        var origin = WidgetMonitor.Fit(work, new Rect(rest.X, rest.Y, RestSize, RestSize));
        return !show ? origin : WidgetMonitor.Fit(work,
            new Rect(origin.Left - (OpenWidth - RestSize) / 2, origin.Top, OpenWidth, OpenHeight));
    }

    private void Place()
    {
        var monitors = ProPigWindow.WidgetMonitors();
        var monitor = monitors.FirstOrDefault(m => m.Device == home?.Device) ??
            monitors.FirstOrDefault(m => m.Primary) ?? monitors.FirstOrDefault();
        if (monitor == null) return;
        var bounds = FitPet(monitor, home, expanded);
        Face.Width = Face.Height = expanded ? 94 : RestSize;
        Width = bounds.Width;
        Height = bounds.Height;
        if (PresentationSource.FromVisual(this) == null) { Left = bounds.Left; Top = bounds.Top; }
        else ProPigWindow.PositionOnMonitor(this, monitor, bounds);
    }

    private void DragFace()
    {
        if (closed || moving || !IsVisible || Mouse.LeftButton != MouseButtonState.Pressed) return;
        moving = true;
        try
        {
            DragMove();
            if (closed) return;
            Remember(0, 0);
        }
        catch (InvalidOperationException) { /* The pointer was released before the move loop started. */ }
        finally { moving = false; }
    }

    private void Remember(double dx, double dy)
    {
        var pixels = ProPigWindow.WidgetScreenBounds(this);
        var handle = ProPigWindow.GetMonitor(this);
        if (pixels.IsEmpty || ProPigWindow.WidgetMonitors().FirstOrDefault(m => m.Handle == handle) is not { } monitor) return;
        var x = (pixels.Left - monitor.WorkPixels.Left + pixels.Width / 2) / monitor.Scale - RestSize / 2;
        var y = (pixels.Top - monitor.WorkPixels.Top) / monitor.Scale;
        var next = new WidgetMonitorAnchor(monitor.Device, x + dx, y + dy);
        var rest = FitPet(monitor, next, false);
        home = new(monitor.Device, rest.Left - monitor.Work.Left, rest.Top - monitor.Work.Top);
        if (expanded) Expand(false);
        else Place();
        save(home);
    }

    private void OnPetKey(KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.None) return;
        if (expanded && e.Key == Key.Escape) Expand(false);
        else if (expanded && e.Key is Key.D1 or Key.NumPad1 or Key.D2 or Key.NumPad2)
        {
            if (!e.IsRepeat) Launch(e.Key is Key.D1 or Key.NumPad1 ? DesktopSurface.GeuttunXL : DesktopSurface.QuickLauncher);
        }
        else if (!expanded && e.Key is Key.Up or Key.Down or Key.Left or Key.Right)
        {
            if (!e.IsRepeat) Remember(e.Key == Key.Left ? -12 : e.Key == Key.Right ? 12 : 0,
                e.Key == Key.Up ? -12 : e.Key == Key.Down ? 12 : 0);
        }
        else return;
        e.Handled = true;
    }
}
