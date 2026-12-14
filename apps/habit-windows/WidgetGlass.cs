using System.Windows;
using System.Windows.Media;

namespace ProPig.Habits;

// A frozen, theme-tinted light layer. The launcher already has a per-pixel WPF surface,
// so don't set an incompatible DWM backdrop or reduce the opacity of its icons and text.
internal static class WidgetGlass
{
    internal static bool TransparencyEnabled()
    {
        if (SystemParameters.HighContrast) return false;
        try
        {
            return Microsoft.Win32.Registry.GetValue(
                @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "EnableTransparency", 1) is not 0;
        }
        catch (Exception error) when (error is UnauthorizedAccessException or System.Security.SecurityException or System.IO.IOException)
        { return false; }
    }

    internal static Brush Panel(Brush surface, Brush accent, bool dark, bool flat, byte opacity = 255)
    {
        if (SystemParameters.HighContrast) return SystemColors.WindowBrush;
        var baseColor = surface switch
        {
            SolidColorBrush solid => solid.Color,
            LinearGradientBrush gradient when gradient.GradientStops.Count > 0 => gradient.GradientStops[^1].Color,
            _ => dark ? Color.FromRgb(16, 29, 33) : Color.FromRgb(246, 249, 250)
        };
        if (flat)
        {
            baseColor.A = 255;
            var opaque = new SolidColorBrush(baseColor);
            opaque.Freeze();
            return opaque;
        }
        var tint = accent is SolidColorBrush ink ? ink.Color : Colors.LightSkyBlue;
        var panel = new LinearGradientBrush { StartPoint = new(0, 0), EndPoint = new(.78, 1) };
        Color Mix(Color target, double weight, int alpha = 0)
        {
            byte Channel(byte a, byte b) => (byte)Math.Round(a + (b - a) * weight);
            return Color.FromArgb((byte)Math.Clamp(opacity + alpha, 0, 255),
                Channel(baseColor.R, target.R), Channel(baseColor.G, target.G), Channel(baseColor.B, target.B));
        }
        panel.GradientStops.Add(new(Mix(tint, dark ? .17 : .105, 14), 0));
        panel.GradientStops.Add(new(Mix(Colors.White, dark ? .045 : .40, 7), .32));
        panel.GradientStops.Add(new(Mix(tint, .012), .68));
        panel.GradientStops.Add(new(Mix(tint, dark ? .055 : .04, 6), 1));
        panel.Freeze();
        return panel;
    }

    internal static Brush Rim(bool dark)
    {
        var edge = new LinearGradientBrush(Color.FromArgb(dark ? (byte)98 : (byte)226, 255, 255, 255),
            Color.FromArgb(dark ? (byte)32 : (byte)55, 119, 144, 162), 62);
        edge.Freeze();
        return edge;
    }
}
