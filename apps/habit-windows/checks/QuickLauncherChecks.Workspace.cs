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
            var scan=new WorkspaceScan([screen],new[]{"편집기","청연 ERP","Codex"}.Select((title,i)=>
                new WorkspaceWindow(i+1,1,DateTime.UnixEpoch,item with {Title=title},LauncherWorkspace.Digest(title),
                    title,new(screen.Id,.1,.1,.8,.7,3))).ToList(),true);
            Dispatcher.CurrentDispatcher.InvokeAsync(()=>
            {
                var picker=app.Windows.OfType<ProPigWindow>().Single(w=>w.Title=="현재 작업 환경 저장");
                var search=Descendants(picker).OfType<TextBox>().Single(b=>b.ToolTip?.ToString()=="앱 이름 또는 창 제목 검색");
                var checks=Descendants(picker).OfType<CheckBox>().Where(b=>b.Content?.ToString()=="").ToArray();
                search.Text="erp";
                picker.UpdateLayout();
                Check(checks.Count(b=>b.IsVisible)==1 && checks[1].IsVisible,"filter window titles");
                search.Clear();
                foreach(var select in checks)
                {
                    select.IsChecked=true;
                    select.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                }
                var only=Descendants(picker).OfType<CheckBox>().Single(b=>b.Content?.ToString()=="선택한 창만");
                only.IsChecked=true;
                Check(!search.IsEnabled && checks.All(b=>b.IsChecked==true),"selected-only mode keeps selections");
                only.IsChecked=false;
                Click(Descendants(picker).OfType<Button>().First(b=>b.ToolTip?.ToString()=="나중에 실행"));
                Check(Descendants(picker).OfType<CheckBox>().First(b=>b.Content?.ToString()=="")==checks[1],"move a selected row");
                Click(Descendants(picker).OfType<Button>().First(b=>b.ToolTip?.ToString()=="나중에 실행"));
                Descendants(picker).OfType<TextBox>().First(b=>b.Text=="내 작업 환경").Text="청연 개발";
                Descendants(picker).OfType<ComboBox>().Single(b=>b.ToolTip?.ToString()=="창 배치").SelectedIndex=2;
                picker.UpdateLayout();
                GeuttunDeckEditorFlowChecks.Capture(picker,"workspace-picker.png");
                Click(Descendants(picker).OfType<Button>().Single(b=>b.Content?.ToString()=="저장"));
            },DispatcherPriority.ApplicationIdle);
            var selected=WorkspacePicker.Show(host,store,store.Read(),null,scan);
            Check(selected?.Plan.Seats.Select(x=>x!.Frame.Width).SequenceEqual([.25,.5,.25])==true && selected.Plan.Seats.All(x=>x!.Frame.Show==1) && store.Read().Groups.Count==1 && sent.Count==1,
                "review before persistence");
            Console.WriteLine("PASS workspace search, selected-only, reorder, no side effects until confirmed");
            var work=store.SaveWorkspace(store.Read().Revision,null,2,selected!.Name,selected.Items,selected.Plan);
            var workId=work.Groups.Single(g=>g.Slot==2).Id;
            var saved=work.Groups.Single(g=>g.Id==workId);
            var library=store.LinkedDeck;
            var deck=library.Read();
            var target=new WorkspaceDeck(library.ActiveProfile(deck),deck.ActivePageId,new(screen.Id,.03,.12,.8,.65,1),"제논엣지");
            var right=screen with { Id="c".PadLeft(32,'0'), Label="3 · 오른쪽",Primary=false,Bounds=new(2560,0,2560,1440),Work=new(2560,0,2560,1400) };
            Dispatcher.CurrentDispatcher.InvokeAsync(()=>
            {
                var picker=app.Windows.OfType<ProPigWindow>().Single(w=>w.Title=="현재 창 배치 추가");
                var aliases=Descendants(picker).OfType<TextBox>().Where(b=>b.ToolTip?.ToString()=="화면 별칭").ToArray();
                aliases[1].Text="편집 모니터";
                foreach(var box in Descendants(picker).OfType<ComboBox>().Where(b=>b.ToolTip?.ToString() is "배치 화면" or "그뚠뎃 화면"))
                    box.SelectedIndex=1;
                Click(Descendants(picker).OfType<Button>().Single(b=>b.Content?.ToString()=="저장"));
            },DispatcherPriority.ApplicationIdle);
            var moved=WorkspacePicker.Show(host,store,work,saved with {Workspace=saved.Workspace! with {Deck=target}},scan with {Screens=[screen,right]});
            Check(moved?.Plan.Seats[0]?.Alias==right.Label && moved.Plan.Seats[1]?.Alias=="편집 모니터" &&
                moved.Plan.Deck?.Alias==right.Label,"WPF monitor alias");
            Console.WriteLine("PASS WPF display picker updates automatic aliases on deck and app only");
            Dispatcher.CurrentDispatcher.InvokeAsync(()=>
            {
                var picker=app.Windows.OfType<ProPigWindow>().Single(w=>w.Title=="복원할 창 선택");
                picker.UpdateLayout();
                GeuttunDeckEditorFlowChecks.Capture(picker,"select-window.png");
                Click(Descendants(picker).OfType<Button>().Last(b=>b.Content?.ToString()=="이 창 선택"));
            },DispatcherPriority.ApplicationIdle);
            var pick=WorkspacePicker.Choose(host,item,saved.Workspace!.Seats[0]!,scan,[scan.Windows[0],scan.Windows[1]],false);
            Check(pick.Selected==scan.Windows[1] && !pick.Launch,"manual WPF window selection");
            Console.WriteLine("PASS WPF explicit selection from ambiguous windows");
            var unplugged=saved with { Workspace=saved.Workspace! with { Deck=target } };
            var primary=screen with { Id="b".PadLeft(32,'0') };
            var fallback=new WorkspaceScan([primary],scan.Windows.Select(w=>w with
                { Frame=new(primary.Id,.4,.2,.3,.6,1) }).ToList(),true);
            WorkspacePicker.Definition? EditOffline(bool reassign)
            {
                Dispatcher.CurrentDispatcher.InvokeAsync(()=>
                {
                    var picker=app.Windows.OfType<ProPigWindow>().Single(w=>w.Title=="현재 창 배치 추가");
                    var controls=Descendants(picker).OfType<ComboBox>().Where(c=>
                        c.ToolTip?.ToString() is "배치 화면" or "그뚠뎃 화면").ToArray();
                    Check(controls.Length==4 && controls.All(c=>c.SelectedIndex==1),"offline display choice selected");
                    if (reassign) foreach (var c in controls) c.SelectedIndex=0;
                    picker.UpdateLayout();
                    if (!reassign) GeuttunDeckEditorFlowChecks.Capture(picker,"workspace-offline.png");
                    Click(Descendants(picker).OfType<Button>().Single(b=>b.Content?.ToString()=="저장"));
                },DispatcherPriority.ApplicationIdle);
                return WorkspacePicker.Show(host,store,work,unplugged,fallback);
            }
            var retained=EditOffline(false);
            var reassigned=EditOffline(true);
            Check(retained?.Plan.Deck==target && retained!.Plan.Seats.SequenceEqual(saved.Workspace!.Seats) &&
                reassigned?.Plan.Deck?.Frame.Display==primary.Id && reassigned.Plan.Seats.All(s=>s?.Frame.Display==primary.Id)
                && store.Read().Revision==work.Revision,"offline editing must protect home frames until a display is explicitly selected");
            Console.WriteLine("PASS WPF workspace retains missing monitor slots and deck, permits explicit remapping");
            dock.RefreshWorkspaceProfile();
            Until(()=>Locate<ButtonBase>(dock,"QuickLauncherRun-"+workId)?.IsVisible==true);
            var mascot=OpenCharacterMenu(dock);
            Until(()=>mascot.ContextMenu?.IsOpen==true);
            var commands=mascot.ContextMenu!.Items.OfType<MenuItem>().Single(m=>m.Header?.ToString()=="작업 환경 · 도구");
            commands.IsSubmenuOpen=true;
            var lookup=commands.Items.OfType<MenuItem>().Single(m=>m.Header?.ToString()?.StartsWith("자비스")==true);
            Until(()=>lookup.IsVisible);
            mascot.ContextMenu.IsOpen=false;
            var verifyJarvis=Dispatcher.CurrentDispatcher.InvokeAsync(()=>
            {
                var prompt=app.Windows.OfType<ProPigWindow>().Single(w=>w.Title.StartsWith("자비스"));
                try
                {
                    var phrase=Descendants(prompt).OfType<TextBox>().Single(t=>t.ToolTip?.ToString()=="직접 입력하거나 말하기");
                    Click(Descendants(prompt).OfType<Button>().Single(b=>b.Content?.ToString()=="작업 환경"));
                    Check(phrase.Text=="청연 개발 환경 열어" && sent.Count==1,"use real workspace name without execution");
                    Click(Descendants(prompt).OfType<Button>().Single(b=>b.Content?.ToString()=="찾기"));
                    Until(()=>Descendants(prompt).OfType<Button>().Any(b=>b.Content?.ToString()?.Contains("청연 개발")==true));
                    Check(Descendants(prompt).OfType<TextBlock>().Any(t=>t.Text.Contains("항목 3개")),"command summary");
                    var mic=Descendants(prompt).OfType<Button>().Single(b=>b.Content?.ToString()=="눌러서 말하기");
                    Until(()=>mic.ToolTip!=null);
                    if (LauncherDeviceCheck.SupportsKorean() == false)
                        Check(!mic.IsEnabled && Descendants(prompt).OfType<TextBlock>().Any(t=>t.Text.Contains("한국어 명령 인식")),
                            "Text search cannot re-enable an unsupported microphone.");
                    prompt.UpdateLayout();
                    GeuttunDeckEditorFlowChecks.Capture(prompt,"jarvis.png");
                    phrase.Clear();
                    Check(!Descendants(prompt).OfType<Button>().Any(b=>b.Content?.ToString()?.Contains("청연 개발")==true),"edited input clears stale command");
                }
                catch
                {
                    Console.WriteLine("INFO "+string.Join(" / ",Descendants(prompt).OfType<TextBlock>().Select(t=>t.Text)));
                    throw;
                }
                finally { prompt.Close(); }
            },DispatcherPriority.ApplicationIdle);
            lookup.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            verifyJarvis.Task.GetAwaiter().GetResult();
            Check(sent.Count==1,"a suggestion must never execute a command");
            Console.WriteLine("PASS character menu Jarvis text preview without activation");
            var roomMenu=commands.Items.OfType<MenuItem>().Single(m=>m.Header?.ToString()=="AI 단톡방…");
            var verifyDraft=Dispatcher.CurrentDispatcher.InvokeAsync(()=>
            {
                var room=app.Windows.OfType<ProPigWindow>().Single(w=>w.Title=="AI 단톡방");
                try
                {
                    Click(Descendants(room).OfType<Button>().Single(b=>b.Content?.ToString()=="배치 요약 넣기"));
                    var draft=Descendants(room).OfType<TextBox>().Single(b=>b.ToolTip?.ToString()=="요청 초안");
                    Check(draft.Text.Contains("창 3개, 화면 1개") && !draft.Text.Contains("청연"),"only counts in local draft");
                    Click(Descendants(room).OfType<Button>().Single(b=>b.Content?.ToString()=="초안 저장"));
                    room.UpdateLayout();
                    GeuttunDeckEditorFlowChecks.Capture(room,"ai-draft.png");
                }
                finally {room.Close();}
            },DispatcherPriority.ApplicationIdle);
            roomMenu.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            verifyDraft.Task.GetAwaiter().GetResult();
            Check(LauncherPreferences.For(store).AiDraft?.Contains("창 3개")==true && sent.Count==1,"saved draft without network");
            Console.WriteLine("PASS WPF local AI workspace draft without connection or send");
            var devicesMenu=commands.Items.OfType<MenuItem>().Single(m=>m.Header?.ToString()=="화면 · 장치 점검…");
            var verifyDevices=Dispatcher.CurrentDispatcher.InvokeAsync(()=>
            {
                var devices=app.Windows.OfType<ProPigWindow>().Single(w=>w.Title=="화면 · 장치 점검");
                try
                {
                    var test=Descendants(devices).OfType<Button>().Single(b=>b.Content?.ToString()=="노브 입력 확인");
                    Click(test);
                }
                finally { if (devices.IsVisible) devices.Close(); }
            },DispatcherPriority.ApplicationIdle);
            devicesMenu.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            verifyDevices.Task.GetAwaiter().GetResult();
            var config=Manager(dock,"QuickLauncherKnobToggle");
            Check(Find<Expander>(config,"QuickLauncherKnob").IsExpanded && !store.ReadAppearance().KnobEnabled,
                "device check opens the input helper without enabling global hotkeys");
            CloseManager(dock);
            Pump();
            Console.WriteLine("PASS character menu diagnostics opens the knob helper without registration");
            ChooseDockMenu(dock, "QuickLauncherLayoutEdit");
            Click(Find<ButtonBase>(dock,"QuickLauncherEdit-"+workId));
            var editor=Manager(dock,"QuickLauncherGroupName-"+workId);
            var link=Descendants(editor).OfType<Button>().Single(b=>b.Content?.ToString()=="그뚠뎃에 연결");
            Dispatcher.CurrentDispatcher.InvokeAsync(()=>
            {
                var prompt=app.Windows.OfType<ProPigWindow>().Single(w=>w.Title=="그뚠뎃에 연결");
                var tile=Descendants(prompt).OfType<Button>().First(b=>b.IsEnabled && b.ToolTip?.ToString()=="빈 키");
                Click(Descendants(prompt).OfType<Button>().Single(b=>b.Content?.ToString()=="첫 빈 키"));
                Check(tile.Content?.ToString()?.StartsWith("✓ ")==true && !store.LinkedDeck.UsesLauncherGroup(work.ActiveProfileId+"/"+workId),
                    "first free key is preview only");
                Click(Descendants(prompt).OfType<Button>().Last(b=>b.ToolTip?.ToString()=="빈 키"));
                Check(tile.Content?.ToString()?.StartsWith("✓ ")==false,"only one selected key");
                Click(tile);
                prompt.UpdateLayout();
                GeuttunDeckEditorFlowChecks.Capture(prompt,"workspace-link.png");
                Click(Descendants(prompt).OfType<Button>().Single(b=>b.Content?.ToString()=="연결"));
            },DispatcherPriority.ApplicationIdle);
            Click(link);
            Check(store.LinkedDeck.UsesLauncherGroup(work.ActiveProfileId+"/"+workId) && sent.Count==1,"key linked from editor");
            Console.WriteLine("PASS WPF first vacant key, reselection and registration without running a key");
        }
        finally {host.Close();app.Shutdown();root.Delete(true);}
    }
}
