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

    // Program.Main hands these over. Any other argument starts the whole program.
    internal static bool Takes(string verb) => verb is "--skydive-start" or "--skydive-voice" or "--skydive-probe" or "--skydive-stop" or
        "--skydive-stop-after" or "--skydive-state" or "--skydive-watch";

    // The paired phone gives a stop ten seconds. The other one is left behind by a voice companion whose window closes
    // during a start. Nobody could ask again then, so it waits for the longest start.
    internal static int StopPatience(string verb) => verb == "--skydive-stop-after" ? GeuttunVoiceCall.Patience : 6500;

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

            if (verb is "--skydive-voice" or "--skydive-probe")
            {
                // Only the local voice companion speaks this request/response. No desktop shortcuts, paired phone or watch
                // command opt in.
                bool probe = verb == "--skydive-probe";
                if (!Console.IsInputRedirected || !Console.IsOutputRedirected ||
                    !ReadGesture(probe ? GeuttunVoiceCall.Probe : GeuttunVoiceCall.Call)) return probe ? 40 : 4;
                return probe ? Reach() : Voice();
            }
            return verb switch
            {
                "--skydive-start" => Serialize(true, Open),
                "--skydive-stop" or "--skydive-stop-after" => Serialize(false, Stop, patience: StopPatience(verb)),
                _ => 4
            };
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

    // Nor does it know an idle bar that shows its text field. While that bar opens or follows the pointer to another
    // screen, it looks like a task that was asked for in writing.
    internal static SkydiveWindow Settled(Func<SkydiveWindow> read, Action<int> wait, Func<long> now, int longest)
    {
        var seen = Settled(read, wait);
        for (long until = now() + longest; seen.State == SkydiveState.Task && now() < until;)
        {
            wait(60);
            seen = read();
        }
        return seen;
    }

    // A quick stop from a second process (e.g. a paired phone) must survive
    // startup. Never queue a start that could reopen the mic after a stop.
    internal static int Serialize(bool start, Func<int> execute, string name = @"Local\Geuttun.Skydive.Command", int patience = 6500)
    {
        using var guard = new Mutex(false, name);
        try { if (!guard.WaitOne(start ? 0 : patience)) return 3; }
        catch (AbandonedMutexException) { /* We own it. Execute rechecks live state. */ }
        try { return execute(); }
        finally { guard.ReleaseMutex(); }
    }

    private static bool ReadGesture(string expected) =>
        Task.Run(() => Console.ReadLine()).WaitAsync(TimeSpan.FromMilliseconds(650))
            .GetAwaiter().GetResult() == expected;

    internal static string LaunchOfficial() => LaunchOfficial(Interactive);

    // stands: asked last, because a reading can take a while on a busy PC.
    private static string LaunchOfficial(Func<bool> stands)
    {
        if (!Interactive() || WindowsLaunchMonitor.ReadSkydive() is not
            { State: SkydiveState.Closed, Taskbar: 0, ProcessId: 0 } || !stands()) return GeuttunDeckSkydive.CheckStart;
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

    private static bool? Activate(SkydiveWindow w, Func<bool> stands) =>
        WindowsLaunchMonitor.ActivateSkydive(w, w.State == SkydiveState.Closed, ended: true, stands);

    // A single command presses the same key as the deck. It has no memory of versions that do not listen by themselves:
    // it runs for one press only, and trying once more costs less than refusing every call because of an old note.
    internal static GeuttunDeckSkydive Key(Func<SkydiveWindow, bool?> activate, GeuttunDeckSkydive.PressLimits limits,
        Action<string> report) => new(WindowsLaunchMonitor.ReadSkydive, activate)
    {
        Limits = limits,
        MicIdle = WindowsLaunchMonitor.SkydiveIdle,
        SessionLeft = WindowsLaunchMonitor.SessionWindows,
        MicLeft = WindowsLaunchMonitor.SkydiveMicLeft,
        Answers = WindowsLaunchMonitor.SkydiveAnswers,
        Pointed = WindowsLaunchMonitor.SkydivePointed,
        Report = report
    };

    private static void Say(string word)
    {
        Console.Out.WriteLine(word);
        Console.Out.Flush();
    }

    // No request to the app and no desktop focus in a diagnostic, only a reading and an answer.
    private static int Reach()
    {
        var call = new GeuttunVoiceCall(Console.ReadLine, Say, Interactive, () => Environment.TickCount64);
        return WindowsLaunchMonitor.ReadSkydive().State == SkydiveState.Unknown ? 41 : call.Reachable() ? 0 : 42;
    }

    private static int Voice()
    {
        var call = new GeuttunVoiceCall(Console.ReadLine, Say, () => Interactive() && GeuttunVoiceLink.Ready() == true,
            () => Environment.TickCount64);
        void Report(string line) => GeuttunSkydiveLog.Append("voice", $"{line} asked={call.Asked} over={call.Over}");
        if (!call.Stands())
        {
            // Taken back, or the microphone went off, before anything was asked.
            Report("refused");
            return 16;
        }
        int result = Serialize(true, () => Voice(call, WindowsLaunchMonitor.ReadSkydive, Thread.Sleep, () => Environment.TickCount64,
            Activate, LaunchOfficial, (activate, limits) => Key(activate, limits, Report)).GetAwaiter().GetResult());
        if (result == 3) Report("refused busy");
        return result;
    }

    // A call that has its turn. Everything that reaches the app is passed in, so the checks run this very code with a
    // simulated one. It has no defaults, or a check could reach the real app by mistake.
    internal static Task<int> Voice(GeuttunVoiceCall call, Func<SkydiveWindow> read, Action<int> wait, Func<long> now,
        Func<SkydiveWindow, Func<bool>, bool?> activate, Func<Func<bool>, string> launch,
        Func<Func<SkydiveWindow, bool?>, GeuttunDeckSkydive.PressLimits, GeuttunDeckSkydive> key)
    {
        var seen = Settled(read, wait, now, SkydiveRest.Moved + 300);
        var voice = new GeuttunSkydiveVoice(call.Stands, call.Confirm);
        return voice.Start(seen, key(voice.Guard(w => activate(w, call.Stands)), GeuttunDeckSkydive.DeviceKey), () => launch(call.Stands));
    }

    private static int Stop() => Stop(WindowsLaunchMonitor.ReadSkydive, Thread.Sleep, () => Environment.TickCount64,
        // The paired phone waits for ten seconds.
        Key(w => Activate(w, Interactive), new(Stop: 6500), line => GeuttunSkydiveLog.Append("command", line)), Interactive).GetAwaiter().GetResult();

    // 0: nothing works any more. 2: that could not be confirmed. 25: it is over, but the app keeps its microphone on.
    internal static async Task<int> Stop(Func<SkydiveWindow> read, Action<int> wait, Func<long> now, GeuttunDeckSkydive key, Func<bool> current)
    {
        // A bar that is not complete yet would be put away, with the text in it. The phone cannot wait for longer than this.
        var seen = Settled(read, wait, now, 1200);
        for (int i = 0; i < 5 && seen.State == SkydiveState.Unknown; i++)
        {
            wait(200);
            seen = Settled(read, wait, now, 1200);
        }
        if (seen.State == SkydiveState.Unknown) return 2;
        // The request that stops a session would open an app that is closed. The press sends it only to one that works, so
        // an idle bar stays. It also sees whether the microphone of the last session is still on.
        if (!seen.Working) seen = seen with { State = SkydiveState.Listening };
        var result = await key.Press(seen, current, () => GeuttunDeckSkydive.CheckStart, _ => { });
        return result == GeuttunDeckSkydive.MicStays ? 25 : result.StartsWith('✓') ? 0 : 2;
    }

    // For the paired phone and the speaker.
    private static int Open()
    {
        if (!Interactive()) return 4;
        Settled(WindowsLaunchMonitor.ReadSkydive, Thread.Sleep);
        var controller = new GeuttunDeckSkydive(WindowsLaunchMonitor.ReadSkydive,
            w => Interactive() ? WindowsLaunchMonitor.ActivateSkydive(w) : false);
        var result = controller.Open(Interactive, LaunchOfficial).GetAwaiter().GetResult();
        return result == GeuttunDeckSkydive.BusyTask ? 12 : result.StartsWith('✓') ? 0 : 2;
    }
}
