using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace ProPig.Habits;

internal enum SkydiveState { Unknown, Closed, Open, Task, Listening }

internal readonly record struct SkydiveWindow(SkydiveState State, nint Handle = 0, uint ProcessId = 0, nint Taskbar = 0,
    nint Bar = 0, bool TaskDuringCapture = false)
{
    internal bool Working => State is SkydiveState.Task or SkydiveState.Listening;
    // Overlay identity is used for the stop guard and the voice bridge protocol.
    // The deck renders State directly so active capture is never hidden.
    internal SkydiveState DisplayState => TaskDuringCapture && State == SkydiveState.Listening
        ? SkydiveState.Task : State;

    // Capture may start or pause while the user is already pressing Stop.
    // Tolerate only that signal changing on the exact same verified task.
    internal bool SameStopTarget(SkydiveWindow other) => this == other ||
        DisplayState == SkydiveState.Task && other.DisplayState == SkydiveState.Task &&
        ProcessId != 0 && ProcessId == other.ProcessId && Handle != 0 && Handle == other.Handle &&
        Taskbar != 0 && Taskbar == other.Taskbar && Bar == other.Bar;

    // A single Skydive session can put an overlay on each monitor. Their
    // z-order changes with focus. Never use an overlay as an action target.
    internal SkydiveWindow WithTaskOverlay(nint overlay, uint owner) =>
        owner == 0 || ProcessId != 0 && ProcessId != owner ? default :
        this with { State = SkydiveState.Task, ProcessId = owner,
            Handle = Handle == 0 || (nuint)overlay < (nuint)Handle ? overlay : Handle };

    internal SkydiveWindow WithCapture(bool? active) => active switch
    {
        true when ProcessId != 0 => this with { State = SkydiveState.Listening,
            TaskDuringCapture = State == SkydiveState.Task || TaskDuringCapture },
        false when TaskDuringCapture => this with { State = SkydiveState.Task, TaskDuringCapture = false },
        false => this,
        _ => default
    };
}

// The local key is a single hotkey with the official app shortcut on long press.
// Do not reinterpret unrelated Ctrl+Shift+Space keys, sequences or other apps.
internal sealed class GeuttunDeckSkydive(Func<SkydiveWindow> read, Func<SkydiveWindow, bool> activate,
    Func<bool>? deckEscape = null, Func<SkydiveWindow, bool>? closeInput = null)
{
    internal const string Target = "skydive";
    internal const string BusyTask = "! Skydive에서 이미 작업을 진행 중이에요.";
    internal const string AlreadyListening = "✓ 이미 듣고 있어요.";
    private const string AppId = "OpenAI.Codex_2p2nqsd0c76g0!Skydive";
    internal const string CheckStop = "! 종료를 확인하지 못했어요. Skydive 상단의 ■ 정지를 확인해 주세요.";
    internal const string CheckStart = "! 음성 작업 시작을 확인하지 못했어요. Skydive의 마이크를 확인해 주세요.";
    private const string KeyChanged = "! 키가 바뀌어 확인을 중단했어요.";
    internal const string StartTimeout = "! 시작 확인 시간이 지났어요. Skydive에서 상태를 확인해 주세요.";
    internal const string Busy = "! Skydive 상태를 확인하고 있어요.";
    internal const string Changed = "! Skydive 상태가 바뀌었어요. 버튼 표시를 확인한 뒤 다시 눌러 주세요.";
    internal const string Unavailable = "! Skydive 상태를 확인할 수 없어 실행하지 않았어요.";
    private int pending;
    private long nextPress;
    internal Func<long> Now { get; init; } = () => Environment.TickCount64;

    // Only for a direct press on the visible, verified key. Freeze the intent
    // from the face the user actually pressed. A late press must never invert it.
    internal async Task<string> Press(SkydiveWindow displayed, Func<bool> current, Func<string> open,
        Func<SkydiveWindow, Func<bool>, bool> microphone, Action<SkydiveWindow> confirmed,
        int attempts = 170)
    {
        if (displayed.State == SkydiveState.Unknown) return Unavailable;
        long now = Now();
        long next = Interlocked.Read(ref nextPress);
        if (now < next || Interlocked.CompareExchange(ref nextPress, long.MaxValue, next) != next) return Busy;
        long deadline = now + 14400;
        int expired = 0;
        bool Fresh() => Volatile.Read(ref expired) == 0 && Now() <= deadline && current() &&
            Now() <= deadline && Volatile.Read(ref expired) == 0;
        try
        {
            var result = await Toggle(Fresh, open, displayed.Working ? Math.Min(attempts, 40) : attempts,
                requested: !displayed.Working, startVoice: displayed.Working ? null : w => microphone(w, Fresh),
                expected: displayed, confirmed: confirmed);
            if (result == KeyChanged && Now() > deadline) return displayed.Working ? CheckStop : StartTimeout;
            return result;
        }
        finally
        {
            Volatile.Write(ref expired, 1);
            // Also cover the second release of a double click after a fast result.
            Interlocked.Exchange(ref nextPress, Now() + 500);
        }
    }

    internal static string Feedback(string response, int stage) => response != CheckStart ? response : stage switch
    {
        19 => Changed,
        20 => "! 마우스를 사용 중이거나 위치를 확인할 수 없어 클릭하지 않았어요.",
        21 => "! Windows가 클릭을 전달하지 못했어요. 공식 앱의 마이크를 확인해 주세요.",
        22 => "! 클릭 완료를 확인할 수 없어요. Skydive의 상태를 확인해 주세요.",
        _ => response
    };

    internal static bool Supports(GeuttunDeckKey? key) =>
        key is { Action: "hotkey", Target: "Ctrl+Shift+Space", Hold: { Action: "app" } app } &&
        string.Equals(Path.GetFileName(app.Target), "Skydive.lnk", StringComparison.OrdinalIgnoreCase);

    internal static bool Official(GeuttunDeckKey key) => Supports(key) &&
        WindowsLaunchTarget.ResolveDeckPath(key.Hold!.Target) is { Packaged:true, AppId: AppId };

    // The deck key toggles. A spoken request always names its desired state.
    internal async Task<string> Toggle(Func<bool> current, Func<string> coldStart, int attempts = 40,
        bool? requested = null, Func<SkydiveWindow, bool>? startVoice = null,
        SkydiveWindow? expected = null, Action<SkydiveWindow>? confirmed = null)
    {
        if (Interlocked.Exchange(ref pending, 1) != 0) return Busy;
        try
        {
            // Count host verification against the quiet period. TapMic separately
            // checks real Windows input age immediately before the single gesture.
            long quietUntil = Environment.TickCount64 + 310;
            bool deckStop = requested == false && expected is { Working: true };
            bool Matches(SkydiveWindow a, SkydiveWindow b) => deckStop ? a.SameStopTarget(b) : a == b;
            var initial = await Observe();
            var before = await Observe();
            if (!Matches(initial, before) || !current()) return "! 상태가 바뀌어 실행을 취소했어요.";
            if (before.State == SkydiveState.Unknown) return Unavailable;
            if (expected is { } displayed && !Matches(displayed, before)) return Changed;
            if (requested == true && before.State == SkydiveState.Task) return BusyTask;
            if (requested == false && before.State == SkydiveState.Open && closeInput != null)
                return await CloseInput(before);
            bool direct = requested == true && startVoice != null;
            if (direct && before.State == SkydiveState.Listening) return AlreadyListening;
            if (requested == before.Working)
                return before.Working ? "✓ Skydive가 이미 실행 중이에요." : "✓ 이미 음성 작업이 중지됐어요.";
            bool stopping = before.Working;
            // The global shortcut opens a closed bar but switches focus to the
            // text field if it is already open. Never send a second toggle.
            // With a resident Windows host the AppsFolder launcher may simply
            // hand off and exit. Use the verified taskbar control once instead.
            bool resident = requested == true && before.Taskbar != 0 && before.ProcessId != 0;
            if (before.State == SkydiveState.Closed && !resident)
            {
                var result = coldStart();
                if (!result.StartsWith('✓')) return result;
            }
            else if (!direct || before.State != SkydiveState.Open)
            {
                long expires = Environment.TickCount64 + 500;
                bool delivered = before.Taskbar != 0 && await Task.Run(() =>
                    Environment.TickCount64 <= expires && activate(before)).WaitAsync(TimeSpan.FromSeconds(1));
                if (!delivered && (!stopping || deckEscape == null))
                    return stopping ? CheckStop : CheckStart;
            }

            // Never report a text-only bar as a started voice task, or a transient
            // disappearance of the task host as a stop.
            // Take two matching samples during the input settle interval instead of
            // sleeping first and only then starting to check the official input bar.
            bool deckStart = direct && expected != null;
            var previous = direct && !deckStart && before.State == SkydiveState.Open ? before : default;
            bool canPress = direct;
            long voiceSent = 0;
            uint owner = before.ProcessId;
            nint bar = before.Bar;
            for (int i = 0; i < attempts; i++)
            {
                int interval = deckStart && !canPress && i < 10 ? 80 : 125;
                if (deckStart && i < 2)
                {
                    // Start sampling at ~185ms, keep at least 125ms between the
                    // first observations, and never invoke before the 310ms guard.
                    long sampleAt = quietUntil - (i == 0 ? 125 : 0);
                    interval = (int)Math.Max(i == 0 ? 1 : 125, sampleAt - Environment.TickCount64);
                }
                await Task.Delay(interval);
                var now = await Observe();
                if (!current()) return KeyChanged;
                if (stopping && (now.State == SkydiveState.Unknown ||
                    now.ProcessId != 0 && now.ProcessId != before.ProcessId)) return CheckStop;
                // If the taskbar command left the very same session running,
                // use the documented stop-only gesture outside the input bar.
                // Never issue a second activation; it could reopen a closed mic.
                if (i == 5 && stopping && Matches(now, before) && Matches(previous, now) && deckEscape?.Invoke() == true)
                {
                    long first = Environment.TickCount64;
                    await Task.Delay(160);
                    var same = await Observe();
                    if (Matches(same, before) && current() && Environment.TickCount64 - first < 900) deckEscape();
                    previous = default;
                    continue;
                }
                if (direct)
                {
                    if (voiceSent != 0 && Environment.TickCount64 - voiceSent > 6200) return CheckStart;
                    if (now.State == SkydiveState.Unknown ||
                        (owner != 0 && owner != now.ProcessId)) return CheckStart;
                    if (owner == 0) owner = now.ProcessId;
                    // Any hint of a live task, even for one reading, permanently
                    // consumes this gesture. A closed or replaced bar cancels it.
                    if (now.Working) canPress = false;
                    if (canPress && bar != 0 && (now.Bar != bar || now.State != SkydiveState.Open))
                        return CheckStart;
                    if (bar == 0 && now.State == SkydiveState.Open) bar = now.Bar;
                    if (canPress && now == previous && now.State == SkydiveState.Open &&
                        (!deckStart || Environment.TickCount64 >= quietUntil))
                    {
                        canPress = false;
                        if (bar == 0 || bar != now.Handle || owner == 0) return CheckStart;
                        long expires = Environment.TickCount64 + 1450;
                        if (!await Task.Run(() => current() && Environment.TickCount64 < expires && startVoice!(now))
                            .WaitAsync(TimeSpan.FromMilliseconds(1450))) return CheckStart;
                        voiceSent = Environment.TickCount64;
                    }
                }
                if (now != previous) { previous = now; continue; }
                if (stopping && now.State is SkydiveState.Open or SkydiveState.Closed)
                {
                    if (requested == false && now.State == SkydiveState.Open && closeInput != null)
                        return now.ProcessId == before.ProcessId ? await CloseInput(now) : CheckStop;
                    confirmed?.Invoke(now);
                    return now.State == SkydiveState.Open ? "✓ 작업을 종료했어요. Skydive는 입력 대기 중이에요." : "✓ Skydive 작업을 종료했어요.";
                }
                // The official task overlay can remain active without a microphone.
                // Two identical verified observations complete a deck tap and free
                // the key for stop. A voice request still requires real capture.
                if (direct && expected != null && now.State == SkydiveState.Task &&
                    now.ProcessId != 0 && now.ProcessId == owner && now.Handle != 0)
                {
                    confirmed?.Invoke(now);
                    return "✓ Skydive 작업 중이에요. 다시 누르면 중지해요.";
                }
                if (!stopping && now.State == SkydiveState.Listening &&
                    (before.ProcessId == 0 || before.ProcessId == now.ProcessId))
                {
                    confirmed?.Invoke(now);
                    return "✓ Skydive가 듣고 있어요. 다시 누르면 중지해요.";
                }
            }
            return stopping ? CheckStop : CheckStart;
        }
        catch (TimeoutException) { return "! 음성 상태 확인이 늦어지고 있어요. Skydive 상단을 확인해 주세요."; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or COMException or
            System.ComponentModel.Win32Exception or InvalidOperationException or OperationCanceledException)
        { return "! Skydive 연결을 확인할 수 없어요. 공식 앱 상태를 확인해 주세요."; }
        finally { Volatile.Write(ref pending, 0); }

        // A spoken stop should also dismiss an idle text bar. Never send a
        // restore to an idle host, nor close a different or newly active session.
        async Task<string> CloseInput(SkydiveWindow bar)
        {
            if (closeInput == null || bar != await Observe() || !current()) return CheckStop;
            // A timed-out WM_CLOSE can still take effect. Observe without repeating it.
            await Task.Run(() => closeInput(bar)).WaitAsync(TimeSpan.FromSeconds(1));
            bool hidden = false;
            for (int i = 0; i < 20; i++)
            {
                await Task.Delay(100);
                var reading = await Observe();
                if (!current() || reading.Working || reading.State == SkydiveState.Unknown ||
                    reading.ProcessId != 0 && reading.ProcessId != bar.ProcessId) return CheckStop;
                if (reading.State == SkydiveState.Closed && hidden) return "✓ Skydive 입력창까지 닫았어요.";
                hidden = reading.State == SkydiveState.Closed;
            }
            return CheckStop;
        }

        Task<SkydiveWindow> Observe() => Task.Run(read).WaitAsync(TimeSpan.FromMilliseconds(900));
    }
}

internal partial class WindowsLaunchMonitor
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint FindWindowEx(nint parent, nint after, string? windowClass, string title);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetPackageFamilyName(nint process, ref uint size, StringBuilder family);

    // A browser tab can also be called Skydive. Require both the package and the
    // dedicated executable. Never target the ChatGPT or Codex host.
    private static bool? SkydiveOwner(uint pid)
    {
        var process = OpenProcess(0x1000, false, pid); // PROCESS_QUERY_LIMITED_INFORMATION
        if (process == 0) return null;
        try
        {
            var value = new StringBuilder(512);
            uint size = (uint)value.Capacity;
            int result = GetPackageFamilyName(process, ref size, value);
            if (result == 15700) return false; // APPMODEL_ERROR_NO_PACKAGE
            if (result != 0) return null;
            if (value.ToString() != "OpenAI.Codex_2p2nqsd0c76g0") return false;
            size = (uint)value.Capacity;
            if (!QueryFullProcessImageName(process, 0, value, ref size)) return null;
            return value.ToString().EndsWith(@"\app\resources\skydive\Skydive.exe", StringComparison.OrdinalIgnoreCase);
        }
        finally { CloseHandle(process); }
    }

    internal static SkydiveWindow ReadSkydive()
    {
        var host = SkydiveHost();
        return host.ProcessId == 0 ? host : host.WithCapture(GeuttunDeckAudio.Capturing(host.ProcessId));
    }

    [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW")]
    private static extern nint SkydiveSystemCommand(nint window, uint message, nuint command, nint data,
        uint flags, uint milliseconds, out nuint result);

    internal static bool CloseSkydiveInput(SkydiveWindow expected)
    {
        if (expected is not { State: SkydiveState.Open, Bar: not 0, ProcessId: not 0 } ||
            expected.Bar != expected.Handle || expected.Bar == expected.Taskbar || expected != ReadSkydive())
            return false;
        GetWindowThreadProcessId(expected.Bar, out uint owner);
        if (owner != expected.ProcessId || SkydiveOwner(owner) != true || !IsWindowVisible(expected.Bar) ||
            IsIconic(expected.Bar)) return false;
        // Ordinary window close. No key simulation, process termination or consent handling.
        const uint wmClose = 0x0010, abortIfHung = 2;
        return SkydiveSystemCommand(expected.Bar, wmClose, 0, 0, abortIfHung, 350, out _) != 0;
    }

    [DllImport("user32.dll", EntryPoint = "PostMessageW")]
    private static extern bool PostSkyOpen(nint window, uint message, nuint command, nint data);

    internal static bool ActivateSkydive(SkydiveWindow expected) => ActivateSkydive(expected, false);

    internal static bool ActivateSkydive(SkydiveWindow expected, bool direct)
    {
        if (expected is not { Taskbar: not 0, ProcessId: not 0 } || !IsIconic(expected.Taskbar)) return false;
        if (expected.Bar == 0 && expected.State != SkydiveState.Closed) return false;
        // Invoke the system menu's Restore command once. Do not set foreground
        // on the minimized host or launch a second process.
        var host = ReadSkydive();
        if (direct ? host != expected : !expected.SameStopTarget(host)) return false;
        if ((host.Bar != 0 && !IsWindowVisible(host.Bar)) || !IsIconic(host.Taskbar)) return false;
        GetWindowThreadProcessId(host.Taskbar, out var current);
        if (current != expected.ProcessId) return false;
        const uint wmSysCommand = 0x0112, scRestore = 0xf120, abortIfHung = 2;
        // Opening the resident app can occupy its UI thread for seconds. Queue
        // only the open request and let the caller verify the resulting window.
        // Never queue a toggle on an active task, or issue a second request.
        if (direct) return host.State == SkydiveState.Closed && SingleOverlay(host, out var extra) &&
            extra.IsEmpty && PostSkyOpen(host.Taskbar, wmSysCommand, scRestore, 0);
        return SkydiveSystemCommand(host.Taskbar, wmSysCommand, scRestore, 0, abortIfHung, 350, out _) != 0;
    }

    private static SkydiveWindow SkydiveHost()
    {
        var found = new SkydiveWindow(SkydiveState.Closed);
        nint bar = 0;
        foreach (var title in new[] { "Skydive task", "Skydive" })
        {
            nint window = 0;
            for (int i = 0; i < 32; i++)
            {
                window = FindWindowEx(0, window, null, title);
                if (window == 0) break;
                if (i == 31) return default;
                // The task host keeps a hidden window even while the bar is idle.
                if (!IsWindowVisible(window)) continue;
                GetWindowThreadProcessId(window, out var pid);
                switch (SkydiveOwner(pid))
                {
                    case false: continue;
                    case null: return default;
                }
                if (found.ProcessId != 0 && found.ProcessId != pid) return default;
                found = found with { ProcessId = pid };
                if (title == "Skydive task")
                {
                    found = found.WithTaskOverlay(window, pid);
                }
                else if (IsIconic(window))
                {
                    // The persistent, minimized taskbar entry is a control, not a running voice task.
                    if (found.Taskbar != 0) return default;
                    found = found with { Taskbar = window };
                }
                else
                {
                    if (bar != 0) return default;
                    bar = window;
                }
            }
        }
        return found.State == SkydiveState.Task || bar == 0 ? found with { Bar = bar } :
            found with { State = SkydiveState.Open, Handle = bar, Bar = bar };
    }

}
