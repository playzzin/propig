using System.Diagnostics;
using ProPig.Habits;

// The Skydive key worked only sometimes. Each cause that was found has its scenario here, followed by thousands
// of random presses with a slow app, missing readings and a busy deck. The real press code runs against
// SkydiveWorld on a virtual clock: no app, no audio, no input, no waiting.
internal static class SkydiveReliabilityChecks
{
    private static readonly SkydiveWindow Unread = default;

    internal static void Run()
    {
        var spent = Stopwatch.StartNew();
        Causes().GetAwaiter().GetResult();
        Stops().GetAwaiter().GetResult();
        Refusals().GetAwaiter().GetResult();
        Transitions().GetAwaiter().GetResult();
        ReachingHand();
        Again().GetAwaiter().GetResult();
        DeviceKeys().GetAwaiter().GetResult();
        Random(RandomPresses).GetAwaiter().GetResult();
        Record();
        Console.WriteLine($"PASS Skydive reliability in {spent.Elapsed.TotalSeconds:F1}s. No real input, audio or app.");
    }

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    private static SkydiveWorld Idle(int seed) => new(seed) { BarAt = 0 };
    private static SkydiveWorld Closed(int seed) => new(seed);
    private static SkydiveWorld Off(int seed) => new(seed) { Resident = false };
    private static SkydiveWorld Live(int seed) => new(seed) { BarAt = 0, WorkFrom = 0 };

    // quick: the app listened, or would have, the first time it was opened. Then nothing is ever sent twice.
    private static void Once(SkydiveWorld world, string trace, bool quick = false)
    {
        Check(world.Harm.Count == 0, $"{trace}: {string.Join(", ", world.Harm)}");
        int rounds = quick ? 1 : 2;
        Check(world.Launches <= 1 && world.Aways <= rounds && world.Opens <= rounds && world.Stops <= 1 && world.Refused <= 3 && world.Escapes <= 4,
            $"{trace}: something was sent too often.");
    }

    // One scenario with many timings. Every press must end the same way.
    private static async Task Each(string name, Func<int, SkydiveWorld> create, Func<SkydiveWorld, Task<string>> press,
        Func<SkydiveWorld, string, bool> expected, int count = 60)
    {
        long longest = 0;
        for (int seed = 0; seed < count; seed++)
        {
            var world = create(seed);
            bool quick = world.Quick;
            long began = world.Now;
            var result = await press(world);
            longest = Math.Max(longest, world.Now - began);
            string trace = $"{name} #{seed}: {result} (launches {world.Launches}, put away {world.Aways}, opens {world.Opens}, stops {world.Stops}, " +
                $"working {world.Working}, after {world.Now - began} ms)";
            Once(world, trace, quick);
            Check(expected(world, result), trace);
        }
        Console.WriteLine($"PASS {name}: {count}/{count}, up to {longest / 1000d:F1}s.");
    }

    // The app begins to listen, after exactly these requests.
    private static Func<SkydiveWorld, string, bool> Starts(int launches, int aways, int opens, int within = 60_000) => (world, result) =>
        result == GeuttunDeckSkydive.Started && world.Working && world.Now - 100_000 <= within &&
        (world.Launches, world.Aways, world.Opens, world.Stops, world.Escapes) == (launches, aways, opens, 0, 0);

    private static Task<string> Press(SkydiveWorld world, SkydiveWindow? face = null) => world.Press(face ?? world.Peek(), world.Controller());

    private static async Task Causes()
    {
        // The two that kept failing: the bar was already open, and the first press after signing in.
        await Each("idle bar already open", Idle, world => Press(world), Starts(0, 1, 1, within: 3000));
        await Each("first start after signing in", seed => { var world = Off(seed); world.LaunchesIn = world.Next(700, 9000);
            world.EntryIn = world.Next(-600, 800); return world; }, world => Press(world), Starts(1, 1, 1, within: 15_000));
        await Each("app in the background", Closed, world => Press(world), Starts(0, 0, 1, within: 1500));
        // On record: closed for hours, opened by a press, and 10 seconds later its microphone was still idle.
        await Each("app that comes up without listening after a long pause", seed => { var world = Closed(seed); world.DeafOpens = 1;
            world.HearsIn = world.Next(50, 2400); return world; }, world => Press(world), Starts(0, 1, 2, within: 9000));
        await Each("idle bar, and the app does not listen when it is opened again", seed => { var world = Idle(seed); world.DeafOpens = 1;
            world.HearsIn = world.Next(50, 2400); return world; }, world => Press(world), Starts(0, 2, 2, within: 10_500));
        await Each("app that does not listen soon after its launch", seed => { var world = Off(seed); world.DeafOpens = 1;
            world.LaunchesIn = world.Next(700, 9000); return world; }, world => Press(world), Starts(1, 2, 2, within: 20_000));
        await Each("app that listens after the launch", seed => { var world = Off(seed); world.LaunchHearsIn = world.Next(0, 1300); return world; },
            world => Press(world), Starts(1, 0, 0));
        await Each("key drawn before the state was known", Idle, world => Press(world, Unread), Starts(0, 1, 1));
        await Each("bar closed under the finger", Closed, world => Press(world, Idle(0).Peek()), Starts(0, 0, 1));
        await Each("bar opened under the finger", Idle, world => Press(world, Closed(0).Peek()), Starts(0, 1, 1));
        await Each("official shortcut pressed at the same time", seed => { var world = Closed(seed); world.HearsIn = world.Next(0, 1300);
            world.OpenByHand(); return world; }, world => Press(world, Closed(0).Peek()),
            (world, result) => result == GeuttunDeckSkydive.AlreadyListening && world.Working && world.Sent == 0);
        await Each("slow opening", seed => { var world = Closed(seed); world.OpensIn = world.Next(200, 12_000);
            world.HearsIn = world.Next(0, 9000); world.ShowsStart = true; return world; }, world => Press(world), Starts(0, 0, 1));
        // The slowest start on record needed 2.5 seconds. It must not be cut off, whatever its microphone looks like.
        await Each("slow to listen", seed => { var world = Closed(seed); world.HearsIn = world.Next(1500, 2900); return world; },
            world => Press(world), Starts(0, 0, 1), count: 400);
        await Each("even slower, and nothing to be seen of it", seed => { var world = Closed(seed); world.HearsIn = world.Next(3200, 9000); return world; },
            world => Press(world), Starts(0, 1, 2));
        await Each("slow bar that takes its time to go", seed => { var world = Idle(seed); world.ClosesIn = world.Next(0, 4000);
            world.OpensIn = world.Next(200, 6000); return world; }, world => Press(world), Starts(0, 1, 1));
        await Each("taskbar entry that passes for the bar", seed => { var world = seed % 2 == 0 ? Idle(seed) : Off(seed);
            world.Mixup = world.Next(50, 700); return world; }, world => Press(world), (world, result) => Starts(world.Launches, 1, 1)(world, result));
        await Each("started again right after a session", seed => { var world = Closed(seed); world.LeftUntil = world.Now + world.Next(300, 20_000); return world; },
            world => Press(world), Starts(0, 0, 1, within: 3000));
        await Each("session that cannot be seen for a moment", seed => new(seed) { WorkFrom = 0, BlinkUntil = 100_000 + seed * 15 },
            world => Press(world, Closed(0).Peek()), (world, result) => result == GeuttunDeckSkydive.AlreadyListening && world.Working && world.Sent == 0);
        await Each("one reading in five missing", seed => { var world = seed % 2 == 0 ? Closed(seed) : Idle(seed); world.Unreadable = .2; return world; },
            world => Press(world), (world, result) => Starts(0, world.Aways, 1)(world, result), count: 400);
        await Each("two seconds without any reading", seed => { var world = seed % 2 == 0 ? Closed(seed) : Idle(seed); long from = world.Now + world.Next(0, 1500);
            world.BlindAt = now => now >= from && now < from + 2000; return world; }, world => Press(world),
            (world, result) => Starts(0, world.Aways, 1)(world, result));
        await Each("deck busy, settings file in use", Idle, world =>
        {
            long until = world.Now + world.Next(200, 2500);
            int asked = 0;
            return world.Press(world.Peek(), world.Controller(), () => world.Now >= until ? true :
                ++asked % 2 == 0 ? world.Answer(late: 1) : throw new IOException());
        }, Starts(0, 1, 1));
        await Each("one answer of the deck in ten too late", seed => (seed % 3) switch { 0 => Idle(seed), 1 => Closed(seed), _ => Off(seed) },
            world => world.Press(world.Peek(), world.Controller(), () => world.Answer(late: .1)),
            (world, result) => Starts(world.Launches, world.Aways, 1)(world, result), count: 600);
        await Each("one answer of the deck in five too late", Idle, world => world.Press(world.Peek(), world.Controller(), () => world.Answer(late: .2)),
            Starts(0, 1, 1), count: 2000);
    }

    private static async Task Stops()
    {
        static bool Stopped(SkydiveWorld world, string result) =>
            result.StartsWith('✓') && !world.Working && world.Launches + world.Aways + world.Opens == 0;

        await Each("stop while listening", Live, world => Press(world), (world, result) => Stopped(world, result) && world.Stops == 1);
        await Each("stop that leaves the bar", seed => { var world = Live(seed); world.BarStays = true; return world; },
            world => Press(world), (world, result) => Stopped(world, result) && world.Stops == 1 && world.Shown);
        await Each("stop with overlays on six monitors", seed => { var world = Live(seed); world.TaskOverlay = true; return world; },
            world => Press(world), (world, result) => Stopped(world, result) && world.Stops == 1);
        await Each("stop with missing readings", seed => { var world = Live(seed); world.TaskOverlay = true; world.Unreadable = .3; return world; },
            world => Press(world), Stopped);
        await Each("stop while the deck is busy", Live, world => world.Press(world.Peek(), world.Controller(), () => throw new TimeoutException()), Stopped);
        await Each("stop refused by the taskbar control", seed => { var world = Live(seed); world.StopRefused = true; return world; },
            world => Press(world), (world, result) => Stopped(world, result) && world.Escapes == 2);
        await Each("stop without effect", seed => { var world = Live(seed); world.StopIgnored = true; return world; },
            world => Press(world), (world, result) => Stopped(world, result) && world.Stops == 1 && world.Escapes == 2);
        await Each("work that ended under the finger", seed => seed % 2 == 0 ? Idle(seed) : Closed(seed), world => Press(world, Live(0).Peek()),
            (world, result) => result == GeuttunDeckSkydive.AlreadyStopped && Stopped(world, result) && world.Sent == 0);
        await Each("stop on a key without a reading", Live, world => Press(world, Unread), (world, result) => Stopped(world, result) && world.Stops == 1);
    }

    // What the key must never do, and the reason it gives.
    private static async Task Refusals()
    {
        static bool Untouched(SkydiveWorld world) => world.Sent == 0 && !world.Working;

        await Each("text in the bar, or a window over it", seed => { var world = Idle(seed); world.Typing = seed % 2 == 0; world.Covered = seed % 2 != 0; return world; },
            world => Press(world), (world, result) => result == GeuttunDeckSkydive.MicHidden && Untouched(world) && world.Shown && world.Now - 100_000 < 6000);
        await Each("text typed after the first start", seed => { var world = Off(seed); world.Typing = true; return world; },
            world => Press(world), (world, result) => result == GeuttunDeckSkydive.MicHidden && world.Aways + world.Opens == 0 && world.Shown);
        await Each("app that never listens", seed => { var world = seed % 2 == 0 ? Closed(seed) : Idle(seed); world.Mute = true; return world; },
            world => Press(world), (world, result) => result == GeuttunDeckSkydive.MicIgnored && world.Opens == 2 && !world.Working &&
                world.Shown && world.Now - 100_000 < 22_000);
        await Each("text typed into a bar that does not listen", seed => { var world = Closed(seed); world.DeafOpens = 1; return world; }, world =>
            world.Press(world.Peek(), world.Controller(), () => { world.Typing = world.Shown && world.Now > world.BarAt + 1000; return true; }),
            (world, result) => result == GeuttunDeckSkydive.CheckStart && world.Opens == 1 && world.Aways == 0 && world.Shown);
        await Each("bar that does not listen, closed by hand", seed => { var world = Closed(seed); world.DeafOpens = 1; return world; }, world =>
            world.Press(world.Peek(), world.Controller(), () => { if (world.Shown && world.BarUntil == long.MaxValue) world.CloseByHand(world.BarAt + 1500); return true; }),
            (world, result) => result == GeuttunDeckSkydive.CheckStart && world.Opens == 1 && world.Aways == 0 && !world.Working && world.Now - 100_000 < 5000);
        // The user sees that nothing listens and clicks the microphone. The bar has to stay until then.
        await Each("microphone clicked by hand while the bar does not listen", seed => { var world = Closed(seed); world.DeafOpens = 1; return world; }, world =>
        {
            int from = world.Next(1200, 2900), click = from + world.Next(300, 2500);
            return world.Press(world.Peek(), world.Controller(), () => { if (world.Opens == 1 && world.Shown) world.ClickByHand(world.BarAt + from, world.BarAt + click); return true; });
        }, (world, result) => result == GeuttunDeckSkydive.Started && world.Working && world.Opens == 1 && world.Aways == 0, count: 400);
        // It was only passing by.
        await Each("pointer that moves over the bar for a moment", seed => { var world = seed % 2 == 0 ? Closed(seed) : Idle(seed); world.DeafOpens = 1; return world; }, world =>
        {
            int from = world.Next(0, 2900), away = from + world.Next(50, 900);
            return world.Press(world.Peek(), world.Controller(), () => { if (world.Opens == 1 && world.Shown) (world.HandFrom, world.HandUntil) = (world.BarAt + from, world.BarAt + away); return true; });
        }, (world, result) => result == GeuttunDeckSkydive.Started && world.Working && world.Opens == 2, count: 400);
        await Each("bar that does not go away", seed => { var world = Idle(seed); world.AwayIgnored = seed % 2 == 0; world.AwayRefused = seed % 2 != 0; return world; },
            world => Press(world), (world, result) => result == GeuttunDeckSkydive.MicIgnored && world.Opens == 0 && world.Now - 100_000 < 9000);
        await Each("app that ends with its bar", seed => { var world = Idle(seed); world.EndsWithBar = true; return world; },
            world => Press(world), (world, result) => result == GeuttunDeckSkydive.NotOpened && world.Opens + world.Launches == 0);
        await Each("app that never opens", seed => { var world = seed % 2 == 0 ? Closed(seed) : Off(seed); world.OpensIn = world.LaunchesIn = 100_000; return world; },
            world => Press(world), (world, result) => result == GeuttunDeckSkydive.NotOpened && !world.Working && world.Opens + world.Launches == 1);
        await Each("Windows refuses to open the app", seed => { var world = seed % 2 == 0 ? Closed(seed) : Off(seed); world.OpenRefused = true; return world; },
            world => Press(world), (world, result) => result == GeuttunDeckSkydive.NotOpened && Untouched(world) && world.Refused == 3);
        await Each("deck that never answers", Idle, world => world.Press(world.Peek(), world.Controller(), () => world.Answer(late: 1)),
            (world, result) => result == GeuttunDeckSkydive.DeckLate && Untouched(world) && world.Now - 100_000 < 9000);
        await Each("no reading at all", seed => { var world = Idle(seed); world.Unreadable = 1; return world; },
            world => Press(world, Idle(0).Peek()), (world, result) => result == GeuttunDeckSkydive.Unavailable && Untouched(world));
        await Each("face lost right after a session", Idle, world => world.Press(Unread, world.Controller(), mayStart: false),
            (world, result) => result == GeuttunDeckSkydive.Changed && Untouched(world));
        await Each("already running", Live, world => Press(world, Idle(0).Peek()),
            (world, result) => result == GeuttunDeckSkydive.AlreadyListening && world.Working && world.Sent == 0);
        // Whoever closes the bar during the press has changed their mind.
        await Each("bar closed by hand during the press", seed => { var world = Idle(seed); world.CloseByHand(world.Now + 60 + seed * 2); return world; },
            world => Press(world), (world, result) => result == GeuttunDeckSkydive.Changed && Untouched(world));
        await Each("bar closed by hand after the launch", seed => { var world = Off(seed); return world; }, world =>
        {
            var key = world.Controller();
            var pressed = world.Press(world.Peek(), key, () => { if (world.Launches == 1) world.CloseByHand(world.BarAt + 700); return true; });
            return pressed;
        }, (world, result) => result == GeuttunDeckSkydive.Changed && world.Aways + world.Opens == 0 && !world.Working && world.Now - 100_000 < 8000);
        // Hiding the deck or changing the key ends the press at any moment, also between putting the bar away and opening.
        await Each("deck hidden during the press", seed => { var world = (seed % 3) switch { 0 => Closed(seed), 1 => Idle(seed), _ => Off(seed) };
            world.HearsIn = 4000; world.HiddenAt = world.Now + world.Next(0, 3000); return world; },
            world => world.Press(world.Peek(), world.Controller(), () => world.Now < world.HiddenAt),
            (world, result) => result.StartsWith('!') && !world.Working && world.Now - 200 < world.HiddenAt, count: 600);
        await Each("deck hidden while the app is opened again", seed => { var world = seed % 2 == 0 ? Closed(seed) : Idle(seed); world.DeafOpens = 1;
            world.HearsIn = 4000; world.HiddenAt = world.Now + world.Next(3000, 8000); return world; },
            world => world.Press(world.Peek(), world.Controller(), () => world.Now < world.HiddenAt),
            (world, result) => result.StartsWith('!') && !world.Working && world.Now - 200 < world.HiddenAt, count: 600);
    }

    // Exact sequences of readings.
    private static async Task Transitions()
    {
        var idle = new SkydiveWindow(SkydiveState.Open, 100, 32, 17, 100);
        var live = idle.WithCapture(true);
        var closed = new SkydiveWindow(SkydiveState.Closed, 0, 32, 17);
        // Another bar, process or taskbar entry takes the place of the one that was about to be put away.
        foreach (var (scenario, changed) in new[] { ("dismissed", closed), ("new process", idle with { ProcessId = 47 }),
            ("new panel", idle with { Handle = 101, Bar = 101 }), ("new taskbar", idle with { Taskbar = 18 }) })
        {
            long now = 0;
            int sent = 0;
            var key = new GeuttunDeckSkydive(() => now < 150 ? idle : changed, _ => { sent++; return true; })
                { Now = () => now, Wait = ms => { now += ms; return Task.CompletedTask; }, MicIdle = _ => true };
            var result = await key.Press(idle, () => true, () => { sent++; return "✓"; }, _ => throw new InvalidOperationException("Unexpected confirmation"));
            Check(sent == 0 && result == GeuttunDeckSkydive.Changed, $"{scenario}: {sent} requests, {result}");
        }
        // The bar is on its way out and the app turns out to work, or is replaced: nothing opens it any more.
        foreach (var (scenario, after) in new[] { ("works for a moment", live), ("replaced", closed with { ProcessId = 47 }) })
        {
            long now = 0, away = -1;
            int opened = 0;
            var key = new GeuttunDeckSkydive(() => away < 0 ? idle : now < away + 100 ? idle : now < away + 160 ? after : closed, w =>
            {
                if (w == idle) away = now; else opened++;
                return true;
            }) { Now = () => now, Wait = ms => { now += ms; return Task.CompletedTask; }, MicIdle = _ => true };
            var result = await key.Press(idle, () => true, () => throw new InvalidOperationException("No launch"), _ => { });
            Check(away >= 0 && opened == 0 && result.StartsWith('!'), $"{scenario} while it closes: {opened} openings, {result}");
            // The same in the second round, after the app has come up without listening.
            now = 0;
            away = -1;
            var round = new GeuttunDeckSkydive(() => opened == 0 ? closed : away < 0 || now < away + 100 ? idle : now < away + 160 ? after : closed, w =>
            {
                if (w == idle) away = now; else opened++;
                return true;
            }) { Now = () => now, Wait = ms => { now += ms; return Task.CompletedTask; }, MicIdle = _ => true };
            result = await round.Press(closed, () => true, () => throw new InvalidOperationException("No launch"), _ => { });
            Check(away >= 3000 && opened == 1 && result.StartsWith('!'), $"{scenario} while it closes again: {opened} openings, {result}");
        }
        // An app that has worked, even for a single reading, is not opened again, however long it is idle afterwards.
        {
            long now = 0, asked = -1;
            int sent = 0;
            var key = new GeuttunDeckSkydive(() => asked < 0 ? closed : now >= asked + 400 && now < asked + 460 ? live : idle,
                _ => { sent++; asked = now; return true; })
                { Now = () => now, Wait = ms => { now += ms; return Task.CompletedTask; }, MicIdle = _ => true };
            var result = await key.Press(closed, () => true, () => throw new InvalidOperationException("No launch"), _ => { });
            Check(sent == 1 && result == GeuttunDeckSkydive.CheckStart && now > 6000, $"worked for a moment after it was opened: {sent} requests, {result}");
        }
        // Two apparently idle samples while the task overlay hands off to Core Audio are not a stop.
        foreach (bool afterRequest in new[] { false, true })
        {
            long now = 0, commanded = -1;
            int stops = 0;
            SkydiveWindow Observe()
            {
                if (commanded >= 0)
                    return !afterRequest || now - commanded < 235 || now - commanded >= 490 ? idle : live;
                return !afterRequest && now < 235 ? idle : live;
            }
            var key = new GeuttunDeckSkydive(Observe, _ => { stops++; commanded = now; return true; })
                { Now = () => now, Wait = ms => { now += ms; return Task.CompletedTask; } };
            var result = await key.Press(live, () => true, () => throw new InvalidOperationException("A stop opened the app"), _ => { });
            Check(result.StartsWith('✓') && stops == 1 && (!afterRequest || now >= commanded + 490),
                $"stop jitter (after request={afterRequest}): {stops} commands, confirmed at {now}ms");
        }
        // Slow Windows queries must not repeatedly reset the quiet interval.
        long clock = 0;
        int samples = 0;
        var slow = new GeuttunDeckSkydive(() => { samples++; clock += 360; return idle; },
            _ => throw new InvalidOperationException("No stop of an idle bar"))
            { Now = () => clock, Wait = ms => { clock += ms; return Task.CompletedTask; } };
        Check(await slow.Press(live, () => true, () => throw new InvalidOperationException("No launch"), _ => { }) ==
            GeuttunDeckSkydive.AlreadyStopped && samples == 3, "Three slow, valid idle samples can confirm a stop.");
        Console.WriteLine("PASS no command after dismissal or replacement, none after a sign of work, no premature stop during a microphone gap.");
    }

    // A hand on its way to the microphone, and a pointer that only happens to lie there.
    private static void ReachingHand()
    {
        long now = 50_000;
        uint rest = 0;
        System.Drawing.Point? at = null;
        var bar = new System.Drawing.Rectangle(100, 100, 285, 81);
        WindowsLaunchMonitor.ReachingHand New() => new(() => at, () => rest, () => now);
        var hand = New();
        bool Over(int x, int y, int later, uint since) { now += later; rest = since; at = new(x, y); return hand.Over(bar); }
        Check(!hand.Over(bar) && !Over(20, 20, 50, 0), "No pointer, or one elsewhere.");
        Check(Over(340, 140, 50, 5) && Over(340, 140, 600, 605), "It has just come to the microphone.");
        Check(!Over(340, 140, 100, 705) && !Over(340, 140, 400, 0), "It rests there, also while the user types somewhere else.");
        Check(Over(338, 140, 100, 0) && !Over(338, 190, 30, 0), "It moves again, and leaves.");
        hand = New();
        Check(!Over(340, 140, 0, 5000), "It has been lying there before the first look.");
        Console.WriteLine("PASS the bar stays while a hand goes to its microphone. A resting pointer does not matter.");
    }

    // A day with the key: start, stop and start again on the same app, beginning before it runs.
    private static async Task Again()
    {
        int presses = 0;
        for (int seed = 0; seed < 200; seed++)
        {
            var world = Off(seed);
            var key = world.Controller();
            for (int round = 0; round < 8; round++)
            {
                world.LaunchesIn = world.Next(500, 8000);
                world.OpensIn = world.Next(100, 1500);
                world.HearsIn = world.Next(50, 1200);
                world.BarStays = world.Next(0, 3) == 0;
                bool working = world.Working;
                world.DeafOpens = world.Next(0, 4) == 0 ? 1 : 0;
                bool quick = world.Quick;
                (world.Launches, world.Aways, world.Opens, world.Stops) = (0, 0, 0, 0);
                var result = await world.Press(world.Peek(), key);
                string trace = $"day #{seed}, press {round + 1}: {result}";
                Once(world, trace, quick);
                Check(result.StartsWith('✓') && world.Working != working, $"{trace}: every press turns it over.");
                presses++;
                world.Spend(world.Next(520, 4000));
                if (!world.Working && world.Next(0, 3) == 0) world.LeftUntil = world.Now + world.Next(0, 20_000);
            }
        }
        Console.WriteLine($"PASS {presses} presses in a row, from an app that is not running: each one starts or stops.");
    }

    // MiraBox and Xeneon drop the helper after 18 seconds without an answer. Whatever the app does, the
    // answer has to be there earlier, and an app of ordinary speed must still be started.
    private static async Task DeviceKeys()
    {
        // Without the time for another round the bar stays, so that its microphone can be pressed by hand.
        await Each("device key, slow launch, and the app does not listen", seed => { var world = Off(seed); world.DeafOpens = 1;
            world.LaunchesIn = world.Next(7200, 8800); return world; },
            world => world.Press(world.Peek(), world.Controller(limits: GeuttunDeckSkydive.DeviceKey)),
            (world, result) => result == GeuttunDeckSkydive.MicIgnored && world.Shown && (world.Aways, world.Opens) == (1, 1));
        long longest = 0;
        int started = 0;
        for (int seed = 0; seed < 900; seed++)
        {
            bool ordinary = seed % 2 == 0;
            var world = (seed % 3) switch { 0 => Closed(seed), 1 => Idle(seed), _ => Off(seed) };
            world.LaunchesIn = world.Next(500, ordinary ? 8000 : 25_000);
            world.OpensIn = world.Next(100, ordinary ? 1500 : 25_000);
            world.HearsIn = world.Next(50, ordinary ? 1000 : 15_000);
            if (!ordinary) world.Unreadable = world.Chance() * .6;
            // After a launch there may be no time left for another round.
            if (world.Resident && world.Next(0, 3) == 0) world.DeafOpens = 1;
            bool quick = world.Quick;
            long began = world.Now;
            var result = await world.Press(world.Peek(), world.Controller(limits: GeuttunDeckSkydive.DeviceKey));
            long took = world.Now - began;
            longest = Math.Max(longest, took);
            Once(world, $"device key #{seed}: {result} after {took} ms", quick);
            Check(took < 17_500, $"device key #{seed}: {result} after {took} ms");
            Check(result.StartsWith('✓') ? world.Working : !ordinary, $"device key #{seed}: {result} after {took} ms");
            if (result.StartsWith('✓')) started++;
        }
        Console.WriteLine($"PASS device keys answer in time: at most {longest / 1000d:F1}s, 450/450 at ordinary speed, {started}/900 in all.");
    }

    private const int RandomPresses = 12_000;

    private static async Task Random(int presses)
    {
        int started = 0, wanted = 0, stopped = 0, running = 0, usual = 0;
        var times = new List<long>();
        var reasons = new Dictionary<string, int>();
        await Task.WhenAll(Enumerable.Range(0, 8).Select(lane => Task.Run(async () =>
        {
            for (int seed = lane; seed < presses; seed += 8)
            {
                var world = new SkydiveWorld(100_000 + seed);
                int kind = world.Next(0, 10);
                bool live = kind >= 7;
                if (kind is >= 3 and < 7) world.Resident = world.Next(0, 3) != 0;
                else world.BarAt = 0;
                if (live) world.WorkFrom = 0;
                else if (world.Next(0, 3) == 0) world.LeftUntil = world.Now + world.Next(0, 20_000);
                world.LaunchesIn = world.Next(300, world.Next(0, 10) == 0 ? 20_000 : 9000);
                world.OpensIn = world.Next(50, world.Next(0, 10) == 0 ? 20_000 : 3000);
                world.HearsIn = world.Next(50, 5000);
                world.ShowsStart = world.Next(0, 2) == 0;
                if (world.Next(0, 5) == 0) world.DeafOpens = 1;
                world.EntryIn = world.Next(-300, 900);
                world.ClosesIn = world.Next(0, 1500);
                world.StopsIn = world.Next(50, 2500);
                world.BarStays = world.Next(0, 3) == 0;
                if (world.Next(0, 3) == 0) world.LaunchHearsIn = world.Next(0, 1300);
                if (world.Next(0, 3) == 0) world.Mixup = world.Next(0, 400);
                world.TaskOverlay = world.Next(0, 2) == 0;
                bool rough = world.Next(0, 4) == 0;
                if (rough)
                {
                    world.Unreadable = world.Chance() * .6;
                    world.Mute = world.Next(0, 6) == 0;
                    world.Typing = world.Next(0, 6) == 0;
                    world.Covered = world.Next(0, 6) == 0;
                    world.AwayIgnored = world.Next(0, 6) == 0;
                    world.EndsWithBar = world.Next(0, 6) == 0;
                    world.StopRefused = world.Next(0, 4) == 0;
                    world.StopIgnored = world.Next(0, 4) == 0;
                }
                // The face can be missing or belong to a moment ago.
                var face = world.Next(0, 8) switch { 0 => Unread, 1 when !live => Closed(0).Peek(), 2 when !live => Idle(0).Peek(), _ => world.Peek() };
                double busy = world.Next(0, 3) != 0 ? 0 : world.Chance() * (rough ? .5 : .1);
                string? line = null;
                bool quick = world.Quick;
                long began = world.Now;
                var result = await world.Press(face, world.Controller(value => line = value), () => world.Answer(busy));
                long took = world.Now - began;
                bool ok = result.StartsWith('✓');
                string trace = $"#{seed} {result} [{line}] launches in {world.LaunchesIn}, opens in {world.OpensIn}";
                Once(world, trace, quick);
                Check(took < 47_000, $"{trace}: the key was blocked for {took} ms.");
                if (live) Check(world.Launches + world.Aways + world.Opens == 0 && (!ok || !world.Working), $"{trace}: a stop started something or claimed too much.");
                else Check(world.Stops + world.Escapes == 0 && (!ok || world.Working), $"{trace}: a start stopped something or claimed too much.");
                Check(line != null && ok == (line.Contains(" ok ") || line.Contains(" already ")), $"{trace}: the record does not match.");
                // Everything a normal day brings: any state of the app, stale faces, an app that needs up to 12 seconds
                // to come up. One press has to be enough every time.
                bool normal = !rough && world.OpensIn <= 12_000 && world.LaunchesIn <= 12_000;
                Check(ok || !normal, $"{trace}: one press was not enough.");
                lock (times)
                {
                    if (normal) usual++;
                    if (live) { running++; if (ok) stopped++; }
                    else { wanted++; if (ok) { started++; times.Add(took); } }
                    if (!ok) reasons[result] = reasons.GetValueOrDefault(result) + 1;
                }
            }
        })));
        times.Sort();
        Console.WriteLine($"PASS {presses} random presses: {usual}/{usual} at the first press under usual conditions; with an app that ignores requests, " +
            $"text in the bar and up to 60% missing readings included, started {started}/{wanted}, stopped {stopped}/{running}. " +
            $"Median start {times[times.Count / 2]} ms. Never a needless request, a session stopped by a start or text thrown away.");
        foreach (var (reason, count) in reasons.OrderByDescending(item => item.Value)) Console.WriteLine($"  {count} x {reason}");
    }

    // The record of the latest presses: limited in size, no more than codes and numbers.
    private static void Record()
    {
        var folder = Directory.CreateTempSubdirectory("skydive-record-");
        try
        {
            var path = Path.Combine(folder.FullName, "nested", "presses.log");
            for (int i = 0; i < 1500; i++) GeuttunSkydiveLog.Append("deck", $"start from=13 ok total={i} launch= away=250 open=1400 unread=0", path);
            var lines = File.ReadAllLines(path);
            Check(new FileInfo(path).Length <= GeuttunSkydiveLog.Limit + 200 && lines.Length > 200 && lines[^1].EndsWith("total=1499 launch= away=250 open=1400 unread=0") &&
                lines.All(line => line.Contains(" deck start from=13 ok total=")), "Keep the latest presses, drop the oldest, tear no line.");
            using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                GeuttunSkydiveLog.Append("deck", "locked", path);
            Check(File.ReadAllLines(path).Length == lines.Length, "A record that cannot be written never disturbs a press.");
        }
        finally { folder.Delete(recursive: true); }
        Console.WriteLine("PASS Skydive press record: size limit and locked file.");
    }
}
