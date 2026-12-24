using ProPig.Habits;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

internal static class SkydiveDeviceChecks
{
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    internal static void Run(string? directory)
    {
        Protocol().GetAwaiter().GetResult();
        SlowWindows().GetAwaiter().GetResult();
        Hardware().GetAwaiter().GetResult();
        StreamChecks();
        Answering();
        if (directory != null) DesktopLayerChecks.RunSta(() => Export(directory));
    }

    private static async Task Protocol()
    {
        var closed = new SkydiveWindow(SkydiveState.Closed, 0, 42, 120);
        var open = new SkydiveWindow(SkydiveState.Open, 123, 42, 120, 123);
        var task = new SkydiveWindow(SkydiveState.Task, 777, 42, 120, 123);
        var active = task.WithCapture(true);
        long clock = 1000;
        int starts = 0, stops = 0, away = 0;
        bool silent = false;
        var current = closed;
        var controller = new GeuttunDeckSkydive(() => current, w =>
        {
            if (w.Working) { stops++; current = open; }
            else if (w == open) { away++; current = closed; }
            else { starts++; current = silent ? task : active; }
            return true;
        }) { Now = () => clock, Wait = milliseconds => { clock += milliseconds; return Task.CompletedTask; }, MicIdle = w => w == open };
        var key = new GeuttunSkydiveKey(() => current, (w, live) => controller.Press(w, live,
            () => throw new Exception("No process launch in checks"), _ => { }), () => clock);
        Task<string> Call(string line, bool connected = true) => key.Reply(line, () => connected);
        foreach (var (snapshot, expected) in new[] { (default(SkydiveWindow), 4), (closed, 10), (open, 13),
            (task, 12), (open.WithCapture(true), 11), (active, 14) })
        {
            current = snapshot;
            Require(await Call("?") == $"state {expected}", "Status query.");
        }
        Require(starts + stops + away == 0, "Reading status must never act.");
        current = closed;
        Require(await Call("press 14") == "ok 10" && starts + stops + away == 0,
            "A stop that comes after the end has nothing to do and never becomes a start.");
        clock += 501;
        await Call("?");
        clock += GeuttunSkydiveKey.Recent;
        Require(await Call("press 10") == "changed 4", "Expired status.");
        await Call("?");
        Require(await Call("press 10", false) == "changed 4", "Disconnected client.");
        await Call("?");
        Require(await Call("press 12") == "changed 4" && starts == 0, "Displayed state mismatch.");
        await Call("?");
        Require(await Call("press 10") == "ok 14" && starts == 1 && away == 0, "Start exactly once.");
        for (int i = 0; i < 1000; i++)
            Require(await Call("press 10") == "changed 4", "Never replay.");
        current = active;
        Require(await Call("?") == "state 14" && await Call("press 14") == "busy 14" && stops == 0, "Bounce.");
        clock += 501;
        await Call("?");
        current = task;
        Require(await Call("press 14") == "ok 13" && stops == 1, "Same work through audio transition.");
        clock += 501;
        await Call("?");
        Require(await Call("press 13") == "ok 14" && away == 1 && starts == 2, "The idle bar is put away and opened once.");
        clock += 501;
        await Call("?");
        current = active with { ProcessId = 200 };
        Require(await Call("press 14") == "changed 14" && stops == 1, "Never target a replacement host.");
        clock += 501;
        current = active;
        await Call("?");
        current = open;
        Require(await Call("press 14") == "ok 13" && stops == 1 && starts == 2, "It ended by itself. The stop worked and nothing was sent.");
        // The app shows work and no microphone. That is no start, and the next press stops it.
        clock += 501;
        current = closed;
        silent = true;
        await Call("?");
        Require(await Call("press 10") == "error 12" && starts == 3, "A start without the microphone is not confirmed.");
        clock += 501;
        await Call("?");
        Require(await Call("press 12") == "ok 13" && stops == 2 && starts == 3, "The key is free to stop it.");
        // An app that does not listen by itself: its bar is open, and the user goes on from there. That is no error either.
        // Everything the user has to look after is one.
        foreach (var (result, after, answer) in new[] { (GeuttunDeckSkydive.BarOnly, open, "ok 13"), (GeuttunDeckSkydive.BarOnly, closed, "error 10"),
            (GeuttunDeckSkydive.BarOnly, active, "ok 14"), (GeuttunDeckSkydive.NeverListens, open, "error 13"), (GeuttunDeckSkydive.AppStuck, open, "error 13"),
            (GeuttunDeckSkydive.AppStuck, closed, "error 10") })
        {
            var seen = closed;
            var told = new GeuttunSkydiveKey(() => seen, (_, _) => { seen = after; return Task.FromResult(result); }, () => clock);
            await told.Reply("?", () => true);
            Require(await told.Reply("press 10", () => true) == answer, $"{result} {after.State}: {answer}");
        }
        var ended = active;
        var still = new GeuttunSkydiveKey(() => ended, (_, _) => { ended = open with { MicLeft = true }; return Task.FromResult(GeuttunDeckSkydive.MicStays); }, () => clock);
        await still.Reply("?", () => true);
        Require(await still.Reply("press 14", () => true) == "error 13", "It has ended, and its microphone is still on.");
        // Windows could not answer once right after the press. The key must not show an error for it.
        clock += 501;
        await Call("?");
        int blind = 0;
        var slipping = new GeuttunSkydiveKey(() => ++blind == 2 ? default : current, (_, _) =>
        {
            current = active;
            return Task.FromResult(GeuttunDeckSkydive.Started);
        }, () => clock);
        Require(await slipping.Reply("?", () => true) == "state 13" && await slipping.Reply("press 13", () => true) == "ok 14" &&
            blind == 3, "One missing reading after the press.");
        Console.WriteLine("PASS device key protocol, six states, direct one-shot press, capture drift, 1000 replays, stale, disconnected and replaced host. No real input.");
    }

    // The device side waits 1.45 seconds for an answer and then starts another helper, which takes as long again on a
    // busy PC. So an answer never waits for a slow query, a press is taken all the same, and whatever is refused
    // leaves a line.
    private static async Task SlowWindows()
    {
        var closed = new SkydiveWindow(SkydiveState.Closed, 0, 42, 120);
        var open = new SkydiveWindow(SkydiveState.Open, 123, 42, 120, 123);
        long clock = 1000;
        int queries = 0, presses = 0;
        var current = closed;
        TaskCompletionSource? block = null;
        string outcome = GeuttunDeckSkydive.Started;
        var refused = new List<string>();
        GeuttunSkydiveKey Key(int first = GeuttunSkydiveKey.Late) => new(() =>
        {
            Interlocked.Increment(ref queries);
            var seen = current;
            Volatile.Read(ref block)?.Task.Wait();
            return seen;
        }, (_, _) => { presses++; return Task.FromResult(outcome); }, () => Volatile.Read(ref clock))
        { First = first, Refused = refused.Add };
        async Task<(string Answer, long Took)> Ask(GeuttunSkydiveKey key, string line, bool connected = true)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var answer = await key.Reply(line, () => connected).WaitAsync(TimeSpan.FromSeconds(5));
            return (answer, watch.ElapsedMilliseconds);
        }
        // Other programs can hold up this check as well. One of three answers has to be in time.
        async Task<(string Answer, long Took)> InTime(Func<GeuttunSkydiveKey> key, int limit)
        {
            for (int left = 2; ; left--)
                if (await Ask(key(), "?") is var seen && (seen.Took < limit || left == 0)) return seen;
        }

        // Nothing is known yet and Windows does not answer: "unknown" in time, and one query for all questions.
        block = new();
        var key = Key();
        var slow = await InTime(() => key, 1400);
        Require(slow is { Answer: "state 4", Took: >= 800 and < 1400 } && (await Ask(key, "?")).Answer == "state 4" && queries == 1,
            $"The first query hangs: {slow}, {queries} queries.");
        block.SetResult();
        block = null;
        Require(SpinWait.SpinUntil(() => Ask(key, "?").Result.Answer == "state 10", 2000), "The state is back with the next answer.");

        // The state is known and the next query hangs. The key keeps its face, and the press is taken.
        current = open;
        await Ask(key, "?");
        block = new();
        slow = await InTime(() => key, 700);
        Require(slow is { Answer: "state 13", Took: < 700 }, $"The last reading answers at once: {slow}.");
        Volatile.Write(ref clock, clock + 2000);
        Require((await Ask(key, "?")).Answer == "state 13", "It still is recent.");
        var hung = block;
        block = null;
        Require((await Ask(key, "press 13")).Answer.StartsWith("error 13") && presses == 1, "A press does not wait for the hung query.");
        // What the hung query saw before the press must not come back after it.
        current = closed;
        hung.SetResult();
        Require((await Ask(key, "?")).Answer == "state 10", "No reading from before the press.");
        block = new();
        Volatile.Write(ref clock, clock + GeuttunSkydiveKey.Recent);
        await Ask(key, "?");
        Require((await Ask(key, "?")).Answer == "state 4", "An old reading is not shown for ever.");
        // Only a new helper gets rid of a query that never ends.
        Volatile.Write(ref clock, clock + GeuttunSkydiveKey.Stuck);
        bool ended = false;
        try { await Ask(key, "?"); }
        catch (TimeoutException) { ended = true; }
        block.SetResult();
        block = null;
        Require(ended, "A query that never ends.");

        // The start of the helper has used up the time already.
        block = new();
        slow = await InTime(() => key = Key(first: 0), 400);
        block.SetResult();
        block = null;
        Require(slow is { Answer: "state 4", Took: < 400 } && (await Ask(key, "?")).Answer == "state 10", $"A late start: {slow}.");

        // One query without an answer is no reason to take the face away.
        current = default;
        Require((await Ask(key, "?")).Answer == "state 10", "A single missing reading.");
        Volatile.Write(ref clock, clock + GeuttunSkydiveKey.Recent);
        Require((await Ask(key, "?")).Answer == "state 4", "Unknown for longer than that.");

        presses = 0;
        refused.Clear();
        await Ask(key, "press 10");
        current = closed;
        await Ask(key, "?");
        await Ask(key, "press 13");
        await Ask(key, "?");
        await Ask(key, "press 10", connected: false);
        await Ask(key, "?");
        Volatile.Write(ref clock, clock + GeuttunSkydiveKey.Recent);
        await Ask(key, "press 10");
        outcome = GeuttunDeckSkydive.Busy;
        await Ask(key, "?");
        Require((await Ask(key, "press 10")).Answer == "busy 10" && presses == 1, "Another key is being carried out.");
        await Ask(key, "?");
        Require((await Ask(key, "press 10")).Answer == "busy 10" && presses == 1, "The bounce of a finished press.");
        var reasons = refused.Select(line => string.Join(' ', line.Split(' ')[1..4])).ToArray();
        Require(reasons.SequenceEqual(["unread asked=10 shown=4", "other-state asked=13 shown=10", "disconnected asked=10 shown=10",
            "stale asked=10 shown=10", "busy asked=10 shown=10", "bounce asked=10 shown=10"]) && refused[3].EndsWith("age=3000"),
            "A line for every refused press: " + string.Join(" | ", refused));

        // The fast way to check the program on the other end of the pipe says the same as the management service.
        int self = Environment.ProcessId;
        Require(GeuttunSkydiveKey.CommandLine(self) is { Length: > 0 } direct && direct == GeuttunSkydiveKey.ManagedCommandLine(self) &&
            GeuttunSkydiveKey.CommandLine(0) == null, "The command line of a process.");

        // Two keys can finish at the same moment. Neither line may get lost.
        var path = Path.Combine(Path.GetTempPath(), $"geuttun-skydive-{Guid.NewGuid():N}", "presses.log");
        try
        {
            await Task.WhenAll(Enumerable.Range(0, 4).Select(n => Task.Run(() =>
            {
                for (int i = 0; i < 5; i++) { GeuttunSkydiveLog.Append("check", $"{n}.{i}", path); Thread.Sleep(3); }
            })));
            Require(File.ReadAllLines(path).Length == 20, $"{File.ReadAllLines(path).Length} of 20 lines.");
        }
        finally { Directory.Delete(Path.GetDirectoryName(path)!, true); }
        Console.WriteLine("PASS device key on a slow PC: hung, late, missing and never-ending queries, late start, six refusals on record.");
    }

    // MiraBox and Xeneon use the same helper. Both send nothing but the taskbar command, so another window in front, a
    // moving mouse or typing elsewhere cannot get in the way.
    private static async Task Hardware()
    {
        var idle = new SkydiveWindow(SkydiveState.Open, 123, 42, 120, 123);
        var closed = new SkydiveWindow(SkydiveState.Closed, 0, 42, 120);
        var off = new SkydiveWindow(SkydiveState.Closed);
        var task = new SkydiveWindow(SkydiveState.Task, 300, 42, 120);
        foreach (string mode in new[] { "resident", "idle", "off", "dismissed", "changed host", "changed bar", "already active",
            "unplugged", "refused", "silent", "no microphone" })
        {
            long ms = 0;
            int launches = 0, away = 0, starts = 0, stops = 0;
            var state = mode switch { "resident" => closed, "off" => off, _ => idle };
            var bar = idle;
            bool Connected() => mode != "unplugged" || away == 0;
            var controller = new GeuttunDeckSkydive(() => state, w =>
            {
                Require(w == state, "A command names the state it was meant for.");
                if (w.Working) { stops++; state = closed; }
                else if (w.State == SkydiveState.Open)
                {
                    if (mode == "refused") return false;
                    away++;
                    state = w with { State = SkydiveState.Closed, Handle = 0, Bar = 0 };
                }
                else { starts++; state = mode == "silent" ? idle : (task with { ProcessId = w.ProcessId }).WithCapture(mode != "no microphone"); }
                return true;
            })
            {
                Now = () => ms, Wait = delay => { ms += delay; return Task.CompletedTask; },
                Limits = GeuttunDeckSkydive.DeviceKey, MicIdle = w => w == bar
            };
            var key = new GeuttunSkydiveKey(() => state, (expected, live) => controller.Press(expected, live, () =>
            {
                launches++;
                state = idle;
                return "✓";
            }, _ => { }), () => ms);
            Task<string> Ask(string line) => key.Reply(line, Connected);
            int code = state == idle ? 13 : 10;
            Require(await Ask("?") == $"state {code}", "Observed key.");
            state = bar = mode switch
            {
                "dismissed" => closed,
                "changed host" => idle with { ProcessId = 109 },
                "changed bar" => idle with { Handle = 100, Bar = 100 },
                "already active" => task.WithCapture(true),
                _ => state
            };
            if (mode == "off") bar = idle;
            var result = await Ask($"press {code}");
            // The key shows a reading of up to three seconds ago. It decides that this press is a start, no more.
            bool works = mode is not ("unplugged" or "refused" or "silent" or "no microphone");
            Require((result == "ok 14") == works && (mode != "no microphone" || result == "error 12") && ms < 18000 && stops == 0 && launches == (mode == "off" ? 1 : 0) &&
                away == (mode is "resident" or "dismissed" or "already active" or "refused" ? 0 : mode == "silent" ? 2 : 1) &&
                starts == (mode is "already active" or "unplugged" or "refused" ? 0 : mode == "silent" ? 2 : 1),
                $"{mode}: {result}, {launches} launches, {away} put away, {starts} starts, {stops} stops after {ms} ms.");
            Require(await Ask($"press {code}") == "changed 4", "No replay.");
            if (mode is not ("resident" or "idle" or "off")) continue;
            ms += 600;
            state = task.WithCapture(true);
            Require(await Ask("?") == "state 14" && await Ask("press 14") == "ok 10" && stops == 1 &&
                await Ask("?") == "state 10" && starts == 1, "Task, headset, same button stops, off.");
        }
        Console.WriteLine("PASS MiraBox and Xeneon shared helper: 11 scenarios, first start, idle bar, one stop, disconnect and no replay.");
    }

    private static void StreamChecks()
    {
        using var input = new System.Collections.Concurrent.BlockingCollection<string>();
        using var output = new System.Collections.Concurrent.BlockingCollection<string>();
        var state = new SkydiveWindow(SkydiveState.Closed, 0, 12, 7);
        var go = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int sent = 0;
        long clock = 100;
        var fake = new GeuttunSkydiveKey(() => state, async (_, current) =>
        {
            if (sent == 0)
            {
                state = new(SkydiveState.Task, 111, 12, 7);
                sent++;
                return "✓";
            }
            entered.TrySetResult();
            await go.Task.WaitAsync(TimeSpan.FromSeconds(3));
            if (!SpinWait.SpinUntil(() => !current(), 1500)) sent++;
            return "!";
        }, () => clock);
        string? Receive() => input.TryTake(out var value, 3000) ? value : null;
        bool Got(string response) => output.TryTake(out var line, 3000) && line == response;
        var server = Task.Run(() => GeuttunSkydiveKey.Serve(fake, Receive, output.Add, () => true));
        input.Add("?");
        Require(Got("state 10"), "Fresh snapshot.");
        input.Add("press 10");
        Require(Got("ok 12"), "One complete reply without a second request.");
        clock += 800;
        input.Add("?");
        Require(Got("state 12"), "Polling resumes after press.");
        input.Add("press 12");
        Require(entered.Task.Wait(3000), "In-flight operation.");
        input.CompleteAdding();
        go.SetResult();
        Require(Got("error 12") && server.Wait(3000) && server.Result == 0 && sent == 1,
            "EOF revokes the gesture.");
        Require(GeuttunSkydiveKey.Serve(fake, () => "start", _ => throw new Exception(), () => true) == 4,
            "Reject arbitrary commands.");
        Console.WriteLine("PASS device stream request order, disconnect and unrecognized commands.");
    }

    // An app that is busy opening is told from one that ignores the request by a window that does not answer. Here that is
    // a window of this check, which nobody can see.
    private static void Answering()
    {
        using var ready = new ManualResetEventSlim();
        using var busy = new ManualResetEventSlim();
        System.Windows.Threading.Dispatcher? owner = null;
        nint window = 0;
        bool free = false;
        var thread = new Thread(() =>
        {
            using var source = new System.Windows.Interop.HwndSource(new("Skydive fixture") { ParentWindow = -3 }); // messages only
            (window, owner) = (source.Handle, source.Dispatcher);
            ready.Set();
            System.Windows.Threading.Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Require(ready.Wait(10_000), "No window to ask.");
        var app = new SkydiveWindow(SkydiveState.Closed, 0, (uint)Environment.ProcessId, window);
        Require(WindowsLaunchMonitor.SkydiveAnswers(app), "It has nothing else to do.");
        Require(!WindowsLaunchMonitor.SkydiveAnswers(default) && !WindowsLaunchMonitor.SkydiveAnswers(app with { Taskbar = 0 }) &&
            !WindowsLaunchMonitor.SkydiveAnswers(app with { ProcessId = app.ProcessId + 1 }), "No window, or one of another process.");
        // Asleep on purpose: a thread that waits for an event answers all the same.
        owner!.BeginInvoke(() => { busy.Set(); while (!Volatile.Read(ref free)) Thread.Sleep(5); });
        Require(busy.Wait(10_000), "The window did not get busy.");
        var spent = System.Diagnostics.Stopwatch.StartNew();
        bool answered = WindowsLaunchMonitor.SkydiveAnswers(app);
        long took = spent.ElapsedMilliseconds;
        Volatile.Write(ref free, true);
        Require(!answered && took < 900, $"Busy: answered {answered} after {took} ms.");
        Require(WindowsLaunchMonitor.SkydiveAnswers(app), "It is free again.");
        owner.InvokeShutdown();
        Require(thread.Join(10_000), "The window has to go.");
        Console.WriteLine($"PASS a busy app does not answer within {took} ms, one that has nothing to do does.");
    }

    private static void Export(string directory)
    {
        if (Directory.Exists(directory) || !Path.IsPathFullyQualified(directory))
            throw new IOException("Expected a new absolute output directory.");
        Directory.CreateDirectory(directory);
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        try
        {
            var work = new SkydiveWindow(SkydiveState.Task, 15, 1);
            var signal = new GeuttunDeckSignal(false, null);
            foreach (var (name, reading) in new (string, GeuttunDeckLiveFace.Reading)[]
            {
                ("4", GeuttunDeckLiveFace.Skydive(SkydiveState.Unknown)),
                ("10", GeuttunDeckLiveFace.Skydive(SkydiveState.Closed)),
                ("11", GeuttunDeckLiveFace.Skydive(SkydiveState.Listening)),
                ("12", GeuttunDeckLiveFace.Skydive(SkydiveState.Task)),
                ("13", GeuttunDeckLiveFace.Skydive(SkydiveState.Open)),
                ("14", GeuttunDeckLiveFace.SkydiveResult(work.WithCapture(true), null)),
                ("starting", GeuttunDeckLiveFace.Transition(false)),
                ("stopping", GeuttunDeckLiveFace.Transition(true)),
                ("error", GeuttunDeckLiveFace.SkydiveResult(default, GeuttunDeckSkydive.CheckStart))
            })
            {
                signal.Show(reading.Signal, reading.Attention, reading.AlsoWorking);
                var tile = signal.Tile;
                tile.Measure(new Size(72, 72));
                tile.Arrange(new Rect(0, 0, 72, 72));
                tile.UpdateLayout();
                var bitmap = new RenderTargetBitmap(216, 216, 288, 288, PixelFormats.Pbgra32);
                bitmap.Render(tile);
                using var image = new FileStream(Path.Combine(directory, name + ".png"), FileMode.CreateNew);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                encoder.Save(image);
            }
            Console.WriteLine("PASS exported nine 216px device keys from the deck renderer.");
        }
        finally { app.Shutdown(); }
    }
}
