using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using ProPig.Habits;

// A start and a stop that were asked for by voice, with the same simulated app. The helper of a call runs for one press
// and has seen nothing before it. The voice companion can take the call back at any moment.
internal static partial class SkydiveReliabilityChecks
{
    internal static void Voice()
    {
        var spent = Stopwatch.StartNew();
        var late = LateRequest();
        var left = LeftBehind();
        // What the helper really gives its key. These functions are not called here.
        var key = GeuttunSkydiveCommand.Key(_ => false, GeuttunDeckSkydive.DeviceKey, _ => { });
        Check(key is { MicIdle: not null, SessionLeft: not null, MicLeft: not null, Answers: not null, Pointed: not null, Report: not null, Memory: null } &&
            key.Limits == GeuttunDeckSkydive.DeviceKey, "The key of a single command sees everything that the one of the deck sees, and remembers nothing.");
        Check(GeuttunVoiceCall.Patience > GeuttunDeckSkydive.DeviceKey.Total + SkydiveRest.Moved + 1500 && GeuttunVoiceCall.Prompt < 1500,
            "A call outlasts its press, and an answer the time that the press gives to one request.");
        Calls().GetAwaiter().GetResult();
        TakenBack().GetAwaiter().GetResult();
        SpokenStops().GetAwaiter().GetResult();
        Pipes().GetAwaiter().GetResult();
        late.GetAwaiter().GetResult();
        left.GetAwaiter().GetResult();
        Console.WriteLine($"PASS Skydive by voice in {spent.Elapsed.TotalSeconds:F1}s. No real input, audio, app or companion.");
    }

    // A companion at the other end of the real call, on the virtual clock. It needs a moment for its answer.
    private sealed class Caller : IDisposable
    {
        private readonly BlockingCollection<string> answers = [];
        private readonly SkydiveWorld world;
        internal readonly GeuttunVoiceCall Line;
        // The question that it answers with "no", and the one after which it changes its mind at once.
        internal int RefusesAt, RegretsAt;

        internal Caller(SkydiveWorld world)
        {
            this.world = world;
            Line = new(() => answers.TryTake(out var word, Timeout.Infinite) ? word : null, Answer, Stands, () => world.Now, prompt: 10_000);
        }

        private bool Stands() => world.Now < world.HiddenAt;
        internal void TakeBack(int after) => world.HiddenAt = world.Now + after;
        private void Answer(string question)
        {
            world.Spend(world.Next(5, 400));
            if (Line.Asked == RefusesAt) TakeBack(0);
            answers.Add(Stands() ? "yes" : "no");
            if (Line.Asked == RegretsAt) TakeBack(1);
        }
        public void Dispose() => answers.CompleteAdding();
    }

    // The code of the helper itself. Only the app behind it is simulated.
    private static async Task<int> Call(SkydiveWorld world, GeuttunVoiceCall line, Func<SkydiveWindow, Func<bool>, bool?>? request = null)
    {
        int code = await GeuttunSkydiveCommand.Voice(line, world.Read, world.Spend, () => world.Now, request ?? world.Activate, world.Launch,
            (activate, limits) => world.Controller(limits: limits, activate: activate, command: true));
        // With a microphone that is always on, an app that is about to listen looks as if it did.
        if (world.Foreseen) world.Spend(1000);
        return code;
    }

    private static async Task<int> StopCall(SkydiveWorld world) => await GeuttunSkydiveCommand.Stop(world.Read, world.Spend, () => world.Now,
        world.Controller(limits: new(Stop: 6500), command: true), () => true);

    private static async Task EachCall(string name, Func<int, SkydiveWorld> create, Func<SkydiveWorld, Caller, int, bool> expected,
        Action<SkydiveWorld, Caller>? prepare = null, int count = 400)
    {
        long longest = 0;
        for (int seed = 0; seed < count; seed++)
        {
            var world = create(seed);
            using var caller = new Caller(world);
            prepare?.Invoke(world, caller);
            bool quick = world.Quick;
            int code = await Call(world, caller.Line);
            longest = Math.Max(longest, world.Took);
            string trace = $"{name} #{seed}: {code} (asked {caller.Line.Asked}, launches {world.Launches}, put away {world.Aways}, opens {world.Opens}, " +
                $"working {world.Working}, after {world.Took} ms)";
            Once(world, trace, quick);
            Check(world.Stops + world.Escapes == 0 && caller.Line.Asked >= world.Launches + world.Opens && world.Took < GeuttunVoiceCall.Patience,
                $"{trace}: it stopped something, opened the app without a question, or took too long.");
            Check(expected(world, caller, code), trace);
        }
        Console.WriteLine($"PASS call, {name}: {count}/{count}, up to {longest / 1000d:F1}s.");
    }

    // One question before each request that can start a session, and none before the others.
    private static Func<SkydiveWorld, Caller, int, bool> Listens(int launches, int aways, int opens, int within) => (world, caller, code) =>
        code == 0 && world.Working && world.Took <= within && (world.Launches, world.Aways, world.Opens) == (launches, aways, opens) && caller.Line.Asked == launches + opens;

    private static async Task Calls()
    {
        static bool Untouched(SkydiveWorld world, Caller caller) => world.Sent + caller.Line.Asked == 0;
        static SkydiveWorld Text(SkydiveWorld world, int seed) => seed % 2 == 0 ? world : Editor(world);

        // The bar that was already open is the one that the click on its microphone never reached.
        await EachCall("idle bar already open", seed => Text(Idle(seed), seed), Listens(0, 1, 1, within: 4000));
        await EachCall("app in the background", seed => Text(Closed(seed), seed), Listens(0, 0, 1, within: 2000));
        await EachCall("app that is not running", seed => { var world = Text(Off(seed), seed); world.LaunchesIn = world.Next(700, 9000); world.EntryIn = world.Next(-600, 800);
            return world; }, Listens(1, 1, 1, within: 16_500));
        await EachCall("app that comes up without listening", seed => { var world = Text(seed % 4 > 1 ? Idle(seed) : Closed(seed), seed); world.DeafOpens = 1;
            world.HearsIn = world.Next(50, 2400); return world; }, (world, caller, code) => Listens(0, world.Aways, 2, within: 13_000)(world, caller, code));
        await EachCall("app that is slow to open", seed => { var world = Closed(seed); world.OpensIn = world.Next(200, 11_000); world.HearsIn = world.Next(50, 2400); return world; },
            Listens(0, 0, 1, within: 16_500));
        await EachCall("app that opens its windows before it listens", seed => { var world = Closed(seed); world.Early = Early(world); world.HearsIn = world.Next(600, 8000); return world; },
            Listens(0, 0, 1, within: 11_000));
        // The helper has never seen this app before, and the microphone of the last session is still on.
        await EachCall("microphone that is still on", seed => { var world = Text(seed % 4 > 1 ? Idle(seed) : Closed(seed), seed); (world.KeepsMic, world.Heard) = (1 + seed / 4 % 2, true); return world; },
            (world, caller, code) => Listens(0, world.Aways, 1, within: 9000)(world, caller, code));
        await EachCall("one reading in five missing", seed => { var world = seed % 2 == 0 ? Closed(seed) : Idle(seed); world.Unreadable = .2; return world; },
            (world, caller, code) => Listens(0, world.Aways, 1, within: 8000)(world, caller, code));
        await EachCall("busy PC", seed => { var world = (seed % 3) switch { 0 => Closed(seed), 1 => Idle(seed), _ => Off(seed) }; world.SlowReads = 1500; return world; },
            (world, caller, code) => Listens(world.Launches, world.Aways, 1, within: 14_000)(world, caller, code));
        // Until that bar is complete on its new screen, its open text field makes it look like work.
        await EachCall("text field that moves to another screen", seed => { var world = Editor(Idle(seed)); world.MovesUntil = world.Now + world.Next(100, 1200); return world; },
            Listens(0, 1, 1, within: 5000));

        await EachCall("already listening", seed => Text(Live(seed), seed), (world, caller, code) => code == 11 && world.Working && Untouched(world, caller));
        await EachCall("already at work", seed => { var world = Editor(Live(seed)); world.Typed = true; return world; },
            (world, caller, code) => code == 12 && world.Working && Untouched(world, caller));
        // The helper cannot know how long that bar has been open. If it has only just come up, it may go and come again, but
        // the app listens in the end, and no session is cut off.
        await EachCall("opened by its own shortcut at the same time", seed => { var world = Text(Closed(seed), seed); world.HearsIn = world.Next(0, 1300); world.OpenByHand(); return world; },
            (world, caller, code) => code == 11 && world.Working && Untouched(world, caller) || Listens(0, 1, 1, within: 5000)(world, caller, code));
        await EachCall("text in the bar, or a window over it", seed => { var world = seed % 4 > 1 ? Editor(Idle(seed)) : Idle(seed);
            (world.Typing, world.Covered) = (seed % 2 == 0, seed % 2 != 0); return world; }, (world, caller, code) => code == 17 && world.Shown && Untouched(world, caller));
        await EachCall("no reading at all", seed => { var world = Closed(seed); world.Unreadable = 1; return world; }, (world, caller, code) => code == 4 && Untouched(world, caller));
        await EachCall("bar closed by hand meanwhile", seed => { var world = Idle(seed); world.CloseByHand(world.Now + 60 + seed / 4); return world; },
            (world, caller, code) => code == 19 && !world.Working && Untouched(world, caller));
        await EachCall("app that never opens", seed => { var world = seed % 2 == 0 ? Closed(seed) : Off(seed); world.OpensIn = world.LaunchesIn = 100_000; return world; },
            (world, caller, code) => code == 15 && world.Launches + world.Opens == 1 && world.Took < 14_000);
        await EachCall("app that never listens", seed => { var world = Text(seed % 4 > 1 ? Idle(seed) : Closed(seed), seed); world.Mute = true; return world; },
            (world, caller, code) => code == 23 && world is { Opens: 2, Shown: true, Working: false });
        await EachCall("bar that does not go away", seed => { var world = Idle(seed); world.AwayIgnored = seed % 2 == 0; world.AwayRefused = seed % 2 != 0; return world; },
            (world, caller, code) => code == 23 && world.Opens + caller.Line.Asked == 0);
        await EachCall("stuck app", seed => { var world = seed % 2 == 0 ? Closed(seed) : Idle(seed); (world.KeepsMic, world.Heard, world.IgnoresOpens) = (2, true, true); return world; },
            (world, caller, code) => code == 24 && world.Opens == 1 && world.Took < 12_000);
    }

    // The app gets the request, and Windows does not return from it within the two seconds that the press waits. The call is
    // taken back meanwhile. The press still sees the session come up, so that the stop after it finds something to stop.
    private static async Task LateRequest()
    {
        var world = Closed(1);
        using var caller = new Caller(world);
        int code = await Call(world, caller.Line, (seen, stands) =>
        {
            var sent = world.Activate(seen, stands);
            caller.TakeBack(0);
            Thread.Sleep(2400);
            return sent;
        });
        Check(code == 0 && world.Working && world.Opens == 1 && await StopCall(world) == 0 && !world.Working && world.Harm.Count == 0,
            $"taken back during a late request: {code}, {world.Opens} openings, working {world.Working}");
        Console.WriteLine("PASS a call that is taken back during a late request is not called cancelled while the app opens.");
    }

    // The companion closes its window during a start and leaves a stop behind. Nobody could ask for another one.
    private static async Task LeftBehind()
    {
        Check(new[] { "--skydive-start", "--skydive-voice", "--skydive-probe", "--skydive-stop", "--skydive-stop-after", "--skydive-state", "--skydive-watch" }
            .All(GeuttunSkydiveCommand.Takes) && !new[] { "--skydive-key", "--startup-widgets", "" }.Any(GeuttunSkydiveCommand.Takes), "Each verb reaches the command, and nothing else does.");
        Check(GeuttunSkydiveCommand.StopPatience("--skydive-stop-after") == GeuttunVoiceCall.Patience && GeuttunSkydiveCommand.StopPatience("--skydive-stop") < 8000,
            "The stop that is left behind outlasts every start. The phone does not wait for the other one that long.");
        string gate = @"Local\Geuttun.Check." + Guid.NewGuid();
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        int stops = 0;
        Task<int> Stop(int patience) => Task.Run(() => GeuttunSkydiveCommand.Serialize(false, () => { stops++; return 0; }, gate, patience));
        var start = Task.Run(() => GeuttunSkydiveCommand.Serialize(true, () => { entered.Set(); release.Wait(); return 0; }, gate));
        try
        {
            Check(entered.Wait(30_000), "The start has its turn.");
            var spent = Stopwatch.StartNew();
            Check(await Stop(100) == 3 && stops == 0 && spent.ElapsedMilliseconds < 6000, "A stop gives up when its own time is over.");
            var behind = Stop(60_000);
            await Task.Delay(300);
            Check(stops == 0, "It does not come before the end of the start.");
            release.Set();
            Check(await behind == 0 && stops == 1 && await start == 0, "It comes right after the start.");
        }
        finally { release.Set(); }
        Console.WriteLine("PASS a stop that is left behind waits for the longest start.");
    }

    // Whatever has been sent, the app does not listen in the end once the companion has asked for a stop as well.
    private static async Task TakenBack()
    {
        await EachCall("a no to the first question", seed => (seed % 3) switch { 0 => Closed(seed), 1 => Idle(seed), _ => Off(seed) },
            (world, caller, code) => code == 16 && world.Launches + world.Opens == 0 && !world.Working, (_, caller) => caller.RefusesAt = 1);
        await EachCall("a no to the second question", seed => { var world = seed % 2 == 0 ? Off(seed) : Closed(seed); world.DeafOpens = 1; return world; },
            (world, caller, code) => code == 16 && world.Launches + world.Opens == 1 && !world.Working, (_, caller) => caller.RefusesAt = 2);
        // The reading before the request can take a while, and the companion has not said no to anything.
        await EachCall("taken back right after a yes", seed => { var world = (seed % 3) switch { 0 => Closed(seed), 1 => Idle(seed), _ => Off(seed) }; world.SlowReads = 1500; return world; },
            (world, caller, code) => code == 16 && world.Launches + world.Opens == 0 && !world.Working, (_, caller) => caller.RegretsAt = 1);
        await EachCall("taken back while a window covers the bar", seed => { var world = Idle(seed); world.Covered = true; return world; },
            (world, caller, code) => code == 16 && world.Sent == 0 && world.Now - world.HiddenAt < 200, (world, caller) => caller.TakeBack(world.Next(100, 3500)));
        // A stop waits for the end of the start.
        int calls = 4000, opened = 0, late = 0;
        var codes = new SortedDictionary<int, int>();
        for (int seed = 0; seed < calls; seed++)
        {
            var world = (seed % 3) switch { 0 => Closed(seed), 1 => Idle(seed), _ => Off(seed) };
            if (world.Next(0, 2) == 0) Editor(world);
            world.LaunchesIn = world.Next(500, 9000);
            world.LaunchHearsIn = world.Next(0, 3) == 0 ? world.Next(0, 1300) : -1;
            world.OpensIn = world.Next(0, 4) == 0 ? world.Next(4000, 16_000) : world.Next(100, 4000);
            world.HearsIn = world.Next(50, 2400);
            if (world.Next(0, 3) == 0) (world.Early, world.HearsIn) = (Early(world), world.Next(600, 8000));
            world.DeafOpens = world.Next(0, 4) == 0 ? 1 : 0;
            world.BarStays = world.Next(0, 2) == 0;
            if (world.Next(0, 3) == 0) world.SlowReads = 1500;
            using var caller = new Caller(world);
            caller.TakeBack(world.Next(0, 9000));
            int code = await Call(world, caller.Line);
            string trace = $"taken back #{seed}: {code} (asked {caller.Line.Asked}, launches {world.Launches}, put away {world.Aways}, opens {world.Opens}, after {world.Took} ms)";
            // The world counts a request that comes after that moment as harm.
            Check(world.Harm.Count == 0 && world.Stops == 0, $"{trace}: {string.Join(", ", world.Harm)}");
            // A cancelled call has left nothing behind that could still listen. The others say what became of the last request.
            bool works = world.Working, asked = world.Launches + world.Opens > 0, unsure = code is 15 or 18 or 23;
            Check(code switch { 0 => works, 16 => !works, 15 or 18 or 23 => asked, _ => false }, $"{trace}: the result does not match.");
            codes[code] = codes.GetValueOrDefault(code) + 1;
            if (asked) opened++;
            int stopped = await StopCall(world);
            trace += $", then stopped with {stopped} and {world.Stops} requests: {string.Join(", ", world.Harm)}";
            // A start that has said it does not know may still come up, during the stop or after it.
            Check(world.Harm.Count == 0 && (unsure || stopped == 0 && !world.Working && world.Stops == (works ? 1 : 0)), trace);
            world.Watch(20_000);
            Check(unsure || !world.Working, $"{trace}: it listens after the stop.");
            if (world.Working) late++;
        }
        Console.WriteLine($"PASS {calls} calls taken back at any moment: nothing is sent after it. {opened} had asked the app to open by then. A stop ended them, but for {late} " +
            $"that came up even later and had not been called a success. Results: {string.Join(", ", codes.Select(pair => $"{pair.Value} x {pair.Key}"))}.");
    }

    private static async Task SpokenStops()
    {
        async Task Each(string name, Func<int, SkydiveWorld> create, Func<SkydiveWorld, int, bool> expected)
        {
            long longest = 0;
            for (int seed = 0; seed < 400; seed++)
            {
                var world = create(seed);
                int code = await StopCall(world);
                longest = Math.Max(longest, world.Took);
                string trace = $"{name} #{seed}: {code} ({world.Sent} requests, working {world.Working}, after {world.Took} ms)";
                Check(world.Launches + world.Aways + world.Opens + world.Escapes + world.Harm.Count == 0 && world.Took < 9000, $"{trace}: a stop opened or hid something, or took too long.");
                Check(expected(world, code), trace);
            }
            Console.WriteLine($"PASS spoken stop, {name}: 400/400, up to {longest / 1000d:F1}s.");
        }
        static bool Ended(SkydiveWorld world, int code) => code == 0 && !world.Working && world.Stops == 1;
        await Each("while it listens or works", seed => { var world = seed % 2 == 0 ? Live(seed) : Editor(Live(seed)); world.Typed = seed % 4 == 3; world.TaskOverlay = seed % 8 == 0;
            world.StopsIn = world.Next(50, 2500); return world; }, Ended);
        // The bar was to be closed after the session, Windows blocked that, and a stop that had worked was called unconfirmed.
        await Each("and its bar stays", seed => { var world = seed % 2 == 0 ? Live(seed) : Editor(Live(seed)); world.BarStays = true; return world; }, (world, code) => Ended(world, code) && world.Shown);
        await Each("while nothing works", seed => (seed % 4) switch { 0 => Closed(seed), 1 => Idle(seed), 2 => Editor(Idle(seed)), _ => Off(seed) }, (world, code) => code == 0 && world.Sent == 0);
        // Until that bar is complete on its new screen, it looks like work. The stop would put it away, together with the text.
        await Each("while the user's text moves to another screen", seed => { var world = Editor(Idle(seed)); world.Typing = true; world.MovesUntil = world.Now + world.Next(100, 1100); return world; },
            (world, code) => code == 0 && world.Sent == 0 && world.Shown);
        await Each("readings missing", seed => { var world = Live(seed); world.Unreadable = .3; return world; }, Ended);
        await Each("no reading at all", seed => { var world = Live(seed); world.Unreadable = 1; return world; }, (world, code) => code == 2 && world.Sent == 0);
        await Each("refused, or without effect", seed => { var world = Live(seed); world.StopRefused = seed % 2 == 0; world.StopIgnored = seed % 2 != 0; return world; },
            (world, code) => code == 2 && world.Working);
        await Each("and the microphone goes off late", seed => { var world = Live(seed); (world.KeepsMic, world.MicLag, world.BarStays) = (3, world.Next(0, 2500), seed % 2 == 0); return world; }, Ended);
        await Each("and the microphone stays on", seed => { var world = Live(seed); (world.KeepsMic, world.BarStays) = (2, seed % 2 == 0); return world; }, (world, code) => code == 25 && !world.Working && world.Stops == 1);
        await Each("and only the microphone was left", seed => { var world = seed % 2 == 0 ? Closed(seed) : Idle(seed); (world.KeepsMic, world.Heard) = (2, true); return world; },
            (world, code) => code == 25 && world.Sent == 0);
    }

    // Both ends of the call over real pipes, as they run in the two programs, and the simulated app behind them.
    private static async Task Pipes()
    {
        static (StreamReader Reader, StreamWriter Writer) Pipe()
        {
            var reader = new AnonymousPipeServerStream(PipeDirection.In);
            return (new(reader), new(new AnonymousPipeClientStream(PipeDirection.Out, reader.ClientSafePipeHandle)) { AutoFlush = true });
        }
        // companion: null for one that never answers. The helper closes its end when it has finished, like the real one when it ends.
        static async Task<T> Talk<T>(Func<TextReader, StreamWriter, Task>? companion, Func<Func<string?>, Action<string>, Task<T>> helper)
        {
            var (questions, ask) = Pipe();
            var (answers, answer) = Pipe();
            using var _ = questions;
            using var __ = answers;
            var other = companion == null ? Task.CompletedTask : Task.Run(async () => { using (answer) await companion(questions, answer); });
            T result;
            using (ask) result = await Task.Run(() => helper(answers.ReadLine, ask.WriteLine));
            await other.WaitAsync(TimeSpan.FromSeconds(30));
            if (companion == null) answer.Dispose();
            return result;
        }
        static void Gone(GeuttunVoiceCall call) => Check(SpinWait.SpinUntil(() => !call.Stands(), 30_000), "The call should have ended.");
        Task<(int Code, string? Over)> Whole(Func<TextReader, StreamWriter, Task>? companion, SkydiveWorld world, Action<GeuttunVoiceCall>? first = null,
            Func<bool>? ready = null, int patience = GeuttunVoiceCall.Patience, int prompt = 10_000) => Talk(companion, async (receive, send) =>
        {
            var call = new GeuttunVoiceCall(receive, send, ready ?? (() => true), () => world.Now, patience, prompt);
            first?.Invoke(call);
            int code = await Call(world, call);
            Check(call.Asked >= world.Launches + world.Opens && world.Harm.Count == 0, "Every opening was allowed.");
            return (code, call.Over);
        });
        Func<TextReader, StreamWriter, Task> Companion(Func<bool> current, bool probe = false) => (questions, answers) => GeuttunVoiceCall.Answer(questions, answers, current, probe, null);

        for (int seed = 0; seed < 60; seed++)
        {
            var world = (seed % 3) switch { 0 => Closed(seed), 1 => Idle(seed), _ => Off(seed) };
            world.DeafOpens = seed % 6 == 0 ? 1 : 0;
            Check(await Whole(Companion(() => true), world) == (0, null) && world.Working, $"allowed #{seed}");
        }
        // Taken back without a question: at once, and before anything has been sent.
        foreach (var (over, companion) in new (string, Func<TextReader, StreamWriter, Task>)[] { ("a no", Companion(() => false)), ("the companion has ended", (_, _) => Task.CompletedTask) })
        {
            var world = Idle(1);
            Check(await Whole(companion, world, Gone) == (16, "taken-back") && world.Sent == 0, over);
        }
        // The first question is still answered with yes. By the second one the call has been taken back.
        var half = Off(1);
        var (code, _) = await Whole(async (questions, answers) =>
        {
            foreach (var word in new[] { "yes", "no" })
            {
                await questions.ReadLineAsync();
                await answers.WriteLineAsync(word);
            }
        }, half);
        Check(code == 16 && (half.Launches, half.Opens) == (1, 0) && !half.Working, $"taken back after the launch: {code}, {half.Launches} launches, {half.Opens} openings");
        foreach (var (over, word) in new[] { ("no-answer", (string?)null), ("refused", "no"), ("refused", "present"), ("refused", "") })
        {
            var world = Closed(2);
            Func<TextReader, StreamWriter, Task>? odd = word == null ? null : async (questions, answers) => { await questions.ReadLineAsync(); await answers.WriteLineAsync(word); await questions.ReadLineAsync(); };
            Check(await Whole(odd, world, prompt: word == null ? 60 : 10_000) == (16, over) && world.Sent == 0, $"answer '{word}'");
        }
        var late = Closed(3);
        Check(await Whole(Companion(() => true), late, _ => late.Spend(100), patience: 90) == (16, "expired") && late.Sent == 0, "The time is up.");
        var muted = Closed(4);
        Check(await Whole(Companion(() => true), muted, ready: () => false) == (16, "standby") && muted.Sent == 0, "The companion does not listen any more.");
        // A check of the connection has its own words, and neither end takes them for a call.
        Task<bool> Reach(bool probe, Func<GeuttunVoiceCall, bool> question) => Talk(Companion(() => true, probe), (receive, send) =>
            Task.FromResult(question(new(receive, send, () => true, () => 0, prompt: 10_000))));
        Check(await Reach(true, call => call.Reachable()) && !await Reach(false, call => call.Reachable()) && !await Reach(true, call => call.Confirm()) &&
            await Reach(false, call => call.Confirm() && call.Confirm() && call.Confirm()), "A probe is no call, and a call can be asked again.");
        Console.WriteLine("PASS both ends over real pipes: each opening is asked for, and a no, silence, a closed end, the time or a muted microphone ends the call.");
    }
}
