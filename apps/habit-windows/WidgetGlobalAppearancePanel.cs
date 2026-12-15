using System.Windows;
using System.Windows.Controls;

namespace ProPig.Habits;

internal sealed record WidgetGlobalAppearance(WidgetTheme? Theme, string? Accent, string? Font);

internal sealed class WidgetGlobalAppearancePanel : StackPanel
{
    private readonly ComboBox theme = WidgetSettingsPanel.CompactPicker("전체 테마"),
        accent = WidgetSettingsPanel.CompactPicker("전체 강조색"), font = WidgetSettingsPanel.CompactPicker("전체 글꼴");
    private readonly Func<WidgetGlobalAppearance> read;
    private readonly Func<WidgetTheme> effective;
    private readonly Action<WidgetGlobalAppearance> apply;
    private WidgetTheme? accentTheme;
    private bool painting;

    internal WidgetGlobalAppearancePanel(Style chip, Func<WidgetGlobalAppearance> read, Func<WidgetTheme> effective,
        Action<WidgetGlobalAppearance> apply, Action back)
    {
        this.read = read;
        this.effective = effective;
        this.apply = apply;
        var returnButton = new Button { Content = "‹ 위젯 설정", Style = chip, HorizontalAlignment = HorizontalAlignment.Left };
        returnButton.Click += (_, _) => back();
        Children.Add(returnButton);
        AddRow("전체 테마", theme);
        foreach (var (value, label) in WidgetSettingsPanel.Themes)
            theme.Items.Add(new ComboBoxItem { Tag = value, Content = value == null ? "기본값 따르기" : label });
        AddRow("전체 강조색", accent);
        AddRow("전체 글꼴", font);
        font.Items.Add(new ComboBoxItem { Content = "제품 기본값" });
        foreach (var item in WidgetAppearance.Fonts)
            font.Items.Add(new ComboBoxItem { Content = item.Label, Tag = item.Name });
        theme.SelectionChanged += (_, _) => Save();
        accent.SelectionChanged += (_, _) => Save();
        font.SelectionChanged += (_, _) => Save();
        RefreshChoices();
    }

    private void AddRow(string caption, ComboBox field)
    {
        var label = new TextBlock { Text = caption, Margin = new Thickness(0, 8, 0, 2) };
        label.SetResourceReference(TextBlock.ForegroundProperty, "HabitText");
        System.Windows.Automation.AutomationProperties.SetLabeledBy(field, label);
        Children.Add(label);
        Children.Add(field);
    }

    internal void RefreshChoices()
    {
        var settings = read();
        var current = effective();
        painting = true;
        try
        {
            Select(theme, settings.Theme);
            if (accentTheme != current)
            {
                accentTheme = current;
                accent.Items.Clear();
                accent.Items.Add(new ComboBoxItem { Content = "테마 기본값" });
                var palette = new ResourceDictionary
                {
                    Source = new Uri($"pack://application:,,,/ProPig.Habits;component/Themes/Geuttun.{current}.xaml")
                };
                foreach (var item in WidgetAppearance.AccentOptions(current, palette))
                    accent.Items.Add(new ComboBoxItem { Content = item.Preset.Label, Tag = item.Preset.Id });
            }
            Select(accent, settings.Accent);
            Select(font, settings.Font);
        }
        finally { painting = false; }

        static void Select(ComboBox field, object? tag) =>
            field.SelectedItem = field.Items.OfType<ComboBoxItem>().FirstOrDefault(item => Equals(item.Tag, tag)) ?? field.Items[0];
    }

    private void Save()
    {
        if (painting) return;
        apply(new((theme.SelectedItem as ComboBoxItem)?.Tag as WidgetTheme?,
            (accent.SelectedItem as ComboBoxItem)?.Tag as string, (font.SelectedItem as ComboBoxItem)?.Tag as string));
    }
}
