using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace ProPig.Habits;

internal sealed partial class WidgetSettingsPanel : DockPanel
{
    internal WidgetEntry Entry { get; }
    private readonly TextBlock dimensions = new();
    private readonly TextBlock appearanceSummary = new();
    private readonly WidgetAppearanceCopyPanel? appearanceCopy;
    private readonly TextBlock customScale = new() { Visibility = Visibility.Collapsed, Margin = new Thickness(6, 4, 0, 0) };
    private readonly TextBlock? memoryHelp;
    private readonly Button showWidget;
    private readonly TabControl tabs = new();
    private readonly TextBlock saveHint;
    private readonly Dictionary<Size, RadioButton> sizes = new();
    private readonly Dictionary<int, RadioButton> scales = new();
    private readonly Dictionary<string, CheckBox> parts = new();
    private readonly Dictionary<string, RadioButton> systemViews = new();
    private readonly Dictionary<WidgetDisplayMode, RadioButton> displayModes = new();
    private readonly Dictionary<int, RadioButton> opacities = new();
    private readonly Dictionary<WidgetBackdrop, RadioButton> backdrops = new();
    private readonly CheckBox alwaysOnTop, hideTaskbar, lockPosition, clickThrough, dimOnHover, dimWhenIdle, clearWhenActive;
    private readonly CheckBox? headerCharacter, hardwareDetails;
    private readonly DeckPreferences? deckPreferences;

    internal WidgetSettingsPanel(WidgetEntry entry, WidgetSettingsActions actions, bool embedded = false, Action? close = null, Style? chip = null)
    {
        Entry = entry;
        this.embedded = embedded;
        ChipStyle = chip;
        var (resize, scale, setPart, selectSystemView, resetDisplay, setWindow, show) = actions;
        var muted = (Brush)Application.Current.FindResource("HabitMuted");
        var title = new TextBlock { Text = entry.Label, TextWrapping = TextWrapping.Wrap, FontSize = 22, FontWeight = FontWeights.SemiBold };
        AutomationProperties.SetHeadingLevel(title, AutomationHeadingLevel.Level1);
        showWidget = new Button { Style = (Style)Application.Current.FindResource("HabitButton"), VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 0, 0) };
        showWidget.Click += (_, _) => Change(show);
        DockPanel.SetDock(showWidget, Dock.Right);
        var heading = new DockPanel { Children = { showWidget, title } };
        saveHint = Hint("변경 즉시 적용 · 자동 저장");
        var header = new StackPanel { Margin = new Thickness(18, 14, 18, 10), Children = { heading, saveHint } };
        DockPanel.SetDock(header, Dock.Top);
        Children.Add(header);
        if (embedded)
        {
            header.Margin = new Thickness(0, 0, 0, 4);
            title.FontSize = 16;
            showWidget.Style = ChipStyle;
            var move = SmallButton("실행 화면 모니터로 이동", () => MoveToExecutionScreen?.Invoke());
            AutomationProperties.SetAutomationId(move, "XLWidgetMove");
            header.Children.Add(move);
            moveButton = move;
        }
        tabs.Style = (Style)Application.Current.FindResource("WidgetSettingsTabs");
        var display = embedded ? new StackPanel() : AddTab("표시 항목");
        var behavior = embedded ? new StackPanel { Margin = new Thickness(8, 0, 0, 6) } : AddTab("창 동작");
        var appearance = embedded ? new StackPanel() : AddTab("모양");
        var sizesPanel = embedded ? appearance : behavior;
        tabs.SelectedIndex = 0;
        if (embedded) display.Children.Add(Section("보이는 것"));

        if (selectSystemView != null)
        {
            display.Children.Add(Section("시스템 정보 보기"));
            var views = new WrapPanel();
            foreach (var label in WidgetPresentation.SystemViews.Select(view => view.Label).Append(WidgetPresentation.CustomSystemView))
            {
                var option = Choice(label, "SystemView", () => selectSystemView(label));
                if (label == WidgetPresentation.CustomSystemView)
                {
                    option.ToolTip = "직접 고른 표시 항목으로 돌아갑니다.";
                    ToolTipService.SetShowOnDisabled(option, true);
                }
                systemViews.Add(label, option);
                views.Children.Add(option);
            }
            display.Children.Add(views);
            display.Children.Add(Hint("직접 고른 항목은 내 설정에 저장됩니다."));
            memoryHelp = Hint("메모리를 표시하면 RAM 상세 항목을 선택할 수 있습니다.");
            memoryHelp.Margin = new Thickness(24, 0, 0, 6);
        }
        if (actions.SetDisplayMode is {} setMode && WidgetDisplayMode.For(entry.Id) is { Length: > 0 } modes)
        {
            if (!embedded) display.Children.Add(Section("빠른 보기"));
            var row = new WrapPanel { Margin = new(0,0,0,6) };
            foreach (var mode in modes)
            {
                var option = Choice(mode.Label,"ContentMode",()=>setMode(mode));
                option.ToolTip = mode.Summary(entry.Id);
                AutomationProperties.SetHelpText(option,(string)option.ToolTip);
                displayModes[mode]=option;
                row.Children.Add(option);
            }
            display.Children.Add(row);
        }
        foreach (var part in WidgetPresentation.Parts(entry.Id)) AddPart(display, part);
        if (actions.SetSystemHardwareExpanded is { } pinHardware)
        {
            hardwareDetails = Check("하드웨어 상세 항상 펼치기", pinHardware);
            AutomationProperties.SetAutomationId(hardwareDetails, "WidgetHardwareAlwaysExpanded");
            display.Children.Add(hardwareDetails);
        }

        if (entry.Surface == DesktopSurface.GeuttunXL)
        {
            deckPreferences = new(change => Change(() => setWindow(change)));
            display.Children.Insert(0, deckPreferences);
        }
        alwaysOnTop = Check("항상 위", value => setWindow(options => options with { AlwaysOnTop = value }));
        lockPosition = Check("이동·크기 잠금", value => setWindow(options => options with { LockPosition = value }));
        lockPosition.ToolTip = "창 이동과 크기 조절을 잠급니다.";
        hideTaskbar = Check("작업 표시줄에서 숨기기", value => setWindow(options => options with { HideFromTaskbar = value }));
        clickThrough = Check("클릭 통과", value => setWindow(options => options with { ClickThrough = value }));
        dimOnHover = Check("마우스를 올리면 흐리게 표시", value => setWindow(options =>
            options with { DimOnHover = value, DimWhenIdle = !value && options.DimWhenIdle }));
        behavior.Children.Add(alwaysOnTop);
        behavior.Children.Add(lockPosition);
        behavior.Children.Add(hideTaskbar);
        behavior.Children.Add(clickThrough);
        behavior.Children.Add(dimOnHover);
        if (!embedded) behavior.Children.Add(Hint("클릭을 뒤쪽 창으로 보냅니다. 위젯 관리의 ‘배치 편집’에서 위젯을 다시 조작할 수 있습니다."));
        AddPart(behavior, new(WidgetPresentation.Toolbar, "위젯 도구 모음"));

        sizesPanel.Children.Add(Section(embedded ? "크기와 모양" : "창 크기"));
        if (embedded) sizesPanel.Children.Add(Hint("크기"));
        var sizeOptions = new WrapPanel();
        foreach (var (label, size) in WidgetPresentation.Sizes(entry))
        {
            var option = Choice(label, "WidgetSize", () => resize(size));
            option.ToolTip = $"{label} · {size.Width:0} × {size.Height:0}";
            AutomationProperties.SetHelpText(option, $"창 크기 {size.Width:0} × {size.Height:0}");
            sizes.Add(size, option);
            sizeOptions.Children.Add(option);
        }
        sizesPanel.Children.Add(sizeOptions);
        dimensions.Foreground = muted;
        dimensions.FontSize = 12;
        dimensions.Margin = new Thickness(1, 4, 0, 0);
        sizesPanel.Children.Add(dimensions);
        appearance.Children.Add(embedded ? Hint("글자와 내용") : Section("글자와 내용 크기"));
        var scaleOptions = new WrapPanel();
        foreach (var percent in WidgetPresentation.Scales)
        {
            var option = Choice($"{percent}%", "WidgetScale", () => scale(percent));
            scales.Add(percent, option);
            scaleOptions.Children.Add(option);
        }
        customScale.SetResourceReference(TextBlock.ForegroundProperty, "HabitText");
        scaleOptions.Children.Add(customScale);
        appearance.Children.Add(scaleOptions);

        if (embedded) AddCompactAppearance(appearance, setWindow);
        else
        {
            appearance.Children.Add(Section("창 모양"));
            var effects = new StackPanel { Margin = new Thickness(12, 8, 12, 12) };
            appearanceSummary.FontSize = 13;
            appearanceSummary.FontWeight = FontWeights.SemiBold;
            appearanceSummary.TextWrapping = TextWrapping.Wrap;
            AutomationProperties.SetLiveSetting(appearanceSummary, AutomationLiveSetting.Polite);
            effects.Children.Add(appearanceSummary);
            effects.Children.Add(Section("불투명도"));
            var opacityOptions = new WrapPanel();
            foreach (var percent in ProPigWindow.OpacityStops)
            {
                var option = Choice($"{percent}%", "WidgetOpacity", () => setWindow(options => ProPigWindow.WithOpacity(options, percent)));
                AutomationProperties.SetName(option, $"창 불투명도 {percent}%");
                if (percent < 100) option.ToolTip = "선택하면 단색 배경으로 적용됩니다.";
                opacities.Add(percent, option);
                opacityOptions.Children.Add(option);
            }
            effects.Children.Add(opacityOptions);
            effects.Children.Add(Section("배경 효과"));
            var backdropOptions = new WrapPanel();
            foreach (var (backdrop, label) in new[] { (WidgetBackdrop.Solid, "기본"), (WidgetBackdrop.Mica, "Mica"), (WidgetBackdrop.Acrylic, "Acrylic") })
            {
                if (entry.Surface == DesktopSurface.QuickLauncher && backdrop != WidgetBackdrop.Solid) continue;
                var option = Choice(label, "WidgetBackdrop", () => setWindow(options => options with
                {
                    Backdrop = backdrop,
                    OpacityPercent = backdrop == WidgetBackdrop.Solid ? options.OpacityPercent : 100
                }));
                if (backdrop != WidgetBackdrop.Solid)
                    option.ToolTip = "Windows 11에서 창 불투명도 100%로 적용됩니다.";
                backdrops.Add(backdrop, option);
                backdropOptions.Children.Add(option);
            }
            effects.Children.Add(backdropOptions);
            effects.Children.Add(Hint(entry.Surface == DesktopSurface.QuickLauncher
                ? "캐릭터 주변은 투명하게 유지됩니다. 런처 설정의 그뚠이 탭에서 테마와 강조색을 바꿉니다."
                : "Mica·Acrylic은 불투명도 100%에서 적용됩니다. 클릭 통과 또는 마우스 올림으로 흐려지는 동안은 기본 배경을 사용합니다."));
            appearance.Children.Add(new Border { BorderBrush = (Brush)Application.Current.FindResource("HabitLine"),
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Child = effects });
        }

        clearWhenActive = Check("사용 중에는 불투명하게", enabled => setWindow(o => o with { ClearWhenActive = enabled }));
        AutomationProperties.SetAutomationId(clearWhenActive, "WidgetClearWhenActive");
        clearWhenActive.ToolTip = "클릭하거나 키보드로 조작하는 동안 글자를 선명하게 표시합니다. 다른 창을 선택하면 원래 농도로 돌아갑니다.";
        appearance.Children.Add(clearWhenActive);
        dimWhenIdle = Check("사용하지 않을 때 흐리게", enabled => setWindow(o => ProPigWindow.WithIdleDim(o,enabled)));
        AutomationProperties.SetAutomationId(dimWhenIdle,"WidgetDimWhenIdle");
        dimWhenIdle.ToolTip = "다른 창에서 작업할 때 흐려지고, 마우스를 올리거나 노브로 선택하면 돌아옵니다. 마우스를 올리면 흐리게 표시는 꺼집니다.";
        appearance.Children.Add(dimWhenIdle);
        if (entry.Surface != DesktopSurface.QuickLauncher && !PcMiraBoxModel.IsDeck(entry.Surface))
        {
            headerCharacter = Check("제목줄에 그뚠이 표시", enabled => setWindow(o => o with { HideHeaderCharacter = !enabled }));
            AutomationProperties.SetAutomationId(headerCharacter, "WidgetHeaderCharacter");
            headerCharacter.ToolTip = "끄면 같은 위치의 설정 버튼을 톱니바퀴로 표시합니다.";
            appearance.Children.Add(headerCharacter);
        }
        if (actions.AppearanceTransfer is { } transfer)
        {
            appearanceCopy = new WidgetAppearanceCopyPanel(transfer);
            appearance.Children.Add(appearanceCopy);
        }
        var reset = new Button { Content = "글자 크기·표시 항목 초기화", Style = (Style)Application.Current.FindResource("HabitButton") };
        reset.Click += (_, _) => Change(resetDisplay);
        if (embedded)
        {
            var behaviorFold = new Expander { Header = "창 동작", Content = behavior, Margin = new Thickness(0, 8, 0, 0) };
            behaviorFold.SetResourceReference(Control.ForegroundProperty, "HabitText");
            AutomationProperties.SetAutomationId(behaviorFold, "XLWidgetBehavior");
            reset.Style = ChipStyle;
            behavior.Children.Add(reset);
            Children.Add(new StackPanel { Children = { display, specific, appearance, behaviorFold, globalAppearance } });
        }
        else
        {
            var done = new Button { Content = "닫기", Style = (Style)Application.Current.FindResource("HabitPrimaryButton"), MinWidth = 72,
                HorizontalAlignment = HorizontalAlignment.Right };
            done.Click += (_, _) => close?.Invoke();
            DockPanel.SetDock(reset, Dock.Left);
            var footer = new Border { Padding = new Thickness(16, 9, 16, 10), BorderThickness = new Thickness(0, 1, 0, 0),
                BorderBrush = (Brush)Application.Current.FindResource("HabitLine"),
                Child = new DockPanel { Children = { reset, done } } };
            DockPanel.SetDock(footer, Dock.Bottom);
            Children.Add(footer);
            Children.Add(tabs);
        }

        StackPanel AddTab(string name)
        {
            var panel = new StackPanel { Margin = new Thickness(18, 8, 12, 14) };
            var scroll = new ScrollViewer { Content = panel, Style = (Style)Application.Current.FindResource("HabitScrollViewer") };
            tabs.Items.Add(new TabItem { Header = name, Content = scroll, Style = (Style)Application.Current.FindResource("WidgetSettingsTab") });
            return panel;
        }

        TextBlock Hint(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 12,
            Foreground = muted, Margin = new Thickness(0, 4, 0, 3) };

        void AddPart(Panel panel, WidgetPart part)
        {
            var option = Check(part.Label, value => setPart(part.Key, value));
            ToolTipService.SetShowOnDisabled(option, true);
            parts.Add(part.Key, option);
            panel.Children.Add(option);
            if (part.Key == "memory-details" && memoryHelp != null)
            {
                option.Margin = new Thickness(24, 0, 0, 0);
                panel.Children.Add(memoryHelp);
            }
        }
    }

    internal void SelectTab(WidgetSettingsTab tab) => tabs.SelectedIndex = (int)tab;

    internal void Refresh(DesktopWidgetPlacement placement, Size currentSize, bool isOpen, bool editingLayout = false, bool hidden = false)
    {
        saveHint.Text = editingLayout ? isOpen ? "위치와 창 크기는 배치 완료를 누르면 저장됩니다."
            : "창 크기를 배치하려면 먼저 위젯을 여세요." : "변경 즉시 적용 · 자동 저장";
        showWidget.Content = embedded ? isOpen && !hidden ? "숨기기" : "보이기" : hidden ? "다시 표시" : isOpen ? "창 찾기" : "열기";
        if (embedded)
        {
            saveHint.Text = (hidden ? "숨김" : isOpen ? "● 열림" : "○ 닫힘") + " · 자동 저장";
            moveButton!.IsEnabled = isOpen && !hidden && !placement.Window.LockPosition && MoveToExecutionScreen != null;
        }
        AutomationProperties.SetName(showWidget, $"{Entry.Label} {showWidget.Content}");
        bool matchesPreset = false;
        foreach (var (size, option) in sizes)
        {
            bool selected = Math.Abs(currentSize.Width - size.Width) < 1 && Math.Abs(currentSize.Height - size.Height) < 1;
            option.IsChecked = selected;
            option.IsEnabled = !placement.Window.LockPosition && (!editingLayout || isOpen);
            matchesPreset |= selected;
        }
        dimensions.Text = $"{(matchesPreset ? "현재 크기" : "사용자 지정")}   {currentSize.Width:0} × {currentSize.Height:0}";
        var scale = WidgetPresentation.ValidScale(placement.ScalePercent);
        foreach (var (percent, choice) in scales) choice.IsChecked = percent == scale;
        customScale.Visibility = scales.ContainsKey(scale) ? Visibility.Collapsed : Visibility.Visible;
        customScale.Text = $"현재 {scale}%";
        var options = placement.Window;
        deckPreferences?.Refresh(options);
        appearanceCopy?.SetSourceOpacity(options.OpacityPercent);
        alwaysOnTop.IsChecked = options.AlwaysOnTop;
        hideTaskbar.IsChecked = options.HideFromTaskbar;
        lockPosition.IsChecked = options.LockPosition;
        clickThrough.IsChecked = options.ClickThrough;
        dimOnHover.IsChecked = options.DimOnHover;
        dimWhenIdle.IsChecked = options.DimWhenIdle;
        clearWhenActive.IsChecked = options.ClearWhenActive;
        if (headerCharacter != null) headerCharacter.IsChecked = !options.HideHeaderCharacter;
        if (hardwareDetails != null) hardwareDetails.IsChecked = placement.SystemHardwareAlwaysExpanded;
        if (embedded) RefreshCompactAppearance(placement);
        else
        {
            var opacity = Math.Clamp(options.OpacityPercent, 10, 100);
            foreach (var (percent, choice) in opacities) choice.IsChecked = percent == opacity;
            var materialsSupported = OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621);
            var activeBackdrop = opacity == 100 && materialsSupported ? options.Backdrop : WidgetBackdrop.Solid;
            var background = backdrops.GetValueOrDefault(activeBackdrop, backdrops[WidgetBackdrop.Solid]);
            background.IsChecked = true;
            appearanceSummary.Text = $"{background.Content} · 불투명도 {opacity}%";
            foreach (var (appearance, option) in backdrops)
            {
                option.IsEnabled = appearance == WidgetBackdrop.Solid || materialsSupported;
                if (appearance == WidgetBackdrop.Solid) continue;
                var help = materialsSupported ? "선택하면 불투명도를 100%로 맞춥니다." : "Windows 11 22H2 이상에서 사용할 수 있습니다.";
                option.ToolTip = help;
                ToolTipService.SetShowOnDisabled(option, true);
                AutomationProperties.SetHelpText(option, help);
            }
        }
        if (memoryHelp != null)
        {
            var selected = WidgetPresentation.SelectedSystemView(placement);
            systemViews[WidgetPresentation.CustomSystemView].IsEnabled = WidgetPresentation.HasCustomSystemView(placement);
            foreach (var (label, option) in systemViews) option.IsChecked = label == selected;
            memoryHelp!.Visibility = placement.IsVisible("memory") ? Visibility.Collapsed : Visibility.Visible;
        }
        foreach (var (mode, option) in displayModes) option.IsChecked = mode.Matches(Entry.Id,placement);
        foreach (var (key, option) in parts)
        {
            option.IsChecked = placement.IsVisible(key);
            var memoryHidden = key == "memory-details" && !placement.IsVisible("memory");
            var noMetrics = key == "usage-history" && !placement.IsVisible("cpu") && !placement.IsVisible("gpu") && !placement.IsVisible("memory");
            option.IsEnabled = !memoryHidden && !noMetrics;
            option.ToolTip = memoryHidden ? "메모리를 표시하면 RAM 상세 항목을 선택할 수 있습니다."
                : noMetrics ? "CPU, GPU 또는 메모리를 표시하면 그래프를 선택할 수 있습니다." : null;
            AutomationProperties.SetHelpText(option, option.ToolTip as string ?? "");
        }
    }

    private static TextBlock Section(string text) => new() { Text = text, FontSize = 14, FontWeight = FontWeights.SemiBold,
        Margin = new Thickness(0, 16, 0, 6) };

    private RadioButton Choice(string label, string group, Action change)
    {
        var option = new RadioButton { Content = label, GroupName = group, Style = (Style)Application.Current.FindResource("WidgetChoice") };
        AutomationProperties.SetName(option, label);
        option.Click += (_, _) => Change(change);
        return option;
    }

    private CheckBox Check(string label, Action<bool> change)
    {
        var option = new CheckBox { Content = label, Style = (Style)Application.Current.FindResource("HabitOption"), MinHeight = 34 };
        AutomationProperties.SetName(option, label);
        option.Click += (_, _) => Change(() => change(option.IsChecked == true));
        return option;
    }
}
