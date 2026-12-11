using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace ProPig.Habits;

internal sealed partial class LocalSystemMonitor
{
    private readonly UniformGrid glance = new() { Columns = 1 };
    private readonly Border glanceBox = new();
    private readonly Expander hardwareDetails = new();
    private readonly StackPanel hardwareRows = new();
    private readonly TextBlock boardValue = Caption(), ramValue = Caption();
    private Border boardSection = null!, ramSection = null!;
    private bool showBoard, showRam, hardwareLoaded;
    private bool? preferExpanded;

    private Metric GlanceMetric(string key, string title, string accent, string id)
    {
        var metric = new Metric(title, accent, false, id) { Padding = new(7, 4, 7, 4) };
        parts.Add(key, metric);
        glance.Children.Add(metric);
        return metric;
    }

    private void FitGlance()
    {
        var count = glance.Children.OfType<Metric>().Count(item => item.Visibility == Visibility.Visible);
        // At very narrow widths or large text scale each label and its number still fit on one row.
        int cols = count > 0 && glance.ActualWidth >= count * 85 ? count : 1;
        if (glance.Columns != cols) glance.Columns = cols;
    }

    private Expander HardwareDisclosure()
    {
        boardSection = Section("메인보드", boardValue);
        ramSection = Section("RAM 종류·용량", ramValue);
        foreach (var field in new[] { boardValue, ramValue })
        {
            field.FontSize = 13;
            field.SetResourceReference(TextBlock.ForegroundProperty, "HabitText");
        }
        AutomationProperties.SetAutomationId(boardValue, "SystemMotherboardValue");
        AutomationProperties.SetAutomationId(ramValue, "SystemRamDetailsValue");
        hardwareRows.Children.Add(boardSection);
        hardwareRows.Children.Add(ramSection);
        hardwareDetails.Header = "하드웨어 상세";
        hardwareDetails.Margin = new(1, 6, 1, 6);
        hardwareDetails.Content = hardwareRows;
        AutomationProperties.SetName(hardwareDetails, "하드웨어 상세");
        AutomationProperties.SetAutomationId(hardwareDetails, "SystemHardwareDetails");
        return hardwareDetails;
    }

    private void ApplyHardware(DesktopWidgetPlacement layout)
    {
        showBoard = layout.IsVisible("motherboard");
        showRam = layout.IsVisible("memory") && layout.IsVisible("memory-details");
        boardSection.Visibility = showBoard ? Visibility.Visible : Visibility.Collapsed;
        ramSection.Visibility = showRam ? Visibility.Visible : Visibility.Collapsed;
        hardwareDetails.Visibility = showBoard || showRam ? Visibility.Visible : Visibility.Collapsed;
        if (preferExpanded != layout.SystemHardwareAlwaysExpanded)
        {
            preferExpanded = layout.SystemHardwareAlwaysExpanded;
            hardwareDetails.IsExpanded = preferExpanded == true;
        }
        PaintHardware();
    }

    private void PaintHardware()
    {
        string unknown = hardwareLoaded ? "확인할 수 없음" : "확인 중";
        var hw = lastHardware;
        if (!showBoard) boardValue.Text = "";
        else
        {
            var names = new[] { hw?.BoardManufacturer, hw?.BoardModel }.Where(value => !string.IsNullOrWhiteSpace(value)).ToArray();
            boardValue.Text = names.Length == 0 ? unknown : string.Join(" ", names) + (string.IsNullOrWhiteSpace(hw?.BoardModel) ? " · 모델 " + unknown : "");
        }
        if (!showRam) { ramValue.Text = ""; return; }
        var type = hw?.MemoryTypes is { Length: > 0 } types ? string.Join(", ", types) : "종류 " + unknown;
        var installed = hw?.MemoryInstalledBytes is ulong bytes && bytes > 0 ? "설치 " + GiB(bytes) : "설치 용량 " + unknown;
        var values = new List<string> { type, installed };
        if (hw?.MemoryModules is int modules && modules > 0) values.Add($"{modules}개 모듈");
        if (hw?.MemorySpeeds is { Length: > 0 } speeds) values.Add(string.Join(", ", speeds) + " MT/s");
        if (hw?.MemoryUsedBytes is ulong used && hw.MemoryUsableBytes is ulong available)
            values.Add($"사용 {GiB(used)} / 사용 가능 {GiB(available)}");
        ramValue.Text = string.Join("  ·  ", values);
    }
}
