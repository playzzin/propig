using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Microsoft.Win32;

namespace ProPig.Habits;

internal static class PcDockEditor
{
    internal static PcDockEdit? Edit(Window owner, PcDockRow[] rows)
    {
        var window = Dialog(owner, "바로가기 독 편집", 440, 545);
        var body = new DockPanel { Margin = new Thickness(14) };
        var actions = Toolbar(body, Dock.Top);
        var footer = Toolbar(body, Dock.Bottom);
        var list = new ListBox { SelectionMode = SelectionMode.Single };
        list.SetResourceReference(Control.BackgroundProperty, "HabitWidgetSurface");
        AutomationProperties.SetName(list, "바로가기 목록");

        void Add(PcDockRow row)
        {
            var check = new CheckBox { Content = row.Item.Label, IsChecked = row.Visible, Margin = new Thickness(2, 3, 0, 3) };
            check.SetResourceReference(Control.ForegroundProperty, "HabitText");
            var item = new ListBoxItem { Content = check, Tag = row, ToolTip = row.Item.Label };
            check.GotFocus += (_, _) => list.SelectedItem = item;
            list.Items.Add(item);
        }
        foreach (var row in rows) Add(row);

        void AddCustom(string kind)
        {
            if (list.Items.Cast<ListBoxItem>().Count(item => ((PcDockRow)item.Tag).Custom != null) >= PcDockLayout.CustomLimit) return;
            string? target = null;
            string? label = null;
            if (kind == "app")
            {
                var picker = new OpenFileDialog { Title = "Windows 앱 선택", Filter = "실행 파일 및 바로가기|*.exe;*.lnk", CheckFileExists = true };
                if (picker.ShowDialog(window) != true) return;
                target = picker.FileName;
                label = Path.GetFileNameWithoutExtension(target);
            }
            else if (kind == "folder")
            {
                var picker = new OpenFolderDialog { Title = "폴더 선택" };
                if (picker.ShowDialog(window) != true) return;
                target = picker.FolderName;
                label = Path.GetFileName(Path.TrimEndingDirectorySeparator(target));
            }
            if (NewShortcut(window, kind, target, label) is not { } entry) return;
            Add(PcDockLayout.CustomRow(entry));
            list.SelectedIndex = list.Items.Count - 1;
            list.ScrollIntoView(list.SelectedItem);
        }

        var addWeb = AddButton(actions, "웹 주소 추가", () => AddCustom("web"));
        var addApp = AddButton(actions, "앱 추가", () => AddCustom("app"));
        var addFolder = AddButton(actions, "폴더 추가", () => AddCustom("folder"));

        void Move(int direction)
        {
            var index = list.SelectedIndex;
            var next = index + direction;
            if (index < 0 || next < 0 || next >= list.Items.Count) return;
            var item = list.Items[index];
            list.Items.RemoveAt(index);
            list.Items.Insert(next, item);
            list.SelectedItem = item;
            list.ScrollIntoView(item);
        }
        var up = AddButton(actions, "위로", () => Move(-1));
        var down = AddButton(actions, "아래로", () => Move(1));
        var remove = AddButton(actions, "추가 항목 제거", () =>
        {
            if (list.SelectedItem is ListBoxItem { Tag: PcDockRow { Custom: not null } } item) list.Items.Remove(item);
        });
        void UpdateSelection()
        {
            up.IsEnabled = list.SelectedIndex > 0;
            down.IsEnabled = list.SelectedIndex >= 0 && list.SelectedIndex + 1 < list.Items.Count;
            remove.IsEnabled = list.SelectedItem is ListBoxItem { Tag: PcDockRow { Custom: not null } };
            var canAdd = list.Items.Cast<ListBoxItem>().Count(item => ((PcDockRow)item.Tag).Custom != null) < PcDockLayout.CustomLimit;
            addWeb.IsEnabled = addApp.IsEnabled = addFolder.IsEnabled = canAdd;
        }
        list.SelectionChanged += (_, _) => UpdateSelection();
        list.SelectedIndex = 0;
        UpdateSelection();

        AddButton(footer, "모두 표시", () =>
        {
            foreach (ListBoxItem item in list.Items) ((CheckBox)item.Content).IsChecked = true;
        });
        AddButton(footer, "취소", () => window.DialogResult = false, cancel: true);
        AddButton(footer, "저장", () => window.DialogResult = true, accept: true);
        body.Children.Add(list);
        window.Content = body;
        if (window.ShowDialog() != true) return null;
        var edited = list.Items.Cast<ListBoxItem>().Select(item =>
            ((PcDockRow)item.Tag) with { Visible = ((CheckBox)item.Content).IsChecked == true }).ToArray();
        return new(edited.Select(row => row.Item.Id).ToArray(),
            edited.Where(row => !row.Visible).Select(row => row.Item.Id).ToArray(),
            edited.Select(row => row.Custom).OfType<PcDockCustom>().ToArray());
    }

    private static PcDockCustom? NewShortcut(Window owner, string kind, string? target, string? suggestedName)
    {
        var window = Dialog(owner, "바로가기 추가", 380, 330);
        var body = new StackPanel { Margin = new Thickness(16) };
        TextBox Input(string title, string? initialValue, int maxLength)
        {
            var input = new TextBox { Text = initialValue ?? "", MaxLength = maxLength, Padding = new Thickness(4) };
            var label = new Label { Content = title, Target = input };
            label.SetResourceReference(Control.ForegroundProperty, "HabitText");
            AutomationProperties.SetName(input, title);
            body.Children.Add(label);
            body.Children.Add(input);
            return input;
        }
        var address = kind == "web" ? Input("웹 주소", null, 2048) : null;
        var label = Input("표시 이름", suggestedName?[..Math.Min(suggestedName.Length, PcDockLayout.LabelLimit)], PcDockLayout.LabelLimit);
        var message = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
        message.SetResourceReference(TextBlock.ForegroundProperty, "HabitMuted");
        body.Children.Add(message);
        var footer = new WrapPanel { Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Right };
        body.Children.Add(footer);
        PcDockCustom? entry = null;
        AddButton(footer, "취소", () => window.DialogResult = false, cancel: true);
        AddButton(footer, "추가", () =>
        {
            var destination = address?.Text.Trim() ?? target!;
            var name = label.Text.Trim();
            if (!PcDockLayout.ValidLabel(name))
            {
                message.Text = "표시 이름을 입력해 주세요.";
                label.Focus();
                return;
            }
            if (!PcDockLayout.CanAdd(kind, destination))
            {
                message.Text = kind == "web" ? "http 또는 https 웹 주소를 입력해 주세요." : "선택한 앱이나 로컬 폴더를 열 수 없습니다.";
                address?.Focus();
                return;
            }
            entry = new(Guid.NewGuid().ToString("N"), name, kind, destination);
            window.DialogResult = true;
        }, accept: true);
        window.Content = body;
        window.Loaded += (_, _) => (address ?? label).Focus();
        return window.ShowDialog() == true ? entry : null;
    }

    private static ProPigWindow Dialog(Window owner, string title, int width, int height) => new(title, width, height)
    {
        Owner = owner, WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false
    };

    private static WrapPanel Toolbar(DockPanel body, Dock position)
    {
        var row = new WrapPanel { Margin = new Thickness(0, 4, 0, 8) };
        DockPanel.SetDock(row, position);
        body.Children.Add(row);
        return row;
    }

    private static Button AddButton(Panel row, string title, Action action, bool accept = false, bool cancel = false)
    {
        var button = new Button { Content = title, IsDefault = accept, IsCancel = cancel, Margin = new Thickness(0, 2, 4, 2) };
        button.SetResourceReference(FrameworkElement.StyleProperty, "HabitButton");
        button.Click += (_, _) => action();
        row.Children.Add(button);
        return button;
    }
}
