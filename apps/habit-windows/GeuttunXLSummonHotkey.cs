using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace ProPig.Habits;

// Ctrl+Alt+Shift+X brings the XL to the pointer. A Stream Dock key can send the same chord.
internal sealed class GeuttunXLSummonHotkey : IDisposable
{
    internal const string Shortcut = "Ctrl+Alt+Shift+X";
    private const int Id = 2, HotkeyMessage = 0x0312;
    private const uint Modifiers = 0x4007, X = 0x58; // MOD_NOREPEAT | SHIFT | CONTROL | ALT

    private readonly HwndSource receiver = new(new HwndSourceParameters("ProPig.GeuttunXLSummonHotkey") { ParentWindow = -3 }); // HWND_MESSAGE
    private readonly Action summon;
    internal int? RegistrationError { get; }

    internal GeuttunXLSummonHotkey(Action summon)
    {
        this.summon = summon;
        if (RegisterHotKey(receiver.Handle, Id, Modifiers, X)) receiver.AddHook(HandleMessage);
        else RegistrationError = Marshal.GetLastWin32Error();
    }

    internal string Describe() => RegistrationError switch
    {
        null => $"{Shortcut} · 커서 옆에 그뚠XL 부르기",
        1409 => $"다른 앱이 {Shortcut}을 사용 중이라 그뚠XL 호출 단축키를 등록하지 못했습니다.",
        _ => "그뚠XL 호출 단축키를 등록하지 못했습니다. 트레이나 위젯 관리에서 XL을 열 수 있습니다."
    };

    private nint HandleMessage(nint hwnd, int message, nint id, nint keys, ref bool handled)
    {
        if (message == HotkeyMessage && id == Id)
        {
            handled = true;
            summon();
        }
        return 0;
    }

    public void Dispose()
    {
        if (receiver.IsDisposed) return;
        if (RegistrationError == null)
        {
            UnregisterHotKey(receiver.Handle, Id);
            receiver.RemoveHook(HandleMessage);
        }
        receiver.Dispose();
    }

    [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterHotKey(nint window, int id, uint modifiers, uint key);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool UnregisterHotKey(nint window, int id);
}
