using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using ProPig.Habits;

internal static partial class LauncherFeatureChecks
{
    private static void Search()
    {
        if(!DesktopLayerChecks.OnFixtureDesktop()) throw new InvalidOperationException();
        var root=Directory.CreateTempSubdirectory();
        var app=new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        app.Resources.MergedDictionaries.Add(new ResourceDictionary
            { Source=new Uri("pack://application:,,,/ProPig.Habits;component/HabitTheme.xaml") });
        _=new WidgetThemeResources(app);
        var host=new Window { Width=420,Height=500 };
        try
        {
            var store=new QuickLauncherStore(root.FullName,"search");
            var s=store.Add(0,null,"영상 제작",[new("청연 ERP","web","https://fixture.invalid/erp"),
                new("Codex","web","https://fixture.invalid/code")]);
            s=store.Add(s.Revision,null,"AI 회의",[new("회의","web","https://fixture.invalid/talk")]);
            var rows=ProgramLibrary.Index(s);
            Pass(new[]{"ㅊㅇ","ㅋㄷㅅ","영상","회의"}.All(q=>DeckMatch.Filter(rows,q).Any()) &&
                DeckMatch.Filter(rows,"ㅋㄷㅅ").First().Member==1 && rows.Count(m=>m.Member==null)==1,
                "finder Hangul, group vs individual results");
            Pass(LauncherPreferences.Conflict("Ctrl+Alt+Shift+F7",null)!=null &&
                LauncherPreferences.Conflict("Ctrl+Alt+K",null)==null,"search shortcut conflicts");
            host.Show();
            var samples=new List<double>();
            bool focus=true;
            DeckMatch? choice=null;
            for(int i=0;i<31;i++)
            {
                var watch=Stopwatch.StartNew();
                var finder=new DeckFinder(ProgramLibrary.Index(s),"기본",(m,_)=>choice=m,store,()=>true,true);
                host.Content=finder;
                var input=(TextBox)finder.FindName("Query");
                host.UpdateLayout();
                Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.ContextIdle);
                samples.Add(watch.Elapsed.TotalMilliseconds);
                focus &= input.IsKeyboardFocused;
                if(i==30)
                {
                    input.Text="ㅋㄷㅅ";
                    GeuttunDeckInspectorChecks.SendKey(input,Key.Enter,ModifierKeys.Control,imeProcessed:true);
                    Pass(choice==null,"IME Enter ignored");
                    GeuttunDeckInspectorChecks.SendKey(input,Key.Enter,ModifierKeys.Control);
                    Pass(choice is {Member:1,Execute:true},"Ctrl Enter selected member only");
                }
                host.Content=null;
            }
            var warm=samples.Skip(1).Order().ToArray();
            Console.WriteLine($"INFO search cold {samples[0]:F1} ms, warm n=30 median {(warm[14]+warm[15])/2:F1} ms p95 {warm[28]:F1} ms, actual keyboard focus {focus}");
            store.AddProfile(s.Revision,"추가");
            var all=store.UnifiedIndex(default);
            Pass(all.Any(x=>x.Launcher && x.ProfileId=="default") && all.Any(x=>!x.Launcher),"cross-profile deck and launcher index");
        }
        finally { host.Close();app.Shutdown();root.Delete(true); }
    }
}
