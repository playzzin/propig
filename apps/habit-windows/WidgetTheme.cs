using System.ComponentModel;
using System.Text.Json;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace ProPig.Habits;

internal enum WidgetTheme { NeonGlass, Calm, Paper, Minimal }

internal static class WidgetThemes
{
    internal static WidgetTheme? Parse(JsonElement? saved) => saved is { ValueKind: JsonValueKind.String } id
        ? Parse(id.GetString()) : null;

    internal static WidgetTheme? Parse(string? id) => id switch
    {
        "neon-glass" => WidgetTheme.NeonGlass,
        "calm" => WidgetTheme.Calm,
        "paper" => WidgetTheme.Paper,
        "minimal" => WidgetTheme.Minimal,
        _ => null
    };

    internal static string Id(WidgetTheme theme) => theme switch
    {
        WidgetTheme.Calm => "calm",
        WidgetTheme.Paper => "paper",
        WidgetTheme.Minimal => "minimal",
        _ => "neon-glass"
    };

    internal static WidgetTheme Resolve(WidgetTheme? local = null, string? deviceId = null, string? accountId = null) =>
        local ?? Parse(deviceId) ?? Parse(accountId) ?? WidgetTheme.NeonGlass;
}

internal sealed record WidgetChromeAppearance(Color Canvas, Color DeviceCanvas, bool IsDark, bool HighContrast = false);

internal sealed record WidgetSystemColors(Color Window, Color WindowText, Color Control, Color Highlight, Color HighlightText)
{
    internal static WidgetSystemColors? Capture() => SystemParameters.HighContrast
        ? new(SystemColors.WindowColor, SystemColors.WindowTextColor, SystemColors.ControlColor,
            SystemColors.HighlightColor, SystemColors.HighlightTextColor)
        : null;
}

internal sealed class WidgetThemeResources
{
    private static readonly (string Alias, string Token)[] HabitBrushes =
    [
        ("HabitMint", "Accent"), ("HabitInk", "OnAccent"), ("HabitText", "Text"),
        ("HabitMuted", "TextSecondary"), ("HabitLine", "Border"), ("HabitWidgetSurface", "Surface"),
        ("HabitControlLine", "BorderStrong"),
        ("HabitChartCpu", "Chart2"), ("HabitChartGpu", "Chart4"), ("HabitChartMemory", "Chart1")
    ];

    private readonly ResourceDictionary resources = new();
    private readonly Dictionary<string, SolidColorBrush> aliasColors = new();
    private readonly Dictionary<WidgetTheme, WidgetAccentVariant[]> accents = new();
    private readonly Application app;
    private WidgetTheme selected;
    private string? selectedAccent, selectedFont;
    private WidgetSystemColors? systemColors;

    internal WidgetThemeResources(Application app, Window? window = null)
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
        (window?.Resources ?? app.Resources).MergedDictionaries.Add(resources);
        SystemParameters.StaticPropertyChanged += SystemParametersChanged;
        SystemEvents.UserPreferenceChanged += UserPreferenceChanged;
        if (window == null) app.Exit += (_, _) => Unsubscribe();
        else window.Closed += (_, _) => Unsubscribe();

        void Unsubscribe()
        {
            SystemParameters.StaticPropertyChanged -= SystemParametersChanged;
            SystemEvents.UserPreferenceChanged -= UserPreferenceChanged;
        }
    }

    internal WidgetTheme CurrentTheme => selected;
    internal IReadOnlyList<WidgetAccentVariant> AccentOptions => accents[selected];
    internal string? EffectiveAccent { get; private set; }

    internal void Apply(WidgetTheme theme, string? accent = null, string? font = null)
    {
        selected = theme;
        selectedAccent = accent;
        selectedFont = font;
        Apply(WidgetSystemColors.Capture());
    }

    private void Apply(WidgetSystemColors? colors)
    {
        systemColors = colors;
        var palette = new ResourceDictionary
        {
            Source = new Uri($"pack://application:,,,/ProPig.Habits;component/Themes/Geuttun.{selected}.xaml")
        };
        if (!accents.TryGetValue(selected, out var options)) accents[selected] = options = WidgetAppearance.AccentOptions(selected, palette);
        var accent = options.FirstOrDefault(option => option.Preset.Id == selectedAccent);
        EffectiveAccent = accent?.Preset.Id;
        var font = WidgetAppearance.Font((FontFamily)palette["GeuttunFontSans"], selectedFont);
        if (colors == null && accent != null) palette = accent.Overlay(palette);
        var isDark = (bool)palette["GeuttunThemeIsDark"];
        var weatherIconBackground = isDark ? Brushes.Transparent : (SolidColorBrush)palette["GeuttunBrushText"];
        var deviceSurface = isDark && colors == null ? (SolidColorBrush)palette["GeuttunBrushChromeDeviceFrame"] :
            (SolidColorBrush)app.FindResource("MiraBoxDefaultSurface");
        var appearance = new WidgetChromeAppearance((Color)palette["GeuttunColorChromeFrameBackground"], deviceSurface.Color, isDark);
        palette.Add("WidgetGlassSurface", Glass(palette, "Surface", new Point(0, 35), BrushMappingMode.Absolute));
        palette.Add("WidgetGlassEdge", Glass(palette, "Edge", new Point(.75, 1)));
        palette.Add("WidgetGlassActiveEdge", Glass(palette, "EdgeActive", new Point(.75, 1)));
        if (colors != null)
        {
            palette = HighContrast(palette, colors);
            var window = colors.Window;
            var luminance = 0.2126 * window.ScR + 0.7152 * window.ScG + 0.0722 * window.ScB;
            weatherIconBackground = luminance > 0.18 ? (SolidColorBrush)palette["GeuttunBrushText"] : Brushes.Transparent;
            appearance = new(window, deviceSurface.Color, false, HighContrast: true);
        }
        AddManagerBrushes(palette, colors);
        // Reuse the launcher glass and button surfaces. Keep the deck's own font, accent and system contrast.
        var launcher = QuickLauncherSkins.Palette(new LauncherAppearance(), isDark, colors != null);
        palette.Add("DeckLauncherPanel", colors == null ? launcher.Panel : (Brush)palette["GeuttunBrushBackground"]);
        palette.Add("DeckLauncherSlot", colors == null ? launcher.Slot : Brushes.Transparent);
        palette.Add("DeckLauncherEdge", colors == null ? launcher.Edge : Brushes.Transparent);
        palette.Add("DeckLauncherHover", launcher.Hover);
        var selectedSurface = launcher.Accent.Clone();
        selectedSurface.Opacity = isDark ? .32 : .16;
        selectedSurface.Freeze();
        palette.Add("DeckLauncherSelected", colors == null ? selectedSurface : (Brush)palette["GeuttunBrushChromeChoiceSelected"]);
        // Keep layout measurements stable when Windows contrast mode restores visible edges.
        palette.Add("WidgetFlatEdge", colors == null ? Brushes.Transparent : (Brush)palette["GeuttunBrushBorderStrong"]);
        palette.Add("WidgetChromeAppearance", appearance);
        palette.Add("GeuttunFontSans", font);
        palette.Add("WidgetDeviceSkinSurface", deviceSurface);
        palette.Add("WidgetWeatherIconBackground", weatherIconBackground);
        if (resources.MergedDictionaries.Count == 0) resources.MergedDictionaries.Add(palette);
        else resources.MergedDictionaries[0] = palette;
        foreach (var (alias, token) in HabitBrushes)
            aliasColors[alias].Color = ((SolidColorBrush)palette["GeuttunBrush" + token]).Color;
    }

    private static void AddManagerBrushes(ResourceDictionary palette, WidgetSystemColors? system)
    {
        Color ColorOf(string role) => ((SolidColorBrush)palette["GeuttunBrush" + role]).Color;
        Color? Shared(string role) => (palette["GeuttunBrushStatus" + role] as SolidColorBrush)?.Color;
        void Add(string name, Color color) => palette.Add("WidgetManager" + name, new SolidColorBrush(color));
        static Color Mix(Color foreground, Color background, double weight)
        {
            byte Blend(byte first, byte second) => (byte)Math.Round(first * weight + second * (1 - weight));
            return Color.FromRgb(Blend(foreground.R, background.R), Blend(foreground.G, background.G), Blend(foreground.B, background.B));
        }

        var canvas = ColorOf("ChromeFrameBackground");
        var selected = ColorOf("ChromeRowSelected");
        if (selected.A < 255) selected = Mix(selected, canvas, selected.A / 255d);
        var surface = ColorOf("Surface");
        var text = ColorOf("Text");
        var secondary = ColorOf("TextSecondary");
        var dark = (bool)palette["GeuttunThemeIsDark"];
        void Chip(string role, Color fallback, bool neutral = false)
        {
            var foreground = system?.WindowText ?? Shared(role) ?? fallback;
            var background = system?.Window ?? Shared(role + "Soft") ?? (neutral ? surface : Mix(fallback, surface, dark ? .16 : .10));
            if (background.A < 255) background = Mix(background, surface, background.A / 255d);
            Add(role + "Text", WidgetAppearance.Contrast(foreground, background) >= 4.5 ? foreground : text);
            Add(role + "Fill", background);
        }

        Chip("Applied", ColorOf("Success"));
        Chip("Pending", ColorOf("Info"));
        // The legacy dark warning can be the user's amber accent. Keep attention distinct on that palette too.
        Chip("Attention", dark ? Color.FromRgb(255, 173, 107) : ColorOf("Warning"));
        Chip("Neutral", secondary, neutral: true);
        Add("StatusOutline", system?.WindowText ?? Colors.Transparent);
        Add("ControlFill", system?.Window ?? Colors.Transparent);
        Add("RowBackground", system?.Window ?? Colors.Transparent);
        Add("Selection", system?.Window ?? selected);
        Add("SelectionMarker", system?.Highlight ?? Colors.Transparent);
        palette.Add("WidgetManagerSelectionGutter", new GridLength(system == null ? 0 : 10));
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
        if (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName == nameof(SystemParameters.HighContrast)) QueueSystemPaletteRefresh();
    }

    private void UserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category is UserPreferenceCategory.Accessibility or UserPreferenceCategory.Color or UserPreferenceCategory.VisualStyle)
            QueueSystemPaletteRefresh();
    }

    private void QueueSystemPaletteRefresh() => app.Dispatcher.BeginInvoke(
        DispatcherPriority.Background, () => UpdateSystemColors(WidgetSystemColors.Capture()));

    internal void UpdateSystemColors(WidgetSystemColors? colors)
    {
        if (systemColors != colors) Apply(colors);
    }

    private static ResourceDictionary HighContrast(ResourceDictionary theme, WidgetSystemColors colors)
    {
        var palette = new ResourceDictionary { MergedDictionaries = { theme } };
        SolidColorBrush Use(Color color, params string[] tokens)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            foreach (var token in tokens) palette.Add("GeuttunBrush" + token, brush);
            return brush;
        }

        var surface = Use(colors.Window, "Background", "Surface", "SurfaceRaised", "SurfaceSunken", "AccentSoft",
            "ChromeTitleBar", "ChromeTitleBarActive", "ChromeTitleBarEditing", "ChromeBrandTile", "ChromeDeviceFrame",
            "ChromeChoiceSelected", "ChromeRowSelected", "ChromeRowHover", "ChromeRecordDone", "ChromeWeekdayActive", "ChromeScrollTrack");
        Use(colors.Control, "ChromeControlFill", "ChromeCheckFill", "ChromeCaptionHover", "ChromeCaptionPressed",
            "ChromeCloseHover", "ChromeProgressTrack");
        var text = Use(colors.WindowText, "Text", "TextSecondary", "TextMuted", "Border", "BorderStrong", "Warning", "Info",
            "ChromeFrameBorder", "ChromeWidgetTitle", "ChromeWidgetMark", "ChromeCaptionGlyph", "ChromeCloseGlyph",
            "ChromeTitleBarDivider", "ChromeTitleSeparator", "ChromeBrandTileBorder", "ChromeToolbarBorder",
            "ChromeScrollThumb", "ChromeScrollThumbHover", "ChromeFocusRing", "Chart1", "Chart2", "Chart4");
        var highlight = Use(colors.Highlight, "Accent", "Success", "ChromeFrameBorderActive", "ChromeListFocus", "ChromeRecordDoneBorder");
        Use(colors.HighlightText, "OnAccent");
        palette.Add("WidgetGlassSurface", surface);
        palette.Add("WidgetGlassEdge", text);
        palette.Add("WidgetGlassActiveEdge", highlight);
        return palette;
    }
}
