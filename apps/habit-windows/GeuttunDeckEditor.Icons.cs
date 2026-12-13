using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace ProPig.Habits;

internal static partial class GeuttunDeckEditor
{
    internal static Expander IconGallery(Style chip, Action<string> pick, bool multiple = false)
    {
        var section = new Expander { Header = multiple ? "선택한 키 아이콘 변경" : "아이콘 찾기", Margin = new(0, 4, 0, 6) };
        section.SetResourceReference(Control.ForegroundProperty, "HabitText");
        AutomationProperties.SetAutomationId(section, multiple ? "XLMultiIcons" : "XLIconGallery");
        section.Expanded += (_, _) =>
        {
            if (section.Content != null) return;
            var search = Field("아이콘 검색", "", 32);
            search.ToolTip = "아이콘 이름 검색 · 메모, 시계, folder";
            var items = new WrapPanel { Margin = new(0, 4, 0, 0) };
            var hint = new TextBlock { Text = "검색 결과가 없어요.", Visibility = Visibility.Collapsed };
            hint.SetResourceReference(TextBlock.ForegroundProperty, "HabitMuted");
            foreach (var symbol in Symbols)
            {
                var button = Command(symbol.Name, () => pick(symbol.Id), secondaryStyle: chip);
                var face = new StackPanel();
                face.Children.Add(Graphic(symbol.Id, 16));
                face.Children.Add(new TextBlock { Text = symbol.Name, FontSize = 11, Margin = new(0, 3, 0, 0),
                    HorizontalAlignment = HorizontalAlignment.Center });
                button.Tag = symbol.Id;
                button.ToolTip = symbol.Name;
                button.Content = face;
                button.MinWidth = 45;
                button.Padding = new(4);
                AutomationProperties.SetAutomationId(button, "XLIcon-" + symbol.Id);
                items.Children.Add(button);
            }
            search.TextChanged += (_, _) =>
            {
                var query = search.Text.Trim();
                bool any = false;
                foreach (Button button in items.Children)
                {
                    bool show = $"{button.Tag} {button.ToolTip}".Contains(query, StringComparison.OrdinalIgnoreCase);
                    button.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
                    any |= show;
                }
                hint.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
            };
            var label = new Label { Content = "아이콘 검색", Target = search, FontSize = 11, Padding = new(0, 2, 0, 2) };
            label.SetResourceReference(Control.ForegroundProperty, "HabitMuted");
            var content = new StackPanel { Children = { label, search, items, hint } };
            if (multiple)
            {
                var note = new TextBlock { Text = "빈 키와 직접 넣은 이미지는 유지됩니다.", TextWrapping = TextWrapping.Wrap, FontSize = 11 };
                note.SetResourceReference(TextBlock.ForegroundProperty, "HabitMuted");
                content.Children.Add(note);
            }
            section.Content = content;
        };
        return section;
    }
}
