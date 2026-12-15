using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using ProPig.Habits;

internal static partial class LauncherFeatureChecks
{
    private static void Activity()
    {
        if (!DesktopLayerChecks.OnFixtureDesktop()) throw new InvalidOperationException();
        var load=new LauncherLoad();
        Pass(!load.Sample(100,200) && !load.Sample(101,300) && !load.Sample(102,400) && load.Sample(103,500) &&
            !load.Sample(200,600),"sustained CPU only, clears");
        var active=new Dictionary<string,bool> { ["min"]=true,["app"]=false };
        Pass(LauncherActivity.Resolve("min",false,active)==LauncherSignal.Minimized &&
            LauncherActivity.Resolve("app",false,active)==LauncherSignal.Running &&
            LauncherActivity.Resolve("missing",true,active)==LauncherSignal.Disconnected &&
            LauncherActivity.Resolve(null,false,active)==LauncherSignal.Unknown,"activity signals");
        var root=Directory.CreateTempSubdirectory();
        var app=new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
        var window=new Window { Width=280,Height=160 };
        try
        {
            var store=new QuickLauncherStore(root.FullName,null);
            var grid=new Grid();
            var button=new Button { Content=grid,ToolTip="fixture" };
            window.Content=button;
            LauncherActivity.Badge(grid,button,store,Environment.ProcessPath,"test");
            window.Show();
            void Idle(string label)
            {
                using var process=Process.GetCurrentProcess();
                var cpu=process.TotalProcessorTime;
                var mem=process.PrivateMemorySize64;
                var watch=Stopwatch.StartNew();
                while (watch.ElapsedMilliseconds<14000)
                {
                    Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.ContextIdle);
                    Thread.Sleep(100);
                }
                process.Refresh();
                Console.WriteLine($"INFO {label} 14s total CPU {(process.TotalProcessorTime-cpu).TotalMilliseconds:F1} ms, private delta {(process.PrivateMemorySize64-mem)/1024} KiB");
            }
            Idle("off");
            LauncherPreferences.For(store,p=>p.Indicators=true);
            LauncherActivity.Update(store);
            bool open=false;
            LauncherActivity.Report(store.FilePath,LauncherSignal.Review,"test",()=>open=true);
            Pass(AutomationProperties.GetItemStatus(button)=="승인 대기" && LauncherActivity.Open(store.FilePath) && open &&
                !LauncherActivity.Open(store.FilePath),"accessible approval signal opens once");
            LauncherActivity.Report(store.FilePath,LauncherSignal.Done,"test");
            Idle("on");
            Pass(AutomationProperties.GetItemStatus(button)!="완료","activity expires");
            LauncherActivity.Report(store.FilePath,LauncherSignal.Attention,"test",()=>throw new Exception());
            LauncherPreferences.For(store,p=>p.Indicators=false);
            LauncherActivity.Update(store);
            Pass(!LauncherActivity.Watching && !LauncherActivity.Open(store.FilePath) &&
                AutomationProperties.GetItemStatus(button)=="","turning indicators off drops stale actions and stops sampling");
            window.Hide();
            LauncherActivity.Update(store);
            Pass(LauncherActivity.TrackedCount==0 && LauncherActivity.CachedProfiles==0,
                "hidden surfaces release tracking and do not cache profile preferences");
        }
        finally { window.Close(); app.Shutdown();root.Delete(true); }
    }
}
