using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;

namespace ProPig.Habits;

internal sealed record PcMiraBoxHotkey(string Name, ushort Key, PcMiraBoxHotkey.Modifiers With, bool ReturnToApp = false)
{
    [Flags]
    internal enum Modifiers { None = 0, Win = 1, Shift = 2, Ctrl = 4, Alt = 8 }

    private static readonly Dictionary<(ushort, Modifiers), PcMiraBoxHotkey> Supported = new PcMiraBoxHotkey[]
    {
        new("Win+Shift+S", 0x53, Modifiers.Win | Modifiers.Shift),
        new("Win+Shift+R", 0x52, Modifiers.Win | Modifiers.Shift),
        new("Win+V", 0x56, Modifiers.Win, ReturnToApp: true),
        new("Win+E", 0x45, Modifiers.Win),
        new("Ctrl+Shift+Esc", 0x1b, Modifiers.Ctrl | Modifiers.Shift),
        new("Win+S", 0x53, Modifiers.Win),
        new("Win+R", 0x52, Modifiers.Win),
        new("Win+A", 0x41, Modifiers.Win),
        new("Win+Z", 0x5a, Modifiers.Win, ReturnToApp: true),
        new("Win+Tab", 0x09, Modifiers.Win),
        new("Win+.", 0xbe, Modifiers.Win, ReturnToApp: true),
        new("Win+H", 0x48, Modifiers.Win, ReturnToApp: true)
    }.ToDictionary(key => (key.Key, key.With));

    internal static PcMiraBoxHotkey? Read(JsonElement settings)
    {
        if (Field(settings, "Coalesce").ValueKind != JsonValueKind.True ||
            Number(Field(settings, "hotkeyRadioButtonIndex")) != 0 ||
            Field(settings, "Hotkeys") is not { ValueKind: JsonValueKind.Array } keys ||
            keys.GetArrayLength() is < 1 or > 3) return null;

        var first = keys[0];
        if (Number(Field(first, "VKeyCode")) is not int key || key is <= 0 or > 255 ||
            !CodesMatch(Field(first, "VKeyCodes"), key) ||
            !ReadModifiers(first, out var modifiers)) return null;
        foreach (var empty in keys.EnumerateArray().Skip(1))
        {
            if (Number(Field(empty, "VKeyCode")) != -1 || !CodesMatch(Field(empty, "VKeyCodes"), -1) ||
                !ReadModifiers(empty, out var inactive) || inactive != Modifiers.None) return null;
        }
        return Supported.GetValueOrDefault(((ushort)key, modifiers));
    }

    private static bool ReadModifiers(JsonElement key, out Modifiers result)
    {
        result = Modifiers.None;
        foreach (var (field, flag) in new[] {
            ("KeyCmd", Modifiers.Win), ("KeyShift", Modifiers.Shift),
            ("KeyCtrl", Modifiers.Ctrl), ("KeyOption", Modifiers.Alt)
        })
        {
            if (Field(key, "R" + field).ValueKind is not (JsonValueKind.Undefined or JsonValueKind.False)) return false;
            var mode = Field(key, field).ValueKind;
            if (mode == JsonValueKind.True) result |= flag;
            else if (mode is not (JsonValueKind.Undefined or JsonValueKind.False)) return false;
        }
        return true;
    }

    private static bool CodesMatch(JsonElement value, int code) => value.ValueKind switch
    {
        JsonValueKind.Array => code < 0 ? value.GetArrayLength() == 0
            : value.GetArrayLength() == 1 && Number(value[0]) == code,
        JsonValueKind.String => value.GetString() == (code < 0 ? "" : code.ToString(CultureInfo.InvariantCulture)),
        _ => false
    };

    private static JsonElement Field(JsonElement node, string field) =>
        node.ValueKind == JsonValueKind.Object && node.TryGetProperty(field, out var value) ? value : default;

    private static int? Number(JsonElement value) =>
        value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) ? number : null;
}

// A native widget can replay its fixed shortcuts. For input-related shortcuts,
// restore the application that had focus before this widget was activated.
internal sealed class PcMiraBoxHotkeyTarget : IDisposable
{
    private readonly Window owner;
    private HwndSource? source;
    private (nint Window, uint Process) previous;

    internal PcMiraBoxHotkeyTarget(Window owner)
    {
        this.owner = owner;
        owner.SourceInitialized += Attach;
        Attach(owner, EventArgs.Empty);
        Remember(GetForegroundWindow());
    }

    private void Attach(object? sender, EventArgs args)
    {
        if (source != null || new WindowInteropHelper(owner).Handle == 0) return;
        source = HwndSource.FromHwnd(new WindowInteropHelper(owner).Handle);
        source?.AddHook(WindowMessage);
    }

    private nint WindowMessage(nint window, int message, nint request, nint otherWindow, ref bool handled)
    {
        const int activate = 0x0006;
        if (message == activate && (request.ToInt64() & 0xffff) != 0) Remember(otherWindow);
        return 0;
    }

    private void Remember(nint window)
    {
        if (!Usable(window)) return;
        GetWindowThreadProcessId(window, out var process);
        if (process != 0) previous = (window, process);
    }

    private bool Usable(nint window) => window != 0 && window != source?.Handle && window != GetShellWindow() &&
        IsWindowVisible(window) && !IsIconic(window);

    internal string Run(PcMiraBoxHotkey key)
    {
        if (source == null || source.IsDisposed) return "MiraBox 위젯 창을 확인해 주세요.";
        if (key.ReturnToApp && !Usable(GetForegroundWindow()))
        {
            var window = previous.Window;
            if (!Usable(window) || GetWindowThreadProcessId(window, out var process) == 0 || process != previous.Process ||
                !SetForegroundWindow(window) || GetForegroundWindow() != window)
                return "먼저 사용할 앱이나 입력칸을 선택한 뒤 이 키를 눌러 주세요.";
        }
        if (!Send(key)) return "Windows 단축키를 전달하지 못했습니다. 누른 보조 키를 놓고 다시 시도해 주세요.";
        return $"Windows에 {key.Name} 단축키를 전달했습니다.";
    }

    public void Dispose()
    {
        owner.SourceInitialized -= Attach;
        if (source is { IsDisposed: false }) source.RemoveHook(WindowMessage);
        source = null;
    }

    private static bool Send(PcMiraBoxHotkey key)
    {
        const ushort win = 0x5b, shift = 0xa0, ctrl = 0xa2;
        if (new[] { 0x5b, 0x5c, 0x10, 0x11, 0x12, (int)key.Key }.Any(vk => GetAsyncKeyState(vk) < 0)) return false;
        var keys = new List<ushort>(4);
        if (key.With.HasFlag(PcMiraBoxHotkey.Modifiers.Win)) keys.Add(win);
        if (key.With.HasFlag(PcMiraBoxHotkey.Modifiers.Ctrl)) keys.Add(ctrl);
        if (key.With.HasFlag(PcMiraBoxHotkey.Modifiers.Shift)) keys.Add(shift);
        keys.Add(key.Key);
        var input = keys.Select(k => Keyboard(k, false)).Concat(keys.AsEnumerable().Reverse().Select(k => Keyboard(k, true))).ToArray();
        var size = Marshal.SizeOf<Input>();
        var sent = SendInput((uint)input.Length, input, size);
        if (sent == input.Length) return true;
        if (sent != 0)
        {
            var release = keys.Take((int)Math.Min(sent, (uint)keys.Count)).Reverse().Select(k => Keyboard(k, true)).ToArray();
            SendInput((uint)release.Length, release, size);
        }
        return false;
    }

    private static Input Keyboard(ushort key, bool up)
    {
        var scan = MapVirtualKeyW(key, 4);
        const uint extended = 1, release = 2, useScanCode = 8;
        return new Input { Type = 1, Value = new InputUnion { Keyboard = new KeyboardInput {
            VirtualKey = scan == 0 ? key : (ushort)0, Scan = (ushort)(scan & 0xff),
            Flags = (scan == 0 ? 0 : useScanCode) | ((scan & 0xff00) != 0 ? extended : 0) | (up ? release : 0)
        } } };
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Input { internal uint Type; internal InputUnion Value; }
    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] internal KeyboardInput Keyboard;
        [FieldOffset(0)] internal MouseInput Mouse;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardInput { internal ushort VirtualKey, Scan; internal uint Flags, Time; internal nuint Extra; }
    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput { internal int X, Y; internal uint Data, Flags, Time; internal nuint Extra; }

    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern nint GetShellWindow();
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint window);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint process);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int virtualKey);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern uint MapVirtualKeyW(uint code, uint mode);
    [DllImport("user32.dll")] private static extern uint SendInput(uint count, Input[] inputs, int size);
}
