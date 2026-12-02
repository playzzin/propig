using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace ProPig.Habits;

internal sealed partial class ProPigWindow
{
    private const int ExtendedStyle = -20, LayeredStyle = 0x80000;
    private const int ImmersiveDarkMode = 20, DwmBorderColor = 34, SystemBackdropType = 38;
    private const uint StyleChanging = 0x007C;
    private const nuint LayeredStyleSubclass = 0x5070;
    private static readonly SubclassProcedure AllowLayeredStyle = (window, message, style, data, _, _) =>
        message == StyleChanging && style == ExtendedStyle ? 0 : DefSubclassProc(window, message, style, data);
    public static readonly DependencyProperty ChromeAppearanceProperty = DependencyProperty.Register(nameof(ChromeAppearance),
        typeof(WidgetChromeAppearance), typeof(ProPigWindow), new PropertyMetadata(
            new WidgetChromeAppearance(Color.FromRgb(12, 24, 27), Color.FromRgb(20, 33, 49), true), (element, _) =>
            {
                var window = (ProPigWindow)element;
                window.ApplyWindowOptions();
                if (window.widgetWeb is { } web) window.ApplyWebPresentation(web);
            }));
    public WidgetChromeAppearance ChromeAppearance
    {
        get => (WidgetChromeAppearance)GetValue(ChromeAppearanceProperty);
        set => SetValue(ChromeAppearanceProperty, value);
    }

    private bool HighContrast => ChromeAppearance.HighContrast || SystemParameters.HighContrast;
    private Color WidgetCanvasColor => HasMiraSkinFrame ? ChromeAppearance.DeviceCanvas :
        SystemParameters.HighContrast && !ChromeAppearance.HighContrast ? SystemColors.WindowColor : ChromeAppearance.Canvas;
    private (int Opacity, WidgetBackdrop Backdrop, bool HighContrast, WidgetChromeAppearance Appearance)? appliedEffect;

    private void ApplyWindowOptions()
    {
        if (presentation?.Window is not { } options) return;
        Topmost = options.AlwaysOnTop;
        if (ShowInTaskbar == options.HideFromTaskbar) ShowInTaskbar = !options.HideFromTaskbar;
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == 0) return;
        var highContrast = HighContrast;
        var opacity = !highContrast && options.OpacityPercent is 70 or 85 ? options.OpacityPercent : 100;
        var style = GetWindowLong(hwnd, ExtendedStyle);
        var isLayered = (style & LayeredStyle) != 0;
        var effect = (opacity, options.Backdrop, highContrast, ChromeAppearance);
        if (appliedEffect == effect && isLayered == (opacity < 100)) return;
        if (opacity == 100 && isLayered)
            SetLayeredStyle(hwnd, style & ~LayeredStyle);
        else if (opacity < 100)
        {
            if (!isLayered) SetLayeredStyle(hwnd, style | LayeredStyle);
            SetLayeredWindowAttributes(hwnd, 0, (byte)Math.Round(255 * opacity / 100d), 2);
        }
        appliedEffect = effect;

        // The widget template draws the rim. Let Windows own the accessible outline in high contrast.
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
        {
            var border = highContrast ? -1 : -2; // DWMWA_COLOR_DEFAULT / DWMWA_COLOR_NONE
            DwmSetWindowAttribute(hwnd, DwmBorderColor, ref border, sizeof(int));
        }

        var material = !highContrast && opacity == 100 && options.Backdrop is WidgetBackdrop.Mica or WidgetBackdrop.Acrylic;
        var backdrop = material ? options.Backdrop == WidgetBackdrop.Mica ? 2 : 3 : 1;
        var visible = false;
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621))
        {
            var dark = !highContrast && (HasMiraSkinFrame || ChromeAppearance.IsDark) ? 1 : 0;
            DwmSetWindowAttribute(hwnd, ImmersiveDarkMode, ref dark, sizeof(int));
            var frame = material ? new FrameMargins(-1, -1, -1, -1) : default;
            visible = DwmSetWindowAttribute(hwnd, SystemBackdropType, ref backdrop, sizeof(int)) == 0 &&
                DwmExtendFrameIntoClientArea(hwnd, ref frame) == 0 && material;
        }
        var tint = WidgetCanvasColor;
        tint.A = HasMiraSkinFrame || ChromeAppearance.IsDark ? (byte)112 : (byte)219;
        SetValue(WidgetBackdropBrushPropertyKey, visible ? new SolidColorBrush(tint) : null);
        SetValue(HasWidgetBackdropPropertyKey, visible);
        if (HwndSource.FromHwnd(hwnd)?.CompositionTarget is { } target)
            target.BackgroundColor = visible ? Colors.Transparent : WidgetCanvasColor;
    }

    private static void SetLayeredStyle(nint window, int style)
    {
        // WPF reserves this style for per-pixel opacity. Allow our single change for whole-window alpha.
        if (!SetWindowSubclass(window, AllowLayeredStyle, LayeredStyleSubclass, 0)) return;
        try { SetWindowLong(window, ExtendedStyle, style); }
        finally { RemoveWindowSubclass(window, AllowLayeredStyle, LayeredStyleSubclass); }
    }

    private static readonly DependencyPropertyKey WidgetBackdropBrushPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(WidgetBackdropBrush), typeof(Brush), typeof(ProPigWindow), new PropertyMetadata(null));
    public static readonly DependencyProperty WidgetBackdropBrushProperty = WidgetBackdropBrushPropertyKey.DependencyProperty;
    public Brush? WidgetBackdropBrush => (Brush?)GetValue(WidgetBackdropBrushProperty);
    private static readonly DependencyPropertyKey HasWidgetBackdropPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(HasWidgetBackdrop), typeof(bool), typeof(ProPigWindow), new PropertyMetadata(false));
    public static readonly DependencyProperty HasWidgetBackdropProperty = HasWidgetBackdropPropertyKey.DependencyProperty;
    public bool HasWidgetBackdrop => (bool)GetValue(HasWidgetBackdropProperty);

    private static bool SnapMovingWidget(nint pointer, IEnumerable<Window> peers, WidgetSnapGuides guides)
    {
        if (pointer == 0) return false;
        var native = Marshal.PtrToStructure<NativeRect>(pointer);
        var work = System.Windows.Forms.Screen.FromRectangle(
            System.Drawing.Rectangle.FromLTRB(native.Left, native.Top, native.Right, native.Bottom)).WorkingArea;
        var snap = WidgetSnap.Calculate(native.Rectangle, new Rect(work.X, work.Y, work.Width, work.Height),
            peers.Select(WidgetScreenBounds));
        guides.Show(snap);
        if (snap.Bounds == native.Rectangle) return false;
        native.Left = (int)snap.Bounds.Left;
        native.Top = (int)snap.Bounds.Top;
        native.Right = (int)snap.Bounds.Right;
        native.Bottom = (int)snap.Bounds.Bottom;
        Marshal.StructureToPtr(native, pointer, false);
        return true;
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct FrameMargins(int Left, int Right, int Top, int Bottom);
    private delegate nint SubclassProcedure(nint window, uint message, nint wParam, nint lParam, nuint id, nuint data);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(nint window, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static extern int SetWindowLong(nint window, int index, int value);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetLayeredWindowAttributes(nint window, uint colorKey, byte alpha, uint flags);

    [DllImport("comctl32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowSubclass(nint window, SubclassProcedure procedure, nuint id, nuint data);

    [DllImport("comctl32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RemoveWindowSubclass(nint window, SubclassProcedure procedure, nuint id);

    [DllImport("comctl32.dll")]
    private static extern nint DefSubclassProc(nint window, uint message, nint wParam, nint lParam);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);

    [DllImport("dwmapi.dll")]
    private static extern int DwmExtendFrameIntoClientArea(nint window, ref FrameMargins margins);
}
