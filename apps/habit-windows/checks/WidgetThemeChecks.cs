using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ProPig.Habits;

internal static partial class WidgetThemeChecks
{
    internal static void Run(string? captures = null)
    {
        var profile = Directory.CreateTempSubdirectory("propig-theme-check-");
        try
        {
            var legacy = JsonSerializer.SerializeToNode(new Choices
            {
                GuestWidgets = ["clock", "system"],
                WeeklyHabits = true,
                DesktopWidgets = new()
                {
                    [DesktopSurface.System] = new()
                    {
                        Width = 360, Height = 410, ScalePercent = 85, HiddenParts = ["disks"],
                        Window = new(AlwaysOnTop: true, LockPosition: true)
                    }
                }
            })!.AsObject();
            legacy.Remove("Theme");
            var path = Path.Combine(profile.FullName, "widget.json");
            File.WriteAllText(path, legacy.ToJsonString());
            var now = DateTimeOffset.UtcNow;
            var day = NativeWeatherForecast.KoreanDay(now);
            var city = NativeWeatherForecast.Cities[0];
            var weather = Directory.CreateDirectory(Path.Combine(profile.FullName, "weather-native-v1"));
            var hours = Enumerable.Range(0, 7).Select(offset => new NativeWeatherForecast.Hour(
                new DateTimeOffset(day.AddDays(offset).ToDateTime(new TimeOnly(12, 0)), TimeSpan.FromHours(9)),
                18 + offset, offset % 2 == 0 ? "partly-cloudy-day" : "rain", 15 + offset * 10)).ToArray();
            File.WriteAllText(Path.Combine(weather.FullName, "weather-" + city.Station + ".json"),
                JsonSerializer.Serialize(new NativeWeatherForecast.Reading(city.Station, now.AddMinutes(-10), hours)));
            var store = new WidgetLayoutStore(profile.FullName, null);
            foreach (var invalid in new JsonNode?[] { "retired-theme", 99, new JsonObject(), null })
            {
                var invalidProfile = Directory.CreateDirectory(Path.Combine(profile.FullName, "invalid-" + Guid.NewGuid()));
                var preferences = legacy.DeepClone();
                preferences["Theme"] = invalid;
                preferences["Accent"] = invalid?.DeepClone();
                preferences["FontFamily"] = invalid?.DeepClone();
                var state = new JsonObject { ["Version"] = 1, ["Preferences"] = preferences, ["Layouts"] = new JsonObject() };
                File.WriteAllText(Path.Combine(invalidProfile.FullName, "widget-state.json"), state.ToJsonString());
                var invalidStore = new WidgetLayoutStore(invalidProfile.FullName, null);
                var choices = invalidStore.Preferences(value => value.Left = 42);
                var rewritten = SavedPreferences(invalidProfile.FullName);
                Check(choices.Theme == null && WidgetThemes.Resolve(choices.Theme) == WidgetTheme.NeonGlass && choices.WeeklyHabits &&
                    choices.GuestWidgets.SetEquals(["clock", "system"]) && rewritten["Left"]!.GetValue<double>() == 42 &&
                    new[] { "Theme", "Accent", "FontFamily" }.All(key =>
                        JsonNode.DeepEquals(rewritten[key], invalid) && (invalid != null || !rewritten.ContainsKey(key))),
                    "Unrelated saves must preserve unrecognized values and omit an inherited theme.");
            }
            Check(WidgetThemes.Resolve(WidgetTheme.NeonGlass, "calm", "paper") == WidgetTheme.NeonGlass &&
                WidgetThemes.Resolve(null, "calm", "paper") == WidgetTheme.Calm &&
                WidgetThemes.Resolve(null, "future", "paper") == WidgetTheme.Paper &&
                WidgetThemes.Resolve(null, null, "invalid") == WidgetTheme.NeonGlass,
                "Theme resolution must prefer valid local, device, account and default values in order.");
            if (captures != null) Directory.CreateDirectory(Path.Combine(profile.FullName, "captures"));
            foreach (var phase in new[] { "switch", "restore", "restore-default-accent", "restore-default" })
                DesktopLayerChecks.RunOnFixtureDesktop($"--widget-theme-isolated {phase} \"{profile.FullName}\"");
            Check(store.Preferences().Theme == null && store.Preferences().WeeklyHabits && !SavedPreferences(profile.FullName).ContainsKey("Theme") &&
                File.ReadAllText(path) == legacy.ToJsonString(), "Saved theme must preserve the imported preferences and original file.");
            if (captures != null)
            {
                Directory.CreateDirectory(captures);
                foreach (var file in Directory.EnumerateFiles(Path.Combine(profile.FullName, "captures")))
                    File.Copy(file, Path.Combine(captures, Path.GetFileName(file)), overwrite: true);
            }
        }
        finally { profile.Delete(recursive: true); }
    }

    internal static void RunIsolated(string phase, string profile)
    {
        if (!DesktopLayerChecks.OnFixtureDesktop() || phase is not ("switch" or "restore" or "restore-default-accent" or "restore-default"))
            throw new InvalidOperationException("The theme fixture requires the isolated desktop launcher.");
        using var offline = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { ExclusiveAddressUse = true };
        offline.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        var proxy = "http://" + offline.LocalEndPoint;
        HttpClient.DefaultProxy = new WebProxy(proxy);
        Environment.SetEnvironmentVariable("WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS", "--disable-background-networking --proxy-server=" + proxy);

        Exception? failure = null;
        var ui = new Thread(() =>
        {
            try
            {
                HabitApp.EnablePerMonitorDpi();
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                app.Resources.MergedDictionaries.Add(new ResourceDictionary
                {
                    Source = new Uri("pack://application:,,,/ProPig.Habits;component/HabitTheme.xaml")
                });
                var controller = new HabitApp(profile, widgetCatalog: LegacyWidgetFixtures.Catalog);
                controller.Attach(app, startup: phase != "switch");
                app.Startup += (_, _) => app.Dispatcher.InvokeAsync(async () =>
                {
                    try { await VerifySession(app, controller, phase, profile); }
                    catch (Exception error) { failure = error; }
                    finally { app.Shutdown(); }
                }, DispatcherPriority.ApplicationIdle);
                app.Run();
            }
            catch (Exception error) { failure = error; }
        });
        ui.SetApartmentState(ApartmentState.STA);
        ui.Start();
        ui.Join();
        if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private static async Task VerifySession(Application app, HabitApp controller, string phase, string profile)
    {
        for (var attempt = 0; !controller.SessionRestored && attempt < 100; attempt++) await Task.Delay(50);
        Check(controller.SessionRestored, "The widget session did not restore offline.");
        var clock = FindWidget(app, "clock");
        var system = FindWidget(app, "system");
        var store = new WidgetLayoutStore(profile, null);
        var placement = store.ReadOrUpdate().Placement("system");
        Check(clock.IsVisible && system.IsVisible && system.IsLayoutLocked && system.Topmost && !clock.Topmost && placement.Width == 360 &&
            placement.ScalePercent == 85 && !placement.IsVisible("disks"), "Legacy layout and options must be restored.");
        if (phase == "restore")
        {
            Check((string)system.FindResource("GeuttunThemeId") == "paper" && !system.ChromeAppearance.IsDark &&
                ColorOf(system.Foreground) == Color.FromRgb(27, 37, 32) && controller.ThemeResources.EffectiveAccent == "plum" &&
                system.FontFamily.Source.StartsWith(FixtureFont + ",", StringComparison.OrdinalIgnoreCase),
                "Paper, the accent and the selected installed font must be active at offline startup.");
            controller.ActivatePanel("main");
            var (accent, font) = await OpenAppearance(app.MainWindow);
            Check(((ComboBoxItem)accent.SelectedItem).Tag as string == "plum" && ((ComboBoxItem)font.SelectedItem).Tag as string == FixtureFont,
                "The reopened manager must display the restored appearance.");
            Console.WriteLine($"PASS saved Paper, Plum accent, {FixtureFont} and placements restored in a fresh offline Windows process.");
            await CheckExplicitDefaultAccent(app.MainWindow, controller, accent, profile);
            return;
        }
        if (phase == "restore-default-accent")
        {
            Check((string)system.FindResource("GeuttunThemeId") == "paper" && controller.ThemeResources.EffectiveAccent == null &&
                !SavedPreferences(profile).ContainsKey("Accent") &&
                system.FontFamily.Source.StartsWith(FixtureFont + ",", StringComparison.OrdinalIgnoreCase),
                "An explicit default accent must survive an offline restart in the original compatible theme.");
            controller.ActivatePanel("main");
            var (accent, font) = await OpenAppearance(app.MainWindow);
            Check(accent.SelectedIndex == 0 && ((ComboBoxItem)font.SelectedItem).Tag as string == FixtureFont,
                "The reopened manager must display the default accent and keep the selected font.");
            font.SelectedIndex = 0;
            var inherit = ThemeChoice(app.MainWindow, "기본값 따르기");
            Click(inherit);
            Check(inherit.IsChecked == true && (string)clock.FindResource("GeuttunThemeId") == "neon-glass" &&
                new[] { "Theme", "Accent", "FontFamily" }.All(key => !SavedPreferences(profile).ContainsKey(key)),
                "Returning to product defaults must clear the explicit values.");
            Console.WriteLine("PASS choosing the default in the WPF accent picker clears the saved incompatible accent across theme changes and an offline restart.");
            return;
        }
        if (phase == "restore-default")
        {
            Check(store.Preferences(value => value.Left = 42).Theme == null &&
                new[] { "Theme", "Accent", "FontFamily" }.All(key => !SavedPreferences(profile).ContainsKey(key)) &&
                controller.ThemeResources.EffectiveAccent == null && !clock.FontFamily.Source.StartsWith(FixtureFont + ",", StringComparison.OrdinalIgnoreCase) &&
                (string)clock.FindResource("GeuttunThemeId") == "neon-glass", "The reset defaults must survive restart and unrelated saves.");
            Console.WriteLine("PASS unset, invalid and inherited themes survive ordinary saves and future theme precedence is deterministic.");
            return;
        }

        var manager = app.MainWindow;
        await OpenThemeSettings(manager);
        Check((string)manager.FindResource("GeuttunThemeId") == "neon-glass" && ThemeChoice(manager, "기본값 따르기").IsChecked == true &&
            store.Preferences(value => value.Left = 24).Theme == null && !SavedPreferences(profile).ContainsKey("Theme"),
            "A legacy offline launch must render Neon Glass without saving an explicit theme.");
        CloseThemeSettings(manager);
        controller.ActivatePanel("settings/clock");
        var settings = app.Windows.OfType<ProPigWindow>().Single(w => w.SurfaceName == "위젯 설정");
        var skin = new MiraBoxSkin();
        skin.UseFamily(MiraBoxFamily.N4);
        var mira = new ProPigWindow("MiraBox N4 fixture", 610, 390, "MiraBox N4") { Content = skin, ShowActivated = false };
        mira.UseWidgetFrame();
        mira.AddWidgetMenu(new WidgetEntry("legacy-n4-fixture", "MiraBox N4", DesktopSurface.MiraBoxN4), () => { }, _ => { }, () => { }, () => { }, _ => { }, () => [], () => { });
        mira.ApplyPresentation(new DesktopWidgetPlacement());
        mira.Show();
        var bounds = (clock.WidgetBounds, system.WidgetBounds);
        var instances = new[] { Handle(clock), Handle(system), Handle(settings), Handle(manager), Handle(mira) };
        var body = Visuals<TextBlock>(system).First(text => text.Text == "네트워크");
        var done = Visuals<Button>(settings).Single(button => Equals(button.Content, "닫기"));
        var edit = Visuals<Button>(manager).Single(button => Equals(button.Content, "배치 편집"));
        var finish = Visuals<Button>(manager).Single(button => Equals(button.Content, "배치 완료"));
        Click(edit);
        Check(clock.IsEditingLayout && system.IsEditingLayout, "The fixture must enter the real placement editor.");
        var search = Visuals<TextBox>(manager).Single(text => text.IsVisible);
        var cities = Visuals<ComboBox>(clock).Single(box => box.IsVisible);
        var row = Visuals<ListBoxItem>(manager).Single(item => item.Tag is WidgetEntry { Id: "system" });
        row.IsSelected = true;
        var tab = Visuals<TabItem>(settings).Single(item => item.IsSelected);
        var check = Visuals<CheckBox>(settings).Single(box => Equals(box.Content, "날짜"));
        Check(check.IsChecked == true, "The settings fixture must display a checked component.");
        var capture = Directory.Exists(Path.Combine(profile, "captures"));
        var themeColors = new HashSet<Color>();
        var glassColors = new HashSet<Color>();
        Focus(settings, done);
        foreach (var (label, id) in new[] { ("차분", "calm"), ("미니멀", "minimal"), ("네온 글래스", "neon-glass"), ("페이퍼", "paper") })
        {
            await OpenThemeSettings(manager);
            Focus(settings, done);
            var choice = ThemeChoice(manager, label);
            var order = WindowOrder(instances);
            var active = GetActiveWindow();
            var focused = Keyboard.FocusedElement;
            Click(choice);
            await app.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            Check(choice.IsChecked == true && (string)choice.FindResource("GeuttunThemeId") == id &&
                SavedPreferences(profile)["Theme"]?.GetValue<string>() == id,
                "The management option must select the requested theme.");
            Check(instances.SequenceEqual(new[] { Handle(clock), Handle(system), Handle(settings), Handle(manager), Handle(mira) }) &&
                bounds == (clock.WidgetBounds, system.WidgetBounds) && clock.IsEditingLayout && system.IsEditingLayout &&
                clock.IsVisible && system.IsVisible && settings.IsVisible, "The existing windows, geometry and editing session must survive.");
            Check(order.SequenceEqual(WindowOrder(instances)) && GetActiveWindow() == active &&
                ReferenceEquals(Keyboard.FocusedElement, focused) && system.Topmost && !clock.Topmost,
                "Switching theme must preserve native z-order, active window, keyboard focus and pinning.");
            var text = ColorOf(manager.Foreground);
            var background = ColorOf(manager.Background);
            var glass = (LinearGradientBrush)Part<Border>(clock, "Frame").Background;
            var bodyColor = ColorOf(body.Foreground);
            var surfaceTitle = Part<TextBlock>(clock, "SurfaceTitle");
            Check(glass.GradientStops[0].Color == (Color)clock.FindResource("GeuttunGlassSurface0") &&
                ColorOf(Part<Border>(clock, "TitleBar").Background) == (Color)clock.FindResource("GeuttunColorChromeTitleBarEditing"),
                $"The open window's glass and edit chrome must follow {id}; found {glass.GradientStops[0].Color} and {Part<Border>(clock, "TitleBar").Background}.");
            var focus = (SolidColorBrush)manager.FindResource("GeuttunBrushChromeFocusRing");
            var selected = ColorOf(Part<Border>(choice, "ChoiceFrame").Background);
            Check(Contrast(text, background) >= 4.5 && Contrast(ColorOf(choice.Foreground), Composite(selected, background)) >= 4.5 &&
                Contrast(ColorOf(done.Foreground), ColorOf(done.Background)) >= 4.5 && Contrast(focus.Color, background) >= 3 &&
                Contrast(bodyColor, glass.GradientStops[2].Color) >= 4.5 &&
                Contrast(ColorOf(surfaceTitle.Foreground), glass.GradientStops[0].Color) >= 4.5,
                "Title, body, selection, actions and focus must be readable in " + id);
            Check(ColorOf(search.Foreground) == text && bodyColor == (Color)system.FindResource("GeuttunColorTextSecondary") &&
                ColorOf(settings.Background) == background && selected != background,
                "The existing management list, system body and settings must update their brushes.");
            Check(themeColors.Add(background) && glassColors.Add(glass.GradientStops[0].Color), "The four palettes must remain visually distinct.");
            var deckBackground = ColorOf(Part<Border>(mira, "Frame").Background);
            Check(deckBackground == mira.ChromeAppearance.DeviceCanvas && Contrast(ColorOf(skin.Foreground), deckBackground) >= 4.5 &&
                ColorOf(Part<Border>(mira, "TitleBar").Background) == ColorOf((Brush)mira.FindResource("GeuttunBrushChromeTitleBar")),
                "The native MiraBox chrome must update while the deck labels stay legible.");
            CheckWeatherIconContrast(clock, glass.GradientStops[2].Color, id);
            if (id == "paper") Check(Contrast(ColorOf(search.BorderBrush), background) >= 3 &&
                Contrast(ColorOf(search.BorderBrush), ColorOf(search.Background)) >= 3,
                "The Paper search field boundary must be distinguishable from both surrounding surfaces.");

            VerifyFocusStates(choice, id);
            if (capture)
            {
                if (id == "paper") Capture(mira, profile, id + "-mira-n4");
                Click(finish);
                clock.UpdateLayout();
                Capture(clock, profile, id + "-clock");
                if (id is "neon-glass" or "calm" or "paper")
                {
                    var size = (manager.Width, manager.Height);
                    manager.Width = manager.MinWidth;
                    manager.Height = 470;
                    Focus(manager, search);
                    Capture(manager, profile, "manager-compact-" + id);
                    manager.Height = manager.MinHeight;
                    var find = Visuals<Button>(row).Single(button => Equals(button.Content, "창 찾기"));
                    Focus(manager, find);
                    Capture(manager, profile, "manager-minimum-" + id);
                    (manager.Width, manager.Height) = size;
                }
                Click(edit);
            }
        }
        Focus(clock, cities);
        cities.IsDropDownOpen = true;
        await app.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        Check(Part<Popup>(cities, "PART_Popup") is { IsOpen: true, Child.IsVisible: true } &&
            cities.ItemContainerGenerator.ContainerFromIndex(0) is ComboBoxItem { IsVisible: true },
            "The themed forecast picker must still expose native ComboBox items.");
        cities.IsDropDownOpen = false;

        var darkContrast = new WidgetSystemColors(Colors.Black, Colors.White, Color.FromRgb(32, 32, 32), Colors.Yellow, Colors.Black);
        var lightContrast = new WidgetSystemColors(Colors.White, Colors.Black, Color.FromRgb(232, 232, 232), Colors.Navy, Colors.White);
        foreach (var (colors, name) in new[] { (darkContrast, "high-contrast-dark"), (lightContrast, "high-contrast-light") })
        {
            controller.ThemeResources.UpdateSystemColors(colors);
            await app.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            Check(ColorOf(Part<Border>(clock, "Frame").Background) == colors.Window && clock.ChromeAppearance.Canvas == colors.Window &&
                ColorOf(search.Foreground) == colors.WindowText && ColorOf(done.Foreground) == colors.HighlightText &&
                ColorOf(done.Background) == colors.Highlight && !clock.HasWidgetBackdrop,
                "The refreshed high-contrast overlay must use the current system palette and a solid surface.");
            var appearance = clock.ChromeAppearance;
            controller.ThemeResources.UpdateSystemColors(colors with { });
            Check(ReferenceEquals(clock.ChromeAppearance, appearance), "Unrelated notifications must not recreate the same palette.");
            CheckWeatherIconContrast(clock, colors.Window, name);
            await VerifyHighContrastRows(colors, name);
            await OpenThemeSettings(manager);
            VerifyFocusStates(ThemeChoice(manager, "페이퍼"), name);
        }
        controller.ThemeResources.UpdateSystemColors(null);
        manager.UpdateLayout();
        Check((string)clock.FindResource("GeuttunThemeId") == "paper" && Part<Border>(clock, "Frame").Background is LinearGradientBrush,
            "Disabling the high-contrast overlay must return to the selected theme.");
        Check(row.IsSelected && Part<Border>(row, "SelectionMarker").ActualWidth == 0 &&
            ColorOf(Part<Border>(row, "Row").Background) != ColorOf(manager.Background),
            "Ordinary theme selection must return to a tinted row without a marker gutter.");
        await CheckAppearance(app, controller, clock, system, settings, mira, skin, done, profile, capture);

        Console.WriteLine("PASS all four themes update the same resident WPF widgets, manager, settings and MiraBox chrome while preserving geometry, pinning, z-order, focus and placement editing.");
        Console.WriteLine("PASS independent high-contrast selection and 2 DIP focus outlines, minimum-size Tab/Enter and scrolling, and Paper input boundaries.");
        Console.WriteLine("PASS rendered forecast uses cloudy and rainy icons that meet the 3:1 pixel contrast check in all four themes and high contrast.");

        void VerifyFocusStates(RadioButton choice, string id)
        {
            var outlines = new (Window Window, Control Control, string Part, string Label)[]
            {
                (manager, choice, "ChoiceFrame", "radio"), (manager, row, "Row", "row"),
                (settings, tab, "TabFrame", "tab"), (settings, check, "Indicator", "check"),
                (settings, done, "Frame", "button")
            };
            foreach (var (window, control, selectionPart, label) in outlines)
            {
                if (label == "radio") Focus(settings, done);
                else Focus(manager, search);
                var ring = Part<Border>(control, "FocusRing");
                var selection = Part<Border>(control, selectionPart);
                var border = ColorOf(selection.BorderBrush);
                Check(!ring.IsVisible, "An unfocused control must not draw a focus ring.");
                Focus(window, control);
                Check(control.IsKeyboardFocused && ring.IsVisible && ring.BorderThickness.Left >= 2 &&
                    ring.Margin.Left != 0 && ColorOf(ring.BorderBrush) == ColorOf((Brush)window.FindResource("GeuttunBrushChromeFocusRing")) &&
                    Contrast(ColorOf(ring.BorderBrush), ColorOf(window.Background)) >= 3 && ColorOf(selection.BorderBrush) == border,
                    $"The focused {label} must add a separate outline in {id} and preserve its selection border.");
                if (capture) Capture(window, profile, id + "-" + label + "-focus");
                if (label == "radio") CloseThemeSettings(manager);
            }
            Check(choice.IsChecked == true && row.IsSelected && tab.IsSelected && check.IsChecked == true,
                "Focusing a selected control must preserve the selection.");
        }

        async Task VerifyHighContrastRows(WidgetSystemColors colors, string name)
        {
            var list = Visuals<ListBox>(manager).Single(box => box.IsVisible);
            var other = list.Items.OfType<ListBoxItem>().Single(item => item.IsVisible && item.Tag is WidgetEntry { Id: "clock" });
            var marker = Part<Border>(row, "SelectionMarker");
            var rowRing = Part<Border>(row, "FocusRing");
            foreach (var item in new[] { row, other })
            {
                var entry = (WidgetEntry)item.Tag;
                var labels = Visuals<TextBlock>(item).ToArray();
                var state = labels.Single(text => text.Text == "✓\u00a0열림");
                var chip = (Border)state.Parent;
                var location = labels.Single(text => text.Text.StartsWith("주 화면", StringComparison.Ordinal) ||
                    text.Text.StartsWith("보조 모니터", StringComparison.Ordinal));
                Check(ColorOf(Part<Border>(item, "Row").Background) == colors.Window &&
                    ColorOf(labels.Single(text => text.Text == entry.Label).Foreground) == colors.WindowText &&
                    ColorOf(location.Foreground) == colors.WindowText && ColorOf(chip.Background) == colors.Window &&
                    ColorOf(chip.BorderBrush) == colors.WindowText && chip.BorderThickness == new Thickness(1) &&
                    ColorOf(state.Foreground) == colors.WindowText,
                    "Each high-contrast row and its chip must use Window and WindowText.");
            }

            Focus(manager, other);
            row.IsSelected = true;
            manager.UpdateLayout();
            Check(other.IsKeyboardFocused && !other.IsSelected && row.IsSelected && !rowRing.IsVisible &&
                marker.IsVisible && !Part<Border>(other, "SelectionMarker").IsVisible,
                "Focusing an unselected row must allow the selection marker and focus ring to stay on separate rows.");
            CheckRowRing(Part<Border>(other, "FocusRing"));
            if (capture) Capture(manager, profile, name + "-separate-focus");
            Focus(manager, row);
            CheckRowRing(rowRing);
            var mark = BoundsIn(marker, row);
            var content = BoundsIn(Part<ContentPresenter>(row, "RowContent"), row);
            var outline = BoundsIn(rowRing, row);
            Check(ColorOf(marker.Background) == colors.Highlight && !marker.IsHitTestVisible && mark.Width == 4 &&
                mark.Right < content.Left && outline.Left + 2 <= mark.Left && outline.Top + 2 <= mark.Top &&
                mark.Bottom <= outline.Bottom - 2,
                "The selection mark must fit in its own gutter clear of the row content and focus outline.");

            var size = (manager.Width, manager.Height);
            manager.Width = manager.MinWidth;
            manager.Height = manager.MinHeight;
            manager.UpdateLayout();
            var last = list.Items.OfType<ListBoxItem>().Last(item => item.IsVisible && item.Tag is WidgetEntry);
            var target = FindWidget(app, ((WidgetEntry)last.Tag).Id);
            target.WindowState = WindowState.Minimized;
            list.ScrollIntoView(last);
            manager.UpdateLayout();
            var find = Visuals<Button>(last).Single(button => Equals(button.Content, "창 찾기"));
            var close = Visuals<Button>(last).Single(button => Equals(button.Content, "닫기"));
            var viewport = Visuals<ScrollContentPresenter>(list).First();
            Focus(manager, find);
            Check(Visuals<ScrollViewer>(list).First().VerticalOffset > 0, "A short manager must scroll to the lower row.");
            CheckButtonFocus(find);
            Check(find.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)), "Tab must move within the visible row.");
            CheckButtonFocus(close);
            Check(close.MoveFocus(new TraversalRequest(FocusNavigationDirection.Previous)), "Shift+Tab must return to Find Window.");
            CheckButtonFocus(find);
            if (capture) Capture(manager, profile, name + "-minimum-find-focus");
            find.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(find)!, 0, Key.Enter)
                { RoutedEvent = Keyboard.KeyDownEvent });
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Check(target.WindowState == WindowState.Normal, "Enter on Find Window must restore the minimized widget window.");
            (manager.Width, manager.Height) = size;
            row.IsSelected = true;
            list.ScrollIntoView(row);
            manager.UpdateLayout();

            void CheckRowRing(Border ring) => Check(ring.IsVisible && ring.BorderThickness == new Thickness(2) &&
                ColorOf(ring.BorderBrush) == colors.WindowText, "Every focused row must use a 2 DIP WindowText outline.");

            void CheckButtonFocus(Button button)
            {
                manager.UpdateLayout();
                var position = BoundsIn(button, viewport);
                Check(button.IsKeyboardFocused && position.Top >= -1 && position.Bottom <= viewport.ActualHeight + 1 &&
                    position.Left >= -1 && position.Right <= viewport.ActualWidth + 1,
                    "The focused action and its outline must be inside the minimum-size list viewport.");
                CheckRowRing(Part<Border>(button, "FocusRing"));
            }
        }

        static Rect BoundsIn(FrameworkElement element, Visual ancestor) =>
            element.TransformToAncestor(ancestor).TransformBounds(new Rect(element.RenderSize));
    }

    private static JsonObject SavedPreferences(string profile) =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(profile, "widget-state.json")))!["Preferences"]!.AsObject();

    private static ProPigWindow FindWidget(Application app, string id) => app.Windows.OfType<ProPigWindow>()
        .Single(window => window.Title == $"그뚠뎃 {WidgetEntry.ById(id)!.WindowName} 위젯");

    private static RadioButton ThemeChoice(Window manager, string label) => Visuals<RadioButton>(manager)
        .Single(button => button.GroupName == "WidgetTheme" && Equals(button.Content, label));

    private static void Click(ButtonBase button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, button));
    private static nint Handle(Window window) => new WindowInteropHelper(window).Handle;

    [DllImport("user32.dll")]
    private static extern nint SetFocus(nint hwnd);

    [DllImport("user32.dll")]
    private static extern nint GetActiveWindow();

    [DllImport("user32.dll")]
    private static extern nint GetWindow(nint hwnd, uint command);

    private static nint[] WindowOrder(nint[] handles) => handles.OrderBy(handle =>
    {
        const uint previousWindow = 3; // GW_HWNDPREV
        var index = 0;
        for (var previous = GetWindow(handle, previousWindow); previous != 0; previous = GetWindow(previous, previousWindow)) index++;
        return index;
    }).ToArray();

    private static void Focus(Window window, Control control)
    {
        SetFocus(Handle(window));
        Keyboard.Focus(control);
        window.UpdateLayout();
    }

    private static IEnumerable<T> Visuals<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T typed) yield return typed;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (var child in Visuals<T>(VisualTreeHelper.GetChild(root, i))) yield return child;
    }

    private static T Part<T>(Control control, string name) => (T)control.Template.FindName(name, control);
    private static Color ColorOf(Brush brush) => ((SolidColorBrush)brush).Color;

    private static void CheckWeatherIconContrast(Window clock, Color windowBackground, string theme)
    {
        var forecast = Visuals<NativeWeatherPanel>(clock).Single();
        var icons = Visuals<Border>(forecast).Where(border => border.Child is Image { Source: BitmapSource }).ToArray();
        Check(icons.Length == 8, "The forecast fixture must display the current conditions and seven days.");
        var artwork = icons.Select(plate => ((BitmapImage)((Image)plate.Child).Source).UriSource.Segments[^1]).ToHashSet();
        Check(artwork.SetEquals(["partly-cloudy-day.png", "rain.png"]), "The forecast must use the cloudy and rainy fixture icons.");
        var forecastBackground = ColorOf((Brush)clock.FindResource("HabitWidgetSurface"));
        foreach (var plate in icons)
        {
            var image = (Image)plate.Child;
            var behind = image.Width == 32 ? windowBackground : forecastBackground;
            var background = plate.Background is SolidColorBrush brush ? Composite(brush.Color, behind) : behind;
            var bitmap = new FormatConvertedBitmap((BitmapSource)image.Source, PixelFormats.Bgra32, null, 0);
            var stride = bitmap.PixelWidth * 4;
            var pixels = new byte[stride * bitmap.PixelHeight];
            bitmap.CopyPixels(pixels, stride, 0);
            int opaque = 0, readable = 0;
            for (var i = 0; i < pixels.Length; i += 4)
            {
                if (pixels[i + 3] < 240) continue;
                opaque++;
                var pixel = Color.FromRgb(pixels[i + 2], pixels[i + 1], pixels[i]);
                if (Contrast(pixel, background) >= 3) readable++;
            }
            Check(opaque > 0 && readable * 2 >= opaque,
                $"At least half of the forecast icon's opaque pixels must reach 3:1 contrast in {theme} ({readable}/{opaque}).");
        }
    }

    private static Color Composite(Color color, Color background)
    {
        byte Mix(byte above, byte below) => (byte)Math.Round((above * color.A + below * (255 - color.A)) / 255d);
        return Color.FromRgb(Mix(color.R, background.R), Mix(color.G, background.G), Mix(color.B, background.B));
    }

    private static double Contrast(Color first, Color second)
    {
        static double Linear(double component) => component <= 0.04045 ? component / 12.92 : Math.Pow((component + 0.055) / 1.055, 2.4);
        static double Luminance(Color color) => 0.2126 * Linear(color.R / 255d) + 0.7152 * Linear(color.G / 255d) + 0.0722 * Linear(color.B / 255d);
        var (light, dark) = (Luminance(first), Luminance(second));
        return (Math.Max(light, dark) + 0.05) / (Math.Min(light, dark) + 0.05);
    }

    private static void Capture(Window window, string profile, string file)
    {
        var visual = (FrameworkElement)VisualTreeHelper.GetChild(window, 0);
        var dpi = VisualTreeHelper.GetDpi(visual);
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(visual.ActualWidth * dpi.DpiScaleX),
            (int)Math.Ceiling(visual.ActualHeight * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(Path.Combine(profile, "captures", file + ".png"));
        encoder.Save(stream);
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
