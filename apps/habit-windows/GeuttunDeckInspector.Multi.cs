using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;

namespace ProPig.Habits;

internal sealed partial class GeuttunDeckView
{
    private sealed record BatchPrompt(Confirmation Pending, bool HasChanges);
    private BatchPrompt? batchPrompt;

    private void ConfigureMultiInspector()
    {
        InspectorContent.Content = null;
        MultiApplyColor.Click += (_, _) => ApplySelectionColor();
        MultiClear.Click += (_, _) => ClearSelection();
        MultiCopy.Click += (_, _) => CopySelection();

        // Share the in-deck replacement prompt and handle batch buttons before registration does.
        ReplaceKey.Click += (_, e) => e.Handled = FinishBatchPrompt(accept: true);
        KeepKey.Click += (_, e) => e.Handled = FinishBatchPrompt(accept: false);
    }

    private void PaintMultiInspector()
    {
        InspectorEmpty.Visibility = HasMultiSelection || inspector != null ? Visibility.Collapsed : Visibility.Visible;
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

    private RegisterAt? CaptureSelectionBatch()
    {
        if (!CanSelectKeys || !HasMultiSelection || Page is not { } page ||
            CurrentSelectionPage() is not { } scope || selectionLead is not { } lead) return null;
        return new(scope.Profile, page.Id, revision, lead, new(page.Keys), GeuttunDeckBatchKind.Edit);
    }

    private void ClearSelection()
    {
        if (CaptureSelectionBatch() is not { } at) return;
        var changes = selectedSlots.Select(slot => new GeuttunDeckSlotChange(slot, at.Keys.GetValueOrDefault(slot), null)).ToArray();
        var occupied = changes.Count(change => change.Expected != null);
        if (occupied == 0)
        {
            Say("선택한 키가 이미 비어 있습니다.");
            return;
        }
        var count = changes.Length;
        var message = occupied == count ? $"키 {count}개를 비울까요?" : $"선택한 키 {count}개 중 등록된 키 {occupied}개를 비울까요?";
        ShowBatchPrompt(at, changes, message, count, $"✓ 키 {count}개를 비웠습니다.", clear: true, label: $"키 {count}개 비우기");
    }

    private void ApplySelectionColor()
    {
        if (CaptureSelectionBatch() is not { } at) return;
        var color = MultiColor.Text.Trim().ToUpperInvariant();
        if (color.Length != 7 || color[0] != '#' || !color.Skip(1).All(char.IsAsciiHexDigit))
        {
            Say("! 색상 코드를 #RRGGBB 형식으로 입력하세요.", warning: true);
            MultiColor.Focus();
            return;
        }
        var changes = selectedSlots.Select(slot =>
        {
            var key = at.Keys.GetValueOrDefault(slot);
            return new GeuttunDeckSlotChange(slot, key, key == null ? null : key with { Color = color });
        }).ToArray();
        if (changes.All(change => change.Expected == change.Value)) return;
        var colored = changes.Count(change => change.Value != null);
        CommitSelectionBatch(at, changes, $"✓ 키 {colored}개의 색상을 적용했습니다.", restoring: false, label: $"키 {colored}개 색 변경");
    }

    private void ShowBatchPrompt(RegisterAt at, GeuttunDeckSlotChange[] changes, string message, int count, string success, bool clear = false,
        string? label = null)
    {
        var canAccept = changes.Length > 0;
        // Either Replace handler may run first; both apply through the shared confirmation and reset the buttons.
        var pending = new Confirmation(at, () =>
        {
            ResetBatchPrompt();
            if (changes.Length > 0 && SameRegistration(at) && editing) CommitSelectionBatch(at, changes, success, restoring: !clear, label);
        });
        confirmation = pending;
        batchPrompt = new(pending, changes.Length > 0);
        ReplacementText.Text = message;
        AutomationProperties.SetName(ReplacementText, message);
        KeepKey.Content = canAccept ? "취소" : "닫기";
        AutomationProperties.SetName(KeepKey, canAccept ? clear ? "키 비우기 취소" : "키 붙여넣기 취소" : "붙여넣기 안내 닫기");
        ReplaceKey.Content = clear ? "비우기" : "교체";
        ReplaceKey.Visibility = canAccept ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetName(ReplaceKey, clear ? $"키 {count}개 비우기" : $"키 {count}개 붙여넣기");
        RegistrationPrompt.Visibility = Visibility.Visible;
        UIElementAutomationPeer.CreatePeerForElement(ReplacementText)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        KeepKey.Focus();
    }

    private void ResetBatchPrompt()
    {
        if (batchPrompt == null) return;
        batchPrompt = null;
        KeepKey.Content = "취소";
        AutomationProperties.SetName(KeepKey, "키 교체 취소");
        ReplaceKey.Content = "교체";
        ReplaceKey.Visibility = Visibility.Visible;
        AutomationProperties.SetName(ReplaceKey, "새 키로 교체");
    }

    private bool FinishBatchPrompt(bool accept)
    {
        if (batchPrompt is not { } batch || !ReferenceEquals(batch.Pending, confirmation)) return false;
        var pending = batch.Pending;
        HideConfirmation();
        ResetBatchPrompt();
        if (accept) pending.Apply();
        else if (batch.HasChanges && SameRegistration(pending.At) && editing) Say("기존 키를 유지했습니다.");
        if (IsLoaded && current()) buttons[pending.At.Slot].Focus();
        return true;
    }

    private void CommitSelectionBatch(RegisterAt at, GeuttunDeckSlotChange[] changes, string message, bool restoring, string? label = null)
    {
        if (!editing || !SameRegistration(at)) return;
        try
        {
            state = store.ApplySlotChanges(at.Profile, at.Page, changes, restoring, at.Kind, label);
            Display();
            Say(message);
        }
        catch (Exception error) when (RegistrationError(error)) { RefreshAfterConflict(error); }
    }
}
