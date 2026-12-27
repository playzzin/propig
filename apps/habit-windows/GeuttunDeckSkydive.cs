using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace ProPig.Habits;

internal enum SkydiveState { Unknown, Closed, Open, Task, Listening }

// MicLeft: its microphone has been on for seconds although no session needs it.
internal readonly record struct SkydiveWindow(SkydiveState State, nint Handle = 0, uint ProcessId = 0, nint Taskbar = 0,
    nint Bar = 0, bool TaskDuringCapture = false, bool MicLeft = false)
{
    internal bool Working => State is SkydiveState.Task or SkydiveState.Listening;
    // Its bar or the window of a task is on the screen. Without them, all that is left of a session is its microphone.
    internal bool Visible => Bar != 0 || State == SkydiveState.Task || TaskDuringCapture;
    // Overlay identity is used for the stop guard and the voice bridge protocol.
    // The deck renders State directly, so a session that listens never looks like mere work. SkydiveRest has left out
    // a microphone that is on without a session.
    internal SkydiveState DisplayState => TaskDuringCapture && State == SkydiveState.Listening
        ? SkydiveState.Task : State;

    // The official host runs one session at a time. Its overlays come and go on each monitor, and
    // the bar or the capture can change while the user is already pressing Stop. The process and its
    // persistent taskbar control stay the same.
    internal bool SameStopTarget(SkydiveWindow other) => this == other ||
        Working && other.Working && ProcessId != 0 && ProcessId == other.ProcessId &&
        Taskbar != 0 && Taskbar == other.Taskbar;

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
// This part opens the app for the paired phone and the command line. The key itself, which a call from the voice
// companion presses as well, is in GeuttunDeckSkydive.Press.cs.
// activate: true was delivered, false was refused with nothing sent, null may still take effect.
internal sealed partial class GeuttunDeckSkydive(Func<SkydiveWindow> read, Func<SkydiveWindow, bool?> activate,
    Func<bool>? deckEscape = null)
{
    internal const string Target = "skydive";
    internal const string BusyTask = "! Skydive에서 이미 작업을 진행 중이에요.";
    internal const string AlreadyListening = "✓ 이미 듣고 있어요.";
    private const string AppId = "OpenAI.Codex_2p2nqsd0c76g0!Skydive";
    internal const string CheckStop = "! 종료를 확인하지 못했어요. Skydive 상단의 ■ 정지를 확인해 주세요.";
    internal const string CheckStart = "! 음성 작업 시작을 확인하지 못했어요. Skydive의 마이크를 확인해 주세요.";
    internal const string KeyChanged = "! 키가 바뀌어 확인을 중단했어요.";
    internal const string StartTimeout = "! 시작 확인 시간이 지났어요. Skydive에서 상태를 확인해 주세요.";
    internal const string Busy = "! Skydive 상태를 확인하고 있어요.";
    internal const string Changed = "! Skydive 상태가 바뀌었어요. 버튼 표시를 확인한 뒤 다시 눌러 주세요.";
    internal const string Unavailable = "! Skydive 상태를 확인할 수 없어 실행하지 않았어요.";
    private int pending;

    internal static bool Supports(GeuttunDeckKey? key) =>
        key is { Action: "hotkey", Target: "Ctrl+Shift+Space", Hold: { Action: "app" } app } &&
        string.Equals(Path.GetFileName(app.Target), "Skydive.lnk", StringComparison.OrdinalIgnoreCase);

    private static (string Path, DateTime Written)? verified;

    internal static bool Official(GeuttunDeckKey key)
    {
        if (!Supports(key)) return false;
        var path = key.Hold!.Target;
        // Windows forgets the app for a moment while it installs an update. Keep what was already verified
        // for the same unchanged shortcut. Every action still checks the identity of the running process.
        if (verified is { } known && known.Path == path && Written(path) == known.Written) return true;
        if (WindowsLaunchTarget.ResolveDeckPath(path) is not { Packaged: true, AppId: AppId }) return false;
        verified = Written(path) is { } written ? (path, written) : null;
        return true;

        static DateTime? Written(string file)
        {
            try { return File.GetLastWriteTimeUtc(file); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
        }
    }

    // The request comes from another place, and nobody watches a face here. So it sends a single command, and any
    // surprise ends it. An input bar that is already open goes away with that command. Only the next request opens the app.
    internal async Task<string> Open(Func<bool> current, Func<string> coldStart, int attempts = 40)
    {
        if (Interlocked.Exchange(ref pending, 1) != 0) return Busy;
        try
        {
            var initial = await Observe();
            var before = await Observe();
            if (initial != before || !current()) return "! 상태가 바뀌어 실행을 취소했어요.";
            if (before.State == SkydiveState.Unknown) return Unavailable;
            if (before.State == SkydiveState.Task) return BusyTask;
            if (before.Working) return "✓ Skydive가 이미 실행 중이에요.";
            // The global shortcut opens a closed bar but switches focus to the
            // text field if it is already open. Never send a second toggle.
            // With a resident Windows host the AppsFolder launcher may simply
            // hand off and exit. Use the verified taskbar control once instead.
            bool resident = before is { Taskbar: not 0, ProcessId: not 0 };
            if (before.State == SkydiveState.Closed && !resident)
            {
                var result = coldStart();
                if (!result.StartsWith('✓')) return result;
            }
            else
            {
                long expires = Environment.TickCount64 + 500;
                bool delivered = before.Taskbar != 0 && await Task.Run(() =>
                    Environment.TickCount64 <= expires && activate(before) == true).WaitAsync(TimeSpan.FromSeconds(1));
                if (!delivered) return CheckStart;
            }

            // Never report a text-only bar as a started voice task.
            SkydiveWindow previous = default;
            for (int i = 0; i < attempts; i++)
            {
                await Task.Delay(125);
                var now = await Observe();
                if (!current()) return KeyChanged;
                if (now != previous) { previous = now; continue; }
                if (now.State == SkydiveState.Listening && (before.ProcessId == 0 || before.ProcessId == now.ProcessId))
                    return "✓ Skydive가 듣고 있어요. 다시 누르면 중지해요.";
            }
            return CheckStart;
        }
        catch (TimeoutException) { return "! 음성 상태 확인이 늦어지고 있어요. Skydive 상단을 확인해 주세요."; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or COMException or
            System.ComponentModel.Win32Exception or InvalidOperationException or OperationCanceledException)
        { return "! Skydive 연결을 확인할 수 없어요. 공식 앱 상태를 확인해 주세요."; }
        finally { Volatile.Write(ref pending, 0); }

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
        return Rest.Read(host, host.ProcessId == 0 ? null : GeuttunDeckAudio.Capturing(host.ProcessId));
    }

    [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW")]
    private static extern nint SkydiveSystemCommand(nint window, uint message, nuint command, nint data,
        uint flags, uint milliseconds, out nuint result);

    [DllImport("user32.dll", EntryPoint = "PostMessageW")]
    private static extern bool PostSkyOpen(nint window, uint message, nuint command, nint data);

    internal static bool? ActivateSkydive(SkydiveWindow expected) => ActivateSkydive(expected, false);

    // false: refused, nothing was sent. null: sent, but the app has not answered in time.
    // ended: the caller saw the app closed long enough to know that no session hides behind the windows left over.
    // stands: asked last, because the reading before it can take a while on a busy PC.
    internal static bool? ActivateSkydive(SkydiveWindow expected, bool direct, bool ended = false, Func<bool>? stands = null)
    {
        if (expected is not { Taskbar: not 0, ProcessId: not 0 } || !IsIconic(expected.Taskbar)) return false;
        if (expected.Bar == 0 && expected.State != SkydiveState.Closed) return false;
        // Invoke the system menu's Restore command once. Do not set foreground
        // on the minimized host or launch a second process.
        var host = ReadSkydive();
        if (direct ? host != expected : !expected.SameStopTarget(host)) return false;
        // An idle bar has its input panel at this very moment. Without it the app may just have begun to listen.
        if (host.State == SkydiveState.Open && SkydiveLook(host) == SkydiveView.None) return false;
        if (host.Bar == 0 && host.State != SkydiveState.Closed) return false;
        if ((host.Bar != 0 && !IsWindowVisible(host.Bar)) || !IsIconic(host.Taskbar)) return false;
        GetWindowThreadProcessId(host.Taskbar, out var current);
        if (current != expected.ProcessId || stands?.Invoke() == false) return false;
        const uint wmSysCommand = 0x0112, scRestore = 0xf120, abortIfHung = 2;
        // Opening the resident app can occupy its UI thread for seconds. Queue
        // only the open request and let the caller verify the resulting window.
        // Never queue a toggle on an active task, or issue a second request.
        if (direct) return host.State == SkydiveState.Closed && (ended || !SessionWindows(host)) &&
            PostSkyOpen(host.Taskbar, wmSysCommand, scRestore, 0);
        return SkydiveSystemCommand(host.Taskbar, wmSysCommand, scRestore, 0, abortIfHung, 350, out _) != 0 ? true : null;
    }

    // Visible windows of the official app other than its bar and its taskbar entry. A session has several of
    // them, and a frame around the screen and a small window stay for almost 20 seconds after it has ended.
    internal static bool SessionWindows(SkydiveWindow w) => w.ProcessId != 0 && !EnumWindows((h, _) =>
    {
        if (h == w.Taskbar || h == w.Bar || !IsWindowVisible(h)) return true;
        GetWindowThreadProcessId(h, out var owner);
        return owner != w.ProcessId;
    }, 0);

    // An empty message to the taskbar entry. It asks for nothing, and Windows lets it through to an app with UI access.
    internal static bool SkydiveAnswers(SkydiveWindow w)
    {
        const uint wmNull = 0, abortIfHung = 2;
        return w.ProcessId != 0 && GetWindowThreadProcessId(w.Taskbar, out var owner) != 0 && owner == w.ProcessId &&
            SkydiveSystemCommand(w.Taskbar, wmNull, 0, 0, abortIfHung, 250, out _) != 0;
    }

    internal static bool SkydiveMicLeft(SkydiveWindow w) => GeuttunDeckAudio.Capturing(w.ProcessId) == true;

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
