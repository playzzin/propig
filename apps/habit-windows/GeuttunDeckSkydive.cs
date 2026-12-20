using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace ProPig.Habits;

internal enum SkydiveState { Unknown, Closed, Open, Task }

internal readonly record struct SkydiveWindow(SkydiveState State, nint Handle = 0, uint ProcessId = 0);

// The local key is a single hotkey with the official app shortcut on long press.
// Do not reinterpret unrelated Ctrl+Shift+Space keys, sequences or other apps.
internal sealed class GeuttunDeckSkydive(Func<SkydiveWindow> read, Func<SkydiveWindow, bool> stop)
{
    internal const string Target = "skydive";
    private const string AppId = "OpenAI.Codex_2p2nqsd0c76g0!Skydive";
    private const string CheckStop = "! 종료를 확인하지 못했어요. Skydive 상단의 ■ 정지를 확인해 주세요.";
    private const string CheckBar = "! 입력 창이 그대로예요. Skydive 상단의 ×로 접을 수 있어요.";
    private int pending;

    internal static bool Supports(GeuttunDeckKey? key) =>
        key is { Action: "hotkey", Target: "Ctrl+Shift+Space", Hold: { Action: "app" } app } &&
        string.Equals(Path.GetFileName(app.Target), "Skydive.lnk", StringComparison.OrdinalIgnoreCase);

    internal static bool Official(GeuttunDeckKey key) => Supports(key) &&
        WindowsLaunchTarget.ResolveDeckPath(key.Hold!.Target) is { Packaged:true, AppId: AppId };

    internal async Task<string> Toggle(Func<bool> current, Func<string> open, int attempts = 12)
    {
        if (Interlocked.Exchange(ref pending, 1) != 0) return "! Skydive 상태를 확인하고 있어요.";
        try
        {
            var before = await Task.Run(read);
            if (!current() || read() != before) return "! 상태가 바뀌어 실행을 취소했어요.";
            if (before.State == SkydiveState.Unknown) return "! Skydive 창을 확인할 수 없어요.";
            // The task host and the idle typing bar are separate. Never send
            // the open shortcut to an active task. Esc is for stopping work.
            if (before.State != SkydiveState.Task)
            {
                var result = open();
                if (!result.StartsWith('✓')) return result;
            }
            else if (!stop(before)) return CheckStop;

            // A keystroke is not confirmation. Wait for two consistent readings.
            SkydiveWindow previous = default;
            for (int i = 0; i < attempts; i++)
            {
                await Task.Delay(125);
                if (!current()) return "! 키가 바뀌어 확인을 중단했어요.";
                var now = await Task.Run(read);
                if (now != previous) { previous = now; continue; }
                if (now.State == SkydiveState.Unknown || now.State == before.State) continue;
                if (before.State == SkydiveState.Task)
                    return now.State == SkydiveState.Open ? "✓ 작업을 종료했어요. Skydive는 입력 대기 중이에요." : "✓ Skydive 작업을 종료했어요.";
                if (now.State == SkydiveState.Closed) return "✓ Skydive 입력 창을 접었어요.";
                return now.State == SkydiveState.Task ? "✓ Skydive 작업이 시작됐어요." : "✓ Skydive를 열었어요.";
            }
            return before.State switch
            {
                SkydiveState.Open => CheckBar, SkydiveState.Task => CheckStop,
                _ => "! 열림을 확인하지 못했어요. 길게 눌러 공식 앱을 열어 보세요."
            };
        }
        finally { Volatile.Write(ref pending, 0); }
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
        var found = new SkydiveWindow(SkydiveState.Closed);
        foreach (var title in new[] { "Skydive task", "Skydive" })
        {
            nint window = 0;
            for (int i = 0; i < 32; i++)
            {
                window = FindWindowEx(0, window, null, title);
                if (window == 0) break;
                if (i == 31) return default;
                // The task host keeps a hidden window even while the bar is idle.
                if (!IsWindowVisible(window) || title == "Skydive" && IsIconic(window)) continue;
                GetWindowThreadProcessId(window, out var pid);
                switch (SkydiveOwner(pid))
                {
                    case false: continue;
                    case null: return default;
                }
                if (found.Handle != 0) return default;
                found = new(title == "Skydive task" ? SkydiveState.Task : SkydiveState.Open, window, pid);
            }
            // A running task takes priority over the separate input bar.
            if (found.Handle != 0) return found;
        }
        return found;
    }

}
