using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace ProPig.Habits;

internal sealed partial class WidgetSettingsPanel
{
    private readonly bool embedded;
    private readonly StackPanel specific = new(), globalAppearance = new();
    private readonly ComboBox backgroundStyle = new(), widgetTheme = new(), widgetAccent = new();
    private readonly TextBlock backgroundHelp = new();
    private readonly Dictionary<WidgetTheme, IReadOnlyList<WidgetAccentVariant>> themeAccents = new();
    private Button? moveButton;
    private WidgetTheme? accentListTheme;
    private bool refreshing;
    private Style? ChipStyle { get; }
    internal Action? MoveToExecutionScreen { get; set; }
    internal Action<ControlTheme?>? SetTheme { get; set; }
    internal Func<WidgetTheme>? GlobalTheme { get; set; }
    internal Action<WidgetClockOptions>? SetClock { get; set; }
    internal Action? RefreshDetails { get; set; }
    internal Action<Action>? RunChange { get; set; }

    private void Change(Action action)
    {
        if (RunChange is { } run) run(action);
        else action();
    }
    private readonly ComboBox clockFormat = new();
    private readonly CheckBox clockSeconds = new();
    private static readonly (string Label, WidgetBackdrop Material, int Opacity)[] Backgrounds =
    [
        ("기본", WidgetBackdrop.Solid, 100), ("Mica", WidgetBackdrop.Mica, 100),
        ("Acrylic", WidgetBackdrop.Acrylic, 100), ("반투명 85%", WidgetBackdrop.Solid, 85),
        ("반투명 70%", WidgetBackdrop.Solid, 70), ("반투명 55%", WidgetBackdrop.Solid, 55)
    ];
    internal static readonly (WidgetTheme? Theme, string Label)[] Themes =
    [
        (null, "전체와 같이"), (WidgetTheme.NeonGlass, "네온 글래스"), (WidgetTheme.Calm, "차분"),
        (WidgetTheme.Paper, "페이퍼"), (WidgetTheme.Minimal, "미니멀")
    ];

    internal Button? FirstSetting => embedded ? showWidget : null;

    internal void SetSpecificContent(FrameworkElement? content)
    {
        if (content == null) return;
        specific.Children.Add(content);
    }

    internal void SetGlobalAppearanceAction(Action show) =>
        globalAppearance.Children.Add(SmallButton("전체 테마·글꼴…", show));

    private Button SmallButton(string caption, Action action)
    {
        var button = new Button { Content = caption, Style = ChipStyle ?? (Style)Application.Current.FindResource("HabitButton"),
            Margin = new Thickness(0, 3, 0, 2), HorizontalAlignment = HorizontalAlignment.Left };
        button.Click += (_, _) => Change(action);
        return button;
    }

    internal static ComboBox CompactPicker(string name)
    {
        var choices = new ComboBox { MinHeight = 25, MaxDropDownHeight = 240 };
        choices.SetResourceReference(StyleProperty, "WidgetWeatherCities");
        AutomationProperties.SetName(choices, name);
        return choices;
    }

    private static void AddPicker(StackPanel host, string name, ComboBox choices)
    {
        var label = new TextBlock { Text = name, Margin = new Thickness(0, 4, 0, 2) };
        label.SetResourceReference(TextBlock.ForegroundProperty, "HabitText");
        choices.SetResourceReference(StyleProperty, "WidgetWeatherCities");
        AutomationProperties.SetName(choices, name);
        AutomationProperties.SetLabeledBy(choices, label);
        host.Children.Add(label);
        host.Children.Add(choices);
    }

    private void AddCompactAppearance(StackPanel appearance, Action<Func<WidgetWindowOptions, WidgetWindowOptions>> change)
    {
        AddPicker(appearance, "배경", backgroundStyle);
        foreach (var choice in Backgrounds) backgroundStyle.Items.Add(new ComboBoxItem { Content = choice.Label, Tag = choice });
        backgroundStyle.SelectionChanged += (_, _) =>
        {
            if (!refreshing && backgroundStyle.SelectedItem is ComboBoxItem { Tag: ValueTuple<string, WidgetBackdrop, int> choice })
                Change(() => change(window => window with { Backdrop = choice.Item2, OpacityPercent = choice.Item3 }));
        };
        backgroundHelp.TextWrapping = TextWrapping.Wrap;
        backgroundHelp.FontSize = 11;
        backgroundHelp.SetResourceReference(TextBlock.ForegroundProperty, "HabitMuted");
        appearance.Children.Add(backgroundHelp);
        AddPicker(appearance, "테마", widgetTheme);
        foreach (var (theme, label) in Themes) widgetTheme.Items.Add(new ComboBoxItem { Content = label, Tag = theme });
        AddPicker(appearance, "강조색", widgetAccent);
        widgetTheme.SelectionChanged += (_, _) =>
        {
            if (refreshing || widgetTheme.SelectedItem is not ComboBoxItem item) return;
            var theme = item.Tag as WidgetTheme?;
            var accent = (widgetAccent.SelectedItem as ComboBoxItem)?.Tag as string;
            var colors = AccentOptions(theme ?? GlobalTheme?.Invoke() ?? WidgetTheme.NeonGlass);
            Change(() => SetTheme?.Invoke(ThemeValue(theme, colors.Any(option => option.Preset.Id == accent) ? accent : null)));
        };
        widgetAccent.SelectionChanged += (_, _) =>
        {
            if (refreshing || widgetAccent.SelectedItem is not ComboBoxItem { IsEnabled: true } item) return;
            Change(() => SetTheme?.Invoke(ThemeValue((widgetTheme.SelectedItem as ComboBoxItem)?.Tag as WidgetTheme?, item.Tag as string)));
        };

        if (Entry.Id != "clock") return;
        specific.Children.Add(Section("시계·날씨"));
        AddPicker(specific, "시계 형식", clockFormat);
        clockFormat.Items.Add("24시간");
        clockFormat.Items.Add("12시간");
        clockFormat.SelectionChanged += (_, _) => ChangeClock();
        clockSeconds.Content = "초 표시";
        clockSeconds.SetResourceReference(StyleProperty, "HabitOption");
        clockSeconds.Click += (_, _) => ChangeClock();
        specific.Children.Add(clockSeconds);
    }

    private void ChangeClock()
    {
        if (!refreshing) Change(() => SetClock?.Invoke(new(clockFormat.SelectedIndex == 1, clockSeconds.IsChecked != true)));
    }

    private static ControlTheme? ThemeValue(WidgetTheme? theme, string? accent) =>
        theme == null && accent == null ? null : new(theme is { } value ? WidgetThemes.Id(value) : null, accent);

    internal IReadOnlyList<WidgetAccentVariant> AccentOptions(WidgetTheme theme)
    {
        if (!themeAccents.TryGetValue(theme, out var variants)) themeAccents[theme] = variants = WidgetAppearance.AccentOptions(theme,
            new ResourceDictionary { Source = new Uri($"pack://application:,,,/ProPig.Habits;component/Themes/Geuttun.{theme}.xaml") });
        return variants;
    }

    internal void RefreshCompactAppearance(DesktopWidgetPlacement placement, bool? highContrast = null)
    {
        refreshing = true;
        try
        {
            var contrast = highContrast ?? SystemParameters.HighContrast;
            var materials = OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621);
            backgroundStyle.IsEnabled = !contrast;
            foreach (ComboBoxItem item in backgroundStyle.Items)
                item.IsEnabled = ((ValueTuple<string, WidgetBackdrop, int>)item.Tag).Item2 == WidgetBackdrop.Solid || materials;
            var index = Array.FindIndex(Backgrounds, item => item.Material == placement.Window.Backdrop && item.Opacity == placement.Window.OpacityPercent);
            backgroundStyle.SelectedIndex = index;
            backgroundHelp.Text = contrast ? "고대비 모드에서는 Windows 배경을 사용해요." :
                index < 0 ? $"현재 불투명도 {placement.Window.OpacityPercent}%" : "";
            backgroundHelp.Visibility = backgroundHelp.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

            var theme = WidgetThemes.Parse(placement.ControlTheme?.Theme);
            widgetTheme.SelectedIndex = Array.FindIndex(Themes, item => item.Theme == theme);
            var effective = theme ?? GlobalTheme?.Invoke() ?? WidgetTheme.NeonGlass;
            if (effective != accentListTheme)
            {
                accentListTheme = effective;
                widgetAccent.Items.Clear();
                widgetAccent.Items.Add(new ComboBoxItem { Content = "테마 기본값" });
                foreach (var option in AccentOptions(effective))
                    widgetAccent.Items.Add(new ComboBoxItem { Content = option.Preset.Label, Tag = option.Preset.Id });
            }
            widgetAccent.SelectedItem = widgetAccent.Items.OfType<ComboBoxItem>()
                .FirstOrDefault(option => Equals(option.Tag, placement.ControlTheme?.Accent)) ?? widgetAccent.Items[0];
            if (Entry.Id == "clock")
            {
                clockFormat.SelectedIndex = placement.ClockOptions?.TwelveHour == true ? 1 : 0;
                clockSeconds.IsChecked = placement.ClockOptions?.HideSeconds != true;
            }
        }
        finally { refreshing = false; }
        RefreshDetails?.Invoke();
    }
}
