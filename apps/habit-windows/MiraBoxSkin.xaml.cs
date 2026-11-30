using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace ProPig.Habits;

internal partial class MiraBoxSkin : UserControl
{
    internal MiraBoxSkin() => InitializeComponent();

    internal void ScaleContent(int percent)
    {
        var transform = new ScaleTransform(percent / 100d, percent / 100d);
        transform.Freeze();
        void Apply(DependencyObject item)
        {
            if (item is FrameworkElement element && (item is TextBlock || item is Image))
            {
                if (percent == 100) element.ClearValue(LayoutTransformProperty);
                else element.LayoutTransform = transform;
                return;
            }
            foreach (var child in LogicalTreeHelper.GetChildren(item).OfType<DependencyObject>()) Apply(child);
        }
        Apply(DeckCanvas);
    }

    internal static TextBlock Caption(string label, double size = 13) => new()
    {
        Text = label, FontSize = size, TextAlignment = TextAlignment.Center,
        TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center
    };

    internal Button Chip(string label, string accessibleName, Func<Task> action, double width, string? id = null)
    {
        var button = new Button { Content = Caption(label), Style = (Style)Resources["Chip"], Width = width,
            ToolTip = accessibleName, Padding = new Thickness(2, 0, 2, 0) };
        AutomationProperties.SetName(button, accessibleName);
        if (id != null) AutomationProperties.SetAutomationId(button, id);
        button.Click += async (_, _) => await action();
        return button;
    }

    internal static void MarkSelected(Button button, bool selected)
    {
        if (selected)
        {
            button.Background = ActiveFill;
            button.BorderBrush = ActiveEdge;
            button.Foreground = Cyan;
        }
        else
        {
            button.ClearValue(BackgroundProperty);
            button.ClearValue(BorderBrushProperty);
            button.ClearValue(ForegroundProperty);
        }
    }

    internal static readonly Brush Cyan = Paint(123, 229, 231);
    internal static readonly Brush Muted = Paint(173, 192, 212);
    internal static readonly Brush DeviceGreen = Paint(118, 242, 186);
    private static readonly Brush ActiveFill = Paint(37, 83, 98, 217), ActiveEdge = Paint(116, 216, 223, 173);
    internal static SolidColorBrush Paint(byte red, byte green, byte blue, byte alpha = 255)
    {
        var brush = new SolidColorBrush(Color.FromArgb(alpha, red, green, blue));
        brush.Freeze();
        return brush;
    }
}
