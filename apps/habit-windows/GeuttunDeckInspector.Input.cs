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
        PreviewTextInput += (_, e) =>
        {
            if (!CanSelectKeys || InputAncestor<SlotButton>(e.OriginalSource as DependencyObject)?.Tag is not int slot ||
                IsBackSlot(slot) || string.IsNullOrWhiteSpace(e.Text) || e.Text.Any(char.IsControl)) return;
            e.Handled = true;
            EditSlot(slot, focusSearch: true, searchText: e.Text);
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
            if (!e.Handled && !CollapseKeySelection()) FocusInspectorDeck();
            e.Handled = true;
        }), handledEventsToo: true);

        InspectorHost.PreviewKeyDown += (_, e) =>
        {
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
        if (e.Handled || InputAncestor<TextBox>(source) != null || InputComboBox(source)?.IsDropDownOpen == true ||
            InputAncestor<GeuttunDeckShortcutField>(source) != null) return;
        var button = InputAncestor<SlotButton>(source);
        var slot = button?.Tag as int?;
        var key = e.Key == Key.ImeProcessed ? e.ImeProcessedKey : e.Key;
        var modifiers = Keyboard.Modifiers;
        if (slot is int target && button?.IsKeyboardFocused == true && !InWidgetSettings && !IsBackSlot(target))
        {
            if (key == Key.Escape && modifiers == ModifierKeys.None && copiedBinding?.MovePage != null)
            {
                copiedBinding = null;
                Say("이동을 취소했어요.");
                e.Handled = true;
                return;
            }
            var transferKey = ButtonShortcuts.Transfer(key, modifiers);
            if (transferKey is Key.C or Key.X or Key.V)
            {
                e.Handled = true;
                if (e.IsRepeat || editorDialogOpen) return;
                switch (transferKey)
                {
                    case Key.C:
                        if (HasMultiSelection) CopySelection();
                        else CopyBinding(target);
                        break;
                    case Key.X: CutKeys(target); break;
                    case Key.V: _ = RegisterFrom(target, readClipboard); break;
                }
                return;
            }
        }
        if (key == Key.Delete && modifiers == ModifierKeys.None && slot is int focused)
        {
            if (button?.IsKeyboardFocused != true || InWidgetSettings || IsBackSlot(focused)) return;
            e.Handled = true;
            if (!e.IsRepeat) ClearSelection(HasMultiSelection ? null : focused);
            return;
        }
        if (!CanSelectKeys) return;
        if (selectedSlots.Count != 0 && modifiers == ModifierKeys.None && key is Key.Delete or Key.Back)
        {
            e.Handled = true;
            if (!e.IsRepeat) ClearSelection();
            return;
        }
        if (HasMultiSelection && modifiers == ModifierKeys.Control && key == Key.C)
        {
            e.Handled = true;
            if (!e.IsRepeat) CopySelection();
            return;
        }
        if (key == Key.A && modifiers == ModifierKeys.Control &&
            (slot != null || ReferenceEquals(e.OriginalSource, this) || ReferenceEquals(e.OriginalSource, Edit)))
        {
            SelectAllKeys(slot ?? selectionLead ?? 0);
            e.Handled = true;
            return;
        }
        if (slot is not { } index) return;
        if (key == Key.Enter && modifiers == ModifierKeys.None)
        {
            e.Handled = true;
            if (IsBackSlot(index)) LeaveCurrentGroup();
            else EditSlot(index, focusSearch: true);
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
        if (IsBackSlot(destination))
        {
            if (modifiers == ModifierKeys.None && SelectKeys([], null, null)) buttons[destination].Focus();
            return;
        }
        if (modifiers == ModifierKeys.Shift)
        {
            if (SelectKeyRectangle(selectionAnchor ?? index, destination)) buttons[destination].Focus();
        }
        else if (HasMultiSelection || SelectKeys([destination], destination, destination))
        {
            buttons[destination].Focus();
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
