using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace ProPig.Habits;

internal sealed class GeuttunDeckShortcutField : StackPanel
{
    private readonly ComboBox presets = new(), main = new();
    private readonly Button capture = new();
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,4,0,2) };
    private readonly Dictionary<GeuttunDeckHotkey.Modifiers, CheckBox> modifiers = [];
    private readonly Action<string> changed;
    private bool painting, armed;
    internal string Value { get; private set; } = "";

    internal GeuttunDeckShortcutField(string? initial, Action<string> changed)
    {
        this.changed = changed;
        presets.SetResourceReference(StyleProperty, "WidgetWeatherCities");
        presets.Items.Add(new ComboBoxItem {Content = "기본 단축키 선택…"});
        foreach (var name in GeuttunDeckHotkey.Names) presets.Items.Add(new ComboBoxItem {Content = name, Tag = name});
        presets.SelectedIndex = 0;
        Children.Add(presets);
        capture.SetResourceReference(StyleProperty, "HabitButton");
        capture.Content = "키보드로 조합 입력"; capture.Margin = new Thickness(0,4,0,2);
        Children.Add(capture);
        capture.Click += (_, _) => { armed = !armed; capture.Focus(); Prompt(); };
        capture.LostKeyboardFocus += (_, _) => { armed = false; Prompt(); };
        capture.PreviewKeyDown += (_, e) =>
        {
            if (!armed) return;
            e.Handled = true;
            if (e.IsRepeat) return;
            var mainKey = e.Key == Key.System ? e.SystemKey : e.Key;
            var held = Keyboard.Modifiers;
            if (mainKey == Key.Escape && held == ModifierKeys.None) { armed = false; Prompt(); return; }
            if (mainKey is Key.LeftAlt or Key.RightAlt or Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin) return;
            GeuttunDeckHotkey.Modifiers mods = 0;
            if (held.HasFlag(ModifierKeys.Windows)) mods |= GeuttunDeckHotkey.Modifiers.Win;
            if (held.HasFlag(ModifierKeys.Control)) mods |= GeuttunDeckHotkey.Modifiers.Ctrl;
            if (held.HasFlag(ModifierKeys.Alt)) mods |= GeuttunDeckHotkey.Modifiers.Alt;
            if (held.HasFlag(ModifierKeys.Shift)) mods |= GeuttunDeckHotkey.Modifiers.Shift;
            var key = GeuttunDeckHotkey.Compose((ushort)KeyInterop.VirtualKeyFromKey(mainKey), mods);
            if (key == null) { status.Text = "Ctrl·Alt·Shift·Win 중 한 키와 함께 누르거나 아래에서 조합을 선택하세요."; return; }
            armed = false; Select(key, notify:true);
        };
        var options = new WrapPanel(); Children.Add(options);
        foreach (var flag in new[] {GeuttunDeckHotkey.Modifiers.Ctrl, GeuttunDeckHotkey.Modifiers.Alt, GeuttunDeckHotkey.Modifiers.Shift, GeuttunDeckHotkey.Modifiers.Win})
        {
            var toggle = new CheckBox { Content = flag.ToString(), Margin = new Thickness(0,3,8,3) };
            toggle.SetResourceReference(Control.ForegroundProperty, "HabitText");
            modifiers.Add(flag, toggle); options.Children.Add(toggle);
            toggle.Click += (_, _) => Compose();
        }
        main.SetResourceReference(StyleProperty, "WidgetWeatherCities");
        main.ToolTip = "Windows가 먼저 받는 조합은 보조 키와 마지막 키를 직접 고르세요.";
        main.Items.Add(new ComboBoxItem {Content = "마지막 키 선택…"});
        foreach (var pair in GeuttunDeckHotkey.MainKeys) main.Items.Add(new ComboBoxItem {Content = pair.Value, Tag = pair.Key});
        main.SelectedIndex = 0; Children.Add(main);
        main.SelectionChanged += (_, _) => Compose();
        presets.SelectionChanged += (_, _) => { if (!painting && presets.SelectedItem is ComboBoxItem {Tag: string name} && GeuttunDeckHotkey.Named(name) is {} key) Select(key, true); };
        status.SetResourceReference(TextBlock.ForegroundProperty, "HabitMuted"); AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        Children.Add(status);
        SetAutomationContext();
        if (GeuttunDeckHotkey.Named(initial) is {} existing) Select(existing, false); else Prompt();
    }

    internal void SetAutomationContext(string? context = null)
    {
        void Name(FrameworkElement control, string name) =>
            AutomationProperties.SetName(control, context == null ? name : $"{context} · {name}");

        Name(presets, "기본 단축키 선택");
        Name(capture, "키보드로 단축키 입력");
        Name(main, "조합의 마지막 키");
        foreach (var (flag, control) in modifiers) Name(control, flag + " 보조 키");
    }

    private void Prompt()
    {
        capture.Content = armed ? "조합을 누르세요 · Esc로 취소" : "키보드로 조합 입력";
        status.Text = armed ? "기록 중에는 이 입력란에서만 키를 읽습니다." : Value.Length == 0
            ? "조합을 직접 누르거나 아래 목록에서 고르세요." : "등록할 단축키 · " + Value;
    }

    private void Compose()
    {
        if (painting) return;
        var flags = modifiers.Where(pair => pair.Value.IsChecked == true).Aggregate(GeuttunDeckHotkey.Modifiers.None, (value, pair) => value | pair.Key);
        if (main.SelectedItem is ComboBoxItem {Tag: ushort vk} && GeuttunDeckHotkey.Compose(vk, flags) is {} key) { Select(key, true); return; }
        var hadValue = Value.Length != 0;
        Value = ""; painting = true; presets.SelectedIndex = 0; painting = false;
        Prompt();
        if (main.SelectedIndex > 0) status.Text = "등록할 수 없는 조합입니다. 보조 키나 마지막 키를 바꿔 주세요.";
        if (hadValue) changed(Value);
    }

    private void Select(GeuttunDeckHotkey key, bool notify)
    {
        painting = true;
        try
        {
            foreach (var (flag, box) in modifiers) box.IsChecked = key.With.HasFlag(flag);
            main.SelectedItem = main.Items.OfType<ComboBoxItem>().FirstOrDefault(i => Equals(i.Tag, key.Key));
            presets.SelectedItem = presets.Items.OfType<ComboBoxItem>().FirstOrDefault(i => Equals(i.Tag, key.Name)) ?? presets.Items[0];
            Value = key.Name; Prompt();
        }
        finally { painting = false; }
        if (notify) changed(Value);
    }
}
