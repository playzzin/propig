using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using ProPig.Habits;

internal static class WorkspaceQuickToolsChecks
{
    internal static bool TryRun(string[] args)
    {
        if (args is ["--widget-quick-tools"]) Run();
        else if (args is ["--widget-quick-tools-child", var path]) DesktopLayerChecks.RunSta(() => CheckOnDesktop(path));
        else return false;
        return true;
    }
    internal static void Run()
    {
        // Chromium can retain Cookies/LOCK until the WPF process has fully exited.
        // Only the parent owns cleanup, including when controller initialization fails.
        var root = Directory.CreateTempSubdirectory("propig-quick-tools-");
        try
        {
            var arguments = $"--widget-quick-tools-child \"{root.FullName}\"";
            if (DesktopLayerChecks.CanUseInteractiveWebViewFixture)
                DesktopLayerChecks.RunOnInteractiveFixtureDesktop(arguments, 90000);
            else DesktopLayerChecks.RunOnFixtureDesktop(arguments, 90000);
        }
        finally { WidgetInteractionChecks.DeleteProfile(root); }
    }

    private static void CheckOnDesktop(string path)
    {
        var root = new DirectoryInfo(path);
        Check((DesktopLayerChecks.OnFixtureDesktop() || DesktopLayerChecks.CanUseInteractiveWebViewFixture) &&
            root.Parent is { } parent && Path.TrimEndingDirectorySeparator(parent.FullName).Equals(
                Path.TrimEndingDirectorySeparator(Path.GetTempPath()), StringComparison.OrdinalIgnoreCase) &&
            root.Name.StartsWith("propig-quick-tools-", StringComparison.Ordinal) &&
            !root.Attributes.HasFlag(FileAttributes.ReparsePoint) && !root.EnumerateFileSystemInfos().Any(),
            "Quick tools require the empty disposable browser profile.");
        var sizes = WidgetPresentation.Sizes(WidgetEntry.ForSurface(DesktopSurface.Calculator));
        Check(sizes[0].Size == new Size(240,230) && sizes[1].Size == new Size(292,300) && sizes[2].Size.Width >= 600,
            "A new calculator should open as a small keypad while the complete calculator has a wide option.");
        using var block=new Socket(AddressFamily.InterNetwork,SocketType.Stream,ProtocolType.Tcp){ ExclusiveAddressUse=true };
        block.Bind(new IPEndPoint(IPAddress.Loopback,0));
        var proxy="http://"+block.LocalEndPoint;
        HttpClient.DefaultProxy=new WebProxy(proxy);
        var browserPath=Path.Combine(root.FullName,"BrowserFixture");
        Environment.SetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER",browserPath);
        Environment.SetEnvironmentVariable("WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS",
            $"--disable-background-networking --disable-quic --proxy-bypass-list=<-loopback> --proxy-server={proxy}");
        var app=new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source=new Uri("pack://application:,,,/ProPig.Habits;component/HabitTheme.xaml") });
        var sessions=0;
        var controller=new HabitApp(root.FullName,createWidgetSession:(_,_)=>{sessions++;throw new InvalidOperationException("Unexpected login.");}, widgetCatalog: LegacyWidgetFixtures.Catalog);
        controller.Attach(app,startup:true);
        Exception? failure=null;
        app.Startup+=(_,_)=>app.Dispatcher.InvokeAsync(async () =>
        {
            try
            {
                await Until(()=>controller.SessionRestored,"Guest did not restore.");
                CheckMath();
                controller.ActivatePanel("calculator");
                await Until(()=>app.Windows.OfType<ProPigWindow>().Any(w=>Children<CalculatorWidget>(w).Any()),"Guest calculator did not open.");
                var window=app.Windows.OfType<ProPigWindow>().Single(w=>Children<CalculatorWidget>(w).Any());
                window.Width=240;window.Height=230;await Idle();
                var calc=Children<CalculatorWidget>(window).Single();
                foreach (var symbol in new[]{"1","2","Plus","3"}) Click(Id<Button>(calc,"QuickCalcKey"+symbol));
                Click(Id<Button>(calc,"QuickCalcEquals"));
                var field=Id<TextBox>(calc,"QuickCalcInput");
                Check(field.Text=="15" && Hit(window,Id<Button>(calc,"QuickCalcKeyClear")) && Hit(window,Id<Button>(calc,"QuickCalcKeyPlus")) &&
                    Hit(window,field) && Math.Abs(window.ActualWidth-240)<=1,"Real guest window keypad and input fit the supported minimum.");
                Click(Id<Button>(calc,"QuickCalcFull"));await Idle();
                Check(!Children<WebView2>(window).Any() && !Directory.Exists(browserPath) && sessions==0 &&
                    Id<TextBlock>(calc,"QuickCalcStatus").Text.Contains("로그인"),"Guest arithmetic and the full-view guard must never create a browser profile/session.");
                Check(!WidgetEntry.ById("sticky-notes")!.CanOpen(null) && !WidgetEntry.ById("bookmarks")!.CanOpen(null),
                    "Bookmark and sticky write/read permissions remain account-scoped.");
                window.RequestClose();
                await CheckCalculatorControls();
                await CheckFind(browserPath);
            }
            catch(Exception error){failure=error;}
            finally {app.Shutdown();}
        });
        app.Run();
        if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
    }
    private static void CheckMath()
    {
        foreach(var (expression,expected) in new[]{("2+3*4","14"),(" ( 2+3 ) ×4 ","20"),(".5+0.25","0.75"),("7−9","-2"),
            ("−(-4)÷2","2"),("1/8","0.125"),("10/2*3","15"),("1 / 3 * 0","0"),("1.01-0.99","0.02")})
            Check(QuickCalculation.Evaluate(expression,out var value,out _) && value==expected,"Incorrect decimal precedence or result for "+expression);
        foreach(var bad in new[]{"1/0","1++","(1+2","2 3","1e3","1.2.3","2(3)","a",".","1\0+2",new string('9',150),
            new string('(',22)+"1"+new string(')',22),"79228162514264337593543950335 + 1"})
            Check(!QuickCalculation.Evaluate(bad,out _,out var message) && message.Length>0,"Invalid expression escaped validation.");
    }
    private static async Task CheckCalculatorControls()
    {
        var current=true;var created=0;string? copied=null;Action? retry=null;
        using var calc=new CalculatorWidget(()=>current,onRetry=>{created++;retry=onRetry;return new Border();},text=>copied=text);
        var w=new Window{Width=266,Height=252,Content=calc,ShowInTaskbar=false};w.Show();await Idle();
        var field=Id<TextBox>(calc,"QuickCalcInput");field.Text="3*(5+1)";field.Focus();
        KeyPress(field,Key.Enter);
        Check(field.Text=="18","Keyboard evaluates the visible equation.");
        Click(Id<Button>(calc,"QuickCalcKeyMultiply"));Click(Id<Button>(calc,"QuickCalcKey2"));Click(Id<Button>(calc,"QuickCalcCopy"));
        Check(copied=="36" && field.Text=="36","Operators continue from a result and copy only on request.");
        field.Text="4/0";KeyPress(field,Key.Enter);
        Check(field.Text=="4/0" && Id<TextBlock>(calc,"QuickCalcStatus").Text.Contains("0으로"),"Invalid inputs remain editable.");
        KeyPress(field,Key.Escape);field.Text="12−1";
        Click(Id<Button>(calc,"QuickCalcFull"));Check(created==1,"Only an explicit request creates the original full view.");
        var stale=retry!;stale();Check(created==2,"Full-view retry only recreates that full view.");stale();
        Click(Id<Button>(calc,"QuickCalcBack"));Check(created==2 && field.Text=="12−1","Back preserves the current expression. Old retry cannot affect the replacement.");
        current=false;Click(Id<Button>(calc,"QuickCalcFull"));Click(Id<Button>(calc,"QuickCalcCopy"));
        Check(created==2 && copied=="36","An old account's view cannot start a session or copy an old result.");
        w.Close();
        Console.WriteLine("PASS calculator: real offline guest route, no browser or auth, decimals, typing, keypad, copy, invalid inputs, and full view.");
    }
    private static async Task CheckFind(string path)
    {
        using var web=new WebView2();var consent=true;MemoWindowTarget? opened=null;
        CoreWebView2? Current()=>consent ? web.CoreWebView2 : null;
        using var tools=new WorkspaceQuickBar(Current,t=>opened=t);
        var panel=new DockPanel();DockPanel.SetDock(tools,Dock.Top);panel.Children.Add(tools);panel.Children.Add(web);
        var w=new ProPigWindow("개인 도구 검사",240,230,"검사"){Content=panel,MinWidth=240,MinHeight=230,ShowInTaskbar=false};
        w.UseWidgetFrame();
        w.Show();await Idle();
        var add=Id<Button>(tools,"QuickNewSticky");
        Click(add);Check(opened==null && !add.IsEnabled && Id<TextBlock>(tools,"QuickToolsConnection").IsVisible,
            "Unconnected sticky and bookmark pages explain their state and do not create anything.");
        var env=await CoreWebView2Environment.CreateAsync(null,path);
        await web.EnsureCoreWebView2Async(env);
        var proc=Process.GetProcessById((int)web.CoreWebView2.BrowserProcessId);
        var pid=proc.Id;var birth=proc.StartTime.ToUniversalTime().Ticks;proc.Dispose();
        try
        {
            var loaded=new TaskCompletionSource<bool>();
            web.NavigationCompleted+=(_,e)=>loaded.TrySetResult(e.IsSuccess);
            web.NavigateToString("<!doctype html><meta charset=utf-8><p>fixture-work one</p><p>fixture-work two</p><p>fixture-work three</p>");
            Check(await loaded.Task.WaitAsync(TimeSpan.FromSeconds(12)),"Synthetic local document did not load.");
            tools.Availability(true);await Idle();
            Check(Math.Abs(w.ActualWidth-240)<=1 && Math.Abs(w.ActualHeight-230)<=1 && Hit(w,add) && Hit(w,Id<Button>(tools,"QuickFindOpen")),
                "The sticky and search shortcuts fit on one row in the minimum-sized widget frame.");
            Click(add);Check(opened is {Creation:true} && Guid.TryParse(opened.Id,out _),"Explicit new sticky opens one unsaved standard note target.");
            var old=opened;
            var opener=Id<Button>(tools,"QuickFindOpen");Click(opener);await Idle();
            var query=Id<TextBox>(tools,"QuickFindInput");Check(query.IsVisible && Hit(w,query),"The find input is accessible in a small window.");
            query.Text="fixture-work";KeyPress(query,Key.Enter);
            var count=Id<TextBlock>(tools,"QuickFindCount");
            await Until(()=>count.Text.Contains("일치 3개"),"The WebView find API did not report the three matches.");
            var first=count.Text;Check(Hit(w,Id<Button>(tools,"QuickFindNext")) && Hit(w,Id<Button>(tools,"QuickFindPrevious")) &&
                Hit(w,Id<Button>(tools,"QuickFindClose")),"Previous, next and close remain within the smallest search bar.");
            Click(Id<Button>(tools,"QuickFindNext"));
            await Until(()=>count.Text!=first,"Next must move the active match.");
            Click(Id<Button>(tools,"QuickFindPrevious"));await Until(()=>count.Text==first,"Previous should return to the first match.");
            query.Text="no-match-in-this-page";Click(Id<Button>(tools,"QuickFindSubmit"));
            await Until(()=>count.Text.Contains("없어요"),"A missing match must be reported.");
            tools.Availability(false,true);
            Check(query.Text=="" && !query.IsVisible && !Id<Button>(tools,"QuickFindOpen").IsEnabled && !count.IsVisible,
                "Failed or replaced documents clear the search term, results and previous availability.");
            tools.Availability(true);consent=false;Click(add);Check(opened==old && !add.IsEnabled,"Stale session must not open another user's sticky editor.");
            using var justBookmarks=new WorkspaceQuickBar(Current,null);
            Check(!Children<Button>(justBookmarks).Any(b=>AutomationProperties.GetAutomationId(b)=="QuickNewSticky"),
                "Bookmarks exposes page search only. It does not create notes or collect bookmark records.");
            Console.WriteLine("PASS sticky/bookmarks: account guards, one unsaved sticky, genuine isolated WebView2 page search, previous/next and no-result cleanup.");
        }
        finally
        {
            tools.Dispose();panel.Children.Remove(web);web.Dispose();w.Close();
            await WidgetOfflinePageChecks.WaitForBrowserExit(pid,birth);
        }
    }
    private static void Check(bool ok,string message){if(!ok)throw new InvalidOperationException(message);}
    private static Task Idle()=>Dispatcher.CurrentDispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle).Task;
    private static async Task Until(Func<bool> ok,string message)
    {for(int i=0;i<290;i++){await Idle();if(ok())return;await Task.Delay(25);}throw new TimeoutException(message);}
    private static IEnumerable<T> Children<T>(DependencyObject root) where T:DependencyObject
    {for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++){var child=VisualTreeHelper.GetChild(root,i);if(child is T t)yield return t;foreach(var other in Children<T>(child))yield return other;}}
    private static T Id<T>(DependencyObject p,string id) where T:FrameworkElement => Children<T>(p).Single(e=>AutomationProperties.GetAutomationId(e)==id);
    private static bool Hit(Window w,FrameworkElement e)
    {
        var p=e.TranslatePoint(new Point(e.ActualWidth/2,e.ActualHeight/2),w);
        for(var hit=w.InputHitTest(p) as DependencyObject;hit!=null;hit=VisualTreeHelper.GetParent(hit)) if(ReferenceEquals(hit,e))return true;
        return false;
    }
    private static void Click(ButtonBase b)=>b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent,b));
    private static void KeyPress(TextBox box,Key key)=>box.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(box)!,
        Environment.TickCount,key){RoutedEvent=Keyboard.PreviewKeyDownEvent});
}
