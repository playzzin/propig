using System.Drawing;
using System.Windows.Interop;
using ProPig.Habits;
using Screen = ProPig.Habits.WindowsLaunchMonitor.Display;

internal static partial class LauncherFeatureChecks
{
    internal static bool TryRun(string[] args)
    {
        if(args is ["--launcher-soak"]) DesktopLayerChecks.RunOnFixtureDesktop("--launcher-soak-child",(uint)(60000+SoakCycles()*37500));
        else if(args is ["--launcher-soak-child"]) DesktopLayerChecks.RunSta(Soak);
        else if(args is ["--jarvis"]) Commands().GetAwaiter().GetResult();
        else if(args is ["--geuttun-package"]) DesktopLayerChecks.RunOnFixtureDesktop("--geuttun-package-child",65000);
        else if(args is ["--geuttun-package-child"]) Package();
        else if(args is ["--launcher-upgrade"]) DesktopLayerChecks.RunOnFixtureDesktop("--launcher-upgrade-child");
        else if(args is ["--launcher-upgrade-child"]) DesktopLayerChecks.RunSta(LauncherUpgradeChecks.Run);
        else if(args is ["--launcher-devices"]) DesktopLayerChecks.RunOnFixtureDesktop("--launcher-devices-child",90000);
        else if(args is ["--launcher-devices-child"]) DesktopLayerChecks.RunSta(Devices);
        else if(args is ["--deck-display"]) DesktopLayerChecks.RunOnFixtureDesktop("--deck-display-child",90000);
        else if(args is ["--deck-display-child"]) DesktopLayerChecks.RunSta(DeckDisplay);
        else if (args is ["--deck-time"]) TimeKeys();
        else if (args is ["--launcher-link"]) Link();
        else if (args is ["--launcher-workspaces"]) Workspaces();
        else if (args is ["--workspace-save" or "--workspace-restore",var key] && Guid.TryParseExact(key,"N",out _))
        {
            if (!DesktopLayerChecks.OnFixtureDesktop()) throw new InvalidOperationException();
            var store=new QuickLauncherStore(Path.Combine(Path.GetTempPath(),"propig-workspaces-"+key),"workspace-fixture");
            if (args[0]=="--workspace-save") Save(store);
            else
            {
                Restore(store).GetAwaiter().GetResult();
                DesktopLayerChecks.RunSta(NativePlacement);
            }
        }
        else if(args is ["--launcher-search"]) DesktopLayerChecks.RunOnFixtureDesktop("--launcher-search-child");
        else if(args is ["--launcher-search-child"]) DesktopLayerChecks.RunSta(Search);
        else if(args is ["--launcher-activity"]) DesktopLayerChecks.RunOnFixtureDesktop("--launcher-activity-child",65000);
        else if(args is ["--launcher-activity-child"]) DesktopLayerChecks.RunSta(Activity);
        else if(args is ["--launcher-aigit"]) Rooms();
        else if(args is ["--launcher-aigit-readonly"]) RoomsReadOnly().GetAwaiter().GetResult();
        else if(args is ["--launcher-share"]) Share();
        else if(args is ["--launcher-home-voice"]) HomeVoice().GetAwaiter().GetResult();
        else if(args is ["--launcher-first-use"]) DesktopLayerChecks.RunOnFixtureDesktop("--launcher-first-use-child");
        else if(args is ["--launcher-first-use-child"]) DesktopLayerChecks.RunSta(QuickLauncherChecks.FirstUse);
        else if(args is ["--launcher-code-pair"]) DesktopLayerChecks.RunOnFixtureDesktop("--launcher-code-pair-child",120000);
        else if(args is ["--launcher-code-pair-child"]) CodePair().GetAwaiter().GetResult();
        else if(args is ["--launcher-native"]) DesktopLayerChecks.RunOnFixtureDesktop("--workspace-native-child",60000);
        else if(args is ["--workspace-native-child"]) NativePair().GetAwaiter().GetResult();
        else if(args is ["--workspace-host",var token] && Guid.TryParseExact(token,"N",out _))
            DesktopLayerChecks.RunSta(()=>NativeHost(token));
        else return false;
        return true;
    }
    internal static void All()
    {
        Workspaces();
        Link();
        TimeKeys();
        Commands().GetAwaiter().GetResult();
        TryRun(["--geuttun-package"]);
        TryRun(["--deck-display"]);
        TryRun(["--launcher-upgrade"]);
        TryRun(["--launcher-search"]);
        TryRun(["--launcher-first-use"]);
        TryRun(["--launcher-native"]);
        TryRun(["--launcher-activity"]);
        Rooms();
        Share();
        HomeVoice().GetAwaiter().GetResult();
    }
    private static void Pass(bool condition,string text)
    {
        if (!condition) throw new InvalidOperationException(text);
        Console.WriteLine("PASS "+text);
    }
    private static void Workspaces()
    {
        var display = Screens[0];
        var anchored = new Rectangle(display.Work.X + 20, display.Work.Y + 30, 900, 600);
        var reduced = new Rectangle(anchored.X, anchored.Y, 600, 400);
        Pass(WorkspaceFrame.Capture(display, reduced).DpiResize(display, anchored, 144, 96) &&
            !WorkspaceFrame.Capture(display, reduced with { X = reduced.X + 12 }).DpiResize(display, anchored, 144, 96) &&
            !WorkspaceFrame.Capture(display, reduced with { Height = 375 }).DpiResize(display, anchored, 144, 96) &&
            !WorkspaceFrame.Capture(display, reduced, 3).DpiResize(display, anchored, 144, 96) &&
            !WorkspaceFrame.Capture(display, reduced).DpiResize(display, anchored, 96, 96),
            "DPI retry excludes moved, manually resized, maximized and same-scale windows");
        var burst=new WorkspaceReconnect();
        burst.Signal();
        int stale=burst.Generation;
        for(int i=0;i<30;i++) burst.Signal();
        Pass(!burst.Retry(stale) && burst.Retry(burst.Generation) && burst.Retry(burst.Generation) &&
            !burst.Retry(burst.Generation),"KVM burst prevents stale refresh and stops after two retries");
        var home = new WidgetMonitorAnchor("DISPLAY6", 10, 25, new string('c', 32));
        var area = new System.Windows.Rect(0, 0, 2560, 720);
        var wrong = new WidgetMonitor(1, "DISPLAY6", area, area, 1, true, new string('d', 32));
        var renamed = wrong with { Handle = 2, Device = "DISPLAY2", StableId = home.StableId };
        Pass(home.Match([wrong]) == null && home.WaitingForHome(wrong.Device, [wrong]) &&
            home.WaitingForHome(wrong.Device, [wrong with { StableId = null }]) &&
            home.WaitingForHome(wrong.Device, [wrong, renamed]) && home.Match([wrong, renamed]) == renamed &&
            !home.WaitingForHome(renamed.Device, [wrong, renamed]) &&
            !(home with { StableId = null }).WaitingForHome(wrong.Device, [wrong]),
            "KVM startup holds a reused number and incomplete identification, accepts the returned panel and legacy anchors");
        var basis=new WorkspaceFrame(Screens[1].Id,.1,.15,.4,.5,3,true);
        Pass(new WorkspaceZones(0,25,75,50).At(0,basis)==basis,"current layout retains maximization and bounds");
        foreach(var d in new[]{Display(4,-3840,0,3840,2160),Display(5,0,0,2560,720),Display(6,-1707,-961,1707,961)})
        foreach(int mode in new[]{1,2,3})
        {
            var layout=new WorkspaceZones(mode,28,78,63);
            var frames=Enumerable.Range(0,layout.Capacity).Select(i=>layout.At(i,basis)).ToArray();
            var boxes=frames.Select(f=>f.Fit(d)).ToArray();
            if(frames.Any(f=>f.Show!=1 || f.RestoreMax) || boxes.Any(b=>!d.Work.Contains(b)) ||
               boxes.Sum(b=>b.Width*b.Height)!=d.Work.Width*d.Work.Height ||
               boxes.Any(b=>boxes.Count(b.IntersectsWith)>1)) throw new InvalidOperationException("zone overlap");
        }
        Pass(true,"two, three and four custom zones including odd pixels and taskbar offset");
        var key=Guid.NewGuid().ToString("N");
        var folder=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"propig-workspaces-"+key));
        try
        {
            DesktopLayerChecks.RunOnFixtureDesktop("--workspace-save "+key);
            DesktopLayerChecks.RunOnFixtureDesktop("--workspace-restore "+key);
        }
        finally { folder.Delete(true); }
    }
    private static Screen Display(int i,int x,int y,int width,int height,bool primary=false) =>
        new(i.ToString("x32"),"fixture"+i,"화면 "+i,i,primary,new(x,y,width,height),new(x,y,width,height-40));
    private static readonly Screen[] Screens=[Display(1,-2560,0,2560,1440),Display(2,0,0,2560,1440,true),
        Display(3,2560,0,2560,1440),Display(4,0,1440,2560,720)];
    private static readonly LauncherItem[] Items=[new("청연 편집기","app",@"C:\Fixture\Code.exe"),
        new("청연 ERP","web","https://erp.invalid/check"),new("Codex","app",@"C:\Fixture\Codex.exe")];
    private static WorkspaceWindow Window(int i,int handle,bool other=false)
    {
        var item=Items[i];
        string caption=i==0 ? (other?"B - 그뚠 - Visual Studio Code":"A - 청연 - Visual Studio Code") : item.Title;
        return new(handle,(uint)handle,DateTime.UnixEpoch,item,LauncherWorkspace.Identity(item,"Test",caption),
            caption,new(Screens[1].Id,.1,.1,.6,.5,1));
    }
    private static void Save(QuickLauncherStore store)
    {
        var s=store.Read();
        var seats=Items.Select((item,i)=>new WorkspaceSeat(LauncherWorkspace.Key(item),Window(i,i+1).Identity,
            new(Screens[i].Id,.05,.1,.75,.7,i+1),Screens[i].Label)).ToArray();
        var plan=new LauncherWorkspace(LauncherWorkspace.Here,"▦",seats,0,new("default","home",
            new(Screens[3].Id,.03,.05,.94,.90,1),"제논엣지"),true);
        s=store.SaveWorkspace(s.Revision,null,6,"청연 ERP 개발",Items.ToList(),plan);
        var text=File.ReadAllText(store.FilePath);
        Pass(!text.Contains("Visual Studio Code") && s.Groups.Single().Slot==6 && !LauncherPreferences.For(store).Resume,
            "workspace save and privacy, defaults, exact slot");
        try { store.SaveWorkspace(0,null,6,"실패",Items.ToList(),plan); throw new Exception(); }
        catch (InvalidOperationException) { }
        Pass(File.ReadAllText(store.FilePath)==text,"workspace interrupted stale write keeps original");
        CheckWorkspaceEdits(plan);
    }

    private static void CheckWorkspaceEdits(LauncherWorkspace plan)
    {
        var root = Directory.CreateTempSubdirectory("workspace-edit-");
        try
        {
            var store = new QuickLauncherStore(root.FullName, "workspace-edit");
            var saved = store.SaveWorkspace(0, null, 0, "작업실", Items.ToList(), plan with { Focus = 2 });
            var id = saved.Groups.Single().Id;
            var extra = new LauncherItem("일정", "web", "https://fixture.invalid/calendar");
            void Rejected(Action mutation)
            {
                var bytes = File.ReadAllBytes(store.FilePath);
                try { mutation(); throw new Exception("Invalid workspace mutation accepted."); }
                catch (InvalidOperationException) { }
                if (!File.ReadAllBytes(store.FilePath).SequenceEqual(bytes)) throw new Exception("Rejected mutation changed saved data.");
            }
            Rejected(() => store.Ungroup(saved.Revision, id));
            Rejected(() => store.EditItem(saved.Revision, id, 1, extra));
            saved = store.Add(saved.Revision, id, null, [extra]);
            var group = saved.Groups.Single();
            Pass(group.Workspace is { Seats.Length: 4, Focus: 2 } added && added.Bound(group) && added.Seats[3] == null,
                "new targets append empty seats without shifting existing windows");
            saved = store.Remove(saved.Revision, id, 0);
            group = saved.Groups.Single();
            Pass(group.Workspace is { Seats.Length: 3, Focus: 1 } removed && removed.Bound(group) && removed.Seats[1] == plan.Seats[2],
                "remove preserves the focused target and all other seats");
            saved = store.EditItem(saved.Revision, id, 0, Items[1] with { Title = "작업 이름" });
            saved = store.Remove(saved.Revision, id, 1);
            var path = Path.Combine(root.FullName, "백업" + QuickLauncherStore.ProfileExtension);
            store.ExportProfile(path, saved.Revision, QuickLauncherSkins.DefaultMascot, () => true);
            var exported = QuickLauncherStore.InspectProfile(path).Groups.Single();
            Pass(exported.Workspace is { Focus: -1 } copy && copy.Bound(exported) && copy.Deck == null,
                "workspace export round trip drops removed focus and preserves bindings");
        }
        finally { root.Delete(true); }
    }

    private sealed class Fake:WorkspaceOps
    {
        internal List<WorkspaceWindow> Windows=[Window(0,91),Window(0,90,true),Window(1,92),Window(2,93)];
        internal Screen[] Current=Screens;
        internal int Ticks,FocusHandle;
        internal bool Missing,Denied,Timeout;
        internal Action? Moved;
        internal override Task<WorkspaceScan> Scan(CancellationToken token) => Task.FromResult(new WorkspaceScan(Current,Windows.ToList(),true));
        internal override Task<bool> ValidTarget(LauncherItem item) => Task.FromResult(!(Missing && item==Items[2]));
        internal override Task Wait(CancellationToken token)
        {
            if (++Ticks==4 && !Timeout) Windows.Add(Window(2,101));
            return Task.CompletedTask;
        }
        internal override void Focus(WorkspaceWindow w) => FocusHandle=(int)w.Handle;
        internal override Task<bool> Move(WorkspaceWindow w,Screen d,WorkspaceFrame frame,CancellationToken token)
        {
            if (Denied && w.Handle==92) throw new UnauthorizedAccessException();
            Moved?.Invoke();
            Windows[Windows.IndexOf(w)]=w with { Frame=frame };
            return Task.FromResult(true);
        }
    }
    private static async Task Restore(QuickLauncherStore store)
    {
        var s=store.Read();
        var group=s.Groups.Single();
        var fake=new Fake();
        var engine=new WorkspaceRestore(fake);
        int launches=0,deck=0;
        Task<bool> Start(int i) { launches++; return Task.FromResult(true); }
        bool Deck(WorkspaceDeck d) { deck++; return d.Frame.Display==Screens[3].Id; }
        Task<WorkspaceResult> Run()=>engine.Restore(group,()=>true,Start,_=>false,Deck,default);
        for (int i=0;i<10;i++)
        {
            fake.Current=i%2==0 ? Screens.Reverse().ToArray():Screens;
            var r=await Run();
            if (r.Steps.Any(x=>x.Failed) || r.Moves.Length!=3 || fake.Windows[1]!=Window(0,90,true)) throw new Exception("wrong project");
        }
        Pass(launches==0 && deck==10 && fake.FocusHandle==91 && s.Revision==store.Read().Revision,
            "workspace fresh process, reorder, focus, other project untouched, 10 cycles");
        var linked=await store.RunLinkAsync("default/"+group.Id,()=>true,_=>throw new Exception(),fixture:fake);
        Pass(!linked.Canceled && linked.Failed==1 && linked.FailedIndices.Length==0,"linked group routes through workspace, absent deck host reported");
        fake.Current=[Screens[1]];
        var degraded=await Run();
        Pass(degraded.Moves.Count(m => m.Pending) == 2, "missing displays are pending even after a successful fallback");
        var cycle = degraded.Moves;
        for (int turn = 0; turn < 20; turn++)
        {
            fake.Current = [Screens[1]];
            cycle = await engine.Reflow(cycle, false, () => true, default);
            if (cycle.Length != 3 || cycle.Count(m => m.Pending) != 2 ||
                cycle.Any(m => m.After.Frame.Display != Screens[1].Id)) throw new Exception($"Fallback {turn}");
            // Partial scans should leave both late monitors pending, even at the same bounds.
            cycle = await engine.Reflow(cycle, false, () => true, default);
            if (cycle.Count(m => m.Pending) != 2) throw new Exception($"Late KVM retry {turn}");
            fake.Current = turn % 2 == 0 ? Screens.Reverse().ToArray() : Screens;
            cycle = await engine.Reflow(cycle, false, () => true, default);
            if (cycle.Length != 3 || cycle.Any(m => m.Pending || m.After.Frame.Display != m.Home.Display ||
                !WorkspaceFrame.Near(m.After.Frame.Fit(Screens.Single(d => d.Id == m.Home.Display)),
                    m.Home.Fit(Screens.Single(d => d.Id == m.Home.Display)))) || launches != 0)
                throw new Exception($"Reconnect {turn}");
        }
        Pass(store.Read().Revision == s.Revision, "20 KVM remove/late retry/reconnect cycles, 60 original placements and no relaunch");
        fake.Current = [Screens[1]];
        await engine.Reflow(cycle, false, () => true, default);
        var temporary=fake.Windows.ToArray();
        fake.Current=[];
        try { await engine.Reflow(degraded.Moves,false,()=>true,default); throw new Exception("empty monitor list consumed history"); }
        catch (InvalidOperationException) { }
        Pass(fake.Windows.SequenceEqual(temporary),"empty KVM scan leaves the temporary positions intact");
        fake.Current=Screens;
        await engine.Reflow(degraded.Moves,false,()=>true,default);
        Pass(fake.Windows[0].Frame.Display==Screens[0].Id && degraded.Steps.Count(x=>x.Failed)==3 && launches==0,
            "workspace disconnect, temporary placement and return without launches");
        var booting=fake.Windows[0];
        fake.Windows.RemoveAt(0);
        var returned=await engine.Reflow(degraded.Moves,false,()=>true,default);
        Pass(returned.Length==3 && returned.Single(m=>m.Pending).Before.Handle==booting.Handle,
            "KVM transient window absence retains only the missing placement as pending");
        fake.Windows.Insert(0,booting);
        var ready=await engine.Reflow(returned,false,()=>true,default);
        Pass(ready.Length==3 && !ready.Any(m=>m.Pending) && ready[0].Before==degraded.Moves[0].Before &&
            (await engine.Reflow(ready,true,()=>true,default)).Length==3 && launches==0,
            "OS auto-return and transient window recovery keep undo history, no launches");
        fake.Windows.RemoveAt(3);
        fake.Missing=true;
        var missing=await Run();
        fake.Missing=false;
        var retried=await engine.Restore(group,()=>true,Start,_=>false,Deck,default,missing.Steps);
        Pass(missing.Summary().FailedIndices.SequenceEqual([2]) && retried.Moves is [{ Existing:false }] && launches==1 && fake.Ticks==4,
            "workspace missing target, retry only failed, delayed creation");
        fake.Windows.Add(Window(0,121));
        var ambiguous=await Run();
        Pass(ambiguous.Steps[0].Failed && launches==1,"workspace indistinguishable windows skipped");
        var saved=group.Workspace!.Seats[0]!;
        var collision=saved with { ConfirmWindow=true };
        var single=new WorkspaceScan(Screens,[Window(0,91)],true);
        Pass(single.Match(Items[0],collision)==(null,true) &&
            single.Match(Items[0],saved with {Project=@"D:\개발\청연"})==(null,true) &&
            !System.Text.Json.JsonSerializer.Serialize(saved).Contains("ConfirmWindow"),
            "same-name project survivor and unverified root never auto-reused, old seat encoding unchanged");
        var full=Window(0,91) with {Caption=@"doc - D:\개발\청연 - Visual Studio Code"};
        full=full with { Identity=LauncherWorkspace.Identity(full.Item,"Test",full.Caption) };
        var evidence=single with {Windows=[full]};
        var path=saved with {Project=@"D:\개발\청연",Identity=full.Identity};
        Pass(evidence.Match(Items[0],path).Window==full &&
            evidence.Candidates(path with {Project=@"D:\타사\청연"}).Length==0,
            "explicit VS Code root must match the full path");
        var other=fake.Windows[0];
        var picked=await engine.Restore(group,()=>true,Start,_=>throw new Exception(),Deck,default,
            choose:(_,_,_,options,_)=>new(options.Single(w=>w.Handle==121)));
        Pass(!picked.Steps[0].Failed && picked.Moves[0].Before.Handle==121 && fake.Windows[0]==other && launches==1,
            "explicit selection moves only the requested project without another launch");
        var changed=await engine.Restore(group,()=>true,Start,_=>throw new Exception(),Deck,default,
            choose:(_,_,_,options,_)=>{
                fake.Windows[0]=fake.Windows[0] with { Born=DateTime.UtcNow };
                return new(options.Single(w=>w.Handle==91));
            });
        Pass(changed.Steps[0].Failed && changed.Moves.Length==2 && launches==1,
            "recycled selected handle rejected before move");
        Pass(WorkspacePicker.Alias("2 · 기본",Screens[2])==Screens[2].Label &&
            WorkspacePicker.Alias("3 · 오른쪽",Screens[3])=="제논엣지" &&
            WorkspacePicker.Alias("ERP 검증",Screens[0])=="ERP 검증","monitor alias follows target and keeps custom names");
        var canceled=await engine.Restore(group,()=>true,Start,_=>false,Deck,new CancellationToken(true));
        Pass(canceled.Canceled && !LauncherWorkspaceSession.Busy,"workspace cancellation releases guard");
        foreach (double scale in new[]{1,1.25,1.5,2})
        {
            var monitor=Display(1,-2200,-1600,(int)(900*scale),(int)(1500*scale),true);
            var bounds=new Rectangle(monitor.Work.X+20,monitor.Work.Y+20,600,800);
            if (WorkspaceFrame.Capture(monitor,bounds,3).Fit(monitor)!=bounds) throw new Exception();
        }
        Pass(true,"workspace 100/125/150/200 percent, portrait and negative coordinates");
        fake=new Fake {Denied=true};
        engine=new WorkspaceRestore(fake);
        var denied=await Run();
        Pass(denied.Steps.Count(step=>step.Failed)==1 && denied.Steps[1].Status.Contains("권한") &&
            denied.Moves.Length==2,"access denied isolated from remaining windows");
        fake.Denied=false;
        fake.Windows[0]=fake.Windows[0] with {Frame=new(Screens[1].Id,.3,.3,.4,.4,1)};
        var moved=fake.Windows[0];
        await engine.Reflow(denied.Moves,true,()=>true,default);
        Pass(fake.Windows[0]==moved,"manual move protected at undo");
        using var stop=new CancellationTokenSource();
        fake.Moved=stop.Cancel;
        var partial=await engine.Restore(group,()=>true,Start,_=>false,Deck,stop.Token);
        Pass(partial.Canceled && partial.Moves.Length==1,"mid-restore cancellation prevents following moves");
        fake=new Fake {Timeout=true};
        fake.Windows.RemoveAt(3);
        engine=new WorkspaceRestore(fake);
        var before=launches;
        var timed=await Run();
        var late=await engine.Restore(group,()=>true,Start,_=>false,Deck,default,timed.Steps);
        Pass(launches==before+1 && late.Steps is [{Index:2,OnlyPlace:true,Failed:true}] && fake.Ticks==30,
            "timeout marks unverifiable placement and retry does not relaunch");
        var history=new LauncherWorkspaceSession.History(store.FilePath,s.ActiveProfileId,s.Revision,group,timed);
        var newWindow=Window(2,150);
        fake.Windows.Add(newWindow);
        s=LauncherWorkspaceSession.Repair(store,history,2,null,newWindow,Screens[1]);
        group=s.Groups.Single();
        var repair=LauncherWorkspaceSession.Find(store,s,group)!;
        var fixedResult=await engine.Restore(group,()=>true,Start,_=>false,Deck,default,repair.Result.Steps);
        Pass(fixedResult.Steps is [{Index:2,Failed:false}] && fixedResult.Moves.Single().After.Frame.Display==Screens[1].Id
            && launches==before+1,"repair only failed seat and change display, successful windows skipped");
        var (_, undo) = store.ReversibleEdit(() => store.Remove(s.Revision,group.Id), s.SourceProof);
        Pass(undo().Groups.Single().Id==group.Id,"workspace delete and undo preserve link");
    }

    private static void NativePlacement()
    {
        var d=WindowsLaunchMonitor.ReadDisplays().FirstOrDefault(s=>s.Primary);
        if(d==null) { Console.WriteLine("SKIP private desktop has no stable monitor"); return; }
        var w=new System.Windows.Window { Width=360,Height=240,Title="Workspace fixture" };
        try
        {
            w.Show();
            var handle=new WindowInteropHelper(w).Handle;
            var frame=new WorkspaceFrame(d.Id,.15,.12,.42,.47,1);
            Pass(WindowsLaunchMonitor.ApplyFrame(handle,d,frame) && WindowsLaunchMonitor.Frame(handle,[d]) is {} actual &&
                WorkspaceFrame.Near(frame.Fit(d),actual.Fit(d)),"native private desktop window placement");
            Console.WriteLine("INFO isolated window activation "+w.Activate());
        }
        finally { w.Close(); }
    }
}
