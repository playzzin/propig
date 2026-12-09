using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace ProPig.Habits;

internal sealed partial class GeuttunDeckView
{
    private void ConfigureInspectorInput()
    {
        DeckBody.PreviewKeyDown += (_, e) =>
        {
            if (!UsesInspector || moving != null || RegistrationInProgress || Keyboard.Modifiers != ModifierKeys.None ||
                e.OriginalSource is not Button { Tag: int slot } key || !buttons.Contains(key)) return;
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                EditSlot(slot, focusName: true);
                return;
            }
            var columns = Keys.Columns;
            var destination = e.Key switch
            {
                Key.Left when slot % columns > 0 => slot - 1,
                Key.Right when slot % columns < columns - 1 && slot + 1 < buttons.Count => slot + 1,
                Key.Up when slot >= columns => slot - columns,
                Key.Down when slot + columns < buttons.Count => slot + columns,
                _ => slot
            };
            if (destination != slot && (IsInspectorSlot(destination) || ResolveUnsavedDraft()))
            {
                if (UsesInspector) SelectInspectorSlot(destination);
                buttons[destination].Focus();
            }
            if (e.Key is Key.Left or Key.Right or Key.Up or Key.Down) e.Handled = true;
        };

        InspectorHost.AddHandler(Keyboard.KeyDownEvent, new KeyEventHandler((_, e) =>
        {
            if (e.Key == Key.ImeProcessed && e.ImeProcessedKey == Key.Escape)
            {
                e.Handled = true;
                return;
            }
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key != Key.Escape) return;
            if (!e.Handled) FocusInspectorDeck();
            e.Handled = true;
        }), handledEventsToo: true);

        InspectorHost.PreviewKeyDown += (_, e) =>
        {
            if (e.Key is not (Key.PageUp or Key.PageDown) || Keyboard.Modifiers != ModifierKeys.None ||
                e.OriginalSource is not DependencyObject source || InputComboBox(source)?.IsDropDownOpen == true ||
                InputAncestor<GeuttunDeckShortcutField>(source) != null) return;
            var scroll = InspectorViewport.VerticalScrollBarVisibility == ScrollBarVisibility.Auto
                ? InspectorViewport : inspector?.Form.Scroll;
            if (scroll == null) return;
            if (e.Key == Key.PageUp) scroll.PageUp();
            else scroll.PageDown();
            e.Handled = true;
        };
    }

    private bool InspectorOwnsInput(DependencyObject? source) =>
        InspectorHost.IsKeyboardFocusWithin || InputAncestor<GroupBox>(source) == InspectorHost ||
        InputAncestor<GroupBox>(InputComboBox(source)) == InspectorHost;

    private static ComboBox? InputComboBox(DependencyObject? source) =>
        InputAncestor<ComboBox>(source) ??
        (InputAncestor<ComboBoxItem>(source) is { } item ? ItemsControl.ItemsControlFromItemContainer(item) as ComboBox : null);

    private static T? InputAncestor<T>(DependencyObject? element) where T : DependencyObject
    {
        while (element != null)
        {
            if (element is T ancestor) return ancestor;
            element = element is Visual or Visual3D ? VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element);
        }
        return null;
    }
}
