using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using ProPig.Habits;

internal static partial class QuickLauncherChecks
{
    internal static void FirstUse()
    {
        if(!DesktopLayerChecks.OnFixtureDesktop()) throw new InvalidOperationException();
        var root=Directory.CreateTempSubdirectory();
        var app=new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        app.Resources.MergedDictionaries.Add(new ResourceDictionary
            { Source=new Uri("pack://application:,,,/ProPig.Habits;component/HabitTheme.xaml") });
        _=new WidgetThemeResources(app);
        var store=new QuickLauncherStore(root.FullName,"first-use");
        var sent=new ConcurrentQueue<ProcessStartInfo>();
        using var dock=new QuickLauncherView(store,()=>true,sent.Enqueue,_=>throw new InvalidOperationException());
        dock.ConfigureDock(dock.SetDockFolded,()=>{},()=>{},()=>{},()=>{},_=>{});
        var host=new Window { Content=dock,Width=750,Height=755,WindowStyle=WindowStyle.None,ShowInTaskbar=false };
        try
        {
            var clock=Stopwatch.StartNew();
            host.Show();
            Until(()=>Locate<ButtonBase>(dock,"QuickLauncherEmpty-1")?.IsVisible==true);
            Click(Find<ButtonBase>(dock,"QuickLauncherEmpty-1"));
            var sheet=Manager(dock,"QuickLauncherInput");
            Check(Find<ButtonBase>(sheet,"QuickLauncherWorkspaceHere").IsVisible,"New workspace entry in vacant slot.");
            Find<TextBox>(sheet,"QuickLauncherInput").Text=FirstUrl;
            Click(Find<ButtonBase>(sheet,"QuickLauncherSubmit"));
            Until(()=>store.Read().Groups.Count==1);
            CloseManager(dock);
            var id=store.Read().Groups.Single().Id;
            Click(Find<ButtonBase>(dock,"QuickLauncherRun-"+id));
            Until(()=>sent.Count==1);
            Check(sent.Single().FileName==FirstUrl && clock.Elapsed.TotalSeconds<60,"first use click capture");
            Console.WriteLine($"PASS automated blank profile first click, add and mock launch in {clock.ElapsedMilliseconds} ms");
            Until(()=>Find<ButtonBase>(dock,"QuickLauncherRun-"+id).IsEnabled);
            var trigger=OpenCharacterMenu(dock);
            Until(()=>trigger.ContextMenu?.IsOpen==true);
            var tools=trigger.ContextMenu!.Items.OfType<MenuItem>().Single(m=>m.Header?.ToString()=="작업 환경 · 도구");
            tools.IsSubmenuOpen=true;
            Until(()=>tools.Items.OfType<MenuItem>().First().IsVisible);
            Check(tools.Items.OfType<MenuItem>().First().Header?.ToString()=="현재 작업 환경 저장…","workspace first item");
            GeuttunDeckEditorFlowChecks.Capture(tools.Items.OfType<MenuItem>().First(),"workspace-command.png");
            trigger.ContextMenu.IsOpen=false;
            // Operate the actual WPF picker with a virtual display and a synthetic window. No real app is started.
            var screen=new WindowsLaunchMonitor.Display("a".PadLeft(32,'0'),"test","왼쪽",1,true,
                new(0,0,2560,1440),new(0,0,2560,1400));
            var item=store.Read().Groups[0].Items[0];
            var scan=new WorkspaceScan([screen],[new(1,1,DateTime.UnixEpoch,item,LauncherWorkspace.Digest("fixture"),
                "청연 ERP",new(screen.Id,.1,.1,.8,.7,1))],true);
            Dispatcher.CurrentDispatcher.InvokeAsync(()=>
            {
                var picker=app.Windows.OfType<ProPigWindow>().Single(w=>w.Title=="현재 작업 환경 저장");
                var select=Descendants(picker).OfType<CheckBox>().First(b=>b.Content?.ToString()=="");
                select.IsChecked=true;
                select.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                picker.UpdateLayout();
                GeuttunDeckEditorFlowChecks.Capture(picker,"workspace-picker.png");
                Click(Descendants(picker).OfType<Button>().Single(b=>b.Content?.ToString()=="저장"));
            },DispatcherPriority.ApplicationIdle);
            var selected=WorkspacePicker.Show(host,store,store.Read(),null,scan);
            Check(selected?.Plan.Seats.Single()?.Frame.Display==screen.Id && store.Read().Groups.Count==1 && sent.Count==1,
                "review before persistence");
            Console.WriteLine("PASS workspace picker visible, no side effects until confirmed");
        }
        finally {host.Close();app.Shutdown();root.Delete(true);}
    }
}
