using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;

namespace ProPig.Habits;

internal sealed partial class GeuttunDeckView
{
    private const string BindingFormat = ProgramTransfer.DeckFormat;
    private ProgramTransfer? transfer;
    private readonly record struct CopiedKey(int Row, int Column, GeuttunDeckKey Key);
    private sealed record CopiedBinding(Guid Token, string Profile, CopiedKey[] Keys, int Rows, int Columns, bool IsBlock,
        GeuttunDeckPage[] Groups, Move? Cut);
    private readonly Action<IDataObject> writeClipboard;
    private CopiedBinding? copiedBinding;

    // A vacancy automatically focuses catalog search. Only non-text payloads on an
    // untouched vacancy belong to the grid. All other text editing stays with WPF.
    private void PasteAtVacancy(GeuttunDeckEditor.KeyForm form, int slot, KeyEventArgs e)
    {
        var key = e.Key == Key.ImeProcessed ? e.ImeProcessedKey : e.Key;
        if (e.Handled || key != Key.V || Keyboard.Modifiers != ModifierKeys.Control ||
            !form.SearchField.IsKeyboardFocused || form.SearchField.Text.Length != 0 ||
            !CanSelectKeys || inspector is not { Expected: null } active || !ReferenceEquals(active.Form, form) ||
            !IsInspectorSlot(slot) || !form.IsPristine()) return;

        var at = RegistrationAt(slot, GeuttunDeckBatchKind.Paste);
        try
        {
            var data = readClipboard();
            if (data == null || !data.GetDataPresent(BindingFormat, false) &&
                !data.GetDataPresent(ProgramTransfer.LauncherFormat, false) &&
                !data.GetDataPresent(ProfileFormat, false) && !data.GetDataPresent(DataFormats.FileDrop, false)) return;
            e.Handled = true;
            // OLE can run a nested message loop. A new selection must never inherit this paste.
            if (e.IsRepeat || !SameRegistration(at) || !ReferenceEquals(active, inspector) ||
                !form.SearchField.IsKeyboardFocused || form.SearchField.Text.Length != 0 || !form.IsPristine()) return;
            _ = RegisterFrom(slot, () => data);
        }
        catch (Exception error) when (RegistrationError(error))
        {
            e.Handled = true;
            ClipboardBusy();
        }
    }

    private void CopyBinding(int slot) => CopyBindings([slot], isBlock: false);

    private void CopySelection()
    {
        if (!CanSelectKeys || !UsesCheckedKeys || selectedSlots.Count == 0) return;
        if (selectedSlots.Count == 1) { CopyBinding(selectedSlots.Min); return; }
        CopyBindings([.. selectedSlots], isBlock: true);
    }

    // Place only a random reference on the Windows clipboard. Only explicit paste can request an in-process copy.
    private void CutBinding(int slot)
    {
        if (!editing && !InWidgetSettings && !editorDialogOpen && !IsBackSlot(slot))
            CopyBindings([slot], isBlock: false, cut: true);
    }

    private void CopyBindings(int[] slots, bool isBlock, bool cut = false)
    {
        if (!IsLoaded || !current() || launching || RegistrationInProgress || !FlushInspectorEdit() || state == null || Page is not { } page) return;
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
            var targets = keys.Where(entry => entry.Key.Action == "group").Select(entry => entry.Key.Target).ToHashSet();
            var groups = saved.Pages.Where(group => targets.Contains(group.Id)).Select(group => group with { Keys = new(group.Keys) }).ToArray();
            var copy = new CopiedBinding(Guid.NewGuid(), profile, keys, height, width, isBlock, groups,
                cut ? new Move(profile, page.Id, occupied.Single(), keys[0].Key) : null);
            var data = new DataObject();
            data.SetData(BindingFormat, new MemoryStream(copy.Token.ToByteArray(), writable: false), autoConvert: false);
            writeClipboard(data);
            if (!IsLoaded || !current() || state == null || store.ActiveProfile(state) != profile) return;
            copiedProfiles = null;
            copiedBinding = copy;
            transfer = cut ? null : new(store.LinkedLauncher, copy.Token,
                () => ReferenceEquals(copiedBinding, copy) && IsLoaded && current() && state != null &&
                    store.ActiveProfile(state) == profile,
                items: () => keys.Select(item => ProgramTransfer.AsButton(item.Key)).ToArray());
            RefreshDragSource();
            if (!editing) HideLayoutNotice();
            Say(cut ? $"‘{keys[0].Key.Title}’ 이동 준비 · 빈칸을 Ctrl+클릭한 뒤 Ctrl+V · Esc 취소"
                : isBlock ? $"✓ 키 {keys.Length}개 복사됨 · 왼쪽 위에 놓을 키를 선택하고 Ctrl+V를 누르세요."
                : $"✓ ‘{keys[0].Key.Title}’ 복사됨 · 키나 런처 빈칸에서 Ctrl+V");
        }
        catch (ExternalException) { Say("! 클립보드를 사용할 수 없습니다. 잠시 후 다시 복사하세요.", warning: true); }
        catch (Exception error) when (RegistrationError(error)) { RefreshAfterConflict(error); }
    }

    private void OfferCopiedBinding(RegisterAt at, IDataObject data)
    {
        if (!SameRegistration(at)) return;
        if (copiedBinding is not {} copy || !store.Profiles(state!).Any(p => p.Id == copy.Profile) ||
            !data.TryGetData<MemoryStream>(BindingFormat, false, out var stream) || stream == null || stream.Length != 16 ||
            new Guid(stream.ToArray()) != copy.Token)
            throw new ArgumentException("이 그뚠뎃 창에서 키를 다시 복사하세요.");
        if (copy.Cut is { } source)
        {
            if (!SameRegistration(at) || !ReferenceEquals(copiedBinding, copy)) return;
            if (at.Profile != source.Profile)
                throw new InvalidOperationException("같은 프로필의 빈칸으로 이동하세요. 다른 프로필에는 Ctrl+C로 복사할 수 있어요.");
            if (at.Keys.ContainsKey(at.Slot))
                throw new InvalidOperationException("빈칸을 선택한 뒤 Ctrl+V를 누르세요. 원래 키는 그대로 있어요.");
            try
            {
                state = store.PlaceKeyInVacancy(source.Profile, source.PageId, source.Slot, source.Key, at.Page, at.Slot);
                copiedBinding = null;
                moving = null;
                Display();
                FollowPlacedKey(at.Slot);
                Say("", announce: false);
                ShowLayoutNotice($"‘{source.Key.Title}’ 키를 {SlotName(at.Slot)}로 옮겼어요");
            }
            catch (Exception error) when (RegistrationError(error)) { RefreshAfterConflict(error); }
            return;
        }
        if (copy.Groups.Length > 0 && Page?.IsGroup == true)
            throw new InvalidOperationException("키 폴더 안에는 또 다른 키 폴더를 넣을 수 없어요.");
        var currentPages = state!.Pages.Where(page => !page.IsGroup).Select(page => page.Id).ToHashSet(StringComparer.Ordinal);
        var links = copy.Keys.Where(entry => entry.Key.Action != "group").Select(entry => entry.Key)
            .Concat(copy.Groups.SelectMany(page => page.Keys.Values)).SelectMany(key => key.PageLinks());
        if (links.Any(link => !currentPages.Contains(link)))
            throw new ArgumentException("이 키가 가리키던 페이지가 없습니다. 다른 키를 복사하세요.");

        // A new owner gets its own copy, even if the original was removed after copying.
        if (copy.Groups.Length > 0)
        {
            var ids = copy.Groups.ToDictionary(group => group.Id, _ => Guid.NewGuid().ToString("N"), StringComparer.Ordinal);
            copy = copy with
            {
                Groups = copy.Groups.Select(group => group with { Id = ids[group.Id] }).ToArray(),
                Keys = copy.Keys.Select(entry => entry with { Key = entry.Key.MapPageLinks(id => ids.GetValueOrDefault(id, id)) }).ToArray()
            };
        }
        // Previously validated local keys remain copyable when the drive containing their target is disconnected.
        // Store validation still verifies the active profile, destination page and expected contents atomically.
        if (copy.IsBlock) OfferCopiedBlock(at, copy);
        else OfferRegistration(at, [new(at.Slot, at.Keys.GetValueOrDefault(at.Slot), copy.Keys[0].Key)], existingBinding: true, addedGroups: copy.Groups);
    }

    private void OfferCopiedBlock(RegisterAt at, CopiedBinding copy)
    {
        if (!editing || editorDialogOpen || moving != null)
            throw new InvalidOperationException("키 편집 모드에서 복사한 키를 붙여넣으세요.");

        var columns = Keys.Columns;
        if (at.Slot / columns + copy.Rows > Keys.Rows || at.Slot % columns + copy.Columns > columns)
        {
            var copiedCount = copy.Keys.Length;
            Say($"! 키 {copiedCount}개를 붙여넣으려면 {copy.Columns}열 × {copy.Rows}행이 들어가는 위치를 선택하세요.", warning: true);
            return;
        }

        // Empty slots define the block's bounds without replacing keys in the gaps.
        var changes = copy.Keys.Select(entry =>
        {
            var slot = at.Slot + entry.Row * columns + entry.Column;
            return new GeuttunDeckSlotChange(slot, at.Keys.GetValueOrDefault(slot), entry.Key);
        }).Where(change => change.Expected != change.Value).ToArray();
        OfferRegistration(at with { Kind = GeuttunDeckBatchKind.Paste }, changes, existingBinding: true, label: $"키 {changes.Length}개 붙여넣기",
            addedGroups: copy.Groups);
    }
}
