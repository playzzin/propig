using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;

namespace ProPig.Habits;

internal sealed class LocalSystemMonitor : StackPanel
{
    private readonly Dictionary<string, FrameworkElement> parts = new();
    private readonly Metric cpu, gpu, memory;
    private readonly ToggleButton ioToggle = Disclosure();
    private readonly StackPanel io = new();
    private DesktopWidgetPlacement placement = new();
    private bool compact;
    private readonly UsageRow commit = new("커밋 메모리", Brushes.LightSteelBlue);
    private readonly StackPanel drives = new();
    private readonly Dictionary<string, (StackPanel Row, TextBlock Value, SystemMeterBar Bar)> driveRows = new();
    private readonly TextBlock noDrives = Caption("드라이브 측정 대기");
    private readonly TextBlock network, motherboard, windows, sensors;
    private readonly TextBlock empty = Caption("표시할 항목을 위젯 설정에서 선택해 주세요.");

    internal LocalSystemMonitor()
    {
        cpu = AddMetric("cpu", "CPU", "#87E8F9");
        gpu = AddMetric("gpu", "GPU", "#CDA7FC");
        memory = AddMetric("memory", "메모리", "#7EE4B1");
        memory.Extra.Children.Add(commit);
        parts.Add("commit", commit);
        ioToggle.Checked += (_, _) => ApplyIo();
        ioToggle.Unchecked += (_, _) => ApplyIo();
        Children.Add(ioToggle);
        Children.Add(io);
        drives.Children.Add(noDrives);
        Add("disks", Section("저장 공간", drives), io);
        network = Detail("network", "네트워크", io);
        motherboard = Detail("motherboard", "메인보드");
        windows = Detail("operating-system", "Windows");
        sensors = Detail("sensors", "센서");
        Detail("speed-test", "인터넷 속도 측정").Text = "온라인 화면에서 측정할 수 있습니다.";
        Children.Add(empty);
        ApplyPresentation(new DesktopWidgetPlacement());
    }

    private void Add(string id, FrameworkElement element, Panel? parent = null)
    {
        parts.Add(id, element);
        (parent ?? this).Children.Add(element);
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

    private TextBlock Detail(string id, string heading, Panel? parent = null)
    {
        var value = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 13 };
        Add(id, Section(heading, value), parent);
        return value;
    }

    internal void ApplyPresentation(DesktopWidgetPlacement layout)
    {
        placement = layout;
        foreach (var (key, element) in parts)
            element.Visibility = layout.IsVisible(key) ? Visibility.Visible : Visibility.Collapsed;
        cpu.Secondary.Visibility = gpu.Secondary.Visibility = layout.IsVisible("thermal-cards") ? Visibility.Visible : Visibility.Collapsed;
        memory.Details.Visibility = layout.IsVisible("memory-details") ? Visibility.Visible : Visibility.Collapsed;
        memory.AllowDetails(layout.IsVisible("memory-details") || layout.IsVisible("commit"));
        ApplyIo();
        empty.Visibility = parts.Any(part => part.Key != "commit" && part.Value.Visibility == Visibility.Visible)
            ? Visibility.Collapsed : Visibility.Visible;
    }

    internal void SetViewport(Size size)
    {
        compact = size.Width <= 340 || size.Height <= 350;
        ApplyIo();
    }

    private void ApplyIo()
    {
        bool disk = placement.IsVisible("disks"), net = placement.IsVisible("network");
        var fold = compact && (disk || net) && placement.IsVisible("compact-fold-io") &&
            (placement.IsVisible("cpu") || placement.IsVisible("gpu") || placement.IsVisible("memory"));
        ioToggle.Visibility = fold ? Visibility.Visible : Visibility.Collapsed;
        var label = disk && net ? "디스크·네트워크" : disk ? "디스크" : "네트워크";
        ioToggle.Content = label + (ioToggle.IsChecked == true ? " 접기" : " 보기");
        io.Visibility = !fold || ioToggle.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    internal void Update(PcSystem pc, PcSensors? sensor)
    {
        var hw = pc.Hardware!;
        static string Temperature(double? value) => value is double t ? $"{t:0.#} °C" : "온도 —";
        cpu.Update(pc.Cpu, Temperature(sensor?.CpuTemp), pc.CpuName ?? "CPU 모델 미제공");
        gpu.Update(sensor?.Gpu, Temperature(sensor?.GpuTemp), pc.GpuName ?? "GPU 모델 미제공");
        var memorySpecs = new List<string>();
        if (hw.MemoryInstalledBytes is ulong installed && installed > 0)
            memorySpecs.Add($"설치 {GiB(installed)}");
        memorySpecs.AddRange(hw.MemoryTypes);
        if (hw.MemoryUsedBytes is ulong used && hw.MemoryUsableBytes is ulong total)
            memorySpecs.Add($"{GiB(used)} / {GiB(total)}");
        if (hw.MemorySpeeds.Length > 0) memorySpecs.Add(string.Join(", ", hw.MemorySpeeds) + " MT/s");
        memory.Update(pc.Ram, pc.MemoryAvailableBytes is ulong available ? $"{GiB(available)} 남음" : "남음 —",
            memorySpecs.Count > 0 ? string.Join("  ·  ", memorySpecs) : "메모리 사양 미제공");
        commit.Update(pc.Swap);
        network.Text = pc.Network is { } rate
            ? $"수신  {Rate(rate.ReceiveBytesPerSecond)}    송신  {Rate(rate.SendBytesPerSecond)}" : "활성 연결 측정 대기";
        motherboard.Text = hw.BoardModel == null ? "확인 중" : $"{hw.BoardManufacturer} {hw.BoardModel}".Trim();
        windows.Text = $"{hw.OsArchitecture}  ·  빌드 {hw.OsBuild}";
        sensors.Text = sensor == null ? "측정 대기" : $"{DateTimeOffset.FromUnixTimeMilliseconds(sensor.UpdatedAt).ToLocalTime():HH:mm:ss}" +
            (sensor.CpuTempSource switch { "firmware" => "  ·  Windows 펌웨어", "core-temp" => "  ·  Core Temp", _ => "" });
        UpdateDrives(pc.Drives);
    }

    private static string GiB(double bytes) => bytes is > 0 and < (0.1 * (1L << 30)) ? "< 0.1 GiB" : $"{bytes / (1L << 30):0.#} GiB";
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

    private static ToggleButton Disclosure() => new() { Style = (Style)Application.Current.FindResource("SystemDisclosure") };

    private sealed class UsageRow : Grid
    {
        private readonly TextBlock reading = new() { FontSize = 16, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        private readonly SystemMeterBar bar;

        internal UsageRow(string name, Brush color, TextBlock? secondary = null)
        {
            var title = Caption(name);
            title.FontSize = 13;
            title.FontWeight = FontWeights.SemiBold;
            title.Foreground = color;
            title.VerticalAlignment = VerticalAlignment.Center;
            title.Margin = reading.Margin = new Thickness(0, 0, 5, 0);
            bar = new SystemMeterBar(color) { MinWidth = 32, VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(reading, name + " 사용률");
            AutomationProperties.SetName(bar, name + " 사용률 막대");

            var line = new Grid();
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            line.ColumnDefinitions.Add(new ColumnDefinition());
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            line.Children.Add(title);
            Grid.SetColumn(reading, 1);
            line.Children.Add(reading);
            Grid.SetColumn(bar, 2);
            line.Children.Add(bar);
            if (secondary != null)
            {
                secondary.Margin = new Thickness(5, 0, 0, 0);
                secondary.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(secondary, 3);
                line.Children.Add(secondary);
            }
            // Give spare width to the meter. Scale the whole row only when its labels and minimum bar cannot fit.
            line.SetBinding(MinWidthProperty, new Binding(nameof(ActualWidth)) { Source = this });
            Children.Add(new Viewbox
            {
                Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left,
                Child = line
            });
        }

        internal void Update(double? value)
        {
            reading.Text = value is double v ? $"{v:0.#}%" : "—";
            bar.Update(value);
        }
    }

    private sealed class Metric : Border
    {
        internal readonly TextBlock Details = Caption();
        internal readonly TextBlock Secondary = Caption();
        internal readonly StackPanel Extra = new() { Visibility = Visibility.Collapsed, Margin = new Thickness(3, 2, 3, 3) };
        private readonly ToggleButton summary = Disclosure();
        private readonly UsageRow row;

        internal Metric(string name, string htmlColor)
        {
            var color = new SolidColorBrush((Color)ColorConverter.ConvertFromString(htmlColor));
            color.Freeze();
            AutomationProperties.SetName(Secondary, name == "메모리" ? "메모리 남은 용량" : name + " 온도");
            row = new UsageRow(name, color, Secondary);
            summary.Content = row;
            AutomationProperties.SetName(summary, name + " 상세");
            Extra.Children.Add(Details);
            summary.Checked += (_, _) => Extra.Visibility = Visibility.Visible;
            summary.Unchecked += (_, _) => Extra.Visibility = Visibility.Collapsed;
            Child = new StackPanel { Children = { summary, Extra } };
            Padding = new Thickness(0, 1, 0, 4);
        }

        internal void AllowDetails(bool enabled)
        {
            if (!enabled) summary.IsChecked = false;
            summary.Focusable = summary.IsHitTestVisible = enabled;
        }

        internal void Update(double? value, string secondary, string details)
        {
            row.Update(value);
            Secondary.Text = secondary;
            Details.Text = details;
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
