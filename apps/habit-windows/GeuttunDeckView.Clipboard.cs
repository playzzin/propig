using System.IO;
using System.Runtime.InteropServices;
using System.Windows;

namespace ProPig.Habits;

internal sealed partial class GeuttunDeckView
{
    private const string BindingFormat = "ProPig.XL.KeyReference.v1";
    private sealed record CopiedBinding(Guid Token, string Profile, GeuttunDeckKey Key);
    private readonly Action<IDataObject> writeClipboard;
    private CopiedBinding? copiedBinding;

    // Place only a random reference on the Windows clipboard. Paths, URLs and custom artwork stay in this view.
    private void CopyBinding(int slot)
    {
        if (!IsLoaded || !current() || launching || RegistrationInProgress || state == null ||
            Page is not {} page || !page.Keys.TryGetValue(slot, out var key)) return;
        try
        {
            var profile = store.ActiveProfile(state);
            var saved = store.Read();
            if (!current() || store.ActiveProfile(saved) != profile || saved.ActivePageId != page.Id ||
                saved.Pages.FirstOrDefault(p => p.Id == page.Id)?.Keys.GetValueOrDefault(slot) != key)
                throw new InvalidOperationException("키가 바뀌었습니다. 최신 키를 확인한 뒤 다시 복사하세요.");
            var copy = new CopiedBinding(Guid.NewGuid(), profile, key);
            var data = new DataObject();
            data.SetData(BindingFormat, new MemoryStream(copy.Token.ToByteArray(), writable: false), autoConvert: false);
            writeClipboard(data);
            if (!IsLoaded || !current() || state == null || store.ActiveProfile(state) != profile) return;
            copiedBinding = copy;
            Say($"✓ ‘{key.Title}’ 복사됨 · 같은 프로필에서 붙일 키를 선택하고 Ctrl+V를 누르세요.");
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
        if (copy.Key.Action == "page" && state?.Pages.Any(p => p.Id == copy.Key.Target) != true)
            throw new ArgumentException("이 키가 가리키던 페이지가 없습니다. 다른 키를 복사하세요.");
        // Previously validated local keys remain copyable when the drive containing their target is disconnected.
        // Store validation still verifies the active profile, destination page and expected contents atomically.
        OfferRegistration(at, [new(at.Slot, at.Keys.GetValueOrDefault(at.Slot), copy.Key)], existingBinding: true);
    }
}
