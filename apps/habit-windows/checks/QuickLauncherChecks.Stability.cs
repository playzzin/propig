using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Threading;
using ProPig.Habits;

internal static partial class QuickLauncherChecks
{
    internal static bool TryRunStability(string[] args)
    {
        if (args is ["--launcher-stability"])
            DesktopLayerChecks.RunOnFixtureDesktop("--launcher-stability-child", 90_000);
        else if (args is ["--launcher-stability-child"]) DesktopLayerChecks.RunSta(CheckStability);
        else return false;
        return true;
    }

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern nint SendToFixture(nint hwnd, int message, nint code, nint data);

    private static void CheckStability()
    {
        Check(DesktopLayerChecks.OnFixtureDesktop(), "A private Windows desktop is required.");
        var fixture = Directory.CreateTempSubdirectory("propig-launcher-stability-");
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        try
        {
            app.Resources.MergedDictionaries.Add(new ResourceDictionary
                { Source = new Uri("pack://application:,,,/ProPig.Habits;component/HabitTheme.xaml") });
            _ = new WidgetThemeResources(app);
            foreach (var layout in new[] { "horizontal", "vertical", "honeycomb", "radial", "square" })
            for (int count = 1; count <= 12; ++count)
            {
                var first = QuickLauncherArrangement.Create(layout, count);
                var again = QuickLauncherArrangement.Create(layout, count);
                Check(ReferenceEquals(first,again), "The same normalized arrangement is reused.");
                foreach (var cell in first.Slots)
                    foreach (var inset in new[] { 0, .9, 2.5 })
                        Check(cell.Face(inset).IsFrozen && ReferenceEquals(cell.Face(inset),cell.Face(inset)),
                            "Only frozen slot geometry is shared.");
            }
            Check(ReferenceEquals(QuickLauncherArrangement.Create("unknown", int.MaxValue),
                QuickLauncherArrangement.Create("vertical", 12)), "The cache has a finite key space.");
            ExerciseInputSession(fixture.FullName);
            AccountDeletionChecks.CheckCleanupDurability(Path.Combine(fixture.FullName, "isolated-cleanup"));
            Console.WriteLine("PASS launcher stability: 60 layouts, frozen faces, 100 passive updates, power/device cancellation, hook and account isolation.");
        }
        finally
        {
            app.Shutdown();
            if (fixture.Parent?.FullName == Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath())) &&
                fixture.Name.StartsWith("propig-launcher-stability-", StringComparison.Ordinal) &&
                !fixture.Attributes.HasFlag(FileAttributes.ReparsePoint)) fixture.Delete(true);
        }
    }

    private static void ExerciseInputSession(string root)
    {
        var store = new QuickLauncherStore(root,"stability");
        var group = SeedDock(store, 6).First();
        var initial = store.Read();
        store.LinkProfileApp(initial.Revision,initial.ActiveProfileId,"stability.exe",true);
        var before = File.ReadAllBytes(store.FilePath);
        var source = new GeuttunDeckAutoProfilesChecks.FakeForeground();
        int launches = 0;
        using var view = new QuickLauncherView(store,()=>true, _ => Interlocked.Increment(ref launches),
            _ => throw new InvalidOperationException(), profileSource:source);
        var window = new Window { Content = view, Width = 400, Height = 580, ShowInTaskbar = false };
        try
        {
            window.Show();
            Until(()=>source.IsWatching);
            var handle = new WindowInteropHelper(window).Handle;
            Check(handle != 0, "The fixture has its own HWND.");
            ButtonBase RunButton() => Find<ButtonBase>(view,"QuickLauncherRun-" + group.Id);
            const BindingFlags members = BindingFlags.Instance | BindingFlags.NonPublic;
            var notice = typeof(QuickLauncherView).GetMethod("Say", members)!;
            Popup? Bubble() => (Popup?)typeof(QuickLauncherView).GetField("notification",members)!.GetValue(view);
            void PassiveNotice(int tick) => notice.Invoke(view, [tick.ToString(), false, null, false]);
            PassiveNotice(1);
            var bubble = Bubble();
            for (int tick=2;tick<=100;tick++) PassiveNotice(tick);
            Check(bubble is { IsOpen:true } && ReferenceEquals(bubble,Bubble()), "Rapid status updates reuse one popup.");
            var previous = RunButton();
            int starts = source.Starts;
            for (var change=0; change<15; change++) SendToFixture(handle,0x0219,7,0);
            Click(previous);
            Pump();
            Check(source.Starts == starts+1 && !ReferenceEquals(previous,RunButton()) && Bubble() == null,
                "A burst of device changes cancels stale presses and refreshes the surface once.");
            Click(previous);
            SendToFixture(handle,0x0218,4,0);
            Pump();
            Check(!source.IsWatching, "Suspend releases the foreground listener.");
            Click(RunButton());
            SendToFixture(handle,0x0218,18,0);
            Until(()=>source.IsWatching);
            for (int i=0;i<4;i++)
            {
                view.SetDockFolded(true);
                Pump();
                Check(!source.IsWatching, "Folding releases the listener.");
                view.SetDockFolded(false);
                Until(()=>source.IsWatching);
                window.Hide();
                Check(!source.IsWatching, "Hiding detaches the session.");
                SendToFixture(handle,0x0219,7,0);
                window.Show();
                Until(()=>source.IsWatching);
            }
            Check(launches==0 && File.ReadAllBytes(store.FilePath).SequenceEqual(before),
                "Device and power messages never dispatch an old item or write the profile.");
        }
        finally { window.Close(); }
        Check(!source.IsWatching && source.Starts == source.Stops, "Observers balance across repeated starts and stops.");
    }
}
