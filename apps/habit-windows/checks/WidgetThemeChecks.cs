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

internal static class WidgetThemeChecks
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
                        Window = new(LockPosition: true)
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
                var state = new JsonObject { ["Version"] = 1, ["Preferences"] = preferences, ["Layouts"] = new JsonObject() };
                File.WriteAllText(Path.Combine(invalidProfile.FullName, "widget-state.json"), state.ToJsonString());
                var choices = new WidgetLayoutStore(invalidProfile.FullName, null).Preferences();
                Check(choices.Theme == WidgetTheme.NeonGlass && choices.WeeklyHabits && choices.GuestWidgets.SetEquals(["clock", "system"]),
                    "Invalid theme values must fall back without discarding preferences.");
            }
            if (captures != null) Directory.CreateDirectory(Path.Combine(profile.FullName, "captures"));
            foreach (var phase in new[] { "switch", "restore" })
                DesktopLayerChecks.RunOnFixtureDesktop($"--widget-theme-isolated {phase} \"{profile.FullName}\"");
            Check(store.Preferences().Theme == WidgetTheme.Paper && store.Preferences().WeeklyHabits &&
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
        if (!DesktopLayerChecks.OnFixtureDesktop() || phase is not ("switch" or "restore"))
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
                var controller = new HabitApp(profile);
                controller.Attach(app, startup: phase == "restore");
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
        var placement = new WidgetLayoutStore(profile, null).ReadOrUpdate().Placement("system");
        Check(clock.IsVisible && system.IsVisible && system.IsLayoutLocked && placement.Width == 360 &&
            placement.ScalePercent == 85 && !placement.IsVisible("disks"), "Legacy layout and options must be restored.");
        if (phase == "restore")
        {
            Check((string)system.FindResource("GeuttunThemeId") == "paper" && !system.ChromeAppearance.IsDark &&
                ColorOf(system.Foreground) == Color.FromRgb(27, 37, 32), "Paper must be active before offline startup restores the windows.");
            Console.WriteLine("PASS saved Paper theme and existing placements restored in a fresh offline Windows process.");
            return;
        }

        var manager = app.MainWindow;
        Check((string)manager.FindResource("GeuttunThemeId") == "neon-glass", "A legacy offline launch must default to Neon Glass.");
        controller.ActivatePanel("settings/clock");
        var settings = app.Windows.OfType<ProPigWindow>().Single(w => w.SurfaceName == "위젯 설정");
        var bounds = (clock.WidgetBounds, system.WidgetBounds);
        var instances = (Handle(clock), Handle(system), Handle(settings), Handle(manager));
        var body = Visuals<TextBlock>(system).First(text => text.Text == "네트워크");
        var done = Visuals<Button>(settings).Single(button => Equals(button.Content, "닫기"));
        var edit = Visuals<Button>(manager).Single(button => Equals(button.Content, "배치 편집"));
        var finish = Visuals<Button>(manager).Single(button => Equals(button.Content, "배치 완료"));
        Click(edit);
        Check(clock.IsEditingLayout && system.IsEditingLayout, "The fixture must enter the real placement editor.");
        var search = Visuals<TextBox>(manager).Single(text => text.IsVisible);
        var cities = Visuals<ComboBox>(clock).Single(box => box.IsVisible);
        var themeColors = new HashSet<Color>();
        var glassColors = new HashSet<Color>();
        foreach (var (label, id) in new[] { ("차분", "calm"), ("미니멀", "minimal"), ("네온 글래스", "neon-glass"), ("페이퍼", "paper") })
        {
            var choice = Visuals<RadioButton>(manager).Single(button => button.GroupName == "WidgetTheme" && Equals(button.Content, label));
            Click(choice);
            await app.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            Check(choice.IsChecked == true && (string)choice.FindResource("GeuttunThemeId") == id,
                "The management option must select the requested theme.");
            Check(instances == (Handle(clock), Handle(system), Handle(settings), Handle(manager)) &&
                bounds == (clock.WidgetBounds, system.WidgetBounds) && clock.IsEditingLayout && system.IsEditingLayout &&
                clock.IsVisible && system.IsVisible && settings.IsVisible, "The existing windows, geometry and editing session must survive.");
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
            CheckWeatherIconContrast(clock, glass.GradientStops[2].Color, id);

            Focus(settings, done);
            var focusBorder = Part<Border>(done, "FocusRing");
            Check(done.IsKeyboardFocused && focusBorder.IsVisible && ColorOf(focusBorder.BorderBrush) == focus.Color,
                "The focused settings button must draw the current focus ring.");
            if (Directory.Exists(Path.Combine(profile, "captures")))
            {
                Capture(settings, profile, id + "-settings");
                Capture(manager, profile, id + "-manager");
                Click(finish);
                clock.UpdateLayout();
                Capture(clock, profile, id + "-clock");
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

        controller.ThemeResources.Apply(WidgetTheme.Paper, highContrast: true);
        await app.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        Check(ColorOf(Part<Border>(clock, "Frame").Background) == SystemColors.WindowColor &&
            ColorOf(search.Foreground) == SystemColors.WindowTextColor && ColorOf(done.Foreground) == SystemColors.HighlightTextColor &&
            ColorOf(done.Background) == SystemColors.HighlightColor && !clock.HasWidgetBackdrop,
            "The high-contrast overlay must use the Windows palette and a solid surface.");
        CheckWeatherIconContrast(clock, SystemColors.WindowColor, "Windows high contrast");
        controller.ThemeResources.Apply(WidgetTheme.Paper, highContrast: false);
        Check((string)clock.FindResource("GeuttunThemeId") == "paper" && Part<Border>(clock, "Frame").Background is LinearGradientBrush,
            "Disabling the high-contrast overlay must return to the selected theme.");

        Console.WriteLine("PASS all four themes update the same resident WPF widgets, manager and settings while placement editing remains active.");
        Console.WriteLine("PASS generated glass, title/body/selection/button contrast, actual focus outlines and the Windows high-contrast palette.");
        Console.WriteLine("PASS rendered forecast uses cloudy and rainy icons that meet the 3:1 pixel contrast check in all four themes and high contrast.");
    }

    private static ProPigWindow FindWidget(Application app, string id) => app.Windows.OfType<ProPigWindow>()
        .Single(window => window.Title == $"그뚠뎃 {WidgetEntry.ById(id)!.Label} 위젯");

    private static void Click(ButtonBase button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, button));
    private static nint Handle(Window window) => new WindowInteropHelper(window).Handle;

    [DllImport("user32.dll")]
    private static extern nint SetFocus(nint hwnd);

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
        var icons = Visuals<Border>(clock).Where(border => border.Child is Image { Source: BitmapSource })
            .Where(border => ((Image)border.Child).Width is 21 or 32).ToArray();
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
