using System.Globalization;
using System.Text.Json;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Media;

namespace ProPig.Habits;

internal sealed record WidgetAccent(string Id, string Label, Color Color, Color Ink);
internal sealed record WidgetAccentVariant(WidgetAccent Preset, IReadOnlyDictionary<string, Color> Colors)
{
    internal ResourceDictionary Overlay(ResourceDictionary palette)
    {
        var result = new ResourceDictionary { MergedDictionaries = { palette } };
        foreach (var (role, color) in Colors)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            result.Add("GeuttunColor" + role, color);
            result.Add("GeuttunBrush" + role, brush);
        }
        return result;
    }
}

internal sealed record WidgetFont(string Name, string Label);

internal static class WidgetAppearance
{
    private sealed record AccentMix(string Target, string Base, double Weight);
    private sealed record AccentTokens(Dictionary<string, WidgetAccent> Catalog, Dictionary<string, string[]> Allowed,
        AccentMix[] Mix, WidgetTheme DefaultTheme);
    private static readonly Lazy<AccentTokens> Tokens = new(ReadAccentTokens);
    private static readonly Lazy<Dictionary<string, FontFamily>> SystemFamilies = new(() => System.Windows.Media.Fonts.SystemFontFamilies
        .Where(family => !family.Source.Contains(',') && !family.Source.StartsWith('@'))
        .DistinctBy(family => family.Source, StringComparer.OrdinalIgnoreCase)
        .ToDictionary(family => family.Source, StringComparer.OrdinalIgnoreCase));
    private static readonly Lazy<WidgetFont[]> FontsOnDevice = new(ReadFonts);

    internal static IReadOnlyList<WidgetFont> Fonts => FontsOnDevice.Value;

    internal static FontFamily Font(FontFamily fallback, string? name) =>
        name != null && SystemFamilies.Value.TryGetValue(name, out var installed) &&
            (FontsOnDevice.IsValueCreated ? Fonts.Any(font => font.Name == installed.Source) : SupportsWidgetText(installed))
            ? new FontFamily(installed.Source + ", " + fallback.Source) : fallback;

    internal static IReadOnlyList<string> CommonAccentIds(WidgetTheme theme) => Tokens.Value.Allowed[WidgetThemes.Id(theme)];

    internal static bool IsKnownAccent(string id) => Tokens.Value.Catalog.ContainsKey(id);
    internal static WidgetTheme DefaultTheme => Tokens.Value.DefaultTheme;

    internal static WidgetAccentVariant[] AccentOptions(WidgetTheme theme, ResourceDictionary palette)
    {
        var tokens = Tokens.Value;
        return CommonAccentIds(theme)
            .Select(id => Variant(tokens.Catalog[id], tokens.Mix, palette)).OfType<WidgetAccentVariant>().ToArray();
    }

    private static WidgetAccentVariant? Variant(WidgetAccent preset, AccentMix[] mix, ResourceDictionary palette)
    {
        var colors = new Dictionary<string, Color>
        {
            ["Accent"] = preset.Color, ["OnAccent"] = preset.Ink, ["ChromeFocusRing"] = preset.Color
        };
        foreach (var rule in mix)
            colors.Add(rule.Target, Mix(preset.Color, (Color)palette["GeuttunColor" + rule.Base], rule.Weight));

        Color Read(string role) => colors.TryGetValue(role, out var color) ? color : (Color)palette["GeuttunColor" + role];
        // Include the WPF surfaces used by its status text, working tabs, titlebar icons and separate focus outlines.
        string[] text = ["Background", "Surface", "SurfaceRaised", "SurfaceSunken", "ChromeWeekdayActive", "ChromeRowSelected"];
        string[] controls = ["ChromeControlFill", "ChromeChoiceSelected", "ChromeRowHover", "ChromeTitleBar",
            "ChromeTitleBarActive", "ChromeTitleBarEditing", "ChromeCheckFill", "ChromeScrollTrack"];
        return Contrast(preset.Color, preset.Ink) >= 4.5 && text.All(role => Contrast(preset.Color, Read(role)) >= 4.5) &&
            Contrast(Read("TextSecondary"), Read("ChromeRowSelected")) >= 4.5 &&
            controls.All(role => Contrast(preset.Color, Read(role)) >= 3) &&
            Enumerable.Range(0, 3).All(stop => Contrast(preset.Color, (Color)palette["GeuttunGlassSurface" + stop]) >= 3)
            ? new(preset, colors) : null;
    }

    internal static double Contrast(Color a, Color b)
    {
        static double Luminance(Color c) => 0.2126 * c.ScR + 0.7152 * c.ScG + 0.0722 * c.ScB;
        var (first, second) = (Luminance(a), Luminance(b));
        return (Math.Max(first, second) + .05) / (Math.Min(first, second) + .05);
    }

    private static Color Mix(Color accent, Color surface, double weight)
    {
        byte Channel(byte foreground, byte background) => (byte)Math.Round(
            foreground * weight + background * (1 - weight), MidpointRounding.AwayFromZero);
        return Color.FromRgb(Channel(accent.R, surface.R), Channel(accent.G, surface.G), Channel(accent.B, surface.B));
    }

    private static AccentTokens ReadAccentTokens()
    {
        using var manifest = ReadResource("Geuttun.Manifest.json");
        using var source = ReadResource("Geuttun.Tokens.json");
        var root = manifest.RootElement;
        var choices = root.GetProperty("accents").EnumerateObject().ToDictionary(item => item.Name, item =>
            new WidgetAccent(item.Name, item.Value.GetProperty("label").GetString()!,
                ParseColor(item.Value.GetProperty("accent")), ParseColor(item.Value.GetProperty("onAccent"))));
        var allowed = root.GetProperty("themes").EnumerateArray().ToDictionary(theme => theme.GetProperty("id").GetString()!,
            theme => theme.GetProperty("accents").EnumerateArray().Select(id => id.GetString()!).ToArray());
        var mix = source.RootElement.GetProperty("accentMix").EnumerateObject().Where(item => item.Value.ValueKind == JsonValueKind.Object)
            .Select(item => new AccentMix(Role(item.Name), Role(item.Value.GetProperty("with").GetString()!),
                item.Value.GetProperty("weight").GetDouble())).ToArray();
        return new(choices, allowed, mix, WidgetThemes.Parse(root.GetProperty("defaultTheme").GetString()) ?? WidgetTheme.NeonGlass);

        static string Role(string path) => string.Concat(path.Split('.').Select(part => char.ToUpperInvariant(part[0]) + part[1..]));
        static Color ParseColor(JsonElement value) => (Color)ColorConverter.ConvertFromString(value.GetString()!)!;
    }

    private static JsonDocument ReadResource(string name)
    {
        using var stream = typeof(WidgetAppearance).Assembly.GetManifestResourceStream(name) ??
            throw new InvalidOperationException($"Missing widget design tokens: {name}.");
        return JsonDocument.Parse(stream);
    }

    private static WidgetFont[] ReadFonts()
    {
        var language = XmlLanguage.GetLanguage(CultureInfo.CurrentUICulture.IetfLanguageTag);
        return SystemFamilies.Value.Values.Where(SupportsWidgetText)
            .Select(family => new WidgetFont(family.Source, family.FamilyNames.TryGetValue(language, out var label) ? label : family.Source))
            .OrderBy(font => font.Label, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    private static bool SupportsWidgetText(FontFamily family) =>
        new Typeface(family, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal).TryGetGlyphTypeface(out var face) &&
        !face.Symbol && "가각한힣 Aa0".All(letter => face.CharacterToGlyphMap.TryGetValue(letter, out var glyph) && glyph != 0);
}
