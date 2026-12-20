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
        if (args is not ["--xl-skydive-status"]) return false;
        var current = WindowsLaunchMonitor.ReadSkydive();
        Console.WriteLine($"Skydive window: {current.State}; verified native identity: {current.Handle != 0}");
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
        var bar = new SkydiveWindow(SkydiveState.Open, 123, 42);
        var task = new SkydiveWindow(SkydiveState.Task, 124, 42);
        var observed = closed;
        int opened = 0, stopped = 0;
        string Open() { opened++; observed = observed == bar ? closed : task; return "✓ ok"; }
        bool Close(SkydiveWindow w)
        {
            Check(w == observed && w.State == SkydiveState.Task, "Only the observed task may stop.");
            stopped++;
            observed = bar;
            return true;
        }
        var controller = new GeuttunDeckSkydive(() => observed, Close);
        var first = controller.Toggle(() => true, Open);
        Check((await controller.Toggle(() => true, Open)).StartsWith('!'), "Ignore simultaneous taps.");
        Check((await first).StartsWith('✓') && opened == 1 && stopped == 0, "Single launch");
        Check((await controller.Toggle(() => true, Open)).Contains("대기") && observed == bar, "Stop leaves idle bar");
        Check((await controller.Toggle(() => true, Open)).StartsWith('✓') && observed == closed, "Idle bar closes");
        observed = task;
        Check((await controller.Toggle(() => false, Open)).StartsWith('!'), "Changed profile");
        observed = default;
        Check((await controller.Toggle(() => true, Open)).StartsWith('!'), "Unknown identity");
        foreach (var accepted in new[] { true, false })
        {
            var denied = new GeuttunDeckSkydive(() => task, _ => accepted);
            Check((await denied.Toggle(() => true, Open, 1)).StartsWith('!'), "Do not report an unconfirmed stop.");
        }
        Check(opened == 2 && stopped == 1, "No fallback hotkey on failed stop, no duplicate close.");
        observed = task;
        var readCount = 0;
        var change = new GeuttunDeckSkydive(() => ++readCount == 1 ? task : bar, _ => throw new Exception("Wrong task"));
        Check((await change.Toggle(() => true, Open)).StartsWith('!'), "Never press a different task's control.");
        int reads = 0;
        var unstable = new GeuttunDeckSkydive(() => ++reads == 3 ? closed : task, _ => true);
        Check((await unstable.Toggle(() => true, Open, 3)).StartsWith('!'), "A one-frame disappearance is not a stop.");
        var finished = new GeuttunDeckSkydive(() => observed, _ => { observed = closed; return true; });
        Check((await finished.Toggle(() => true, Open)).StartsWith('✓') && observed == closed, "Task stopped, bar hidden.");
        Console.WriteLine("PASS Skydive tap, duplicate, idle, stale key, denied and unconfirmed stop. No real input.");
    }

    private static void FaceChecks()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        try
        {
            var button = new Button();
            var box = new Viewbox();
            var signal = new GeuttunDeckSignal(false, null);
            var face = new GeuttunDeckLiveFace("skydive", button, box, 1, 1, null, signal:signal);
            var seen = new HashSet<ImageSource>();
            foreach (var state in new[] {SkydiveState.Closed, SkydiveState.Open, SkydiveState.Task, SkydiveState.Unknown})
            {
                var reading = GeuttunDeckLiveFace.Skydive(state);
                face.Update(reading);
                var grid = (Grid)((Border)box.Child).Child;
                var art = ((Image)grid.Children[0]).Source;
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
