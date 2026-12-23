using System.Windows;

namespace ProPig.Habits;

internal sealed partial class GeuttunDeckView
{
    private void ConfigureMultiInspector()
    {
        InspectorContent.Content = null;
        MultiApplyColor.Click += (_, _) => ApplySelectionColor();
        GeuttunDeckEditor.AddSwatches(MultiSwatches, (Style)FindResource("XlChip"), value =>
        {
            MultiColor.Text = value;
            ApplySelectionColor();
        }, multiple: true);
        MultiGroup.Click += (_, _) => CreateSelectionGroup();
        MultiIconPicker.Content = GeuttunDeckEditor.IconGallery((Style)FindResource("XlChip"), ApplySelectionIcon, multiple: true);
    }

    private void PaintMultiInspector()
    {
        InspectorEmpty.Visibility = HasMultiSelection || inspector != null ? Visibility.Collapsed : Visibility.Visible;
        MultiGroup.Visibility = CanGroupSelection ? Visibility.Visible : Visibility.Collapsed;
        if (!HasMultiSelection)
        {
            if (ReferenceEquals(InspectorContent.Content, MultiInspector)) InspectorContent.Content = null;
            return;
        }
        if (!ReferenceEquals(InspectorContent.Content, MultiInspector)) InspectorContent.Content = MultiInspector;
        var count = Page is { } page ? selectedSlots.Count(page.Keys.ContainsKey) : 0;
        var hasKeys = count != 0;
        MultiSelectionTitle.Text = !hasKeys ? "빈칸만 선택했어요" : count == selectedSlots.Count
            ? "키 색상" : $"키 색상 · 빈칸 {selectedSlots.Count - count}개 제외";
        MultiSwatches.IsEnabled = MultiColor.IsEnabled = MultiApplyColor.IsEnabled = hasKeys;
        MultiIconPicker.IsEnabled = hasKeys;
    }

    private void ApplySelectionIcon(string icon)
    {
        if (!CanSelectKeys || !HasMultiSelection || selectionLead is not { } lead || !FlushInspectorEdit()) return;
        var at = RegistrationAt(lead, GeuttunDeckBatchKind.Edit);
        var changes = selectedSlots.Where(at.Keys.ContainsKey)
            .Where(slot => at.Keys[slot].StoredImage == null && at.Keys[slot].Icon != icon)
            .Select(slot => new GeuttunDeckSlotChange(slot, at.Keys[slot], at.Keys[slot] with { Icon = icon })).ToArray();
        if (changes.Length == 0) { Say("바꿀 기본 아이콘이 없어요. 사용자 이미지는 유지됩니다."); return; }
        if (CommitSlotChanges(at, changes, restoring: false, label: $"키 {changes.Length}개 아이콘 변경"))
            Say($"✓ 키 {changes.Length}개의 아이콘을 변경했습니다.");
    }

    private void ClearSelection(int? slot = null)
    {
        if (!IsLoaded || !current() || InWidgetSettings || Page == null || slot == null && !editing) return;
        if (!CanUseLayoutHistory())
        {
            Say("! 진행 중인 작업이 끝난 뒤 다시 비워 주세요.", warning: true);
            return;
        }
        // A pending swap is only a choice of destination. A successful clear cancels it
        // in CommitSlotChanges, just like any other edit. Never clear the source implicitly.
        if (!FlushInspectorEdit()) return;
        if (Page is not { } page) return;
        int[] slots = slot is { } index ? [index] : [.. selectedSlots];
        var changes = slots.Where(i => !IsBackSlot(i) && page.Keys.ContainsKey(i))
            .Select(index => new GeuttunDeckSlotChange(index, page.Keys[index], null)).ToArray();
        if (changes.Length == 0) return;
        var at = RegistrationAt(changes[0].Slot, GeuttunDeckBatchKind.Edit);
        var label = changes.Length == 1 ? null : $"키 {changes.Length}개 비우기";
        var before = state;
        var restoreFocus = Gathered && slot is int focused && buttons[focused].IsKeyboardFocused;
        if (CommitSlotChanges(at, changes, restoring: false, label: label))
        {
            // A collapsed cell cannot receive Ctrl+Z. Prefer the visible add cell to another live key.
            if (restoreFocus && packedFree >= 0) buttons[packedFree].Focus();
            ShowLayoutNotice(RemovedGroupsNotice(before, state) ?? (changes.Length == 1 ? "비웠어요" : $"키 {changes.Length}개를 비웠어요"));
        }
    }

    private void ApplySelectionColor()
    {
        if (!CanSelectKeys || !HasMultiSelection || selectionLead is not { } lead || !FlushInspectorEdit()) return;
        var at = RegistrationAt(lead, GeuttunDeckBatchKind.Edit);
        var color = MultiColor.Text.Trim().ToUpperInvariant();
        if (color.Length != 7 || color[0] != '#' || !color.Skip(1).All(char.IsAsciiHexDigit))
        {
            Say("! 색상 코드를 #RRGGBB 형식으로 입력하세요.", warning: true);
            MultiColor.Focus();
            return;
        }
        var changes = selectedSlots.Where(at.Keys.ContainsKey)
            .Select(slot => (Slot: slot, Key: at.Keys[slot]))
            .Where(entry => !string.Equals(entry.Key.Color, color, StringComparison.OrdinalIgnoreCase))
            .Select(entry => new GeuttunDeckSlotChange(entry.Slot, entry.Key, entry.Key with { Color = color }))
            .ToArray();
        var count = changes.Length;
        if (count == 0) return;
        if (CommitSlotChanges(at, changes, restoring: false, label: $"키 {count}개 색 변경"))
            Say($"✓ 키 {count}개의 색상을 적용했습니다.");
    }
}
