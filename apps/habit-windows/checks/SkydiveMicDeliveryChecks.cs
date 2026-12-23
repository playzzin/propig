using ProPig.Habits;

// Frame sequences seen by one physical key. No desktop input, recording or shared profiles.
internal static class SkydiveMicDeliveryChecks
{
    private static readonly SkydiveWindow Idle = new(SkydiveState.Open, 100, 32, 17, 100);
    private static readonly SkydiveWindow Live = Idle.WithCapture(true);
    private static readonly SkydiveWindow Closed = new(SkydiveState.Closed, 0, 32, 17);
    private static void Require(bool ok, string why)
    {
        if (!ok) throw new InvalidOperationException(why);
    }

    private static void EmptyBarHandoff()
    {
        foreach (var mode in new[] { "ok", "slow", "close refused", "still open", "already working",
            "changed before close", "replaced process", "other taskbar", "unknown", "back again", "cancel",
            "lost foreground", "dialog", "start refused", "uncertain" })
        {
            int ms = 0, closes = 0, starts = 0;
            SkydiveWindow Read() => mode switch
            {
                "already working" => Live,
                "changed before close" => Closed,
                _ when closes == 0 || mode == "still open" || mode == "slow" && ms < 400 => Idle,
                "replaced process" => Closed with { ProcessId = 42 },
                "other taskbar" => Closed with { Taskbar = 100 },
                "unknown" => default,
                "back again" when ms >= 100 => Idle,
                "dialog" when ms >= 100 => Live,
                _ => Closed
            };
            bool? Start(SkydiveWindow w)
            {
                Require(w == Closed && ++starts == 1 && ms >= (mode == "slow" ? 500 : 150), "Only one stable closed host.");
                return mode == "uncertain" ? null : mode != "start refused";
            }
            var result = WindowsLaunchMonitor.DeckMicDelivery.StartFromEmptyBar(Idle,
                () => mode != "cancel" || closes == 0, () => mode != "lost foreground" || closes == 0, Read,
                () => ++closes == 1 && mode != "close refused", Start, delay => ms += delay);
            Require(closes == (mode is "already working" or "changed before close" ? 0 : 1) &&
                starts == (mode is "ok" or "slow" or "start refused" or "uncertain" ? 1 : 0) &&
                (result == MicTap.Sent) == (mode is "ok" or "slow" or "uncertain"),
                $"{mode}: {closes} closes, {starts} starts, {result}");
        }
        Console.WriteLine("PASS empty bar to resident voice, delayed close, 15 hand-off scenarios, no duplicate launch.");
    }

    private static async Task IdleTaskbar()
    {
        // The previous version could deliver a mouse pair while the bar remained
        // idle forever. Model that exact state, and make a second input fatal.
        foreach (string mode in new[] { "idle", "slow", "unchanged", "dismissed", "refused", "switched",
            "covered", "already listening", "newly opened", "stop" })
        {
            long now = 0, voiceAt = long.MaxValue;
            int commands = 0, clicks = 0, toggles = 0;
            var state = mode switch { "newly opened" => Closed, "stop" => Live, _ => Idle };
            string report = "";
            var key = new GeuttunDeckSkydive(
                () => now >= voiceAt || mode == "already listening" && now >= 125 ? Live : state,
                _ => { toggles++; state = Idle; return true; })
            {
                Now = () => now, Wait = ms => { now += ms; return Task.CompletedTask; },
                MicIdle = w => w == Idle, Report = line => report = line
            };
            MicTap Command(SkydiveWindow w, Func<bool> current)
            {
                Require(w == Idle && current(), "Native start requires a current idle bar.");
                if (mode == "covered") return MicTap.NotReady;
                if (mode == "switched") return MicTap.FocusLost;
                Require(++commands == 1, "Do not send another taskbar request.");
                if (mode == "refused") return MicTap.Failed;
                if (mode == "dismissed") state = Closed;
                if (mode is "idle" or "slow") voiceAt = now + (mode == "idle" ? 160 : 9400);
                return MicTap.Sent;
            }
            SkydiveWindow? confirmed = null;
            var message = await key.Press(state, () => true, () => throw new Exception("No relaunch"),
                (_, _) => { clicks++; state = Live; return MicTap.Sent; }, w => confirmed = w, idleCommand: Command);
            bool succeeds = mode is "idle" or "slow" or "already listening" or "newly opened" or "stop";
            Require(message.StartsWith('✓') == succeeds && confirmed.HasValue == succeeds &&
                (!succeeds || confirmed == (mode == "stop" ? Idle : Live)), $"{mode}: {message}");
            Require(commands == (mode is "idle" or "slow" or "unchanged" or "dismissed" or "refused" ? 1 : 0) &&
                toggles == (mode is "stop" or "newly opened" ? 1 : 0) && clicks == (mode == "newly opened" ? 1 : 0),
                $"{mode}: {commands} idle requests, {toggles} toggles, {clicks} pointer events.");
            if (mode is "idle" or "slow" or "unchanged")
                Require(report.Contains("click= idle-command="), "Do not report the native request as a click.");
        }
        Console.WriteLine("PASS idle taskbar start, delay, no response, closing, changed foreground, duplicate prevention and stop.");
    }

    private static async Task DirectPress()
    {
        // Model a surface that consumes a background click for activation or can't see a
        // zero-length press. Run the actual hand-off, pointer loan and one-shot down/up.
        foreach (string mode in new[] { "ready", "late activation", "busy", "denied", "no foreground",
            "lost focus", "no down", "no up", "deaf", "slow mic" })
        {
            long now = 0, activeAt = mode == "ready" ? 0 : long.MaxValue;
            long placed = -1, downAt = -1, hearing = long.MaxValue;
            int focuses = 0, downs = 0, ups = 0, cleanup = 0;
            var origin = new System.Drawing.Point(-1750, 500);
            var cursor = origin;
            var target = SkydiveWorld.Mic;
            var route = new WindowsLaunchMonitor.DeckMicDelivery();
            void Sleep(int ms) => now += ms;
            bool Focused() => now >= activeAt;
            bool Activate()
            {
                focuses++;
                if (mode == "denied") return false;
                if (mode != "no foreground") activeAt = now + (mode == "late activation" ? 135 : 0);
                return true;
            }
            bool Down()
            {
                downs++;
                Require(Focused() && cursor == target && now - placed >= 20, "Only click an active, settled panel.");
                downAt = now;
                return mode != "no down";
            }
            bool Up()
            {
                ups++;
                Require(downAt >= 0 && now - downAt is >= 32 and <= 100, "A distinct release follows a successful down.");
                if (mode == "no up") return false;
                if (mode != "deaf") hearing = now + (mode == "slow mic" ? 9300 : 110);
                return true;
            }
            MicTap Tap(SkydiveWindow w, Func<bool> current)
            {
                var blocked = route.Prepare(current, () => mode == "busy" && now < 850, Focused, Activate, Sleep);
                if (blocked != null) return blocked.Value;
                bool Ready()
                {
                    if (mode == "lost focus") activeAt = long.MaxValue;
                    return Focused();
                }
                var pointer = new WindowsLaunchMonitor.MicPointer(() => cursor, p =>
                    { placed = now; cursor = p; return true; }, () => false, () => 200, Sleep,
                    () => WindowsLaunchMonitor.DeckMicDelivery.Click(Down, Up, Sleep), () => cleanup++);
                return WindowsLaunchMonitor.MicResult(WindowsLaunchMonitor.SingleMicClick(target, pointer, current,
                    readyAtTarget: Ready));
            }
            SkydiveWindow Read() => now >= hearing ? Live : Idle;
            var key = new GeuttunDeckSkydive(Read, _ => throw new Exception("No toggle on an idle bar"))
            {
                Now = () => now, Wait = ms => { Sleep(ms); return Task.CompletedTask; }, MicIdle = _ => Read() == Idle
            };
            SkydiveWindow? confirmed = null;
            string result = await key.Press(Idle, () => true, () => throw new Exception("No second instance"),
                Tap, snapshot => confirmed = snapshot);
            var expected = mode switch
            {
                "denied" or "no foreground" or "lost focus" => GeuttunDeckSkydive.MicFocus,
                "no down" or "no up" => GeuttunDeckSkydive.MicFailed,
                "deaf" => GeuttunDeckSkydive.MicIgnored,
                _ => GeuttunDeckSkydive.Started
            };
            Require(result == expected && cursor == origin && focuses == (mode == "ready" ? 0 : 1), $"{mode}: {result}, focus {focuses}");
            Require(downs == (expected == GeuttunDeckSkydive.MicFocus ? 0 : 1) && ups == (mode == "no down" ? 0 : downs) &&
                cleanup == (mode == "no up" ? 1 : 0), $"{mode}: {downs} down / {ups} up / {cleanup} release-only");
            Require(confirmed == (expected == GeuttunDeckSkydive.Started ? Live : null), $"{mode}: no false success.");
        }
        int lifted = 0;
        try
        {
            WindowsLaunchMonitor.DeckMicDelivery.Click(() => true, () => ++lifted == 1, _ => throw new OperationCanceledException());
        }
        catch (OperationCanceledException) { }
        Require(lifted == 1, "Release even when interrupted.");
        Require(GeuttunDeckLiveFace.SkydiveResult(Idle, GeuttunDeckSkydive.MicFocus) is { Attention: true, Text: "Skydive\n창 확인" } &&
                GeuttunDeckLiveFace.SkydiveResult(Idle, GeuttunDeckSkydive.MicHidden).Text == "Skydive\n마이크 확인" &&
                GeuttunDeckLiveFace.SkydiveResult(Idle, GeuttunDeckSkydive.MicIgnored).Text == "Skydive\n마이크 확인" &&
                !GeuttunDeckLiveFace.SkydiveResult(Live, GeuttunDeckSkydive.MicFocus).Attention,
                "Keep the warning until real capture, then show the real character.");
        Console.WriteLine("PASS deck foreground routing, delayed focus, lost focus, short press, partial delivery, cancellation and late audio.");
    }

    private static void NonActivatingBar()
    {
        // Flags from the floating Windows bar, not a permission or a signal to click.
        const int passive = 0x08000108;
        nint deck = 70, panel = 71, other = 72;
        foreach (var mode in new[] { "deck", "panel", "new app", "same app dialog", "disabled deck",
            "no source", "focus lost on hover", "style change", "covered mic", "held button" })
        {
            var route = new WindowsLaunchMonitor.DeckMicDelivery(mode == "no source" ? 0 : deck);
            nint front = mode switch { "panel" => panel, "new app" or "same app dialog" => other, _ => deck };
            int style = passive, attempts = 0, clicks = 0;
            bool covered = false, held = false;
            bool Routed() => route.Route(panel, style, front, mode != "disabled deck");
            var first = route.Prepare(() => true, () => false, Routed, () => { attempts++; return false; }, _ => { });
            var cursor = new System.Drawing.Point(42, 15);
            var origin = cursor;
            var target = SkydiveWorld.Mic;
            if (first is null)
            {
                bool Place(System.Drawing.Point point)
                {
                    cursor = point;
                    if (point == target)
                    {
                        if (mode == "focus lost on hover") front = other;
                        if (mode == "style change") style &= ~WindowsLaunchMonitor.DeckMicDelivery.NoActivate;
                        covered = mode == "covered mic";
                        held = mode == "held button";
                    }
                    return true;
                }
                bool Ready() => Routed() && !covered;
                var hand = new WindowsLaunchMonitor.MicPointer(() => cursor, Place, () => held, () => 200,
                    _ => { }, () => { clicks++; return 2; }, () => throw new Exception("No partial press"));
                WindowsLaunchMonitor.SingleMicClick(target, hand, Ready, readyAtTarget: Ready);
            }
            bool accepted = mode is "deck" or "panel";
            Require(clicks == (accepted ? 1 : 0) && cursor == origin && (!accepted || attempts == 0),
                $"Passive bar {mode}: {clicks} clicks, {attempts} focus requests.");
        }
        var regular = new WindowsLaunchMonitor.DeckMicDelivery(deck);
        Require(!regular.Route(panel, 0x108, deck, true) && regular.Route(panel, 0x108, panel, false) &&
            !regular.Route(panel, passive, 0, true), "An ordinary window still needs activation.");
        Console.WriteLine("PASS non-activating mic on the original deck, other windows, lost focus, coverage, style and held input.");
    }

    internal static async Task Run()
    {
        NonActivatingBar();
        EmptyBarHandoff();
        await IdleTaskbar();
        await DirectPress();
        var failures = new List<string>();
        foreach (var scenario in new[] { "dismissed", "new process", "new panel", "new taskbar" })
        {
            long now = 0;
            int opened = 0, taps = 0;
            var changed = scenario switch
            {
                "dismissed" => Closed,
                "new process" => Idle with { ProcessId = 47 },
                "new panel" => Idle with { Handle = 101, Bar = 101 },
                _ => Idle with { Taskbar = 18 }
            };
            var key = new GeuttunDeckSkydive(() => now < 150 ? Idle : changed, _ => { opened++; return true; })
                { Now = () => now, Wait = ms => { now += ms; return Task.CompletedTask; } };
            var result = await key.Press(Idle, () => true, () => { opened++; return "✓"; },
                (_, _) => { taps++; return MicTap.Sent; }, _ => throw new Exception("Unexpected confirmation"));
            if (opened + taps != 0 || result != GeuttunDeckSkydive.Changed)
                failures.Add($"{scenario}: {opened} opens, {taps} taps, {result}");
        }

        // Two apparently idle samples while the task overlay hands off to Core Audio are not a stop.
        foreach (bool afterRequest in new[] { false, true })
        {
            long now = 0, commanded = -1;
            int stops = 0;
            SkydiveWindow Observe()
            {
                if (commanded >= 0)
                    return !afterRequest || now - commanded < 235 || now - commanded >= 490 ? Idle : Live;
                return !afterRequest && now < 235 ? Idle : Live;
            }
            var key = new GeuttunDeckSkydive(Observe, _ => { stops++; commanded = now; return true; })
                { Now = () => now, Wait = ms => { now += ms; return Task.CompletedTask; } };
            var result = await key.Press(Live, () => true, () => throw new Exception("Stop opened an app"),
                (_, _) => throw new Exception("Stop clicked a mic"), _ => { });
            if (!result.StartsWith('✓') || stops != 1 || afterRequest && now < commanded + 490)
                failures.Add($"stop jitter (after request={afterRequest}): {stops} commands, confirmed at {now}ms");
        }
        // Slow Windows queries must not repeatedly reset the quiet interval.
        long clock = 0;
        int samples = 0;
        var slow = new GeuttunDeckSkydive(() => { samples++; clock += 360; return Idle; },
            _ => throw new Exception("No stop of an idle bar"))
            { Now = () => clock, Wait = ms => { clock += ms; return Task.CompletedTask; } };
        Require(await slow.Press(Live, () => true, () => throw new Exception("No open"),
            (_, _) => throw new Exception("No click"), _ => { }) == GeuttunDeckSkydive.AlreadyStopped && samples == 3,
            "Three slow, valid idle samples can confirm a stop.");
        Require(failures.Count == 0, string.Join(Environment.NewLine, failures));
        Console.WriteLine("PASS no reopen after dismissal or replacement, no premature stop during a microphone gap.");
    }
}
