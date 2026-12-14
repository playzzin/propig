using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace ProPig.Habits;

internal sealed partial class ProPigWindow
{
    private const int ExtendedStyle = -20, LayeredStyle = 0x80000, TransparentStyle = 0x20;
    private const int PointerStyleMask = LayeredStyle | TransparentStyle;
    private const int ImmersiveDarkMode = 20, DwmBorderColor = 34, SystemBackdropType = 38;
    private const uint StyleChanging = 0x007C, NonClientDestroy = 0x0082;
    private const nuint LayeredStyleSubclass = 0x5070;
    private SubclassProcedure? widgetStyleSubclass;
    private int widgetPointerStyle;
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
    private (int Opacity, WidgetBackdrop Backdrop, bool ClickThrough, bool HighContrast, WidgetChromeAppearance Appearance, bool Glass)? appliedEffect;
    private bool pointerOverWidget, menuActive;
    public static readonly DependencyProperty IsWidgetIdleProperty = DependencyProperty.Register(nameof(IsWidgetIdle),
        typeof(bool),typeof(ProPigWindow),new PropertyMetadata(false));
    public bool IsWidgetIdle => (bool)GetValue(IsWidgetIdleProperty);
    internal void SetWidgetMenuActive(bool active)
    {
        if (menuActive == active) return;
        menuActive=active;
        if (presentation?.Window is { DimWhenIdle:true } or { ClearWhenActive:true }) ApplyWindowOptions();
    }
    internal bool TracksHover => presentation?.Window is { DimOnHover:true } or { DimWhenIdle:true } && IsVisible &&
        WindowState != WindowState.Minimized && !IsEditingLayout && !HighContrast && !ClearForInteraction;
    private bool ClearForInteraction => (IsActive || menuActive) && presentation?.Window.ClearWhenActive == true && !PassesPointerInput;
    internal bool PassesPointerInput => presentation?.Window.ClickThrough == true && !IsEditingLayout && !SummonTopmost;
    internal event Action<ProPigWindow>? HoverTrackingChanged;

    internal void SetHoverDim(bool value)
    {
        if (pointerOverWidget == value) return;
        pointerOverWidget = value;
        ApplyWindowOptions();
    }

    private void ResetHoverEffect()
    {
        pointerOverWidget = false;
        ApplyWindowOptions();
    }

    private bool summonTopmost, topmostBeforeSummon;

    // A summoned XL stays above other windows for the visit only. The saved Always on Top option is
    // reapplied when the visit ends, including a change the user made during it.
    internal bool SummonTopmost
    {
        get => summonTopmost;
        set
        {
            if (summonTopmost == value) return;
            if (value) topmostBeforeSummon = Topmost;
            summonTopmost = value;
            if (presentation?.Window == null) Topmost = value || topmostBeforeSummon;
            else ApplyWindowOptions();
        }
    }

    private void ApplyWindowOptions()
    {
        if (presentation?.Window is not { } options) { if (summonTopmost) Topmost = true; return; }
        Topmost = options.AlwaysOnTop || summonTopmost;
        if (ShowInTaskbar == options.HideFromTaskbar) ShowInTaskbar = !options.HideFromTaskbar;
        if (!TracksHover) pointerOverWidget = false;
        bool idle = options.DimWhenIdle && !pointerOverWidget && !IsMouseOver && !IsActive && !menuActive &&
            !IsEditingLayout && !HighContrast && IsVisible && WindowState != WindowState.Minimized;
        if (IsWidgetIdle != idle) SetValue(IsWidgetIdleProperty,idle);
        HoverTrackingChanged?.Invoke(this);
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == 0) return;
        var highContrast = HighContrast;
        var baseOpacity = highContrast || ClearForInteraction ? 100 : Math.Clamp(options.OpacityPercent, 10, 100);
        var opacity = idle ? Math.Min(baseOpacity,Math.Max(20,baseOpacity * 45 / 100)) :
            pointerOverWidget && options.DimOnHover ? baseOpacity * 65 / 100 : baseOpacity;
        var clickThrough = PassesPointerInput;
        var layered = clickThrough || opacity < 100;
        var style = GetWindowLong(hwnd, ExtendedStyle);
        if (HasLauncherDock)
        {
            // WPF owns per-pixel alpha for the rounded dock. A global layered alpha would
            // disable its next UpdateLayeredWindow frame. Keep hit-through as an independent option.
            var desired = LayeredStyle | (clickThrough ? TransparentStyle : 0);
            if ((style & PointerStyleMask) != desired) SetWidgetPointerStyle(hwnd, style, desired);
            Opacity = opacity / 100d;
            return;
        }
        var desiredStyle = (layered ? LayeredStyle : 0) | (clickThrough ? TransparentStyle : 0);
        var effect = (opacity, options.Backdrop, clickThrough, highContrast, ChromeAppearance, UseGlass);
        if (appliedEffect == effect && (style & PointerStyleMask) == desiredStyle) return;
        SetWidgetPointerStyle(hwnd, style, desiredStyle);
        appliedEffect = !layered || SetLayeredWindowAttributes(hwnd, 0, (byte)Math.Round(255 * opacity / 100d), 2) ? effect : null;

        // The widget template draws the rim. Let Windows own the accessible outline in high contrast.
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
        {
            var border = highContrast ? -1 : -2; // DWMWA_COLOR_DEFAULT / DWMWA_COLOR_NONE
            DwmSetWindowAttribute(hwnd, DwmBorderColor, ref border, sizeof(int));
        }

        // Mica is the Windows 11 long-lived backdrop. Respect explicit material choices,
        // opacity, click-through, contrast and the OS fallback when composition is unavailable.
        var preferred = HasXlFrame && UseGlass && options.Backdrop == WidgetBackdrop.Solid
            ? WidgetBackdrop.Mica : options.Backdrop;
        var material = !highContrast && !layered && preferred is WidgetBackdrop.Mica or WidgetBackdrop.Acrylic;
        var backdrop = material ? preferred == WidgetBackdrop.Mica ? 2 : 3 : 1;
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
        if (HasXlFrame && UseGlass && options.Backdrop == WidgetBackdrop.Solid)
            tint.A = ChromeAppearance.IsDark ? (byte)188 : (byte)221;
        var backdropChanged = HasWidgetBackdrop != visible;
        Brush? fill = visible ? new SolidColorBrush(tint) : null;
        if (visible && HasXlFrame && UseGlass && TryFindResource("HabitMint") is Brush accent)
            fill = WidgetGlass.Panel(fill!, accent, ChromeAppearance.IsDark, false, tint.A);
        SetValue(WidgetBackdropBrushPropertyKey, fill);
        SetValue(HasWidgetBackdropPropertyKey, visible);
        if (HwndSource.FromHwnd(hwnd)?.CompositionTarget is { } target)
            target.BackgroundColor = visible ? Colors.Transparent : WidgetCanvasColor;
        if (backdropChanged && widgetWeb is { } web) ApplyWebPresentation(web);
    }

    private void SetWidgetPointerStyle(nint window, int style, int desired)
    {
        // WPF clears the layered bit when it refreshes its render target (show, resize, monitor change).
        // Preserve just our two bits after WPF processes WM_STYLECHANGING.
        if (desired != 0 && widgetStyleSubclass == null)
        {
            widgetStyleSubclass = PreserveWidgetPointerStyle;
            if (!SetWindowSubclass(window, widgetStyleSubclass, LayeredStyleSubclass, 0))
            {
                widgetStyleSubclass = null;
                return;
            }
        }
        widgetPointerStyle = desired;
        if ((style & PointerStyleMask) != desired) SetWindowLong(window, ExtendedStyle, (style & ~PointerStyleMask) | desired);
        if (desired == 0) RemoveWidgetStyleSubclass(window);
    }

    private nint PreserveWidgetPointerStyle(nint window, uint message, nint style, nint data, nuint id, nuint context)
    {
        if (message == NonClientDestroy) RemoveWidgetStyleSubclass(window);
        var result = DefSubclassProc(window, message, style, data);
        if (message == StyleChanging && style == ExtendedStyle && data != 0)
        {
            const int newStyleOffset = sizeof(int); // STYLESTRUCT.styleNew
            var proposed = Marshal.ReadInt32(data, newStyleOffset);
            Marshal.WriteInt32(data, newStyleOffset, (proposed & ~PointerStyleMask) | widgetPointerStyle);
        }
        return result;
    }

    private void RemoveWidgetStyleSubclass(nint window)
    {
        if (widgetStyleSubclass == null) return;
        RemoveWindowSubclass(window, widgetStyleSubclass, LayeredStyleSubclass);
        widgetStyleSubclass = null;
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
