using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace ProPig.Habits;

internal sealed partial class ProPigWindow : Window
{
    private const double TitleBarHeight = 44;
    private const double WidgetTitleBarHeight = 36;
    internal const double ResizeBorder = 10;
    public const double BottomResizeInset = 16;
    public static Thickness ResizeContentInset { get; } = new(ResizeBorder, 0, ResizeBorder, BottomResizeInset);
    public static CornerRadius WidgetCorners { get; } = new(9);
    private const uint MonitorDefaultToNearest = 2;
    private WidgetThemeResources? controlPalette;
    private (WidgetTheme Theme, string? Accent, string? Font)? controlTheme;
    internal static readonly Uri IconResource = new("pack://application:,,,/ProPig.Habits;component/Assets/ProPig.ico");
    private static readonly BitmapFrame AppIcon = BitmapFrame.Create(IconResource);

    private static readonly DependencyPropertyKey SurfaceNamePropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(SurfaceName), typeof(string), typeof(ProPigWindow), new PropertyMetadata(null));

    public static readonly DependencyProperty SurfaceNameProperty = SurfaceNamePropertyKey.DependencyProperty;
    public string? SurfaceName
    {
        get => (string?)GetValue(SurfaceNameProperty);
        internal set => SetValue(SurfaceNamePropertyKey, value);
    }
    public string CloseButtonLabel { get; }
    public static readonly RoutedCommand WidgetSettingsCommand = new();
    public static readonly RoutedCommand ToggleWidgetCollapseCommand = new();
    public static readonly RoutedCommand WidgetActionCommand = new();
    public static readonly RoutedCommand ToggleLayoutLockCommand = new();
    public static readonly RoutedCommand ToggleWidgetPinCommand = new();
    private static readonly DependencyPropertyKey IsDesktopWidgetPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(IsDesktopWidget), typeof(bool), typeof(ProPigWindow), new PropertyMetadata(false));
    public static readonly DependencyProperty IsDesktopWidgetProperty = IsDesktopWidgetPropertyKey.DependencyProperty;
    public bool IsDesktopWidget => (bool)GetValue(IsDesktopWidgetProperty);
    public static readonly DependencyProperty IsEditingLayoutProperty =
        DependencyProperty.Register(nameof(IsEditingLayout), typeof(bool), typeof(ProPigWindow),
            new PropertyMetadata(false, (element, _) => ((ProPigWindow)element).ResetHoverEffect()));
    public bool IsEditingLayout
    {
        get => (bool)GetValue(IsEditingLayoutProperty);
        internal set
        {
            if (value) ExitDeckFullscreen();
            SetValue(IsEditingLayoutProperty, value);
            if (HasXlFrame) CommandManager.InvalidateRequerySuggested();
        }
    }
    private static readonly DependencyPropertyKey HasXlFramePropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(HasXlFrame), typeof(bool), typeof(ProPigWindow), new PropertyMetadata(false));
    public static readonly DependencyProperty HasXlFrameProperty = HasXlFramePropertyKey.DependencyProperty;
    public bool HasXlFrame => (bool)GetValue(HasXlFrameProperty);
    private static readonly DependencyPropertyKey HasMiraSkinFramePropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(HasMiraSkinFrame), typeof(bool), typeof(ProPigWindow), new PropertyMetadata(false));
    public static readonly DependencyProperty HasMiraSkinFrameProperty = HasMiraSkinFramePropertyKey.DependencyProperty;
    public bool HasMiraSkinFrame => (bool)GetValue(HasMiraSkinFrameProperty);
    private static readonly DependencyPropertyKey WidgetActionLabelPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(WidgetActionLabel), typeof(string), typeof(ProPigWindow), new PropertyMetadata(null));
    public static readonly DependencyProperty WidgetActionLabelProperty = WidgetActionLabelPropertyKey.DependencyProperty;
    public string? WidgetActionLabel => (string?)GetValue(WidgetActionLabelProperty);
    public static readonly DependencyProperty HasWidgetSettingsProperty =
        DependencyProperty.Register(nameof(HasWidgetSettings), typeof(bool), typeof(ProPigWindow), new PropertyMetadata(false));
    public bool HasWidgetSettings => (bool)GetValue(HasWidgetSettingsProperty);
    private static readonly DependencyPropertyKey IsWidgetCollapsedPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(IsWidgetCollapsed), typeof(bool), typeof(ProPigWindow), new PropertyMetadata(false));
    public static readonly DependencyProperty IsWidgetCollapsedProperty = IsWidgetCollapsedPropertyKey.DependencyProperty;
    public bool IsWidgetCollapsed => (bool)GetValue(IsWidgetCollapsedProperty);
    private WidgetEntry? widgetEntry;
    private DesktopWidgetPlacement? presentation;
    private WebView2? widgetWeb;
    private readonly List<(string Label, Action Action, string? Symbol)> widgetMenuActions = new();
    private double expandedHeight, expandedMinHeight;
    private bool expandedMaximized;
    internal Action<DesktopWidgetPlacement>? ApplyNativePresentation { get; set; }
    internal bool UnloadRequested { get; private set; }
    internal event Action? WidgetCollapseChanged;
    internal event Action? ClosingAccepted;

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        base.OnClosing(e);
        // Run after every veto (including an unsaved editor), before the HWND
        // disappears. A new activation can arrive while Closed is still pending.
        if (!e.Cancel) ClosingAccepted?.Invoke();
    }

    public ProPigWindow(string title, double width, double height, string? surfaceName = null, string closeButtonLabel = "닫기")
    {
        Title = title;
        SurfaceName = surfaceName;
        CloseButtonLabel = closeButtonLabel;
        Width = width;
        Height = height;
        MinWidth = 290;
        MinHeight = 300;
        Icon = AppIcon;
        ShowInTaskbar = true;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Style = (Style)Application.Current.FindResource("ProPigWindowStyle");

        WindowChrome.SetWindowChrome(this, new WindowChrome
        {
            CaptionHeight = TitleBarHeight - ResizeBorder,
            ResizeBorderThickness = new Thickness(ResizeBorder),
            GlassFrameThickness = new Thickness(0),
            CornerRadius = new CornerRadius(10),
            UseAeroCaptionButtons = false
        });

        CommandBindings.Add(new CommandBinding(SystemCommands.MinimizeWindowCommand, (_, _) => SystemCommands.MinimizeWindow(this)));
        CommandBindings.Add(new CommandBinding(SystemCommands.MaximizeWindowCommand, (_, _) => SystemCommands.MaximizeWindow(this)));
        CommandBindings.Add(new CommandBinding(SystemCommands.RestoreWindowCommand, (_, _) => SystemCommands.RestoreWindow(this)));
        CommandBindings.Add(new CommandBinding(SystemCommands.CloseWindowCommand, (_, _) => RequestClose()));

        StateChanged += (_, _) => UpdateMaximizedPadding();
        LocationChanged += (_, _) => UpdateMaximizedPadding();
        SizeChanged += (_, _) => UpdateMaximizedPadding();
        DpiChanged += (_, _) => UpdateMaximizedPadding();
    }

    // Only a user close unloads a widget. WPF can also close windows during app or session teardown.
    internal void RequestClose()
    {
        UnloadRequested = true;
        try { Close(); }
        finally { UnloadRequested = false; }
    }

    internal void UseWidgetFrame()
    {
        SetValue(IsDesktopWidgetPropertyKey, true);
        if (HasLauncherDock) return;
        var chrome = WindowChrome.GetWindowChrome(this);
        chrome.CaptionHeight = WidgetTitleBarHeight - ResizeBorder;
        chrome.CornerRadius = WidgetCorners;
    }

    internal void AddWidgetAction(string label, Action action, string? symbol = null) => widgetMenuActions.Add((label, action, symbol));

    internal void AddDeviceSettings(string label, Action open)
    {
        void ShowSettings()
        {
            SetWidgetCollapsed(false);
            open();
        }
        AddWidgetAction(label, ShowSettings);
    }

    internal Rect WidgetBounds
    {
        get
        {
            if (deckHome != null) return deckHome.Bounds;
            using var coordinates = HabitApp.UseMonitorDpi();
            var bounds = RestoreBounds;
            if (IsWidgetCollapsed && !bounds.IsEmpty)
            {
                bounds.Height = expandedHeight;
                if (HasLauncherDock) bounds.Width = LauncherExpandedFor(MonitorWorkArea().Size).Width;
            }
            return bounds;
        }
    }

    internal bool WidgetWasMaximized => deckHome?.Maximized ?? (IsWidgetCollapsed ? expandedMaximized : WindowState == WindowState.Maximized);

    internal bool RestoreWidgetGeometry(Rect bounds, WidgetMonitorAnchor? anchor, Rect originalWork, bool maximized,
        double? preferredLauncherZoom = null)
    {
        using var coordinates = HabitApp.UseMonitorDpi();
        var monitors = WidgetMonitors(identifyDisplays: anchor?.StableId != null);
        var saved = WidgetMonitor.Restore(new DesktopWidgetPlacement
            { Left = bounds.Left, Top = bounds.Top, MonitorAnchor = anchor }, monitors);
        var monitor = saved?.Monitor ?? monitors.FirstOrDefault(screen => screen.Handle == GetMonitor(this))
            ?? monitors.FirstOrDefault(screen => screen.Primary);
        var work = monitor?.Work ?? SystemParameters.WorkArea;
        var recover = saved == null || work != originalWork;
        var size = recover ? new Size(Math.Min(bounds.Width, work.Width), Math.Min(bounds.Height, work.Height)) : bounds.Size;
        if (HasLauncherDock && preferredLauncherZoom is >= .5 and <= 3)
            size = Scaled(launcherOpen, preferredLauncherZoom.Value);
        var fitted = new Rect(saved?.Position ?? bounds.TopLeft, HasLauncherDock ? FitLauncherRectangle(size, work.Size) : size);
        if (recover) fitted = WidgetMonitor.Fit(work, fitted);
        SetWidgetSize(size, work);
        Left = fitted.Left;
        Top = fitted.Top;
        if (monitor != null) PositionOnMonitor(monitor, new Rect(fitted.TopLeft, new Size(Width, Height)), recover);
        if (IsWidgetCollapsed) expandedMaximized = maximized;
        else if (maximized) WindowState = WindowState.Maximized;
        return recover;
    }

    internal void SetWidgetSize(Size size, Rect work)
    {
        using var coordinates = HabitApp.UseMonitorDpi();
        ExitDeckFullscreen();
        WindowState = WindowState.Normal;
        if (HasLauncherDock)
        {
            CaptureLauncherZoom(size.Width);
            size = LauncherExpandedFor(work.Size);
        }
        Width = size.Width;
        if (IsWidgetCollapsed)
        {
            expandedHeight = size.Height;
            expandedMaximized = false;
        }
        else Height = size.Height;
        Left = Math.Clamp(Left, work.Left, Math.Max(work.Left, work.Right - size.Width));
        Top = Math.Clamp(Top, work.Top, Math.Max(work.Top, work.Bottom - Height));
        if (HasLauncherDock && IsWidgetCollapsed) ApplyLauncherExtent();
    }

    private void FitToMonitorWorkArea()
    {
        if (HasLauncherDock) { ApplyLauncherExtent(); return; }
        var work = MonitorWorkArea();
        var size = new Size(Math.Clamp(Width, MinWidth, Math.Max(MinWidth, work.Width)),
            Math.Clamp(Height, MinHeight, Math.Max(MinHeight, work.Height)));
        SetWidgetSize(size, work);
    }

    internal void RevealWidget()
    {
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        SetWidgetCollapsed(false);
        Activate();
    }

    internal void SetWidgetCollapsed(bool collapsed)
    {
        if (collapsed == IsWidgetCollapsed) return;
        ExitDeckFullscreen();
        if (!collapsed)
        {
            var work = MonitorWorkArea();
            expandedHeight = Math.Clamp(expandedHeight, expandedMinHeight, Math.Max(expandedMinHeight, work.Height));
            Top = Math.Clamp(Top, work.Top, Math.Max(work.Top, work.Bottom - expandedHeight));
            Height = expandedHeight;
            MinHeight = expandedMinHeight;
            SetValue(IsWidgetCollapsedPropertyKey, false);
            if (expandedMaximized) WindowState = WindowState.Maximized;
        }
        else
        {
            expandedMaximized = WindowState == WindowState.Maximized;
            expandedHeight = RestoreBounds.IsEmpty ? Height : RestoreBounds.Height;
            expandedMinHeight = MinHeight;
            if (expandedMaximized) WindowState = WindowState.Normal;
            SetValue(IsWidgetCollapsedPropertyKey, true);
            MinHeight = HasLauncherDock ? 26 : WidgetTitleBarHeight + 2;
            if (!HasLauncherDock) Height = MinHeight;
        }
        if (HasLauncherDock) ApplyLauncherExtent();
        UpdateCaptionHeight();
        if (HasXlFrame) CommandManager.InvalidateRequerySuggested();
        WidgetCollapseChanged?.Invoke();
    }

    internal void ApplyPresentation(DesktopWidgetPlacement current)
    {
        presentation = current;
        quickDeckPreferences?.Refresh(current.Window);
        SetValue(ShowHeaderCharacterPropertyKey, !current.Window.HideHeaderCharacter);
        if (IsXlCharacterEnabled && IsLoaded && Template?.FindName("SettingsButton", this) is WidgetCharacterButton face)
            RefreshXlCharacter(face);
        if (IsLayoutLocked != current.Window.LockPosition)
        {
            SetValue(IsLayoutLockedPropertyKey, current.Window.LockPosition);
            if (HasXlFrame) CommandManager.InvalidateRequerySuggested();
            UpdateCaptionHeight();
        }
        SetValue(WidgetActionLabelPropertyKey, !current.IsVisible(WidgetPresentation.Toolbar) ? null :
            HasXlFrame ? "그뚠뎃 설정" : "위젯 메뉴");
        ApplyWindowOptions();
        ApplyNativePresentation?.Invoke(current);
        if (widgetWeb is { } web) ApplyWebPresentation(web);
    }

    internal bool HasControlTheme => controlPalette != null;

    internal void ApplyControlTheme(WidgetTheme theme, string? accent, string? font)
    {
        if (controlTheme == (theme, accent, font)) return;
        controlTheme = (theme, accent, font);
        controlPalette ??= new WidgetThemeResources(Application.Current, this);
        controlPalette.Apply(theme, accent, font);
        if (widgetWeb is { } web) ApplyWebPresentation(web);
    }

    internal static void PrepareWebWidgetSurface(WebView2 view)
    {
        if (GetWindow(view) is ProPigWindow { IsDesktopWidget: true } window)
        {
            var color = window.WidgetCanvasColor;
            view.DefaultBackgroundColor = window.HasWidgetBackdrop ? System.Drawing.Color.Transparent : System.Drawing.Color.FromArgb(color.R, color.G, color.B);
        }
    }

    internal static async Task ApplyWebWidgetSurface(WebView2 view)
    {
        if (GetWindow(view) is not ProPigWindow { IsDesktopWidget: true }) return;
        await view.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync("""
            if (window === window.top) Object.defineProperty(window, '__geuttunWidgetGlass', { value: true });
            """);
    }

    private async void ApplyWebPresentation(WebView2 web)
    {
        if (web != widgetWeb || presentation == null || widgetEntry == null) return;
        try
        {
            if (web.CoreWebView2 is not { } core) return;
            PrepareWebWidgetSurface(web);
            var zoom = WidgetPresentation.ValidScale(presentation.ScalePercent) / 100d;
            if (Math.Abs(web.ZoomFactor - zoom) > 0.0001) web.ZoomFactor = zoom;
            var script = WidgetPresentation.WebScript(widgetEntry, presentation, WidgetBackdropBrush != null);
            if (controlTheme is { } theme)
            {
                var id = WidgetThemes.Id(theme.Theme);
                var accent = System.Text.Json.JsonSerializer.Serialize(theme.Accent);
                script += $$"""
                    ;(() => {
                      const root = document.documentElement;
                      root.dataset.geuttunTheme = '{{id}}';
                      const accent = {{accent}};
                      if (accent === null) delete root.dataset.geuttunAccent;
                      else root.dataset.geuttunAccent = accent;
                    })();
                    """;
            }
            await core.ExecuteScriptAsync(script);
        }
        catch (Exception error) when (error is InvalidOperationException or COMException)
        {
            // A closing or navigating renderer may no longer have a document. The next document reapplies the settings.
            System.Diagnostics.Trace.TraceInformation("Widget renderer changed while applying presentation: {0}", error.HResult);
        }
    }

    internal static void ConfigureWebWidgetMenu(WebView2 view, CoreWebView2 core)
    {
        var host = GetWindow(view) as ProPigWindow;
        core.Settings.AreDefaultContextMenusEnabled = host?.HasWidgetSettings == true;
        if (host?.HasWidgetSettings != true) return;
        host.widgetWeb = view;
        core.Settings.IsZoomControlEnabled = false;
        core.DOMContentLoaded += (_, _) => host.ApplyWebPresentation(view);
        view.Unloaded += (_, _) => { if (host.widgetWeb == view) host.widgetWeb = null; };
        host.ApplyWebPresentation(view);
        core.ContextMenuRequested += (_, request) =>
        {
            // Let the editor handle text selection, spelling, clipboard actions and undo.
            if (request.ContextMenuTarget.IsEditable || request.ContextMenuTarget.HasSelection) return;
            request.Handled = true;
            host.Dispatcher.InvokeAsync(() => host.OpenWidgetMenu(view, PlacementMode.MousePoint));
        };
    }

    private void UpdateMaximizedPadding()
    {
        var padding = WindowState == WindowState.Maximized ? GetMaximizedPadding() : default;
        if (Padding == padding) return;
        Padding = padding;
        UpdateCaptionHeight();
    }

    private void UpdateCaptionHeight()
    {
        if (HasLauncherDock) return;
        var chrome = WindowChrome.GetWindowChrome(this);
        if (HasXlFrame) chrome.CornerRadius = IsDeckFullscreen ? default : WidgetCorners;
        var edge = IsLayoutLocked || IsWidgetCollapsed || IsDeckFullscreen ? 0 : ResizeBorder;
        chrome.ResizeBorderThickness = new Thickness(edge);
        chrome.CaptionHeight = IsDeckFullscreen ? 0 : (IsDesktopWidget ? WidgetTitleBarHeight : TitleBarHeight) - edge + Padding.Top;
    }

    internal Rect MonitorWorkArea()
    {
        using var coordinates = HabitApp.UseMonitorDpi();
        if (ReadWidgetMonitor(GetMonitor(this)) is not { } monitor) return SystemParameters.WorkArea;
        var work = monitor.WorkPixels;
        var dpi = VisualTreeHelper.GetDpi(this);
        return new Rect(work.Left / dpi.DpiScaleX, work.Top / dpi.DpiScaleY,
            work.Width / dpi.DpiScaleX, work.Height / dpi.DpiScaleY);
    }

    internal static nint GetMonitor(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        return hwnd == 0 ? 0 : MonitorFromWindow(hwnd, MonitorDefaultToNearest);
    }

    internal static IReadOnlyList<WidgetMonitor> WidgetMonitors(bool identifyDisplays = false)
    {
        using var coordinates = HabitApp.UseMonitorDpi();
        var ids = identifyDisplays ? WindowsLaunchMonitor.ReadDisplays().ToDictionary(display => display.Handle, display => display.Id) : null;
        var monitors = new List<WidgetMonitor>();
        EnumDisplayMonitors(0, 0, (monitor, _, _, _) =>
        {
            if (ReadWidgetMonitor(monitor) is not { } screen) return true;
            // A hidden per-monitor-aware HWND reports the effective DPI even when the
            // calling process defaults to system awareness (including custom scaling).
            var probe = CreateWindowEx(0, "Static", null, 0x80000000, (int)screen.Pixels.Left, (int)screen.Pixels.Top,
                1, 1, 0, 0, 0, 0);
            if (probe == 0) return true;
            try
            {
                var dpi = GetDpiForWindow(probe);
                if (dpi > 0) monitors.Add(screen with { Scale = dpi / 96d, StableId = ids?.GetValueOrDefault(monitor) });
            }
            finally { DestroyWindow(probe); }
            return true;
        }, 0);
        return monitors;
    }

    private static WidgetMonitor? ReadWidgetMonitor(nint monitor)
    {
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        return monitor != 0 && GetMonitorInfo(monitor, ref info) && info.Work.Right > info.Work.Left && info.Work.Bottom > info.Work.Top
            ? new WidgetMonitor(monitor, info.Device, info.Monitor.Rectangle, info.Work.Rectangle, 1, (info.Flags & 1) != 0)
            : null;
    }

    internal static Rect WidgetScreenBounds(Window window)
    {
        using var coordinates = HabitApp.UseMonitorDpi();
        return GetWindowRect(new WindowInteropHelper(window).Handle, out var bounds) ? bounds.Rectangle : Rect.Empty;
    }

    internal WidgetMonitorAnchor? CaptureMonitorAnchor(Rect bounds)
    {
        if (deckHome != null) return deckHome.Anchor;
        using var coordinates = HabitApp.UseMonitorDpi();
        var hwnd = new WindowInteropHelper(this).Handle;
        var dpi = GetDpiForWindow(hwnd);
        if (dpi == 0 || ReadWidgetMonitor(GetMonitor(this)) is not { } monitor) return null;
        var scale = dpi / 96d;
        var left = bounds.Left * scale;
        var top = bounds.Top * scale;
        if (WindowState == WindowState.Normal && GetWindowRect(hwnd, out var pixels)) (left, top) = (pixels.Left, pixels.Top);
        return new WidgetMonitorAnchor(monitor.Device, (left - monitor.WorkPixels.Left) / scale, (top - monitor.WorkPixels.Top) / scale);
    }

    internal void PlaceOnWidgetMonitor(WidgetMonitor monitor, Rect bounds)
    {
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = bounds.Left;
        Top = bounds.Top;
        Width = bounds.Width;
        Height = bounds.Height;
        SourceInitialized += (_, _) => PositionOnMonitor(monitor, bounds);
        var initialLauncherSize = launcherOpen;
        if (HasLauncherDock) ContentRendered += RestoreLauncherFrame;

        // During creation WPF can apply WM_DPICHANGED after Loaded. Restore the
        // fitted pixel rectangle once the first frame has the destination's DPI.
        void RestoreLauncherFrame(object? sender, EventArgs args)
        {
            ContentRendered -= RestoreLauncherFrame;
            if (!IsWidgetCollapsed && WindowState == WindowState.Normal && launcherOpen == initialLauncherSize &&
                GetMonitor(this) == monitor.Handle && VisualTreeHelper.GetDpi(this).DpiScaleX == monitor.Scale)
                PositionOnMonitor(monitor, bounds);
        }
    }

    internal void MoveToWidgetMonitor(WidgetMonitor monitor, Rect bounds)
    {
        using var coordinates = HabitApp.UseMonitorDpi();
        ExitDeckFullscreen();
        Width = bounds.Width;
        Height = bounds.Height;
        PositionOnMonitor(monitor, bounds);
    }

    // Mixed scaling can map the same WPF coordinates onto two physical displays.
    private void PositionOnMonitor(WidgetMonitor monitor, Rect bounds, bool clamp = true)
    {
        using var coordinates = HabitApp.UseMonitorDpi();
        var hwnd = new WindowInteropHelper(this).Handle;
        var work = monitor.WorkPixels;
        int width = (int)Math.Round(bounds.Width * monitor.Scale), height = (int)Math.Round(bounds.Height * monitor.Scale);
        int x = ClampPixel(bounds.Left, work.Left, work.Right, width);
        int y = ClampPixel(bounds.Top, work.Top, work.Bottom, height);
        int ClampPixel(double coordinate, double start, double end, int size)
        {
            var pixel = (int)Math.Round(coordinate * monitor.Scale);
            return clamp ? Math.Clamp(pixel, (int)start, Math.Max((int)start, (int)end - size)) : pixel;
        }
        const uint noZOrderOrActivation = 0x4 | 0x10;
        if (MonitorFromWindow(hwnd, MonitorDefaultToNearest) != monitor.Handle)
            SetWindowPos(hwnd, 0, x, y, 0, 0, noZOrderOrActivation | 0x1);
        SetWindowPos(hwnd, 0, x, y, width, height, noZOrderOrActivation);
    }

    // WindowChrome clips the maximized HWND to the work area. Fit the layout to that area too.
    private Thickness GetMaximizedPadding()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetWindowRect(hwnd, out var bounds) ||
            !GetMonitorInfo(MonitorFromWindow(hwnd, MonitorDefaultToNearest), ref info))
            return SystemParameters.WindowResizeBorderThickness;

        var work = info.Work;
        var dpi = VisualTreeHelper.GetDpi(this);
        return new Thickness(
            Math.Max(0, work.Left - bounds.Left) / dpi.DpiScaleX,
            Math.Max(0, work.Top - bounds.Top) / dpi.DpiScaleY,
            Math.Max(0, bounds.Right - work.Right) / dpi.DpiScaleX,
            Math.Max(0, bounds.Bottom - work.Bottom) / dpi.DpiScaleY);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left, Top, Right, Bottom;
        internal readonly Rect Rectangle => new(Left, Top, Math.Max(0, Right - Left), Math.Max(0, Bottom - Top));
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfo
    {
        public int Size;
        public NativeRect Monitor, Work;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
    }

    private delegate bool MonitorEnumerator(nint monitor, nint dc, nint rect, nint data);
    [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(nint dc, nint clip, MonitorEnumerator callback, nint data);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint hwnd);
    [DllImport("user32.dll", EntryPoint = "CreateWindowExW", CharSet = CharSet.Unicode)]
    private static extern nint CreateWindowEx(uint extendedStyle, string className, string? name, uint style,
        int x, int y, int width, int height, nint parent, nint menu, nint module, nint data);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(nint hwnd);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(nint hwnd, out NativeRect bounds);

    [DllImport("user32.dll")]
    private static extern nint MonitorFromWindow(nint hwnd, uint flags);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);
}
