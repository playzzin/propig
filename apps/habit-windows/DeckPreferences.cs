using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace ProPig.Habits;

// Side, Invisible and Align are inert compatibility fields for older layout readers.
internal sealed record DeckAppearance(string Side = "off", bool Invisible = false, string Align = "center", bool Classic = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Gather = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool MuteClicks = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool HideWelcome = false);

// Both the character flyout and the full settings panel edit the latest saved options.
internal sealed class DeckPreferences : StackPanel
{
    private readonly List<Action<DeckAppearance>> refresh = [];

    internal DeckPreferences(Action<Func<WidgetWindowOptions, WidgetWindowOptions>> save, bool styleOnly = false, bool quick = false)
    {
        AutomationProperties.SetAutomationId(this, "DeckPreferences");
        Group(this, quick ? "화면 · 키 배치" : "실행 화면 구성", "Style", a => a.Classic ? "classic" : a.Gather ? "gather" : "icons",
            (a, v) => a with { Classic = v == "classic", Gather = v == "gather" },
            ("icons", "런처형"), ("gather", "모아 보기"), ("classic", "기존 키패드"));
        if (styleOnly) return;
        Group(this, quick ? "일반 · 버튼 효과음" : "버튼 효과음", "Sound", a => a.MuteClicks ? "off" : "on",
            (a,v) => a with { MuteClicks = v == "off" }, ("on", "켜기"), ("off", "끄기"));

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
                var chip = new Button { Margin = new Thickness(2), MinHeight = quick ? 44 : 30, FontSize = 12, Padding = new Thickness(1,3,1,3) };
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
                    if (quick) chip.SetResourceReference(BackgroundProperty, selected ? "DeckLauncherSelected" : "DeckLauncherSlot");
                    else if (selected) chip.SetResourceReference(BackgroundProperty, "GeuttunBrushChromeChoiceSelected");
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
    }
}
