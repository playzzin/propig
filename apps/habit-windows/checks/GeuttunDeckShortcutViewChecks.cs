using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ProPig.Habits;

internal static class GeuttunDeckShortcutViewChecks
{
    internal static void Run(bool child)
    {
        if (!child) { DesktopLayerChecks.RunOnFixtureDesktop("--xl-shortcut-view-child"); return; }
        Check(DesktopLayerChecks.OnFixtureDesktop(),"Private Windows desktop required.");
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        app.Resources.MergedDictionaries.Add(new ResourceDictionary{Source=new Uri("pack://application:,,,/ProPig.Habits;component/HabitTheme.xaml")});
        _=new WidgetThemeResources(app);
        var directory=Directory.CreateTempSubdirectory("xl-keyboard-view-");
        var launches=0;var sends=0;
        var store=new GeuttunDeckStore(directory.FullName,null,GeuttunDeckKind.XL){ SendHotkey=(_,_)=>{sends++;return "✓";} }; // No OS sender is installed.
        var page=store.AddPage("바로 등록").ActivePageId;

        var view=new GeuttunDeckView(store,()=>true,_=>launches++,new GeuttunDeckLauncher(start:_=>launches++));
        var owner=new Window{Title="XL focused shortcut fixture",Width=580,Height=395,ShowInTaskbar=false,Content=view};
        var captures=Environment.GetEnvironmentVariable("PROPIG_XL_DESKTOP_CHECK_CAPTURES");
        Button Slot(int index)=>(Button)((UniformGrid)view.FindName("Keys")).Children[index];
        GeuttunDeckKey? Get(int index)=>store.Read().Pages.Single(p=>p.Id==page).Keys.GetValueOrDefault(index);
        var panel = (GroupBox)view.FindName("InspectorHost");
        try
        {
            owner.Show();owner.Activate();Pump();
            var anchor = Slot(0);
            var menu = anchor.ContextMenu!;
            menu.PlacementTarget = anchor;
            menu.IsOpen = true;
            Pump();
            var record = menu.Items.OfType<MenuItem>().Single(i => Equals(i.Header, "단축키"));
            menu.IsOpen = false;
            record.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, record));
            Pump();
            Check(panel.IsVisible && view.IsEditing && !owner.OwnedWindows.OfType<Window>().Any(w => w.IsVisible) &&
                Get(0) is null or { Action: "none", Target: "" }, "우클릭 단축키는 패널을 열고, 조합을 정하기 전에는 '동작 없음'으로 저장합니다.");
            var field = Visuals<GeuttunDeckShortcutField>(panel).Single();
            var capture = Name<Button>(field, "키보드로 단축키 입력");
            Press(capture);
            Check(capture.IsKeyboardFocused, "조합 입력 버튼이 키보드 초점을 받습니다.");
            var recorded = WithThreadModifiers(ModifierKeys.Control | ModifierKeys.Shift, () => KeyTo(capture, Key.K));
            Check(recorded.Handled && field.Value == "Ctrl+Shift+K" && Get(0)?.Target == "Ctrl+Shift+K" && sends == 0,
                "입력한 조합을 바로 저장하고 OS에는 보내지 않습니다.");
            CaptureIfRequested(field, captures, "xl-key-recording.png");
            Press(capture);
            var cancel = WithThreadModifiers(ModifierKeys.None, () => KeyTo(capture, Key.Escape));
            Check(cancel.Handled && field.Value == "Ctrl+Shift+K" && panel.IsVisible, "Esc는 조합 입력만 취소합니다.");
            var disarmed = WithThreadModifiers(ModifierKeys.None, () => KeyTo(capture, Key.F9));
            Check(!disarmed.Handled && field.Value == "Ctrl+Shift+K", "조합 입력을 시작하지 않으면 다른 키를 가로채지 않습니다.");
            Press(capture);
            Name<ComboBox>(field, "조합의 마지막 키").Focus();
            Pump();
            Check(!capture.IsKeyboardFocused && Equals(capture.Content, "키보드로 조합 입력"), "포커스를 옮기면 조합 입력을 끝냅니다.");
            Press((Button)view.FindName("Edit"));
            Check(Get(0) is { Action: "hotkey", Target: "Ctrl+Shift+K" } && sends == 0 && launches == 0,
                "편집이 끝나도 저장된 조합이 유지됩니다.");
            static DataObject Text(string format,string value){var d=new DataObject();d.SetData(format,value,false);return d;}
            void Drop(int slot,DataObject data){var task=view.RegisterFrom(slot,()=>data);Until(()=>task.IsCompleted);task.GetAwaiter().GetResult();}
            Drop(1,Text(DataFormats.UnicodeText,"Ctrl+C"));
            Check(Get(1) is {Action:"hotkey",Target:"Ctrl+C"}&&sends==0,"Dropping an existing known key combination registers it without sending Ctrl+C.");
            Drop(2,Text(DataFormats.Text,"Ctrl+Shift+K"));
            Check(Get(2) is {Action:"hotkey",Target:"Ctrl+Shift+K"},"Both plain text formats use the same custom chord model.");
            Drop(3,Text("text/uri-list","Ctrl+C"));
            Check(Get(3)==null&&((TextBlock)view.FindName("Feedback")).Text.StartsWith('!'),"URI lists accept URIs only.");
            Drop(3,Text(DataFormats.UnicodeText,"Ctrl+Alt+Delete"));
            Check(Get(3)==null&&sends==0&&launches==0,"An invalid/reserved chord is declined without any system or shell action.");
            owner.Width=395;owner.Height=330;Pump();
            Drop(0,Text(DataFormats.UnicodeText,"https://example.test/new"));
            var undo = (Button)view.FindName("UndoNotice");
            Check(undo.IsVisible && Get(0)?.Action == "web", "좁은 창에서도 키를 즉시 교체하고 실행 취소를 표시합니다.");
            CaptureIfRequested(view, captures, "xl-compact-registration.png");
            Press(undo);
            Check(Get(0)?.Target == "Ctrl+Shift+K", "실행 취소로 기존 조합을 복원합니다.");
            Console.WriteLine("PASS XL 단축키 입력과 자동 저장, Esc와 초점 이동, 텍스트 등록 및 교체 실행 취소");
        }
        finally{owner.Close();app.Shutdown();directory.Delete(true);}
    }

    // SetKeyboardState affects only this isolated fixture thread's input queue. It does not inject
    // key events, change global keyboard state, install hooks, switch desktops, or call SendInput.
    private static T WithThreadModifiers<T>(ModifierKeys wanted,Func<T> input)
    {
        var original=new byte[256];
        Check(GetKeyboardState(original),"Read fixture thread keyboard table.");
        var local=(byte[])original.Clone();
        foreach(var code in new[]{0x10,0x11,0x12,0xa0,0xa1,0xa2,0xa3,0xa4,0xa5,0x5b,0x5c})local[code]=0;
        if(wanted.HasFlag(ModifierKeys.Control))local[0x11]=local[0xa2]=128;
        if(wanted.HasFlag(ModifierKeys.Shift))local[0x10]=local[0xa0]=128;
        try
        {
            Check(SetKeyboardState(local)&&Keyboard.Modifiers==wanted,"Set modifiers only in the fixture thread.");
            return input();
        }
        finally{Check(SetKeyboardState(original),"Restore fixture thread keyboard table.");}
    }
    [DllImport("user32.dll")] [return:MarshalAs(UnmanagedType.Bool)] private static extern bool GetKeyboardState([Out] byte[] state);
    [DllImport("user32.dll")] [return:MarshalAs(UnmanagedType.Bool)] private static extern bool SetKeyboardState(byte[] state);
    private static KeyEventArgs KeyTo(Button capture,Key key)
    {
        var e=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(capture),Environment.TickCount,key)
            {RoutedEvent=Keyboard.PreviewKeyDownEvent,Source=capture};capture.RaiseEvent(e);return e;
    }
    private static IEnumerable<T> Visuals<T>(DependencyObject element) where T:DependencyObject
    {
        if(element is T match)yield return match;
        for(var i=0;i<VisualTreeHelper.GetChildrenCount(element);i++)
            foreach(var child in Visuals<T>(VisualTreeHelper.GetChild(element,i)))yield return child;
    }
    private static T Name<T>(DependencyObject root,string name) where T:DependencyObject =>
        Visuals<T>(root).Single(e=>AutomationProperties.GetName(e)==name);
    private static void Press(Button button)=>button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent,button));
    private static void Pump()=>Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
    private static void Until(Func<bool> ok){var limit=DateTime.UtcNow.AddSeconds(8);while(!ok()&&DateTime.UtcNow<limit){Pump();Thread.Sleep(10);}Check(ok(),"Timed out waiting for the isolated input flow.");}
    private static void Check(bool value,string what){if(!value)throw new InvalidOperationException(what);}
    private static void CaptureIfRequested(FrameworkElement visual,string? path,string name)
    {
        if(string.IsNullOrWhiteSpace(path))return;
        Directory.CreateDirectory(path);visual.UpdateLayout();
        var image=new RenderTargetBitmap((int)Math.Ceiling(visual.ActualWidth),(int)Math.Ceiling(visual.ActualHeight),96,96,PixelFormats.Pbgra32);
        image.Render(visual);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(image));
        using var output=File.Create(Path.Combine(path,name));png.Save(output);
    }
}
