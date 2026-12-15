using System.Globalization;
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

internal static class NativeInformationChecks
{
    internal static bool TryRun(string[] args)
    {
        if (args is ["--native-information"]) Run();
        else if (args is ["--native-information-child"]) DesktopLayerChecks.RunSta(Check);
        else return false;
        return true;
    }

    internal static void Run() => DesktopLayerChecks.RunOnFixtureDesktop("--native-information-child");
    private static void Require(bool condition, string reason) { if (!condition) throw new InvalidOperationException(reason); }
    private static IEnumerable<T> Tree<T>(DependencyObject root) where T : FrameworkElement
    {
        if (root is T element) yield return element;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (var child in Tree<T>(VisualTreeHelper.GetChild(root, i))) yield return child;
    }
    private static T ById<T>(DependencyObject root, string id) where T : FrameworkElement =>
        Tree<T>(root).Single(element => AutomationProperties.GetAutomationId(element) == id);
    private static void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
    private static void Click(Button button)
    {
        var peer = UIElementAutomationPeer.CreatePeerForElement(button)!;
        ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)!).Invoke();
        Pump();
    }
    private static void KeyPress(Button button, Key key)
    {
        var source = PresentationSource.FromVisual(button)!;
        button.Focus();
        foreach (var route in new[] { Keyboard.KeyDownEvent, Keyboard.KeyUpEvent })
            button.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, key) { RoutedEvent = route });
        Pump();
    }

    private static void Check()
    {
        if (!DesktopLayerChecks.OnFixtureDesktop()) throw new InvalidOperationException("Private desktop required.");
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new() { Source = new Uri("pack://application:,,,/ProPig.Habits;component/HabitTheme.xaml") });
        _ = new WidgetThemeResources(app);
        var folder = Directory.CreateTempSubdirectory("propig-info-widget-");
        var win = new Window { Width = 282, Height = 555, ShowInTaskbar = false, Title = "Synthetic native information fixture" };
        try
        {
            win.Show();
            CheckForecast(win, folder.FullName);
            CheckSystem(win);
            CheckUsage(win);
        }
        finally
        {
            win.Close(); app.Shutdown();
            if (folder.Parent?.FullName == Path.TrimEndingDirectorySeparator(Path.GetTempPath()) &&
                folder.Name.StartsWith("propig-info-widget-", StringComparison.Ordinal) && !folder.Attributes.HasFlag(FileAttributes.ReparsePoint))
                folder.Delete(true);
        }
    }

    private static void CheckForecast(Window win, string folder)
    {
        using var weather = new NativeWeatherPanel(folder, null);
        win.Content = weather;
        var now = DateTimeOffset.UtcNow;
        var today = NativeWeatherForecast.KoreanDay(now);
        var noon = new DateTimeOffset(today.ToDateTime(new TimeOnly(12, 0)), TimeSpan.FromHours(9));
        var hours = Enumerable.Range(0, 7).SelectMany(i => new[] {
            new NativeWeatherForecast.Hour(noon.AddDays(i).AddHours(-4), 5+i, "cloudy", null),
            new NativeWeatherForecast.Hour(noon.AddDays(i), 13+i, "rain", i==5 ? null : 40+i)
        }).ToArray();
        var reading = new NativeWeatherForecast.Reading(weather.CurrentCity.Station, now.AddMinutes(-5), hours);
        Require(weather.AcceptReading(reading), "First station receipt must appear.");
        win.UpdateLayout(); Pump();
        var week = Tree<UniformGrid>(weather).Single(grid => AutomationProperties.GetName(grid) == "7일 예보");
        var buttons = Tree<Button>(week).Where(b => AutomationProperties.GetAutomationId(b).StartsWith("WeatherForecastDay-")).ToArray();
        Require(week.Rows == 1 && week.Columns == 7 && buttons.Length == 7 && buttons.All(b => b.Focusable && b.IsTabStop && b.ActualWidth > 23),
            "Seven keyboard-accessible days stay in one visible row of the narrow native window.");
        var day = buttons[2]; string id = AutomationProperties.GetAutomationId(day);
        Require(id == "WeatherForecastDay-" + today.AddDays(2).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), "Buttons use KST calendar dates.");
        var detail = ById<Border>(weather, "WeatherForecastDetail");
        var text = ById<TextBlock>(weather, "WeatherForecastDetailText");
        Require(!detail.IsVisible, "Weather details start collapsed.");
        GeuttunDeckEditorFlowChecks.Capture(weather, "weekly-strip.png");
        Click(day);
        Require(detail.IsVisible && text.Text.Contains("오후 12시") && text.Text.Contains("15°") && text.Text.Contains("42%") &&
            AutomationProperties.GetHelpText(day).Contains("최저 7°"), "The chosen date shows its own peak hour, temperature and rain.");
        var changed = hours.Select(h => h.Time == noon.AddDays(2) ? h with { Rain = 80, Temperature = 19 } : h).ToArray();
        Require(weather.AcceptReading(reading with { FetchedAt = now, Hours = changed }) && text.Text.Contains("80%") && text.Text.Contains("19°") &&
            ReferenceEquals(day, ById<Button>(weather, id)) && !weather.AcceptReading(reading), "Newer receipts update the open day without replacing the button; older ones are ignored.");
        Require(!weather.AcceptReading(reading with { Station = "other", FetchedAt = now.AddSeconds(1) }) &&
            ById<TextBlock>(weather, "WeatherLastReceipt").Text.Contains("마지막 갱신"), "Only the selected station contributes its receipt.");
        KeyPress(day, Key.Space);
        Require(!detail.IsVisible, "Space toggles the open date closed.");
        KeyPress(buttons[5], Key.Enter);
        Require(detail.IsVisible && text.Text.Contains("강수확률 자료 없음"), "Enter opens the chosen day and missing rain is never shown as zero.");
        var few = reading with { FetchedAt = now.AddSeconds(1), Hours = [hours[0]] };
        weather.AcceptReading(few);
        Require(text.Text.Contains("예보 자료가 없습니다"), "A skipped date never borrows its neighbour's weather.");
        Console.WriteLine("PASS weather single row, artwork, keyboard and automation, selected day refresh, missing data and receipts.");
    }

    private static void CheckSystem(Window win)
    {
        var view = new LocalSystemMonitor(); win.Content = view; win.UpdateLayout();
        var pc = new PcSystem(1, 47, 62, 28, null, "Sample CPU", "Sample GPU", [], null)
            { Hardware = new PcHardware { BoardManufacturer = "Sample", BoardModel = "B650", MemoryInstalledBytes = 32UL << 30, MemoryTypes = ["DDR5"] } };
        view.Update(pc, new(1, 59, 44, 37));
        var expander = ById<Expander>(view, "SystemHardwareDetails");
        Require(!expander.IsExpanded && new[] { ("SystemCpuUsage","47%"), ("SystemGpuUsage","37%"), ("SystemRamUsage","62%") }.All(v =>
            ById<TextBlock>(view, v.Item1) is { IsVisible: true } field && field.Text == v.Item2), "Selected CPU, GPU and RAM readings come first.");
        expander.IsExpanded = true; win.UpdateLayout();
        var board = ById<TextBlock>(view, "SystemMotherboardValue");
        var ram = ById<TextBlock>(view, "SystemRamDetailsValue");
        Require(board.IsVisible && board.Text.Contains("B650") && ram.Text.Contains("DDR5") && ram.Text.Contains("32 GiB"),
            "Hardware disclosure contains the actual board, RAM type and installed capacity.");
        var layout = new DesktopWidgetPlacement { SystemHardwareAlwaysExpanded = true, HiddenParts = ["motherboard", "gpu"] };
        view.ApplyPresentation(layout); win.UpdateLayout();
        Require(expander.IsExpanded && !board.IsVisible && board.Text.Length == 0 && !ById<TextBlock>(view, "SystemGpuUsage").IsVisible && ram.IsVisible,
            "Always-expanded respects hidden board/GPU; its value is absent from the hidden field.");
        var reopened = new LocalSystemMonitor(); win.Content = reopened; reopened.ApplyPresentation(layout);
        reopened.Update(pc with { Hardware = new PcHardware() }, null); win.UpdateLayout();
        Require(ById<Expander>(reopened, "SystemHardwareDetails").IsExpanded && ById<TextBlock>(reopened,"SystemRamDetailsValue").Text.Contains("종류 확인할 수 없음") &&
            ById<TextBlock>(reopened,"SystemRamDetailsValue").Text.Contains("설치 용량 확인할 수 없음"), "Reopened details explain unavailable hardware.");
        layout.SetVisible("memory", false); reopened.ApplyPresentation(layout); win.UpdateLayout();
        Require(!ById<Expander>(reopened, "SystemHardwareDetails").IsVisible, "With both hardware sections hidden the disclosure disappears.");
        Console.WriteLine("PASS system glance, hardware disclosure, selected sections, missing readings and persisted preference.");
    }

    private static void CheckUsage(Window win)
    {
        var now = new DateTimeOffset(2026, 6, 10, 14, 30, 0, TimeSpan.Zero);
        string TimeText(DateTimeOffset value) => value.ToLocalTime().ToString("MM-dd HH:mm", CultureInfo.GetCultureInfo("ko-KR"));
        foreach (var id in new[] { "codex", "claude" })
        {
            var card = new NativeUsage.ProviderCard(id, id, "Synthetic provider"); win.Content = card.Body; win.UpdateLayout();
            var sample = new PcProvider(id, "OK", 29, 76, now.AddHours(3).ToUnixTimeMilliseconds(), now.AddDays(3).ToUnixTimeMilliseconds(),
                now.AddMinutes(-18).ToUnixTimeMilliseconds(), "connected");
            card.Show(sample, now.ToUnixTimeMilliseconds(), now);
            string Read(string field) => ById<TextBlock>(card.Body, $"usage-{id}-{field}").Text;
            Require(Read("5h-remaining") == "5시간 잔여 29%" && Read("7d-remaining") == "7일 잔여 76%" &&
                Read("5h-reset").Contains(TimeText(now.AddHours(3))) && Read("7d-reset").Contains(TimeText(now.AddDays(3))) &&
                Read("sample").Contains(TimeText(now.AddMinutes(-18))) && Read("sample").Contains("18분 전"),
                "Both providers retain amounts, their individual reset clocks and the stale sample time.");
            card.Show(sample with { ShortReset = now.ToUnixTimeMilliseconds() }, null, now);
            Require(Read("5h-remaining").Contains("갱신 대기") && Read("5h-reset").Contains("직전 측정 29%") &&
                Read("7d-remaining") == "7일 잔여 76%", "A reset is not a new reading and cannot change the other window.");
            card.Show(sample with { Short = 25, MeasuredAt = now.ToUnixTimeMilliseconds() }, null, now);
            Require(Read("5h-remaining").Contains("25%") && !Read("sample").Contains("18분 전"), "A fresh sample replaces the previous card values.");
            card.Show(sample with { Short = null, Weekly = null, Limits = [new("model", 6, now.AddHours(5).ToUnixTimeMilliseconds(), 10080, "Model X")] }, null, now);
            Require(Read("5h-remaining").EndsWith("—") && Read("7d-remaining").EndsWith("—") && Read("5h-reset") == "초기화 시각 미제공",
                "A per-model quota cannot be promoted to the missing account quota.");
            card.Show(sample with { MeasuredAt = now.AddHours(-7).ToUnixTimeMilliseconds() }, null, now);
            Require(Read("5h-remaining").EndsWith("—") && Read("sample").Contains("이전 측정"), "Expired data is not presented as current usage.");
            if (id == "claude")
            {
                card.Show(sample with { AuthStatus = "signed-out" }, null, now);
                Require(Read("7d-remaining").EndsWith("—") && Read("sample") == "마지막 측정 없음", "Signed-out Claude data is not exposed.");
            }
        }
        Console.WriteLine("PASS shared native AI quota layout, separate resets, old and renewed readings, missing limits and sign-out.");
    }
}
