using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace ProPig.Habits;

internal sealed class WidgetAppearanceCopyPanel : Expander
{
    internal void SetSourceOpacity(int percent)
    {
        Header = $"다른 위젯에 적용 · 불투명도 {Math.Clamp(percent, 10, 100)}%";
        AutomationProperties.SetName(this, (string)Header);
    }

    internal WidgetAppearanceCopyPanel(WidgetAppearanceTransfer service)
    {
        Header = "다른 위젯에 같은 투명도 적용";
        Margin = new Thickness(0, 8, 0, 8);
        SetResourceReference(ForegroundProperty, "HabitText");
        AutomationProperties.SetAutomationId(this, "WidgetCopyAppearance");
        var stack = new StackPanel { Margin = new Thickness(6, 4, 0, 4) };
        Content = stack;
        var hint = new TextBlock { Text = "투명도와 사용 중·대기 중 표시 설정을 복사합니다. 위치·크기와 클릭 통과 설정은 유지합니다.",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 5), FontSize = 12 };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "HabitMuted");
        stack.Children.Add(hint);
        var selectOpen = Button("열린 위젯 선택", "WidgetCopySelectOpen");
        var all = Button("전체 선택", "WidgetCopySelectAll");
        var select = new WrapPanel { Children = { selectOpen, all } };
        stack.Children.Add(select);
        var targets = new StackPanel();
        stack.Children.Add(targets);
        var apply = Button("선택한 위젯에 적용", "WidgetCopyApply");
        var undo = Button("되돌리기", "WidgetCopyUndo");
        undo.Visibility = Visibility.Collapsed;
        stack.Children.Add(new WrapPanel { Children = { apply, undo } });
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0), FontSize = 12 };
        status.SetResourceReference(TextBlock.ForegroundProperty, "HabitText");
        AutomationProperties.SetAutomationId(status, "WidgetCopyStatus");
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        stack.Children.Add(status);
        var boxes = new Dictionary<WidgetAppearanceRecipient, CheckBox>();
        Func<WidgetAppearanceUndo>? revert = null;

        void Count()
        {
            var n = boxes.Values.Count(x => x.IsChecked == true);
            apply.IsEnabled = n > 0;
            apply.Content = n > 0 ? $"선택한 {n}개에 적용" : "선택한 위젯에 적용";
            all.Content = n > 0 && n == boxes.Count ? "선택 해제" : "전체 선택";
        }
        void Select(Func<WidgetAppearanceRecipient, bool> which)
        {
            foreach (var (row, check) in boxes) check.IsChecked = which(row);
            Count();
        }
        selectOpen.Click += (_, _) => Select(row => row.IsOpen);
        all.Click += (_, _) => { var anyOff = boxes.Values.Any(c => c.IsChecked != true); Select(_ => anyOff); };
        Expanded += (_, e) =>
        {
            if (e.OriginalSource != this) return;
            var selected = boxes.Where(x => x.Value.IsChecked == true).Select(x => x.Key.Id).ToHashSet(StringComparer.Ordinal);
            targets.Children.Clear(); boxes.Clear();
            foreach (var row in service.List().OrderByDescending(x => x.IsOpen))
            {
                var option = new CheckBox { Content = row.Name + (row.IsOpen ? " · 열림" : ""), IsChecked = selected.Contains(row.Id),
                    MinHeight = 28, VerticalContentAlignment = VerticalAlignment.Center };
                option.SetResourceReference(StyleProperty, "HabitOption");
                AutomationProperties.SetAutomationId(option, WidgetEntry.Listed.Any(entry => entry.Id == row.Id)
                    ? "WidgetCopyTarget-" + row.Id : $"WidgetCopyTargetMemo{boxes.Count}");
                boxes.Add(row, option);
                option.Checked += (_, _) => Count();
                option.Unchecked += (_, _) => Count();
                targets.Children.Add(option);
            }
            selectOpen.IsEnabled = boxes.Keys.Any(row => row.IsOpen);
            all.IsEnabled = boxes.Count != 0;
            if (boxes.Count == 0) status.Text = "같은 설정을 적용할 다른 위젯이 없습니다.";
            Count();
        };
        apply.Click += (_, _) =>
        {
            var result = service.Apply(boxes.Where(x => x.Value.IsChecked == true).Select(x => x.Key.Id).ToArray());
            status.Text = result.Message;
            if (result.Undo != null) { revert = result.Undo; undo.Visibility = Visibility.Visible; }
        };
        undo.Click += (_, _) =>
        {
            if (revert == null) return;
            var result = revert();
            status.Text = result.Message;
            if (!result.Retry) { revert = null; undo.Visibility = Visibility.Collapsed; apply.Focus(); }
        };
        Count();
        static Button Button(string label, string id)
        {
            var button = new Button { Content = label, Margin = new Thickness(0, 2, 4, 2) };
            button.SetResourceReference(StyleProperty, "HabitButton");
            AutomationProperties.SetAutomationId(button, id);
            return button;
        }
    }
}
