using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace ProPig.Habits;

[JsonConverter(typeof(WidgetThemeConverter))]
internal enum WidgetTheme { NeonGlass, Calm, Paper, Minimal }

internal sealed class WidgetThemeConverter : JsonConverter<WidgetTheme>
{
    public override WidgetTheme Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String)
            return reader.GetString() switch
            {
                "calm" => WidgetTheme.Calm,
                "paper" => WidgetTheme.Paper,
                "minimal" => WidgetTheme.Minimal,
                _ => WidgetTheme.NeonGlass
            };
        reader.Skip();
        return WidgetTheme.NeonGlass;
    }

    public override void Write(Utf8JsonWriter writer, WidgetTheme theme, JsonSerializerOptions options) =>
        writer.WriteStringValue(theme switch
        {
            WidgetTheme.Calm => "calm",
            WidgetTheme.Paper => "paper",
            WidgetTheme.Minimal => "minimal",
            _ => "neon-glass"
        });
}

internal sealed record WidgetChromeAppearance(Color Canvas, Color DeviceCanvas, bool IsDark, bool HighContrast = false);

internal sealed class WidgetThemeResources
{
    private static readonly (string Alias, string Token)[] HabitBrushes =
    [
        ("HabitMint", "Accent"), ("HabitInk", "OnAccent"), ("HabitText", "Text"),
        ("HabitMuted", "TextSecondary"), ("HabitLine", "Border"), ("HabitWidgetSurface", "Surface"),
        ("HabitChartCpu", "Chart2"), ("HabitChartGpu", "Chart4"), ("HabitChartMemory", "Chart1")
    ];

    private readonly ResourceDictionary resources = new();
    private readonly Dictionary<string, SolidColorBrush> aliasColors = new();
    private readonly Application app;
    private WidgetTheme selected;

    internal WidgetThemeResources(Application app)
    {
        this.app = app;
        foreach (var (alias, _) in HabitBrushes)
        {
            // Code-built controls already hold these shared brushes. A binding keeps
            // each brush live when WPF shares resources between sealed templates.
            var colors = new SolidColorBrush();
            var brush = new SolidColorBrush();
            BindingOperations.SetBinding(brush, SolidColorBrush.ColorProperty,
                new Binding(nameof(SolidColorBrush.Color)) { Source = colors, Mode = BindingMode.OneWay });
            aliasColors.Add(alias, colors);
            resources.Add(alias, brush);
        }
        Apply(WidgetTheme.NeonGlass);
        app.Resources.MergedDictionaries.Add(resources);
        SystemParameters.StaticPropertyChanged += SystemParametersChanged;
        app.Exit += (_, _) => SystemParameters.StaticPropertyChanged -= SystemParametersChanged;
    }

    internal void Apply(WidgetTheme theme) => Apply(theme, SystemParameters.HighContrast);

    internal void Apply(WidgetTheme theme, bool highContrast)
    {
        selected = theme;
        var palette = new ResourceDictionary
        {
            Source = new Uri($"pack://application:,,,/ProPig.Habits;component/Themes/Geuttun.{theme}.xaml")
        };
        var isDark = (bool)palette["GeuttunThemeIsDark"];
        var weatherIconBackground = isDark ? Brushes.Transparent : (SolidColorBrush)palette["GeuttunBrushText"];
        var deviceSurface = isDark && !highContrast ? (SolidColorBrush)palette["GeuttunBrushChromeDeviceFrame"] :
            (SolidColorBrush)app.FindResource("MiraBoxDefaultSurface");
        var appearance = new WidgetChromeAppearance((Color)palette["GeuttunColorChromeFrameBackground"], deviceSurface.Color, isDark);
        palette.Add("WidgetGlassSurface", Glass(palette, "Surface", new Point(0, 35), BrushMappingMode.Absolute));
        palette.Add("WidgetGlassEdge", Glass(palette, "Edge", new Point(.75, 1)));
        palette.Add("WidgetGlassActiveEdge", Glass(palette, "EdgeActive", new Point(.75, 1)));
        if (highContrast)
        {
            palette = HighContrast(palette);
            var window = SystemColors.WindowColor;
            var luminance = 0.2126 * window.ScR + 0.7152 * window.ScG + 0.0722 * window.ScB;
            weatherIconBackground = luminance > 0.18 ? SystemColors.WindowTextBrush : Brushes.Transparent;
            appearance = new(window, deviceSurface.Color, false, HighContrast: true);
        }
        palette.Add("WidgetChromeAppearance", appearance);
        palette.Add("WidgetDeviceSkinSurface", deviceSurface);
        palette.Add("WidgetWeatherIconBackground", weatherIconBackground);
        if (resources.MergedDictionaries.Count == 0) resources.MergedDictionaries.Add(palette);
        else resources.MergedDictionaries[0] = palette;
        foreach (var (alias, token) in HabitBrushes)
            aliasColors[alias].Color = ((SolidColorBrush)palette["GeuttunBrush" + token]).Color;
    }

    private static LinearGradientBrush Glass(ResourceDictionary palette, string part, Point end,
        BrushMappingMode mapping = BrushMappingMode.RelativeToBoundingBox)
    {
        var brush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = end, MappingMode = mapping };
        var key = "GeuttunGlass" + part;
        for (var stop = 0; stop < 3; stop++)
            brush.GradientStops.Add(new GradientStop((Color)palette[key + stop], (double)palette[key + "Stop" + stop]));
        brush.Freeze();
        return brush;
    }

    private void SystemParametersChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName == nameof(SystemParameters.HighContrast) ||
            SystemParameters.HighContrast)
            app.Dispatcher.BeginInvoke(() => Apply(selected));
    }

    private static ResourceDictionary HighContrast(ResourceDictionary theme)
    {
        var palette = new ResourceDictionary { MergedDictionaries = { theme } };
        void Use(SolidColorBrush brush, params string[] tokens)
        {
            foreach (var token in tokens) palette.Add("GeuttunBrush" + token, brush);
        }

        Use(SystemColors.WindowBrush, "Background", "Surface", "SurfaceRaised", "SurfaceSunken", "AccentSoft",
            "ChromeTitleBar", "ChromeTitleBarActive", "ChromeTitleBarEditing", "ChromeBrandTile", "ChromeDeviceFrame",
            "ChromeChoiceSelected", "ChromeRowSelected", "ChromeRecordDone", "ChromeWeekdayActive", "ChromeScrollTrack");
        Use(SystemColors.ControlBrush, "ChromeControlFill", "ChromeCheckFill", "ChromeCaptionHover", "ChromeCaptionPressed",
            "ChromeCloseHover", "ChromeRowHover", "ChromeProgressTrack");
        Use(SystemColors.WindowTextBrush, "Text", "TextSecondary", "TextMuted", "Border", "BorderStrong", "Warning", "Info",
            "ChromeFrameBorder", "ChromeWidgetTitle", "ChromeWidgetMark", "ChromeCaptionGlyph", "ChromeCloseGlyph",
            "ChromeTitleBarDivider", "ChromeTitleSeparator", "ChromeBrandTileBorder", "ChromeToolbarBorder",
            "ChromeScrollThumb", "ChromeScrollThumbHover", "ChromeFocusRing", "Chart1", "Chart2", "Chart4");
        Use(SystemColors.HighlightBrush, "Accent", "Success", "ChromeFrameBorderActive", "ChromeListFocus", "ChromeRecordDoneBorder");
        Use(SystemColors.HighlightTextBrush, "OnAccent");
        palette.Add("WidgetGlassSurface", SystemColors.WindowBrush);
        palette.Add("WidgetGlassEdge", SystemColors.WindowTextBrush);
        palette.Add("WidgetGlassActiveEdge", SystemColors.HighlightBrush);
        return palette;
    }
}
