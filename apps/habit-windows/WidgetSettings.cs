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
    private readonly Button showWidget;
    private readonly Dictionary<Size, RadioButton> sizes = new();
    private readonly Dictionary<int, RadioButton> scales = new();
    private readonly Dictionary<string, CheckBox> parts = new();
    private readonly Dictionary<string, RadioButton> systemViews = new();
    private readonly Dictionary<int, RadioButton> opacities = new();
    private readonly Dictionary<WidgetBackdrop, RadioButton> backdrops = new();
    private readonly CheckBox alwaysOnTop, hideTaskbar, lockPosition;

    internal WidgetSettings(WidgetEntry entry, Action<Size> resize, Action<int> scale,
        Action<IReadOnlyDictionary<string, bool>> setParts, Action resetDisplay, Action<Func<WidgetWindowOptions, WidgetWindowOptions>> setWindow,
        Action show, Action? chooseHabits)
    {
        Entry = entry;
        Window = new ProPigWindow(entry.Label + " · 위젯 설정", 400, 550, "위젯 설정")
            { MinWidth = 305, MinHeight = 275 };
        var panel = new StackPanel { Margin = new Thickness(18, 14, 18, 18) };
        var title = new TextBlock { Text = entry.Label, TextWrapping = TextWrapping.Wrap, FontSize = 23, FontWeight = FontWeights.Bold };
        AutomationProperties.SetHeadingLevel(title, AutomationHeadingLevel.Level1);
        panel.Children.Add(title);
        showWidget = new Button { Style = (Style)Window.FindResource("HabitButton"), HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 8, 0, 0) };
        showWidget.Click += (_, _) => show();
        panel.Children.Add(showWidget);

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

        if (entry.Id == "system")
        {
            panel.Children.Add(Section("시스템 정보 보기"));
            var views = new WrapPanel();
            foreach (var (label, visible) in WidgetPresentation.SystemViews)
            {
                var option = Choice(label, "SystemView", () => setParts(WidgetPresentation.Parts("system")
                    .ToDictionary(part => part.Key, part => visible.Contains(part.Key))));
                systemViews.Add(label, option);
                views.Children.Add(option);
            }
            panel.Children.Add(views);
        }
        panel.Children.Add(Section("화면에 표시할 항목"));
        panel.Children.Add(new TextBlock { Text = "체크를 해제한 항목은 다음에 위젯을 열 때도 숨겨집니다.",
            TextWrapping = TextWrapping.Wrap, FontSize = 12, Foreground = dimensions.Foreground,
            Margin = new Thickness(0, 0, 0, 5) });
        foreach (var part in WidgetPresentation.Parts(entry.Id)) AddPart(part);
        if (chooseHabits != null)
        {
            var select = new Button { Content = "표시할 습관 선택…", HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 5, 0, 0), Style = (Style)Window.FindResource("HabitButton") };
            select.Click += (_, _) => { Window.Close(); chooseHabits(); };
            panel.Children.Add(select);
        }
        panel.Children.Add(Section("창 옵션"));
        AddPart(new(WidgetPresentation.Toolbar, "위젯 도구 모음"));
        alwaysOnTop = Check("항상 위", value => setWindow(options => options with { AlwaysOnTop = value }));
        hideTaskbar = Check("작업 표시줄에서 숨기기", value => setWindow(options => options with { HideFromTaskbar = value }));
        lockPosition = Check("위치 잠금", value => setWindow(options => options with { LockPosition = value }));
        panel.Children.Add(alwaysOnTop);
        panel.Children.Add(hideTaskbar);
        panel.Children.Add(lockPosition);

        panel.Children.Add(Section("창 불투명도"));
        var opacityOptions = new WrapPanel();
        foreach (var percent in new[] { 100, 85, 70 })
        {
            var option = Choice($"{percent}%", "WidgetOpacity", () => setWindow(options => options with
            {
                OpacityPercent = percent,
                Backdrop = percent == 100 ? options.Backdrop : WidgetBackdrop.Solid
            }));
            AutomationProperties.SetName(option, $"창 불투명도 {percent}%");
            opacities.Add(percent, option);
            opacityOptions.Children.Add(option);
        }
        panel.Children.Add(opacityOptions);
        panel.Children.Add(Section("창 배경"));
        var backdropOptions = new WrapPanel();
        foreach (var (appearance, label) in new[] { (WidgetBackdrop.Solid, "기본"), (WidgetBackdrop.Mica, "Mica"), (WidgetBackdrop.Acrylic, "Acrylic") })
        {
            var option = Choice(label, "WidgetBackdrop", () => setWindow(options => options with { Backdrop = appearance, OpacityPercent = 100 }));
            if (appearance != WidgetBackdrop.Solid)
                option.ToolTip = "Windows 11에서 창 불투명도 100%로 적용됩니다.";
            backdrops.Add(appearance, option);
            backdropOptions.Children.Add(option);
        }
        panel.Children.Add(backdropOptions);
        panel.Children.Add(new TextBlock
        {
            Text = "Mica 또는 Acrylic을 선택하면 불투명도가 100%로 바뀝니다. 85% 또는 70%를 선택하면 배경이 기본으로 바뀝니다.",
            TextWrapping = TextWrapping.Wrap, FontSize = 12, Foreground = dimensions.Foreground,
            Margin = new Thickness(0, 6, 0, 0)
        });

        var reset = new Button { Content = "표시 초기화", Style = (Style)Window.FindResource("HabitButton"),
            ToolTip = "내용 배율과 표시 항목을 기본값으로 되돌립니다." };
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
            var option = Check(part.Label, value => setParts(new Dictionary<string, bool> { [part.Key] = value }));
            parts.Add(part.Key, option);
            panel.Children.Add(option);
        }
    }

    internal void Refresh(DesktopWidgetPlacement placement, Size currentSize, bool isOpen)
    {
        showWidget.Content = isOpen ? "창 찾기" : "위젯 열기";
        bool matchesPreset = false;
        foreach (var (size, option) in sizes)
        {
            bool selected = Math.Abs(currentSize.Width - size.Width) < 1 && Math.Abs(currentSize.Height - size.Height) < 1;
            option.IsChecked = selected;
            matchesPreset |= selected;
        }
        dimensions.Text = $"{(matchesPreset ? "현재 크기" : "사용자 지정")}   {currentSize.Width:0} × {currentSize.Height:0}";
        scales[WidgetPresentation.ValidScale(placement.ScalePercent)].IsChecked = true;
        var options = placement.Window;
        alwaysOnTop.IsChecked = options.AlwaysOnTop;
        hideTaskbar.IsChecked = options.HideFromTaskbar;
        lockPosition.IsChecked = options.LockPosition;
        opacities.GetValueOrDefault(options.OpacityPercent, opacities[100]).IsChecked = true;
        backdrops.GetValueOrDefault(options.OpacityPercent == 100 ? options.Backdrop : WidgetBackdrop.Solid,
            backdrops[WidgetBackdrop.Solid]).IsChecked = true;
        foreach (var (appearance, option) in backdrops)
            option.IsEnabled = appearance == WidgetBackdrop.Solid || OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621);
        var dockGroups = Entry.Id == "dock" ? WidgetPresentation.Parts("dock").Count(part => placement.IsVisible(part.Key)) : 0;
        if (Entry.Id == "system")
        {
            foreach (var (label, visible) in WidgetPresentation.SystemViews)
                systemViews[label].IsChecked = WidgetPresentation.Parts("system")
                    .All(part => placement.IsVisible(part.Key) == visible.Contains(part.Key));
        }
        foreach (var (key, option) in parts)
        {
            option.IsChecked = placement.IsVisible(key);
            var lastGroup = dockGroups == 1 && key != WidgetPresentation.Toolbar && option.IsChecked == true;
            var memoryHidden = key == "memory-details" && !placement.IsVisible("memory");
            var noMetrics = key == "usage-history" && !placement.IsVisible("cpu") && !placement.IsVisible("gpu") && !placement.IsVisible("memory");
            option.IsEnabled = !lastGroup && !memoryHidden && !noMetrics;
            option.ToolTip = lastGroup ? "바로가기 그룹은 하나 이상 표시해야 합니다."
                : memoryHidden ? "메모리를 표시하면 RAM 상세 항목을 선택할 수 있습니다."
                : noMetrics ? "CPU, GPU 또는 메모리를 표시하면 그래프를 선택할 수 있습니다." : null;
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
