using System.Windows;
using System.Windows.Controls;

namespace ProPig.Habits;

internal static class WidgetInputHint
{
    internal static Grid Wrap(TextBox field, string text)
    {
        var hint = new TextBlock
        {
            Text = text, IsHitTestVisible = false, Focusable = false, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(field.Margin.Left + field.Padding.Left + 2, 0, 3, 0),
            TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis
        };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "HabitMuted");
        void Update() => hint.Visibility = field.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        Update();
        field.TextChanged += (_, _) => Update();
        return new Grid { ClipToBounds = true, Children = { field, hint } };
    }
}
