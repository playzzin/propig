using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;

namespace ProPig.Habits;

internal sealed class GeuttunDeckShortcutField : StackPanel
{
    internal sealed record Preset(string Group, string Title, string Chord)
    {
        public string Text => $"{Title} ({Chord})";
    }

    internal static IReadOnlyList<Preset> Presets { get; } = new Preset[]
    {
        new("Windows", "화면 캡처", "Win+Shift+S"), new("Windows", "화면 녹화", "Win+Shift+R"),
        new("Windows", "파일 탐색기", "Win+E"), new("Windows", "작업 관리자", "Ctrl+Shift+Esc"),
        new("Windows", "Windows 검색", "Win+S"), new("Windows", "앱 전환", "Win+Tab"),
        new("Windows", "클립보드 기록", "Win+V"), new("Windows", "음성 입력", "Win+H"),
        new("Windows", "이모지", "Win+."), new("Windows", "실행 창", "Win+R"),
        new("편집", "복사", "Ctrl+C"), new("편집", "붙여넣기", "Ctrl+V"), new("편집", "잘라내기", "Ctrl+X"),
        new("편집", "되돌리기", "Ctrl+Z"), new("편집", "모두 선택", "Ctrl+A"),
        new("브라우저", "새로고침", "Ctrl+R"), new("브라우저", "새 탭", "Ctrl+T"),
        new("브라우저", "주소창으로 이동", "Ctrl+L"), new("브라우저", "다음 화면", "Page Down"),
        new("브라우저", "이전 화면", "Page Up")
    }.Concat(GeuttunDeckHotkey.Names.Where(name => GeuttunDeckHotkey.Named(name)?.Target == GeuttunDeckHotkey.Destination.Obs)
        .Select((name, index) => new Preset("OBS", $"장면 {index + 1}", name))).ToArray();

    private readonly ComboBox presets = new(), main = new();
    private readonly TextBox query = new();
    private readonly WrapPanel chips = new();
    private readonly Button capture = new();
    private readonly TextBlock warning = Line("XLShortcutWarning"), info = Line("XLShortcutInfo");
    private readonly Dictionary<GeuttunDeckHotkey.Modifiers, CheckBox> modifiers = [];
    private readonly Action<string, string?> changed;
    private readonly Func<string, string?> references;
    private bool painting, recording;
    private readonly Action<bool>? recordingChanged;
    private bool armed
    {
        get => recording;
        set { if (recording == value) return; recording = value; recordingChanged?.Invoke(value); }
    }
    private string? invalid;
    internal string Value { get; private set; } = "";
    internal bool IsRecording => armed;
    internal Func<string, string?>? ValidateCapture { get; init; }

    private static TextBlock Line(string id)
    {
        var text = new TextBlock { FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 3, 0, 0) };
        text.SetResourceReference(TextBlock.ForegroundProperty, "HabitMuted");
        AutomationProperties.SetAutomationId(text, id);
        AutomationProperties.SetLiveSetting(text, AutomationLiveSetting.Polite);
        return text;
    }

    internal GeuttunDeckShortcutField(string? initial, Action<string, string?> changed, Func<string, string?> references,
        Action<bool>? recordingChanged = null)
    {
        this.recordingChanged = recordingChanged;
        this.changed = changed;
        this.references = references;
        var entry = new WrapPanel();
        entry.Children.Add(chips);
        capture.SetResourceReference(StyleProperty, "HabitButton");
        capture.Margin = new Thickness(0, 3, 0, 0);
        entry.Children.Add(capture);
        Children.Add(entry);
        Children.Add(warning);
        Children.Add(info);
        capture.Click += (_, _) => BeginRecording();
        capture.LostKeyboardFocus += (_, _) => { if (armed) { armed = false; Render(); } };
        capture.PreviewKeyDown += (_, e) =>
        {
            if (!armed) return;
            e.Handled = true;
            if (!e.IsRepeat) Record(e.Key == Key.System ? e.SystemKey : e.Key, Keyboard.Modifiers);
        };

        if (recordingChanged != null)
        {
            Unloaded += (_, _) => armed = false;
            SetAutomationContext();
            Value = initial ?? "";
            Render();
            return;
        }
        var choices = new StackPanel { Margin = new Thickness(8, 0, 0, 4) };
        query.SetResourceReference(StyleProperty, "WidgetManagerSearch");
        query.ToolTip = "화면 캡처, 복사, 브라우저처럼 검색하세요.";
        choices.Children.Add(query);
        presets.SetResourceReference(StyleProperty, "WidgetWeatherCities");
        presets.MaxDropDownHeight = 240;
        choices.Children.Add(presets);
        var list = new Expander { Header = "기본 단축키 찾기", Content = choices, Margin = new Thickness(0, 3, 0, 0) };
        list.SetResourceReference(Control.ForegroundProperty, "HabitText");
        Children.Add(list);
        query.TextChanged += (_, _) => FilterPresets();
        query.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Down && presets.HasItems)
            {
                presets.Focus();
                presets.IsDropDownOpen = true;
                e.Handled = true;
            }
            else if (e.Key == Key.Enter && presets.HasItems)
            {
                presets.SelectedIndex = 0;
                e.Handled = true;
            }
        };
        presets.SelectionChanged += (_, _) =>
        {
            if (!painting && presets.SelectedItem is ComboBoxItem { Tag: Preset preset } && GeuttunDeckHotkey.Named(preset.Chord) is { } key)
                Select(key, notify: true, preset.Title);
        };
        FilterPresets();

        var options = new StackPanel { Margin = new Thickness(8, 0, 0, 4) };
        var toggles = new WrapPanel();
        options.Children.Add(toggles);
        foreach (var flag in new[] { GeuttunDeckHotkey.Modifiers.Ctrl, GeuttunDeckHotkey.Modifiers.Alt,
            GeuttunDeckHotkey.Modifiers.Shift, GeuttunDeckHotkey.Modifiers.Win })
        {
            var toggle = new CheckBox { Content = flag.ToString(), Margin = new Thickness(0, 3, 8, 3) };
            toggle.SetResourceReference(Control.ForegroundProperty, "HabitText");
            modifiers.Add(flag, toggle);
            toggles.Children.Add(toggle);
            toggle.Click += (_, _) => Compose();
        }
        main.SetResourceReference(StyleProperty, "WidgetWeatherCities");
        main.Items.Add(new ComboBoxItem { Content = "마지막 키 선택…" });
        foreach (var pair in GeuttunDeckHotkey.MainKeys) main.Items.Add(new ComboBoxItem { Content = pair.Value, Tag = pair.Key });
        main.SelectedIndex = 0;
        options.Children.Add(main);
        main.SelectionChanged += (_, _) => Compose();
        var advanced = new Expander { Header = "단축키 고급 설정", Content = options };
        advanced.SetResourceReference(Control.ForegroundProperty, "HabitText");
        Children.Add(advanced);
        SetAutomationContext();
        if (GeuttunDeckHotkey.Named(initial) is { } existing) Select(existing, notify: false);
        else
        {
            if (GeuttunDeckHotkey.IsBlocked(initial)) invalid = GeuttunDeckHotkey.BlockedShortcutWarning;
            Render();
        }
    }

    internal void BeginRecording(bool deferFocus = false)
    {
        armed = true;
        invalid = null;
        Render();

        void FocusRecorder()
        {
            if (!armed || !capture.IsVisible) return;
            capture.BringIntoView();
            capture.Focus();
        }

        if (deferFocus) _ = Dispatcher.InvokeAsync(FocusRecorder, DispatcherPriority.Input);
        else FocusRecorder();
    }

    private void Record(Key key, ModifierKeys held)
    {
        if (key == Key.Escape && held == ModifierKeys.None) { armed = false; Render(); return; }
        if (key is Key.LeftAlt or Key.RightAlt or Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin) return;
        var modifiers = GeuttunDeckHotkey.Modifiers.None;
        if (held.HasFlag(ModifierKeys.Windows)) modifiers |= GeuttunDeckHotkey.Modifiers.Win;
        if (held.HasFlag(ModifierKeys.Control)) modifiers |= GeuttunDeckHotkey.Modifiers.Ctrl;
        if (held.HasFlag(ModifierKeys.Alt)) modifiers |= GeuttunDeckHotkey.Modifiers.Alt;
        if (held.HasFlag(ModifierKeys.Shift)) modifiers |= GeuttunDeckHotkey.Modifiers.Shift;
        Pick((ushort)KeyInterop.VirtualKeyFromKey(key), modifiers);
    }

    private void FilterPresets()
    {
        var words = query.Text.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var rows = Presets.Where(row => words.All(word => (row.Text + " " + row.Group)
                .Contains(word, StringComparison.OrdinalIgnoreCase)))
            .Select(row => new ComboBoxItem { Content = row.Text, Uid = row.Group, Tag = row }).ToList();
        var view = new ListCollectionView(rows);
        view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(FrameworkElement.Uid)));
        if (presets.GroupStyle.Count == 0) presets.GroupStyle.Add(new GroupStyle());
        painting = true;
        try
        {
            presets.ItemsSource = view;
            presets.SelectedIndex = -1;
        }
        finally { painting = false; }
    }

    internal void SetAutomationContext(string? context = null)
    {
        void Name(FrameworkElement control, string name) =>
            AutomationProperties.SetName(control, context == null ? name : $"{context} · {name}");
        Name(query, "기본 단축키 검색");
        Name(presets, "기본 단축키 선택");
        Name(capture, "키보드로 단축키 입력");
        Name(main, "조합의 마지막 키");
        foreach (var (flag, control) in modifiers) Name(control, flag + " 보조 키");
    }

    private void Render()
    {
        capture.Content = armed ? "보낼 조합을 누르세요 · Esc 취소" : recordingChanged != null ? "눌러서 기록" :
            Value.Length == 0 ? "단축키 기록" : "다시 기록";
        chips.Children.Clear();
        foreach (var part in Value.Split('+', StringSplitOptions.RemoveEmptyEntries))
        {
            var label = new TextBlock { Text = part, FontSize = 11 };
            label.SetResourceReference(TextBlock.ForegroundProperty, "HabitText");
            var chip = new Border { Child = label, CornerRadius = new CornerRadius(4), Padding = new Thickness(5, 2, 5, 2),
                Margin = new Thickness(0, 3, 4, 0) };
            chip.SetResourceReference(Border.BackgroundProperty, "GeuttunBrushSurfaceRaised");
            chips.Children.Add(chip);
        }
        var note = invalid ?? (recordingChanged == null && GeuttunDeckHotkey.Named(Value)?.IsOwnShortcut == true
            ? GeuttunDeckHotkey.OwnShortcutWarning : null);
        Show(warning, "⚠ ", note);
        Show(info, "ⓘ ", references(Value));
    }

    private static void Show(TextBlock line, string mark, string? message)
    {
        line.Text = message == null ? "" : mark + message;
        line.ToolTip = message;
        line.Visibility = message == null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Compose()
    {
        if (painting || main.SelectedItem is not ComboBoxItem { Tag: ushort key }) return;
        var flags = modifiers.Where(pair => pair.Value.IsChecked == true)
            .Aggregate(GeuttunDeckHotkey.Modifiers.None, (value, pair) => value | pair.Key);
        Pick(key, flags);
    }

    private void Pick(ushort mainKey, GeuttunDeckHotkey.Modifiers modifiers)
    {
        if (GeuttunDeckHotkey.Compose(mainKey, modifiers) is { } key)
        {
            if (ValidateCapture?.Invoke(key.Name) is { } reason) { invalid = reason; Render(); return; }
            Select(key, notify: true);
            return;
        }
        invalid = GeuttunDeckHotkey.IsBlocked(mainKey, modifiers) ? GeuttunDeckHotkey.BlockedShortcutWarning :
            "이 키는 기록할 수 없어요. 다른 키를 누르거나 목록에서 고르세요.";
        Render();
    }

    private void Select(GeuttunDeckHotkey key, bool notify, string? title = null)
    {
        painting = true;
        try
        {
            foreach (var (flag, box) in modifiers) box.IsChecked = key.With.HasFlag(flag);
            main.SelectedItem = main.Items.OfType<ComboBoxItem>().FirstOrDefault(item => Equals(item.Tag, key.Key));
            Value = key.Name;
            armed = false;
            invalid = null;
            Render();
        }
        finally { painting = false; }
        if (notify) changed(Value, title);
    }
}
