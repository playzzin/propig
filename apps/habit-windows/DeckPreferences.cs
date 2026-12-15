using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace ProPig.Habits;

// Presentation lives with this window, never in an exported profile or a hardware key.
internal sealed record DeckAppearance(string Side = "off", bool Invisible = false, string Align = "center", bool Classic = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Gather = false)
{
    internal bool Enabled => Side is "left" or "right" or "both";
    internal bool Includes(bool right) => Side == "both" || Side == (right ? "right" : "left");
}

// Both the character flyout and the full settings panel edit the latest saved options.
internal sealed class DeckPreferences : StackPanel
{
    private readonly List<Action<DeckAppearance>> refresh = [];
    private readonly StackPanel details = new();
    private readonly TextBlock hint = new() { FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(4,4,4,6) };

    internal DeckPreferences(Action<Func<WidgetWindowOptions, WidgetWindowOptions>> save, bool styleOnly = false)
    {
        AutomationProperties.SetAutomationId(this, "DeckPreferences");
        Group(this, "실행 화면 구성", "Style", a => a.Classic ? "classic" : a.Gather ? "gather" : "icons",
            (a, v) => a with { Classic = v == "classic", Gather = v == "gather" },
            ("icons", "런처형"), ("gather", "모아 보기"), ("classic", "기존 키패드"));
        if (styleOnly) return;
        Group(this, "화면 가장자리 탭", "Side", a => a.Enabled ? a.Side : "off", (a, v) => a with { Side = v },
            ("off", "끄기"), ("left", "왼쪽"), ("right", "오른쪽"), ("both", "양쪽"));
        Children.Add(details);
        Group(details, "탭 위치", "Align", a => a.Align, (a, v) => a with { Align = v },
            ("top", "위"), ("center", "가운데"), ("bottom", "아래"));
        Group(details, "평소 표시", "Peek", a => a.Invisible ? "hidden" : "line",
            (a, v) => a with { Invisible = v == "hidden" }, ("line", "얇은 선"), ("hidden", "숨기기"));
        hint.SetResourceReference(TextBlock.ForegroundProperty, "HabitMuted");
        Children.Add(hint);

        void Group(StackPanel parent, string caption, string id, Func<DeckAppearance, string> read,
            Func<DeckAppearance, string, DeckAppearance> write, params (string Code, string Label)[] choices)
        {
            var heading = new TextBlock { Text = caption, FontWeight = FontWeights.SemiBold, FontSize = 12,
                Margin = new Thickness(4,7,0,3) };
            heading.SetResourceReference(TextBlock.ForegroundProperty, "HabitMuted");
            parent.Children.Add(heading);
            var row = new UniformGrid { Rows = 1 };
            parent.Children.Add(row);
            foreach (var (code, label) in choices)
            {
                var chip = new Button { Margin = new Thickness(2), MinHeight = 30, FontSize = 12, Padding = new Thickness(1,3,1,3) };
                chip.SetResourceReference(StyleProperty, "XlChip");
                AutomationProperties.SetAutomationId(chip, "Deck" + id + "-" + code);
                AutomationProperties.SetName(chip, caption + " " + label);
                if (id == "Style")
                    chip.ToolTip = code switch
                    {
                        "gather" => "등록한 키만 창 너비에 맞춰 모아요. 편집할 때는 원래 배치로 돌아가요.",
                        "classic" => "모든 키를 색상이 있는 키패드로 표시해요.",
                        _ => "빈자리와 키 번호를 그대로 두고 아이콘으로 표시해요."
                    };
                refresh.Add(a =>
                {
                    var selected = read(a) == code;
                    chip.Content = (selected ? "✓ " : "") + label;
                    if (selected) chip.SetResourceReference(BackgroundProperty, "GeuttunBrushChromeChoiceSelected");
                    else chip.ClearValue(BackgroundProperty);
                    AutomationProperties.SetItemStatus(chip, selected ? "선택됨" : "");
                });
                chip.Click += (_, _) => save(old =>
                {
                    var next = write(old.Deck ?? new(), code);
                    return old with { Deck = next == new DeckAppearance() ? null : next };
                });
                row.Children.Add(chip);
            }
        }
    }

    internal void Refresh(WidgetWindowOptions options)
    {
        var appearance = options.Deck ?? new();
        foreach (var update in refresh) update(appearance);
        details.Visibility = appearance.Enabled ? Visibility.Visible : Visibility.Collapsed;
        hint.Text = appearance.Enabled ? "가장자리에 마우스를 올려 페이지를 선택하세요. ‘탭만 보기’로 창을 최소화할 수 있어요."
            : "탭을 켜면 창을 최소화해도 가장자리에서 페이지를 열 수 있어요.";
    }
}
