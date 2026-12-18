using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace ProPig.Habits;

internal sealed record LauncherKnobKeys(string Left = "Ctrl+Alt+Shift+F7", string Right = "Ctrl+Alt+Shift+F8",
    string Press = "Ctrl+Alt+Shift+F9")
{
    internal string For(int id) => id switch { 1 => Left, 2 => Right, 3 => Press, _ => throw new ArgumentOutOfRangeException() };
    internal LauncherKnobKeys Change(int id, string value) => id switch
    {
        1 => this with { Left = value }, 2 => this with { Right = value }, 3 => this with { Press = value },
        _ => throw new ArgumentOutOfRangeException()
    };
}

// Programmable dials send ordinary chords. Never open the HID device or edit Stream Dock profiles.
internal sealed class QuickLauncherKnobHotkeys : IDisposable
{
    private readonly HwndSource receiver = new(new HwndSourceParameters("ProPig.LauncherKnob") { ParentWindow = -3 });
    private readonly Action<int> dispatch;
    private readonly Dictionary<int, (uint Modifiers, ushort Key)> registered = [];
    private readonly Dictionary<int, string> errors = [];
    internal LauncherKnobKeys Keys { get; }
    internal string? Error => errors.Values.FirstOrDefault();
    internal string? ErrorFor(int id) => errors.GetValueOrDefault(id);
    internal nint Handle => receiver.Handle;

    internal static string? Invalid(string? value)
    {
        if (GeuttunDeckHotkey.Named(value) is not { } key || GeuttunDeckHotkey.IsBlocked(key.Key, key.With) ||
            key.NeedsConfirmation) return "Windows에서 사용할 수 없는 조합입니다.";
        if (key.IsShelfShortcut) return "그뚠뎃 보관함 호출과 겹치는 조합입니다.";
        if (key.With is GeuttunDeckHotkey.Modifiers.None or GeuttunDeckHotkey.Modifiers.Shift &&
            key.Key is not (>= 0x70 and <= 0x87)) return "일반 입력을 보호하려면 Ctrl 또는 Alt를 함께 누르세요.";
        return null;
    }

    private readonly int actionCount;

    internal QuickLauncherKnobHotkeys(Action<int> dispatch, LauncherKnobKeys? keys = null, bool single=false)
    {
        this.dispatch = dispatch;
        Keys = keys ?? new();
        actionCount = single ? 1 : 3;
        RetryMissing();
        receiver.AddHook(Receive);
    }

    // Keep the working chords reserved. Refreshing one direction must not open a race for the others.
    internal void RetryMissing()
    {
        if (receiver.IsDisposed) return;
        for (int id = 1; id <= actionCount; id++)
        {
            if (registered.ContainsKey(id)) continue;
            errors.Remove(id);
            var chord = Keys.For(id);
            if (Invalid(chord) is { } reason) { errors[id] = reason; continue; }
            var key = GeuttunDeckHotkey.Named(chord)!;
            var flags = key.With;
            uint modifiers = (flags.HasFlag(GeuttunDeckHotkey.Modifiers.Alt) ? 1u : 0u) |
                (flags.HasFlag(GeuttunDeckHotkey.Modifiers.Ctrl) ? 2u : 0u) |
                (flags.HasFlag(GeuttunDeckHotkey.Modifiers.Shift) ? 4u : 0u) |
                (flags.HasFlag(GeuttunDeckHotkey.Modifiers.Win) ? 8u : 0u);
            if (registered.ContainsValue((modifiers, key.Key))) errors[id] = "다른 노브 동작과 같은 단축키입니다.";
            else if (RegisterHotKey(receiver.Handle, id, 0x4000 | modifiers, key.Key))
                registered[id] = (modifiers, key.Key);
            else
            {
                int code = Marshal.GetLastWin32Error();
                errors[id] = code == 1409 ? "다른 앱이 사용 중입니다. 다른 조합을 기록하세요." :
                    $"Windows 등록 실패 ({code}) · 다른 조합을 기록하세요.";
            }
        }
    }

    private nint Receive(nint window, int message, nint id, nint data, ref bool handled)
    {
        if (message != 0x0312 || id is < 1 or > 3 || !registered.TryGetValue((int)id, out var chord) ||
            (data & 0xbfff) != chord.Modifiers || (data >> 16) != chord.Key) return 0;
        handled = true;
        dispatch(id == 3 ? 0 : id == 1 ? -1 : 1);
        return 0;
    }

    public void Dispose()
    {
        if (receiver.IsDisposed) return;
        receiver.RemoveHook(Receive);
        foreach (var id in registered.Keys) UnregisterHotKey(receiver.Handle, id);
        registered.Clear();
        receiver.Dispose();
    }

    [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterHotKey(nint window, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(nint window, int id);
}
