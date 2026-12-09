using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using Microsoft.Win32;

namespace ProPig.Habits;

internal static class GeuttunDeckAppProfilesDialog
{
    internal static ProPigWindow Create(Window owner, string profile, IReadOnlyList<GeuttunDeckApp> visible,
        IReadOnlyList<string> connected, Action<IReadOnlyList<string>> save, Func<Window, string?>? browse = null)
    {
        var dialog = new ProPigWindow("앱 연결", 370, 370)
        {
            Owner = owner, WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
            MaxHeight = Math.Max(300, SystemParameters.WorkArea.Height - 14)
        };
        var staged = connected.ToList();
        var panel = new DockPanel { Margin = new Thickness(14) };
        var header = new StackPanel();
        header.Children.Add(new TextBlock { Text = $"‘{profile}’에 연결할 앱", TextWrapping = TextWrapping.Wrap });
        var apps = new ComboBox { MinHeight = 26, Margin = new Thickness(0, 5, 0, 0), MaxDropDownHeight = 180 };
        ScrollViewer.SetHorizontalScrollBarVisibility(apps, ScrollBarVisibility.Disabled);
        AutomationProperties.SetName(apps, "현재 열린 앱");
        AutomationProperties.SetAutomationId(apps, "XLProfileAppChoices");
        foreach (var app in visible)
        {
            var label = $"{app.Name} ({app.Exe})";
            var option = new ComboBoxItem
            {
                Content = new TextBlock { Text = label, TextTrimming = TextTrimming.CharacterEllipsis },
                Tag = app.Exe, ToolTip = label
            };
            AutomationProperties.SetName(option, label);
            TextSearch.SetText(option, label);
            apps.Items.Add(option);
        }
        apps.IsEnabled = apps.Items.Count > 0;
        header.Children.Add(apps.IsEnabled ? apps : new TextBlock
        {
            Text = "열린 앱이 없습니다.", Margin = new Thickness(0, 5, 0, 0)
        });
        var pick = new WrapPanel { Margin = new Thickness(0, 5, 0, 8) };
        var add = ActionButton("연결", "선택한 앱 연결", "XLProfileAddApp");
        var selectFile = ActionButton("찾아보기…", "실행 파일 찾아보기", "XLProfileBrowseApp");
        add.Margin = new Thickness(0, 0, 6, 0);
        pick.Children.Add(add);
        pick.Children.Add(selectFile);
        header.Children.Add(pick);
        header.Children.Add(new TextBlock { Text = "연결된 앱", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 3) });
        DockPanel.SetDock(header, Dock.Top);
        panel.Children.Add(header);

        var footer = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
        var error = new TextBlock { Visibility = Visibility.Collapsed, TextWrapping = TextWrapping.Wrap };
        error.SetResourceReference(TextBlock.ForegroundProperty, "GeuttunBrushStatusAttention");
        AutomationProperties.SetAutomationId(error, "XLProfileAppError");
        AutomationProperties.SetLiveSetting(error, AutomationLiveSetting.Polite);
        footer.Children.Add(new ScrollViewer
        {
            Content = error, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 76, Margin = new Thickness(0, 0, 0, 4)
        });
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = ActionButton("취소", "앱 연결 취소", "XLProfileCancelApps");
        cancel.IsCancel = true;
        cancel.Margin = new Thickness(0, 0, 6, 0);
        var apply = ActionButton("저장", "앱 연결 저장", "XLProfileSaveApps");
        apply.SetResourceReference(FrameworkElement.StyleProperty, "HabitPrimaryButton");
        apply.IsDefault = true;
        actions.Children.Add(cancel);
        actions.Children.Add(apply);
        footer.Children.Add(actions);
        DockPanel.SetDock(footer, Dock.Bottom);
        panel.Children.Add(footer);

        var rows = new StackPanel();
        panel.Children.Add(new ScrollViewer { Content = rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        dialog.Content = panel;

        void ShowError(string message)
        {
            // The same failure again is announced again, so a repeated save attempt is not met with silence.
            if (error.Text == message && message.Length == 0) return;
            error.Text = message;
            error.Visibility = message.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (message.Length > 0)
                UIElementAutomationPeer.CreatePeerForElement(error)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }

        string? SelectedApp() => (apps.SelectedItem as ComboBoxItem)?.Tag as string;
        void UpdateActions()
        {
            add.IsEnabled = SelectedApp() is { } exe && !staged.Contains(exe);
            apply.IsEnabled = !staged.SequenceEqual(connected);
        }

        void FocusPicker()
        {
            if (apps.IsEnabled) apps.Focus();
            else selectFile.Focus();
        }

        void PaintConnected()
        {
            rows.Children.Clear();
            if (staged.Count == 0) rows.Children.Add(new TextBlock { Text = "연결된 앱이 없습니다." });
            foreach (var exe in staged)
            {
                var row = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
                var remove = ActionButton("제거", $"{exe} 연결 제거", "XLProfileRemoveApp-" + exe);
                remove.Margin = new Thickness(6, 0, 0, 0);
                remove.Click += (_, _) =>
                {
                    staged.Remove(exe);
                    ShowError("");
                    PaintConnected();
                    FocusPicker();
                };
                DockPanel.SetDock(remove, Dock.Right);
                row.Children.Add(remove);
                row.Children.Add(new TextBlock { Text = exe, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
                rows.Children.Add(row);
            }
            UpdateActions();
        }

        void Add(string value)
        {
            if (GeuttunDeckStore.AppName(value) is not { } exe)
            {
                ShowError("실행 파일(.exe)을 선택해 주세요.");
                return;
            }
            if (staged.Contains(exe))
            {
                ShowError($"{exe}은(는) 이미 연결된 앱입니다.");
                return;
            }
            if (staged.Count >= GeuttunDeckStore.MaxProfileApps)
            {
                ShowError($"한 프로필에 앱은 {GeuttunDeckStore.MaxProfileApps}개까지 연결할 수 있습니다.");
                return;
            }

            staged.Add(exe);
            ShowError("");
            PaintConnected();
        }

        apps.SelectionChanged += (_, _) => UpdateActions();
        add.Click += (_, _) =>
        {
            if (SelectedApp() is not { } exe) return;
            Add(exe);
            if (!add.IsEnabled) FocusPicker();
        };
        selectFile.Click += (_, _) =>
        {
            try
            {
                if ((browse ?? ChooseFile)(dialog) is { } path) Add(path);
            }
            catch (Exception issue) when (GeuttunDeckView.ExpectedError(issue)) { ShowError(GeuttunDeckView.ErrorText(issue)); }
        };
        apply.Click += (_, _) =>
        {
            try
            {
                save(staged.ToArray());
                dialog.DialogResult = true;
            }
            catch (Exception issue) when (GeuttunDeckView.ExpectedError(issue)) { ShowError(GeuttunDeckView.ErrorText(issue)); }
        };
        if (apps.IsEnabled) apps.SelectedIndex = 0;
        PaintConnected();
        dialog.Loaded += (_, _) => FocusPicker();
        return dialog;
    }

    private static Button ActionButton(string caption, string name, string id)
    {
        var button = new Button { Content = caption, MinHeight = 25, Padding = new Thickness(9, 2, 9, 2) };
        button.SetResourceReference(FrameworkElement.StyleProperty, "HabitButton");
        AutomationProperties.SetName(button, name);
        AutomationProperties.SetAutomationId(button, id);
        return button;
    }

    private static string? ChooseFile(Window owner)
    {
        var picker = new OpenFileDialog
        {
            Title = "연결할 앱 선택", Filter = "실행 파일 (*.exe)|*.exe", DefaultExt = ".exe",
            CheckFileExists = true, DereferenceLinks = false
        };
        return picker.ShowDialog(owner) == true ? picker.FileName : null;
    }
}
