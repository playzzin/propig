using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using ProPig.Habits;

internal static partial class LauncherFeatureChecks
{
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
        var time=Stopwatch.StartNew();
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
            Console.WriteLine($"INFO {phase} t={time.Elapsed.TotalSeconds:F1}s private={process.PrivateMemorySize64/1024}KiB managed={GC.GetTotalMemory(false)/1024}KiB cpu={process.TotalProcessorTime.TotalMilliseconds:F1}ms handles={process.HandleCount}");
        }
        try
        {
            a.Show();b.Show();
            Wait(5);
            Measure("warm");
            for(int i=0;i<4;i++)
            {
                if(!LauncherActivity.Watching || deck.ActiveLiveTimerCount!=1) throw new Exception("visible timers");
                Wait(20);
                Measure("visible");
                a.Hide();b.Hide();
                Wait(10);
                Measure("hidden");
                if(LauncherActivity.Watching || deck.ActiveLiveTimerCount!=0) throw new Exception("hidden timers");
                a.Show();b.Show();
                Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
            }
            Pass(true,"four visible/hidden cycles on a private desktop, deck and launcher watchers stop");
        }
        finally {a.Close();b.Close();app.Shutdown();root.Delete(true);}
    }
}
