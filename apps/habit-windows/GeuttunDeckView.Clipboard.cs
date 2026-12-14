using System.IO;
using System.Runtime.InteropServices;
using System.Windows;

namespace ProPig.Habits;

internal sealed partial class GeuttunDeckView
{
    private const string BindingFormat = ProgramTransfer.DeckFormat;
    private ProgramTransfer? transfer;
    private readonly record struct CopiedKey(int Row, int Column, GeuttunDeckKey Key);
    private sealed record CopiedBinding(Guid Token, string Profile, CopiedKey[] Keys, int Rows, int Columns, bool IsBlock,
        GeuttunDeckPage[] Groups, string? MovePage, int[] Origins);
    private readonly Action<IDataObject> writeClipboard;
    private CopiedBinding? copiedBinding;

    private void CopyBinding(int slot) => CopyBindings([slot], isBlock: false);

    private void CopySelection()
    {
        if (!CanSelectKeys || !HasMultiSelection) return;
        CopyBindings([.. selectedSlots], isBlock: true);
    }

    // Place only a random reference on the Windows clipboard. Only explicit paste can request an in-process copy.
    private void CopyBindings(int[] slots, bool isBlock, bool move = false)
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
                move ? page.Id : null, move ? occupied : []);
            var data = new DataObject();
            data.SetData(BindingFormat, new MemoryStream(copy.Token.ToByteArray(), writable: false), autoConvert: false);
            writeClipboard(data);
            if (!IsLoaded || !current() || state == null || store.ActiveProfile(state) != profile) return;
            copiedBinding = copy;
            transfer = move ? null : new(store.LinkedLauncher, copy.Token,
                () => ReferenceEquals(copiedBinding, copy) && IsLoaded && current() && state != null &&
                    store.ActiveProfile(state) == profile,
                items: () => keys.Select(item => ProgramTransfer.AsButton(item.Key)).ToArray());
            if (move)
            {
                Say($"키 {keys.Length}개 이동 준비 · 이 페이지의 빈칸에서 Ctrl+V · Esc 취소");
                return;
            }
            Say(isBlock ? $"✓ 키 {keys.Length}개 복사됨 · 왼쪽 위에 놓을 키를 선택하고 Ctrl+V를 누르세요."
                : $"✓ ‘{keys[0].Key.Title}’ 복사됨 · 키나 런처 빈칸에서 Ctrl+V");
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
        if (copy.MovePage != null)
        {
            MoveCopiedKeys(at, copy);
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

    private void CutKeys(int slot)
    {
        if (HasMultiSelection && selectedSlots.Contains(slot)) CopyBindings([.. selectedSlots], true, move: true);
        else CopyBindings([slot], false, move: true);
    }

    // Cut is a pending intent. Delete and insert in one checked store edit after a valid paste.
    // Never export a move as a copy to another window or clone the IDs of a moved folder.
    private void MoveCopiedKeys(RegisterAt at, CopiedBinding copy)
    {
        if (at.Page != copy.MovePage || copy.Origins.Where((origin, i) =>
                at.Keys.GetValueOrDefault(origin) != copy.Keys[i].Key).Any())
            throw new InvalidOperationException("원본 키와 같은 페이지에서 다시 이동해 주세요.");
        int columns = Keys.Columns;
        if (at.Slot / columns + copy.Rows > Keys.Rows || at.Slot % columns + copy.Columns > columns)
            throw new InvalidOperationException("선택한 키가 모두 들어갈 위치를 고르세요.");
        var targets = copy.Keys.ToDictionary(k => at.Slot + k.Row * columns + k.Column, k => k.Key);
        if (targets.Keys.Any(id => IsBackSlot(id) || at.Keys.ContainsKey(id) && !copy.Origins.Contains(id)))
            throw new InvalidOperationException("다른 키가 있어요. 비어 있는 칸으로 옮겨 주세요.");
        var changes = copy.Origins.Union(targets.Keys).Select(id =>
            new GeuttunDeckSlotChange(id, at.Keys.GetValueOrDefault(id), targets.GetValueOrDefault(id))).ToArray();
        if (changes.All(c => c.Value == c.Expected)) { Say("이미 그 자리에 있어요."); return; }
        if (!CommitSlotChanges(at with { Kind = GeuttunDeckBatchKind.Edit }, changes,
                restoring: true, label: $"키 {copy.Keys.Length}개 이동")) return;
        copiedBinding = null;
        // The inspector can reselect the destination only after RegisterFrom releases its busy guard.
        var placedAt = RegistrationAt(targets.Keys.Min(), GeuttunDeckBatchKind.Edit);
        Dispatcher.InvokeAsync(() =>
        {
            if (!SameRegistration(placedAt) || RegistrationInProgress) return;
            FollowPlacedKey(placedAt.Slot);
        }, System.Windows.Threading.DispatcherPriority.Loaded);
        ShowLayoutNotice($"키 {copy.Keys.Length}개를 옮겼어요");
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
