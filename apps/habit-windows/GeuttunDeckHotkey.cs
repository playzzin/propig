using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;

namespace ProPig.Habits;

internal sealed partial record GeuttunDeckHotkey(string Name, ushort Key, GeuttunDeckHotkey.Modifiers With,
    GeuttunDeckHotkey.Destination Target = GeuttunDeckHotkey.Destination.Windows)
{
    [Flags]
    internal enum Modifiers { None = 0, Win = 1, Shift = 2, Ctrl = 4, Alt = 8 }

    internal enum Destination { Windows, PreviousApp, Browser, Obs, WorkstationLock }

    internal bool NeedsConfirmation => Target == Destination.WorkstationLock || Key == 0x73 && With == Modifiers.Alt;

    private static readonly Dictionary<(ushort, Modifiers), GeuttunDeckHotkey> Supported = new GeuttunDeckHotkey[]
    {
        new("Win+Shift+S", 0x53, Modifiers.Win | Modifiers.Shift),
        new("Win+Shift+R", 0x52, Modifiers.Win | Modifiers.Shift),
        new("Win+V", 0x56, Modifiers.Win, Destination.PreviousApp),
        new("Win+E", 0x45, Modifiers.Win),
        new("Ctrl+Shift+Esc", 0x1b, Modifiers.Ctrl | Modifiers.Shift),
        new("Win+S", 0x53, Modifiers.Win),
        new("Win+R", 0x52, Modifiers.Win),
        new("Win+A", 0x41, Modifiers.Win),
        new("Win+Z", 0x5a, Modifiers.Win, Destination.PreviousApp),
        new("Win+Tab", 0x09, Modifiers.Win),
        new("Win+.", 0xbe, Modifiers.Win, Destination.PreviousApp),
        new("Win+H", 0x48, Modifiers.Win, Destination.PreviousApp),
        // Win+L cannot be sent as input, so this preset asks Windows to lock directly.
        new("PC 잠금 (Win+L)", 0x4c, Modifiers.Win, Destination.WorkstationLock),
        new("Enter", 0x0d, Modifiers.None, Destination.Browser),
        new("Esc", 0x1b, Modifiers.None, Destination.Browser),
        new("Page Up", 0x21, Modifiers.None, Destination.Browser),
        new("Page Down", 0x22, Modifiers.None, Destination.Browser),
        new("Ctrl+R", 0x52, Modifiers.Ctrl, Destination.Browser)
    }.Concat(Enumerable.Range(1, 8).Select(number => new GeuttunDeckHotkey($"Ctrl+Alt+Shift+F{number}",
        (ushort)(0x6f + number), Modifiers.Ctrl | Modifiers.Alt | Modifiers.Shift, Destination.Obs)))
        .ToDictionary(key => (key.Key, key.With));

    internal static IReadOnlyList<string> Names { get; } = Supported.Values.Select(k => k.Name).ToArray();
    internal static GeuttunDeckHotkey? Named(string? name) =>
        Supported.Values.FirstOrDefault(k => k.Name == name) ?? ParseChord(name);

    internal const string OwnShortcutWarning = "그뚠 자신의 단축키예요. 누르면 그뚠뎃이 다시 반응해요.";
    internal const string BlockedShortcutWarning = "Windows가 막는 조합이라 실행되지 않아요.";

    internal bool IsShelfShortcut => Name is GeuttunXLSummonHotkey.ImagesShortcut or GeuttunXLSummonHotkey.ClipsShortcut;
    internal bool IsOwnShortcut => IsShelfShortcut || Name == GeuttunXLSummonHotkey.Shortcut ||
        Name == WidgetVisibilityHotkey.Shortcut || PcMiraBoxHotkey.UsesChord(Key, With);

    internal static string? MatchingKeys(IReadOnlyList<GeuttunDeckPage> pages, string currentPage, int currentSlot, string value)
    {
        if (Named(value) is not { } wanted) return null;
        var labels = pages.SelectMany(page => page.Keys.OrderBy(pair => pair.Key)
            .Where(pair => (page.Id != currentPage || pair.Key != currentSlot) &&
                pair.Value.Actions().Any(step => step.Action == "hotkey" && Named(step.Target) is { } chord &&
                    chord.Key == wanted.Key && chord.With == wanted.With))
            .Select(pair => page.Id == currentPage ? $"{pair.Key + 1}번" :
                $"{page.Name}{(page.IsGroup ? "" : " 페이지")} {pair.Key + 1}번")).ToArray();
        return labels.Length == 0 ? null : "같은 조합을 보내는 키: " + string.Join(" · ", labels);
    }

    internal ushort[] InputKeys()
    {
        var keys = new List<ushort>(5);
        if (With.HasFlag(Modifiers.Win)) keys.Add(0x5b);
        if (With.HasFlag(Modifiers.Ctrl)) keys.Add(0xa2);
        if (With.HasFlag(Modifiers.Alt)) keys.Add(0xa4);
        if (With.HasFlag(Modifiers.Shift)) keys.Add(0xa0);
        keys.Add(Key);
        return keys.ToArray();
    }

    internal static GeuttunDeckHotkey? Read(JsonElement settings)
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
        return Compose((ushort)key, modifiers);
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

// A user-invoked shortcut targets Windows or a verified application. For application shortcuts,
// restore the application that had focus before this widget was activated.
internal sealed class GeuttunDeckHotkeyTarget : IDisposable
{
    private readonly Window owner;
    private HwndSource? source;
    private (nint Window, uint Process) previous;
    private (nint Window, uint Process) pasteTarget;

    internal GeuttunDeckHotkeyTarget(Window owner)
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
        // Don't let our own pair of Escape presses exit full screen, navigate
        // out of a group or dismiss an editor. Physical key events pass through.
        if (message is 0x100 or 0x101 && request == 0x1B && GetMessageExtraInfo() == StopTag)
        {
            handled = true;
            return 0;
        }
        const int activate = 0x0006;
        if (message == activate && (request.ToInt64() & 0xffff) != 0)
        {
            Remember(otherWindow);
            // Never fall back to a stale app when the immediate predecessor was a shell or our own window.
            pasteTarget = ApplicationWindow(otherWindow, out var pid) ? (otherWindow, pid) : default;
        }
        return 0;
    }

    internal string? PasteTargetName()
    {
        var (window, pid) = pasteTarget;
        if (!ApplicationWindow(window, out var actual) || actual != pid) return null;
        try
        {
            using var process = Process.GetProcessById((int)pid);
            return process.ProcessName;
        }
        catch (Exception error) when (error is ArgumentException or Win32Exception or InvalidOperationException)
        { return null; }
    }

    internal bool PastePrevious(Func<bool> valid)
    {
        if (source == null || source.IsDisposed || GetForegroundWindow() != source.Handle) return false;
        var (window, pid) = pasteTarget;
        if (!ApplicationWindow(window, out var actual) || actual != pid || !valid() || !SetForegroundWindow(window)) return false;
        return GetForegroundWindow() == window && ApplicationWindow(window, out actual) && actual == pid && valid() &&
            Send(new GeuttunDeckHotkey("Ctrl+V", 0x56, GeuttunDeckHotkey.Modifiers.Ctrl));
    }

    private void Remember(nint window)
    {
        if (ApplicationWindow(window, out var process)) previous = (window, process);
    }

    private static bool ApplicationWindow(nint window, out uint process)
    {
        process = 0;
        return window != 0 && window != GetShellWindow() && IsWindowVisible(window) && !IsIconic(window) &&
            GetWindowThreadProcessId(window, out process) != 0 && process != 0 && process != (uint)Environment.ProcessId;
    }

    private static bool IsBrowser(uint id)
    {
        try
        {
            using var process = Process.GetProcessById((int)id);
            return process.ProcessName.ToLowerInvariant() is "chrome" or "msedge" or "firefox" or "brave" or "opera"
                or "vivaldi" or "arc" or "aside";
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception) { return false; }
    }

    private bool FocusApplication(bool browser)
    {
        if (ApplicationWindow(GetForegroundWindow(), out var active)) return !browser || IsBrowser(active);
        var (window, process) = previous;
        return ApplicationWindow(window, out var actual) && actual == process && (!browser || IsBrowser(actual)) &&
            SetForegroundWindow(window) && GetForegroundWindow() == window;
    }

    private static bool ObsIsRunning()
    {
        using var current = Process.GetCurrentProcess();
        var instances = Process.GetProcessesByName("obs64");
        try { return instances.Any(process => process.SessionId == current.SessionId && !process.HasExited); }
        catch (Exception e) when (e is InvalidOperationException or Win32Exception) { return false; }
        finally
        {
            foreach (var process in instances) process.Dispose();
        }
    }

    internal string Run(GeuttunDeckHotkey key, Func<bool> current)
    {
        if (source == null || source.IsDisposed) return "! 그뚠뎃 창을 확인해 주세요.";
        if (!current()) return "! 계정이나 키가 바뀌어 취소했습니다.";
        if (GeuttunDeckHotkey.IsBlocked(key.Key, key.With)) return "! " + GeuttunDeckHotkey.BlockedShortcutWarning;
        if (key.NeedsConfirmation)
        {
            bool locking = key.Target == GeuttunDeckHotkey.Destination.WorkstationLock;
            if (MessageBox.Show(owner, locking ? "지금 이 PC를 잠글까요?" : "이전에 사용하던 창에 닫기 단축키를 보낼까요?", locking ? "그뚠뎃 · PC 잠금" : "그뚠뎃 · 창 닫기",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes || !current())
                return "! 단축키 실행을 취소했습니다.";
        }
        switch (key.Target)
        {
            case GeuttunDeckHotkey.Destination.WorkstationLock:
                return LockWorkStation() ? "✓ Windows에 PC 잠금을 요청했습니다." : "! Windows가 PC 잠금 요청을 받지 못했습니다.";
            case GeuttunDeckHotkey.Destination.Obs when !ObsIsRunning():
                return "! OBS Studio를 실행한 뒤 이 키를 눌러 주세요.";
            case GeuttunDeckHotkey.Destination.Browser when !FocusApplication(browser: true):
                return "! 조작할 브라우저 창을 선택한 뒤 이 키를 눌러 주세요.";
            case GeuttunDeckHotkey.Destination.PreviousApp when !FocusApplication(browser: false):
                return "! 먼저 사용할 앱이나 입력칸을 선택한 뒤 이 키를 눌러 주세요.";
        }
        if (!current() || !Send(key)) return "! Windows 단축키를 전달하지 못했습니다. 누른 보조 키를 놓고 다시 시도해 주세요.";
        return $"✓ Windows에 {key.Name} 단축키를 전달했습니다.";
    }

    public void Dispose()
    {
        owner.SourceInitialized -= Attach;
        if (source is { IsDisposed: false }) source.RemoveHook(WindowMessage);
        source = null;
    }

    private const int StopTag = 0x4754534B;

    // Windows Skydive listens for two Esc presses outside its text box.
    // https://learn.chatgpt.com/docs/features/skydive
    // Keep both presses in one input batch on the deck. Never restore a
    // previous window for this gesture and never target a background app.
    internal bool StopSkydive(SkydiveWindow expected)
    {
        if (source is not { IsDisposed: false } window || !owner.IsActive ||
            expected.State != SkydiveState.Task ||
            WindowsLaunchMonitor.ReadSkydive() != expected) return false;
        const ushort esc = 0x1B;
        if (new[] { 0x5b, 0x5c, 0x10, 0x11, 0x12, esc }.Any(vk => GetAsyncKeyState(vk) < 0)) return false;
        var down = Keyboard(esc, false);
        var up = Keyboard(esc, true);
        down.Value.Keyboard.Extra = up.Value.Keyboard.Extra = StopTag;
        Input[] pair = [down, up, down, up];
        if (window.Handle == 0 || GetForegroundWindow() != window.Handle) return false;
        var size = Marshal.SizeOf<Input>();
        var sent = SendInput(4, pair, size);
        if (sent is 1 or 3) SendInput(1, [up], size);
        return sent == 4;
    }

    private static bool Send(GeuttunDeckHotkey key)
    {
        if (new[] { 0x5b, 0x5c, 0x10, 0x11, 0x12, (int)key.Key }.Any(vk => GetAsyncKeyState(vk) < 0)) return false;
        var keys = key.InputKeys();
        var input = keys.Select(k => Keyboard(k, false)).Concat(keys.Reverse().Select(k => Keyboard(k, true))).ToArray();
        var size = Marshal.SizeOf<Input>();
        var sent = SendInput((uint)input.Length, input, size);
        if (sent == input.Length) return true;
        if (sent != 0)
        {
            var release = keys.Take((int)Math.Min(sent, (uint)keys.Length)).Reverse().Select(k => Keyboard(k, true)).ToArray();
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

    [DllImport("user32.dll")] private static extern bool LockWorkStation();
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern nint GetMessageExtraInfo();
    [DllImport("user32.dll")] private static extern nint GetShellWindow();
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint window);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint process);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int virtualKey);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern uint MapVirtualKeyW(uint code, uint mode);
    [DllImport("user32.dll")] private static extern uint SendInput(uint count, Input[] inputs, int size);
}
