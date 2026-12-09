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
        base.PreviewKeyDown += (_, e) => HandleSelectionKey(e);

        InspectorHost.AddHandler(Keyboard.KeyDownEvent, new KeyEventHandler((_, e) =>
        {
            if (e.Key == Key.ImeProcessed && e.ImeProcessedKey == Key.Escape)
            {
                e.Handled = true;
                return;
            }
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key != Key.Escape) return;
            if (!e.Handled && !CollapseKeySelection()) FocusInspectorDeck();
            e.Handled = true;
        }), handledEventsToo: true);

        InspectorHost.PreviewKeyDown += (_, e) =>
        {
            HandleMultiShortcut(e);
            if (e.Handled || e.Key is not (Key.PageUp or Key.PageDown) || Keyboard.Modifiers != ModifierKeys.None ||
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

    private void HandleSelectionKey(KeyEventArgs e)
    {
        var source = e.OriginalSource as DependencyObject;
        if (!CanSelectKeys || InputAncestor<TextBox>(source) != null) return;
        var slot = InputAncestor<SlotButton>(source)?.Tag as int?;
        var key = e.Key == Key.ImeProcessed ? e.ImeProcessedKey : e.Key;
        var modifiers = Keyboard.Modifiers;
        if (key == Key.A && modifiers == ModifierKeys.Control &&
            (slot != null || ReferenceEquals(e.OriginalSource, this) || ReferenceEquals(e.OriginalSource, Edit)))
        {
            SelectAllKeys(slot ?? selectionLead ?? 0);
            e.Handled = true;
            return;
        }
        if (slot is not { } index) return;
        HandleMultiShortcut(e);
        if (e.Handled) return;
        if (key == Key.Enter && modifiers == ModifierKeys.None)
        {
            e.Handled = true;
            EditSlot(index, focusName: true);
            return;
        }
        if (key is not (Key.Left or Key.Right or Key.Up or Key.Down) ||
            modifiers is not (ModifierKeys.None or ModifierKeys.Shift)) return;
        e.Handled = true;

        var columns = Keys.Columns;
        var destination = key switch
        {
            Key.Left when index % columns > 0 => index - 1,
            Key.Right when index % columns < columns - 1 => index + 1,
            Key.Up when index >= columns => index - columns,
            Key.Down when index + columns < buttons.Count => index + columns,
            _ => index
        };
        if (destination == index) return;
        if (modifiers == ModifierKeys.Shift)
        {
            if (SelectKeyRectangle(selectionAnchor ?? index, destination)) buttons[destination].Focus();
        }
        else if (HasMultiSelection || SelectKeys([destination], destination, destination))
        {
            buttons[destination].Focus();
        }
    }

    private void HandleMultiShortcut(KeyEventArgs e)
    {
        if (!HasMultiSelection || !CanSelectKeys || InputAncestor<TextBox>(e.OriginalSource as DependencyObject) != null) return;
        var key = e.Key == Key.ImeProcessed ? e.ImeProcessedKey : e.Key;
        var modifiers = Keyboard.Modifiers;
        if (modifiers == ModifierKeys.None && key is Key.Delete or Key.Back)
        {
            e.Handled = true;
            ClearSelection();
        }
        else if (modifiers == ModifierKeys.Control && key == Key.C)
        {
            e.Handled = true;
            CopySelection();
        }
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
