using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ProPig.Habits;

internal static partial class WidgetThemeChecks
{
    internal static string FixtureFont => WidgetAppearance.Fonts.OrderBy(font => font.Name switch
        { "Gulim" => 0, "Batang" => 1, "Malgun Gothic" => 2, _ => 3 }).First().Name;

    private static (ComboBox Accent, ComboBox Font) OpenAppearance(Window window)
    {
        var group = Visuals<Expander>(window).Single(control => Equals(control.Header, "강조색·글꼴"));
        group.IsExpanded = true;
        window.UpdateLayout();
        ComboBox Field(string title) => Visuals<ComboBox>(group).Single(control => AutomationProperties.GetName(control) == title);
        return (Field("강조색"), Field("글꼴"));
    }

    private static ComboBoxItem Option(ComboBox picker, string id) => picker.Items.Cast<ComboBoxItem>()
        .Single(item => string.Equals(item.Tag as string, id, StringComparison.OrdinalIgnoreCase));

    private static async Task CheckAppearance(Application app, HabitApp controller, ProPigWindow clock, ProPigWindow system,
        ProPigWindow settings, ProPigWindow mira, MiraBoxSkin skin, Button done, string profile, bool capture)
    {
        var manager = app.MainWindow;
        var (accent, font) = OpenAppearance(manager);
        var defaultFont = clock.FontFamily.Source;
        var deviceFont = skin.FontFamily.Source;
        var deviceColor = ColorOf(skin.Foreground);
        var title = Part<TextBlock>(clock, "SurfaceTitle");
        var nativeBody = Visuals<LocalPcWidgetView>(system).Single().Content as FrameworkElement;
        var scale = nativeBody!.LayoutTransform.Value;
        Check(scale.M11 == .85 && VisualTreeHelper.GetDpi(system).DpiScaleX > 0, "An existing scaled WPF widget must be active.");
        Check(accent.SelectedIndex == 0 && font.SelectedIndex == 0 &&
            new[] { "Accent", "FontFamily" }.All(key => !SavedPreferences(profile).ContainsKey(key)),
            "A legacy install must display and store the product defaults as inherited values.");
        Check(font.Items.OfType<ComboBoxItem>().All(item => item.Tag as string != "Consolas"),
            "The font picker must exclude Latin-only families.");
        var handles = new[] { Handle(clock), Handle(system), Handle(settings), Handle(mira), Handle(manager) };
        var bounds = (clock.WidgetBounds, system.WidgetBounds);

        Focus(manager, accent);
        Check(accent.IsKeyboardFocused && Part<Border>(accent, "CityFocus").IsVisible &&
            accent.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)) && font.IsKeyboardFocused,
            "Tab navigation must reach both appearance pickers and show their keyboard focus.");
        font.IsDropDownOpen = true;
        await Idle();
        Check(Part<Popup>(font, "PART_Popup") is { IsOpen: true, Child.IsVisible: true }, "The focused font picker must expose its native popup.");
        font.IsDropDownOpen = false;
        if (capture) Capture(manager, profile, "appearance-default");
        Focus(manager, accent);
        var source = PresentationSource.FromVisual(accent)!;
        for (var step = 0; step < 2; step++)
            accent.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, Key.Down) { RoutedEvent = Keyboard.KeyDownEvent });
        Check(accent.SelectedIndex == 2 && !SavedPreferences(profile).ContainsKey("Accent"),
            "Two WPF arrow actions must navigate the closed picker without an intermediate save.");
        await WaitForAppearanceSave(profile, "Accent", (string)((ComboBoxItem)accent.SelectedItem).Tag);
        font.IsDropDownOpen = true;
        font.SelectedItem = Option(font, FixtureFont);
        await Task.Delay(300);
        Check(!SavedPreferences(profile).ContainsKey("FontFamily") && clock.FontFamily.Source == defaultFont,
            "Browsing the open font list must not save or update the live windows.");
        font.IsDropDownOpen = false;
        await WaitForAppearanceSave(profile, "FontFamily", FixtureFont);
        Check(clock.FontFamily.Source == FixtureFont + ", " + defaultFont && title.FontFamily.Source == clock.FontFamily.Source &&
            settings.FontFamily.Source == clock.FontFamily.Source && skin.FontFamily.Source == deviceFont,
            "Installed typography must update existing WPF content and keep the dedicated device font.");
        var glyphs = Glyphs(VisualTreeHelper.GetDrawing(title)).ToArray();
        Check(glyphs.Any(run => run.GlyphTypeface.CharacterToGlyphMap.ContainsKey('시') && run.GlyphIndices.All(index => index != 0)),
            "The selected Korean-capable font must render real Korean glyphs in the widget title.");
        var selectedRow = Visuals<ListBoxItem>(manager).Single(row => row.Tag is WidgetEntry { Id: "system" });
        var rowStatus = Visuals<TextBlock>(selectedRow).Single(text => text.Text == "열림");

        foreach (var (label, themeId) in new[] { ("네온 글래스", "neon-glass"), ("차분", "calm"), ("미니멀", "minimal"), ("페이퍼", "paper") })
        {
            Click(ThemeChoice(manager, label));
            await Idle();
            var options = controller.ThemeResources.AccentOptions;
            var theme = WidgetThemes.Parse(themeId)!.Value;
            Check(options.Count >= 2 && accent.Items.Count == options.Count + 1 &&
                options.Select(variant => variant.Preset.Id).SequenceEqual(WidgetAppearance.CommonAccentIds(theme)),
                "The native choices must match the shared manifest after checking actual WPF contrast.");
            foreach (var variant in options)
            {
                var preset = variant.Preset;
                Focus(settings, done);
                var order = WindowOrder(handles);
                var active = GetActiveWindow();
                accent.SelectedItem = Option(accent, preset.Id);
                await WaitForAppearanceSave(profile, "Accent", preset.Id);
                Check(ColorOf(done.Background) == preset.Color && done.IsKeyboardFocused &&
                    WidgetAppearance.Contrast(preset.Color, ColorOf(done.Foreground)) >= 4.5 &&
                    ColorOf(Part<Border>(done, "FocusRing").BorderBrush) == preset.Color &&
                    WidgetAppearance.Contrast(preset.Color, ColorOf(settings.Background)) >= 3,
                    "The live action, label and focus ring must have sufficient contrast in " + themeId + "/" + preset.Id);
                Check(new[] { accent, font }.All(picker => AutomationProperties.GetLabeledBy(picker) is TextBlock fieldLabel &&
                    WidgetAppearance.Contrast(ColorOf(fieldLabel.Foreground), ColorOf(manager.Background)) >= 4.5),
                    "The appearance field labels must remain readable in " + themeId);
                Check(ColorOf(Part<Border>(clock, "TitleBar").Background) == variant.Colors["ChromeTitleBarEditing"] &&
                    WidgetAppearance.Contrast(preset.Color, variant.Colors["ChromeTitleBarEditing"]) >= 3 &&
                    ColorOf(skin.Foreground) == deviceColor && WidgetAppearance.Contrast(deviceColor, mira.ChromeAppearance.DeviceCanvas) >= 4.5,
                    "Edit titlebar icons and the MiraBox skin must remain legible.");
                Check(WidgetAppearance.Contrast(ColorOf(rowStatus.Foreground), ColorOf(Part<Border>(selectedRow, "Row").Background)) >= 4.5,
                    "The selected row's secondary label must remain readable on the shared accent tint.");
                Check(order.SequenceEqual(WindowOrder(handles)) && active == GetActiveWindow() &&
                    bounds == (clock.WidgetBounds, system.WidgetBounds) && nativeBody.LayoutTransform.Value == scale &&
                    system.Topmost && system.WindowState == WindowState.Normal && clock.IsEditingLayout &&
                    handles.SequenceEqual(new[] { Handle(clock), Handle(system), Handle(settings), Handle(mira), Handle(manager) }),
                    "Live appearance must preserve the handles, position, pin, editing, focus and content scale.");
            }
            if (capture)
            {
                Focus(manager, accent);
                Capture(manager, profile, themeId + "-appearance-after");
                Capture(clock, profile, themeId + "-appearance-clock");
            }
            Console.WriteLine($"PASS {themeId} accent presets: {string.Join(", ", options.Select(variant => variant.Preset.Id))}.");
        }

        accent.SelectedItem = Option(accent, "plum");
        await WaitForAppearanceSave(profile, "Accent", "plum");
        Click(ThemeChoice(manager, "네온 글래스"));
        await Idle();
        Check(controller.ThemeResources.EffectiveAccent == null && SavedPreferences(profile)["Accent"]!.GetValue<string>() == "plum" &&
            ColorOf(done.Background) == (Color)manager.FindResource("GeuttunColorAccent"),
            "An incompatible saved accent must fall back and remain available when its theme returns.");
        Click(ThemeChoice(manager, "페이퍼"));
        await Idle();
        Check(controller.ThemeResources.EffectiveAccent == "plum" && ((ComboBoxItem)accent.SelectedItem).Tag as string == "plum",
            "Returning to a compatible theme must restore the accent automatically.");
        var selected = ColorOf(done.Background);
        controller.ThemeResources.UpdateSystemColors(new(Colors.Black, Colors.White, Colors.Black, Colors.Yellow, Colors.Black));
        await Idle();
        Check(ColorOf(done.Background) == Colors.Yellow && ColorOf(done.Foreground) == Colors.Black &&
            clock.FontFamily.Source.StartsWith(FixtureFont + ",", StringComparison.OrdinalIgnoreCase),
            "Windows high contrast must override accent colors while retaining the selected font.");
        controller.ThemeResources.UpdateSystemColors(null);
        Check(ColorOf(done.Background) == selected, "Leaving high contrast must restore the chosen accent.");

        controller.ThemeResources.Apply(WidgetTheme.Paper, "future-accent", "Unavailable Widget Font Fixture");
        Check(clock.FontFamily.Source == defaultFont && controller.ThemeResources.EffectiveAccent == null,
            "An unavailable font and an unknown accent must use the current theme defaults.");
        controller.ThemeResources.Apply(WidgetTheme.Paper, null, "Consolas");
        Check(clock.FontFamily.Source == defaultFont && title.FontFamily.Source == defaultFont,
            "A saved Latin-only font must resolve to the full default font stack for Korean and Latin text.");
        Console.WriteLine($"PASS shared accent presets, keyboard pickers, Korean glyphs, unsupported and missing font fallback, high contrast and retained 85% scale at {VisualTreeHelper.GetDpi(clock).PixelsPerInchX:0} DPI.");

        async Task Idle() => await app.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);

        static IEnumerable<GlyphRun> Glyphs(Drawing? drawing) => drawing switch
        {
            GlyphRunDrawing glyph => new[] { glyph.GlyphRun },
            DrawingGroup group => group.Children.SelectMany(Glyphs),
            _ => []
        };
    }

    private static async Task WaitForAppearanceSave(string profile, string key, string value)
    {
        for (var remaining = 80; SavedPreferences(profile)[key]?.GetValue<string>() != value; remaining--)
        {
            Check(remaining > 0, $"The appearance picker did not save {key}={value}.");
            await Task.Delay(25);
        }
    }
}
