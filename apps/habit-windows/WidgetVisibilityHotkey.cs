using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace ProPig.Habits;

internal sealed class WidgetVisibilityHotkey : IDisposable
{
    internal const string Shortcut = "Ctrl+Alt+Shift+F11";
    private const int Id = 1, HotkeyMessage = 0x0312;
    private const uint Modifiers = 0x4007, F11 = 0x7A; // MOD_NOREPEAT | SHIFT | CONTROL | ALT

    private readonly HwndSource receiver = new(new HwndSourceParameters("ProPig.WidgetVisibilityHotkey") { ParentWindow = -3 }); // HWND_MESSAGE
    private readonly Action toggle;
    internal int? RegistrationError { get; }

    internal WidgetVisibilityHotkey(Action toggle, uint key = F11)
    {
        this.toggle = toggle;
        if (RegisterHotKey(receiver.Handle, Id, Modifiers, key)) receiver.AddHook(HandleMessage);
        else RegistrationError = Marshal.GetLastWin32Error();
    }

    private nint HandleMessage(nint hwnd, int message, nint id, nint keys, ref bool handled)
    {
        if (message == HotkeyMessage && id == Id)
        {
            handled = true;
            toggle();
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

    [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterHotKey(nint hwnd, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(nint hwnd, int id);
}
