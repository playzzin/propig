using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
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

    private static async Task OpenThemeSettings(Window window)
    {
        var back = Visuals<Button>(window).SingleOrDefault(button => button.IsVisible && Equals(button.Content, "내 위젯으로 돌아가기"));
        if (back != null) return;
        var more = Visuals<Button>(window).Single(button => button.IsVisible && Equals(button.Content, "더 보기 ▾"));
        Click(more);
        var item = more.ContextMenu!.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "테마·글꼴 설정…"));
        more.ContextMenu.IsOpen = false;
        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, item));
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        window.UpdateLayout();
    }

    private static void CloseThemeSettings(Window window) => Click(Visuals<Button>(window)
        .Single(button => button.IsVisible && Equals(button.Content, "내 위젯으로 돌아가기")));

    private static async Task<(ComboBox Accent, ComboBox Font)> OpenAppearance(Window window)
    {
        await OpenThemeSettings(window);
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
        var (accent, font) = await OpenAppearance(manager);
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
        var rowStatus = Visuals<TextBlock>(selectedRow).Single(text => text.Text == "✓\u00a0열림");
        var chip = (Border)rowStatus.Parent;

        foreach (var (label, themeId) in new[] { ("네온 글래스", "neon-glass"), ("차분", "calm"), ("미니멀", "minimal"), ("페이퍼", "paper") })
        {
            Click(ThemeChoice(manager, label));
            await Idle();
            var options = controller.ThemeResources.AccentOptions;
            var theme = WidgetThemes.Parse(themeId)!.Value;
            var manifest = WidgetAppearance.CommonAccentIds(theme);
            Check(options.Count >= 2 && options.Select(variant => variant.Preset.Id).SequenceEqual(manifest) &&
                accent.Items.OfType<ComboBoxItem>().Where(item => item.IsEnabled).Select(item => item.Tag as string)
                    .SequenceEqual(new string?[] { null }.Concat(manifest)),
                $"The selectable {themeId} IDs and order must match the shared manifest after checking actual WPF contrast.");
            Check(theme != WidgetTheme.NeonGlass || !manifest.Contains("violet"),
                "Neon Glass must exclude violet because accented text on the selected row is below 4.5:1.");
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
                var rowBackground = ColorOf(Part<Border>(selectedRow, "Row").Background);
                var chipBackground = ColorOf(chip.Background);
                var applied = ColorOf(rowStatus.Foreground);
                var attention = ColorOf((Brush)manager.FindResource("WidgetManagerAttentionText"));
                var location = Visuals<TextBlock>(selectedRow).Single(text => text.Text.StartsWith("주 화면", StringComparison.Ordinal) ||
                    text.Text.StartsWith("보조 모니터", StringComparison.Ordinal));
                Check(WidgetAppearance.Contrast(preset.Color, rowBackground) >= 4.5 &&
                    chipBackground.A == byte.MaxValue && WidgetAppearance.Contrast(applied, chipBackground) >= 4.5 &&
                    WidgetAppearance.Contrast(ColorOf(location.Foreground), rowBackground) >= 4.5,
                    "The selected row must keep the shared accent, open-state and location contrast.");
                Check((manager.TryFindResource("GeuttunBrushStatusApplied") is not Brush shared || ColorOf(shared) == applied) &&
                    (manager.TryFindResource("GeuttunBrushStatusAppliedSoft") is not Brush sharedSoft || ColorOf(sharedSoft) == chipBackground) &&
                    (manager.TryFindResource("GeuttunBrushStatusAttention") is not Brush sharedAttention || ColorOf(sharedAttention) == attention) &&
                    (manager.TryFindResource("GeuttunBrushStatusAttentionSoft") is not Brush sharedAttentionSoft ||
                        ColorOf(sharedAttentionSoft) == ColorOf((Brush)manager.FindResource("WidgetManagerAttentionFill"))) &&
                    WidgetAppearance.Contrast(attention, ColorOf((Brush)manager.FindResource("WidgetManagerAttentionFill"))) >= 4.5 &&
                    applied.G > applied.R && (preset.Id != "amber" || attention != preset.Color),
                    "Generated chips must use fixed semantic colors, including Paper open and attention beside the amber accent.");
                Check(order.SequenceEqual(WindowOrder(handles)) && active == GetActiveWindow() &&
                    bounds == (clock.WidgetBounds, system.WidgetBounds) && nativeBody.LayoutTransform.Value == scale &&
                    system.Topmost && system.WindowState == WindowState.Normal && clock.IsEditingLayout &&
                    handles.SequenceEqual(new[] { Handle(clock), Handle(system), Handle(settings), Handle(mira), Handle(manager) }),
                    "Live appearance must preserve the handles, position, pin, editing, focus and content scale.");
                if (capture && themeId == "paper")
                {
                    CloseThemeSettings(manager);
                    Focus(manager, selectedRow);
                    Capture(manager, profile, "paper-" + preset.Id + "-selected-chip");
                    await OpenThemeSettings(manager);
                }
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
        var selected = ColorOf(done.Background);
        controller.ThemeResources.UpdateSystemColors(new(Colors.Black, Colors.White, Colors.Black, Colors.Yellow, Colors.Black));
        await Idle();
        Check(ColorOf(done.Background) == Colors.Yellow && ColorOf(done.Foreground) == Colors.Black &&
            clock.FontFamily.Source.StartsWith(FixtureFont + ",", StringComparison.OrdinalIgnoreCase),
            "Windows high contrast must override accent colors while retaining the selected font.");
        var width = manager.Width;
        CloseThemeSettings(manager);
        manager.Width = manager.MinWidth;
        manager.UpdateLayout();
        var finish = Visuals<Button>(manager).Single(button => Equals(button.Content, "배치 완료"));
        Focus(manager, finish);
        Check(finish.IsEnabled && finish.IsKeyboardFocused && Part<Border>(finish, "FocusRing").IsVisible &&
            ColorOf(Part<Border>(finish, "FocusRing").BorderBrush) == Colors.White,
            "The layout action must retain a visible high-contrast keyboard focus ring at minimum width.");
        if (capture) Capture(manager, profile, "manager-compact-high-contrast");
        manager.Width = width;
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

    private static async Task CheckExplicitDefaultAccent(Window manager, HabitApp controller, ComboBox accent, string profile)
    {
        var neon = ThemeChoice(manager, "네온 글래스");
        var paper = ThemeChoice(manager, "페이퍼");
        var popup = (IExpandCollapseProvider)new ComboBoxAutomationPeer(accent).GetPattern(PatternInterface.ExpandCollapse);
        var capture = Directory.Exists(Path.Combine(profile, "captures"));
        Click(neon);
        await Idle();
        Focus(manager, accent);
        var defaultItem = (ComboBoxItem)accent.Items[0];
        Check(accent.SelectedItem is ComboBoxItem { IsEnabled: false } &&
            defaultItem.IsEnabled && controller.ThemeResources.EffectiveAccent == null &&
            ColorOf((Brush)manager.FindResource("HabitMint")) == (Color)manager.FindResource("GeuttunColorAccent") &&
            SavedPreferences(profile)["Accent"]?.GetValue<string>() == "plum",
            "Fallback must display the default palette while preserving the stored incompatible accent.");

        popup.Expand();
        await Idle();
        Check(Part<Popup>(accent, "PART_Popup") is { IsOpen: true } && defaultItem.IsVisible && !defaultItem.IsSelected,
            "Opening the accent popup must leave default visible and available as a separate choice.");
        if (capture) Capture(manager, profile, "accent-temporary-fallback");
        popup.Collapse();
        await Idle();
        Check(!accent.IsDropDownOpen && SavedPreferences(profile)["Accent"]?.GetValue<string>() == "plum",
            "Opening and dismissing the popup must preserve the stored accent.");
        Click(paper);
        Check(controller.ThemeResources.EffectiveAccent == "plum" && accent.SelectedItem == Option(accent, "plum"),
            "Returning to a compatible theme before an explicit reset must restore the accent.");

        Click(neon);
        await Idle();
        Focus(manager, accent);
        popup.Expand();
        await Idle();
        Press(Key.Home);
        Check(accent.IsDropDownOpen && SavedPreferences(profile)["Accent"]?.GetValue<string>() == "plum",
            "Navigating to the default in the open popup must wait for confirmation before saving.");
        Press(Key.Enter);
        await WaitForAppearanceSave(profile, "Accent", null);
        Check(!accent.IsDropDownOpen && accent.SelectedIndex == 0 && !SavedPreferences(profile).ContainsKey("Accent"),
            "Explicitly choosing the default from the popup with the keyboard must clear the saved incompatible accent.");
        Click(paper);
        await Idle();
        Check((string)manager.FindResource("GeuttunThemeId") == "paper" && controller.ThemeResources.EffectiveAccent == null &&
            accent.SelectedIndex == 0 && !SavedPreferences(profile).ContainsKey("Accent"),
            "An explicit default must survive returning to the previously compatible theme.");
        if (capture) Capture(manager, profile, "accent-explicit-default");

        void Press(Key key) => accent.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(accent)!, 0, key)
            { RoutedEvent = Keyboard.KeyDownEvent });
        async Task Idle() => await manager.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
    }

    private static async Task WaitForAppearanceSave(string profile, string key, string? value)
    {
        for (var remaining = 80; SavedPreferences(profile)[key]?.GetValue<string>() != value; remaining--)
        {
            Check(remaining > 0, $"The appearance picker did not save {key}={value}.");
            await Task.Delay(25);
        }
    }
}
