using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace ProPig.Habits;

// Both character menus use the same targets. Each owner keeps its own theme and save path.
internal static class CharacterProfilePicker
{
    internal static FrameworkElement Create(IReadOnlyList<(string Id, string Name)> profiles, string active,
        string prefix, Func<string, string, string, Action, bool, Button> makeButton, Action<string> select)
    {
        // Give long, similar names room for their distinguishing suffix (e.g. "업무 … (2)").
        var wide = profiles.Any(p => p.Name.Length > 9);
        var columns = profiles.Count == 1 || wide ? 1 : 2;
        var grid = new UniformGrid { Columns = columns };
        AutomationProperties.SetName(grid, "프로필 전환");
        KeyboardNavigation.SetDirectionalNavigation(grid, KeyboardNavigationMode.Contained);
        Button? current = null;
        foreach (var (id, name) in profiles)
        {
            bool selected = id == active;
            var hint = selected ? name + " · 현재 프로필" : name + " 프로필로 전환";
            var choice = makeButton(name, prefix + id, hint, () => { if (!selected) select(id); }, selected);
            choice.Tag = id;
            choice.MinHeight = 32;
            choice.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            choice.ToolTip = hint;
            AutomationProperties.SetName(choice, hint);
            var row = new DockPanel { LastChildFill = true };
            if (selected)
            {
                current = choice;
                choice.TabIndex = 0;
                AutomationProperties.SetItemStatus(choice, "선택됨");
                row.Children.Add(new TextBlock { Text = "✓", Margin = new(0,0,5,0), VerticalAlignment = VerticalAlignment.Center });
            }
            row.Children.Add(new TextBlock { Text = name, FontSize = 12, VerticalAlignment = VerticalAlignment.Center,
                FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal,
                TextWrapping = wide ? TextWrapping.Wrap : TextWrapping.NoWrap,
                MaxHeight = 34, TextTrimming = TextTrimming.CharacterEllipsis });
            choice.Content = row;
            grid.Children.Add(choice);
        }
        if (profiles.Count <= columns * 2) return grid;
        var list = new ScrollViewer { Content = grid, MaxHeight = wide ? 140 : 108, Focusable = false,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        list.SetResourceReference(FrameworkElement.StyleProperty, "HabitScrollViewer");
        // Keep saved order, including a current profile on the last row. Do not scroll the entire settings sheet.
        list.Loaded += (_, _) =>
        {
            if (current?.IsVisible == true)
                list.ScrollToVerticalOffset(current.TranslatePoint(new Point(), grid).Y);
        };
        return list;
    }
}
