using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace ProPig.Habits;

internal static class QuickLauncherSkins
{
    internal static readonly (string Id, string Text)[] Themes = [("system", "시스템"), ("light", "밝게"), ("midnight", "어둡게")];
    internal const string DefaultMascot = "geuttun-basic";
    internal static readonly (string Id, string Text)[] Mascots = [(DefaultMascot,"무뚝뚝"), ("geuttun-wave","반가워"),
        ("geuttun-think","생각 중"), ("geuttun-cheer","파이팅"), ("geuttun-rest","쉬는 중"), ("none","숨기기")];
    internal static readonly (string Id, string Text)[] Tints = [("neutral","기본"), ("pink","핑크"),
        ("blue","파랑"), ("green","초록"), ("violet","보라"), ("sand","모래")];

    // Old files and menu selections stay readable without an automatic rewrite.
    internal static string TintId(string value) => value switch { "mint" => "green", "rose" => "pink",
        "amber" => "sand", "sky" => "blue", _ => value };
    internal static bool Valid(LauncherAppearance a) => Themes.Any(x => x.Id == a.Theme) &&
        Mascots.Any(x => x.Id == a.Mascot) && Tints.Any(x => x.Id == TintId(a.Tint));
    internal static Brush Swatch(string id) => Solid(TintId(id) switch { "pink" => 0xf7b8ce, "blue" => 0xa8cdf0,
        "green" => 0xa6dcc0, "violet" => 0xc8b6f0, "sand" => 0xf0d2a0, _ => 0xe6e7ea });
    internal static bool Dark(string theme)
    {
        if (theme != "system") return theme == "midnight";
        try { return Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "AppsUseLightTheme", 1) is int value && value == 0; }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or System.IO.IOException)
        { return SystemColors.WindowColor.R < 128; }
    }

    internal static SolidColorBrush Solid(uint rgb, double opacity = 1)
        => Paint(Color.FromArgb((byte)Math.Round(opacity * 255), (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
    private static SolidColorBrush Paint(Color color) { var b = new SolidColorBrush(color); b.Freeze(); return b; }
    private static Color Hue(double h, double s, double l, double a = 1)
    {
        double Component(double n)
        {
            var k = (n + h / 30) % 12;
            return l - s * Math.Min(l, 1 - l) * Math.Max(-1, Math.Min(1, Math.Min(k - 3, 9 - k)));
        }
        static byte B(double n) => (byte)Math.Round(255 * Math.Clamp(n, 0, 1));
        return Color.FromArgb(B(a), B(Component(0)), B(Component(8)), B(Component(4)));
    }

    internal static QuickLauncherPalette Palette(LauncherAppearance appearance, bool dark, bool contrast)
    {
        if (contrast) return new(SystemColors.WindowBrush, SystemColors.WindowBrush, SystemColors.HighlightBrush,
            SystemColors.WindowTextBrush, SystemColors.WindowTextBrush, SystemColors.WindowTextBrush, SystemColors.WindowTextBrush,
            SystemColors.HighlightBrush, SystemColors.WindowBrush, SystemColors.WindowTextBrush, SystemColors.WindowTextBrush, SystemColors.WindowTextBrush);
        var sheet = dark ? Solid(0x24272f) : Brushes.White;
        var sheetInk = Solid(dark ? 0xeef0f4u : 0x2b2f39u);
        var sheetDim = dark ? Solid(0xeef0f4,.70) : Solid(0x686d77);
        var sheetEdge = dark ? Solid(0xffffff,.14) : Solid(0xdcdee3);
        var hue = TintId(appearance.Tint) switch { "pink" => 340, "blue" => 212, "green" => 152, "violet" => 272, "sand" => 34, _ => -1 };
        if (hue < 0)
        {
            uint tile = dark ? 0xffffffu : 0u, ink = dark ? 0xeef0f4u : 0x1d2027u;
            return new(Solid(dark ? 0x2a2d36u : 0xfcfcfdu, .90), Solid(tile,dark ? .075 : .055), Solid(tile,dark ? .15 : .10),
                Solid(tile,dark ? .16 : .14), Solid(0xffffff, dark ? .09 : .38), Solid(ink), Solid(ink, dark ? .72 : .68),
                Solid(0x3b82f6), sheet, sheetInk, sheetDim, sheetEdge);
        }
        SolidColorBrush Tone(double sat,double light,double alpha=1) => Paint(Hue(hue,sat,light,alpha));
        // Flatten the translucent highlight over the coloured glass while preserving the glass alpha.
        Color Mix(Color under, Color over)
        {
            double v = over.A / 255d, u = under.A / 255d * (1 - v), alpha = v + u;
            byte C(byte x,byte y) => (byte)Math.Round((x*u + y*v)/alpha);
            return Color.FromArgb((byte)Math.Round(alpha*255), C(under.R,over.R), C(under.G,over.G), C(under.B,over.B));
        }
        var glass = Hue(hue,dark ? .10 : .88,dark ? .18 : .90,.95);
        var panel = new LinearGradientBrush { StartPoint = new(.30,0), EndPoint = new(.70,1) };
        panel.GradientStops.Add(new(Mix(glass,Hue(hue,dark ? .60 : .95,dark ? .50 : .80,dark ? .22 : .62)),0));
        panel.GradientStops.Add(new(Mix(glass,Hue(hue,dark ? .45 : .90,dark ? .35 : .90,dark ? .06 : .22)), dark ? .40 : .55));
        panel.GradientStops.Add(new(glass,dark ? .75 : 1)); panel.Freeze();
        return new(panel,Tone(dark ? .60 : .55,dark ? .78 : .28,dark ? .13 : .10),
            Tone(dark ? .65 : .60,dark ? .78 : .30,dark ? .24 : .18),Tone(dark ? .40 : .45,dark ? .80 : .26,dark ? .24 : .22),
            Tone(dark ? .50 : .95,dark ? .90 : .99,dark ? .06 : .60),Tone(dark ? .30 : .48,dark ? .94 : .21),
            Tone(dark ? .25 : .35,dark ? .90 : .25,dark ? .72 : .74),Tone(dark ? .75 : .72,dark ? .68 : .44),
            sheet,sheetInk,sheetDim,sheetEdge);
    }
}
internal sealed record QuickLauncherPalette(Brush Panel, Brush Slot, Brush Hover, Brush Edge, Brush Ring,
    Brush Ink, Brush Dim, Brush Accent, Brush Sheet, Brush SheetInk, Brush SheetDim, Brush SheetEdge);
