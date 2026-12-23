using System.Diagnostics;
using ProPig.Habits;

// The Skydive key worked only sometimes. Each cause that was found has its scenario here, followed by thousands
// of random presses with a moving mouse, a slow app, missing readings and a busy deck. The real press and click
// code runs against SkydiveWorld on a virtual clock: no app, no audio, no input, no waiting.
internal static class SkydiveReliabilityChecks
{
    private static readonly SkydiveWindow Unread = default;

    internal static void Run()
    {
        var spent = Stopwatch.StartNew();
        SkydiveMicDeliveryChecks.Run().GetAwaiter().GetResult();
        Causes().GetAwaiter().GetResult();
        Stops().GetAwaiter().GetResult();
        Refusals().GetAwaiter().GetResult();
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
    private static SkydiveWorld Live(int seed) => new(seed) { BarAt = 0, WorkFrom = 0 };

    // One scenario with many hands and timings. Every press must end the same way.
    private static async Task Each(string name, Func<int, SkydiveWorld> create, Func<SkydiveWorld, Task<string>> press,
        Func<SkydiveWorld, string, bool> expected, int count = 60)
    {
        long longest = 0;
        for (int seed = 0; seed < count; seed++)
        {
            var world = create(seed);
            long began = world.Now;
            var result = await press(world);
            longest = Math.Max(longest, world.Now - began);
            Check(world.Harm.Count == 0, $"{name} #{seed}: {string.Join(", ", world.Harm)}");
            Check(world.Clicks <= 1 && world.Opens <= 1, $"{name} #{seed}: {world.Clicks} clicks and {world.Opens} openings for one press.");
            Check(expected(world, result), $"{name} #{seed}: {result} (clicks {world.Clicks}, opens {world.Opens}, stops {world.Stops}, " +
                $"working {world.Working}, after {world.Now - began} ms)");
        }
        Console.WriteLine($"PASS {name}: {count}/{count}, up to {longest / 1000d:F1}s.");
    }

    private static async Task Causes()
    {
        static bool Started(SkydiveWorld world, string result) => result == GeuttunDeckSkydive.Started && world.Working;
        static bool OneClick(SkydiveWorld world, string result) => Started(world, result) && world.Clicks == 1;
        static Task<string> Press(SkydiveWorld world, SkydiveWindow? face = null) => world.Press(face ?? world.Peek(), world.Controller());

        await Each("mouse still moving after the press", seed => { var world = Idle(seed); world.PressedWithMouse(); return world; },
            world => Press(world), (world, result) => OneClick(world, result) && Back(world));
        await Each("key drawn before the state was known", Idle, world => Press(world, Unread), OneClick);
        await Each("bar closed under the finger", Closed, world => Press(world, Idle(0).Peek()), OneClick);
        await Each("bar opened under the finger", Idle, world => Press(world, Closed(0).Peek()), OneClick);
        await Each("slow opening and animation", seed => { var world = Closed(seed); world.OpensIn = world.Next(200, 12_000);
            world.Animation = world.Next(0, 1200); world.PressedWithMouse(); return world; }, world => Press(world), OneClick);
        await Each("cold start without a resident app", seed => { var world = Closed(seed); world.Resident = false;
            world.OpensIn = world.Next(1500, 9000); return world; }, world => Press(world), OneClick);
        await Each("started again right after a session", seed => { var world = Closed(seed); world.LeftUntil = world.Now + world.Next(300, 20_000);
            world.PressedWithMouse(); return world; }, world => Press(world), (world, result) => OneClick(world, result) && world.Now - 100_000 < 6000);
        await Each("session that cannot be seen for a moment", seed => new(seed) { WorkFrom = 0, BlinkUntil = 100_000 + seed * 15 },
            world => Press(world, Closed(0).Peek()), (world, result) => result == GeuttunDeckSkydive.AlreadyListening && world.Working && world.Opens + world.Clicks + world.Stops == 0);
        await Each("app that starts listening by itself", seed => { var world = Closed(seed); world.SelfStartsIn = world.Next(0, 500); return world; },
            world => Press(world), (world, result) => Started(world, result) && world.Clicks == 0);
        await Each("late capture after the click", seed => { var world = Idle(seed); world.HearsIn = world.Next(300, 9000); return world; },
            world => Press(world), OneClick);
        await Each("one reading in five missing", seed => { var world = Closed(seed); world.Unreadable = .2; world.PressedWithMouse(); return world; },
            world => Press(world), OneClick);
        await Each("two seconds without any reading", seed => { var world = Idle(seed); long from = world.Now + world.Next(0, 200);
            world.BlindAt = now => now >= from && now < from + 2000; return world; }, world => Press(world), OneClick);
        await Each("deck busy, settings file in use", Idle, world =>
        {
            long until = world.Now + world.Next(200, 2500);
            int asked = 0;
            return world.Press(world.Peek(), world.Controller(), () => world.Now >= until ? true :
                ++asked % 2 == 0 ? world.Answer(late: 1) : throw new System.IO.IOException());
        }, OneClick);
        await Each("one answer of the deck in ten too late", seed => { var world = seed % 2 == 0 ? Idle(seed) : Closed(seed); world.PressedWithMouse(); return world; },
            world => world.Press(world.Peek(), world.Controller(), () => world.Answer(late: .1)), OneClick, count: 400);
        await Each("one answer of the deck in five too late", Idle, world => world.Press(world.Peek(), world.Controller(), () => world.Answer(late: .2)), OneClick, count: 2000);
        await Each("mouse button held for a moment", seed => { var world = Idle(seed); world.Holds.Add((world.Now, world.Now + world.Next(300, 3000))); return world; },
            world => Press(world), OneClick);
        await Each("mouse that never rests", seed =>
        {
            var world = Idle(seed);
            for (long at = world.Now; at < world.Now + 30_000; at += 20) world.Moves.Add((at, at + 20, world.Next(-6, 7), world.Next(-6, 7)));
            return world;
        }, world => Press(world), (world, result) => OneClick(world, result) && Back(world));
    }

    // The pointer is where the hand would have taken it without the click.
    private static bool Back(SkydiveWorld world) =>
        Math.Abs(world.Pointer().X - world.Expected().X) <= 3 && Math.Abs(world.Pointer().Y - world.Expected().Y) <= 3;

    private static async Task Stops()
    {
        static bool Stopped(SkydiveWorld world, string result) =>
            result.StartsWith('✓') && !world.Working && world.Clicks == 0 && world.Opens == 0;
        static Task<string> Press(SkydiveWorld world, SkydiveWindow? face = null) => world.Press(face ?? world.Peek(), world.Controller());

        await Each("stop while listening", Live, world => Press(world), (world, result) => Stopped(world, result) && world.Stops == 1);
        await Each("stop with overlays on six monitors", seed => { var world = Live(seed); world.TaskOverlay = true; return world; },
            world => Press(world), (world, result) => Stopped(world, result) && world.Stops == 1);
        await Each("stop with missing readings", seed => { var world = Live(seed); world.TaskOverlay = true; world.Unreadable = .3; return world; },
            world => Press(world), Stopped);
        await Each("stop while the deck is busy", Live, world => world.Press(world.Peek(), world.Controller(), () => throw new TimeoutException()), Stopped);
        await Each("stop refused by the taskbar control", seed => { var world = Live(seed); world.StopRefused = true; return world; },
            world => Press(world), (world, result) => Stopped(world, result) && world.Escapes == 2);
        await Each("stop without effect", seed => { var world = Live(seed); world.StopIgnored = true; return world; },
            world => Press(world), (world, result) => Stopped(world, result) && world.Stops == 1 && world.Escapes == 2);
        await Each("work that ended under the finger", Idle, world => Press(world, Live(0).Peek()),
            (world, result) => result == GeuttunDeckSkydive.AlreadyStopped && Stopped(world, result) && world.Stops + world.Escapes == 0);
        await Each("stop on a key without a reading", Live, world => Press(world, Unread), (world, result) => Stopped(world, result) && world.Stops == 1);
    }

    // What the key must never do, and the reason it gives.
    private static async Task Refusals()
    {
        static bool Untouched(SkydiveWorld world) => world.Clicks == 0 && !world.Working;
        static Task<string> Press(SkydiveWorld world, SkydiveWindow? face = null) => world.Press(face ?? world.Peek(), world.Controller());

        await Each("microphone behind another window", seed => { var world = Idle(seed); world.CoveredMic = true; return world; },
            world => Press(world), (world, result) => result == GeuttunDeckSkydive.MicHidden && Untouched(world));
        await Each("button held all the time", seed => { var world = Idle(seed); world.Holds.Add((0, long.MaxValue)); return world; },
            world => Press(world), (world, result) => result == GeuttunDeckSkydive.MicInUse && Untouched(world));
        await Each("app that never opens", seed => { var world = Closed(seed); world.OpensIn = 100_000; return world; },
            world => Press(world), (world, result) => result == GeuttunDeckSkydive.NotOpened && Untouched(world));
        await Each("Windows refuses to open the app", seed => { var world = Closed(seed); world.OpenRefused = true; world.Resident = seed % 2 == 0; return world; },
            world => Press(world), (world, result) => result == GeuttunDeckSkydive.NotOpened && Untouched(world) && world.Opens == 0 && world.Refused == 3);
        await Each("deck that never answers", Idle, world => world.Press(world.Peek(), world.Controller(), () => world.Answer(late: 1)),
            (world, result) => result == GeuttunDeckSkydive.DeckLate && Untouched(world) && world.Now - 100_000 < 9000);
        await Each("app that ignores the click", seed => { var world = Idle(seed); world.Deaf = true; return world; },
            world => Press(world), (world, result) => result == GeuttunDeckSkydive.MicIgnored && world.Clicks == 1);
        await Each("no reading at all", seed => { var world = Idle(seed); world.Unreadable = 1; return world; },
            world => Press(world, Idle(0).Peek()), (world, result) => result == GeuttunDeckSkydive.Unavailable && Untouched(world) && world.Opens == 0);
        await Each("face lost right after a session", Idle, world => world.Press(Unread, world.Controller(), mayStart: false),
            (world, result) => result == GeuttunDeckSkydive.Changed && Untouched(world));
        await Each("already running", Live, world => Press(world, Idle(0).Peek()),
            (world, result) => result == GeuttunDeckSkydive.AlreadyListening && world.Working && world.Stops + world.Clicks == 0);
        // Hiding the deck or changing the key ends the press at any moment, also with the pointer already on the microphone.
        await Each("deck hidden during the press", seed => { var world = Closed(seed); world.OpensIn = 600; world.PressedWithMouse();
            world.HiddenAt = world.Now + world.Next(0, 1800); return world; },
            world => world.Press(world.Peek(), world.Controller(), () => world.Now < world.HiddenAt),
            (world, result) => result.StartsWith('!') && world.Now - 200 < world.HiddenAt, count: 200);
    }

    // MiraBox and Xeneon drop the helper after 18 seconds without an answer. Whatever the app does, the
    // answer has to be there earlier, and an app of ordinary speed must still be started.
    private static async Task DeviceKeys()
    {
        long longest = 0;
        int started = 0;
        for (int seed = 0; seed < 600; seed++)
        {
            var world = Closed(seed);
            bool ordinary = seed % 3 == 0;
            world.Resident = seed % 2 == 0;
            world.OpensIn = world.Next(200, ordinary ? 8000 : 25_000);
            world.HearsIn = world.Next(200, ordinary ? 4000 : 15_000);
            if (!ordinary) world.Unreadable = world.Chance() * .6;
            world.PressedWithMouse();
            long began = world.Now;
            var result = await world.Press(world.Peek(), world.Controller(limits: GeuttunDeckSkydive.DeviceKey));
            long took = world.Now - began;
            longest = Math.Max(longest, took);
            Check(took < 17_500 && world.Harm.Count == 0 && world.Clicks <= 1 && world.Opens <= 1,
                $"device key #{seed}: {result} after {took} ms, {world.Clicks} clicks, {world.Opens} openings {string.Join(", ", world.Harm)}");
            Check(result.StartsWith('✓') ? world.Working : !ordinary, $"device key #{seed}: {result} after {took} ms");
            if (result.StartsWith('✓')) started++;
        }
        Console.WriteLine($"PASS device keys answer in time: at most {longest / 1000d:F1}s, 200/200 at ordinary speed, {started}/600 in all.");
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
                if (kind is >= 3 and < 7) { world.Resident = world.Next(0, 4) != 0; world.OpensIn = world.Next(100, world.Next(0, 10) == 0 ? 20_000 : 4000); }
                else world.BarAt = 0;
                if (live) world.WorkFrom = 0;
                else if (world.Next(0, 3) == 0) world.LeftUntil = world.Now + world.Next(0, 20_000);
                world.Animation = world.Next(0, 900);
                world.HearsIn = world.Next(200, 5000);
                world.StopsIn = world.Next(50, 2500);
                if (world.Next(0, 3) == 0) world.SelfStartsIn = world.Next(0, 1500);
                world.TaskOverlay = world.Next(0, 2) == 0;
                bool rough = world.Next(0, 4) == 0;
                if (rough)
                {
                    world.Unreadable = world.Chance() * .6;
                    world.Deaf = world.Next(0, 6) == 0;
                    world.CoveredMic = world.Next(0, 6) == 0;
                    world.StopRefused = world.Next(0, 4) == 0;
                    world.StopIgnored = world.Next(0, 4) == 0;
                }
                if (world.Next(0, 4) != 0) world.PressedWithMouse();
                int held = world.Next(0, 6) == 0 ? world.Next(800, 6000) : 0;
                if (held > 0) world.Holds.Add((world.Now + world.Next(0, 800), world.Now + held));
                // The face can be missing or belong to a moment ago.
                var face = world.Next(0, 8) switch { 0 => Unread, 1 when !live => Closed(0).Peek(), 2 when !live => Idle(0).Peek(), _ => world.Peek() };
                double busy = world.Next(0, 3) != 0 ? 0 : world.Chance() * (rough ? .5 : .1);
                string? line = null;
                long began = world.Now;
                var result = await world.Press(face, world.Controller(value => line = value),
                    () => world.Answer(busy));
                long took = world.Now - began;
                bool ok = result.StartsWith('✓');
                string trace = $"#{seed} {result} [{line}] opens in {world.OpensIn}, held {held}";
                Check(world.Harm.Count == 0, $"{trace}: {string.Join(", ", world.Harm)}");
                Check(world.Clicks <= 1 && world.Opens <= 1 && world.Stops <= 1 && world.Refused <= 3 && world.Escapes <= 4, $"{trace}: something was sent twice.");
                Check(Back(world), $"{trace}: the pointer was not given back.");
                Check(took < 45_000, $"{trace}: the key was blocked for {took} ms.");
                if (live) Check(world.Clicks + world.Opens == 0 && (!ok || !world.Working), $"{trace}: a stop started something or claimed too much.");
                else Check(world.Stops + world.Escapes == 0 && (!ok || world.Working), $"{trace}: a start stopped something or claimed too much.");
                Check(line != null && ok == (line.Contains(" ok ") || line.Contains(" already ")), $"{trace}: the record does not match.");
                // Everything a normal day brings: any hand, stale faces, an app that needs up to 12 seconds to
                // open, a button held for up to 3 seconds. One press has to be enough every time.
                bool normal = !rough && world.OpensIn <= 12_000 && held <= 3000;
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
        Console.WriteLine($"PASS {presses} random presses: {usual}/{usual} at the first press under usual conditions; with a deaf or covered app, " +
            $"refused requests and up to 60% missing readings included, started {started}/{wanted}, stopped {stopped}/{running}. " +
            $"Median start {times[times.Count / 2]} ms. Never two clicks, no click on a session, beside the microphone or with a button held.");
        foreach (var (reason, count) in reasons.OrderByDescending(item => item.Value)) Console.WriteLine($"  {count} x {reason}");
    }

    // The record of the latest presses: limited in size, no more than codes and numbers.
    private static void Record()
    {
        var folder = Directory.CreateTempSubdirectory("skydive-record-");
        try
        {
            var path = Path.Combine(folder.FullName, "nested", "presses.log");
            for (int i = 0; i < 1500; i++) GeuttunSkydiveLog.Append("deck", $"start from=13 ok total={i} open= click=250 unread=0", path);
            var lines = File.ReadAllLines(path);
            Check(new FileInfo(path).Length <= GeuttunSkydiveLog.Limit + 200 && lines.Length > 200 && lines[^1].EndsWith("total=1499 open= click=250 unread=0") &&
                lines.All(line => line.Contains(" deck start from=13 ok total=")), "Keep the latest presses, drop the oldest, tear no line.");
            using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                GeuttunSkydiveLog.Append("deck", "locked", path);
            Check(File.ReadAllLines(path).Length == lines.Length, "A record that cannot be written never disturbs a press.");
        }
        finally { folder.Delete(recursive: true); }
        Console.WriteLine("PASS Skydive press record: size limit and locked file.");
    }
}
