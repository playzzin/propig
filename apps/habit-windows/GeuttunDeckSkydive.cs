using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace ProPig.Habits;

internal enum SkydiveState { Unknown, Closed, Open, Task }

internal readonly record struct SkydiveWindow(SkydiveState State, nint Handle = 0, uint ProcessId = 0, nint Taskbar = 0);

// The local key is a single hotkey with the official app shortcut on long press.
// Do not reinterpret unrelated Ctrl+Shift+Space keys, sequences or other apps.
internal sealed class GeuttunDeckSkydive(Func<SkydiveWindow> read, Func<SkydiveWindow, bool> activate)
{
    internal const string Target = "skydive";
    private const string AppId = "OpenAI.Codex_2p2nqsd0c76g0!Skydive";
    internal const string CheckStop = "! 종료를 확인하지 못했어요. Skydive 상단의 ■ 정지를 확인해 주세요.";
    internal const string CheckStart = "! 음성 작업 시작을 확인하지 못했어요. Skydive의 마이크를 확인해 주세요.";
    private int pending;

    internal static bool Supports(GeuttunDeckKey? key) =>
        key is { Action: "hotkey", Target: "Ctrl+Shift+Space", Hold: { Action: "app" } app } &&
        string.Equals(Path.GetFileName(app.Target), "Skydive.lnk", StringComparison.OrdinalIgnoreCase);

    internal static bool Official(GeuttunDeckKey key) => Supports(key) &&
        WindowsLaunchTarget.ResolveDeckPath(key.Hold!.Target) is { Packaged:true, AppId: AppId };

    // Only Windows' registered app execution alias invokes the taskbar entry
    // directly. The Start menu application ID opens the typing window instead.
    internal static string? TaskbarAlias()
    {
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Microsoft", "WindowsApps", "openai-skydive-taskbar.exe");
        return WindowsLaunchTarget.ResolveDeckPath(path) is { Packaged: true, AppId: AppId, Alias: { } alias } &&
            string.Equals(alias, path, StringComparison.OrdinalIgnoreCase) ? path : null;
    }

    internal static bool Activate(SkydiveWindow expected)
    {
        if (expected is not { Taskbar: not 0, ProcessId: not 0, State: not SkydiveState.Unknown } ||
            TaskbarAlias() is not { } path || WindowsLaunchMonitor.ReadSkydive() != expected) return false;
        try
        {
            using var launched = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            return true;
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }

    internal async Task<string> Toggle(Func<bool> current, Func<string> coldStart, int attempts = 28)
    {
        if (Interlocked.Exchange(ref pending, 1) != 0) return "! Skydive 상태를 확인하고 있어요.";
        try
        {
            var before = await Task.Run(read);
            if (!current() || read() != before) return "! 상태가 바뀌어 실행을 취소했어요.";
            if (before.State == SkydiveState.Unknown) return "! Skydive 창을 확인할 수 없어요.";
            bool stopping = before.State == SkydiveState.Task;
            // Only the taskbar control works from both the typing bar and a running
            // voice task. Never send a second toggle if delivery is uncertain.
            if (before.Taskbar != 0)
            {
                if (!activate(before)) return stopping ? CheckStop : CheckStart;
            }
            else if (before.State == SkydiveState.Closed)
            {
                var result = coldStart();
                if (!result.StartsWith('✓')) return result;
            }
            else return stopping ? CheckStop : CheckStart;

            // Never report a text-only bar as a started voice task, or a transient
            // disappearance of the task host as a stop.
            SkydiveWindow previous = default;
            for (int i = 0; i < attempts; i++)
            {
                await Task.Delay(125);
                var now = await Task.Run(read);
                if (!current()) return "! 키가 바뀌어 확인을 중단했어요.";
                if (now != previous) { previous = now; continue; }
                if (stopping && now.State is SkydiveState.Open or SkydiveState.Closed)
                    return now.State == SkydiveState.Open ? "✓ 작업을 종료했어요. Skydive는 입력 대기 중이에요." : "✓ Skydive 작업을 종료했어요.";
                if (!stopping && now.State == SkydiveState.Task &&
                    (before.ProcessId == 0 || before.ProcessId == now.ProcessId))
                    return "✓ Skydive 작업이 시작됐어요. 다시 누르면 중지해요.";
            }
            return stopping ? CheckStop : CheckStart;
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
                    if (found.Handle != 0) return default;
                    found = found with { State = SkydiveState.Task, Handle = window };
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
        return found.State == SkydiveState.Task || bar == 0 ? found :
            found with { State = SkydiveState.Open, Handle = bar };
    }

}
