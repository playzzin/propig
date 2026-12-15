using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using ProPig.Habits;

// Two native windows owned by a separate short-lived fixture application on the same unswitched
// desktop. An apphost with its own name is required because the picker excludes WidgetChecks.
internal static partial class LauncherFeatureChecks
{
    private static void NativeHost(string key)
    {
        if(!DesktopLayerChecks.OnFixtureDesktop()) throw new InvalidOperationException();
        HabitApp.EnablePerMonitorDpi();
        var app=new Application();
        using var ready=EventWaitHandle.OpenExisting("Local\\WorkspaceReady"+key);
        using var stop=EventWaitHandle.OpenExisting("Local\\WorkspaceStop"+key);
        var clock=Stopwatch.StartNew();
        var timer=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(100) };
        timer.Tick+=(_,_)=>{ if (stop.WaitOne(0) || clock.Elapsed.TotalSeconds>35) app.Shutdown(); };
        timer.Start();
        foreach(var project in new[]{"청연","그뚠"})
            new Window { Title=project+" - fixture",Width=400,Height=300,WindowStartupLocation=WindowStartupLocation.CenterScreen }.Show();
        ready.Set();
        app.Run();
    }

    private static async Task NativePair()
    {
        if(!DesktopLayerChecks.OnFixtureDesktop()) throw new InvalidOperationException();
        var root=Directory.CreateTempSubdirectory("propig-native-workspace-");
        string key=Guid.NewGuid().ToString("N");
        using var stop=new EventWaitHandle(false,EventResetMode.ManualReset,"Local\\WorkspaceStop"+key);
        using var ready=new EventWaitHandle(false,EventResetMode.ManualReset,"Local\\WorkspaceReady"+key);
        Process? child=null;
        try
        {
            string exe=Path.Combine(root.FullName,"TestWorkspace.exe");
            File.Copy(Path.Combine(AppContext.BaseDirectory,"ProPig.WidgetChecks.exe"),exe);
            foreach(var file in Directory.EnumerateFiles(AppContext.BaseDirectory,"ProPig.*"))
                if(file.EndsWith(".dll") || file.EndsWith(".json"))
                    File.Copy(file,Path.Combine(root.FullName,Path.GetFileName(file)));
            child=Process.Start(new ProcessStartInfo(exe) { UseShellExecute=false,CreateNoWindow=true,
                ArgumentList={"--workspace-host",key} });
            if(child==null || !ready.WaitOne(10000)) throw new InvalidOperationException("private desktop host unavailable");
            var ops=new WorkspaceOps();
            var scan=await ops.Scan(default);
            var pair=scan.Windows.Where(w=>w.Pid==child.Id).ToArray();
            Pass(pair.Length==2 && pair[0].Identity!=pair[1].Identity,"native same executable both project windows visible");
            var chosen=pair.Single(w=>w.Caption.StartsWith("청연"));
            var other=pair.Single(w=>w!=chosen);
            var screen=scan.Screens.First(d=>d.Primary);
            var frame=new WorkspaceFrame(screen.Id,.14,.10,.54,.57,1);
            var store=new QuickLauncherStore(root.FullName,null);
            var state=store.SaveWorkspace(0,null,0,"fixture",[chosen.Item],
                new(LauncherWorkspace.Here,"★",[new(LauncherWorkspace.Key(chosen.Item),chosen.Identity,frame,"main")],-1,null,true));
            var group=state.Groups.Single();
            var page=store.LinkedDeck.LinkPages().First(p=>p.Vacant.Length>0);
            store.LinkToDeck(state.Revision,state.ActiveProfileId,group.Id,page,page.Vacant[0],false);
            state=store.SaveWorkspace(state.Revision,group.Id,null,"청연 개발",group.Items,group.Workspace! with { Icon="✦" });
            group=state.Groups.Single();
            int starts=0;
            var first=store.RunLinkAsync("default/"+group.Id,()=>true,_=>starts++,confirm:_=>GroupApproval.Once,fixture:ops);
            var again=await QuickLauncherRunner.RunAsync(store,state,group.Id,null,()=>true,_=>starts++,fixture:ops);
            var completed=await first;
            var after=await ops.Scan(default);
            Pass(again.Canceled && completed.Failed==0 && starts==0 &&
                WorkspaceFrame.Near(after.Windows.Single(w=>w.Handle==chosen.Handle).Frame.Fit(screen),frame.Fit(screen)) &&
                after.Windows.Single(w=>w.Handle==other.Handle).Frame==other.Frame,
                "native linked key duplicate guard, verified placement, second project unchanged");
            var history=LauncherWorkspaceSession.Find(store,state,group)!;
            await new WorkspaceRestore(ops).Reflow(history.Result.Moves,true,()=>true,default);
            var restored=await ops.Scan(default);
            var original=scan.Screens.Single(s=>s.Id==chosen.Frame.Display);
            Pass(WorkspaceFrame.Near(chosen.Frame.Fit(original),restored.Windows.Single(w=>w.Handle==chosen.Handle).Frame.Fit(original)),
                "native placement undo");
            var edge = scan.Screens.FirstOrDefault(s => s.Bounds.Width == 2560 && s.Bounds.Height == 720 && s.Id != original.Id);
            if (edge != null)
            {
                var desired = new WorkspaceFrame(edge.Id, .07, .08, .74, .81, 1);
                var window = restored.Windows.Single(w => w.Handle == chosen.Handle);
                Pass(await ops.Move(window, edge, desired, default), "mixed DPI across processes to wide display");
                await Task.Delay(240); // Observe again after the other process redraws.
                var moved = await ops.Scan(default);
                var observed = moved.Windows.Single(w => w.Handle == chosen.Handle).Frame;
                Console.WriteLine($"INFO foreign desired={desired.Fit(edge)} settled={observed.Fit(edge)}");
                Pass(observed.Display == edge.Id && WorkspaceFrame.Near(observed.Fit(edge), desired.Fit(edge)),
                    "external display geometry holds after the DPI change");
                Pass(await ops.Move(moved.Windows.Single(w => w.Handle == chosen.Handle), original, chosen.Frame, default),
                    "mixed DPI across processes back to original display");
                await Task.Delay(240);
                var settled = await ops.Scan(default);
                observed = settled.Windows.Single(w => w.Handle == chosen.Handle).Frame;
                Pass(observed.Display == original.Id && WorkspaceFrame.Near(observed.Fit(original), chosen.Frame.Fit(original)),
                    "external window returned to its original size after the DPI change");
                Pass(settled.Windows.Single(w => w.Handle == other.Handle).Frame == other.Frame,
                    "second project untouched by DPI correction");
            }
            stop.Set();
            if(!child.WaitForExit(7000)) throw new InvalidOperationException();
            var config=child.StartInfo;
            child.Dispose();
            ready.Reset();stop.Reset();
            child=Process.Start(config);
            if(child==null || !ready.WaitOne(10000)) throw new InvalidOperationException();
            var reopened=new QuickLauncherStore(root.FullName,null);
            var keyTarget=reopened.LinkedDeck.Read().Pages.Single(p=>p.Id==page.Page).Keys[page.Vacant[0]].Target;
            Pass(reopened.GroupChoices().Single() is {Name:"청연 개발", Symbol:"✦"} && keyTarget=="default/"+group.Id,
                "linked key and dynamic face after reopening both stores");
            var next=await reopened.RunLinkAsync(keyTarget,()=>true,_=>starts++,confirm:_=>GroupApproval.Once,fixture:ops);
            var newScan=await ops.Scan(default);
            var newProject=newScan.Windows.Single(w=>w.Pid==child.Id && w.Caption.StartsWith("청연"));
            Pass(starts==0 && next.Failed==0 && WorkspaceFrame.Near(newProject.Frame.Fit(screen),frame.Fit(screen)),
                "native new process identity and profile reopen");
            stop.Set();
            if(!child.WaitForExit(7000)) throw new InvalidOperationException();
            child.Dispose();
            child=null;
            ready.Reset();stop.Reset();
            var launched=await reopened.RunLinkAsync(keyTarget,()=>true,request=>
            {
                if(request.FileName!=exe || ++starts!=1) throw new Exception("unexpected launch target");
                child=Process.Start(config);
            },confirm:_=>GroupApproval.Once,fixture:ops);
            // Placement can finish while the fixture is still bringing up its other project.
            // Wait outside the app's restore path and assert both windows after startup settles.
            if(!ready.WaitOne(10000)) throw new TimeoutException("fixture did not finish opening both projects");
            var actual=await ops.Scan(default);
            var moves=LauncherWorkspaceSession.Find(reopened,reopened.Read(),group)!.Result.Moves;
            Pass(launched.Requested==1 && launched.Failed==0 && starts==1 && actual.Windows.Count(w=>w.Pid==child!.Id)==2 &&
                moves is [{Existing:false}] && actual.Windows.Any(w=>w.Pid==child!.Id &&
                    w.Caption.StartsWith("청연") && WorkspaceFrame.Near(w.Frame.Fit(screen),frame.Fit(screen))),
                "missing program started once, real isolated child observed and placed");
            var undo=await new WorkspaceRestore(ops).Reflow(moves,true,()=>true,default);
            Pass(undo.Length==0 && !child!.HasExited,"undo leaves a newly launched program running");
        }
        finally
        {
            stop.Set();
            bool exited=child==null || child.WaitForExit(8000);
            child?.Dispose();
            if(exited) root.Delete(true);
        }
    }
}
