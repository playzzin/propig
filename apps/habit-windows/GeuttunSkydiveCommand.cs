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

    internal static int Run(string verb)
    {
        try
        {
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
            using var guard = new Mutex(false, @"Local\Geuttun.Skydive.Command", out bool first);
            if (!first) return 3;
            bool start = verb == "--skydive-start";
            var controller = new GeuttunDeckSkydive(WindowsLaunchMonitor.ReadSkydive,
                w => Interactive() && WindowsLaunchMonitor.ActivateSkydive(w));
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
            return result.StartsWith('✓') ? 0 : 2;
        }
        catch (Exception e) when (e is InvalidOperationException or IOException or
            UnauthorizedAccessException or System.ComponentModel.Win32Exception or COMException)
        {
            return 4;
        }
    }
}
