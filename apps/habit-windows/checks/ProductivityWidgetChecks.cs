using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ProPig.Habits;

internal static class ProductivityWidgetChecks
{
    internal static bool TryRun(string[] args)
    {
        if (args is ["--widget-productivity"]) Run();
        else if (args is ["--widget-productivity-child"]) DesktopLayerChecks.RunSta(CheckOnDesktop);
        else return false;
        return true;
    }

    internal static void Run()
    {
        DesktopLayerChecks.RunOnFixtureDesktop("--widget-productivity-child");
        var profile = Directory.CreateTempSubdirectory("propig-widget-productivity-");
        try
        {
            new HabitLedger(profile.FullName, null).AddGuest("물 한 잔");
            new WidgetLayoutStore(profile.FullName, null).ReadOrUpdate(layout =>
                layout.Placement(WidgetEntry.HabitTracker.Id).SetVisible("habit-completed", false));
            DesktopLayerChecks.RunOnFixtureDesktop($"--widget-session-live habit-undo \"{profile.FullName}\"");
        }
        finally { RemoveFixture(profile); }
    }

    private static void RemoveFixture(DirectoryInfo fixture)
    {
        if (fixture.Parent is { } parent && Path.TrimEndingDirectorySeparator(parent.FullName).Equals(
                Path.TrimEndingDirectorySeparator(Path.GetTempPath()), StringComparison.OrdinalIgnoreCase) &&
            fixture.Name.StartsWith("propig-widget-productivity-",StringComparison.Ordinal) &&
            !fixture.Attributes.HasFlag(FileAttributes.ReparsePoint)) fixture.Delete(true);
    }

    private static void CheckOnDesktop()
    {
        Check(DesktopLayerChecks.OnFixtureDesktop(), "A private Windows desktop is required.");
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/ProPig.Habits;component/HabitTheme.xaml") });
        _ = new WidgetThemeResources(app);
        var fixture = Directory.CreateTempSubdirectory("propig-widget-productivity-");
        try
        {
            CheckMemo(fixture.FullName);
            CheckTodo(fixture.FullName);
            CheckHabits();
            CheckDeck(fixture.FullName);
        }
        finally
        {
            app.Shutdown();
            RemoveFixture(fixture);
        }
    }

    private static ProPigWindow Host()
    {
        var window = new ProPigWindow("작은 창 검사", 240, 230, "검사")
        {
            MinWidth = 240, MinHeight = 230, ShowInTaskbar = false
        };
        window.UseWidgetFrame();
        return window;
    }
    private static void Check(bool ok, string reason) { if (!ok) throw new InvalidOperationException(reason); }
    private static void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => {}, DispatcherPriority.ApplicationIdle);
    private static void Until(Func<bool> test, string reason)
    {
        var limit = Stopwatch.StartNew();
        do { Pump(); if (test()) return; Thread.Sleep(5); } while (limit.Elapsed < TimeSpan.FromSeconds(5));
        throw new TimeoutException(reason);
    }

    private static IEnumerable<T> Children<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int i=0; i<VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent,i);
            if (child is T match) yield return match;
            foreach (var nested in Children<T>(child)) yield return nested;
        }
    }

    private static T ById<T>(DependencyObject parent, string id) where T : FrameworkElement =>
        Children<T>(parent).Single(e => AutomationProperties.GetAutomationId(e) == id);
    private static T Named<T>(DependencyObject parent, string name) where T : FrameworkElement =>
        Children<T>(parent).Single(e => AutomationProperties.GetName(e) == name);
    private static void Click(ButtonBase button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent,button));
    private static bool Hittable(Window host, FrameworkElement element, double x=.5)
    {
        var p = element.TranslatePoint(new Point(element.ActualWidth*x,element.ActualHeight/2),host);
        for (var hit = host.InputHitTest(p) as DependencyObject; hit != null; hit = VisualTreeHelper.GetParent(hit))
            if (ReferenceEquals(hit,element)) return true;
        return false;
    }

    private sealed class Composition(TextBox input, string provisional) :
        TextComposition(InputManager.Current, input,"",TextCompositionAutoComplete.Off)
    {
        internal void SetProvisional() => CompositionText = provisional;
    }
    private static void Ime(TextBox field,RoutedEvent routed,string value="")
    {
        var composition = new Composition(field,value);
        composition.SetProvisional();
        field.RaiseEvent(new TextCompositionEventArgs(Keyboard.PrimaryDevice,composition) { RoutedEvent=routed });
    }
    private static void Enter(TextBox field) => field.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,
        PresentationSource.FromVisual(field)!,Environment.TickCount, Key.Enter) { RoutedEvent=Keyboard.PreviewKeyDownEvent });

    private static void CheckMemo(string root)
    {
        var store = new GuestMemoStore(root);
        store.Initialize([]);
        var seed = LocalMemo.New("meeting-note");
        store.Save(seed, seed with { Content = "회의\n저장한 내용" }, true);
        MemoWindowTarget? opened=null;
        var listWindow=Host();
        using var list=new NativeMemo(listWindow,root,store,null,t => opened=t,() => {});
        listWindow.Content=list;
        listWindow.Show();
        Until(() => list.IsReady,"Memo list did not load.");
        var create=ById<Button>(list,"MemoQuickNew");
        var search=Named<TextBox>(list,"메모 검색");
        var row=ById<Button>(list,"MemoOpen-meeting-note");
        Check(Math.Abs(listWindow.ActualWidth-240)<=1 && Math.Abs(listWindow.ActualHeight-230)<=1 &&
            search.ActualWidth>=44 && Hittable(listWindow,create) && Hittable(listWindow,search) && Hittable(listWindow,row) &&
            ById<TextBlock>(list,"MemoRecentCount").Text.Contains("최근 메모 1개"),"New, search and the first recent note fit the small window.");
        Click(create);
        Check(opened is {Creation:true} && opened.Id != seed.Id && store.Read().Count==1,"New opens an unsaved editor without persisting an empty note.");
        search.Text="회의";
        Pump();
        Click(ById<Button>(list,"MemoOpen-meeting-note"));
        Check(opened == new MemoWindowTarget(seed.Id,false),"The matching card opens the same note in one click.");
        listWindow.Close();

        var window=Host();
        string? copied=null;
        using var memo=new NativeMemo(window,root,store,new(seed.Id,false),_ => {},() => {},text => copied=text);
        memo.ApplyPresentation(new() { HiddenParts=["memo-editor-status"] });
        window.Content=memo;
        window.Show();
        Until(() => memo.IsReady,"Memo editor did not load.");
        var input=Named<TextBox>(memo,"메모 내용");
        var toggle=ById<Button>(memo,"MemoRecoveryToggle");
        var receipt=ById<TextBlock>(memo,"MemoSaveStatus");
        Check(!receipt.IsVisible && Hittable(window,toggle),"Recovery remains discoverable with the normal save receipt hidden.");
        Click(toggle); Pump();
        Check(receipt.IsVisible && Children<Button>(memo).Single(b => Equals(b.Content,"다시 저장")).IsVisible,
            "Opening the receipt reveals the recovery actions.");
        Click(toggle);Pump();
        input.Focus();
        input.Select(1,1);
        Ime(input,TextCompositionManager.PreviewTextInputStartEvent,"ㅎ");
        input.SelectedText="ㅎ";
        var provisional=input.Text;
        Check(!memo.SaveBeforeTransition() && input.Text==provisional && store.Read()[seed.Id].Content!="ㅎ" &&
            store.ReadJournal().CompositionDrafts.GetValueOrDefault(seed.Id)?.Content==provisional,
            "Provisional Korean selection replacement is checkpointed independently of confirmed text.");
        Ime(input,TextCompositionManager.PreviewTextInputEvent);
        Until(() => !memo.InputInProgress,"Memo IME did not finish.");
        Check(memo.SaveBeforeTransition() && store.Read()[seed.Id].Content==input.Text,"The confirmed composition is saved.");
        using (File.Open(store.FilePath,FileMode.Open,FileAccess.Read,FileShare.Read))
        {
            input.AppendText(" 임시 변경");input.Select(1,2);
            Check(!memo.FlushMemoAsync().GetAwaiter().GetResult(),"A failing journal must refuse close.");
            Pump();
            Check(receipt.IsVisible && receipt.Text.Contains("저장 확인 필요") && Hittable(window,toggle) &&
                input.ActualHeight>=36 && input.SelectionStart==1 && input.SelectionLength==2,
                $"Compact error receipt {receipt.IsVisible}, hittable {Hittable(window,toggle)}, editor height {input.ActualHeight:0.#}, selection {input.SelectionStart}+{input.SelectionLength}.");
            Click(Children<Button>(memo).Single(b => Equals(b.Content,"내용 복사")));
            Check(copied==input.Text, "Copy recovers the text shown in the editor without using the system clipboard.");
        }
        Click(Children<Button>(memo).Single(b => Equals(b.Content,"다시 저장")));
        Check(store.Read()[seed.Id].Content==input.Text,"Retry saves exactly the latest note.");
        window.Close();
        Console.WriteLine("PASS compact memo: recent card, inline search, new, IME, caret and recovery after a failed save.");
    }

    private static void CheckTodo(string root)
    {
        var store=new TodoStore(root,null);store.Initialize(null);
        var window=Host();
        using var view=new NativeTodo(window,root,store,null,null,null);
        window.Content=view;window.Show();
        Until(() => view.IsReady,"Todo did not load.");
        var input=ById<TextBox>(view,"TodoQuickTitle");
        var add=ById<Button>(view,"TodoQuickAdd");
        var options=ById<Button>(view,"TodoOptions");
        var time=Named<TextBox>(view,"시간 (HH:mm)");
        var search=Named<TextBox>(view,"할 일 검색");
        var head=ById<TextBlock>(view,"TodoRemaining-selected");
        Check(!time.IsVisible && !search.IsVisible && Hittable(window,input) && Hittable(window,add) && Hittable(window,options) &&
            Math.Abs(window.ActualWidth-240)<=1 && Math.Abs(window.ActualHeight-230)<=1 &&
            Hittable(window,head),"Title, add, options and today's remaining count are visible at the 240-by-230 DIP minimum.");
        input.Focus();
        Ime(input,TextCompositionManager.PreviewTextInputStartEvent,"ㅎ");input.Text="ㅎ";Enter(input);
        Check(store.Read().Tasks.Count==0,"IME confirmation was treated as explicit submit.");
        Ime(input,TextCompositionManager.PreviewTextInputEvent);Pump();
        input.Text="회의 준비";Enter(input);Pump();
        Check(store.Read().Tasks.Single().Title=="회의 준비" && input.Text=="" && ById<TextBlock>(view,"TodoRemaining-selected").Text.Contains("남은 1개"),
            "Enter submits one item for today and updates the visible count.");
        var row=Named<CheckBox>(view,"회의 준비");
        Check(Hittable(window,row),"The first unfinished task is visible without scrolling.");
        Click(row);Pump();
        var done=ById<Expander>(view,"TodoCompleted-selected");
        Check(!done.IsExpanded && ById<TextBlock>(view,"TodoRemaining-selected").Text.Contains("남은 0개"),"Completed tasks start collapsed.");
        done.IsExpanded=true;Pump();Check(Named<CheckBox>(view,"회의 준비").IsChecked==true,"Expanding restores access to completed tasks.");
        view.ApplyPresentation(new DesktopWidgetPlacement { HiddenParts = ["todo-completed"] });
        Pump();
        var undo = ById<Button>(view,"CompletionUndo");
        Check(Hittable(window,undo), "Undo remains accessible when completed rows are hidden.");
        Click(undo);Pump();
        Check(store.Read().Tasks.Single().CompletedDates.Length == 0 &&
            Named<CheckBox>(view,"회의 준비") is { IsChecked:false, IsKeyboardFocused:true } && !undo.IsVisible,
            "Undo restores the original task and keyboard focus.");
        Check(!store.UndoCompletion(store.Read().Tasks.Single(),DateTime.Today.ToString("yyyy-MM-dd")), "A repeated undo does nothing.");
        Click(options);Pump();Check(time.IsVisible && search.IsVisible,"Secondary options open explicitly.");
        time.Text="08:15";search.Text="준비";Click(options);Pump();
        Check(ById<TextBlock>(view,"TodoActiveOptions") is { IsVisible:true } applied && applied.Text.Contains("08:15") && applied.Text.Contains("준비"),
            "Active scheduling and search choices do not disappear when their fields are collapsed.");
        window.Close();
        Console.WriteLine("PASS compact todo: one-line entry, remaining count, completion, optional fields and Korean composition.");
    }

    private static void CheckHabits()
    {
        var window=Host();
        var heading=HabitApp.DailyHeading(FirebaseHabits.Today,1,3);
        var habit=new Habit("first","가벼운 산책","건강",0x79f0b2,0,false);
        var check=new CheckBox { Style=(Style)Application.Current.FindResource("HabitOption") };
        var row=HabitApp.WidgetHabitRow(habit,check);
        window.Content=new StackPanel { Children={heading,row} };
        window.Show();Pump();
        Check(ById<TextBlock>(heading,"HabitRemaining").Text.Contains("남은 2개") && Hittable(window,check,.8) &&
            Children<TextBlock>(check).Any(t => t.Text==habit.Name),"The habit count and the entire named check row work at compact width.");
        var peer=UIElementAutomationPeer.CreatePeerForElement(check) as System.Windows.Automation.Provider.IToggleProvider;
        Check(peer!=null,"Habit row must expose Toggle.");
        peer!.Toggle();Check(check.IsChecked==true,"Keyboard and screen-reader toggle operate on the same row.");
        window.Close();
        Console.WriteLine("PASS compact habits: remaining count, full-row hit and accessible toggle.");
    }

    private static void CheckDeck(string root)
    {
        var store=new GeuttunDeckStore(root,null,GeuttunDeckKind.XL);
        var page=store.Read().ActivePageId;
        var key=new GeuttunDeckKey("검사 키","widget","quick-launcher","#507782","clock");
        store.SetKey(page,0,key);
        var baseline=File.ReadAllBytes(store.FilePath);
        var runs=0;
        var view=new GeuttunDeckView(store,() => true,_ => runs++,new GeuttunDeckLauncher(start:_ => runs++),readClipboard:() => null,writeClipboard:_ => {});
        var window = new Window { Width=720, Height=475, Content=view, ShowInTaskbar=false };
        window.Show();Pump();
        var grid=(UniformGrid)view.FindName("Keys");
        Check(grid.Rows==4 && grid.Columns==8 && grid.Children.OfType<Button>().Count()==32,"XL keeps all 32 physical key positions.");
        var source=(Button)grid.Children[0];
        var target=(Button)grid.Children[1];
        source.ContextMenu!.PlacementTarget=source;source.ContextMenu.IsOpen=true;Pump();
        var edit=(MenuItem)source.ContextMenu.Items[0];
        Check(AutomationProperties.GetAutomationId(edit)=="GeuttunDeckEditSlot" && edit.InputGestureText=="F2","Right-click opens on the direct edit action.");
        edit.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent,edit));source.ContextMenu.IsOpen=false;Pump();
        Check(GeuttunDeckView.GetKeySelected(source) && runs==0 && Hittable(window,source),"Opening the inspector does not execute the key.");
        Rect Face(Button b)=>b.TransformToAncestor(grid).TransformBounds(new Rect(b.RenderSize));
        var a=Face(source);var b=Face(target);
        var ring=(Border)source.Template.FindName("SelectedRing",source);
        var mark=(Border)source.Template.FindName("DragSourceMark",source);
        var outline=(Border)target.Template.FindName("DropOutline",target);
        view.DragKey(0,_ =>
        {
            Check(mark.IsVisible && !mark.IsHitTestVisible && AutomationProperties.GetItemStatus(source)=="이동 중" &&
                ReferenceEquals(ring.BorderBrush,mark.BorderBrush) && ReferenceEquals(ring.BorderBrush,outline.BorderBrush),
                "Drag source, destination and selection use a consistent theme cue without taking pointer input.");
            return DragDropEffects.None;
        });
        Check(!mark.IsVisible && GeuttunDeckView.GetKeySelected(source) && a==Face(source) && b==Face(target) && !a.IntersectsWith(b) &&
            baseline.SequenceEqual(File.ReadAllBytes(store.FilePath)) && runs==0,"Canceling a drag restores selection without resizing or changing any key.");
        window.Close();
        Console.WriteLine("PASS XL: 8x4 keys, direct right-click edit, themed source and target, canceled drag and selection.");
    }
}
