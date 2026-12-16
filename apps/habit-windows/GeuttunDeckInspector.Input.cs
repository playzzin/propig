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
        if (key == Key.Delete && modifiers == ModifierKeys.None && slot is int focused)
        {
            if (button?.IsKeyboardFocused != true || InWidgetSettings || IsBackSlot(focused)) return;
            e.Handled = true;
            if (!e.IsRepeat) ClearSelection(UsesCheckedKeys ? null : focused);
            return;
        }
        if (!editing && !InWidgetSettings && button?.IsKeyboardFocused == true && slot is int active && buttons.Contains(button))
        {
            if (key == Key.Escape && modifiers == ModifierKeys.None && !IsSequenceRunning && copiedBinding?.Cut != null)
            {
                e.Handled = true;
                copiedBinding = null;
                RefreshDragSource();
                Say("이동을 취소했어요.");
                return;
            }
            if (modifiers == ModifierKeys.Control && key is Key.C or Key.X or Key.V)
            {
                e.Handled = true;
                if (e.IsRepeat || !CanUseLayoutHistory() || IsBackSlot(active)) return;
                if (key == Key.V && Page?.Keys.ContainsKey(active) == true)
                {
                    Say("이미 키가 있어요. 빈칸을 Ctrl+클릭하거나 우클릭 메뉴에서 교체해 주세요.", warning: true);
                    return;
                }
                if (key == Key.X) CutBinding(active);
                else
                {
                    var command = key == Key.C ? ApplicationCommands.Copy : ApplicationCommands.Paste;
                    if (command.CanExecute(null, button)) command.Execute(null, button);
                }
                return;
            }
            if (modifiers != ModifierKeys.None || key is not (Key.Left or Key.Right or Key.Up or Key.Down) ||
                !CanUseLayoutHistory()) return;
            e.Handled = true;
            // In "모아 보기" gaps are collapsed and columns describe the packed visual row.
            var visible = Gathered ? buttons.Where(b => b.IsVisible).ToList() : buttons;
            int indexInView = Gathered ? visible.IndexOf(button) : active;
            if (indexInView >= 0)
                visible[AdjacentSlot(indexInView, key, visible.Count)].Focus();
            return;
        }
        if (!CanSelectKeys) return;
        // A toolbar, page or profile can take focus without changing the grid selection.
        // Only the grid and explicit selection actions own the destructive shortcuts.
        if (!IsSelectionInput(source)) return;
        if ((selectedSlots.Count != 0 || pickingKeys) && modifiers == ModifierKeys.None && key is Key.Delete or Key.Back)
        {
            e.Handled = true;
            if (!e.IsRepeat) ClearSelection();
            return;
        }
        if (UsesCheckedKeys && modifiers == ModifierKeys.Control && key == Key.C)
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
            else if (pickingKeys) { if (!e.IsRepeat) ToggleKeySelection(index); }
            else EditSlot(index, focusSearch: true);
            return;
        }
        if (key is not (Key.Left or Key.Right or Key.Up or Key.Down) ||
            modifiers is not (ModifierKeys.None or ModifierKeys.Shift)) return;
        e.Handled = true;

        var destination = AdjacentSlot(index, key, buttons.Count);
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
        else if (UsesCheckedKeys || SelectKeys([destination], destination, destination))
        {
            buttons[destination].Focus();
        }
    }

    private int AdjacentSlot(int index, Key key, int count) => key switch
    {
        Key.Left when index % Keys.Columns > 0 => index - 1,
        Key.Right when index % Keys.Columns < Keys.Columns - 1 && index + 1 < count => index + 1,
        Key.Up when index >= Keys.Columns => index - Keys.Columns,
        Key.Down when index + Keys.Columns < count => index + Keys.Columns,
        _ => index
    };

    private bool IsSelectionInput(DependencyObject? source) =>
        ReferenceEquals(source, this) || ReferenceEquals(source, Edit) ||
        InputAncestor<SlotButton>(source) != null || InspectorOwnsInput(source) ||
        InputAncestor<Button>(source) is { } action && (action == PickKeys || action == MovePicked ||
            action == CopyPicked || action == ClearPicked);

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
