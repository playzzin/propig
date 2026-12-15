using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using ProPig.Habits;

internal static partial class LauncherFeatureChecks
{
    private static int SoakCycles()
    {
        string? value=Environment.GetEnvironmentVariable("PROPIG_SOAK_CYCLES");
        if(string.IsNullOrEmpty(value)) return 4;
        return int.TryParse(value,out int count) && count is >=1 and <=960 ? count :
            throw new ArgumentOutOfRangeException("PROPIG_SOAK_CYCLES","Use 1 to 960 cycles of 30 seconds.");
    }

    private static void Soak()
    {
        if(!DesktopLayerChecks.OnFixtureDesktop()) throw new InvalidOperationException();
        var root=Directory.CreateTempSubdirectory();
        var app=new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        app.Resources.MergedDictionaries.Add(new ResourceDictionary
            { Source=new Uri("pack://application:,,,/ProPig.Habits;component/HabitTheme.xaml") });
        _=new WidgetThemeResources(app);
        var store=new QuickLauncherStore(root.FullName,"soak");
        LauncherPreferences.For(store,p=>{p.AutoPose=true;p.Indicators=true;});
        store.Add(0,null,"작업",[new("점검","web","https://fixture.invalid/")]);
        var library=store.LinkedDeck;
        library.SetKey(library.Read().ActivePageId,11,new("집중","timer","25","#24555B","clock"));
        var deck=new GeuttunDeckView(library,()=>true,_=>throw new InvalidOperationException());
        using var launcher=new QuickLauncherView(store,()=>true,_=>throw new Exception(),_=>throw new Exception());
        launcher.ConfigureDock(launcher.SetDockFolded,()=>{},()=>{},()=>{},()=>{},_=>{});
        var a=new Window {Content=deck,Width=1050,Height=560,ShowInTaskbar=false};
        var b=new Window {Content=launcher,Width=440,Height=580,ShowInTaskbar=false};
        using var process=Process.GetCurrentProcess();
        int cycles=SoakCycles();
        var time=Stopwatch.StartNew();
        long maxGap=0,lastTick=0;
        int ticks=0;
        var pulse=new DispatcherTimer(DispatcherPriority.Background) { Interval=TimeSpan.FromMilliseconds(500) };
        pulse.Tick+=(_,_)=>
        {
            long now=time.ElapsedMilliseconds;
            if(ticks++>0) maxGap=Math.Max(maxGap,now-lastTick);
            lastTick=now;
        };
        void Wait(int seconds)
        {
            var frame=new DispatcherFrame();
            var tick=new DispatcherTimer {Interval=TimeSpan.FromSeconds(seconds)};
            tick.Tick+=(_,_)=>{tick.Stop();frame.Continue=false;};
            tick.Start();
            Dispatcher.PushFrame(frame);
        }
        void Measure(string phase)
        {
            process.Refresh();
            Console.WriteLine($"INFO {phase} t={time.Elapsed.TotalSeconds:F1}s private={process.PrivateMemorySize64/1024}KiB managed={GC.GetTotalMemory(false)/1024}KiB cpu={process.TotalProcessorTime.TotalMilliseconds:F1}ms handles={process.HandleCount} tracked={LauncherActivity.TrackedCount} profiles={LauncherActivity.CachedProfiles} maxPulseGap={maxGap}ms");
            Console.Out.Flush();
        }
        try
        {
            a.Show();b.Show();
            pulse.Start();
            Wait(5);
            Measure("warm");
            var active=LauncherActivity.TrackedCount;
            if(active<=0) throw new Exception("missing surface registrations");
            for(int i=0;i<cycles;i++)
            {
                if(!LauncherActivity.Watching || deck.ActiveLiveTimerCount!=1) throw new Exception("visible timers");
                int initialTicks=ticks;
                Wait(20);
                if(ticks==initialTicks || LauncherActivity.TrackedCount!=active || LauncherActivity.CachedProfiles!=1)
                    throw new Exception("UI pulse stalled or duplicate tracking");
                Measure("visible");
                a.Hide();b.Hide();
                Wait(10);
                Measure("hidden");
                if(LauncherActivity.Watching || deck.ActiveLiveTimerCount!=0 || LauncherActivity.TrackedCount!=0 ||
                    LauncherActivity.CachedProfiles!=0) throw new Exception("hidden timers or profile references");
                a.Show();b.Show();
                Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
            }
            Pass(true,$"{cycles} visible/hidden cycles, no duplicate watchers, hidden timers and profile references released, {ticks} pulses");
        }
        finally {pulse.Stop();a.Close();b.Close();app.Shutdown();root.Delete(true);}
    }
}
