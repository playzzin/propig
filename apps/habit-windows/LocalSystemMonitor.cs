using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace ProPig.Habits;

internal sealed class LocalSystemMonitor : StackPanel
{
    private readonly Dictionary<string, FrameworkElement> parts = new();
    private readonly Metric cpu, gpu, memory;
    private readonly SensorTile cpuTile = new("CPU", "#87E8F9", "#23424C");
    private readonly SensorTile gpuTile = new("GPU", "#CDA7FC", "#38304D");
    private readonly Grid temperatures = new();
    private readonly TextBlock commitPercent = Caption();
    private readonly SystemMeterBar commitBar = new(Brushes.LightSteelBlue);
    private readonly StackPanel drives = new();
    private readonly Dictionary<string, (StackPanel Row, TextBlock Value, SystemMeterBar Bar)> driveRows = new();
    private readonly TextBlock noDrives = Caption("드라이브 측정 대기");
    private readonly TextBlock network, motherboard, windows, sensors;
    private readonly NativeInternetSpeed speed = new();
    private PcSensors? lastSensors;
    private PcHardware? lastHardware;
    private readonly TextBlock empty = Caption("표시할 항목을 위젯 설정에서 선택해 주세요.");

    internal LocalSystemMonitor()
    {
        temperatures.ColumnDefinitions.Add(new ColumnDefinition());
        temperatures.ColumnDefinitions.Add(new ColumnDefinition());
        temperatures.Margin = new Thickness(0, 1, 0, 6);
        Grid.SetColumn(gpuTile, 1);
        temperatures.Children.Add(cpuTile);
        temperatures.Children.Add(gpuTile);
        Add("thermal-cards", temperatures);
        Add("usage-history", Caption("최근 30회 사용률  ·  0–100%"));
        cpu = AddMetric("cpu", "CPU", "#87E8F9");
        gpu = AddMetric("gpu", "GPU", "#CDA7FC");
        memory = AddMetric("memory", "메모리", "#7EE4B1");
        var commit = new StackPanel { Children = { commitPercent, commitBar } };
        Add("commit", Section("커밋 메모리", commit));
        network = Detail("network", "네트워크");
        drives.Children.Add(noDrives);
        Add("disks", Section("저장 공간", drives));
        motherboard = Detail("motherboard", "메인보드");
        windows = Detail("operating-system", "Windows");
        sensors = Caption();
        var diagnostic = new Button { Content = "센서·AI 연결 진단", Style = (Style)FindResource("HabitButton"), HorizontalAlignment = HorizontalAlignment.Left };
        var report = Caption();
        diagnostic.Click += async (_, _) =>
        {
            diagnostic.IsEnabled = false;
            report.Text = "이 PC의 센서와 설치 상태를 확인하고 있습니다.";
            var sensor = lastSensors;
            var hw = lastHardware;
            try { report.Text = await Task.Run(() => Diagnose(sensor, hw)); }
            catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or System.Security.SecurityException)
            { report.Text = "진단 정보를 읽을 수 없습니다. Windows 계정의 읽기 권한을 확인해 주세요."; }
            finally { diagnostic.IsEnabled = true; }
        };
        Add("sensors", Section("센서", new StackPanel { Children = { sensors, diagnostic, report } }));
        Add("speed-test", Section("인터넷 속도 측정", speed));
        Children.Add(empty);
        ApplyPresentation(new DesktopWidgetPlacement());
    }

    private void Add(string id, FrameworkElement element)
    {
        parts.Add(id, element);
        Children.Add(element);
    }

    private Metric AddMetric(string id, string name, string color)
    {
        var metric = new Metric(name, color);
        Add(id, metric);
        return metric;
    }

    private static TextBlock Caption(string text = "") => new()
    {
        Text = text, FontSize = 11.5, TextWrapping = TextWrapping.Wrap,
        Foreground = (Brush)Application.Current.FindResource("HabitMuted")
    };

    private static Border Section(string name, FrameworkElement body)
    {
        var label = Caption(name);
        label.FontWeight = FontWeights.SemiBold;
        label.Margin = new Thickness(0, 0, 0, 3);
        return new Border
        {
            BorderThickness = new Thickness(0, 0, 0, 1), BorderBrush = (Brush)Application.Current.FindResource("HabitLine"),
            Padding = new Thickness(0, 7, 0, 7), Child = new StackPanel { Children = { label, body } }
        };
    }

    private TextBlock Detail(string id, string heading)
    {
        var value = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 13 };
        Add(id, Section(heading, value));
        return value;
    }

    internal void ApplyPresentation(DesktopWidgetPlacement layout)
    {
        foreach (var (key, element) in parts)
            element.Visibility = layout.IsVisible(key) ? Visibility.Visible : Visibility.Collapsed;
        var anyMetric = layout.IsVisible("cpu") || layout.IsVisible("gpu") || layout.IsVisible("memory");
        var showCpuTile = layout.IsVisible("cpu") && layout.IsVisible("thermal-cards");
        var showGpuTile = layout.IsVisible("gpu") && layout.IsVisible("thermal-cards");
        temperatures.Visibility = showCpuTile || showGpuTile ? Visibility.Visible : Visibility.Collapsed;
        cpuTile.Visibility = showCpuTile ? Visibility.Visible : Visibility.Collapsed;
        gpuTile.Visibility = showGpuTile ? Visibility.Visible : Visibility.Collapsed;
        temperatures.ColumnDefinitions[0].Width = showCpuTile ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        temperatures.ColumnDefinitions[1].Width = showGpuTile ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        cpuTile.Margin = new Thickness(0, 0, showCpuTile && showGpuTile ? 5 : 0, 0);
        cpu.Details.Visibility = showCpuTile ? Visibility.Collapsed : Visibility.Visible;
        gpu.Details.Visibility = showGpuTile ? Visibility.Collapsed : Visibility.Visible;
        var charts = anyMetric && layout.IsVisible("usage-history") ? Visibility.Visible : Visibility.Collapsed;
        parts["usage-history"].Visibility = charts;
        cpu.Trace.Visibility = gpu.Trace.Visibility = memory.Trace.Visibility = charts;
        memory.Details.Visibility = layout.IsVisible("memory-details") ? Visibility.Visible : Visibility.Collapsed;
        empty.Visibility = parts.Values.Any(item => item.Visibility == Visibility.Visible) ? Visibility.Collapsed : Visibility.Visible;
    }

    internal void Update(PcSystem pc, PcSensors? sensor)
    {
        var hw = pc.Hardware!;
        lastSensors = sensor;
        lastHardware = hw;
        cpuTile.Update(pc.CpuName, sensor?.CpuTemp);
        gpuTile.Update(pc.GpuName, sensor?.GpuTemp);
        static string WithTemp(string? name, double? temperature) => temperature is double t
            ? string.Join("  ·  ", new[] { name, $"{t:0.#} °C" }.Where(s => !string.IsNullOrWhiteSpace(s)))
            : name ?? "";
        cpu.Update(pc.UpdatedAt, pc.Cpu, WithTemp(pc.CpuName, sensor?.CpuTemp));
        gpu.Update(sensor?.UpdatedAt ?? pc.UpdatedAt, sensor?.Gpu, WithTemp(pc.GpuName, sensor?.GpuTemp));
        var memorySpecs = new List<string>();
        if (hw.MemoryInstalledBytes is ulong installed && installed > 0)
            memorySpecs.Add($"설치 {GiB(installed)}");
        memorySpecs.AddRange(hw.MemoryTypes);
        if (hw.MemoryUsedBytes is ulong used && hw.MemoryUsableBytes is ulong total)
            memorySpecs.Add($"{GiB(used)} / {GiB(total)}");
        if (hw.MemorySpeeds.Length > 0) memorySpecs.Add(string.Join(", ", hw.MemorySpeeds) + " MT/s");
        memory.Update(pc.UpdatedAt, pc.Ram, string.Join("  ·  ", memorySpecs));
        commitPercent.Text = pc.Swap is double committed ? $"{committed:0.#}%" : "측정 대기";
        commitBar.Update(pc.Swap);
        network.Text = pc.Network is { } rate
            ? $"수신  {Rate(rate.ReceiveBytesPerSecond)}    송신  {Rate(rate.SendBytesPerSecond)}" : "활성 연결 측정 대기";
        motherboard.Text = hw.BoardModel == null ? "확인 중" : $"{hw.BoardManufacturer} {hw.BoardModel}".Trim();
        windows.Text = $"{hw.OsArchitecture}  ·  빌드 {hw.OsBuild}";
        sensors.Text = sensor == null ? "측정 대기" : $"{DateTimeOffset.FromUnixTimeMilliseconds(sensor.UpdatedAt).ToLocalTime():HH:mm:ss}" +
            (sensor.CpuTempSource switch { "firmware" => "  ·  Windows 펌웨어", "core-temp" => "  ·  Core Temp", _ => "" });
        UpdateDrives(pc.Drives);
    }

    private static string GiB(double bytes) => $"{bytes / (1L << 30):0.#} GiB";
    private static string Rate(double bytes) => bytes >= 1024 * 1024 ? $"{bytes / (1024 * 1024):0.#} MiB/s" : $"{bytes / 1024:0.#} KiB/s";

    private void UpdateDrives(PcDrive[] readings)
    {
        noDrives.Visibility = readings.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var missing in driveRows.Keys.Except(readings.Select(drive => drive.Letter)).ToArray())
        {
            drives.Children.Remove(driveRows[missing].Row);
            driveRows.Remove(missing);
        }
        foreach (var drive in readings)
        {
            if (!driveRows.TryGetValue(drive.Letter, out var line))
            {
                var bar = new SystemMeterBar((Brush)FindResource("HabitMint"));
                var value = Caption();
                var row = new StackPanel { Children = { value, bar }, Margin = new Thickness(0, 2, 0, 2) };
                driveRows[drive.Letter] = line = (row, value, bar);
                drives.Children.Add(row);
            }
            var usedBytes = drive.TotalBytes - drive.FreeBytes;
            var ratio = (double)usedBytes / drive.TotalBytes;
            line.Bar.Update(ratio * 100);
            line.Value.Text = $"{drive.Letter}   {ratio:P0} 사용  ·  {GiB(usedBytes)} / {GiB(drive.TotalBytes)}\n남음  {GiB(drive.FreeBytes)}";
        }
    }

    internal void Pause()
    {
        speed.Cancel();
        cpu.Trace.Clear(); gpu.Trace.Clear(); memory.Trace.Clear();
    }

    private static string Diagnose(PcSensors? sensors, PcHardware? hardware)
    {
        var running = System.Diagnostics.Process.GetProcessesByName("Core Temp");
        bool coreRunning;
        try { coreRunning = running.Length > 0; }
        finally { foreach (var process in running) process.Dispose(); }
        var installed = new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 }
            .Any(folder => System.IO.File.Exists(System.IO.Path.Combine(Environment.GetFolderPath(folder), "Core Temp", "Core Temp.exe")));
        var cpu = sensors?.CpuTempSource switch
        {
            "firmware" => "Windows CPU 온도 영역에서 측정 중",
            "core-temp" => "Core Temp 공유 메모리에서 측정 중",
            _ => "Windows CPU 온도 영역 미확인 · 메인보드의 UEFI에서 온도를 확인할 수 있습니다."
        };
        var source = coreRunning ? "Core Temp 실행 중" + (PcCoreTemperature.Read() == null ? " · 공유 메모리 접근과 프로그램 권한을 확인하세요." : " · 공유 메모리 정상")
            : installed ? "Core Temp 설치됨 · 온도 수집을 원하면 앱을 실행하세요." : "Core Temp 실행 및 기본 설치 경로를 찾지 못했습니다.";
        var board = hardware?.BoardModel != null && hardware.MemoryModules.HasValue ? "메인보드·RAM 읽기 정상" :
            "메인보드·RAM 일부 정보 미확인 · Windows Management Instrumentation 서비스와 제조사 SMBIOS 정보를 확인하세요.";
        return string.Join("\n", cpu, source, board, PcAiUsage.Diagnose());
    }

    private sealed class SensorTile : Border
    {
        private readonly TextBlock temperature = new() { FontSize = 23, FontWeight = FontWeights.SemiBold };
        private readonly TextBlock model = Caption();
        private string? fullModel;

        internal SensorTile(string name, string accent, string tint)
        {
            var color = (Color)ColorConverter.ConvertFromString(accent);
            temperature.Foreground = new SolidColorBrush(color);
            var heading = Caption(name + " 온도");
            heading.FontWeight = FontWeights.SemiBold;
            model.TextTrimming = TextTrimming.CharacterEllipsis;
            model.TextWrapping = TextWrapping.NoWrap;
            Background = new LinearGradientBrush((Color)ColorConverter.ConvertFromString(tint), Color.FromRgb(18, 32, 40), 70);
            BorderBrush = new SolidColorBrush(Color.FromArgb(85, color.R, color.G, color.B));
            BorderThickness = new Thickness(1);
            CornerRadius = new CornerRadius(7);
            Padding = new Thickness(7, 4, 7, 5);
            var temperatureBox = new Viewbox { StretchDirection = StretchDirection.DownOnly, Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Left, Child = temperature };
            Child = new StackPanel { Children = { heading, temperatureBox, model } };
            AutomationProperties.SetName(temperature, name + " 온도");
        }

        internal void Update(string? name, double? degrees)
        {
            temperature.Text = degrees is double t ? $"{t:0.#} °C" : "—";
            name ??= "모델 확인 중";
            if (fullModel != name)
            {
                fullModel = name;
                var shortName = System.Text.RegularExpressions.Regex.Replace(name, @"^(?:AMD |NVIDIA )|\s+\d+-Core Processor$", "",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
                model.Text = shortName.StartsWith("Radeon RX ", StringComparison.OrdinalIgnoreCase) ? shortName["Radeon ".Length..] : shortName;
                AutomationProperties.SetName(model, name);
            }
            ToolTip = name + " · " + (degrees == null ? "온도 미제공" : temperature.Text);
        }
    }

    private sealed class Metric : Border
    {
        internal readonly SystemUsageTrace Trace;
        internal readonly TextBlock Details = Caption();
        private readonly TextBlock reading = new() { FontSize = 16, FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center };
        private readonly SystemMeterBar bar;

        internal Metric(string name, string htmlColor)
        {
            var color = new SolidColorBrush((Color)ColorConverter.ConvertFromString(htmlColor));
            color.Freeze();
            Trace = new SystemUsageTrace(name, color) { Margin = new Thickness(10, 0, 0, 0) };
            var title = Caption(name);
            title.Foreground = color;
            title.FontWeight = FontWeights.SemiBold;
            title.VerticalAlignment = VerticalAlignment.Center;
            title.Margin = new Thickness(0, 0, 6, 0);
            var header = new Grid();
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.25, GridUnitType.Star) });
            header.Children.Add(new WrapPanel { VerticalAlignment = VerticalAlignment.Center, Children = { title, reading } });
            Grid.SetColumn(Trace, 1);
            header.Children.Add(Trace);
            Details.Margin = new Thickness(0, 2, 0, 0);
            bar = new SystemMeterBar(color);
            var panel = new StackPanel { Children = { header, bar, Details } };
            Child = panel;
            Padding = new Thickness(0, 2, 0, 2);
            AutomationProperties.SetName(reading, name + " 사용률");
        }

        internal void Update(long time, double? value, string details)
        {
            reading.Text = value is double v ? $"{v:0.#}%" : "—";
            Details.Text = details;
            bar.Update(value);
            Trace.Add(time, value);
        }
    }
}

internal sealed class SystemMeterBar(Brush color) : FrameworkElement
{
    private readonly Brush track = (Brush)Application.Current.FindResource("HabitLine");
    private double? value;

    protected override Size MeasureOverride(Size availableSize) => new(0, 7);

    internal void Update(double? reading)
    {
        if (reading == value) return;
        value = reading;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRoundedRectangle(track, null, new Rect(0, 1, ActualWidth, 4), 2, 2);
        if (value is double v && double.IsFinite(v) && v > 0)
            dc.DrawRoundedRectangle(color, null, new Rect(0, 1, ActualWidth * Math.Clamp(v, 0, 100) / 100, 4), 2, 2);
    }
}

internal sealed class SystemUsageTrace : FrameworkElement
{
    private const int Capacity = 30;
    private readonly List<(long Time, double? Value)> history = new(Capacity);
    private readonly Pen line;
    private readonly Pen guide = new(new SolidColorBrush(Color.FromArgb(70, 136, 169, 167)), 1);

    internal SystemUsageTrace(string metric, Brush color)
    {
        Height = 23;
        VerticalAlignment = VerticalAlignment.Center;
        line = new Pen(color, 1.6) { LineJoin = PenLineJoin.Round };
        line.Freeze();
        guide.Freeze();
        ToolTip = $"{metric} 사용률 · 최근 {Capacity}회 · 0–100%";
        AutomationProperties.SetName(this, ToolTip.ToString());
    }

    internal void Clear()
    {
        history.Clear();
        InvalidateVisual();
    }

    internal void Add(long time, double? value)
    {
        if (history.Count > 0 && time <= history[^1].Time) return;
        if (history.Count == Capacity) history.RemoveAt(0);
        history.Add((time, value));
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        var width = ActualWidth - 6;
        var height = ActualHeight - 6;
        if (width <= 0 || height <= 0) return;
        foreach (var level in new[] { 0d, .5, 1d })
        {
            var y = 3 + level * height;
            dc.DrawLine(guide, new Point(3, y), new Point(width + 3, y));
        }
        Point? previous = null;
        for (var i = 0; i < history.Count; i++)
        {
            var (time, value) = history[i];
            if (value is not double v || !double.IsFinite(v)) { previous = null; continue; }
            var x = 3 + (Capacity - history.Count + i) * width / (Capacity - 1);
            var point = new Point(x, 3 + (1 - Math.Clamp(v, 0, 100) / 100) * height);
            if (previous is Point origin && time - history[i - 1].Time < 20_000) dc.DrawLine(line, origin, point);
            else dc.DrawEllipse(line.Brush, null, point, 1.6, 1.6);
            if (i == history.Count - 1) dc.DrawEllipse(line.Brush, null, point, 2.4, 2.4);
            previous = point;
        }
    }
}
