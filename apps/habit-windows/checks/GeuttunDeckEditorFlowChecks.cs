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

internal static partial class GeuttunDeckEditorFlowChecks
{
    internal static void Run()
    {
        // A round trip on every physical monitor should have its own time budget,
        // independent of the grid and editing scenarios. Keep the 45 s limit on each.
        foreach (string part in new[] { "grid", "navigation", "editing" })
        {
            var elapsed = System.Diagnostics.Stopwatch.StartNew();
            DesktopLayerChecks.RunOnFixtureDesktop("--xl-editor-flow-child " + part);
            Console.WriteLine($"INFO XL editor {part} completed in {elapsed.ElapsedMilliseconds} ms.");
        }
    }

    internal static void RunPart(string part)
    {
        Check(DesktopLayerChecks.OnFixtureDesktop(),"Private fixture desktop required.");
        // Match both app entry points before WPF creates the first HWND. Otherwise a system-DPI
        // fixture reports the primary scale even on a 100% touch display.
        HabitApp.EnablePerMonitorDpi();
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        var app = new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source=new Uri("pack://application:,,,/ProPig.Habits;component/HabitTheme.xaml") });
        var themes = new WidgetThemeResources(app);
        var root=Directory.CreateTempSubdirectory("xl-editor-flow-");
        if (part != "editing")
        {
            try
            {
                if (part == "grid") CheckGridPicker(root.FullName);
                else if (part == "navigation") CheckNavigationAndCharacter(root.FullName, themes);
                else throw new ArgumentOutOfRangeException(nameof(part));
            }
            finally { app.Shutdown(); root.Delete(true); }
            return;
        }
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
        var panel = (GroupBox)view.FindName("InspectorHost");
        Button Slot(int index) => (Button)((UniformGrid)view.FindName("Keys")).Children[index];
        void Edit(int index)
        {
            var entry = Slot(index);
            var menu = entry.ContextMenu!;
            menu.PlacementTarget = entry;
            menu.IsOpen = true;
            var edit = menu.Items.OfType<MenuItem>().Single(i => Equals(i.Header, $"{index + 1}번 키 편집…"));
            menu.IsOpen = false;
            edit.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, edit));
            Pump();
            Check(panel.IsVisible && GeuttunDeckView.GetInspectorSelected(entry) &&
                !host.OwnedWindows.OfType<Window>().Any(w => w.IsVisible), "우클릭 편집은 기존 창의 오른쪽 패널을 엽니다.");
        }
        try
        {
            host.Show();
            host.Activate();
            Pump();
            Edit(7);
            var finder = Name<TextBox>(panel, "동작 또는 대상 검색");
            var tiles = Id<System.Windows.Controls.Primitives.UniformGrid>(panel, "XLQuickActions");
            Check(tiles.Children.Count == 6 && tiles.Children.OfType<Button>().All(button => button.IsEnabled &&
                !string.IsNullOrEmpty(AutomationProperties.GetName(button))), "빠른 등록 여섯 칸에 키보드로 접근할 수 있습니다.");
            Capture(view, "xl-editor-quick.png");
            var browse = Id<Button>(panel, "XLBrowseActions");
            Press(browse);
            Check(Id<Button>(panel, "XLActionResult-audio-mic").IsVisible && Key(7) == null,
                "모든 동작 목록에서 오디오 동작을 찾을 수 있고 목록 전환은 키를 바꾸지 않습니다.");
            Press(browse);
            Check(Id<System.Windows.Controls.Primitives.UniformGrid>(panel, "XLQuickActions").IsVisible && Key(7) == null,
                "전체 목록에서 빠른 등록으로 돌아갑니다.");
            var action = Name<ComboBox>(panel, "키 동작");
            Check(action.Items.Groups?.OfType<CollectionViewGroup>().Select(g => (string)g.Name)
                .SequenceEqual(["그뚠뎃", "파일·앱·웹", "키보드", "시간", "소리", "프로필·페이지", "기타"]) == true,
                "동작 선택기는 시간 동작을 포함한 일곱 개의 분류를 순서대로 보여 줍니다.");
            finder.Focus();
            finder.Text = "없는 동작 975";
            Pump();
            Check(GeuttunDeckInspectorChecks.SendKey(finder, System.Windows.Input.Key.Enter) && Key(7) == null,
                "결과가 없을 때 Enter를 눌러도 빈 키는 바뀌지 않습니다.");
            finder.Text = "그뚠 런처";
            Pump();
            var composition = new TextComposition(InputManager.Current, finder, "그");
            finder.RaiseEvent(new TextCompositionEventArgs(Keyboard.PrimaryDevice, composition)
                { RoutedEvent = TextCompositionManager.PreviewTextInputStartEvent });
            GeuttunDeckInspectorChecks.SendKey(finder, System.Windows.Input.Key.Enter);
            Check(finder.Text == "그뚠 런처" && Key(7) == null, "한글 조합 중 Enter는 검색 결과를 적용하지 않습니다.");
            finder.RaiseEvent(new TextCompositionEventArgs(Keyboard.PrimaryDevice, composition)
                { RoutedEvent = TextCompositionManager.TextInputEvent });
            finder.Text = "그뚠 런처";
            Pump();
            GeuttunDeckInspectorChecks.SendKey(finder, System.Windows.Input.Key.Down);
            var firstMatch = Id<Button>(panel, "XLActionResult-widget-quick-launcher");
            Check(firstMatch.IsKeyboardFocused, "아래 방향키로 검색 결과에 초점을 옮깁니다.");
            Capture(view, "xl-editor-search.png");
            Press(firstMatch);
            Pump();
            Check(Key(7) is { Action: "widget", Target: "quick-launcher" } && runs == 0,
                "대상이 포함된 검색 결과는 실행 없이 키에 바로 반영합니다.");
            var name = Name<TextBox>(panel, "키 이름");
            name.Text = "집중 런처";
            Press(Name<Button>(panel, "하늘"));
            Choose(Name<ComboBox>(panel, "기본 아이콘"), "star");
            Pump();
            Check(Id<TextBlock>(panel, "XLKeyPreviewTitle").Text == "집중 런처" &&
                Id<TextBlock>(panel, "XLKeyPreviewTarget").Text == GeuttunDeckStore.WidgetTargets["quick-launcher"] &&
                (Id<Border>(panel, "XLKeyPreviewFace").Background as SolidColorBrush)?.Color.ToString() == "#FF75BCFF" &&
                Visuals<TextBlock>(Id<ContentControl>(panel, "XLKeyPreviewSymbol")).Any(t => t.Text == "\uE734"),
                "미리보기에 이름, 대상, 색상과 아이콘이 반영됩니다.");
            Capture(view, "xl-editor-default.png");

            Name<TextBox>(panel, "키 색상 코드").Text = "오류";
            Press(Name<Button>(panel, "다음 키 ›"));
            Pump();
            Check(Key(7) is { Title: "집중 런처", Target: "quick-launcher", Icon: "star", Color: "#75BCFF" } &&
                GeuttunDeckView.GetInspectorSelected(Slot(8)) && Name<TextBox>(panel, "키 이름").Text == "내 사진",
                "다음 키로 이동하면 유효한 값이 유지되고 다음 키의 이름이 표시됩니다.");
            var image = Visuals<Image>(Id<ContentControl>(panel, "XLKeyPreviewSymbol")).Single().Source;
            Check(image is BitmapSource, "다음 키의 사용자 이미지도 표시합니다.");
            Name<TextBox>(panel, "동작 대상").Text = "https://example.test/new";
            Name<TextBox>(panel, "키 이름").Text = "새 제목";
            Check(ReferenceEquals(image, Visuals<Image>(Id<ContentControl>(panel, "XLKeyPreviewSymbol")).Single().Source) &&
                Id<TextBlock>(panel, "XLKeyPreviewTarget").Text == "https://example.test/new",
                "입력 중에도 사용자 이미지를 유지하면서 대상을 갱신합니다.");
            host.Width = 420;
            Pump();
            foreach (var caption in new[] { "이전 키 ‹", "다음 키 ›" })
            {
                var button = Name<Button>(panel, caption);
                var bounds = button.TransformToAncestor(view).TransformBounds(new(0, 0, button.ActualWidth, button.ActualHeight));
                Check(bounds.Left >= 0 && bounds.Right <= view.ActualWidth && bounds.Top >= 0 && bounds.Bottom <= view.ActualHeight,
                    $"좁은 창에 이동 버튼이 들어갑니다. {caption}");
            }
            Capture(view, "xl-editor-art-compact.png");
            var activeTitle = Name<TextBox>(panel, "키 이름");
            void CheckFocusedField()
            {
                Check(activeTitle.IsKeyboardFocusWithin, "창 크기를 바꿔도 이름 입력을 계속합니다.");
                var parents = Visuals<ScrollViewer>(panel).Where(v => v.IsAncestorOf(activeTitle)).ToArray();
                Check(parents.Length >= 2, "키 편집창과 입력영역을 모두 확인합니다.");
                foreach (var viewport in parents)
                {
                    var r = activeTitle.TransformToAncestor(viewport).TransformBounds(new Rect(activeTitle.RenderSize));
                    Check(r.Top >= -.5 && r.Bottom <= viewport.ActualHeight + .5,
                        $"작은 창에서 편집 중인 이름이 잘리지 않아야 합니다. {r} / {viewport.RenderSize}");
                }
            }
            CheckFocusedField();
            foreach (int height in new[] { 348, 435, 370, 395 })
            {
                host.Height = height;
                Pump();
                CheckFocusedField();
            }
            Edit(31);
            Check(Key(8) == decorated with { Title = "새 제목", Target = "https://example.test/new" } &&
                !Name<Button>(panel, "다음 키 ›").IsEnabled, "키 이동 시 입력을 저장하고 마지막 키에서는 다음 키가 비활성화됩니다.");
            finder = Name<TextBox>(panel, "동작 또는 대상 검색");
            finder.Text = "회의 자료";
            Pump();
            Press(Id<Button>(panel, "XLActionResult-page-" + other));
            Check(Id<TextBlock>(panel, "XLKeyPreviewTarget").Text == "회의 자료" && Key(31)?.Target == other,
                "페이지 검색 결과는 대상 페이지 ID를 저장합니다.");
            finder.Text = "Ctrl+Shift+K";
            Pump();
            Press(Id<Button>(panel, "XLActionResult-hotkey-Ctrl+Shift+K"));
            Check(Key(31) is { Action: "hotkey", Target: "Ctrl+Shift+K" } && runs == 0,
                "단축키 검색은 조합을 저장하고 시험 실행 전까지 보내지 않습니다.");
            Press(Id<Button>(panel, "XLActionResult-web-action"));
            Pump();
            Check(Key(31) is { Action: "hotkey", Target: "Ctrl+Shift+K" } && runs == 0,
                "빠른 등록에서 새 링크가 완성되기 전에는 저장된 단축키가 유지됩니다.");

            Edit(10);
            Name<TextBox>(panel, "키 이름").Text = "바뀌기 전";
            store.SelectPage(other);
            Press(Name<Button>(panel, "다음 키 ›"));
            Pump();
            Check(Key(10) == null && store.Read().ActivePageId == other, "외부에서 페이지를 바꾸면 이전 페이지에 쓰지 않습니다.");
            store.SelectPage(page);
            view.ReloadProfiles();
            Pump();
            Edit(10);
            var external = new GeuttunDeckKey("다른 창의 키", "widget", "quick-launcher", "#415455", "clock");
            store.SetKey(page, 10, external);
            Name<TextBox>(panel, "키 이름").Text = "내 이름";
            Press(Name<Button>(panel, "다음 키 ›"));
            Pump();
            Check(Key(10) == external && Name<TextBox>(panel, "키 이름").Text == external.Title && runs == 0,
                "다른 창에서 같은 키를 바꾸면 기존 입력으로 덮어쓰지 않고 최신 키를 표시합니다.");
            Console.WriteLine("PASS XL 분류와 검색, 한글 입력, 미리보기, 키 이동, 사용자 이미지 및 외부 변경 보호");
        }
        finally { host.Close(); app.Shutdown(); root.Delete(true); }
    }

    private static void CheckGridPicker(string root)
    {
        var store = new GeuttunDeckStore(root,"grid-test",GeuttunDeckKind.XL);
        var initial = store.Read();
        string profile=store.ActiveProfile(initial), page=initial.ActivePageId;
        var original=initial.Pages.Single(p=>p.Id==page).Keys.ToArray();
        var anchored = new GeuttunDeckStore(root,"corner-test",GeuttunDeckKind.XL);
        var first = anchored.Read();
        var forward = new GeuttunDeckKey("다음","next-page","","#25413D","arrow");
        anchored.SetKey(first.ActivePageId,31,forward);
        var large = anchored.SetGrid(anchored.ActiveProfile(first), new(10,5), true);
        Check(GeuttunDeckGrid.Pinned(anchored.Read()) && large.Pages.Single(p=>p.Id==first.ActivePageId).Keys[49]==forward &&
            anchored.ApplyHistory(false,large) is {} prev && !GeuttunDeckGrid.Pinned(prev.State) &&
            anchored.ApplyHistory(true,prev.State) != null, "Corner navigation and its preference undo and redo together.");
        anchored.SetKey(first.ActivePageId,31,forward with { Title="다른 키" });
        var unchanged=File.ReadAllBytes(anchored.FilePath);
        try { anchored.SetGrid(anchored.ActiveProfile(first),new(8,4)); throw new Exception("Overwrote a reserved position."); }
        catch (InvalidOperationException e) when (e.Message.Contains("32번")) { }
        Check(unchanged.SequenceEqual(File.ReadAllBytes(anchored.FilePath)), "A collision changes no page or preference.");
        var view=new GeuttunDeckView(store,()=>true,_=>throw new InvalidOperationException("Array picker executed a key."));
        var host=new Window {Width=640,Height=480,Content=view,ShowInTaskbar=false};
        var keys=(UniformGrid)view.FindName("Keys");
        int changes=0;
        keys.SizeChanged+=(_,_)=>Check(++changes<120,"Grid measurement did not settle near a fractional DPI breakpoint.");
        void ChooseGrid(int cols,int rows)
        {
            Press((Button)view.FindName("ModelPitch")); Pump();
            var popup=(Popup)view.FindName("GridPicker");
            Check(popup.IsOpen,"Array popup opened");
            if (keys.Columns == 8 && cols == 10)
                Check(Id<Button>(popup.Child, "XLGrid-10x4").ToolTip?.ToString()?.Contains("9~32번") == true,
                    "A column change previews the numbered device positions before applying.");
            if(cols==10 && rows==5) Capture((FrameworkElement)popup.Child,"xl-grid-presets.png");
            Press(Id<Button>(popup.Child,$"XLGrid-{cols}x{rows}")); Pump();
            Check(!popup.IsOpen && keys.Columns==cols && keys.Rows==rows && keys.Children.Count==cols*rows &&
                GeuttunDeckGrid.For(store.Read())==new GeuttunDeckGrid(cols,rows),
                $"Picker persists and paints {cols}×{rows}.");
        }
        try
        {
            host.Show(); Pump();
            Check(keys.Children.Count==32,"Old profiles default to 8×4.");
            ChooseGrid(8,5); ChooseGrid(10,4); ChooseGrid(10,5);
            var key=new GeuttunDeckKey("회의 도구","widget","quick-launcher","#415455","clock");
            store.SetKey(page,49,key);
            view.ReloadProfiles();Pump();
            Capture(view,"xl-grid-50.png");
            ChooseGrid(8,4);
            var small=new GeuttunDeckStore(root,"grid-test",GeuttunDeckKind.XL).Read();
            Check(small.Pages.Single(p=>p.Id==page).Keys[49]==key && !store.SourceKeyMatches(small,profile,page,49,key),
                "Hidden keys survive a restart without being executable.");
            try { store.SetKey(page,49,null); throw new InvalidOperationException("Hidden key was writable"); }
            catch (ArgumentOutOfRangeException) { }
            Check(store.ApplyHistory(false,small) is {} undone && GeuttunDeckGrid.For(undone.State).Capacity==50 &&
                store.ApplyHistory(true,undone.State) is {} redone && GeuttunDeckGrid.For(redone.State).Capacity==32,
                "Undo and redo include the profile grid.");
            ChooseGrid(10,5);
            Check(original.All(pair=>store.Read().Pages.Single(p=>p.Id==page).Keys[pair.Key]==pair.Value) &&
                store.SourceKeyMatches(store.Read(),profile,page,49,key),"All key numbers are stable after expansion.");
            var clone=store.DuplicateProfile(profile,"복사본");
            Check(GeuttunDeckGrid.For(clone).Capacity==50,"Duplicating keeps the grid.");
            store.SetGrid(store.ActiveProfile(clone),new(8,5));
            Check(GeuttunDeckGrid.For(store.SelectProfile(profile)).Capacity==50,"Profile grids are independent.");
            var path=Path.Combine(root,"grid.geuttun-xl.json");
            GeuttunDeckTransfer.Write(path,store,()=>true);
            var portable=GeuttunDeckTransfer.Read(path);
            Check(portable.Grid==new GeuttunDeckGrid(10,5) && portable.Pages.Single(p=>p.Id==page).Keys[49]==key,
                "Grid and final key round-trip in a portable profile.");
            var before=File.ReadAllBytes(store.FilePath);
            try { store.SetGrid(profile,new(9,5)); throw new InvalidOperationException("Invalid preset accepted."); }
            catch (InvalidDataException) { }
            Check(before.SequenceEqual(File.ReadAllBytes(store.FilePath)),"Invalid dimensions never overwrite a valid file.");
            store.CreateGroup(profile,page,new Dictionary<int,GeuttunDeckKey?> { [49]=key });
            view.ReloadProfiles(); Pump();
            Check(view.TurnPageRemotely("group/50")=="✓","The outermost group accepts its hardware route.");
            ChooseGrid(8,4);
            Check(view.TurnPageRemotely("group/back")=="✓" && view.TurnPageRemotely("group/50")!="✓",
                "A hidden parent restores safely and cannot be launched from outside the visible grid.");
            ChooseGrid(10,5);
            var blank=store.AddPage("빈 페이지");
            view.ReloadProfiles(); Pump();
            view.OpenEditor(); Pump();
            Capture(view,"xl-grid-add.png");
            var legend = (Viewbox)view.FindName("ScreenOnlyLegend");
            Check(legend.IsVisible && Visuals<TextBlock>(legend).Single().Text == "33번부터는 화면 전용 키예요. 실물 XL(32키)에는 없어요." &&
                !Visuals<TextBlock>(keys).Any(t => t.Text.Contains("화면 전용 키")),
                "A single legend replaces all repeated labels in the key grid.");
            for (int slot = 0; slot < 50; slot++)
            {
                var keyButton = (Button)keys.Children[slot];
                var dots = Visuals<Border>(keyButton).Where(d => AutomationProperties.GetAutomationId(d) == "XLScreenOnly").ToArray();
                Check(dots.Length == (slot >= 32 ? 1 : 0) && dots.All(d => d.IsVisible && !d.IsHitTestVisible && d.Width <= 6) &&
                    AutomationProperties.GetName(keyButton).Contains("화면 전용 키") == (slot >= 32) &&
                    (keyButton.ToolTip?.ToString()?.Contains("화면 전용 키") == true) == (slot >= 32),
                    $"Slot {slot+1} must retain the right screen-only mark, tooltip and accessible name.");
            }
            ChooseGrid(8,4);
            Check(!legend.IsVisible, "The physical grid has no screen-only legend.");
            ChooseGrid(10,5);
            Check(legend.IsVisible, "Restore the legend when returning to a larger grid in edit mode.");
            Console.WriteLine("PASS XL 10x5 screen-only indicators: 18 dots, one legend, 18 tooltips and 18 accessible names.");
            var launcher=store.LinkedLauncher;
            var connected=launcher.Add(0,null,"도구",[new LauncherItem("샘플","web","https://example.invalid/")]);
            Press(Id<Button>(view,"XLFirstFreeLauncher")); Pump();
            var groups=Id<ComboBox>(view,"XLLauncherGroup");
            groups.IsDropDownOpen=false;
            Check(store.Read().Pages.Single(p=>p.Id==blank.ActivePageId).Keys.Count==0,"The picker never writes an empty action.");
            groups.SelectedIndex=1; Pump();
            Check(store.Read().Pages.Single(p=>p.Id==blank.ActivePageId).Keys[0] is { Action:"launcher-group",Title:"도구" } linked &&
                linked.Target==connected.ActiveProfileId+"/"+connected.Groups.Single().Id,"XL links the chosen group by identity.");
            var firstKey = (Button)keys.Children[0];
            Check(AutomationProperties.GetName(firstKey).Contains("도구 · 1개") &&
                firstKey.ToolTip?.ToString()?.Contains("샘플") == true, "Linked face and tooltip use current group items.");
            var removed = launcher.Remove(connected.Revision, connected.Groups.Single().Id);
            Pump();
            Check(AutomationProperties.GetName(firstKey).Contains("연결 끊김"), "Deleting a group updates the open XL key.");
            var fresh = launcher.Add(removed.Revision, null, "다른 작업", [new LauncherItem("새 항목","web","https://example.invalid/")]);
            Pump();
            Press(Id<Button>(view, "XLReconnectGroup")); Pump();
            groups = Id<ComboBox>(view, "XLLauncherGroup");
            groups.SelectedIndex = 1;
            groups.IsDropDownOpen = false;
            Pump();
            Check(store.Read().Pages.Single(p=>p.Id==blank.ActivePageId).Keys[0].Target.EndsWith("/" + fresh.Groups.Single().Id) &&
                AutomationProperties.GetName(firstKey).Contains("다른 작업 · 1개"), "Reconnect without reopening the inspector.");
            view.ReloadProfiles(); Pump();
            var clean=store.AddPage("다른 빈 페이지"); view.ReloadProfiles(); Pump();
            blank=clean;
            view.OpenEditor(); Pump();
            Press(Id<Button>(view,"XLFirstFree-web")); Pump();
            Check(GeuttunDeckView.GetInspectorSelected((Button)keys.Children[0]) && store.Read().Pages.Single(p=>p.Id==blank.ActivePageId).Keys.Count==0,
                "Quick add selects the first vacancy, with no premature writes.");
        }
        finally { host.Close(); Pump(); }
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
    internal static void Capture(FrameworkElement visual,string name)
    {
        var dir=Environment.GetEnvironmentVariable("PROPIG_XL_DESKTOP_CHECK_CAPTURES");
        if(string.IsNullOrWhiteSpace(dir))return;
        Directory.CreateDirectory(dir);visual.UpdateLayout();
        var image=new RenderTargetBitmap((int)Math.Ceiling(visual.ActualWidth),(int)Math.Ceiling(visual.ActualHeight),96,96,PixelFormats.Pbgra32);
        image.Render(visual);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(image));using var stream=File.Create(Path.Combine(dir,name));png.Save(stream);
    }
}
