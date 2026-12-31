using ProPig.Habits;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

internal static class GeuttunDeckSignalChecks
{
    internal static bool TryRun(string[] args)
    {
        if (args is ["--xl-skydive-devices"] or ["--xl-skydive-devices", _])
        {
            SkydiveDeviceChecks.Run(args.Length == 2 ? args[1] : null);
            return true;
        }
        if (args is ["--xl-skydive-reliability"])
        {
            SkydiveReliabilityChecks.Run();
            return true;
        }
        if (args is ["--xl-skydive-speed"])
        {
            PressTimingChecks().GetAwaiter().GetResult();
            return true;
        }
        if (args is ["--xl-skydive-faces"])
        {
            DesktopLayerChecks.RunSta(FaceChecks);
            return true;
        }
        if (args is ["--xl-signals"])
        {
            ToggleChecks().GetAwaiter().GetResult();
            VoiceChecks().GetAwaiter().GetResult();
            PressTimingChecks().GetAwaiter().GetResult();
            TaskWithoutAudioChecks().GetAwaiter().GetResult();
            ButtonChecks().GetAwaiter().GetResult();
            DesktopLayerChecks.RunSta(FaceChecks);
            return true;
        }
        if (args is ["--xl-skydive-audio-readback"])
        {
            // Local Windows hardware diagnostic only. Read both keys concurrently,
            // without launching the app, capturing samples or changing mute.
            var audio = new GeuttunDeckAudio();
            var first = Task.Run(WindowsLaunchMonitor.ReadSkydive).GetAwaiter().GetResult();
            Check(first.ProcessId != 0, "This diagnostic requires a running official Skydive host.");
            for (int i = 0; i < 100; i++)
            {
                var mic = audio.ReadAsync("mic");
                var reading = Task.Run(WindowsLaunchMonitor.ReadSkydive).GetAwaiter().GetResult();
                Check(mic.GetAwaiter().GetResult() != GeuttunDeckAudioState.Unavailable &&
                    reading.ProcessId == first.ProcessId && reading.State != SkydiveState.Unknown,
                    "Simultaneous deck audio reads should both resolve.");
            }
            Console.WriteLine("PASS 100 concurrent Skydive and PC microphone status reads.");
            return true;
        }
        if (args is ["--xl-skydive-mic-capability"])
        {
            // Only check the official app's idle bar. Never send input or start a session.
            Console.WriteLine("Verified idle Skydive mic: " + Task.Run(() => WindowsLaunchMonitor.SkydiveMic(
                WindowsLaunchMonitor.ReadSkydive())).WaitAsync(TimeSpan.FromSeconds(3)).GetAwaiter().GetResult());
            return true;
        }
        if (args is not ["--xl-skydive-status"]) return false;
        var current = Task.Run(WindowsLaunchMonitor.ReadSkydive).GetAwaiter().GetResult();
        Console.WriteLine($"Skydive: {current.State}; verified native identity: {current.ProcessId != 0}; taskbar: {current.Taskbar != 0}");
        return true;
    }

    private static void Check(bool ok, string detail)
    {
        if (!ok) throw new InvalidOperationException(detail);
    }

    // No app launches, SendInput, UI Automation or user profiles here.
    private static async Task PressTimingChecks()
    {
        // Fake official host on the real clock. No desktop input, audio session or recording.
        var resident = new SkydiveWindow(SkydiveState.Closed, 0, 32, 17);
        var idle = new SkydiveWindow(SkydiveState.Open, 100, 32, 17, 100);
        var task = new SkydiveWindow(SkydiveState.Task, 145, 32, 17, 100).WithCapture(true);
        await Task.WhenAll(new[] { "open", "resident" }.Select(async mode =>
        {
            var seen = mode == "open" ? idle : resident;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var sent = new List<(SkydiveWindow To, long At)>();
            var key = new GeuttunDeckSkydive(() => seen, w =>
            {
                Check(w == seen, "A command names the state it was meant for.");
                sent.Add((w, clock.ElapsedMilliseconds));
                seen = w == idle ? resident : task;
                return true;
            }) { MicIdle = w => w == idle };
            var result = await key.Press(seen, () => true, () => throw new Exception("Unexpected launch"), _ => { });
            Check(result == GeuttunDeckSkydive.Started && sent[^1].To == resident && sent.Count == (mode == "open" ? 2 : 1), "One command for each step.");
            Check(mode == "resident" || sent[0].To == idle && sent[0].At >= 240 && sent[1].At - sent[0].At >= 1200,
                "Keep the input guard, and give the app time before it opens again.");
            Console.WriteLine($"PASS mock {mode}: commands at {string.Join(" and ", sent.Select(item => item.At))}ms, confirmed={clock.ElapsedMilliseconds}ms.");
        }));
    }

    // A clock that only moves while the press waits. Nothing here depends on the speed of the machine.
    private sealed class PressClock
    {
        internal long Now = 5000;
        internal TaskCompletionSource? Hold;
        internal Task Wait(int milliseconds) { Now += milliseconds; return Hold?.Task ?? Task.CompletedTask; }
    }

    private static async Task TaskWithoutAudioChecks()
    {
        // 9950X: the task host appeared before any Core Audio capture, up to 8 seconds. That alone is no start. If the
        // microphone does not follow, the press must release its gate in time, so the next tap can stop the task.
        var closed = new SkydiveWindow(SkydiveState.Closed, 0, 32, 17);
        var open = new SkydiveWindow(SkydiveState.Open, 100, 32, 17, 100);
        var running = closed.WithTaskOverlay(145, 32);
        var seen = closed;
        SkydiveWindow? confirmed = null;
        int reads = 0, restores = 0;
        var time = new PressClock();
        GeuttunDeckSkydive Panel(Func<SkydiveWindow> read, Func<SkydiveWindow, bool?> activate) =>
            new(read, activate) { Now = () => time.Now, Wait = time.Wait };
        var panel = Panel(() => { reads++; return seen; }, w =>
        {
            restores++;
            seen = w == closed ? running : open;
            return true;
        });
        Task<string> Press(SkydiveWindow face) => panel.Press(face, () => true,
            () => throw new Exception("Second instance"), s => confirmed = s);
        long asked = time.Now;
        string first = await Press(closed);
        Check(first == GeuttunDeckSkydive.CheckStart && confirmed == null && reads > 10 && time.Now - asked is >= 10_000 and < 10_400 && restores == 1,
            "A stable task without a mic is not claimed as a start and releases the button after ten seconds.");
        Check(await Press(running) == GeuttunDeckSkydive.Busy && restores == 1, "No stop on bounce.");
        time.Now += 501;
        Check((await Press(running)).StartsWith('✓') && confirmed == open && restores == 2,
            "Second press stops the confirmed task and returns to the bar.");
        time.Now += 501;
        Check(await Press(running) == GeuttunDeckSkydive.AlreadyStopped && restores == 2,
            "A stop pressed before the task disappears cannot become a start on release.");
        int sample = 0;
        time.Now += 501;
        int flashes = 0;
        var flash = Panel(() => ++sample <= 2 ? closed : sample == 3 ? running : open, _ => { flashes++; return true; });
        Check(await flash.Press(closed, () => true, () => "✓",
            _ => throw new Exception("Transient task")) == GeuttunDeckSkydive.CheckStart && flashes == 1,
            "One task frame must not confirm work or allow another command.");
        // An answer after 15 seconds still counts, but a bar that never appears does not keep the key forever.
        int requests = 0;
        var late = Panel(() => closed, _ => { requests++; time.Now += 15000; return true; });
        string timeout = await late.Press(closed, () => true, () => "✓", _ => throw new Exception("Expired"));
        Check(timeout == GeuttunDeckSkydive.NotOpened && requests == 1,
            "An app that never opens is reported as such. One request, and not a changed key.");
        // Only the capture flag changes while the same task overlay stays visible.
        // A stop should survive that change, both during a press and between reads.
        var visible = running with { Bar = open.Bar };
        var audible = visible.WithCapture(true);
        int stops = 0;
        foreach (var (face, firstRead, secondRead) in new[] {
            (visible, audible, audible), (audible, audible, visible), (visible, visible, audible)
        })
        {
            int count = 0;
            confirmed = null;
            var shifting = Panel(() => ++count switch { 1 => firstRead, 2 => secondRead, _ => open },
                target => { stops++; return target == secondRead; });
            string stopped = await shifting.Press(face, () => true, () => throw new Exception("No launch on stop"), s => confirmed = s);
            Check(stopped.StartsWith('✓') && confirmed == open, "Late microphone transitions must not lose a stop on the same task.");
        }
        Check(stops == 3, "Exactly one stop for each distinct press.");
        // Overlays appear, disappear and move between monitors, and the bar can open or close during work.
        foreach (var same in new[] { audible with { Handle = 33 }, audible with { Bar = 35 }, audible with { Bar = 0 },
            open.WithCapture(true) })
        {
            var now = same;
            var moved = Panel(() => now, _ => { stops++; now = open; return true; });
            Check((await moved.Press(visible, () => true, () => "✓", _ => { })).StartsWith('✓'),
                "A stop belongs to the session, not to one of its windows.");
        }
        Check(stops == 7, "One stop each.");
        foreach (var different in new[] { audible with { ProcessId = 99 }, audible with { Taskbar = 34 } })
        {
            var replaced = Panel(() => different, _ => { stops++; return true; });
            Check(await replaced.Press(visible, () => true, () => "✓", _ => { })
                == GeuttunDeckSkydive.Changed && stops == 7, "Do not stop a different host.");
        }
        Console.WriteLine("PASS task-only start, bounce, stop, late release, capture and overlay transitions, replacement guards and expiry.");
    }

    private static async Task ButtonChecks()
    {
        var closed = new SkydiveWindow(SkydiveState.Closed);
        var resident = new SkydiveWindow(SkydiveState.Closed, 0, 32, 17);
        var idle = new SkydiveWindow(SkydiveState.Open, 100, 32, 17, 100);
        var listening = idle.WithCapture(true);
        var task = idle.WithTaskOverlay(145, 32).WithCapture(true);
        var observed = idle;
        SkydiveWindow? shown = null;
        var time = new PressClock();
        int launches = 0, away = 0, starts = 0, stops = 0;
        // The one command of the taskbar entry: what it does depends on the app, not on the caller.
        bool? Activate(SkydiveWindow w)
        {
            if (w != observed) return false;
            if (w.Working) { stops++; observed = idle; }
            else if (w == idle) { away++; observed = resident; }
            else { starts++; observed = listening; }
            return true;
        }
        string Launch() { launches++; observed = idle; return "✓"; }
        GeuttunDeckSkydive Panel(Func<SkydiveWindow>? read = null, Func<SkydiveWindow, bool?>? activate = null,
            Func<SkydiveWindow, bool>? micIdle = null) =>
            new(read ?? (() => observed), activate ?? Activate) { Now = () => time.Now, Wait = time.Wait, MicIdle = micIdle ?? (w => w == idle) };
        var panel = Panel();
        Task<string> Press(SkydiveWindow face) => panel.Press(face, () => true, Launch, w => shown = w);
        bool Sent(int launched, int putAway, int started, int stopped) => (launches, away, starts, stops) == (launched, putAway, started, stopped);
        time.Hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = Press(idle);
        for (int i = 0; i < 1000; i++)
            Check(await Press(idle) == GeuttunDeckSkydive.Busy, "Suppress duplicate press in flight.");
        var release = time.Hold;
        time.Hold = null;
        release.SetResult();
        Check((await first).StartsWith('✓') && shown == listening && Sent(0, 1, 1, 0),
            "The idle bar is put away once and opened once, and only actual capture confirms the start.");
        time.Now += 499;
        Check(await Press(listening) == GeuttunDeckSkydive.Busy && Sent(0, 1, 1, 0), "No reverse on double release.");
        time.Now += 2;
        Check((await Press(listening)).StartsWith('✓') && shown == idle && Sent(0, 1, 1, 1), "A distinct second press stops once.");
        time.Now += 600;
        observed = task;
        Check(await Press(idle) == GeuttunDeckSkydive.AlreadyListening && shown == task && Sent(0, 1, 1, 1),
            "A stale idle face cannot stop a task. The user wanted it running, and it is.");
        time.Now += 600;
        observed = idle;
        Check(await Press(task) == GeuttunDeckSkydive.AlreadyStopped && shown == idle && Sent(0, 1, 1, 1),
            "A stale active face cannot start.");
        time.Now += 600;
        observed = resident;
        Check((await Press(resident)).StartsWith('✓') && Sent(0, 1, 2, 1), "The resident app is opened once.");
        time.Now += 600;
        observed = closed;
        Check((await Press(closed)).StartsWith('✓') && Sent(1, 2, 3, 1), "A launch only brings up the bar, so it is put away and opened.");
        time.Now += 600;
        observed = task;
        Check((await Press(task)).StartsWith('✓') && Sent(1, 2, 3, 2), "Task overlay stops, no start.");
        time.Now += 600;
        observed = closed;
        Check((await Press(idle)).StartsWith('✓') && Sent(2, 3, 4, 2), "The app has ended under the finger: launch it, then the same way.");
        // A face without a reading: the press reads the state itself and acts in that direction.
        time.Now += 600;
        observed = task;
        Check((await Press(default)).StartsWith('✓') && Sent(2, 3, 4, 3), "An unread face stops running work.");
        time.Now += 600;
        Check((await Press(default)).StartsWith('✓') && Sent(2, 4, 5, 3), "An unread face starts from the idle bar.");
        time.Now += 600;
        observed = idle;
        Check(await panel.Press(default, () => true, Launch, w => shown = w, mayStart: false) == GeuttunDeckSkydive.Changed &&
            Sent(2, 4, 5, 3), "The user may have meant to stop the session that has just ended. Never open the microphone.");
        time.Now += 600;
        observed = default;
        Check(await Press(default) == GeuttunDeckSkydive.Unavailable && await Panel().Press(idle, () => true, Launch, _ => { }) ==
            GeuttunDeckSkydive.Unavailable && Sent(2, 4, 5, 3), "An unreadable state is inert.");
        time.Now += 600;
        observed = idle;
        shown = null;
        // An app that opens but does not listen gets one more round, and no third one.
        int commands = 0;
        long asked = time.Now;
        bool? Silent(SkydiveWindow w) { commands++; observed = w == idle ? resident : idle; return true; }
        Check(await Panel(activate: Silent).Press(idle, () => true, Launch, w => shown = w) == GeuttunDeckSkydive.BarOnly &&
            shown == idle && commands == 4 && time.Now - asked < 18_000, "A bar alone is no session. It has its own message.");
        shown = null;
        Check(await Panel(activate: Silent, micIdle: _ => commands < 6).Press(idle, () => true, Launch, w => shown = w) ==
            GeuttunDeckSkydive.CheckStart && shown == null && commands == 6, "Something else in the bar is left alone, and remains unconfirmed.");
        foreach (bool? answer in new bool?[] { false, null })
        {
            commands = 0;
            asked = time.Now;
            Check(await Panel(activate: _ => { commands++; return answer; }).Press(idle, () => true, Launch, w => shown = w) ==
                GeuttunDeckSkydive.MicIgnored && shown == null && commands == (answer == false ? 3 : 1) && time.Now - asked < 8000,
                "A refused request sent nothing and is asked again. An unanswered one may still take effect and is not.");
        }
        time.Now += 600;
        int looks = 0;
        asked = time.Now;
        Check(await Panel(micIdle: _ => { looks++; return false; }).Press(idle, () => true, Launch, w => shown = w) == GeuttunDeckSkydive.MicHidden &&
            shown == null && looks > 5 && time.Now - asked < 5000 && Sent(2, 4, 5, 3), "Text in the bar, or a window over it: look again, change nothing.");
        time.Now += 600;
        looks = 0;
        Check((await Panel(micIdle: w => w == idle && ++looks >= 4).Press(idle, () => true, Launch, w => shown = w))
            .StartsWith('✓') && looks == 4 && Sent(2, 5, 6, 3), "The bar was free at the fourth look: one start.");
        time.Now += 600;
        observed = idle;
        shown = null;
        Check((await panel.Press(idle, () => false, Launch, w => shown = w)).StartsWith('!') &&
            shown == null && Sent(2, 5, 6, 3), "A replaced key cannot start.");
        // The deck was busy, or its settings file was in use, for a while. That does not end the press.
        time.Now += 600;
        int busy = 0;
        Check((await panel.Press(idle, () => ++busy > 12 ? true : throw (busy % 2 == 0 ? new TimeoutException() : new System.IO.IOException()),
            Launch, w => shown = w)).StartsWith('✓') && busy > 12 && Sent(2, 6, 7, 3), "A busy deck delays the start and does not lose the press.");
        time.Now += 600;
        observed = listening;
        Check((await panel.Press(listening, () => throw new TimeoutException(), Launch, w => shown = w)).StartsWith('✓') &&
            Sent(2, 6, 7, 4), "A busy deck never holds back a stop.");
        time.Now += 600;
        shown = null;
        var missing = Panel(() => throw new System.ComponentModel.Win32Exception());
        Check(await missing.Press(idle, () => true, Launch, w => shown = w) == GeuttunDeckSkydive.Unavailable &&
            shown == null, "A Windows read failure is a visible error, not a crash.");
        var replaced = Panel(activate: _ => { observed = idle with { ProcessId = 77 }; return true; });
        observed = listening;
        Check(await replaced.Press(listening, () => true, Launch, w => shown = w) ==
            GeuttunDeckSkydive.CheckStop && shown == null, "Never claim a different host stopped.");

        // The documented stop-only gesture, when the taskbar request was refused or had no effect.
        foreach (bool? delivered in new bool?[] { false, true, null })
        {
            var strokes = new List<long>();
            int requests = 0;
            observed = task;
            var gesture = new GeuttunDeckSkydive(() => observed, _ => { requests++; return delivered; }, () =>
            {
                strokes.Add(time.Now);
                if (strokes.Count == 2) observed = idle;
                return true;
            }) { Now = () => time.Now, Wait = time.Wait };
            Check((await gesture.Press(task, () => true, Launch, w => shown = w)).StartsWith('✓') && strokes.Count == 2 &&
                strokes[1] - strokes[0] is >= 130 and < 1000 && requests == (delivered == false ? 3 : 1),
                "Two separate local Escape presses, one confirmed stop. Only a refused request is repeated.");
        }
        observed = task;
        int escapes = 0;
        bool active = true;
        var interrupted = new GeuttunDeckSkydive(() => observed, _ => true, () => { escapes++; active = false; return true; })
            { Now = () => time.Now, Wait = time.Wait };
        Check((await interrupted.Press(task, () => active, Launch, _ => { })).StartsWith('!') && escapes == 1,
            "Losing the active key between presses cancels the second Escape.");
        observed = task;
        escapes = 0;
        var stoppedEarly = new GeuttunDeckSkydive(() => observed, _ => { observed = idle; return true; },
            () => { escapes++; return true; }) { Now = () => time.Now, Wait = time.Wait };
        Check((await stoppedEarly.Press(task, () => true, Launch, _ => { })).StartsWith('✓') && escapes == 0,
            "No Escape gesture if the first request already stopped the mic.");

        var gate = @"Local\Geuttun.Test." + Guid.NewGuid();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var current = GeuttunSkydiveCommand.FromDeck(() => { entered.SetResult(); return finish.Task; }, gate);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(4));
        Task<string> waiting;
        try
        {
            Check(await GeuttunSkydiveCommand.FromDeck(() => throw new Exception("Queued duplicate"), gate) ==
                GeuttunDeckSkydive.Busy, "Never queue a second deck behind the first.");
            Check(GeuttunSkydiveCommand.Serialize(true, () => 1, gate) == 3, "Voice and deck share the gate.");
            waiting = GeuttunSkydiveCommand.FromDeck(() => Task.FromResult("✓ 중지"), gate, stop: true);
            await Task.Delay(80);
            Check(!waiting.IsCompleted, "A stop waits for the command of another key.");
        }
        finally { finish.SetResult("✓"); }
        Check(await current == "✓" && await waiting == "✓ 중지", "The original result survived, then the stop ran once.");
        Console.WriteLine("PASS isolated Skydive button start, stop, 1000 duplicate presses, stale and unread faces, text in the bar, busy deck, Escape and mutual exclusion.");
    }

    private static async Task VoiceChecks()
    {
        var idle = new SkydiveWindow(SkydiveState.Closed, 0, 42, 120);
        var input = new SkydiveWindow(SkydiveState.Open, 123, 42, 120, 123);
        var live = input.WithCapture(true);
        var observed = input;
        int presses = 0, opens = 0;
        string Open() { opens++; observed = input; return "✓"; }
        bool Press(SkydiveWindow w) { presses++; observed = live; return w == input; }
        var controller = new GeuttunDeckSkydive(() => observed, _ => Open() == "✓");
        Task<string> Call() => controller.Toggle(() => true, Open, 6, true, Press);
        Check((await Call()).StartsWith('✓') && opens == 0 && presses == 1, "Idle input goes straight to one mic gesture.");
        Check(await Call() == GeuttunDeckSkydive.AlreadyListening && presses == 1, "Already live must not toggle.");
        observed = idle;
        Check((await Call()).StartsWith('✓') && opens == 1 && presses == 2, "Resident host opens then listens once.");
        observed = new(SkydiveState.Closed);
        Check((await Call()).StartsWith('✓') && opens == 2 && presses == 3, "Fresh host can start from a verified input.");
        observed = input;
        foreach (bool accepted in new[] { false, true })
        {
            int count = 0;
            string result = await controller.Toggle(() => true, Open, 3, true, _ => { count++; return accepted; });
            Check(result == GeuttunDeckSkydive.CheckStart && count == 1, "No retry after an unconfirmed mic gesture.");
        }
        foreach (var changed in new[] { default, idle, live, input with { ProcessId = 21 },
            input with { Handle = 700, Bar = 700 }, input with { State = SkydiveState.Task } })
        {
            int reads = 0;
            var transient = new GeuttunDeckSkydive(() => ++reads == 3 ? changed : input, _ => true);
            var result = await transient.Toggle(() => true, Open, 5, true, Press);
            Check(result == GeuttunDeckSkydive.CheckStart && presses == 3, "Never reuse a changed or interrupted gesture.");
        }
        var active = new GeuttunDeckSkydive(() => observed, _ => { observed = live; return true; });
        observed = idle;
        Check((await active.Toggle(() => true, Open, 4, true, Press)).StartsWith('✓') && presses == 3,
            "If the app starts listening itself, leave its microphone alone.");
        // A cold resident host took over ten seconds to present a bar on Windows.
        var late = System.Diagnostics.Stopwatch.StartNew();
        int posted = 0, gestures = 0;
        observed = idle;
        var slow = new GeuttunDeckSkydive(() =>
            observed == idle && late.ElapsedMilliseconds > 10400 ? input : observed,
            _ => { posted++; return true; });
        Check((await slow.Toggle(() => true, Open, 120, true, w =>
            { gestures++; observed = live; return w == input; })).StartsWith('✓') &&
            posted == 1 && gestures == 1, "Slow taskbar handoff still yields one confirmed gesture.");
        observed = idle;
        late.Restart();
        Check((await slow.Toggle(() => late.ElapsedMilliseconds < 400, Open, 120, true, Press)).StartsWith('!') &&
            posted == 2 && presses == 3, "Cancellation during startup cannot deliver a pending gesture.");
        ClickChecks();
        var icon = new int[30, 30];
        Check(!WindowsLaunchMonitor.IdleMicShape(icon), "No icon.");
        for (int i = 5; i <= 24; i++)
            for (int j = 7; j <= 22; j++)
                icon[i, j] = 230;
        Check(!WindowsLaunchMonitor.IdleMicShape(icon), "Never press a stop button.");
        Array.Clear(icon);
        for (int i = 5; i <= 24; i++)
            for (int j = 7; j <= 22; j++)
                if ((j is 11 or 12 or 17 or 18 && i < 17) ||
                    (i is 5 or 6 or 16 or 17 && j >= 11 && j <= 18) ||
                    (i is >= 15 and <= 20 && j is 7 or 8 or 21 or 22) ||
                    (i is 19 or 20 && j >= 9 && j <= 20) ||
                    (j is 14 or 15 && i > 20)) icon[i, j] = 230;
        Check(WindowsLaunchMonitor.IdleMicShape(icon), "Outlined mic with a stem.");
        // A bright page behind the translucent dark bar can lift the background above
        // middle grey, without inverting the white microphone. No captured pixels.
        int[,] Repaint(int background, int ink)
        {
            var painted = new int[30, 30];
            for (int y = 0; y < 30; y++)
                for (int x = 0; x < 30; x++) painted[y, x] = icon[y, x] == 0 ? background : ink;
            return painted;
        }
        foreach (var (bg, ink) in new[] { (142, 230), (110, 22), (128, 200), (127, 55) })
        {
            var painted = Repaint(bg, ink);
            Check(WindowsLaunchMonitor.IdleMicShape(painted), $"Translucent mic {bg} to {ink}.");
            painted[15, 15] = ink > bg ? 0 : 255;
            Check(!WindowsLaunchMonitor.IdleMicShape(painted), "Conflicting strokes are not a microphone.");
            painted = Repaint(bg, ink);
            for (int y = 20; y < 30; y++)
                for (int x = 0; x < 30; x++) painted[y, x] = bg;
            Check(!WindowsLaunchMonitor.IdleMicShape(painted), "Refuse a covered stem.");
            var send = Repaint(bg, bg);
            for (int y = 5; y < 25; y++)
                for (int x = 7; x < 23; x++)
                    if (x is 14 or 15 || Math.Abs(x - 14) == y - 5) send[y, x] = ink;
            Check(!WindowsLaunchMonitor.IdleMicShape(send), "Do not click a send arrow.");
        }
        Check(!WindowsLaunchMonitor.IdleMicShape(Repaint(142, 213)), "Low contrast still fails closed.");
        Console.WriteLine("PASS translucent mic contrast, both polarities, obscured stem and send arrow.");
        // The light theme draws it dark on light. The other shapes stay refused there too.
        static int[,] Inverted(int[,] shape)
        {
            var light = new int[shape.GetLength(0), shape.GetLength(1)];
            for (int i = 0; i < shape.GetLength(0); i++)
                for (int j = 0; j < shape.GetLength(1); j++) light[i, j] = 250 - shape[i, j];
            return light;
        }
        Check(WindowsLaunchMonitor.IdleMicShape(Inverted(icon)), "Outlined mic in the light theme.");
        Check(!WindowsLaunchMonitor.IdleMicShape(Inverted(new int[30, 30])), "No icon in the light theme.");
        icon[3, 3] = 255;
        Check(!WindowsLaunchMonitor.IdleMicShape(icon), "Unexpected content or coverage near the icon.");
        icon[3, 3] = 230;
        Check(!WindowsLaunchMonitor.IdleMicShape(Inverted(icon)), "The same in the light theme.");
        Array.Clear(icon);
        for (int i = 5; i <= 24; i++)
            for (int j = 7; j <= 22; j++) icon[i, j] = 230;
        Check(!WindowsLaunchMonitor.IdleMicShape(Inverted(icon)), "Never press a stop button in the light theme.");
        Check(!WindowsLaunchMonitor.SkydiveMic(default) && !WindowsLaunchMonitor.SkydiveMic(live),
            "Never search an unverified, absent or live surface.");
    }

    // The single click with a simulated pointer: negative screen coordinates, no SendInput.
    private static void ClickChecks()
    {
        var origin = new System.Drawing.Point(-2040, 271);
        var target = new System.Drawing.Point(935, -413);
        var cursor = origin;
        int pairs = 0, releases = 0, moves = 0, waited = 0;
        uint rest = 5000;
        bool held = false;
        Action? afterMove = null, duringWait = null;
        bool Place(System.Drawing.Point p) { moves++; cursor = p; afterMove?.Invoke(); return true; }
        int TryClick(Func<bool> same, Func<uint> send, Func<System.Drawing.Point, bool>? place = null, int patience = 1200) =>
            WindowsLaunchMonitor.SingleMicClick(target, new(() => cursor, place ?? Place, () => held, () => rest,
                milliseconds => { waited += milliseconds; duringWait?.Invoke(); }, () => { pairs++; return send(); }, () => releases++), same, patience);
        Check(TryClick(() => true, () => 2) == 18 && pairs == 1 && cursor == origin && moves == 2 && waited == 0,
            "One mouse pair across monitors, original position restored, no wait for a resting hand.");
        Check(TryClick(() => false, () => 2) == 19 && pairs == 1 && moves == 2, "No move if busy.");
        Check(TryClick(() => cursor != target, () => 2) == 19 && cursor == origin && pairs == 1,
            "Changed mic or dialog after pointer placement cancels.");
        Check(TryClick(() => true, () => 2, _ => false) == 20 && pairs == 1, "No click if the pointer cannot be placed.");
        Check(TryClick(() => true, () => 2, p => { cursor = new(300, 300); return true; }) == 20 && pairs == 1,
            "No click if another app keeps the pointer inside its window.");
        cursor = origin;
        Check(TryClick(() => true, () => 0) == 21 && pairs == 2 && releases == 0, "No retry.");
        Check(TryClick(() => true, () => 1) == 22 && pairs == 3 && releases == 1, "Release only on partial send.");
        // A hand that moves on. The click still lands on the microphone and the pointer returns with the hand.
        int nudges = 0;
        afterMove = () => { if (++nudges == 1) cursor = new(cursor.X + 14, cursor.Y - 6); };
        Check(TryClick(() => true, () => { Check(cursor == target, "Click only with the pointer on the microphone."); return 2; }) == 18 &&
            pairs == 4 && cursor == new System.Drawing.Point(origin.X + 14, origin.Y - 6), "Movement during the check delays nothing and is kept.");
        afterMove = null;
        cursor = origin;
        Check(TryClick(() => true, () => { cursor = new(target.X + 9, target.Y); return 2; }) == 18 &&
            pairs == 5 && cursor == new System.Drawing.Point(origin.X + 9, origin.Y), "Keep the movement during the click too.");
        cursor = origin;
        Check(TryClick(() => true, () => { cursor = new(-1500, 900); return 2; }) == 18 && pairs == 6 &&
            cursor == new System.Drawing.Point(-1500, 900), "A jump, for example by touch, is where the pointer belongs.");
        cursor = origin;
        // The user is still clicking or dragging: wait, then click once. Give up only while a button is held.
        held = true;
        waited = 0;
        duringWait = () => held = waited < 400;
        Check(TryClick(() => true, () => 2) == 18 && pairs == 7 && waited is >= 400 and < 500, "Wait until the button is up.");
        duringWait = null;
        held = true;
        waited = moves = 0;
        Check(TryClick(() => true, () => 2) == 20 && pairs == 7 && moves == 0 && waited is >= 1500 and < 1600,
            "Never click while a button or modifier stays down.");
        held = false;
        rest = 20;
        waited = 0;
        Check(TryClick(() => true, () => 2) == 18 && pairs == 8 && waited is >= 1200 and < 1300,
            "A mouse that never quite rests delays the click by about a second and does not block it.");
        waited = 0;
        Check(TryClick(() => true, () => 2, patience: 300) == 18 && pairs == 9 && waited is >= 300 and < 400, "Voice waits less.");
        // Sizes and places as the official app 150% scaled really shows them, during and after a session.
        System.Drawing.Rectangle bar = new(-1440, -12, 1440, 360), panel = new(-934, 40, 428, 122), frame = new(0, 0, 4096, 2160),
            pill = new(-818, 54, 196, 110), figure = new(-796, -19, 152, 152);
        Check(WindowsLaunchMonitor.InputPanel([panel], bar, 1.5) == panel && WindowsLaunchMonitor.InputPanel([frame, pill, panel, figure], bar, 1.5) == panel,
            "The input panel is found with and without windows of the last session.");
        Check(WindowsLaunchMonitor.InputPanel([], bar, 1.5) == null && WindowsLaunchMonitor.InputPanel([frame, pill, figure], bar, 1.5) == null &&
            WindowsLaunchMonitor.InputPanel([panel, panel with { X = -900 }], bar, 1.5) == null &&
            WindowsLaunchMonitor.InputPanel([panel with { X = 100 }], bar, 1.5) == null &&
            WindowsLaunchMonitor.InputPanel([panel], bar, 1) == null && WindowsLaunchMonitor.InputPanel([panel], bar, 9) == null,
            "No panel, two panels, one beside the bar or of another size: never guess.");
        // The text field of 26.1218.6710.0 lies on the panel. While a session runs there is no panel.
        System.Drawing.Rectangle wide = new(0, -8, 2731, 240), input = new(1223, -5, 285, 81), field = new(1207, 37, 316, 87), larger = new(-958, 56, 474, 130);
        foreach (var (overlays, on, scale, expected) in new (System.Drawing.Rectangle[], System.Drawing.Rectangle, double, SkydiveView)[]
        {
            ([field, input], wide, 1, SkydiveView.Field), ([larger, panel], bar, 1.5, SkydiveView.Field), ([pill, figure, frame, panel, larger], bar, 1.5, SkydiveView.Field),
            ([input with { X = 1268, Width = 194, Y = 37, Height = 87 }, input], wide, 1, SkydiveView.Panel), ([panel], bar, 1.5, SkydiveView.Panel),
            ([frame, pill, panel, figure], bar, 1.5, SkydiveView.Panel), ([larger with { X = 100 }, panel], bar, 1.5, SkydiveView.Panel),
            ([pill, frame, figure], bar, 1.5, SkydiveView.None), ([new(0, 0, 2560, 720)], bar, 1.5, SkydiveView.None),
            ([], bar, 1.5, SkydiveView.None), ([pill, figure], bar, 1.5, SkydiveView.None), ([larger, panel], wide, 1.5, SkydiveView.None)
        })
            Check(WindowsLaunchMonitor.SkydiveLook(overlays, on, scale) == expected, $"{overlays.Length} overlays at {scale}: {WindowsLaunchMonitor.SkydiveLook(overlays, on, scale)}, not {expected}.");
    }

    private static async Task ToggleChecks()
    {
        var key = new GeuttunDeckKey("Skydive", "hotkey", "Ctrl+Shift+Space", "#151622", "grid",
            Hold: new("app", @"C:\Local\Skydive.lnk"));
        Check(GeuttunDeckSkydive.Supports(key) && !GeuttunDeckSkydive.Supports(key with { Hold = null }) &&
            !GeuttunDeckSkydive.Supports(key with { Target = "Ctrl+C" }) &&
            !GeuttunDeckSkydive.Supports(key with { Hold = new("app", @"C:\Local\MySkydive.lnk") }) &&
            !GeuttunDeckSkydive.Official(key), "Only a verified shortcut may change a normal key's meaning.");
        var closed = new SkydiveWindow(SkydiveState.Closed);
        var idle = new SkydiveWindow(SkydiveState.Closed, 0, 42, 120);
        var bar = new SkydiveWindow(SkydiveState.Open, 123, 42, 120);
        var host = new SkydiveWindow(SkydiveState.Task, 124, 42, 120);
        Check(host.WithTaskOverlay(500, 42) == host &&
            idle.WithTaskOverlay(500, 42).WithTaskOverlay(124, 42) == host &&
            host.WithTaskOverlay(500, 43).State == SkydiveState.Unknown,
            "Multiple same-owner monitor overlays must be stable in either order. Reject a different owner.");
        var task = host.WithCapture(true);
        Check(task.DisplayState == SkydiveState.Task && task.State == SkydiveState.Listening &&
            GeuttunSkydiveCommand.Reading(task) == 14 && GeuttunSkydiveCommand.Reading(task.WithCapture(false)) == 12 &&
            GeuttunSkydiveCommand.Reading(bar.WithCapture(true)) == 11 &&
            GeuttunSkydiveCommand.Reading(bar) == 13 && GeuttunSkydiveCommand.Reading(idle) == 10 &&
            GeuttunSkydiveCommand.Reading(default) == 4,
            "A live mic never hides visible work, nor does an idle input bar imply work.");
        Check(bar.WithCapture(true).Working && idle.WithCapture(true).Working &&
            bar.WithCapture(null).State == SkydiveState.Unknown, "An open mic must never look idle.");
        var observed = idle;
        int opened = 0, activated = 0;
        string Open() { opened++; observed = task; return "✓ ok"; }
        bool? Activate(SkydiveWindow w)
        {
            Check(w == observed && w.Taskbar == 120, "Only activate the verified taskbar control.");
            activated++;
            observed = w == task ? bar : task;
            return true;
        }
        var controller = new GeuttunDeckSkydive(() => observed, Activate);
        Check((await controller.Toggle(() => true, Open, requested: false)).StartsWith('✓') &&
            opened == 0 && activated == 0, "Stopping an idle session must not launch the mic.");
        observed = task;
        Check((await controller.Toggle(() => true, Open, requested: true)).StartsWith('✓') &&
            opened == 0 && activated == 0, "A repeated voice start must leave the task alone.");
        observed = host;
        Check(await controller.Toggle(() => true, Open, requested: true) == GeuttunDeckSkydive.BusyTask &&
            opened == 0 && activated == 0, "A task overlay without a live microphone is not listening.");
        var gateName = @"Local\Geuttun.Check." + Guid.NewGuid();
        using (var entered = new ManualResetEventSlim())
        using (var release = new ManualResetEventSlim())
        {
            var starting = Task.Run(() => GeuttunSkydiveCommand.Serialize(true, () =>
            {
                entered.Set();
                return release.Wait(5000) ? 0 : 4;
            }, gateName));
            Check(entered.Wait(3000), "Start acquires the command lock.");
            try
            {
                Check(GeuttunSkydiveCommand.Serialize(true, () => 1, gateName) == 3,
                    "A concurrent start must not queue.");
                var stopping = Task.Run(() => GeuttunSkydiveCommand.Serialize(false, () => 2, gateName));
                await Task.Delay(80);
                Check(!stopping.IsCompleted, "A concurrent stop waits for the start.");
                release.Set();
                Check(await starting == 0 && await stopping == 2, "A queued stop runs once.");
            }
            finally { release.Set(); }
        }
        observed = default;
        Check((await controller.Toggle(() => true, Open, requested: false)).StartsWith('!') &&
            opened == 0 && activated == 0, "Unknown voice state never becomes a click.");
        observed = idle;
        var input = bar with { Bar = bar.Handle };
        int dismissals = 0, transitions = 0;
        var spoken = new GeuttunDeckSkydive(() => observed,
            _ => { transitions++; observed = input; return true; },
            closeInput: w => { dismissals++; observed = idle; return w == input; });
        observed = input;
        Check((await spoken.Toggle(() => true, Open, requested: false)).StartsWith('✓') &&
            dismissals == 1 && transitions == 0 && observed == idle, "Voice stop closes idle bar without reopening.");
        observed = task;
        Check((await spoken.Toggle(() => true, Open, requested: false)).StartsWith('✓') &&
            dismissals == 2 && transitions == 1 && observed == idle, "Voice stop also dismisses the remaining input.");
        observed = input;
        var refused = new GeuttunDeckSkydive(() => observed, _ => true, closeInput: _ => false);
        Check(await refused.Toggle(() => true, Open, requested: false) == GeuttunDeckSkydive.CheckStop,
            "Never claim an unconfirmed close.");
        Check(!WindowsLaunchMonitor.CloseSkydiveInput(default) && !WindowsLaunchMonitor.CloseSkydiveInput(task),
            "Unknown or active windows cannot be dismissed as idle input.");
        observed = idle;
        int restored = 0;
        var resident = new GeuttunDeckSkydive(() => observed, w =>
        {
            restored++;
            if (w != idle) return false;
            observed = task;
            return true;
        });
        Check((await resident.Toggle(() => true, Open, requested: true)).StartsWith('✓') &&
            restored == 1 && opened == 0, "A closed bar with a verified resident host uses Restore once.");
        observed = idle;
        var blocked = new GeuttunDeckSkydive(() => observed, _ => false);
        Check(await blocked.Toggle(() => true, Open, requested: true) == GeuttunDeckSkydive.CheckStart &&
            opened == 0, "Do not fall through to a second launch after an unconfirmed restore.");
        observed = idle;
        var first = controller.Toggle(() => true, Open);
        Check((await controller.Toggle(() => true, Open)).StartsWith('!'), "Ignore simultaneous taps.");
        Check((await first).StartsWith('✓') && opened == 1 && activated == 0, "Single launch from a hidden bar.");
        Check((await controller.Toggle(() => true, Open)).Contains("대기") && observed == bar, "Stop leaves idle bar");
        Check((await controller.Toggle(() => true, Open)).StartsWith('✓') && observed == task, "Start voice from idle bar");
        Check((await controller.Toggle(() => false, Open)).StartsWith('!'), "Changed profile");
        observed = default;
        Check((await controller.Toggle(() => true, Open)).StartsWith('!'), "Unknown identity");
        observed = task with { Taskbar = 0 };
        Check((await controller.Toggle(() => true, Open)).StartsWith('!'), "Missing control must not send a shortcut.");
        observed = closed;
        Check((await controller.Toggle(() => true, Open)).StartsWith('✓') && opened == 2, "Cold start.");
        int sent = 0;
        var textOnly = new GeuttunDeckSkydive(() => observed, _ => { sent++; observed = bar; return true; });
        observed = bar;
        Check(await textOnly.Toggle(() => true, Open, 2) == GeuttunDeckSkydive.CheckStart && sent == 1,
            "A visible bar is not confirmation of a voice task. Do not retry.");
        var mutedTask = new GeuttunDeckSkydive(() => observed, _ => { observed = host; return true; });
        Check(await mutedTask.Toggle(() => true, Open, 2) == GeuttunDeckSkydive.CheckStart,
            "A task window without capture cannot confirm voice.");
        var stillListening = new GeuttunDeckSkydive(() => observed, _ => { observed = bar.WithCapture(true); return true; });
        Check(await stillListening.Toggle(() => true, Open, 2) == GeuttunDeckSkydive.CheckStop,
            "A hidden task with an active capture session is still listening.");
        foreach (var accepted in new[] { true, false })
        {
            var denied = new GeuttunDeckSkydive(() => task, _ => accepted);
            Check((await denied.Toggle(() => true, Open, 1)).StartsWith('!'), "Do not report an unconfirmed stop.");
        }
        Check(opened == 2 && activated == 2, "No fallback hotkey on failed stop, no duplicate close.");
        observed = task;
        var readCount = 0;
        var change = new GeuttunDeckSkydive(() => ++readCount == 1 ? task : bar, _ => throw new Exception("Wrong task"));
        Check((await change.Toggle(() => true, Open)).StartsWith('!'), "Never press a different task's control.");
        int reads = 0;
        var unstable = new GeuttunDeckSkydive(() => ++reads == 3 ? closed : task, _ => true);
        Check((await unstable.Toggle(() => true, Open, 3)).StartsWith('!'), "A one-frame disappearance is not a stop.");
        var finished = new GeuttunDeckSkydive(() => observed, _ => { observed = closed; return true; });
        Check((await finished.Toggle(() => true, Open)).StartsWith('✓') && observed == closed, "Task stopped, bar hidden.");
        int changed = 0;
        var replaced = new GeuttunDeckSkydive(() => ++changed <= 2 ? idle : task with { ProcessId = 77 }, _ => true);
        Check(await replaced.Toggle(() => true, Open, 2) == GeuttunDeckSkydive.CheckStart, "A different process cannot confirm launch.");
        Check(WindowsLaunchMonitor.ActivateSkydive(default) == false, "Never activate an unverified host.");
        Console.WriteLine("PASS Skydive taskbar tap, idle, cold start, duplicate, stale key, text-only bar, denied and unconfirmed stop. No real input.");
    }

    private static void SignalPresentationChecks()
    {
        var idle = new SkydiveWindow(SkydiveState.Open, 127, 27);
        var mic = idle.WithCapture(true);
        var task = idle.WithTaskOverlay(145, 27);
        var open = GeuttunDeckLiveFace.Skydive(SkydiveState.Open);
        var listening = GeuttunDeckLiveFace.Skydive(SkydiveState.Listening);
        var work = GeuttunDeckLiveFace.Skydive(SkydiveState.Task);
        var error = GeuttunDeckLiveFace.SkydiveResult(idle, GeuttunDeckSkydive.CheckStart);
        var attention = GeuttunDeckLiveFace.SkydiveResult(mic, GeuttunDeckSkydive.CheckStop);
        Check(!GeuttunDeckLiveFace.SkydiveResult(idle, GeuttunDeckSkydive.Busy).Attention &&
            !GeuttunDeckLiveFace.SkydiveResult(idle, GeuttunDeckSkydive.Changed).Attention,
            "A duplicate or stale tap is not a failed start.");
        Check(error.Attention && error.Text.Contains("확인 필요") && error.Spoken.Contains("마이크") &&
            attention.Attention && attention.Text.Contains("듣는 중") && attention.Spoken.Contains("정지") &&
            GeuttunDeckLiveFace.SkydiveResult(task, GeuttunDeckSkydive.CheckStop).Text.Contains("작업 중"),
            "Failed actions must provide guidance without hiding live status.");
        var both = GeuttunDeckLiveFace.SkydiveResult(task.WithCapture(true), GeuttunDeckSkydive.CheckStart);
        Check(both.Signal == GeuttunSignal.Listening && both.Text == listening.Text && both.AlsoWorking &&
            both.Spoken.Contains("작업") && !both.Attention && !listening.AlsoWorking &&
            GeuttunDeckLiveFace.SkydiveResult(task.WithCapture(true).WithCapture(false), null) == work,
            "Mic must immediately take priority and return to work when capture stops.");
        var closed = new SkydiveWindow(SkydiveState.Closed, 0, 27, 120);
        foreach (var message in new[] { GeuttunDeckSkydive.NotOpened, GeuttunDeckSkydive.MicHidden, GeuttunDeckSkydive.MicIgnored,
            GeuttunDeckSkydive.NeverListens, GeuttunDeckSkydive.AppStuck, GeuttunDeckSkydive.DeckLate, GeuttunDeckSkydive.StartTimeout })
            Check(GeuttunDeckLiveFace.SkydiveResult(closed, message).Attention ==
                    message is not (GeuttunDeckSkydive.MicIgnored or GeuttunDeckSkydive.NeverListens) && // they are about the open bar
                GeuttunDeckLiveFace.SkydiveResult(task, message) == work && GeuttunDeckLiveFace.Resolved(message, mic) &&
                !GeuttunDeckLiveFace.Resolved(message, default), "A start that worked after all clears its warning.");
        Check(GeuttunDeckLiveFace.Resolved(GeuttunDeckSkydive.NotOpened, idle) && GeuttunDeckLiveFace.Resolved(GeuttunDeckSkydive.AppStuck, idle) &&
            !GeuttunDeckLiveFace.Resolved(GeuttunDeckSkydive.MicHidden, idle), "The late bar answers only that it did not open.");
        Check(GeuttunDeckLiveFace.SkydiveResult(idle, GeuttunDeckSkydive.MicHidden) is { Attention: true, Text: "Skydive\n창 확인" } &&
            GeuttunDeckLiveFace.SkydiveResult(idle, GeuttunDeckSkydive.MicIgnored) is { Attention: true, Text: "Skydive\n마이크 확인" } &&
            GeuttunDeckLiveFace.SkydiveResult(idle, GeuttunDeckSkydive.NeverListens) is { Attention: true, Text: "Skydive\n마이크 확인" } &&
            GeuttunDeckLiveFace.SkydiveResult(closed, GeuttunDeckSkydive.AppStuck) is { Attention: true, Text: "Skydive\n앱 멈춤" },
            "The key itself says where to look.");
        // The app has kept its microphone on after a session.
        var left = idle with { MicLeft = true };
        Check(GeuttunDeckLiveFace.SkydiveResult(left, null) is { Attention: true, Text: "Skydive\n마이크 켜짐", Signal: GeuttunSignal.Open } told &&
            told.Spoken.StartsWith(open.Spoken) && told.Spoken.Contains("마이크가 켜져") &&
            GeuttunDeckLiveFace.SkydiveResult(closed with { MicLeft = true }, "").Attention &&
            GeuttunDeckLiveFace.SkydiveResult(task with { MicLeft = true }, null) == work, "Nobody has to press the key to see that.");
        Check(GeuttunDeckLiveFace.SkydiveResult(left, GeuttunDeckSkydive.MicStays) is { Attention: true, Text: "Skydive\n마이크 켜짐" } &&
            GeuttunDeckLiveFace.SkydiveResult(left, GeuttunDeckSkydive.AppStuck) is { Attention: true, Text: "Skydive\n앱 멈춤" } &&
            GeuttunDeckLiveFace.SkydiveResult(default, GeuttunDeckSkydive.MicStays).Attention, "What the press found out about it.");
        foreach (var message in new[] { GeuttunDeckSkydive.MicStays, GeuttunDeckSkydive.AppStuck })
            Check(!GeuttunDeckLiveFace.Resolved(message, left) && !GeuttunDeckLiveFace.Resolved(message, closed with { MicLeft = true }) &&
                GeuttunDeckLiveFace.Resolved(message, new(SkydiveState.Closed)) && GeuttunDeckLiveFace.Resolved(message, idle) &&
                GeuttunDeckLiveFace.Resolved(message, mic), "Until the microphone is off, the app has ended or works again.");
        Check(GeuttunDeckLiveFace.SkydiveResult(mic, GeuttunDeckSkydive.CheckStart) == listening &&
            GeuttunDeckLiveFace.SkydiveResult(task, GeuttunDeckSkydive.CheckStart).Attention &&
            GeuttunDeckLiveFace.SkydiveResult(idle, GeuttunDeckSkydive.CheckStop) == open &&
            GeuttunDeckLiveFace.SkydiveResult(default, GeuttunDeckSkydive.CheckStop).Attention,
            "Late confirmation clears the warning, a missing reading does not.");

        var panel = new System.Windows.Controls.Primitives.UniformGrid
            { Columns = 4, Background = new SolidColorBrush(Color.FromRgb(14, 16, 30)) };
        var poses = new HashSet<ImageSource>();
        var tones = new HashSet<Color>();
        var marks = new HashSet<Geometry>();
        var readings = new[] { open, listening, work, error, GeuttunDeckLiveFace.Skydive(SkydiveState.Closed),
            GeuttunDeckLiveFace.Transition(false), GeuttunDeckLiveFace.Transition(true), both };
        foreach (var reading in readings)
        {
            var box = new Viewbox { Margin = new Thickness(5) };
            var button = new Button();
            var signal = new GeuttunDeckSignal(false, null);
            var face = new GeuttunDeckLiveFace("skydive", button, box, 1, 1, null, signal:signal);
            face.Update(reading);
            var tile = (Border)box.Child;
            var grid = (Grid)tile.Child;
            var art = ((Image)grid.Children[0]).Source;
            var chip = (Border)grid.Children[1];
            var label = (TextBlock)chip.Child;
            var badge = (Border)grid.Children[2];
            Check(AutomationProperties.GetName(button).Contains(reading.Spoken), "Announce the state and any warning.");
            if (panel.Children.Count < 4)
                Check(art != null && poses.Add(art) && tones.Add(((SolidColorBrush)chip.Background).Color) &&
                    badge.Visibility == Visibility.Visible &&
                    marks.Add(((System.Windows.Shapes.Path)badge.Child).Data), "Distinct poses, colours and vector marks.");
            Check(reading.Text.Contains(label.Text), "Title and visual caption agree.");
            Check(((Border)grid.Children[5]).Visibility == (reading.AlsoWorking ? Visibility.Visible : Visibility.Collapsed),
                "Show the secondary work mark only while capture and work coexist.");
            label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Check(label.DesiredSize.Width <= 59 && label.DesiredSize.Height <= chip.Height + 1, "Label fits a key.");
            if (reading.Attention)
            {
                face.Update(open);
                Check(label.Text == "대기" && !AutomationProperties.GetName(button).Contains("확인 필요"),
                    "Do not keep a stale warning when feedback expires.");
                face.Update(reading);
            }
            panel.Children.Add(box);
        }
        var output = Environment.GetEnvironmentVariable("GEUTTUN_SIGNAL_PREVIEW");
        if (string.IsNullOrEmpty(output)) return;
        panel.Measure(new Size(296, 148));
        panel.Arrange(new Rect(0, 0, 296, 148));
        panel.UpdateLayout();
        var preview = new System.Windows.Media.Imaging.RenderTargetBitmap(888, 444, 288, 288, PixelFormats.Pbgra32);
        preview.Render(panel);
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(preview));
        using var file = System.IO.File.Create(output);
        encoder.Save(file);
    }

    private static void FaceChecks()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        try
        {
            SignalPresentationChecks();
            var button = new Button();
            var box = new Viewbox();
            var originalArt = new DrawingImage();
            var signal = new GeuttunDeckSignal(false, originalArt);
            var face = new GeuttunDeckLiveFace("skydive", button, box, 1, 1, null, signal:signal);
            var seen = new HashSet<ImageSource>();
            foreach (var state in Enum.GetValues<SkydiveState>())
            {
                var reading = GeuttunDeckLiveFace.Skydive(state);
                face.Update(reading);
                var grid = (Grid)((Border)box.Child).Child;
                var art = ((Image)grid.Children[0]).Source;
                var prop = ((Image)grid.Children[3]).Source;
                var sticker = ((Image)grid.Children[4]).Source;
                if (state == SkydiveState.Listening)
                    Check(ReferenceEquals(art, QuickLauncherCompanion.Portrait("geuttun-cheer")) &&
                        prop is DrawingImage && sticker == null && ((TextBlock)((Border)grid.Children[1]).Child).Text == "듣는 중",
                        "Listening has a cheerful headset portrait, independent of the saved key icon.");
                else if (state == SkydiveState.Task)
                    Check(ReferenceEquals(art, QuickLauncherCompanion.Portrait("geuttun-basic")) &&
                        prop is DrawingImage && ReferenceEquals(sticker, originalArt),
                        "Work uses the focused laptop portrait with the saved key art.");
                else Check(prop == null && sticker == null, "Idle and transition faces clear status accessories.");
                Check(art != null && seen.Add(art) && AutomationProperties.GetName(button).Contains(reading.Spoken),
                    "Each state needs its own portrait and accessible name.");
            }
            foreach (bool stopping in new[] { false, true })
            {
                var pending = GeuttunDeckLiveFace.Transition(stopping);
                face.Update(pending);
                var label = (TextBlock)((Border)((Grid)((Border)box.Child).Child).Children[1]).Child;
                Check(label.Text == (stopping ? "중지 중" : "시작 중") &&
                    AutomationProperties.GetName(button).Contains(pending.Spoken), "Progress is visible and accessible.");
            }
            static bool Settled(Func<bool> ready)
            {
                var limit = System.Diagnostics.Stopwatch.StartNew();
                while (!ready() && limit.ElapsedMilliseconds < 1500)
                    System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => Thread.Sleep(2),
                        System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                return ready();
            }
            var micSignal = new GeuttunDeckSignal(true, originalArt);
            micSignal.Show(GeuttunSignal.Listening);
            var micGrid = (Grid)((Border)micSignal.Tile).Child;
            Check(((TextBlock)((Border)micGrid.Children[1]).Child).Text == "음성 대기",
                "The mic key separates speech readiness from hardware unmute.");
            micSignal.Show(GeuttunSignal.Open);
            Check(((TextBlock)((Border)micGrid.Children[1]).Child).Text == "마이크만",
                "An unmuted microphone without the voice companion must not claim readiness.");
            int reads = 0;
            using var sampler = new GeuttunDeckLiveSampler(() => true, () => {}, sources: new(() => null, () => null, () => null))
            {
                ReadSkydive = () => { Interlocked.Increment(ref reads); return new(SkydiveState.Open); }
            };
            sampler.Start(false, ["mic"]);
            sampler.SampleNow();
            Check(reads == 0, "No Skydive queries on other pages.");
            sampler.Start(false, ["skydive", "skydive"]);
            Check(SpinWait.SpinUntil(() => Volatile.Read(ref reads) > 0, 1500), "Native query scheduled.");
            Check(reads == 1, "Duplicate keys share a single sample.");
            var capture = new SkydiveWindow(SkydiveState.Listening, 127, 27, TaskDuringCapture: true);
            sampler.RefreshSkydive(capture);
            Check(sampler.ReadingFor("skydive") is { Signal: GeuttunSignal.Listening, AlsoWorking: true } &&
                sampler.SkydiveSnapshot == capture && sampler.SampleInterval.TotalMilliseconds == 125,
                "Confirmed live capture overrides pre-click idle sample and uses the short interval.");
            sampler.RefreshSkydive(null);
            Check(sampler.SkydiveSnapshot == capture, "An unconfirmed press claims nothing new and does not blank the key.");
            Check(Settled(() => sampler.SkydiveSnapshot.State == SkydiveState.Open), "The next reading replaces it without waiting for a tick.");
            sampler.Stop();
            Check(sampler.ReadingFor("skydive")?.Signal == GeuttunSignal.Unknown && sampler.SampleInterval.TotalMilliseconds == 500,
                "Hidden deck clears cached status and cancels rapid polling.");
            long ticks = 10000;
            int audioReads = 0;
            using var quick = new GeuttunDeckLiveSampler(() => true, () => {}, sources: new(() => null, () => null, () => null,
                _ => { audioReads++; return Task.FromResult(GeuttunDeckAudioState.On); }))
            {
                SkydiveClock = () => ticks,
                ReadSkydive = () => capture
            };
            quick.Start(false, ["skydive", "mic"]);
            quick.RefreshSkydive(capture.WithCapture(false));
            Check(quick.ReadingFor("skydive")?.Signal == GeuttunSignal.Active, "No premature mic signal.");
            ticks += 125;
            Check(SpinWait.SpinUntil(() =>
            {
                quick.SampleNow();
                return quick.ReadingFor("skydive") is { Signal: GeuttunSignal.Listening, AlsoWorking: true };
            }, 1500) && audioReads == 1, "Rapid reads update only Skydive, without resampling the PC mic key.");
            ticks += 375;
            quick.SampleNow();
            Check(audioReads == 2, "Regular readings continue every 500ms.");
            ticks += 4500;
            quick.SampleNow();
            Check(quick.SampleInterval.TotalMilliseconds == 500, "Rapid polling expires after five seconds.");
            quick.RefreshSkydive(capture);
            quick.Start(false, ["mic"]);
            Check(quick.SampleInterval.TotalMilliseconds == 500 && quick.SkydiveSnapshot == default,
                "Leaving the page stops rapid polling and clears the hidden key.");
            quick.Stop();
            int blockedReads = 0;
            using var pendingRead = new ManualResetEventSlim();
            using var slow = new GeuttunDeckLiveSampler(() => true, () => { }, sources: new(() => null, () => null, () => null))
            {
                SkydiveClock = () => ticks,
                ReadSkydive = () =>
                {
                    Interlocked.Increment(ref blockedReads);
                    pendingRead.Wait(3500);
                    return capture;
                }
            };
            try
            {
                slow.Start(false, ["skydive"]);
                Check(SpinWait.SpinUntil(() => Volatile.Read(ref blockedReads) == 1, 1500), "Started one read.");
                slow.RefreshSkydive(capture);
                Check(SpinWait.SpinUntil(() => Volatile.Read(ref blockedReads) == 2, 1500), "One fresh read after gesture.");
                ticks += 1499;
                slow.SampleNow();
                Check(slow.SkydiveSnapshot == capture, "Short read delays do not flicker.");
                ticks++;
                slow.SampleNow();
                Check(slow.SkydiveSnapshot == default && blockedReads == 2,
                    "Stalled read cannot arm an old action or spawn a polling backlog.");
            }
            finally { pendingRead.Set(); slow.Stop(); }

            // The deck has just been shown: the state is there with the first reading, and one that Windows
            // cannot answer does not blank it. Only an old state stops counting.
            var answer = new SkydiveWindow(SkydiveState.Open, 100, 32, 17, 100);
            int painted = 0;
            ticks = 50_000;
            using var steady = new GeuttunDeckLiveSampler(() => true, () => painted++, sources: new(() => null, () => null, () => null,
                Skydive: () => answer)) { SkydiveClock = () => ticks };
            steady.Start(false, ["skydive"]);
            Check(steady.SkydiveSnapshot == default && Settled(() => painted > 0) && steady.SkydiveSnapshot == answer,
                "The first reading is painted at once, not half a second later.");
            var known = answer;
            answer = default;
            ticks += 1400;
            steady.RefreshSkydive(null);
            Settled(() => false);
            Check(steady.SkydiveSnapshot == known, "A failed reading is missing, not a new state.");
            ticks += 100;
            Check(steady.SkydiveSnapshot == default && !steady.SkydiveWasWorking, "After a second and a half it no longer counts.");
            steady.RefreshSkydive(known.WithCapture(true));
            ticks += 1500;
            Check(steady.SkydiveSnapshot == default && steady.SkydiveWasWorking, "The session may still be running.");
            ticks += 8500;
            Check(!steady.SkydiveWasWorking, "Ten seconds later a press may start again.");
            // The state turns over right under the finger. The press answers the face of a moment ago.
            var live = known.WithCapture(true);
            void Read(SkydiveWindow state)
            {
                answer = state;
                steady.SampleNow();
                Check(Settled(() => steady.SkydiveSnapshot == state), $"The key shows {state.State}.");
            }
            foreach (var (before, after) in new[] { (live, known), (known, live) })
            {
                Read(before);
                ticks += 1000;
                Check(steady.SkydiveUnderFinger == before, "The face that has been there for a while.");
                Read(after);
                ticks += 249;
                Check(steady.SkydiveSnapshot == after && steady.SkydiveUnderFinger == before, "Nobody can have seen the new face yet.");
                ticks++;
                Check(steady.SkydiveUnderFinger == after, "From here on it counts.");
                ticks += 1500;
                Check(steady.SkydiveUnderFinger == default, "Too old to act on.");
                Read(before);
                Check(steady.SkydiveUnderFinger == before, "Nothing was on the key before this one.");
                ticks += 1000;
                Read(after);
                steady.RefreshSkydive(after);
                Check(steady.SkydiveUnderFinger == after, "The result of the user's own press counts at once.");
                ticks += 5000;
            }
            steady.Stop();
            Console.WriteLine("PASS Skydive character states, accessible labels, read expiry and visible-only shared polling.");
        }
        finally { app.Shutdown(); }
    }
}
