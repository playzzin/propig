using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using ProPig.Habits;

internal static partial class LauncherFeatureChecks
{
    private static void DeckDisplay()
    {
        if(!DesktopLayerChecks.OnFixtureDesktop()) throw new InvalidOperationException();
        var root=Directory.CreateTempSubdirectory();
        var app=new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        app.Resources.MergedDictionaries.Add(new ResourceDictionary
            { Source=new Uri("pack://application:,,,/ProPig.Habits;component/HabitTheme.xaml") });
        _=new WidgetThemeResources(app);
        var store=new GeuttunDeckStore(root.FullName,"display",GeuttunDeckKind.XL);
        var page=store.AddPage("개발").ActivePageId;
        var launcher=store.LinkedLauncher;
        Save(launcher);
        var state=launcher.Read();
        var profile=state.ActiveProfileId;
        var source=state.Groups.Single();
        var destination=store.LinkPages().Single(p=>p.Page==page);
        launcher.LinkToDeck(state.Revision,profile,source.Id,destination,0,false);
        store.SetKey(page,1,new("집중","timer","25","#215D4C","clock"));
        store.SetKey(page,2,new("측정","stopwatch","","#3F5274","clock"));
        for(int i=0;i<5;i++) store.SetKey(page,3+i,GeuttunDeckMedia.All[i].ToKey());
        string[] labels=["그뚠뎃 사용 설명서와 긴 한글 이름이 있는 바로가기","자료실","검증 화면","변경 기록","이슈","일정","회의","스크랩",
            "시안","매출","재고","테스트","원격","예산","일지","도움말"];
        for(int i=0;i<labels.Length;i++) store.SetKey(page,i+8,new(labels[i],"web","https://example.invalid/"+i,
            new[]{"#325677","#265D52","#554478","#805445"}[i%4],new[]{"note","folder","globe","chart"}[i%4]));
        var view=new GeuttunDeckView(store,()=>true,_=>throw new InvalidOperationException());
        var host=new Window {Title="그뚠xl",WindowStyle=WindowStyle.None,ShowInTaskbar=false,Width=900,Height=600,
            Content=new Viewbox {Child=view,Stretch=System.Windows.Media.Stretch.Uniform}};
        try
        {
            view.Width=2560;view.Height=720;
            host.Show();
            Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
            host.UpdateLayout();
            var keys=((UniformGrid)view.FindName("Keys")).Children.OfType<Button>().Where(b=>b.IsVisible).ToArray();
            GeuttunDeckEditorFlowChecks.Capture(view,"deck-touch.png");
            Pass(view.ActualWidth==2560 && view.ActualHeight==720 && keys.Length>=24 &&
                keys.All(b=>b.ActualHeight>=44 && b.ActualWidth>=44),
                $"2560x720 WPF touch render {keys.Length} keys, smallest {keys.Min(b=>b.ActualWidth):F0}x{keys.Min(b=>b.ActualHeight):F0}");
            foreach (var (width,height) in new[]{(2048,576),(1707,480),(3840,2160)})
            {
                view.Width=width;
                view.Height=height;
                host.UpdateLayout();
                Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
                var visible=((UniformGrid)view.FindName("Keys")).Children.OfType<Button>().Where(b=>b.IsVisible).ToArray();
                Pass(visible.Length==keys.Length && visible.All(b=>b.ActualHeight>=44 && b.ActualWidth>=44),
                    $"{width}x{height} logical desktop, {visible.Length} accessible targets, min {visible.Min(b=>b.ActualWidth):F0}x{visible.Min(b=>b.ActualHeight):F0}");
                if(width==1707) GeuttunDeckEditorFlowChecks.Capture(view,"deck-scaled.png");
            }
            host.Hide();
            Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
            Pass(view.ActiveLiveTimerCount==0,"hidden time/volume keys stop sampling");
        }
        finally {host.Close();app.Shutdown();root.Delete(true);}
    }
}
