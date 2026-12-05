using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace ProPig.Habits;

internal partial class MiraBoxSkin : UserControl
{
    public static readonly DependencyProperty HasKeyDetailRoomProperty = DependencyProperty.Register(
        nameof(HasKeyDetailRoom), typeof(bool), typeof(MiraBoxSkin), new PropertyMetadata(true));
    public bool HasKeyDetailRoom => (bool)GetValue(HasKeyDetailRoomProperty);

    internal MiraBoxSkin()
    {
        InitializeComponent();
        SizeChanged += (_, e) => FitChrome(e.NewSize);
    }

    internal void UseFamily(MiraBoxFamily family)
    {
        DeckTitle.Text = family == MiraBoxFamily.N4 ? "MiraBox N4" : "MiraBox XL";
        if (family != MiraBoxFamily.N4) return;
        Keys.Columns = 5;
        Keys.Rows = 2;
        TouchStrip.Visibility = Visibility.Visible;
        KnobRow.Height = new GridLength(.45, GridUnitType.Star);
    }

    private void FitChrome(Size viewport)
    {
        if (viewport.Width <= 0 || viewport.Height <= 0) return;
        // Scale the controls and their hit targets together. Each model divides the remaining height among its rows.
        var scale = Math.Round(Math.Clamp(Math.Min(viewport.Width / 620, viewport.Height / 390), .76, 1.16), 2);
        if (DeckLayout.LayoutTransform.Value.M11 != scale)
        {
            var transform = new ScaleTransform(scale, scale);
            transform.Freeze();
            DeckLayout.LayoutTransform = transform;
        }
        var narrow = viewport.Width / scale < 520;
        Reload.Width = narrow ? 28 : 72;
        ReloadCaption.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
        ReloadGlyph.Visibility = narrow ? Visibility.Visible : Visibility.Collapsed;
        DeckTitle.FontSize = narrow ? 16 : 19;
        Grid.SetColumn(StatusText, narrow ? 0 : 1);
        Grid.SetRow(StatusText, narrow ? 1 : 0);
        if (narrow) Grid.SetColumnSpan(StatusText, 2);
        else StatusText.ClearValue(Grid.ColumnSpanProperty);
        StatusText.Margin = narrow ? new Thickness(0, 0, 4, 0) : new Thickness(12, 0, 4, 0);
        PagerColumn.Width = new GridLength(narrow ? 64 : 100);
        MonitorTitle.Text = narrow ? "모니터" : "실행 모니터";
        var rows = DeckLayout.RowDefinitions;
        var controlsHeight = rows[0].Height.Value + rows[1].Height.Value + rows[3].Height.Value + rows[4].Height.Value;
        SetValue(HasKeyDetailRoomProperty, (viewport.Height / scale - controlsHeight) / (Keys.Rows * (1 + KnobRow.Height.Value)) >= 55);
    }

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
        Apply(DeckLayout);
    }

    internal static TextBlock Caption(string label, double size = 13) => new()
    {
        Text = label, FontSize = size, TextAlignment = TextAlignment.Center,
        TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center
    };

    internal Button Chip(string label, string accessibleName, Func<Task> action, double width = double.NaN, string? id = null)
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
