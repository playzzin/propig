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
    internal const double ResizeBorder = 8, BottomResizeInset = 14;
    public static Thickness ResizeContentInset { get; } = new(ResizeBorder, 0, ResizeBorder, BottomResizeInset);
    public static Thickness MiraContentInset { get; } = new(ResizeBorder, ResizeBorder, ResizeBorder, BottomResizeInset);
    public static CornerRadius WidgetCorners { get; } = new(9);
    private const uint MonitorDefaultToNearest = 2;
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
    public static readonly RoutedCommand DeviceSettingsCommand = new();
    public static readonly RoutedCommand ToggleWidgetPinCommand = new();
    private static readonly DependencyPropertyKey IsDesktopWidgetPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(IsDesktopWidget), typeof(bool), typeof(ProPigWindow), new PropertyMetadata(false));
    public static readonly DependencyProperty IsDesktopWidgetProperty = IsDesktopWidgetPropertyKey.DependencyProperty;
    public bool IsDesktopWidget => (bool)GetValue(IsDesktopWidgetProperty);
    private static readonly DependencyPropertyKey HasMiraSkinFramePropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(HasMiraSkinFrame), typeof(bool), typeof(ProPigWindow), new PropertyMetadata(false));
    public static readonly DependencyProperty HasMiraSkinFrameProperty = HasMiraSkinFramePropertyKey.DependencyProperty;
    public bool HasMiraSkinFrame => (bool)GetValue(HasMiraSkinFrameProperty);
    private static readonly DependencyPropertyKey WidgetActionLabelPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(WidgetActionLabel), typeof(string), typeof(ProPigWindow), new PropertyMetadata(null));
    public static readonly DependencyProperty WidgetActionLabelProperty = WidgetActionLabelPropertyKey.DependencyProperty;
    public string? WidgetActionLabel => (string?)GetValue(WidgetActionLabelProperty);
    private static readonly DependencyPropertyKey DeviceSettingsLabelPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(DeviceSettingsLabel), typeof(string), typeof(ProPigWindow), new PropertyMetadata(null));
    public static readonly DependencyProperty DeviceSettingsLabelProperty = DeviceSettingsLabelPropertyKey.DependencyProperty;
    public string? DeviceSettingsLabel => (string?)GetValue(DeviceSettingsLabelProperty);
    public static readonly DependencyProperty HasWidgetSettingsProperty =
        DependencyProperty.Register(nameof(HasWidgetSettings), typeof(bool), typeof(ProPigWindow), new PropertyMetadata(false));
    public bool HasWidgetSettings => (bool)GetValue(HasWidgetSettingsProperty);
    private static readonly DependencyPropertyKey IsWidgetCollapsedPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(IsWidgetCollapsed), typeof(bool), typeof(ProPigWindow), new PropertyMetadata(false));
    public static readonly DependencyProperty IsWidgetCollapsedProperty = IsWidgetCollapsedPropertyKey.DependencyProperty;
    public bool IsWidgetCollapsed => (bool)GetValue(IsWidgetCollapsedProperty);
    private Action? manageWidgets;
    private Action? showSettings;
    private Action? toggleWidgetPositionLock;
    private WidgetEntry? widgetEntry;
    private DesktopWidgetPlacement? presentation;
    private WebView2? widgetWeb;
    private readonly List<(string Label, Action Action)> widgetMenuActions = new();
    private double expandedHeight, expandedMinHeight;
    private bool expandedMaximized;
    internal Action<DesktopWidgetPlacement>? ApplyNativePresentation { get; set; }
    internal bool UnloadRequested { get; private set; }
    internal event Action? WidgetCollapseChanged;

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

    internal void AddWidgetMenu(WidgetEntry entry, Action manage, Action configure, Action pin, Action togglePositionLock,
        Func<IEnumerable<Window>> peers, Action movedOrResized)
    {
        widgetEntry = entry;
        if (entry.Surface == DesktopSurface.MiraBox)
        {
            SetValue(HasMiraSkinFramePropertyKey, true);
            UpdateCaptionHeight();
            Loaded += (_, _) => FitToMonitorWorkArea();
            void ResizeDeck(int step)
            {
                var work = MonitorWorkArea();
                var reference = WidgetPresentation.DefaultSize(entry);
                var percent = step == 0 ? 100 : Math.Clamp((int)Math.Round(WidgetBounds.Width / reference.Width * 100) + step, 70, 160);
                var scale = Math.Min(percent / 100d, Math.Min(work.Width / reference.Width, work.Height / reference.Height));
                SetWidgetSize(new Size(reference.Width * scale, reference.Height * scale), work);
            }
            AddWidgetAction("크기 키우기 (+10%p)", () => ResizeDeck(10));
            AddWidgetAction("크기 줄이기 (−10%p)", () => ResizeDeck(-10));
            AddWidgetAction("기본 크기 (100%)", () => ResizeDeck(0));
        }
        manageWidgets = manage;
        showSettings = configure;
        toggleWidgetPositionLock = togglePositionLock;
        SetValue(HasWidgetSettingsProperty, true);
        CommandBindings.Add(new CommandBinding(WidgetSettingsCommand, (_, _) => configure()));
        CommandBindings.Add(new CommandBinding(ToggleWidgetCollapseCommand, (_, _) => SetWidgetCollapsed(!IsWidgetCollapsed)));
        CommandBindings.Add(new CommandBinding(ToggleWidgetPinCommand, (_, _) => pin()));
        const int manageId = 0x1F10, closeId = 0x1F20, settingsId = 0x1F30, lockId = 0x1F40;
        var context = new ContextMenu();
        var settings = new MenuItem { Header = "위젯 설정…", Command = WidgetSettingsCommand, CommandTarget = this };
        var manager = new MenuItem { Header = "위젯 관리…" };
        var close = new MenuItem { Header = "위젯 닫기" };
        var lockPosition = new MenuItem { Header = "위치 잠금", IsCheckable = true };
        lockPosition.Click += (_, _) => togglePositionLock();
        context.Opened += (_, _) => lockPosition.IsChecked = presentation?.Window.LockPosition == true;
        manager.Click += (_, _) => manage();
        close.Click += (_, _) => RequestClose();
        foreach (var (label, action) in widgetMenuActions)
        {
            var item = new MenuItem { Header = label };
            item.Click += (_, _) => action();
            context.Items.Add(item);
        }
        if (widgetMenuActions.Count > 0) context.Items.Add(new Separator());
        context.Items.Add(settings);
        context.Items.Add(manager);
        if (entry.Surface == DesktopSurface.MiraBox)
        {
            var collapse = new MenuItem { Header = "창 접기 / 펼치기", Command = ToggleWidgetCollapseCommand, CommandTarget = this };
            context.Items.Add(collapse);
        }
        context.Items.Add(lockPosition);
        context.Items.Add(close);
        context.Closed += (_, _) =>
        {
            context.ClearValue(ContextMenu.PlacementProperty);
            context.ClearValue(ContextMenu.PlacementTargetProperty);
        };
        ContextMenu = context;
        CommandBindings.Add(new CommandBinding(WidgetActionCommand, (_, e) =>
        {
            context.PlacementTarget = e.OriginalSource as UIElement ?? this;
            context.Placement = PlacementMode.Bottom;
            context.IsOpen = true;
        }));
        // The caption is a native non-client area. Right-click and Alt+Space use its system menu.
        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            var menu = GetSystemMenu(hwnd, false);
            if (menu != 0)
            {
                AppendMenu(menu, 0x800, 0, null); // MF_SEPARATOR
                AppendMenu(menu, 0, settingsId, "위젯 설정…");
                AppendMenu(menu, 0, manageId, "위젯 관리…");
                AppendMenu(menu, 0, lockId, "위치 잠금");
                AppendMenu(menu, 0, closeId, "위젯 닫기");
            }
            ApplyWindowOptions();
            HwndSource.FromHwnd(hwnd)?.AddHook((nint _, int message, nint command, nint position, ref bool handled) =>
            {
                const int wmSysCommand = 0x0112, scClose = 0xF060, scMove = 0xF010, scSize = 0xF000;
                const int wmExitSizeMove = 0x0232, wmMoving = 0x0216, wmInitMenuPopup = 0x0117;
                const int wmSettingChange = 0x001A, wmThemeChanged = 0x031A;
                if (message is wmSettingChange or wmThemeChanged)
                    Dispatcher.BeginInvoke(new Action(ApplyWindowOptions));
                if (message == wmExitSizeMove) movedOrResized();
                if (message == wmInitMenuPopup && command == menu)
                    CheckMenuItem(menu, lockId, presentation?.Window.LockPosition == true ? 8u : 0);
                if (message == wmMoving && presentation?.Window.LockPosition != true && SnapMovingWidget(position, peers()))
                {
                    handled = true;
                    return 1;
                }
                if (message == wmSysCommand && presentation?.Window.LockPosition == true &&
                    (command & 0xFFF0) is scMove or scSize)
                {
                    handled = true;
                    return 0;
                }
                if (message == wmSysCommand && (command == settingsId || command == manageId || command == closeId ||
                    command == lockId || (command & 0xFFF0) == scClose))
                {
                    handled = true;
                    if (command == settingsId) configure();
                    else if (command == manageId) manage();
                    else if (command == lockId) togglePositionLock();
                    else RequestClose();
                }
                return 0;
            });
        };
    }

    internal void UseWidgetFrame()
    {
        SetValue(IsDesktopWidgetPropertyKey, true);
        var chrome = WindowChrome.GetWindowChrome(this);
        chrome.CaptionHeight = WidgetTitleBarHeight - ResizeBorder;
        chrome.CornerRadius = WidgetCorners;
    }

    internal void AddWidgetAction(string label, Action action) => widgetMenuActions.Add((label, action));

    internal void AddDeviceSettings(string label, Action open)
    {
        void ShowSettings()
        {
            SetWidgetCollapsed(false);
            open();
        }
        SetValue(DeviceSettingsLabelPropertyKey, label);
        CommandBindings.Add(new CommandBinding(DeviceSettingsCommand, (_, _) => ShowSettings()));
        AddWidgetAction(label, ShowSettings);
    }

    internal Rect WidgetBounds
    {
        get
        {
            var bounds = RestoreBounds;
            if (IsWidgetCollapsed && !bounds.IsEmpty) bounds.Height = expandedHeight;
            return bounds;
        }
    }

    internal void SetWidgetSize(Size size, Rect work)
    {
        WindowState = WindowState.Normal;
        Width = size.Width;
        if (IsWidgetCollapsed)
        {
            expandedHeight = size.Height;
            expandedMaximized = false;
        }
        else Height = size.Height;
        Left = Math.Clamp(Left, work.Left, Math.Max(work.Left, work.Right - size.Width));
        Top = Math.Clamp(Top, work.Top, Math.Max(work.Top, work.Bottom - Height));
    }

    private void FitToMonitorWorkArea()
    {
        var work = MonitorWorkArea();
        var size = new Size(Math.Clamp(Width, MinWidth, Math.Max(MinWidth, work.Width)),
            Math.Clamp(Height, MinHeight, Math.Max(MinHeight, work.Height)));
        SetWidgetSize(size, work);
    }

    internal void RevealWidget()
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        SetWidgetCollapsed(false);
        Activate();
    }

    internal void SetWidgetCollapsed(bool collapsed)
    {
        if (collapsed == IsWidgetCollapsed) return;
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
            MinHeight = WidgetTitleBarHeight + 2;
            Height = MinHeight;
        }
        UpdateCaptionHeight();
        WidgetCollapseChanged?.Invoke();
    }

    internal void ApplyPresentation(DesktopWidgetPlacement current)
    {
        presentation = current;
        SetValue(WidgetActionLabelPropertyKey, current.IsVisible(WidgetPresentation.Toolbar) ? "위젯 메뉴" : null);
        ApplyWindowOptions();
        ApplyNativePresentation?.Invoke(current);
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
            await core.ExecuteScriptAsync(WidgetPresentation.WebScript(widgetEntry, presentation, WidgetBackdropBrush != null));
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
        var manage = host?.manageWidgets;
        core.Settings.AreDefaultContextMenusEnabled = manage != null;
        if (host == null || manage == null || host.showSettings is not { } configure) return;
        host.widgetWeb = view;
        core.Settings.IsZoomControlEnabled = false;
        core.DOMContentLoaded += (_, _) => host.ApplyWebPresentation(view);
        view.Unloaded += (_, _) => { if (host.widgetWeb == view) host.widgetWeb = null; };
        host.ApplyWebPresentation(view);
        core.ContextMenuRequested += (_, request) =>
        {
            request.MenuItems.Clear();
            void AddItem(string label, Action action, bool? selected = null)
            {
                var item = core.Environment.CreateContextMenuItem(label, null, selected.HasValue
                    ? CoreWebView2ContextMenuItemKind.CheckBox : CoreWebView2ContextMenuItemKind.Command);
                if (selected.HasValue) item.IsChecked = selected.Value;
                item.CustomItemSelected += (_, _) => host.Dispatcher.InvokeAsync(action);
                request.MenuItems.Add(item);
            }
            foreach (var (label, action) in host.widgetMenuActions) AddItem(label, action);
            AddItem("위젯 설정…", configure);
            AddItem("위젯 관리…", manage);
            if (host.toggleWidgetPositionLock is { } toggleLock)
                AddItem("위치 잠금", toggleLock, host.presentation?.Window.LockPosition == true);
            AddItem("위젯 닫기", host.RequestClose);
        };
    }

    [DllImport("user32.dll")]
    private static extern nint GetSystemMenu(nint hwnd, bool revert);

    [DllImport("user32.dll", EntryPoint = "AppendMenuW", CharSet = CharSet.Unicode)]
    private static extern bool AppendMenu(nint menu, uint flags, nuint id, string? label);

    [DllImport("user32.dll")]
    private static extern uint CheckMenuItem(nint menu, uint itemId, uint check);

    private void UpdateMaximizedPadding()
    {
        var padding = WindowState == WindowState.Maximized ? GetMaximizedPadding() : default;
        if (Padding == padding) return;
        Padding = padding;
        UpdateCaptionHeight();
    }

    private void UpdateCaptionHeight() => WindowChrome.GetWindowChrome(this).CaptionHeight =
        HasMiraSkinFrame && !IsWidgetCollapsed ? 0 : (IsDesktopWidget ? WidgetTitleBarHeight : TitleBarHeight) - ResizeBorder + Padding.Top;

    internal Rect MonitorWorkArea()
    {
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

    internal static IReadOnlyList<WidgetMonitor> WidgetMonitors()
    {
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
                if (dpi > 0) monitors.Add(screen with { Scale = dpi / 96d });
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

    internal static Rect WidgetScreenBounds(Window window) =>
        GetWindowRect(new WindowInteropHelper(window).Handle, out var bounds) ? bounds.Rectangle : Rect.Empty;

    internal WidgetMonitorAnchor? CaptureMonitorAnchor(Rect bounds)
    {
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
        SourceInitialized += (_, _) =>
        {
            // WPF has to infer a monitor from Left/Top when creating the HWND.
            // Mixed scaling can map the same DIP coordinates onto two screens.
            // Correct that ambiguity while the HWND is still hidden.
            var hwnd = new WindowInteropHelper(this).Handle;
            var work = monitor.WorkPixels;
            int width = (int)Math.Round(bounds.Width * monitor.Scale), height = (int)Math.Round(bounds.Height * monitor.Scale);
            int x = ClampPixel(bounds.Left, work.Left, work.Right, width);
            int y = ClampPixel(bounds.Top, work.Top, work.Bottom, height);
            int ClampPixel(double coordinate, double start, double end, int size) =>
                Math.Clamp((int)Math.Round(coordinate * monitor.Scale), (int)start, Math.Max((int)start, (int)end - size));
            const uint noZOrderOrActivation = 0x4 | 0x10;
            if (MonitorFromWindow(hwnd, MonitorDefaultToNearest) != monitor.Handle)
                SetWindowPos(hwnd, 0, x, y, 0, 0, noZOrderOrActivation | 0x1);
            SetWindowPos(hwnd, 0, x, y, width, height, noZOrderOrActivation);
        };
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
