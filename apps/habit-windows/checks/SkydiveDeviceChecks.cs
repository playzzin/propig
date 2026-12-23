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
        MiraBox().GetAwaiter().GetResult();
        StreamChecks();
        if (directory != null) DesktopLayerChecks.RunSta(() => Export(directory));
    }

    private static async Task Protocol()
    {
        var closed = new SkydiveWindow(SkydiveState.Closed, 0, 42, 120);
        var open = new SkydiveWindow(SkydiveState.Open, 123, 42, 120, 123);
        var task = new SkydiveWindow(SkydiveState.Task, 777, 42, 120, 123);
        var active = task.WithCapture(true);
        long clock = 1000;
        int starts = 0, stops = 0, gestures = 0;
        var current = closed;
        var controller = new GeuttunDeckSkydive(() => current, w =>
        {
            if (w.Working) { stops++; current = open; }
            else { starts++; current = task; }
            return true;
        }) { Now = () => clock, Wait = milliseconds => { clock += milliseconds; return Task.CompletedTask; } };
        var key = new GeuttunSkydiveKey(() => current, (w, live) => controller.Press(w, live,
            () => throw new Exception("No process launch in checks"),
            (_, _) => { gestures++; current = active; return MicTap.Sent; }, _ => { }), () => clock);
        Task<string> Call(string line, bool connected = true) => key.Reply(line, () => connected);
        foreach (var (snapshot, expected) in new[] { (default(SkydiveWindow), 4), (closed, 10), (open, 13),
            (task, 12), (open.WithCapture(true), 11), (active, 14) })
        {
            current = snapshot;
            Require(await Call("?") == $"state {expected}", "Status query.");
        }
        Require(starts + stops + gestures == 0, "Reading status must never act.");
        current = closed;
        Require(await Call("press 14") == "ok 10" && starts + stops + gestures == 0,
            "A stop that comes after the end has nothing to do and never becomes a start.");
        clock += 501;
        await Call("?");
        clock += 1500;
        Require(await Call("press 10") == "changed 4", "Expired status.");
        await Call("?");
        Require(await Call("press 10", false) == "changed 4", "Disconnected client.");
        await Call("?");
        Require(await Call("press 12") == "changed 4" && starts == 0, "Displayed state mismatch.");
        await Call("?");
        Require(await Call("press 10") == "ok 12" && starts == 1 && gestures == 0, "Start exactly once.");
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
        Require(await Call("press 13") == "ok 14" && gestures == 1, "One mic after verified idle.");
        clock += 501;
        await Call("?");
        current = active with { ProcessId = 200 };
        Require(await Call("press 14") == "changed 14" && stops == 1, "Never target a replacement host.");
        clock += 501;
        current = active;
        await Call("?");
        current = open;
        Require(await Call("press 14") == "ok 13" && stops == 1 && gestures == 1, "It ended by itself. The stop worked and nothing was sent.");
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

    private static async Task MiraBox()
    {
        var idle = new SkydiveWindow(SkydiveState.Open, 123, 42, 120, 123);
        var closed = new SkydiveWindow(SkydiveState.Closed, 0, 42, 120);
        var task = new SkydiveWindow(SkydiveState.Task, 300, 42, 120);
        var foreground = new WindowsLaunchMonitor.MiraBoxFocus(70, 9, 99);
        var bar = new WindowsLaunchMonitor.MiraBoxFocus(123, 42, 99);
        Require(foreground.Matches(foreground, idle, false) && foreground.Matches(foreground, idle, true) &&
            bar.Matches(bar, idle, false) && bar.Matches(foreground, idle, true), "Hardware focus hand-off.");
        Require(!bar.Matches(bar, idle, true) && !bar.Matches(foreground, idle, false) &&
            !bar.Matches(foreground with { Input = 100 }, idle, true) &&
            !bar.Matches(foreground with { Owner = 42 }, idle, true) &&
            !foreground.Matches(default, idle, false) && !foreground.Matches(bar, idle, false) &&
            !foreground.Matches(foreground with { Window = 22 }, idle, true) &&
            !foreground.Matches(foreground with { Owner = 22 }, idle, true) &&
            !foreground.Matches(foreground with { Input = null }, idle, false),
            "Missing focus, switched windows, dialogs or intervening input must cancel.");

        foreach (string mode in new[] { "resident", "idle", "foreground bar", "stale", "changed host",
            "changed bar", "already active", "unplugged", "switched", "new input", "refused", "silent" })
        {
            long ms = 0;
            int closes = 0, starts = 0, stops = 0;
            var state = mode == "resident" ? closed : idle;
            var origin = mode is "foreground bar" or "new input" ? bar : foreground;
            var front = origin;
            bool Connected() => mode != "unplugged" || closes == 0;
            bool? Start(SkydiveWindow w)
            {
                Require(w == closed && state == closed && ++starts == 1, "One start on a closed host.");
                if (mode != "silent") state = task;
                return true;
            }
            MicTap Request(SkydiveWindow w, Func<bool> live)
            {
                Require(w == idle, "Only a verified idle bar goes through the hand-off.");
                return WindowsLaunchMonitor.DeckMicDelivery.StartFromEmptyBar(w, live,
                    () => origin.Matches(front, w, closes > 0), () => state, () =>
                    {
                        Require(++closes == 1, "One dismissal.");
                        if (mode == "refused") return false;
                        state = closed;
                        front = mode switch
                        {
                            "new input" => foreground with { Input = 100 },
                            "switched" => foreground with { Window = 33 },
                            _ => foreground
                        };
                        return true;
                    }, Start, delay => ms += delay);
            }
            var controller = new GeuttunDeckSkydive(() => state, w =>
            {
                if (!w.Working) return Start(w);
                stops++;
                state = closed;
                return true;
            })
            {
                Now = () => ms, Wait = delay => { ms += delay; return Task.CompletedTask; },
                Limits = GeuttunDeckSkydive.DeviceKey
            };
            var key = new GeuttunSkydiveKey(() => state, (expected, live) => expected.Working
                ? controller.Press(expected, live, () => throw new Exception("No launch on stop."),
                    (_, _) => throw new Exception("No mic on stop."), _ => { })
                : GeuttunSkydiveKey.StartMiraBox(controller, expected, live, () => state,
                    () => throw new Exception("Do not relaunch."),
                    (_, _) => throw new Exception("No mouse after a verified idle command."), Request), () => ms);
            Task<string> Ask(string line) => key.Reply(line, Connected);
            int code = state == idle ? 13 : 10;
            Require(await Ask("?") == $"state {code}", "Observed key.");
            state = mode switch
            {
                "stale" => closed,
                "changed host" => idle with { ProcessId = 109 },
                "changed bar" => idle with { Handle = 100, Bar = 100 },
                "already active" => task,
                _ => state
            };
            var result = await Ask($"press {code}");
            bool ok = mode is "resident" or "idle" or "foreground bar";
            bool stale = mode is "stale" or "changed host" or "changed bar" or "already active";
            Require((result == "ok 12") == ok && ms < 18000 && stops == 0 &&
                starts == (ok || mode == "silent" ? 1 : 0) && closes == (stale || mode == "resident" ? 0 : 1),
                $"{mode}, {result}, {starts} starts, {closes} closes.");
            Require(await Ask($"press {code}") == "changed 4", "No replay.");
            if (!ok) continue;
            ms += 600;
            state = task.WithCapture(true);
            Require(await Ask("?") == "state 14" && await Ask("press 14") == "ok 10" && stops == 1 &&
                await Ask("?") == "state 10" && starts == 1, "Task, headset, same button stops, off.");
        }
        Console.WriteLine("PASS MiraBox XL and N4 shared helper: 12 scenarios, foreground, idle command, one stop, disconnect and no replay.");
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
