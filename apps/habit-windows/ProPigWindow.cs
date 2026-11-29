using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace ProPig.Habits;

internal sealed class ProPigWindow : Window
{
    private const double TitleBarHeight = 44;
    private const double WidgetTitleBarHeight = 36;
    private const double ResizeBorder = 8;
    public static Thickness ResizeContentInset { get; } = new(ResizeBorder, 0, ResizeBorder, 14);
    private const uint MonitorDefaultToNearest = 2;
    internal static readonly Uri IconResource = new("pack://application:,,,/ProPig.Habits;component/Assets/ProPig.ico");
    private static readonly BitmapFrame AppIcon = BitmapFrame.Create(IconResource);

    private static readonly DependencyPropertyKey SurfaceNamePropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(SurfaceName), typeof(string), typeof(ProPigWindow), new PropertyMetadata(null));

    public static readonly DependencyProperty SurfaceNameProperty = SurfaceNamePropertyKey.DependencyProperty;
    public string? SurfaceName => (string?)GetValue(SurfaceNameProperty);
    public static readonly RoutedCommand WidgetSettingsCommand = new();
    public static readonly RoutedCommand ToggleWidgetCollapseCommand = new();
    public static readonly RoutedCommand WidgetActionCommand = new();
    public static readonly RoutedCommand ToggleWidgetTopmostCommand = new();
    private static readonly DependencyPropertyKey AllowsWidgetTopmostPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(AllowsWidgetTopmost), typeof(bool), typeof(ProPigWindow), new PropertyMetadata(false));
    public static readonly DependencyProperty AllowsWidgetTopmostProperty = AllowsWidgetTopmostPropertyKey.DependencyProperty;
    public bool AllowsWidgetTopmost => (bool)GetValue(AllowsWidgetTopmostProperty);
    private static readonly DependencyPropertyKey IsDesktopWidgetPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(IsDesktopWidget), typeof(bool), typeof(ProPigWindow), new PropertyMetadata(false));
    public static readonly DependencyProperty IsDesktopWidgetProperty = IsDesktopWidgetPropertyKey.DependencyProperty;
    public bool IsDesktopWidget => (bool)GetValue(IsDesktopWidgetProperty);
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
    private Action? manageWidgets;
    private Action? showSettings;
    private WidgetEntry? widgetEntry;
    private DesktopWidgetPlacement? presentation;
    private WebView2? widgetWeb;
    private string? widgetActionLabel;
    private double expandedHeight, expandedMinHeight;
    private bool expandedMaximized;
    internal Action<DesktopWidgetPlacement>? ApplyNativePresentation { get; set; }
    internal bool UnloadRequested { get; private set; }

    public ProPigWindow(string title, double width, double height, string? surfaceName = null)
    {
        Title = title;
        SetValue(SurfaceNamePropertyKey, surfaceName);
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

    internal void AddWidgetMenu(WidgetEntry entry, Action manage, Action configure, Action movedOrResized)
    {
        widgetEntry = entry;
        manageWidgets = manage;
        showSettings = configure;
        SetValue(HasWidgetSettingsProperty, true);
        CommandBindings.Add(new CommandBinding(WidgetSettingsCommand, (_, _) => configure()));
        CommandBindings.Add(new CommandBinding(ToggleWidgetCollapseCommand, (_, _) => ToggleWidgetCollapse()));
        const int manageId = 0x1F10, closeId = 0x1F20, settingsId = 0x1F30;
        var context = new ContextMenu();
        var settings = new MenuItem { Header = "위젯 설정…", Command = WidgetSettingsCommand, CommandTarget = this };
        var manager = new MenuItem { Header = "위젯 관리…" };
        var close = new MenuItem { Header = "위젯 닫기" };
        manager.Click += (_, _) => manage();
        close.Click += (_, _) => RequestClose();
        context.Items.Add(settings);
        context.Items.Add(manager);
        context.Items.Add(close);
        ContextMenu = context;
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
                AppendMenu(menu, 0, closeId, "위젯 닫기");
            }
            HwndSource.FromHwnd(hwnd)?.AddHook((nint _, int message, nint command, nint position, ref bool handled) =>
            {
                const int wmSysCommand = 0x0112, scClose = 0xF060, wmExitSizeMove = 0x0232;
                if (message == wmExitSizeMove) movedOrResized();
                if (message == wmSysCommand && (command == settingsId || command == manageId || command == closeId || (command & 0xFFF0) == scClose))
                {
                    handled = true;
                    if (command == settingsId) configure();
                    else if (command == manageId) manage();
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
        chrome.CornerRadius = new CornerRadius(16);
    }

    internal void SetWidgetAction(string label, Action action)
    {
        widgetActionLabel = label;
        CommandBindings.Add(new CommandBinding(WidgetActionCommand, (_, _) => action()));
    }

    internal void EnableWidgetTopmost()
    {
        SetValue(AllowsWidgetTopmostPropertyKey, true);
        CommandBindings.Add(new CommandBinding(ToggleWidgetTopmostCommand, (_, _) => Topmost = !Topmost));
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

    internal void FitToMonitorWorkArea()
    {
        var work = MonitorWorkArea();
        var size = new Size(Math.Clamp(Width, MinWidth, Math.Max(MinWidth, work.Width)),
            Math.Clamp(Height, MinHeight, Math.Max(MinHeight, work.Height)));
        SetWidgetSize(size, work);
    }

    private void ToggleWidgetCollapse()
    {
        if (IsWidgetCollapsed)
        {
            var work = MonitorWorkArea();
            expandedHeight = Math.Clamp(expandedHeight, expandedMinHeight, Math.Max(expandedMinHeight, work.Height));
            Top = Math.Clamp(Top, work.Top, Math.Max(work.Top, work.Bottom - expandedHeight));
            Height = expandedHeight;
            MinHeight = expandedMinHeight;
            SetValue(IsWidgetCollapsedPropertyKey, false);
            if (expandedMaximized) WindowState = WindowState.Maximized;
            return;
        }

        expandedMaximized = WindowState == WindowState.Maximized;
        expandedHeight = RestoreBounds.IsEmpty ? ActualHeight : RestoreBounds.Height;
        expandedMinHeight = MinHeight;
        WindowState = WindowState.Normal;
        SetValue(IsWidgetCollapsedPropertyKey, true);
        MinHeight = WidgetTitleBarHeight + 2;
        Height = MinHeight;
    }

    internal void ApplyPresentation(DesktopWidgetPlacement current)
    {
        presentation = current;
        SetValue(WidgetActionLabelPropertyKey, current.IsVisible(WidgetPresentation.Toolbar) ? widgetActionLabel : null);
        ApplyNativePresentation?.Invoke(current);
        if (widgetWeb is { } web) ApplyWebPresentation(web);
    }

    internal static void PrepareWebWidgetSurface(WebView2 view)
    {
        if (GetWindow(view) is ProPigWindow { IsDesktopWidget: true })
            view.DefaultBackgroundColor = System.Drawing.Color.FromArgb(17, 27, 37);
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
            var zoom = WidgetPresentation.ValidScale(presentation.ScalePercent) / 100d;
            if (Math.Abs(web.ZoomFactor - zoom) > 0.0001) web.ZoomFactor = zoom;
            await core.ExecuteScriptAsync(WidgetPresentation.WebScript(widgetEntry, presentation));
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
            foreach (var (label, action) in new (string, Action)[] { ("위젯 설정…", configure), ("위젯 관리…", manage), ("위젯 닫기", host.RequestClose) })
            {
                var item = core.Environment.CreateContextMenuItem(label, null, CoreWebView2ContextMenuItemKind.Command);
                item.CustomItemSelected += (_, _) => host.Dispatcher.InvokeAsync(action);
                request.MenuItems.Add(item);
            }
        };
    }

    [DllImport("user32.dll")]
    private static extern nint GetSystemMenu(nint hwnd, bool revert);

    [DllImport("user32.dll", EntryPoint = "AppendMenuW", CharSet = CharSet.Unicode)]
    private static extern bool AppendMenu(nint menu, uint flags, nuint id, string? label);

    private void UpdateMaximizedPadding()
    {
        var padding = WindowState == WindowState.Maximized ? GetMaximizedPadding() : default;
        if (Padding == padding) return;
        Padding = padding;
        WindowChrome.GetWindowChrome(this).CaptionHeight = (IsDesktopWidget ? WidgetTitleBarHeight : TitleBarHeight) - ResizeBorder + padding.Top;
    }

    internal Rect MonitorWorkArea()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (hwnd == 0 || !GetMonitorInfo(MonitorFromWindow(hwnd, MonitorDefaultToNearest), ref info)) return SystemParameters.WorkArea;
        var work = info.Work;
        var dpi = VisualTreeHelper.GetDpi(this);
        return new Rect(work.Left / dpi.DpiScaleX, work.Top / dpi.DpiScaleY,
            (work.Right - work.Left) / dpi.DpiScaleX, (work.Bottom - work.Top) / dpi.DpiScaleY);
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
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public NativeRect Monitor, Work;
        public uint Flags;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(nint hwnd, out NativeRect bounds);

    [DllImport("user32.dll")]
    private static extern nint MonitorFromWindow(nint hwnd, uint flags);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);
}
