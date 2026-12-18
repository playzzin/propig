using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace ProPig.Habits;

internal sealed partial class GeuttunDeckView
{
    public static readonly DependencyProperty KeySelectedProperty = DependencyProperty.RegisterAttached(
        "KeySelected", typeof(bool), typeof(GeuttunDeckView), new PropertyMetadata(false));
    public static bool GetKeySelected(DependencyObject element) => (bool)element.GetValue(KeySelectedProperty);

    private sealed class SlotButton : Button
    {
        // Drop feedback also sets ItemStatus. While something is dragged over the key its drop hint is
        // announced; afterwards the selection status comes back.
        static SlotButton() => AutomationProperties.ItemStatusProperty.OverrideMetadata(typeof(SlotButton),
            new FrameworkPropertyMetadata("", null, (element, value) =>
                GetDropHint(element) != null ? value : GetKeyDragSource(element) ? "이동 중" : ((SlotButton)element).selectionStatus ?? value));

        private string? selectionStatus;
        internal FaceStamp? Painted { get; set; }
        internal TextBlock? Caption { get; set; }
        internal Image? StillPicture { get; set; }

        protected override void OnIsPressedChanged(DependencyPropertyChangedEventArgs e)
        {
            base.OnIsPressedChanged(e);
            PaintMotion();
        }

        private void PaintMotion()
        {
            if (GetTemplateChild("Cap") is Border cap)
                GeuttunDeckBrandFace.PressSurface(cap, IsPressed, IsMouseOver && Mouse.LeftButton == MouseButtonState.Released);
        }
        protected override void OnMouseEnter(MouseEventArgs e) { base.OnMouseEnter(e); PaintMotion(); }
        protected override void OnMouseLeave(MouseEventArgs e) { base.OnMouseLeave(e); PaintMotion(); }

        internal SlotButton() => AutomationProperties.SetItemStatus(this, "");

        internal void PaintSelection(string? status)
        {
            if (selectionStatus == status) return;
            SetValue(KeySelectedProperty, status != null);
            selectionStatus = status;
            CoerceValue(AutomationProperties.ItemStatusProperty);
        }
    }

    private readonly SortedSet<int> selectedSlots = [];
    private (string Profile, string Page)? selectionPage;
    private int? selectionAnchor, selectionLead;
    private bool HasMultiSelection => editing && selectedSlots.Count > 1;
    private bool UsesCheckedKeys => editing && (pickingKeys || HasMultiSelection);
    private bool CanSelectKeys => IsLoaded && current() && editing && !InWidgetSettings && Page != null &&
        !editorDialogOpen && !launching && !RegistrationInProgress &&
        dragging == null && moving == null;

    private (string Profile, string Page)? CurrentSelectionPage() =>
        editing && state is { } snapshot && Page is { } page ? (store.ActiveProfile(snapshot), page.Id) : null;

    private void SyncSelectionPage()
    {
        var page = CurrentSelectionPage();
        if (selectionPage == page) return;
        ResetKeySelection();
        selectionPage = page;
    }

    private void ResetKeySelection()
    {
        selectionPage = null;
        selectedSlots.Clear();
        selectionAnchor = selectionLead = null;
    }

    private void PaintKeySelection()
    {
        PaintOrganization();
        var ordinal = 0;
        var count = selectedSlots.Count;
        for (var i = 0; i < buttons.Count; i++)
            ((SlotButton)buttons[i]).PaintSelection(selectedSlots.Contains(i) ? $"선택됨 · {count}개 중 {++ordinal}번째" : null);
    }

    private bool SetKeySelection(int[] slots, int? anchor, int? lead)
    {
        selectionAnchor = anchor;
        selectionLead = lead;
        if (selectedSlots.SetEquals(slots)) return false;
        selectedSlots.Clear();
        selectedSlots.UnionWith(slots);
        return true;
    }

    private bool SelectKeys(int[] slots, int? anchor, int? lead)
    {
        if (!CanSelectKeys) return false;
        if (Page?.IsGroup == true)
        {
            slots = slots.Where(slot => !IsBackSlot(slot)).ToArray();
            if (lead is { } index && IsBackSlot(index)) lead = slots.Length == 0 ? null : slots[0];
            if (anchor is { } start && IsBackSlot(start)) anchor = lead;
        }
        var page = CurrentSelectionPage();
        if ((slots.Length != 1 || !IsInspectorSlot(slots[0])) && !FlushInspectorEdit()) return false;
        if (!CanSelectKeys || page != CurrentSelectionPage()) return false;

        var changed = SetKeySelection(slots, anchor, lead);
        if (slots.Length == 0) CloseInspector();
        RefreshInspector();
        if (changed) AnnounceKeySelection();
        return true;
    }

    private void AnnounceKeySelection() => Say($"키 {selectedSlots.Count}개 선택");

    private void FollowPlacedKey(int slot)
    {
        if (InWidgetSettings || (uint)slot >= (uint)buttons.Count) return;
        if (editing && !SelectKeys([slot], slot, slot)) return;
        // A shell drop can arrive while Explorer still owns the foreground.
        if (IsKeyboardFocusWithin || Window.GetWindow(this)?.IsActive == true) buttons[slot].Focus();
    }

    private void ToggleKeySelection(int slot)
    {
        var slots = selectedSlots.Contains(slot) ? selectedSlots.Where(index => index != slot).ToArray() : [.. selectedSlots, slot];
        int? lead = slots.Contains(slot) ? slot : slots.Length == 0 ? null : slots[0];
        if (!SelectKeys(slots, lead, lead) || pickingKeys || lead == slot) return;
        // After Ctrl-click removes a key, a single-key shortcut must never act on
        // the key just unchecked. In pick mode focus can travel independently.
        if (lead is { } remaining) buttons[remaining].Focus();
        else Focus();
    }

    private bool SelectKeyRectangle(int anchor, int end)
    {
        var columns = Keys.Columns;
        var top = Math.Min(anchor / columns, end / columns);
        var bottom = Math.Max(anchor / columns, end / columns);
        var left = Math.Min(anchor % columns, end % columns);
        var right = Math.Max(anchor % columns, end % columns);
        var slots = new List<int>();
        for (var row = top; row <= bottom; row++)
            for (var column = left; column <= right; column++)
                slots.Add(row * columns + column);
        return SelectKeys([.. slots], anchor, end);
    }

    private void SelectAllKeys(int slot)
    {
        if (SelectKeys([.. Enumerable.Range(0, buttons.Count)], selectionAnchor ?? slot, slot)) buttons[slot].Focus();
    }

    private bool CollapseKeySelection()
    {
        if (!HasMultiSelection || selectionLead is not { } lead) return false;
        var slot = Keyboard.FocusedElement is SlotButton { Tag: int index } key && buttons.Contains(key)
            ? index : lead;
        if (SelectKeys([slot], slot, slot)) buttons[slot].Focus();
        return true;
    }

    private void BindSelectionCopy(Button button)
    {
        button.CommandBindings.Add(new CommandBinding(ApplicationCommands.Copy, (_, e) =>
        {
            if (!UsesCheckedKeys) return;
            if (button.IsKeyboardFocused) CopySelection();
            e.Handled = true;
        }, (_, e) =>
        {
            if (!UsesCheckedKeys) return;
            e.CanExecute = button.IsKeyboardFocused && CanSelectKeys && selectedSlots.Count > 0;
            e.Handled = true;
        }));
    }
}
