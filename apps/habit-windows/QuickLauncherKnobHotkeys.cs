using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace ProPig.Habits;

// Programmable dials send ordinary chords. Never open the HID device or edit Stream Dock profiles.
internal sealed class QuickLauncherKnobHotkeys : IDisposable
{
    private const uint Modifiers = 0x4007; // MOD_NOREPEAT | SHIFT | CONTROL | ALT
    private const int FirstKey = 0x76; // F7, F8, F9
    private readonly HwndSource receiver = new(new HwndSourceParameters("ProPig.LauncherKnob") { ParentWindow = -3 });
    private readonly Action<int> dispatch;
    private int registered;
    internal string? Error { get; }

    internal QuickLauncherKnobHotkeys(Action<int> dispatch)
    {
        this.dispatch = dispatch;
        for (int id = 1; id <= 3; id++)
        {
            if (!RegisterHotKey(receiver.Handle, id, Modifiers, (uint)(FirstKey + id - 1)))
            {
                Error = $"Ctrl+Alt+Shift+F{id+6} 등록 실패 · 다른 앱의 단축키를 확인한 뒤 다시 시도하세요.";
                Dispose();
                return;
            }
            registered++;
        }
        receiver.AddHook(Receive);
    }

    private nint Receive(nint window, int message, nint id, nint data, ref bool handled)
    {
        if (message != 0x0312 || id < 1 || id > registered || (data & 0xbfff) != 7 || (data >> 16) != FirstKey + id - 1) return 0;
        handled = true;
        dispatch(id == 3 ? 0 : id == 1 ? -1 : 1);
        return 0;
    }

    public void Dispose()
    {
        if (receiver.IsDisposed) return;
        if (registered == 3) receiver.RemoveHook(Receive);
        while (registered > 0) UnregisterHotKey(receiver.Handle, registered--);
        receiver.Dispose();
    }

    [DllImport("user32.dll")] private static extern bool RegisterHotKey(nint window, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(nint window, int id);
}
