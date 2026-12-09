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
        void Edit(int slot,Action<Window> input)
        {
            var anchor=Slot(slot);var menu=anchor.ContextMenu!;
            menu.PlacementTarget=anchor;menu.IsOpen=true;Pump();
            var record=menu.Items.OfType<MenuItem>().Single(i=>Equals(i.Header,"키보드 단축키 기록…"));
            menu.IsOpen=false;
            Exception? failure=null;
            var prepare=Dispatcher.CurrentDispatcher.BeginInvoke(()=>
            {
                var dialog=app.Windows.OfType<Window>().Single(w=>w.Owner==owner);
                try {input(dialog);}
                catch(Exception error){failure=error;}
                finally{if(dialog.IsVisible) dialog.Close();}
            },DispatcherPriority.ContextIdle);
            record.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent,record));Pump();
            Check(prepare.Status==DispatcherOperationStatus.Completed,"The context menu opens the native modal shortcut editor.");
            if(failure!=null)throw new InvalidOperationException("Failed to test the focused keyboard editor.",failure);
        }
        try
        {
            owner.Show();owner.Activate();Pump();
            Edit(0,dialog=>
            {
                var field=Visuals<GeuttunDeckShortcutField>(dialog).Single();
                var capture=Name<Button>(field,"키보드로 단축키 입력");
                Press(capture);Check(capture.IsKeyboardFocused,"The recorder owns actual WPF keyboard focus.");
                var recorded=WithThreadModifiers(ModifierKeys.Control|ModifierKeys.Shift,()=>KeyTo(capture,Key.K));
                Check(recorded.Handled&&field.Value=="Ctrl+Shift+K"&&sends==0,"Recording consumes the combination without sending it to the OS.");
                Press(capture);var cancel=WithThreadModifiers(ModifierKeys.None,()=>KeyTo(capture,Key.Escape));
                Check(cancel.Handled&&field.Value=="Ctrl+Shift+K"&&dialog.IsVisible,"Escape disarms the capture without saving or closing the editor.");
                var disarmed=WithThreadModifiers(ModifierKeys.None,()=>KeyTo(capture,Key.F9));
                Check(!disarmed.Handled&&field.Value=="Ctrl+Shift+K","An unarmed field does not monitor other keys.");
                Press(capture);Name<ComboBox>(field,"조합의 마지막 키").Focus();Pump();
                Check(!capture.IsKeyboardFocused&&Equals(capture.Content,"키보드로 조합 입력"),"Leaving the recorder cancels capture.");
                Press(Name<Button>(dialog,"취소"));
            });
            Check(Get(0)==null && sends==0&&launches==0,"Cancelling the editor preserves the slot and executes nothing.");
            Edit(0,dialog=>
            {
                var field=Visuals<GeuttunDeckShortcutField>(dialog).Single();
                var capture=Name<Button>(field,"키보드로 단축키 입력");
                Press(capture);
                WithThreadModifiers(ModifierKeys.Control|ModifierKeys.Shift,()=>KeyTo(capture,Key.K));
                CaptureIfRequested(field,captures,"xl-key-recording.png");
                Press(Name<Button>(dialog,"저장"));
            });
            Check(Get(0) is {Action:"hotkey",Target:"Ctrl+Shift+K"}&&sends==0&&launches==0,"Saving stores the canonical key without executing it.");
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
            Check(((Border)view.FindName("RegistrationPrompt")).IsVisible,"Occupied slot offers replacement.");
            CaptureIfRequested(view,captures,"xl-compact-registration.png");
            Press((Button)view.FindName("KeepKey"));Check(Get(0)?.Target=="Ctrl+Shift+K","Compact confirmation can be cancelled.");
            Console.WriteLine("PASS XL native shortcut field: focus, record Ctrl+Shift+K, Escape/blur/cancel/save, plain-text chord registration, zero sends/launches.");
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
