using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace ProPig.Habits;

internal sealed partial class HabitApp
{
    internal WidgetThemeResources ThemeResources { get; } = new(Application.Current);
    private readonly List<(WidgetTheme? Theme, RadioButton Option)> themeOptions = [];

    private FrameworkElement MakeThemePicker()
    {
        var choicesPanel = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
        foreach (var (theme, label) in new (WidgetTheme? Theme, string Label)[]
        {
            (null, "기본값 따르기"),
            (WidgetTheme.NeonGlass, "네온 글래스"), (WidgetTheme.Calm, "차분"),
            (WidgetTheme.Paper, "페이퍼"), (WidgetTheme.Minimal, "미니멀")
        })
        {
            var option = new RadioButton
            {
                Content = label, GroupName = "WidgetTheme", IsChecked = theme == choices.Theme,
                Style = (Style)Application.Current.FindResource("WidgetChoice")
            };
            option.Click += (_, _) => SetWidgetTheme(theme);
            themeOptions.Add((theme, option));
            choicesPanel.Children.Add(option);
        }
        var heading = Text("위젯 테마", 13);
        heading.FontWeight = FontWeights.SemiBold;
        AutomationProperties.SetLabeledBy(choicesPanel, heading);
        return new StackPanel { Margin = new Thickness(16, 4, 16, 0), Children = { heading, choicesPanel } };
    }

    private void SetWidgetTheme(WidgetTheme? theme)
    {
        if (theme == choices.Theme && (theme != null || choices.StoredTheme == null)) return;
        try { SaveChoices(settings => settings.Theme = theme); }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or JsonException)
        {
            SelectCurrentTheme();
            MessageBox.Show(main, "테마를 저장할 수 없습니다. 잠시 후 다시 선택해 주세요.", "그뚠뎃 · 위젯 테마",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        ApplyWidgetTheme();
    }

    private void ApplyWidgetTheme()
    {
        ThemeResources.Apply(WidgetThemes.Resolve(choices.Theme));
        SelectCurrentTheme();
    }

    private void SelectCurrentTheme()
    {
        foreach (var (theme, option) in themeOptions) option.IsChecked = theme == choices.Theme;
    }
}
