using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace ProPig.Habits;

internal enum GeuttunSignal { Unknown, Off, Open, Active, Listening, Starting, Stopping }

// Keep the saved key art in the profile; only the visible face changes.
internal sealed class GeuttunDeckSignal
{
    private readonly Border tile = new() { Width = 72, Height = 72, CornerRadius = new(14), BorderThickness = new(1.5), IsHitTestVisible = false };
    private readonly Image portrait = new() { Width = 61, Height = 49, Stretch = Stretch.Uniform, VerticalAlignment = VerticalAlignment.Bottom };
    private readonly TextBlock state = new() { FontWeight = FontWeights.Bold, FontSize = 13, TextAlignment = TextAlignment.Center };
    private readonly Border chip = new() { CornerRadius = new(6), Margin = new(5, 0, 5, 3), Height = 18 };
    private readonly System.Windows.Shapes.Path mark = new()
    {
        Stretch = Stretch.None, StrokeThickness = 1.85, StrokeLineJoin = PenLineJoin.Round,
        StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round
    };
    private readonly Border badge = new()
    {
        Width = 19, Height = 19, CornerRadius = new(10), BorderThickness = new(1.5),
        HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
        Margin = new(0, 1, 1, 0)
    };
    private readonly bool microphone;
    private readonly ImageSource? custom;
    internal FrameworkElement Tile => tile;

    internal GeuttunDeckSignal(bool microphone, ImageSource? custom)
    {
        this.microphone = microphone;
        this.custom = custom;
        RenderOptions.SetBitmapScalingMode(portrait, BitmapScalingMode.HighQuality);
        var layout = new Grid();
        layout.RowDefinitions.Add(new());
        layout.RowDefinitions.Add(new() { Height = GridLength.Auto });
        layout.Children.Add(portrait);
        Grid.SetRow(chip, 1);
        chip.Child = state;
        layout.Children.Add(chip);
        if (!microphone)
        {
            badge.BorderBrush = mark.Stroke = Night;
            badge.Child = mark;
            layout.Children.Add(badge);
        }
        tile.Child = layout;
        AutomationProperties.SetAutomationId(tile, microphone ? "DeckMicSignal" : "DeckSkydiveSignal");
    }

    private static SolidColorBrush Ink(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private static readonly SolidColorBrush Mint = Ink(106, 247, 204), Lilac = Ink(195, 166, 255),
        Amber = Ink(255, 200, 107), Coral = Ink(255, 158, 151), Silver = Ink(199, 212, 234), Night = Ink(19, 21, 42);

    // Vector marks remain legible on small keys, independent of the saved image and colour.
    private static Geometry Shape(string path)
    {
        var shape = Geometry.Parse(path);
        shape.Freeze();
        return shape;
    }
    private static readonly Geometry
        Idle = Shape("M3,8 L3,8.1 M8,8 L8,8.1 M13,8 L13,8.1"),
        Voice = Shape("M3,6 V10 M6.3,3 V13 M9.7,5 V11 M13,6.5 V9.5"),
        Work = Shape("M9.5,2 L3.8,9 H7.4 L6.5,14 L12.2,7 H8.6 Z"),
        Alert = Shape("M8,3.2 V8.7 M8,12.1 V12.3"),
        Progress = Shape("M8,3 V8 L11,10 M8,2 A6,6 0 1 0 14,8"),
        Stop = Shape("M4.5,4.5 H11.5 V11.5 H4.5 Z"),
        Question = Shape("M5,5 C5,1 12,1.5 11,5.5 C10.5,7.4 8,7.1 8,9.1 M8,12.4 V12.6");

    internal void Show(GeuttunSignal value, bool attention = false)
    {
        var (art, label, accent, glyph) = value switch
        {
            GeuttunSignal.Starting => ("geuttun-think", "시작 중", Lilac, Progress),
            GeuttunSignal.Stopping => ("geuttun-think", "중지 중", Coral, Stop),
            GeuttunSignal.Active when !microphone => ("geuttun-basic", "작업 중", Amber, Work),
            GeuttunSignal.Active => ("geuttun-cheer", "켜짐", Mint, Work),
            GeuttunSignal.Listening => ("geuttun-cheer", microphone ? "음성 대기" : "듣는 중", Mint, Voice),
            GeuttunSignal.Open => ("geuttun-wave", microphone ? "마이크만" : "대기", Lilac, Idle),
            GeuttunSignal.Off => ("geuttun-rest", "꺼짐", microphone ? Coral : Silver, Idle),
            _ => ("geuttun-think", "미확인", Silver, Question)
        };
        // A failed stop must never conceal a live microphone or an ongoing task.
        if (attention && value is not (GeuttunSignal.Listening or GeuttunSignal.Active))
            (art, label, accent) = ("geuttun-think", "확인 필요", Coral);
        portrait.Source = value == GeuttunSignal.Listening && custom != null ? custom : QuickLauncherCompanion.Portrait(art);
        if (!microphone)
        {
            mark.Data = attention ? Alert : glyph;
            badge.Visibility = !attention && value == GeuttunSignal.Off ? Visibility.Collapsed : Visibility.Visible;
            badge.Background = attention ? Coral : accent;
            portrait.Opacity = !attention && value == GeuttunSignal.Unknown ? .65 : 1;
        }
        tile.BorderBrush = attention ? Coral : accent;
        tile.Background = new LinearGradientBrush(microphone ? Color.FromRgb(47, 29, 85) :
            Color.FromArgb(84, accent.Color.R, accent.Color.G, accent.Color.B), Night.Color, 90);
        chip.Background = accent;
        state.Foreground = Night;
        state.FontSize = label.Length > 4 ? 12 : 13;
        state.Text = label;
    }
}
