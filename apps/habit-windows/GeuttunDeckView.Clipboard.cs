using System.IO;
using System.Runtime.InteropServices;
using System.Windows;

namespace ProPig.Habits;

internal sealed partial class GeuttunDeckView
{
    private const string BindingFormat = "ProPig.XL.KeyReference.v1";
    private readonly record struct CopiedKey(int Row, int Column, GeuttunDeckKey Key);
    private sealed record CopiedBinding(Guid Token, string Profile, CopiedKey[] Keys, int Rows, int Columns, bool IsBlock);
    private readonly Action<IDataObject> writeClipboard;
    private CopiedBinding? copiedBinding;

    private void CopyBinding(int slot) => CopyBindings([slot], isBlock: false);

    private void CopySelection()
    {
        if (!CanSelectKeys || !HasMultiSelection) return;
        CopyBindings([.. selectedSlots], isBlock: true);
    }

    // Place only a random reference on the Windows clipboard. Paths, URLs and custom artwork stay in this view.
    private void CopyBindings(int[] slots, bool isBlock)
    {
        if (!IsLoaded || !current() || launching || RegistrationInProgress || state == null || Page is not { } page) return;
        var occupied = slots.Where(page.Keys.ContainsKey).ToArray();
        if (occupied.Length == 0)
        {
            if (isBlock) Say("선택한 키 중 복사할 키가 없습니다.");
            return;
        }
        try
        {
            var profile = store.ActiveProfile(state);
            var saved = store.Read();
            if (!current() || store.ActiveProfile(saved) != profile || saved.ActivePageId != page.Id ||
                saved.Pages.FirstOrDefault(p => p.Id == page.Id) is not { } latest ||
                slots.Any(slot => latest.Keys.GetValueOrDefault(slot) != page.Keys.GetValueOrDefault(slot)))
                throw new InvalidOperationException("키가 바뀌었습니다. 최신 키를 확인한 뒤 다시 복사하세요.");

            var columns = Keys.Columns;
            var top = slots.Min(slot => slot / columns);
            var left = slots.Min(slot => slot % columns);
            var height = slots.Max(slot => slot / columns) - top + 1;
            var width = slots.Max(slot => slot % columns) - left + 1;
            var keys = occupied.Select(slot => new CopiedKey(slot / columns - top, slot % columns - left, page.Keys[slot])).ToArray();
            var copy = new CopiedBinding(Guid.NewGuid(), profile, keys, height, width, isBlock);
            var data = new DataObject();
            data.SetData(BindingFormat, new MemoryStream(copy.Token.ToByteArray(), writable: false), autoConvert: false);
            writeClipboard(data);
            if (!IsLoaded || !current() || state == null || store.ActiveProfile(state) != profile) return;
            copiedBinding = copy;
            Say(isBlock ? $"✓ 키 {keys.Length}개 복사됨 · 왼쪽 위에 놓을 키를 선택하고 Ctrl+V를 누르세요."
                : $"✓ ‘{keys[0].Key.Title}’ 복사됨 · 같은 프로필에서 붙일 키를 선택하고 Ctrl+V를 누르세요.");
        }
        catch (ExternalException) { Say("! 클립보드를 사용할 수 없습니다. 잠시 후 다시 복사하세요.", warning: true); }
        catch (Exception error) when (RegistrationError(error)) { RefreshAfterConflict(error); }
    }

    private void OfferCopiedBinding(RegisterAt at, IDataObject data)
    {
        if (!SameRegistration(at)) return;
        if (copiedBinding is not {} copy || copy.Profile != at.Profile ||
            !data.TryGetData<MemoryStream>(BindingFormat, false, out var stream) || stream == null || stream.Length != 16 ||
            new Guid(stream.ToArray()) != copy.Token)
            throw new ArgumentException("이 창의 현재 프로필에서 키를 다시 복사하세요.");
        if (copy.Keys.Any(entry => entry.Key.Action == "page" && state?.Pages.Any(p => p.Id == entry.Key.Target) != true))
            throw new ArgumentException("이 키가 가리키던 페이지가 없습니다. 다른 키를 복사하세요.");
        // Previously validated local keys remain copyable when the drive containing their target is disconnected.
        // Store validation still verifies the active profile, destination page and expected contents atomically.
        if (copy.IsBlock) OfferCopiedBlock(at, copy);
        else OfferRegistration(at, [new(at.Slot, at.Keys.GetValueOrDefault(at.Slot), copy.Keys[0].Key)], existingBinding: true);
    }

    private void OfferCopiedBlock(RegisterAt at, CopiedBinding copy)
    {
        if (!editing || editorDialogOpen || moving != null)
            throw new InvalidOperationException("키 편집 모드에서 복사한 키 묶음을 붙여넣으세요.");

        var columns = Keys.Columns;
        if (at.Slot / columns + copy.Rows > Keys.Rows || at.Slot % columns + copy.Columns > columns)
        {
            var copiedCount = copy.Keys.Length;
            ShowBatchPrompt(at, [], $"키 {copiedCount}개를 이 위치에 붙여넣을 수 없습니다. {copy.Columns}열 × {copy.Rows}행이 들어가는 키를 선택하세요.",
                copiedCount, "");
            return;
        }

        // Empty slots define the block's bounds without replacing keys in the gaps.
        GeuttunDeckSlotChange[] PlanChanges(RegisterAt destination) => copy.Keys.Select(entry =>
        {
            var slot = destination.Slot + entry.Row * columns + entry.Column;
            return new GeuttunDeckSlotChange(slot, destination.Keys.GetValueOrDefault(slot), entry.Key);
        }).Where(change => change.Expected != change.Value).ToArray();

        var changes = PlanChanges(at);
        if (changes.Length > 0 && HasUnsavedDraft)
        {
            if (!ResolveUnsavedDraft() || !IsLoaded || !current() ||
                CurrentSelectionPage() != (at.Profile, at.Page) || Page is not { } page) return;
            at = at with { Revision = revision, Keys = new(page.Keys) };
            changes = PlanChanges(at);
        }
        var count = changes.Length;
        if (count == 0)
        {
            Say("이미 같은 키가 등록되어 있습니다.");
            return;
        }
        at = at with { Kind = GeuttunDeckBatchKind.Paste };
        var occupied = changes.Count(change => change.Expected != null);
        var success = $"✓ 키 {count}개를 붙여넣었습니다.";
        var label = $"키 {count}개 붙여넣기";
        if (occupied == 0) CommitSelectionBatch(at, changes, success, restoring: true, label);
        else ShowBatchPrompt(at, changes, $"키 {count}개를 붙여넣을까요? 기존 키 {occupied}개를 교체합니다.", count, success, label: label);
    }
}
