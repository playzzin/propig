using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace ProPig.Habits;

// Local, interactive, one-shot entry point. Never forward arbitrary speech,
// accept a URL, dismiss a consent prompt or stop the Codex host.
internal static class GeuttunSkydiveCommand
{
    [DllImport("user32.dll")]
    private static extern nint OpenInputDesktop(uint flags, bool inherit, uint access);
    [DllImport("user32.dll")]
    private static extern bool CloseDesktop(nint desktop);

    private static bool Interactive()
    {
        if (!Environment.UserInteractive) return false;
        var desktop = OpenInputDesktop(0, false, 0x0100);
        return desktop != 0 && CloseDesktop(desktop);
    }

    // The optional voice panel owns a pair of private standard streams. It
    // can request a reading, never an action. EOF ends this one helper.
    internal static int Reading(SkydiveWindow current) => current.DisplayState switch
    {
        SkydiveState.Closed => 10,
        SkydiveState.Open => 13,
        SkydiveState.Listening => 11,
        SkydiveState.Task when current.TaskDuringCapture => 14,
        SkydiveState.Task => 12,
        _ => 4
    };

    private static int Watch()
    {
        if (!Console.IsInputRedirected || !Console.IsOutputRedirected) return 4;
        while (Console.Read() == '?')
        {
            Console.WriteLine(Interactive() ? Reading(WindowsLaunchMonitor.ReadSkydive()) : 4);
            Console.Out.Flush();
        }
        return 0;
    }

    internal static int Run(string verb)
    {
        try
        {
            if (verb == "--skydive-watch") return Watch();
            if (!Interactive()) return 4;
            if (verb == "--skydive-state")
                return WindowsLaunchMonitor.ReadSkydive().State switch
                {
                    SkydiveState.Closed or SkydiveState.Open => 10,
                    SkydiveState.Listening => 11,
                    SkydiveState.Task => 12,
                    _ => 4
                };

            if (verb is not ("--skydive-start" or "--skydive-stop")) return 4;
            bool start = verb == "--skydive-start";
            return Serialize(start, () => Execute(start));
        }
        catch (Exception e) when (e is InvalidOperationException or IOException or
            UnauthorizedAccessException or System.ComponentModel.Win32Exception or COMException)
        {
            return 4;
        }
    }

    // A quick stop from a second process (e.g. a paired phone) must survive
    // startup. Never queue a start that could reopen the mic after a stop.
    internal static int Serialize(bool start, Func<int> execute, string name = @"Local\Geuttun.Skydive.Command")
    {
        using var guard = new Mutex(false, name);
        try { if (!guard.WaitOne(start ? 0 : 6500)) return 3; }
        catch (AbandonedMutexException) { /* We own it. Execute rechecks live state. */ }
        try { return execute(); }
        finally { guard.ReleaseMutex(); }
    }

    private static int Execute(bool start)
    {
        if (!Interactive()) return 4;
        var controller = new GeuttunDeckSkydive(WindowsLaunchMonitor.ReadSkydive,
            w => Interactive() && WindowsLaunchMonitor.ActivateSkydive(w),
            closeInput: w => Interactive() && WindowsLaunchMonitor.CloseSkydiveInput(w));
        var result = controller.Toggle(Interactive, () =>
        {
            if (!start || WindowsLaunchMonitor.ReadSkydive().State != SkydiveState.Closed ||
                !Interactive()) return GeuttunDeckSkydive.CheckStart;
            var launch = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(
                Environment.SpecialFolder.Windows), "explorer.exe")) { UseShellExecute = false };
            launch.ArgumentList.Add(@"shell:AppsFolder\OpenAI.Codex_2p2nqsd0c76g0!Skydive");
            using var app = Process.Start(launch);
            return app == null ? GeuttunDeckSkydive.CheckStart : "✓";
        }, requested: start).GetAwaiter().GetResult();
        if (result == GeuttunDeckSkydive.BusyTask) return 12;
        return result.StartsWith('✓') ? 0 : 2;
    }
}
