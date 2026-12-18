using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace ProPig.Habits;

// Ctrl+Alt+Shift+X brings the XL to the pointer. A Stream Dock key can send the same chord.
internal sealed class GeuttunXLSummonHotkey : IDisposable
{
    internal const string Shortcut = "Ctrl+Alt+Shift+X";
    internal const string ImagesShortcut = "Ctrl+Alt+Shift+I";
    internal const string ClipsShortcut = "Ctrl+Alt+Shift+V";
    internal const string SearchShortcut = "Ctrl+Alt+Shift+K";
    internal const string PrivacyShortcut = "Ctrl+Alt+Shift+P";
    private const int Privacy = 6;
    private readonly bool privacyRegistered;
    private const int Search = 5;
    private readonly Action? quickSearch;
    private readonly bool searchRegistered;
    private const int Id = 2, Images = 3, Clips = 4, HotkeyMessage = 0x0312;
    private const uint Modifiers = 0x4007, X = 0x58; // MOD_NOREPEAT | SHIFT | CONTROL | ALT

    private readonly HwndSource receiver = new(new HwndSourceParameters("ProPig.GeuttunXLSummonHotkey") { ParentWindow = -3 }); // HWND_MESSAGE
    private readonly Action summon;
    private readonly Action<bool> visitShelf;
    private readonly bool imagesRegistered, clipsRegistered;
    internal int? RegistrationError { get; }

    internal GeuttunXLSummonHotkey(Action summon, Action<bool> visitShelf, Action? quickSearch = null)
    {
        this.summon = summon;
        this.visitShelf = visitShelf;
        this.quickSearch = quickSearch;
        searchRegistered = quickSearch != null && RegisterHotKey(receiver.Handle, Search, Modifiers, 0x4B);
        privacyRegistered = quickSearch != null && RegisterHotKey(receiver.Handle, Privacy, Modifiers, 0x50);
        if (!RegisterHotKey(receiver.Handle, Id, Modifiers, X)) RegistrationError = Marshal.GetLastWin32Error();
        imagesRegistered = RegisterHotKey(receiver.Handle, Images, Modifiers, 0x49);
        clipsRegistered = RegisterHotKey(receiver.Handle, Clips, Modifiers, 0x56);
        receiver.AddHook(HandleMessage);
    }

    internal string Describe() => (RegistrationError switch
    {
        null => $"{Shortcut} · 커서 옆에 그뚠뎃 부르기",
        1409 => $"다른 앱이 {Shortcut}을 사용 중이라 그뚠뎃 호출 단축키를 등록하지 못했습니다.",
        _ => "그뚠뎃 호출 단축키를 등록하지 못했습니다. 트레이나 위젯 관리에서 그뚠뎃을 열 수 있습니다."
    }) + $"\n이미지 {ImagesShortcut}{(imagesRegistered ? "" : " (등록 실패)")}  ·  클립보드 {ClipsShortcut}{(clipsRegistered ? "" : " (등록 실패)")}" +
        $"\n빠른 실행 {SearchShortcut}{(searchRegistered ? "" : " (등록 실패 · Ctrl+K 사용)")}" +
        $"\n개인정보 보호 {PrivacyShortcut}{(privacyRegistered ? "" : " (등록 실패 · 빠른 설정 사용)")}";

    private nint HandleMessage(nint hwnd, int message, nint id, nint keys, ref bool handled)
    {
        if (message != HotkeyMessage) return 0;
        if (id == Privacy && privacyRegistered)
        {
            handled = true;
            DuoPrivacy.Current.Toggle();
            return 0;
        }
        if (DuoPrivacy.Current.Active) return 0;
        if (id == Search && searchRegistered)
        {
            handled = true;
            quickSearch!();
        }
        else if (id == Id && RegistrationError == null)
        {
            handled = true;
            summon();
        }
        else if ((id == Images && imagesRegistered) || (id == Clips && clipsRegistered))
        {
            handled = true;
            visitShelf(id == Images);
        }
        return 0;
    }

    public void Dispose()
    {
        if (receiver.IsDisposed) return;
        if (RegistrationError == null) UnregisterHotKey(receiver.Handle, Id);
        if (imagesRegistered) UnregisterHotKey(receiver.Handle, Images);
        if (clipsRegistered) UnregisterHotKey(receiver.Handle, Clips);
        if (searchRegistered) UnregisterHotKey(receiver.Handle, Search);
        if (privacyRegistered) UnregisterHotKey(receiver.Handle, Privacy);
        receiver.RemoveHook(HandleMessage);
        receiver.Dispose();
    }

    [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterHotKey(nint window, int id, uint modifiers, uint key);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool UnregisterHotKey(nint window, int id);
}
