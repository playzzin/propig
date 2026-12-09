using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ProPig.Habits;

internal static class GeuttunDeckEditorFlowChecks
{
    internal static void Run(bool child)
    {
        if (!child) { DesktopLayerChecks.RunOnFixtureDesktop("--xl-editor-flow-child"); return; }
        Check(DesktopLayerChecks.OnFixtureDesktop(),"Private fixture desktop required.");
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        var app = new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source=new Uri("pack://application:,,,/ProPig.Habits;component/HabitTheme.xaml") });
        _=new WidgetThemeResources(app);
        var root=Directory.CreateTempSubdirectory("xl-editor-flow-");
        var runs=0;
        var store=new GeuttunDeckStore(root.FullName,null,GeuttunDeckKind.XL){SendHotkey=(_,_)=>{runs++;return "✓";}};
        var page=store.AddPage("모아보기").ActivePageId;
        var other=store.AddPage("회의 자료").ActivePageId;
        store.SelectPage(page);
        var path=Path.Combine(root.FullName,"fixture-art.png");
        using(var asset=Application.GetResourceStream(new Uri("pack://application:,,,/ProPig.Habits;component/Assets/ProPig.png"))!.Stream)
        using(var output=File.Create(path))asset.CopyTo(output);
        var art=GeuttunDeckArtwork.Import(path);
        var decorated=new GeuttunDeckKey("내 사진","web","https://example.test/kit","#40586A","globe",art);
        store.SetKey(page,8,decorated);
        var view=new GeuttunDeckView(store,()=>true,_=>runs++,new GeuttunDeckLauncher(start:_=>runs++));
        var host=new Window{Title="Private XL editor",Width=560,Height=395,Content=view,ShowInTaskbar=false};
        GeuttunDeckKey? Key(int slot)=>store.Read().Pages.Single(p=>p.Id==page).Keys.GetValueOrDefault(slot);
        void Edit(int index,Action<ProPigWindow> drive)
        {
            var entry=(Button)((UniformGrid)view.FindName("Keys")).Children[index];
            Exception? failure=null;
            var operation=Dispatcher.CurrentDispatcher.BeginInvoke(()=>
            {
                var dialog=app.Windows.OfType<ProPigWindow>().Single(w=>w.Owner==host);
                try{drive(dialog);}
                catch(Exception error){failure=error;}
                finally{if(dialog.IsVisible)dialog.Close();}
            },DispatcherPriority.ContextIdle);
            // Enter the editor explicitly, including when the existing key is runnable.
            var menu=entry.ContextMenu!;menu.PlacementTarget=entry;menu.IsOpen=true;
            var edit=menu.Items.OfType<MenuItem>().Single(i=>Equals(i.Header,$"{index+1}번 키 편집…"));
            menu.IsOpen=false;
            edit.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent,edit));Pump();
            Check(operation.Status==DispatcherOperationStatus.Completed,"Modal editor opened.");
            if(failure!=null)throw new InvalidOperationException("XL key editor check failed.",failure);
        }
        try
        {
            host.Show();host.Activate();Pump();
            Edit(7,dialog=>
            {
                dialog.Width=315;dialog.Height=555;Pump();
                var finder=Name<TextBox>(dialog,"동작 또는 대상 검색");
                var action=Name<ComboBox>(dialog,"키 동작");
                Check(action.Items.Groups?.OfType<CollectionViewGroup>().Select(g=>g.Name).Distinct().Count()==5,"Action selector exposes five real groups.");
                KeyEventArgs SearchKey(UIElement target, System.Windows.Input.Key key)
                {
                    var args = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(target), Environment.TickCount, key)
                        { RoutedEvent=Keyboard.PreviewKeyDownEvent, Source=target };
                    target.RaiseEvent(args);
                    return args;
                }
                finder.Focus();finder.Text="없는 동작 975";Pump();
                Check(SearchKey(finder,System.Windows.Input.Key.Enter).Handled && dialog.IsVisible && Key(7)==null,"No-result Enter cannot submit the draft.");
                finder.Text="시계";Pump();
                SearchKey(finder,System.Windows.Input.Key.ImeProcessed);
                var composition=new TextComposition(InputManager.Current,finder,"시");
                finder.RaiseEvent(new TextCompositionEventArgs(Keyboard.PrimaryDevice,composition) { RoutedEvent=TextCompositionManager.PreviewTextInputStartEvent });
                SearchKey(finder,System.Windows.Input.Key.Enter);
                Check(finder.Text=="시계"&&Key(7)==null,"Enter during Korean composition never chooses a result or saves the form.");
                finder.RaiseEvent(new TextCompositionEventArgs(Keyboard.PrimaryDevice,composition) { RoutedEvent=TextCompositionManager.TextInputEvent });
                finder.Text="시계";Pump();
                SearchKey(finder,System.Windows.Input.Key.Down);Pump();
                var firstMatch=Id<Button>(dialog,"XLActionResult-widget-clock");
                Check(firstMatch.IsKeyboardFocused,"Down enters keyboard-accessible search results.");
                SearchKey(firstMatch,System.Windows.Input.Key.Escape);Pump();
                Check(finder.IsKeyboardFocused&&finder.Text==""&&dialog.IsVisible,"Escape closes only the search results.");
                finder.Text="시계";Pump();
                Check(finder.IsKeyboardFocused && Id<Button>(dialog,"XLActionResult-widget-clock").IsVisible,"Korean target search does not steal typing focus.");
                Capture(dialog,"xl-editor-search.png");
                Press(Id<Button>(dialog,"XLActionResult-widget-clock"));
                Check((Name<ComboBox>(dialog,"열 위젯").SelectedItem as ComboBoxItem)?.Tag as string=="clock"&&Key(7)==null&&runs==0,"Concrete result selects its widget without firing it.");
                var name=Name<TextBox>(dialog,"키 이름");
                name.Text="집중 시계";Press(Name<Button>(dialog,"하늘"));
                Choose(Name<ComboBox>(dialog,"기본 아이콘"),"star");Pump();
                Check(Id<TextBlock>(dialog,"XLKeyPreviewTitle").Text=="집중 시계"&&Id<TextBlock>(dialog,"XLKeyPreviewTarget").Text==GeuttunDeckStore.WidgetTargets["clock"]&&
                    (Id<Border>(dialog,"XLKeyPreviewFace").Background as SolidColorBrush)?.Color.ToString()=="#FF75BCFF","Preview updates name, target and color before save.");
                Check(Visuals<TextBlock>(Id<ContentControl>(dialog,"XLKeyPreviewSymbol")).Any(t=>t.Text=="\uE734"),"Selected icon appears in the preview.");
                dialog.Width=450;dialog.Height=640;Pump();Capture(dialog,"xl-editor-default.png");
                dialog.Width=315;dialog.Height=555;Pump();
                var next=Name<Button>(dialog,"저장 후 다음 키");
                var color=Name<TextBox>(dialog,"키 색상 코드");
                color.Text="오류";Press(next);
                Check(dialog.Title.Contains("8번 키")&&name.Text=="집중 시계"&&color.Text=="오류"&&Key(7)==null,"An invalid draft remains editable in its original slot.");
                color.Text="#75BCFF";Press(next);Pump();
                Check(Key(7) is {Title:"집중 시계",Target:"clock",Icon:"star",Color:"#75BCFF"}&&dialog.Title.Contains("9번 키")&&
                    app.Windows.OfType<Window>().Single(w=>w.Owner==host)==dialog&&Math.Abs(dialog.ActualWidth-315)<2,"Save-and-next keeps the same resized window and commits exactly the prior slot.");
                Check(Name<TextBox>(dialog,"키 이름").Text=="내 사진"&&
                    Visuals<Image>(Id<ContentControl>(dialog,"XLKeyPreviewSymbol")).Any(i=>i.Source is BitmapSource),"Next slot restores its custom picture and title.");
                var image=Visuals<Image>(Id<ContentControl>(dialog,"XLKeyPreviewSymbol")).Single().Source;
                Name<TextBox>(dialog,"동작 대상").Text="https://example.test/new";
                Name<TextBox>(dialog,"키 이름").Text="초안";
                Check(ReferenceEquals(image,Visuals<Image>(Id<ContentControl>(dialog,"XLKeyPreviewSymbol")).Single().Source)&&
                    Id<TextBlock>(dialog,"XLKeyPreviewTarget").Text=="https://example.test/new","Typing updates the destination without decoding or replacing the custom art.");
                foreach(var caption in new[]{"취소","저장","키 비우기","저장 후 다음 키"})
                {
                    var b=Name<Button>(dialog,caption);
                    var bounds=b.TransformToAncestor(dialog).TransformBounds(new(0,0,b.ActualWidth,b.ActualHeight));
                    Check(bounds.Left>=0&&bounds.Right<=dialog.ActualWidth&&bounds.Top>=0&&bounds.Bottom<=dialog.ActualHeight,"Compact footer fits: "+caption);
                }
                Capture(dialog,"xl-editor-art-compact.png");
                Press(Name<Button>(dialog,"취소"));
            });
            Check(Key(8)==decorated&&Key(7)?.Title=="집중 시계"&&runs==0,"Cancel on the second slot preserves its original and keeps the first save.");
            Edit(31,dialog=>
            {
                var next=Name<Button>(dialog,"저장 후 다음 키");
                Check(!next.IsEnabled&&next.ToolTip?.ToString()?.Contains("마지막")==true,"Last slot explains why next is disabled.");
                var finder=Name<TextBox>(dialog,"동작 또는 대상 검색");finder.Text="회의 자료";Pump();
                Press(Id<Button>(dialog,"XLActionResult-page-"+other));Check(Id<TextBlock>(dialog,"XLKeyPreviewTarget").Text=="회의 자료","Page search sets a real page destination.");
                finder.Text="Ctrl+Shift+K";Pump();Press(Id<Button>(dialog,"XLActionResult-hotkey-Ctrl+Shift+K"));
                Check(Visuals<GeuttunDeckShortcutField>(dialog).Single().Value=="Ctrl+Shift+K"&&Id<TextBlock>(dialog,"XLKeyPreviewTarget").Text=="Ctrl+Shift+K","Search selects the draft chord without sending it.");
                Press(Name<Button>(dialog,"저장"));
            });
            Check(Key(31) is {Action:"hotkey",Target:"Ctrl+Shift+K"}&&runs==0,"Normal save on the last slot does not advance or execute.");
            Edit(10,dialog=>
            {
                Name<TextBox>(dialog,"키 이름").Text="바뀌기 전";
                store.SelectPage(other);
                Press(Name<Button>(dialog,"저장 후 다음 키"));
                Check(dialog.IsVisible&&dialog.Title.Contains("11번 키")&&Name<TextBox>(dialog,"키 이름").Text=="바뀌기 전"&&Key(10)==null,"A page switch invalidates sequential save and keeps the unsaved draft.");
                Press(Name<Button>(dialog,"취소"));
            });
            store.SelectPage(page);view.ReloadProfiles();Pump();
            Edit(10,dialog=>
            {
                var external=new GeuttunDeckKey("다른 창의 키","widget","clock","#415455","clock");
                store.SetKey(page,10,external);
                Name<TextBox>(dialog,"키 이름").Text="내 초안"; Press(Name<Button>(dialog,"저장 후 다음 키"));
                Check(dialog.Title.Contains("11번 키")&&Key(10)==external,"Another edit to this key is never silently replaced.");
                Press(Name<Button>(dialog,"취소"));
            });
            Check(runs==0,"Editor search, typing and sequential navigation never dispatch actions.");
            Console.WriteLine("PASS XL native editor: categorized Korean action/target search, live preview, compact footer, sequential/last/stale save, cancel and custom picture retention.");
        }
        finally{host.Close();app.Shutdown();root.Delete(true);}
    }

    private static void Choose(ComboBox box,string id)=>box.SelectedItem=box.Items.OfType<ComboBoxItem>().Single(i=>Equals(i.Tag,id));
    private static IEnumerable<T> Visuals<T>(DependencyObject root) where T:DependencyObject
    {
        if(root is T t)yield return t;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)foreach(var c in Visuals<T>(VisualTreeHelper.GetChild(root,i)))yield return c;
    }
    private static T Name<T>(DependencyObject root,string name) where T:DependencyObject=>Visuals<T>(root).Single(c=>AutomationProperties.GetName(c)==name);
    private static T Id<T>(DependencyObject root,string id) where T:DependencyObject=>Visuals<T>(root).Single(c=>AutomationProperties.GetAutomationId(c)==id);
    private static void Press(Button b)=>b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent,b));
    private static void Pump()=>Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
    private static void Check(bool ok,string message){if(!ok)throw new InvalidOperationException(message);}
    private static void Capture(FrameworkElement visual,string name)
    {
        var dir=Environment.GetEnvironmentVariable("PROPIG_XL_DESKTOP_CHECK_CAPTURES");
        if(string.IsNullOrWhiteSpace(dir))return;
        Directory.CreateDirectory(dir);visual.UpdateLayout();
        var image=new RenderTargetBitmap((int)Math.Ceiling(visual.ActualWidth),(int)Math.Ceiling(visual.ActualHeight),96,96,PixelFormats.Pbgra32);
        image.Render(visual);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(image));using var stream=File.Create(Path.Combine(dir,name));png.Save(stream);
    }
}
