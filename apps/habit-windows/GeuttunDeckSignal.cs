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
        Coral = Ink(255, 170, 166), Silver = Ink(199, 212, 234), Night = Ink(19, 21, 42);

    internal void Show(GeuttunSignal value)
    {
        var (art, label, accent) = value switch
        {
            GeuttunSignal.Starting => ("geuttun-think", "시작 중", Lilac),
            GeuttunSignal.Stopping => ("geuttun-think", "중지 중", Coral),
            GeuttunSignal.Active => ("geuttun-cheer", microphone ? "켜짐" : "작업 중", Mint),
            GeuttunSignal.Listening => ("geuttun-cheer", microphone ? "음성 대기" : "듣는 중", Mint),
            GeuttunSignal.Open => ("geuttun-wave", microphone ? "마이크만" : "대기", Lilac),
            GeuttunSignal.Off => ("geuttun-rest", "꺼짐", microphone ? Coral : Silver),
            _ => ("geuttun-think", "미확인", Silver)
        };
        portrait.Source = value == GeuttunSignal.Listening && custom != null ? custom : QuickLauncherCompanion.Portrait(art);
        tile.BorderBrush = accent;
        tile.Background = new LinearGradientBrush(Color.FromRgb(47, 29, 85), Night.Color, 90);
        chip.Background = accent;
        state.Foreground = Night;
        state.Text = label;
    }
}
