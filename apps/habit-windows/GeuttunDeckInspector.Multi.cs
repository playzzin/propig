using System.Windows;

namespace ProPig.Habits;

internal sealed partial class GeuttunDeckView
{
    private void ConfigureMultiInspector()
    {
        InspectorContent.Content = null;
        MultiApplyColor.Click += (_, _) => ApplySelectionColor();
        MultiClear.Click += (_, _) => ClearSelection();
        MultiCopy.Click += (_, _) => CopySelection();
        MultiGroup.Click += (_, _) => CreateSelectionGroup();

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
        MultiSelectionTitle.Text = $"{selectedSlots.Count}개 선택";
        var hasKeys = Page is { } page && selectedSlots.Any(page.Keys.ContainsKey);
        MultiColor.IsEnabled = MultiApplyColor.IsEnabled = MultiCopy.IsEnabled = MultiClear.IsEnabled = hasKeys;
    }

    private void ClearSelection(int? slot = null)
    {
        if (!CanUseLayoutHistory() || Page == null || moving != null || slot == null && !CanSelectKeys || !FlushInspectorEdit()) return;
        if (Page is not { } page) return;
        int[] slots = slot is { } index ? [index] : [.. selectedSlots];
        var changes = slots.Where(page.Keys.ContainsKey).Select(index => new GeuttunDeckSlotChange(index, page.Keys[index], null)).ToArray();
        if (changes.Length == 0) return;
        var at = RegistrationAt(changes[0].Slot, GeuttunDeckBatchKind.Edit);
        var label = changes.Length == 1 ? null : $"키 {changes.Length}개 비우기";
        var before = state;
        if (CommitSlotChanges(at, changes, restoring: false, label: label))
            ShowLayoutNotice(RemovedGroupsNotice(before, state) ?? (changes.Length == 1 ? "비웠어요" : $"키 {changes.Length}개를 비웠어요"));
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
