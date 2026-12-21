using ProPig.Habits;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

internal static class GeuttunDeckSignalChecks
{
    internal static bool TryRun(string[] args)
    {
        if (args is ["--xl-signals"])
        {
            ToggleChecks().GetAwaiter().GetResult();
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
        if (args is not ["--xl-skydive-status"]) return false;
        var current = Task.Run(WindowsLaunchMonitor.ReadSkydive).GetAwaiter().GetResult();
        Console.WriteLine($"Skydive: {current.State}; verified native identity: {current.ProcessId != 0}; taskbar: {current.Taskbar != 0}");
        return true;
    }

    private static void Check(bool ok, string detail)
    {
        if (!ok) throw new InvalidOperationException(detail);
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
        Check(bar.WithCapture(true).Working && idle.WithCapture(true).Working &&
            bar.WithCapture(null).State == SkydiveState.Unknown, "An open mic must never look idle.");
        var observed = idle;
        int opened = 0, activated = 0;
        string Open() { opened++; observed = task; return "✓ ok"; }
        bool Activate(SkydiveWindow w)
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
        observed = default;
        Check((await controller.Toggle(() => true, Open, requested: false)).StartsWith('!') &&
            opened == 0 && activated == 0, "Unknown voice state never becomes a click.");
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
        Check(!WindowsLaunchMonitor.ActivateSkydive(default), "Never activate an unverified host.");
        observed = task;
        var presses = new List<long>();
        var gesture = new GeuttunDeckSkydive(() => observed, _ => false, () =>
        {
            presses.Add(Environment.TickCount64);
            if (presses.Count == 2) observed = idle;
            return true;
        });
        Check((await gesture.Toggle(() => true, Open, 10)).StartsWith('✓') && presses.Count == 2 &&
            presses[1] - presses[0] is >= 130 and < 1000, "Two separate local Escape presses, one confirmed stop.");
        observed = task;
        presses.Clear();
        Check((await gesture.Toggle(() => presses.Count == 0, Open, 10)).StartsWith('!') && presses.Count == 1,
            "Losing the active key between presses cancels the second Escape.");
        observed = task;
        int extra = 0;
        var stoppedEarly = new GeuttunDeckSkydive(() => observed, _ => { observed = idle; return true; },
            () => { extra++; return true; });
        Check((await stoppedEarly.Toggle(() => true, Open)).StartsWith('✓') && extra == 0,
            "No Escape gesture if the first request already stopped the mic.");
        Console.WriteLine("PASS Skydive taskbar tap, idle, cold start, duplicate, stale key, text-only bar, denied and unconfirmed stop. No real input.");
    }

    private static void FaceChecks()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        try
        {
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
                if (state == SkydiveState.Listening)
                    Check(ReferenceEquals(art, originalArt) && ((TextBlock)((Border)grid.Children[1]).Child).Text == "듣는 중",
                        "Voice capture uses the user's original Skydive art with an explicit listening label.");
                Check(art != null && seen.Add(art) && AutomationProperties.GetName(button).Contains(reading.Spoken),
                    "Each state needs its own portrait and accessible name.");
            }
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
            sampler.Stop();
            Check(sampler.ReadingFor("skydive")?.Signal == GeuttunSignal.Unknown, "Hidden deck clears cached status.");
            Console.WriteLine("PASS Skydive character states, accessible labels, visible-only shared polling.");
        }
        finally { app.Shutdown(); }
    }
}
