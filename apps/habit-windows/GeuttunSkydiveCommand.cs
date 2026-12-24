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

    internal static bool Interactive()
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
                return Settled(WindowsLaunchMonitor.ReadSkydive, Thread.Sleep).State switch
                {
                    SkydiveState.Closed or SkydiveState.Open => 10,
                    SkydiveState.Listening => 11,
                    SkydiveState.Task => 12,
                    _ => 4
                };

            if (verb == "--skydive-probe")
            {
                // Separate wire words and no Execute() call. No activation, tap,
                // opening the mic, or changing desktop focus in a diagnostic.
                if (!Console.IsInputRedirected || !Console.IsOutputRedirected || !ReadGesture("probe")) return 40;
                var reply = Task.Run(() => Console.ReadLine());
                var idle = WindowsLaunchMonitor.ReadSkydive();
                if (!WindowsLaunchMonitor.SkydiveMic(idle)) return 41;
                Console.Out.WriteLine("probe?");
                Console.Out.Flush();
                if (reply.WaitAsync(TimeSpan.FromMilliseconds(650)).GetAwaiter().GetResult() != "present") return 42;
                return WindowsLaunchMonitor.SkydiveMic(idle) ? 0 : 43;
            }
            if (verb == "--skydive-voice")
            {
                // Only the local voice companion speaks this request/response.
                // No desktop shortcuts, paired phone or watch command opt in.
                if (!Console.IsInputRedirected || !Console.IsOutputRedirected ||
                    !ReadGesture("call") || GeuttunVoiceLink.Ready() != true) return 4;
                return Serialize(true, () => Execute(true, direct: true));
            }
            if (verb is not ("--skydive-start" or "--skydive-stop")) return 4;
            bool start = verb == "--skydive-start";
            return Serialize(start, () => Execute(start));
        }
        catch (Exception e) when (e is InvalidOperationException or IOException or
            UnauthorizedAccessException or System.ComponentModel.Win32Exception or COMException or TimeoutException)
        {
            return 4;
        }
    }

    // A single question knows nothing of the past. If all that is left of a session is its microphone, it takes a second
    // to see that the session is over.
    internal static SkydiveWindow Settled(Func<SkydiveWindow> read, Action<int> wait)
    {
        var seen = read();
        for (int i = 0; i < 6 && seen is { State: SkydiveState.Listening, Visible: false }; i++)
        {
            wait(SkydiveRest.Ended / 4);
            seen = read();
        }
        return seen;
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

    private static bool ReadGesture(string expected) =>
        Task.Run(() => Console.ReadLine()).WaitAsync(TimeSpan.FromMilliseconds(650))
            .GetAwaiter().GetResult() == expected;

    internal static string LaunchOfficial()
    {
        if (!Interactive() || WindowsLaunchMonitor.ReadSkydive() is not
            { State: SkydiveState.Closed, Taskbar: 0, ProcessId: 0 }) return GeuttunDeckSkydive.CheckStart;
        var launch = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(
            Environment.SpecialFolder.Windows), "explorer.exe")) { UseShellExecute = false };
        launch.ArgumentList.Add(@"shell:AppsFolder\OpenAI.Codex_2p2nqsd0c76g0!Skydive");
        using var app = Process.Start(launch);
        return app == null ? GeuttunDeckSkydive.CheckStart : "✓";
    }

    // The command mutex must be taken and released on the same thread.
    // The dispatcher is never blocked while this worker waits for the app.
    // A stop waits its turn behind a command from another key or the voice companion; a start never does.
    internal static Task<string> FromDeck(Func<Task<string>> press,
        string gate = @"Local\Geuttun.Skydive.Command", bool stop = false) => Task.Run(() =>
    {
        string result = GeuttunDeckSkydive.Busy;
        try
        {
            Serialize(!stop, () =>
            {
                result = press().GetAwaiter().GetResult();
                return 0;
            }, gate);
            return result;
        }
        catch (Exception e) when (e is InvalidOperationException or UnauthorizedAccessException or
            System.ComponentModel.Win32Exception or IOException or OperationCanceledException)
        {
            return GeuttunDeckSkydive.Unavailable;
        }
    });

    private static int Execute(bool start, bool direct = false)
    {
        if (!Interactive()) return 4;
        Settled(WindowsLaunchMonitor.ReadSkydive, Thread.Sleep);
        long deadline = Environment.TickCount64 + 14400;
        int progress = 15;
        // EOF or cancellation from the listening app revokes the pending
        // gesture while the official UI is still opening. Never reopen it.
        var response = direct ? Task.Run(() => Console.ReadLine()) : null;
        bool Current() => Interactive() && (!direct || progress == 18 ||
            (response?.IsCompleted == false && Environment.TickCount64 < deadline));
        bool Confirm()
        {
            progress = 16;
            if (response == null || !Current()) return false;
            Console.Out.WriteLine("mic?");
            Console.Out.Flush();
            return response.WaitAsync(TimeSpan.FromMilliseconds(650)).GetAwaiter().GetResult() == "yes" &&
                Environment.TickCount64 <= deadline &&
                Interactive() && GeuttunVoiceLink.Ready() == true;
        }
        var controller = new GeuttunDeckSkydive(WindowsLaunchMonitor.ReadSkydive,
            w => Current() ? WindowsLaunchMonitor.ActivateSkydive(w, direct) : false,
            closeInput: w => Interactive() && WindowsLaunchMonitor.CloseSkydiveInput(w));
        bool Speak(SkydiveWindow w)
        {
            progress = 17;
            bool sent = Interactive() && WindowsLaunchMonitor.SkydiveMic(w, Confirm,
                () => Interactive() && GeuttunVoiceLink.Ready() == true && Environment.TickCount64 < deadline,
                stage => progress = stage);
            if (sent) progress = 18;
            return sent;
        }
        var result = controller.Toggle(Current, () =>
        {
            return start ? LaunchOfficial() : GeuttunDeckSkydive.CheckStart;
        }, attempts: direct ? 170 : 40, requested: start,
            startVoice: direct ? Speak : null).GetAwaiter().GetResult();
        if (result == GeuttunDeckSkydive.AlreadyListening) return 11;
        if (result == GeuttunDeckSkydive.BusyTask) return 12;
        return result.StartsWith('✓') ? 0 : direct ? progress : 2;
    }
}
