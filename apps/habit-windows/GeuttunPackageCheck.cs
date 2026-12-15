using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Threading;

namespace ProPig.Habits;

// A self-contained installation can verify its own resources before single-instance
// activation. No application controller, login, registration, executable target or input.
internal static class GeuttunPackageCheck
{
    internal const string Argument="--check-geuttun-package";
    internal static int Run()
    {
        var name=new StringBuilder(128);
        const string prefix="ProPig.WidgetChecks.";
        if(!GetUserObjectInformation(GetThreadDesktop(GetCurrentThreadId()),2,name,name.Capacity*2,out _) ||
            !name.ToString().StartsWith(prefix,StringComparison.Ordinal) ||
            !Guid.TryParseExact(name.ToString()[prefix.Length..],"N",out _)) return 2;
        var root=Directory.CreateTempSubdirectory("geuttun-smoke-");
        var app=new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
        try
        {
            app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source=new Uri("pack://application:,,,/HabitTheme.xaml") });
            _=new WidgetThemeResources(app);
            foreach(var (id,_) in QuickLauncherSkins.Mascots)
            {
                if(id=="none") continue; // The hidden character is deliberately imageless.
                using var image=Application.GetResourceStream(new Uri($"pack://application:,,,/Assets/Launcher/{id}.png")).Stream;
                if(image.Length==0) return 3;
            }
            bool launcher=QuickLauncherEntry.IsEntry(Environment.ProcessPath);
            var store=new QuickLauncherStore(root.FullName,"package-check");
            using var dock=launcher?new QuickLauncherView(store,()=>true,_=>throw new InvalidOperationException(),
                _=>throw new InvalidOperationException()):null;
            dock?.ConfigureDock(dock.SetDockFolded,()=>{},()=>{},()=>{},()=>{},_=>{});
            FrameworkElement view=launcher?dock!:new GeuttunDeckView(store.LinkedDeck,()=>true,_=>throw new InvalidOperationException());
            var host=new Window { Content=view,Width=900,Height=580,ShowInTaskbar=false,ShowActivated=false,IsEnabled=false };
            host.Show();
            Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
            host.UpdateLayout();
            bool visible=view.IsLoaded && view.ActualWidth>0 && view.ActualHeight>0;
            host.Close();
            if(!visible) return 4;
            Console.WriteLine(launcher?"READY launcher":"READY deck");
            return 0;
        }
        finally
        {
            app.Shutdown();
            root.Delete(true);
        }
    }

    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    private static extern bool GetUserObjectInformation(nint handle,int index,StringBuilder name,int size,out int needed);
    [DllImport("user32.dll")] private static extern nint GetThreadDesktop(uint threadId);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
}
