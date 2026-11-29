using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace ProPig.Habits;

internal sealed class WidgetSettings
{
    internal WidgetEntry Entry { get; }
    internal ProPigWindow Window { get; }
    private readonly TextBlock dimensions = new();
    private readonly TextBlock widgetStatus = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap };
    private readonly Button showWidget;
    private readonly Dictionary<Size, RadioButton> sizes = new();
    private readonly Dictionary<int, RadioButton> scales = new();
    private readonly Dictionary<string, CheckBox> parts = new();

    internal WidgetSettings(WidgetEntry entry, Action<Size> resize, Action<int> scale,
        Action<string, bool> setVisible, Action resetDisplay, Action show, Action? chooseHabits)
    {
        Entry = entry;
        Window = new ProPigWindow(entry.Label + " · 위젯 설정", 420, 580, "위젯 설정")
            { MinWidth = 305, MinHeight = 275 };
        var panel = new StackPanel { Margin = new Thickness(18, 14, 18, 18) };
        var title = new TextBlock { Text = entry.Label, TextWrapping = TextWrapping.Wrap, FontSize = 23, FontWeight = FontWeights.Bold };
        AutomationProperties.SetHeadingLevel(title, AutomationHeadingLevel.Level1);
        widgetStatus.Foreground = (Brush)Window.FindResource("HabitMuted");
        widgetStatus.Margin = new Thickness(0, 5, 0, 8);
        showWidget = new Button { Style = (Style)Window.FindResource("HabitButton"), HorizontalAlignment = HorizontalAlignment.Left };
        showWidget.Click += (_, _) => show();
        panel.Children.Add(new Border
        {
            Padding = new Thickness(12),
            CornerRadius = new CornerRadius(9),
            BorderThickness = new Thickness(1),
            BorderBrush = (Brush)Window.FindResource("HabitLine"),
            Background = (Brush)Window.FindResource("HabitWidgetSurface"),
            Child = new StackPanel { Children = { title, widgetStatus, showWidget } }
        });

        panel.Children.Add(Section("창 크기"));
        var sizeOptions = new WrapPanel();
        foreach (var (label, size) in WidgetPresentation.Sizes(entry))
        {
            var option = Choice(label, "WidgetSize", () => resize(size));
            option.ToolTip = $"{label} · {size.Width:0} × {size.Height:0}";
            AutomationProperties.SetHelpText(option, $"창 크기 {size.Width:0} × {size.Height:0}");
            sizes.Add(size, option);
            sizeOptions.Children.Add(option);
        }
        panel.Children.Add(sizeOptions);
        dimensions.Foreground = (Brush)Window.FindResource("HabitMuted");
        dimensions.FontSize = 12;
        dimensions.Margin = new Thickness(1, 4, 0, 0);
        panel.Children.Add(dimensions);
        panel.Children.Add(Section("글자와 내용 크기"));
        var scaleOptions = new WrapPanel();
        foreach (var percent in WidgetPresentation.Scales)
        {
            var option = Choice($"{percent}%", "WidgetScale", () => scale(percent));
            scales.Add(percent, option);
            scaleOptions.Children.Add(option);
        }
        panel.Children.Add(scaleOptions);

        panel.Children.Add(Section("표시 항목"));
        foreach (var part in WidgetPresentation.Parts(entry.Id)) AddPart(part);
        if (chooseHabits != null)
        {
            var select = new Button { Content = "표시할 습관 선택…", HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 5, 0, 0), Style = (Style)Window.FindResource("HabitButton") };
            select.Click += (_, _) => { Window.Close(); chooseHabits(); };
            panel.Children.Add(select);
        }
        panel.Children.Add(Section("도구 모음"));
        AddPart(new(WidgetPresentation.Toolbar, "위젯 도구 모음"));

        var reset = new Button { Content = "표시 기본값 복원", Style = (Style)Window.FindResource("HabitButton"),
            ToolTip = "글자와 내용 크기, 표시 항목과 도구 모음을 기본값으로 되돌립니다." };
        reset.Click += (_, _) => resetDisplay();
        var done = new Button { Content = "완료", Style = (Style)Window.FindResource("HabitPrimaryButton"), MinWidth = 72,
            HorizontalAlignment = HorizontalAlignment.Right };
        done.Click += (_, _) => Window.Close();
        DockPanel.SetDock(reset, Dock.Left);
        var footer = new Border { Padding = new Thickness(16, 9, 16, 10), BorderThickness = new Thickness(0, 1, 0, 0),
            BorderBrush = (Brush)Window.FindResource("HabitLine"), Child = new DockPanel { Children = { reset, done } } };
        DockPanel.SetDock(footer, Dock.Bottom);
        var scroll = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        scroll.Resources.Add(typeof(System.Windows.Controls.Primitives.ScrollBar), Window.FindResource("HabitScrollBar"));
        Window.Content = new DockPanel { Children = { footer, scroll } };
        Window.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; Window.Close(); } };

        void AddPart(WidgetPart part)
        {
            var option = Check(part.Label, value => setVisible(part.Key, value));
            parts.Add(part.Key, option);
            panel.Children.Add(option);
        }
    }

    internal void Refresh(DesktopWidgetPlacement placement, Size currentSize, bool isOpen)
    {
        showWidget.Content = isOpen ? "위젯 앞으로 가져오기" : "위젯 열기";
        widgetStatus.Text = isOpen ? "열림 · 변경 사항이 위젯에 바로 적용됩니다." : "닫힘 · 설정한 모습으로 위젯을 열 수 있습니다.";
        bool matchesPreset = false;
        foreach (var (size, option) in sizes)
        {
            bool selected = Math.Abs(currentSize.Width - size.Width) < 1 && Math.Abs(currentSize.Height - size.Height) < 1;
            option.IsChecked = selected;
            matchesPreset |= selected;
        }
        dimensions.Text = $"{(matchesPreset ? "현재 크기" : "사용자 지정")}   {currentSize.Width:0} × {currentSize.Height:0}";
        scales[WidgetPresentation.ValidScale(placement.ScalePercent)].IsChecked = true;
        var dockGroups = Entry.Id == "dock" ? WidgetPresentation.Parts("dock").Count(part => placement.IsVisible(part.Key)) : 0;
        foreach (var (key, option) in parts)
        {
            option.IsChecked = placement.IsVisible(key);
            var lastGroup = dockGroups == 1 && key != WidgetPresentation.Toolbar && option.IsChecked == true;
            option.IsEnabled = !lastGroup;
            option.ToolTip = lastGroup ? "바로가기 그룹은 하나 이상 표시해야 합니다." : null;
        }
    }

    private static TextBlock Section(string text) => new() { Text = text, FontSize = 14, FontWeight = FontWeights.SemiBold,
        Margin = new Thickness(0, 16, 0, 6) };

    private RadioButton Choice(string label, string group, Action change)
    {
        var option = new RadioButton { Content = label, GroupName = group, Style = (Style)Window.FindResource("WidgetChoice") };
        AutomationProperties.SetName(option, label);
        option.Click += (_, _) => change();
        return option;
    }

    private CheckBox Check(string label, Action<bool> change)
    {
        var option = new CheckBox { Content = label, Style = (Style)Window.FindResource("HabitOption"), MinHeight = 34 };
        AutomationProperties.SetName(option, label);
        option.Click += (_, _) => change(option.IsChecked == true);
        return option;
    }
}
