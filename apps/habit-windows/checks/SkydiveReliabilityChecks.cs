using System.Diagnostics;
using ProPig.Habits;

// The Skydive key worked only sometimes. Each cause that was found has its scenario here, followed by thousands
// of random presses with a slow app, missing readings and a busy deck. The real press code runs against
// SkydiveWorld on a virtual clock: no app, no audio, no input, no waiting.
internal static partial class SkydiveReliabilityChecks
{
    private static readonly SkydiveWindow Unread = default;

    internal static void Run()
    {
        var spent = Stopwatch.StartNew();
        Reading();
        Microphone();
        Recorded();
        Causes().GetAwaiter().GetResult();
        Stops().GetAwaiter().GetResult();
        Refusals().GetAwaiter().GetResult();
        Transitions().GetAwaiter().GetResult();
        ReachingHand();
        Again().GetAwaiter().GetResult();
        Remembers();
        Silent().GetAwaiter().GetResult();
        Stuck().GetAwaiter().GetResult();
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
    // The bar shows its text field.
    private static SkydiveWorld Editor(SkydiveWorld world)
    {
        world.Editor = true;
        world.Fades = world.Next(0, 1000);
        world.FrameLasts = world.Next(0, 20_000);
        return world;
    }
    private static SkydiveView Early(SkydiveWorld world) => world.Next(0, 2) == 0 ? SkydiveView.None : SkydiveView.Panel;
    // The app has listened before, and its microphone is still on. The key has seen that for a while.
    private static SkydiveWorld Keeps(SkydiveWorld world, int how)
    {
        world.KeepsMic = how;
        world.Heard = true;
        world.MicLag = world.Next(0, 800);
        world.Watch(1600);
        return world;
    }

    // quick: the app listened, or would have, the first time it was opened. Then nothing is ever sent twice.
    private static void Once(SkydiveWorld world, string trace, bool quick = false)
    {
        Check(world.Harm.Count == 0, $"{trace}: {string.Join(", ", world.Harm)}");
        int rounds = quick ? 1 : 2;
        Check(world.Launches <= 1 && world.Aways <= rounds && world.Opens <= rounds && world.Stops <= 1 && world.Refused <= 3 && world.Escapes <= 4,
            $"{trace}: something was sent too often.");
    }

    // The face gets the state that goes with the result, and nothing if there is none.
    private static void Told(SkydiveWorld world, string result, string trace) => Check(result switch
    {
        GeuttunDeckSkydive.Started or GeuttunDeckSkydive.AlreadyListening => world.Confirmed.State == SkydiveState.Listening,
        GeuttunDeckSkydive.AlreadyWorking => world.Confirmed.State == SkydiveState.Task,
        GeuttunDeckSkydive.BarOnly => world.Confirmed.State == SkydiveState.Open,
        GeuttunDeckSkydive.MicStays => world.Confirmed is { State: SkydiveState.Open or SkydiveState.Closed, MicLeft: true },
        _ when result.StartsWith('✓') => world.Confirmed is { State: SkydiveState.Open or SkydiveState.Closed, MicLeft: false },
        _ => world.Confirmed == default
    }, $"{trace}: the face was told {world.Confirmed}.");

    // One scenario with many timings. Every press must end the same way.
    private static async Task Each(string name, Func<int, SkydiveWorld> create, Func<SkydiveWorld, Task<string>> press,
        Func<SkydiveWorld, string, bool> expected, int count = 60)
    {
        long longest = 0;
        for (int seed = 0; seed < count; seed++)
        {
            var world = create(seed);
            bool quick = world.Quick;
            var result = await press(world);
            longest = Math.Max(longest, world.Took);
            string trace = $"{name} #{seed}: {result} (launches {world.Launches}, put away {world.Aways}, opens {world.Opens}, stops {world.Stops}, " +
                $"working {world.Working}, after {world.Took} ms)";
            Once(world, trace, quick);
            Told(world, result, trace);
            Check(expected(world, result), trace);
        }
        Console.WriteLine($"PASS {name}: {count}/{count}, up to {longest / 1000d:F1}s.");
    }

    // The app begins to listen, after exactly these requests.
    private static Func<SkydiveWorld, string, bool> Starts(int launches, int aways, int opens, int within = 60_000) => (world, result) =>
        result == GeuttunDeckSkydive.Started && world.Working && world.Took <= within &&
        (world.Launches, world.Aways, world.Opens, world.Stops, world.Escapes) == (launches, aways, opens, 0, 0);

    private static Task<string> Press(SkydiveWorld world, SkydiveWindow? face = null) => world.Press(face ?? world.Peek(), world.Controller());

    // What the windows of the app mean. The window of a task alone is no work.
    private static void Reading()
    {
        const SkydiveView none = SkydiveView.None, panel = SkydiveView.Panel, field = SkydiveView.Field;
        long now = 50_000;
        var view = none;
        bool? icon = true;
        var closed = new SkydiveWindow(SkydiveState.Closed, 0, 32, 17);
        var bar = new SkydiveWindow(SkydiveState.Open, 100, 32, 17, 100);
        var task = bar.WithTaskOverlay(90, 32).WithCapture(false);
        var live = task.WithCapture(true);
        var other = task with { ProcessId = 47, Taskbar = 18 };
        Check(task.State == SkydiveState.Task && live is { State: SkydiveState.Listening, TaskDuringCapture: true }, "The same windows, idle and listening.");
        var rest = new SkydiveRest(w => { Check(w == task || w == other, "Only the window of a task needs a closer look."); return view; },
            _ => { Check(view == panel, "Only the panel has a microphone to look at."); return icon; }, () => now);
        // The state after so many milliseconds, when the app shows this. mic: its microphone looks idle.
        SkydiveWindow After(int ms, SkydiveView shows, SkydiveWindow? seen = null, bool? mic = true)
        {
            (now, view, icon) = (now + ms, shows, mic);
            return rest.Read(seen == live ? task : seen ?? task, seen == live);
        }

        Check(After(0, none) == task && After(300, panel) == task && After(600, field) == bar && After(3_600_000, field) == bar,
            "It opens. With its text field it is idle, for as long as that is there.");
        Check(After(60, none) == bar && After(1200, none) == bar && After(60, panel) == bar && After(600, field) == bar, "It moves to another screen.");
        Check(After(60, none) == bar && After(1000, none, Unread) == Unread && After(900, none) == bar && After(200, none) == task && After(60_000, none) == task,
            "Work that was asked for in writing. A missing reading changes nothing.");
        Check(After(60, panel) == bar && After(600, field) == bar, "It is over as soon as the panel is back.");
        Check(After(60, none, live) == live && After(60, none) == task && After(60, none, live) == live && After(9000, none) == task && After(60, panel) == bar,
            "A session goes on when it does not listen for a moment, until the panel is back.");
        // Without the text field, the window means that the app is about to listen. That took it up to 8 seconds.
        Check(After(60, none, bar) == bar && After(60, panel) == task && After(8000, panel) == task && After(60, none, live) == live, "About to listen.");
        Check(After(60, none, closed) == closed && After(500_000, none) == task && After(300, panel) == task && After(9900, panel) == task && After(200, panel) == bar &&
            After(60, none) == bar, "Nothing comes of it: an idle bar with a text field that is not recognized.");
        Check(After(60, none, closed) == closed && After(60, panel) == task && After(9900, none) == task && After(60, panel) == task && After(9900, panel) == task, "The time starts again.");
        Check(After(60, field) == bar && After(60, none, other) == other && After(60, panel, other) == other && After(60, none) == task,
            "What was seen of one process says nothing about another one.");
        Check(After(60, field) == bar && After(0, field, task with { Bar = 0 }).State == SkydiveState.Task && After(60, field) == bar, "A task without a bar stays a task.");
        // A session with the text field switched on. The panel stays, and only its microphone looks different.
        Check(After(60, panel, mic: false) == bar && After(1900, panel, mic: false) == bar && After(200, panel, mic: false) == task && After(60_000, panel, mic: false) == task,
            "It works, and does not listen.");
        Check(After(60, panel, live, false) == live && After(60, panel, mic: false) == task && After(60_000, panel, mic: false) == task && After(60, panel, live, false) == live &&
            After(60, panel) == bar && After(600, field) == bar, "It listens now and then, until its microphone looks idle again.");
        Check(After(60, panel, live, false) == live && After(60, panel, mic: null) == task && After(9900, panel, mic: null) == task && After(200, panel, mic: null) == bar,
            "Another window lies over the microphone.");
        Console.WriteLine("PASS an idle bar with its text field is idle. A session, or an app that is about to listen, is not.");
    }

    // The microphone alone is no work either. It stays on after a session.
    private static void Microphone()
    {
        const SkydiveView none = SkydiveView.None, panel = SkydiveView.Panel, field = SkydiveView.Field;
        long now = 50_000;
        var (view, icon) = (none, (bool?)true);
        var closed = new SkydiveWindow(SkydiveState.Closed, 0, 32, 17);
        var bar = new SkydiveWindow(SkydiveState.Open, 100, 32, 17, 100);
        var task = bar.WithTaskOverlay(90, 32);
        var (open, hears, works) = (closed.WithCapture(true), bar.WithCapture(true), task.WithCapture(true));
        SkydiveRest New() => new(_ => view, _ => icon, () => now);
        var rest = New();
        bool left = false; // on for seconds, and no session needs it
        // The state after so many milliseconds with the microphone on.
        SkydiveWindow On(int ms, SkydiveWindow windows, SkydiveView shows = none, bool? mic = false, bool on = true)
        {
            (now, view, icon) = (now + ms, shows, mic);
            var seen = rest.Read(windows, on);
            left = seen.MicLeft;
            return seen with { MicLeft = false };
        }

        Check(On(0, bar, panel, true, on: false) == bar && On(60, bar, panel) == hears && On(60, task) == works && On(90_000, task) == works, "A session starts.");
        Check(On(60, bar, panel, true) == bar && On(3_600_000, bar, panel, true) == bar && On(60, task, field, true) == bar && On(60, bar, panel, null) == bar &&
            On(60_000, bar, panel, null) == bar, "It is over when the microphone looks idle, whatever lies over it later on.");
        Check(On(60, bar) == bar && On(1900, bar) == bar && On(60, bar, panel, true) == bar && On(60, bar, panel) == bar && On(1900, bar, panel) == bar,
            "The bar moves to another screen, and the pointer is on its microphone.");
        Check(On(200, bar, panel) == hears && On(60, bar, panel) == hears, "The next session starts by hand.");
        Check(On(60, bar, panel, true) == bar && On(60, bar, panel) == hears && On(60, bar, panel, true) == bar && On(600, bar, panel, true) == bar && On(60, bar, panel) == bar,
            "One idle look in a session is not enough to doubt it for longer.");
        Check(On(60, closed) == closed && On(60_000, closed) == closed && On(60, bar) == bar && On(1900, bar, panel) == bar && On(200, bar) == hears, "The bar closes and opens again.");
        Check(On(60, closed) == open && On(900, closed) == open && On(200, closed) == closed, "A session that has gone from the screen is over after a second.");
        Check(On(60, closed, on: false) == closed && On(60, bar) == hears, "The microphone was off. When it comes on again, the app listens.");
        Check(On(60, bar, panel, true) == bar && On(600, bar, panel, true) == bar && On(60, bar, panel, true, on: false) == bar && On(60, bar, panel) == hears, "The same with an open bar.");
        Check(On(60, bar with { ProcessId = 47 }) == hears with { ProcessId = 47 }, "Another process.");
        Check(rest.Read(bar, null).State == SkydiveState.Unknown && rest.Read(default, true) == default, "Windows cannot tell.");
        // It normally goes off with the session. The face says so if it does not.
        bool Left(int ms, SkydiveWindow windows, SkydiveView shows = none, bool? mic = false, bool on = true) { On(ms, windows, shows, mic, on); return left; }
        rest = New();
        Check(!Left(0, bar, panel, on: false) && !Left(60, bar, panel) && !Left(90_000, task), "A session needs it.");
        Check(!Left(60, bar, panel, true) && !Left(2900, bar, panel, true) && Left(200, bar, panel, true) && Left(60, task, field, true) && Left(60, bar) && Left(60, bar, panel, null) &&
            Left(60, closed) && Left(3_600_000, closed), "It is over, and three seconds later the microphone is still on.");
        Check(!Left(60, bar, panel, true, on: false) && !Left(60, bar, panel) && !Left(60_000, bar, panel), "It went off. Now a new session needs it.");
        Check(!Left(60, closed) && !Left(1100, closed) && !Left(2900, closed) && Left(200, closed) && !Left(60, closed with { ProcessId = 47 }),
            "The same after the bar has gone, and for one process only.");
        bool Stays() => !Left(60, bar, panel, true) && !Left(2900, bar, panel, true) && Left(200, bar, panel, true);
        rest = New();
        Check(Stays() && On(60, task) != works && On(2100, task) == works && Stays(), "It has not been off, but a session has needed it in between.");
        Check(!Left(60, bar, panel, true, on: false) && Stays() && !Left(60, bar with { ProcessId = 47 }, panel, true), "It was off, or belongs to another process. The time starts again.");
        // The first look of all, as for a single question. Nobody knows what was before.
        SkydiveWindow First(SkydiveWindow windows, SkydiveView shows, bool? mic) { rest = New(); return On(60, windows, shows, mic); }
        Check(First(bar, panel, true) == bar && On(60, bar, panel) == bar && First(task, field, true) == bar, "It is idle.");
        Check(First(task, panel, true) == bar && On(60, task, panel, true) == bar && On(60, task, panel) == bar && !left && On(2900, task, panel, true) == bar && left,
            "The app got stuck before: the window of its last task is still there, too.");
        rest = New();
        Check(On(0, task, panel, true, on: false) == task && On(8000, task, panel, true, on: false) == task && On(60, task) == works, "It is about to listen.");
        Check(First(bar, panel, false) == hears && First(bar, panel, null) == hears && First(task, none, false) == works &&
            First(closed, none, false) == open && On(900, closed) == open && On(200, closed) == closed, "It works, or that cannot be ruled out.");
        // A question from the command line has one look only. It waits for that second, and only then.
        long asked = 0;
        SkydiveWindow Settled(SkydiveWindow windows) { rest = New(); asked = now; (view, icon) = (none, false);
            return GeuttunSkydiveCommand.Settled(() => rest.Read(windows, true), ms => now += ms); }
        Check(Settled(closed) == closed && now - asked is >= 1000 and <= 1500 && Settled(bar) == hears && now == asked && Settled(task) == works && now == asked, "A single question.");
        Console.WriteLine("PASS a microphone that stays on after a session is no session. One that comes on is, at once.");
    }

    // What the installed app 26.1218.6710.0 did on 24 December 2026: closed by two presses of the key, opened twice by hand
    // without listening, one session that began with the text field and went on without it, and its microphone afterwards.
    // That stayed on for an hour and a half until the bar was closed by hand, and also after that. Eleven minutes later a
    // press of a hardware key asked the app to open, and in the 12.5 seconds of that press nothing came of it: see Stuck.
    // In the afternoon another process: a session that ended well, and one that was stopped with a hardware key. Its
    // microphone stayed on as well, and three more presses did not even put the bar away.
    private static void Recorded()
    {
        const SkydiveView none = SkydiveView.None, panel = SkydiveView.Panel, field = SkydiveView.Field;
        var closed = new SkydiveWindow(SkydiveState.Closed, 0, 32, 17);
        var bar = new SkydiveWindow(SkydiveState.Open, 100, 32, 17, 100);
        var task = bar.WithTaskOverlay(90, 32);
        var (later, work) = (bar with { ProcessId = 47 }, task with { ProcessId = 47 });
        long now = 0;
        var (view, icon) = (none, false);
        var rest = new SkydiveRest(_ => view, _ => icon, () => now);
        static long Time(string at) => (long)TimeSpan.Parse(at).TotalMilliseconds;
        // The microphone is on without a session.
        static bool Left(long now) => now >= Time("13:15:07.130") && now < Time("16:04:12.345") || now >= Time("16:27:42.078");
        var record = new (string At, SkydiveWindow Windows, bool On, SkydiveView Shows, bool Mic, int Expected)[]
        {
            ("11:40:00.000", task, false, field, true, 13), ("11:41:18.797", closed, false, none, false, 10),
            ("11:42:44.143", task, false, none, false, 12), ("11:42:44.420", task, false, panel, false, 12), ("11:42:45.076", task, false, field, true, 13),
            ("11:43:06.973", closed, false, none, false, 10),
            ("13:10:23.512", task, false, none, false, 12), ("13:10:23.883", task, false, panel, false, 12), ("13:10:24.348", task, false, field, true, 13),
            ("13:10:52.921", task, false, panel, false, 13), ("13:10:54.037", bar, false, panel, false, 13), ("13:10:55.244", task, false, panel, false, 12),
            ("13:10:56.003", task, true, panel, false, 14), ("13:11:15.948", bar, true, panel, false, 11), ("13:11:26.296", task, true, none, false, 14),
            ("13:15:04.130", bar, true, panel, true, 13), ("14:45:18.839", closed, true, none, false, 10), ("16:04:12.345", default(SkydiveWindow) with { State = SkydiveState.Closed }, false, none, false, 10),
            ("16:17:47.757", work, false, field, true, 13), ("16:17:49.400", work, false, panel, false, 13), ("16:17:51.400", work, false, panel, false, 12),
            ("16:17:52.952", work, true, panel, false, 14), ("16:17:59.675", work, true, none, false, 14), ("16:20:29.474", later, false, panel, false, 13),
            ("16:20:29.750", later, false, panel, true, 13), ("16:20:42.538", later, false, panel, false, 13), ("16:20:43.959", work, false, panel, false, 12),
            ("16:20:44.935", work, true, panel, false, 14), ("16:21:05.098", later, true, panel, false, 11), ("16:21:15.467", work, true, none, false, 14),
            ("16:27:39.078", work, true, panel, true, 13), ("16:34:37.910", work, true, panel, true, 13)
        };
        for (int i = 0; i + 1 < record.Length; i++)
        {
            var (at, windows, on, shows, mic, expected) = record[i];
            (view, icon) = (shows, mic);
            for (now = Time(at); now < Time(record[i + 1].At); now += 500) // like the deck, twice a second
            {
                var seen = rest.Read(windows, on);
                int read = GeuttunSkydiveCommand.Reading(seen);
                Check(read == expected && seen.MicLeft == Left(now), $"Recorded at {at}, {now - Time(at)} ms later: {read}, not {expected}. Microphone left on: {seen.MicLeft}.");
            }
        }
        Console.WriteLine($"PASS the recorded day, {record.Length - 1} steps: idle and working as they were on the screen.");
    }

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
        // On record since the app 26.1218.6710.0: idle for hours with its text field, and every press only closed the bar.
        await Each("idle bar with its text field", seed => Editor(Idle(seed)), world => Press(world), Starts(0, 1, 1, within: 3000));
        await Each("app in the background, with its text field", seed => Editor(Closed(seed)), world => Press(world), Starts(0, 0, 1, within: 1500));
        await Each("first start after signing in, with its text field", seed => { var world = Editor(Off(seed)); world.LaunchesIn = world.Next(700, 9000);
            return world; }, world => Press(world), Starts(1, 1, 1, within: 15_000));
        await Each("text field, right after a session", seed => { var world = Editor(Live(seed)); world.Finished(barStays: seed % 2 == 0); world.Spend(world.Next(1000, 4000)); return world; },
            world => Press(world), (world, result) => Starts(0, world.Aways, 1)(world, result), count: 400);
        await Each("text field, right after a session, and the app does not listen", seed => { var world = Editor(Live(seed)); world.Finished(barStays: seed % 2 == 0);
            world.Spend(world.Next(1000, 4000)); world.DeafOpens = 1; return world; }, world => Press(world), (world, result) => Starts(0, world.Aways, 2)(world, result), count: 400);
        // On record since the same version: the session was over for minutes, the bar was idle, and its microphone was still on.
        foreach (int how in new[] { 1, 2 }) // as long as the bar is there, or for good
        {
            string still = how == 1 ? "until the bar goes" : "for good";
            // Nobody can tell a new session from the start of the app before its bar is complete.
            int late = how == 1 ? 0 : SkydiveRest.Moved + 300;
            await Each($"idle bar, its microphone still on {still}", seed => Keeps(seed % 4 > 1 ? Editor(Idle(seed)) : Idle(seed), how),
                world => Press(world), Starts(0, 1, 1, within: 3000 + late), count: 400);
            await Each($"right after a session, its microphone still on {still}", seed => { var world = Live(seed); if (seed % 4 > 1) Editor(world); else world.Fades = world.Next(0, 1000);
                Keeps(world, how).Finished(barStays: seed % 2 == 0); world.Watch(world.Next(1600, 6000)); return world; },
                world => Press(world), (world, result) => Starts(0, world.Aways, 1)(world, result), count: 1000);
            await Each($"its microphone still on {still}, and the app does not listen when it is opened again", seed => { var world = Keeps(Idle(seed), how);
                if (seed % 4 > 1) Editor(world); world.DeafOpens = 1; world.HearsIn = world.Next(50, 2400); return world; }, world => Press(world), Starts(0, 2, 2, within: 11_500 + late), count: 400);
            await Each($"slow to listen, its microphone still on {still}", seed => { var world = Keeps(seed % 2 == 0 ? Closed(seed) : Idle(seed), how);
                world.HearsIn = world.Next(1500, 2900); world.ShowsStart = seed % 4 > 1; return world; }, world => Press(world),
                (world, result) => { if (world.Foreseen) world.Spend(1000); return Starts(0, world.Aways, 1)(world, result); }, count: 400);
        }
        // The deck is on another screen than the bar, which follows the pointer there while the key is pressed.
        await Each("text field that moves to another screen", seed => { var world = Editor(Idle(seed)); world.Spend(1000); world.Peek(); world.Spend(world.Next(0, 700));
            world.MovesUntil = world.Now + world.Next(100, 1200); return world; }, world => Press(world), Starts(0, 1, 1, within: 6000), count: 400);
        // On record: 0.5 seconds after the press the window of a task, and the microphone 8 seconds after it.
        await Each("window of a task before the app listens", seed => { var world = seed % 2 == 0 ? Closed(seed) : Idle(seed); if (seed % 4 > 1) Editor(world);
            world.Early = Early(world); world.HearsIn = world.Next(600, 8000); return world; },
            world => Press(world), (world, result) => Starts(0, world.Aways, 1)(world, result), count: 400);
        // On record: the microphone came on for 77 ms, and four seconds later the bar was still idle.
        await Each("microphone that goes off again at once", seed => { var world = seed % 2 == 0 ? Closed(seed) : Editor(Closed(seed)); world.DropOpens = 1; return world; },
            world => Press(world), Starts(0, 1, 2, within: 9000), count: 400);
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
        await Each("stop that leaves the bar with its text field", seed => { var world = Editor(Live(seed)); world.BarStays = true; return world; },
            world => Press(world), (world, result) => Stopped(world, result) && world.Stops == 1 && world.Escapes == 0 && world.Shown);
        await Each("stop of a session with the text field", seed => { var world = Editor(Live(seed)); world.PanelStays = true; world.BarStays = seed % 2 == 0; return world; },
            world => Press(world), (world, result) => Stopped(world, result) && world.Stops == 1 && world.Escapes == 0);
        // The microphone goes off with the session, or a moment later.
        await Each("stop, and the microphone goes off late", seed => { var world = Keeps(seed % 4 > 1 ? Editor(Live(seed)) : Live(seed), 3);
            world.MicLag = world.Next(0, 2900); world.PanelStays = seed % 8 > 3; world.BarStays = seed % 3 == 0; return world; },
            world => Press(world), (world, result) => Stopped(world, result) && !world.Hears && world.Stops == 1 && world.Escapes == 0 && world.Took < 4500, count: 400);
        // On record twice, and the app was stuck then. Esc would only reach the program the user works with.
        static bool Left(SkydiveWorld world, string result) => world.Hears ? result == GeuttunDeckSkydive.MicStays && !world.Working : Stopped(world, result);
        await Each("stop, and the microphone stays on", seed => { var world = Keeps(seed % 4 > 1 ? Editor(Live(seed)) : Live(seed), 1 + seed % 2);
            world.PanelStays = seed % 8 > 3; world.BarStays = seed % 3 == 0; return world; },
            world => Press(world), (world, result) => Left(world, result) && world.Hears == (world.KeepsMic == 2 || world.Shown) &&
                (world.Stops, world.Sent) == (1, 1) && world.Took < 5500, count: 400);
        await Each("slow stop, and the microphone stays on for good", seed => { var world = Keeps(Live(seed), 2); world.StopsIn = world.Next(1100, 1900); return world; },
            world => Press(world), (world, result) => world.Hears && Left(world, result) && (world.Stops, world.Sent) == (1, 1) && world.Took < 6500);
        await Each("stop, and the time is up before the microphone is off", seed => { var world = Keeps(Live(seed), 2); world.BarStays = true; return world; },
            world => world.Press(world.Peek(), world.Controller(limits: new(Stop: world.Next(1000, 3000)))),
            (world, result) => world.Hears && Left(world, result) && (world.Stops, world.Sent) == (1, 1) && world.Took < 3200);
        // The key has only just come up. The app is closed, and all it can see is a microphone that is still on.
        await Each("stop, and only the microphone is left", seed => { var world = Closed(seed); (world.KeepsMic, world.Heard) = (2, true); return world; },
            world => Press(world), (world, result) => world.Hears && Left(world, result) && world.Sent == 0 && world.Took < 5500);
        await Each("stop of work that was asked for in writing", seed => { var world = Editor(Live(seed)); world.Typed = true; world.BarStays = seed % 2 == 0; return world; },
            world => Press(world), (world, result) => Stopped(world, result) && world.Stops == 1);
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

        await Each("text in the bar, or a window over it", seed => { var world = seed % 4 > 1 ? Editor(Idle(seed)) : Idle(seed);
            world.Typing = seed % 2 == 0; world.Covered = seed % 2 != 0; return world; },
            world => Press(world), (world, result) => result == GeuttunDeckSkydive.MicHidden && Untouched(world) && world.Shown && world.Took < 6000);
        await Each("text typed after the first start", seed => { var world = Off(seed); world.Typing = true; return world; },
            world => Press(world), (world, result) => result == GeuttunDeckSkydive.MicHidden && world.Aways + world.Opens == 0 && world.Shown);
        await Each("app that never listens", seed => { var world = seed % 2 == 0 ? Closed(seed) : Idle(seed); world.Mute = true; return world; },
            world => Press(world), (world, result) => result == GeuttunDeckSkydive.BarOnly && world.Opens == 2 && !world.Working &&
                world.Shown && world.Remembered == world.Version && world.Took < 22_000);
        // The time is up right after the second opening. Nobody knows yet whether it would have listened.
        await Each("app too slow to know whether it listens", seed => { var world = Off(seed); world.Mute = true; world.LaunchesIn = 8500;
            world.OpensIn = world.Next(13_900, 14_300); return world; }, world => Press(world),
            (world, result) => result == GeuttunDeckSkydive.BarOnly && world.Opens == 2 && world.Shown && world.Remembered == null);
        await Each("text typed into a bar that does not listen", seed => { var world = Closed(seed); world.DeafOpens = 1; return world; }, world =>
            world.Press(world.Peek(), world.Controller(), () => { world.Typing = world.Shown && world.Now > world.BarAt + 1000; return true; }),
            (world, result) => result == GeuttunDeckSkydive.CheckStart && world.Opens == 1 && world.Aways == 0 && world.Shown);
        await Each("bar that does not listen, closed by hand", seed => { var world = Closed(seed); world.DeafOpens = 1; return world; }, world =>
            world.Press(world.Peek(), world.Controller(), () => { if (world.Shown && world.BarUntil == long.MaxValue) world.CloseByHand(world.BarAt + 1500); return true; }),
            (world, result) => result == GeuttunDeckSkydive.CheckStart && world.Opens == 1 && world.Aways == 0 && !world.Working && world.Took < 5000);
        // The user sees that nothing listens and clicks the microphone. The bar has to stay until then. On record, the app
        // needed up to 3.5 seconds from the click until it listened.
        await Each("microphone clicked by hand while the bar does not listen", seed => { var world = Closed(seed); (world.DeafOpens, world.ShowsStart) = (1, true); return world; }, world =>
        {
            int from = world.Next(1200, 2900), click = from + world.Next(300, 2500), listens = world.Next(0, 3500);
            return world.Press(world.Peek(), world.Controller(), () => { if (world.Opens == 1 && world.Shown) world.ClickByHand(world.BarAt + from, world.BarAt + click, listens); return true; });
        }, (world, result) => result == GeuttunDeckSkydive.Started && world.Working && world.Opens == 1 && world.Aways == 0, count: 400);
        // It was only passing by.
        await Each("pointer that moves over the bar for a moment", seed => { var world = seed % 2 == 0 ? Closed(seed) : Idle(seed); world.DeafOpens = 1; return world; }, world =>
        {
            int from = world.Next(0, 2900), away = from + world.Next(50, 900);
            return world.Press(world.Peek(), world.Controller(), () => { if (world.Opens == 1 && world.Shown) (world.HandFrom, world.HandUntil) = (world.BarAt + from, world.BarAt + away); return true; });
        }, (world, result) => result == GeuttunDeckSkydive.Started && world.Working && world.Opens == 2, count: 400);
        await Each("bar that does not go away", seed => { var world = Idle(seed); world.AwayIgnored = seed % 2 == 0; world.AwayRefused = seed % 2 != 0; return world; },
            world => Press(world), (world, result) => result == GeuttunDeckSkydive.MicIgnored && world.Opens == 0 && world.Took < 9000);
        await Each("app that ends with its bar", seed => { var world = Idle(seed); world.EndsWithBar = true; return world; },
            world => Press(world), (world, result) => result == GeuttunDeckSkydive.NotOpened && world.Opens + world.Launches == 0);
        await Each("app that never opens", seed => { var world = seed % 2 == 0 ? Closed(seed) : Off(seed); world.OpensIn = world.LaunchesIn = 100_000; return world; },
            world => Press(world), (world, result) => result == GeuttunDeckSkydive.NotOpened && !world.Working && world.Opens + world.Launches == 1);
        await Each("Windows refuses to open the app", seed => { var world = seed % 2 == 0 ? Closed(seed) : Off(seed); world.OpenRefused = true; return world; },
            world => Press(world), (world, result) => result == GeuttunDeckSkydive.NotOpened && Untouched(world) && world.Refused == 3);
        await Each("deck that never answers", Idle, world => world.Press(world.Peek(), world.Controller(), () => world.Answer(late: 1)),
            (world, result) => result == GeuttunDeckSkydive.DeckLate && Untouched(world) && world.Took < 9000);
        await Each("no reading at all", seed => { var world = Idle(seed); world.Unreadable = 1; return world; },
            world => Press(world, Idle(0).Peek()), (world, result) => result == GeuttunDeckSkydive.Unavailable && Untouched(world));
        await Each("face lost right after a session", Idle, world => world.Press(Unread, world.Controller(), mayStart: false),
            (world, result) => result == GeuttunDeckSkydive.Changed && Untouched(world));
        await Each("already at work that was asked for in writing", seed => { var world = Editor(Live(seed)); world.Typed = true; return world; }, world => Press(world, Idle(0).Peek()),
            (world, result) => result == GeuttunDeckSkydive.AlreadyWorking && world.Working && world.Sent == 0);
        await Each("already at such work with the panel on the screen", seed => { var world = Editor(Idle(seed)); world.Watch(1000); world.WorkFrom = world.Now;
            world.Typed = world.PanelStays = true; return world; }, world => Press(world),
            (world, result) => result == GeuttunDeckSkydive.AlreadyWorking && world.Working && world.Sent == 0);
        // Only the icon tells this work from an idle bar. The press must still not touch it.
        await Each("the same while the bar looks idle", seed => { var world = Editor(Idle(seed)); world.Spend(1000); world.Peek(); world.WorkFrom = world.Now;
            world.Typed = world.FieldStays = true; return world; }, world => Press(world),
            (world, result) => result == GeuttunDeckSkydive.MicHidden && world.Working && world.Sent == 0);
        await Each("text in the bar, or a window over it, and the microphone still on", seed => { var world = Keeps(Editor(Idle(seed)), 1 + seed / 2 % 2); world.Watch(1000);
            world.Typing = seed % 2 == 0; world.Covered = seed % 2 != 0; return world; },
            world => Press(world), (world, result) => result == GeuttunDeckSkydive.MicHidden && Untouched(world) && world.Shown);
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
        }, (world, result) => result == GeuttunDeckSkydive.Changed && world.Aways + world.Opens == 0 && !world.Working && world.Took < 8000);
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
        // Somebody can have stopped an app that listened for longer than a second, even if too few readings came through
        // to confirm it. It is not opened again, however long it is idle afterwards.
        foreach (int heard in new[] { 1050, 1500, 3000 })
        {
            long now = 0, asked = -1;
            int sent = 0, reads = 0;
            var key = new GeuttunDeckSkydive(() => asked < 0 ? closed : now < asked + 400 || now >= asked + 400 + heard ? idle : ++reads % 2 == 0 ? live : default,
                _ => { sent++; asked = now; return true; })
                { Now = () => now, Wait = ms => { now += ms; return Task.CompletedTask; }, MicIdle = _ => true };
            var result = await key.Press(closed, () => true, () => throw new InvalidOperationException("No launch"), _ => { });
            Check(sent == 1 && reads > 4 && result == GeuttunDeckSkydive.CheckStart && now > 6000, $"listened for {heard} ms after it was opened: {sent} requests, {result}");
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
        // It has ended with its microphone still on, and a second later the user starts the next session by hand. Neither the
        // command nor Esc may stop that one.
        {
            long now = 0, commanded = -1;
            int sent = 0;
            var key = new GeuttunDeckSkydive(() => commanded < 0 || now >= commanded + 1300 ? live : idle, _ => { sent++; commanded = now; return true; }, () => { sent++; return true; })
                { Now = () => now, Wait = ms => { now += ms; return Task.CompletedTask; }, MicLeft = _ => true };
            var result = await key.Press(live, () => true, () => throw new InvalidOperationException("A stop opened the app"), _ => { });
            Check(result == GeuttunDeckSkydive.CheckStop && sent == 1 && now < 2000, $"a new session right after the stop: {sent} requests, {result}, after {now} ms");
        }
        // Slow Windows queries must not repeatedly reset the quiet interval.
        long clock = 0;
        int samples = 0;
        var slow = new GeuttunDeckSkydive(() => { samples++; clock += 360; return idle; },
            _ => throw new InvalidOperationException("No stop of an idle bar"))
            { Now = () => clock, Wait = ms => { clock += ms; return Task.CompletedTask; } };
        Check(await slow.Press(live, () => true, () => throw new InvalidOperationException("No launch"), _ => { }) ==
            GeuttunDeckSkydive.AlreadyStopped && samples == 3, "Three slow, valid idle samples can confirm a stop.");
        Console.WriteLine("PASS no command after dismissal or replacement, none after a session that may have been stopped or into the next one, no premature stop during a microphone gap.");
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
            (world.KeepsMic, world.MicLag) = (seed % 4, world.Next(0, seed % 4 == 3 ? 2900 : 800));
            var key = world.Controller();
            for (int round = 0; round < 8; round++)
            {
                world.LaunchesIn = world.Next(500, 8000);
                world.OpensIn = world.Next(100, 1500);
                world.HearsIn = world.Next(50, 1200);
                world.BarStays = world.Next(0, 3) == 0;
                // Switching the text field on and off moves nothing else.
                if (round == 0 || world.Next(0, 4) == 0) (world.Editor, world.Fades, world.FrameLasts) = (world.Next(0, 2) == 0, world.Next(0, 1000), world.Next(0, 20_000));
                world.Early = world.Next(0, 3) == 0 ? Early(world) : null;
                if (!world.Working) world.PanelStays = world.Editor && world.Next(0, 2) == 0;
                bool working = world.Working;
                world.DeafOpens = world.Next(0, 4) == 0 ? 1 : 0;
                world.DropOpens = world.DeafOpens == 0 && world.Next(0, 6) == 0 ? 1 : 0;
                bool quick = world.Quick;
                (world.Launches, world.Aways, world.Opens, world.Stops) = (0, 0, 0, 0);
                var result = await world.Press(world.Peek(), key);
                string trace = $"day #{seed}, press {round + 1}: {result}";
                Once(world, trace, quick);
                Told(world, result, trace);
                Check((working && world.Hears ? result == GeuttunDeckSkydive.MicStays : result.StartsWith('✓')) &&
                    (world.Working || world.Foreseen) != working, $"{trace}: every press turns it over.");
                presses++;
                world.Watch(world.Foreseen ? 10_000 : world.Next(520, 4000));
                if (!world.Working && world.Next(0, 3) == 0) world.LeftUntil = world.Now + world.Next(0, 20_000);
            }
        }
        Console.WriteLine($"PASS {presses} presses in a row, from an app that is not running: each one starts or stops, and says so if the microphone stays on.");
    }

    // An app that never listens by itself, like 26.1218.6710.0. The first press tries everything, and the keys remember the
    // version. After that a press opens the bar once and says what is left to do, and an open bar it leaves alone.
    private static async Task Silent()
    {
        const string only = GeuttunDeckSkydive.BarOnly, hint = GeuttunDeckSkydive.NeverListens, started = GeuttunDeckSkydive.Started;
        long longest = 0, told = 0;
        for (int seed = 0; seed < 600; seed++)
        {
            var world = seed % 2 == 0 ? Closed(seed) : Editor(Idle(seed));
            world.Mute = true;
            // The deck and a hardware key are two programs with one memory.
            GeuttunDeckSkydive[] keys = [world.Controller(), world.Controller(limits: GeuttunDeckSkydive.DeviceKey)];
            async Task<long> Press(string expected, int aways, int opens, int within, string why, Func<bool>? current = null, int launches = 0)
            {
                world.Spend(world.Next(600, 5000));
                (world.Aways, world.Opens, world.Launches) = (0, 0, 0);
                long began = world.Now;
                var result = await world.Press(world.Peek(), keys[world.Next(0, 2)], current);
                long took = world.Now - began;
                Check(result == expected && (world.Launches, world.Aways, world.Opens) == (launches, aways, opens) && world.Harm.Count == 0 && took < within &&
                    world.Stops == 0 && world.Working == (expected == started), $"silent app #{seed}, {why}: {result} after {took} ms, put away {world.Aways}, " +
                    $"opens {world.Opens}, remembered {world.Remembered}. {string.Join(", ", world.Harm)}");
                return took;
            }
            void Gone() { world.CloseByHand(world.WorkUntil = world.Now); world.Watch(1600); }
            bool open = world.Shown;
            await Press(only, open ? 2 : 1, 2, 22_000, "first press");
            Check(world.Remembered == world.Version, "The version is remembered.");
            told = Math.Max(told, await Press(hint, 0, 0, 1000, "its bar is open"));
            Gone();
            longest = Math.Max(longest, await Press(only, 0, 1, 5000, "closed"));
            told = Math.Max(told, await Press(hint, 0, 0, 1000, "open again"));
            string silent = world.Version;
            switch (seed / 2 % 6)
            {
                case 0: // Listens again, for example after another setting.
                    world.Mute = false;
                    Gone();
                    await Press(started, 0, 1, 1500, "it listens again");
                    Check(world.Remembered == null, "It is forgotten.");
                    Gone();
                    world.DeafOpens = 1;
                    await Press(started, 1, 2, 10_000, "one failure later on");
                    break;
                case 1: // An update that listens. The bar is open, and one round shows it.
                    (world.Version, world.Mute) = ("newer", false);
                    await Press(started, 1, 1, 3000, "an update that listens");
                    Check(world.Remembered == null, "The old version is forgotten.");
                    break;
                case 2: // One that does not either.
                    world.Version = "newer";
                    longest = Math.Max(longest, await Press(only, 1, 1, 6500, "an update that does not listen"));
                    Check(world.Remembered == "newer", "The new version is remembered.");
                    await Press(hint, 0, 0, 1000, "the update, its bar open");
                    break;
                case 3: // Not running, as after signing in.
                    (world.Resident, world.Pid, world.LaunchesIn) = (false, world.Pid + 1, world.Next(700, 6000));
                    Gone();
                    await Press(only, 0, 0, 9500, "a new process", launches: 1);
                    Check(world.Remembered == silent, "Still remembered.");
                    break;
                case 4: // The user clicks the microphone while the press still looks. That is no reason to forget the version.
                    Gone();
                    world.ShowsStart = true;
                    int from = world.Next(500, 1500), click = from + world.Next(300, 1300), listens = world.Next(0, 3500);
                    await Press(started, 0, 1, 7500, "a click on the microphone", () =>
                    {
                        if (world.Opens == 1 && world.Shown) world.ClickByHand(world.BarAt + from, world.BarAt + click, listens);
                        return true;
                    });
                    Check(world.Remembered == silent, "The user has started it.");
                    break;
                default: // Text in the bar, or a window over it, is said first.
                    (world.Typing, world.Covered) = (seed % 4 < 2, seed % 4 >= 2);
                    await Press(GeuttunDeckSkydive.MicHidden, 0, 0, 6000, "text in the bar, or a window over it");
                    break;
            }
        }
        Console.WriteLine($"PASS app that never listens by itself: everything is tried once. After that a press opens its bar once and says so after {longest / 1000d:F1}s " +
            $"at most, or {told / 1000d:F1}s if it was open. An update, or an app that listens again, is noticed.");
    }

    // The deck and the hardware keys share a small file. Without one the version is known that did not listen here.
    private static void Remembers()
    {
        var folder = Directory.CreateTempSubdirectory("skydive-memory-");
        try
        {
            var path = Path.Combine(folder.FullName, "nested", "silent.txt");
            string? installed = "app_2";
            int saved = 0;
            GeuttunSkydiveMemory New() => new(_ => installed, () => GeuttunSkydiveMemory.Load(path), value => { saved++; GeuttunSkydiveMemory.Save(value, path); });
            var (deck, device, app) = (New(), New(), new SkydiveWindow(SkydiveState.Open, 100, 32, 17, 100));
            Check(!File.Exists(path) && deck.Silent(app) == false && GeuttunSkydiveMemory.Load(path) == GeuttunSkydiveMemory.First, "Another version than the first one.");
            installed = GeuttunSkydiveMemory.First;
            Check(deck.Silent(app) == true, "That did not listen here.");
            deck.Learn(app, silent: true);
            Check(saved == 0 && !File.Exists(path), "Nothing new.");
            deck.Learn(app, silent: false);
            Check(saved == 1 && File.ReadAllText(path) == "" && deck.Silent(app) == null && device.Silent(app) == null, "It listened. All keys know it, and it stays forgotten.");
            deck.Learn(app, silent: false);
            Check(saved == 1, "Nothing is written while it goes on like that.");
            installed = "app_3";
            device.Learn(app, silent: true);
            Check(saved == 2 && File.ReadAllText(path) == "app_3" && deck.Silent(app) == true, "One key learns it for all.");
            device.Learn(app, silent: true);
            installed = "app_4";
            Check(saved == 2 && deck.Silent(app) == false, "An update.");
            installed = null;
            deck.Learn(app, silent: true);
            Check(saved == 2 && deck.Silent(app) == false, "Windows does not name the version.");
            File.WriteAllText(path, " app_3\r\n");
            installed = "app_3";
            Check(deck.Silent(app) == true, "Edited by hand.");
            using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                Check(deck.Silent(app) == null, "Locked.");
                installed = "app_4";
                deck.Learn(app, silent: true);
            }
            Check(File.ReadAllText(path).Trim() == "app_3", "A memory that cannot be written never disturbs a press.");
            File.WriteAllText(path, new string('x', 5000));
            Check(deck.Silent(app) == null, "Not our file.");
            Check(WindowsLaunchMonitor.SkydiveVersion(0) == null && WindowsLaunchMonitor.SkydiveVersion((uint)Environment.ProcessId) == null, "This program has no package.");
        }
        finally { folder.Delete(recursive: true); }
        Console.WriteLine("PASS the version that does not listen by itself: one file for all keys, an update, a locked and a foreign file.");
    }

    // On record: closed, the microphone of a session still on that had ended more than an hour before, and nothing came of
    // the request to open it. The shortcut of the app itself did not open it either. In another process the bar was still
    // there after the session, and three requests did not put it away. The key says so early, but only of an app that
    // cannot just be slow, and every press asks it again, once: it may be well by then.
    private static async Task Stuck()
    {
        const string stuck = GeuttunDeckSkydive.AppStuck, late = GeuttunDeckSkydive.NotOpened, started = GeuttunDeckSkydive.Started;
        var (deck, device) = (new GeuttunDeckSkydive.PressLimits(), GeuttunDeckSkydive.DeviceKey);
        // Its microphone is still on.
        static SkydiveWorld Left(SkydiveWorld world, bool ignores = false)
        {
            world.IgnoresOpens = ignores;
            return Keeps(world, 2);
        }
        // Not busy while it opens, so that nothing but the time tells it from a stuck one.
        static SkydiveWorld Slow(SkydiveWorld world)
        {
            (world.IgnoresOpens, world.OpensIn, world.FreeFor) = (false, world.Next(6000, 10_000), 100_000);
            return world;
        }
        foreach (var (limits, on) in new[] { (deck, "deck"), (device, "device key") })
        {
            Task<string> Press(SkydiveWorld world) => world.Press(world.Peek(), world.Controller(limits: limits));
            await Each($"{on}: stuck app, its microphone still on", seed => Left(Closed(seed), ignores: true), Press,
                (world, result) => result == stuck && world.Took is > 5000 and < 7000 && (world.Opens, world.Sent) == (1, 1), count: 400);
            await Each($"{on}: app that is stuck once its bar is put away", seed => Left(Idle(seed), ignores: true), Press,
                (world, result) => result == stuck && world.Took < 9000 && (world.Aways, world.Opens, world.Sent) == (1, 1, 2), count: 400);
            await Each($"{on}: stuck app whose bar stays, its microphone still on", seed => { var world = Keeps(seed % 4 > 1 ? Editor(Idle(seed)) : Idle(seed), 1 + seed % 2);
                world.AwayIgnored = world.IgnoresOpens = true; world.Remembered = (seed % 3) switch { 0 => null, 1 => world.Version, _ => "older" }; return world; }, Press,
                (world, result) => result == stuck && world.Took < 4000 && (world.Aways, world.Sent) == (1, 1) && world.Shown, count: 600);
            // The microphone is on just the same, but the app is only slow.
            await Each($"{on}: bar that goes late, its microphone still on", seed => { var world = Keeps(seed % 4 > 1 ? Editor(Idle(seed)) : Idle(seed), 1 + seed % 2);
                world.Hangs = seed % 3 != 0; world.ClosesIn = world.Hangs ? world.Next(1000, 3500) : world.Next(500, 1900); return world; }, Press, Starts(0, 1, 1), count: 600);
            await Each($"{on}: app that is busy until its bar is there", seed => { var world = Left(Closed(seed)); world.OpensIn = world.Next(5000, 10_000);
                world.FreeFor = world.Next(0, 400); return world; }, world =>
            {
                double busy = world.Next(0, 2) * .3;
                return world.Press(world.Peek(), world.Controller(limits: limits), () => world.Answer(busy));
            }, Starts(0, 0, 1), count: 2000);
            await Each($"{on}: app that is not busy while it opens", seed => { var world = Left(Closed(seed)); world.OpensIn = world.Next(1000, 4500);
                world.FreeFor = 100_000; return world; }, Press, Starts(0, 0, 1), count: 400);
            await Each($"{on}: slow app whose taskbar entry reacts", seed => { var world = Slow(Left(Closed(seed))); world.Mixup = world.Next(100, 700);
                return world; }, Press, Starts(0, 0, 1), count: 400);
            await Each($"{on}: slow app, its microphone off", seed => Slow(Closed(seed)), Press, Starts(0, 0, 1), count: 400);
            // That window may be waiting for the user.
            await Each($"{on}: app that shows a window nobody here knows", seed => { var world = Left(Closed(seed), ignores: true); world.LeftUntil = long.MaxValue;
                return world; }, Press, (world, result) => result == late && world.Took >= limits.Open && world.Sent == 1);
        }
        await Each("deck: app that is that slow twice in one press", seed => { var world = Left(Closed(seed)); world.OpensIn = world.Next(4900, 5500);
            world.FreeFor = world.Next(100, 400); world.DeafOpens = 1; return world; }, world => Press(world), Starts(0, 1, 2), count: 400);
        // Without the microphone, it has to ignore one request first. The key remembers that for this process alone, and
        // only until it shows something again.
        for (int seed = 0; seed < 500; seed++)
        {
            int story = seed / 2 % 5;
            var world = Closed(seed);
            var limits = seed % 2 == 0 ? deck : device;
            string? line = null;
            var key = world.Controller(value => line = value, limits);
            async Task Press(string expected, string why)
            {
                world.Watch(world.Next(1600, 5000));
                world.Opens = 0;
                var result = await world.Press(world.Peek(), key);
                bool right = expected == stuck ? world.Took is > 5000 and < 7000 && line!.Contains(" app-stuck ")
                    : expected == started || world.Took >= limits.Open && line!.Contains(" not-opened ");
                Check(right && result == expected && world.Opens == 1 && world.Launches + world.Aways + world.Stops + world.Escapes + world.Harm.Count == 0,
                    $"stuck app #{seed}, {why}: {result} after {world.Took} ms, {world.Opens} openings, {line}. {string.Join(", ", world.Harm)}");
                if (world.Working) world.CloseByHand(world.WorkUntil = world.Now);
            }
            if (story == 4)
            {
                // It hangs. Nobody knows what it would have done with the request.
                world.OpensIn = 100_000;
                await Press(late, "it hangs");
                Slow(world);
                await Press(started, "slow after that");
                continue;
            }
            world.IgnoresOpens = true;
            await Press(late, "first press");
            await Press(stuck, "second press");
            await Press(stuck, "third press");
            Slow(world);
            if (story == 0) world.Pid++;
            else if (story == 1) world.FreeFor = world.Next(0, 400);
            else if (story == 2)
            {
                world.OpensIn = world.Next(100, 2000);
                await Press(started, "it opens again");
                Slow(world);
            }
            else
            {
                // Opened by its own shortcut, and stopped with the key.
                world.OpenByHand();
                world.Watch(1600);
                Check((await world.Press(world.Peek(), key)).StartsWith('✓') && !world.Working && world.Stops == 1, $"stuck app #{seed}: {line}");
                world.Stops = 0;
            }
            await Press(started, new[] { "a new process", "it is busy", "slow later on", "slow after a stop" }[story]);
        }
        // Whole days with an app that gets stuck now and then. known: this process has ignored a request and shown nothing since.
        int presses = 0, told = 0;
        for (int seed = 0; seed < 200; seed++)
        {
            var world = Closed(seed);
            world.KeepsMic = seed % 3;
            var key = world.Controller(limits: seed % 2 == 0 ? deck : device);
            bool known = false;
            for (int round = 0; round < 12; round++, presses++)
            {
                if (!world.Shown && world.Next(0, 4) == 0) (world.Pid, world.Heard, known) = (world.Pid + 1, false, false);
                world.IgnoresOpens = world.Next(0, 3) == 0;
                world.AwayIgnored = world.Next(0, 4) == 0;
                world.OpensIn = world.Next(100, 10_000);
                world.FreeFor = world.OpensIn > 4500 ? world.Next(0, 400) : world.Next(0, 2) * 100_000;
                world.BarStays = world.Next(0, 3) == 0;
                world.Watch(world.Next(1600, 4000));
                bool working = world.Working, shown = world.Shown, stays = !working && shown && world.AwayIgnored, on = world.Hears;
                bool suspect = world.KeepsMic == 2 && world.Heard || known && !shown;
                (world.Aways, world.Opens, world.Stops) = (0, 0, 0);
                var result = await world.Press(world.Peek(), key);
                bool right = working ? !world.Working && (world.Hears ? result == GeuttunDeckSkydive.MicStays : result.StartsWith('✓')) :
                    result == (stays ? on ? stuck : GeuttunDeckSkydive.MicIgnored : !world.IgnoresOpens ? started : suspect ? stuck : late);
                Check(right && (world.Aways, world.Opens, world.Stops) == (working ? (0, 0, 1) : stays ? (1, 0, 0) : (shown ? 1 : 0, 1, 0)) &&
                    world.Launches + world.Escapes + world.Harm.Count == 0, $"day with a stuck app #{seed}, press {round + 1}: {result} after {world.Took} ms, " +
                    $"suspect {suspect}, put away {world.Aways}, opens {world.Opens}, stops {world.Stops}. {string.Join(", ", world.Harm)}");
                known = !working && !stays && world.IgnoresOpens;
                if (result == stuck) told++;
            }
        }
        // Nobody knows whether the request has arrived at all.
        long now = 0;
        int sent = 0;
        var closed = new SkydiveWindow(SkydiveState.Closed, 0, 32, 17);
        var unsure = new GeuttunDeckSkydive(() => closed, _ => { sent++; return null; })
            { Now = () => now, Wait = ms => { now += ms; return Task.CompletedTask; }, MicLeft = _ => true, Answers = _ => true };
        Check(await unsure.Press(closed, () => true, () => throw new InvalidOperationException("No launch"), _ => { }) == late && sent == 1 &&
            now >= deck.Open, "A request that may not have arrived.");
        Console.WriteLine($"PASS stuck app: named {told} times in {presses} presses in a row, after one request each, and never while it is slow, busy, new or well again.");
    }

    // MiraBox and Xeneon drop the helper after 18 seconds without an answer. Whatever the app does, the
    // answer has to be there earlier, and an app of ordinary speed must still be started.
    private static async Task DeviceKeys()
    {
        // Without the time for another round the bar stays, so that its microphone can be pressed by hand.
        await Each("device key, slow launch, and the app does not listen", seed => { var world = Off(seed); world.DeafOpens = 1;
            world.LaunchesIn = world.Next(7200, 8800); return world; },
            world => world.Press(world.Peek(), world.Controller(limits: GeuttunDeckSkydive.DeviceKey)),
            (world, result) => result == GeuttunDeckSkydive.BarOnly && world.Shown && (world.Aways, world.Opens) == (1, 1) && world.Remembered == null);
        await Each("device key, and the app is only about to listen when the time is up", seed => { var world = Closed(seed); world.OpensIn = world.Next(7000, 10_000);
            world.Early = Early(world); world.HearsIn = 100_000; return world; },
            world => world.Press(world.Peek(), world.Controller(limits: GeuttunDeckSkydive.DeviceKey)),
            (world, result) => result == GeuttunDeckSkydive.CheckStart && world is { Shown: true, Working: false, Opens: 1, Aways: 0, Remembered: null });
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
            if (world.Resident && world.Next(0, 2) == 0) Keeps(world, world.Next(1, 3));
            bool quick = world.Quick;
            long began = world.Now;
            var result = await world.Press(world.Peek(), world.Controller(limits: GeuttunDeckSkydive.DeviceKey));
            long took = world.Now - began;
            longest = Math.Max(longest, took);
            Once(world, $"device key #{seed}: {result} after {took} ms", quick);
            Check(took < 17_500, $"device key #{seed}: {result} after {took} ms");
            bool ok = result.StartsWith('✓') && result != GeuttunDeckSkydive.BarOnly;
            Check(ok ? world.Working : !ordinary, $"device key #{seed}: {result} after {took} ms");
            if (ok) started++;
        }
        Console.WriteLine($"PASS device keys answer in time: at most {longest / 1000d:F1}s, 450/450 at ordinary speed, {started}/900 in all.");
    }

    private const int RandomPresses = 12_000;

    private static async Task Random(int presses)
    {
        int started = 0, wanted = 0, stopped = 0, running = 0, usual = 0, told = 0;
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
                world.FreeFor = world.OpensIn > 4500 ? world.Next(0, 400) : world.Next(0, 3) == 0 ? 100_000 : 0;
                world.BarStays = world.Next(0, 3) == 0;
                if (world.Next(0, 3) == 0) world.LaunchHearsIn = world.Next(0, 1300);
                if (world.Next(0, 3) == 0) world.Mixup = world.Next(0, 400);
                world.TaskOverlay = world.Next(0, 2) == 0;
                if (world.Next(0, 2) == 0) Editor(world);
                if (world.Next(0, 3) == 0) world.Early = Early(world);
                if (world.Resident && world.Next(0, 3) == 0)
                {
                    Keeps(world, world.Next(1, 4));
                    if (world.KeepsMic == 3) world.MicLag = world.Next(0, 5000);
                }
                // What the keys know of this version, or of the one before it.
                world.Remembered = world.Next(0, 4) switch { 0 => world.Version, 1 => "older", _ => null };
                if (live) (world.Typed, world.PanelStays) = (world.Next(0, 3) == 0, world.Editor && world.Next(0, 2) == 0);
                else if (world.DeafOpens == 0 && world.Next(0, 6) == 0) world.DropOpens = 1; // a press opens the app twice at most
                if (!live && world.Now < world.LeftUntil)
                {
                    // What a session leaves stays for 20 seconds. The reader of the key saw it end, and so does its face.
                    bool shown = world.Shown;
                    int ago = 20_000 - (int)(world.LeftUntil - world.Now);
                    world.FrameLasts = 20_000;
                    world.LeftUntil = world.Now + 20_000;
                    if (world.Resident) world.Finished(barStays: shown);
                    world.Watch(Math.Max(world.KeepsMic > 0 ? 1600 : world.Fades, ago));
                }
                bool rough = world.Next(0, 4) == 0;
                if (rough)
                {
                    world.Unreadable = world.Chance() * .6;
                    world.Mute = world.Next(0, 6) == 0;
                    // Text needs a field, and next to a microphone that is on only the field tells it from a session.
                    world.Typing = world.Next(0, 6) == 0 && (world.KeepsMic == 0 || world.Editor);
                    world.Covered = world.Next(0, 6) == 0;
                    world.AwayIgnored = world.Next(0, 6) == 0;
                    world.IgnoresOpens = world.Next(0, 6) == 0;
                    world.EndsWithBar = world.Next(0, 6) == 0;
                    world.StopRefused = world.Next(0, 4) == 0;
                    world.StopIgnored = world.Next(0, 4) == 0;
                }
                // The face can be missing or belong to a moment ago.
                var latest = world.Peek();
                var face = world.Next(0, 8) switch { 0 => Unread, 1 when !live => Closed(0).Peek(), 2 when !live => Idle(0).Peek(), _ => latest };
                if (world.Next(0, 4) == 0) world.MovesUntil = world.Now + world.Next(0, 1200);
                double busy = world.Next(0, 3) != 0 ? 0 : world.Chance() * (rough ? .5 : .1);
                string? line = null;
                bool quick = world.Quick;
                var known = world.Remembered;
                // A press has no time for a second round if each opening takes 12 seconds. And behind a busy deck nobody can
                // tell whether the microphone went off at once or was stopped.
                bool normal = !rough && world.LaunchesIn <= 12_000 && world.OpensIn <= (live || quick ? 12_000 : 8000) &&
                    (world.DropOpens == 0 || busy == 0);
                long began = world.Now;
                var result = await world.Press(face, world.Controller(value => line = value), () => world.Answer(busy));
                long took = world.Now - began;
                bool only = result == GeuttunDeckSkydive.BarOnly, ok = result.StartsWith('✓') && !only;
                string trace = $"#{seed} {result} [{line}] launches in {world.LaunchesIn}, opens in {world.OpensIn}, remembered {world.Remembered}";
                Once(world, trace, quick);
                Told(world, result, trace);
                Check(took < 47_000, $"{trace}: the key was blocked for {took} ms.");
                // Only the icon tells such work from an idle bar. After ten seconds behind another window it reads as idle.
                bool unseen = world is { Covered: true, Typed: true, PanelStays: true } && took >= SkydiveRest.Alone;
                if (live) Check(world.Launches + world.Aways + world.Opens == 0 && (!ok || unseen || !world.Working && !world.Hears), $"{trace}: a stop started something or claimed too much.");
                else Check(world.Stops + world.Escapes == 0 && (!ok || world.Working || world.Foreseen), $"{trace}: a start stopped something or claimed too much.");
                Check(result != GeuttunDeckSkydive.AppStuck || world is { IgnoresOpens: true, Opens: 1 } or { AwayIgnored: true, Aways: 1, KeepsMic: > 0 },
                    $"{trace}: the app is not stuck.");
                Check(result != GeuttunDeckSkydive.MicStays || world is { Hears: true, Working: false }, $"{trace}: its microphone is off.");
                // The bar is there for the user, and only an app that did not listen in time is remembered.
                bool hinted = only || result == GeuttunDeckSkydive.NeverListens;
                Check(!hinted || !live && world is { Shown: true, Working: false }, $"{trace}: there is no bar to click on.");
                Check(known == world.Remembered || (world.Remembered == null ? ok : only && world.Remembered == world.Version), $"{trace}: nothing to learn from this.");
                Check(line != null && ok == (line.Contains(" ok ") || line.Contains(" already ")), $"{trace}: the record does not match.");
                // Everything a normal day brings: any state of the app, stale faces, an app that needs up to 12 seconds
                // to come up. One press has to be enough every time. If a version is known that did not listen, it is not
                // kept waiting for more than it would do.
                Check(ok || !normal || known != null && hinted || live && result == GeuttunDeckSkydive.MicStays, $"{trace}: one press was not enough.");
                lock (times)
                {
                    if (normal) usual++;
                    if (normal && !ok) told++;
                    if (live) { running++; if (ok) stopped++; }
                    else { wanted++; if (ok) { started++; times.Add(took); } }
                    if (!ok) reasons[result] = reasons.GetValueOrDefault(result) + 1;
                }
            }
        })));
        times.Sort();
        Console.WriteLine($"PASS {presses} random presses: {usual}/{usual} right at the first press under usual conditions, {told} of them with a word about the microphone; with an app that ignores requests, " +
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
