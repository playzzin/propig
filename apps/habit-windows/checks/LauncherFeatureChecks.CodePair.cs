using System.Diagnostics;
using System.IO;
using ProPig.Habits;

internal static partial class LauncherFeatureChecks
{
    // Opt-in only. Use a dedicated, signature-verified VS Code ZIP extraction.
    private static async Task CodePair()
    {
        if(!DesktopLayerChecks.OnFixtureDesktop()) throw new InvalidOperationException();
        var exe=Environment.GetEnvironmentVariable("PROPIG_TEST_PORTABLE_CODE");
        if(exe==null || !Path.IsPathFullyQualified(exe) || Path.GetFileName(exe)!="Code.exe" ||
            !File.Exists(exe) || Directory.Exists(Path.Combine(Path.GetDirectoryName(exe)!,"data")))
            throw new ArgumentException("Set PROPIG_TEST_PORTABLE_CODE to a dedicated Code.exe without a data directory.");
        exe=Path.GetFullPath(exe);
        var root=Directory.CreateTempSubdirectory("geuttun-code-test-").FullName;
        string data=Path.Combine(root,"data");
        var user=Directory.CreateDirectory(Path.Combine(data,"User"));
        File.WriteAllText(Path.Combine(user.FullName,"settings.json"),"""
            {"telemetry.telemetryLevel":"off","update.mode":"none","extensions.autoCheckUpdates":false,
             "extensions.autoUpdate":false,"workbench.startupEditor":"none","window.restoreWindows":"none",
             "window.title":"${activeEditorShort} - ${rootName} - ${appName}"}
            """);
        var children=new List<Process>();
        void Start(string parent)
        {
            var folder=Directory.CreateDirectory(Path.Combine(root,parent,"SameProject"));
            string file=Path.Combine(folder.FullName,"index.txt");
            File.WriteAllText(file,parent);
            var start=new ProcessStartInfo(exe) {UseShellExecute=false,WorkingDirectory=root,CreateNoWindow=true,
                ArgumentList={"--new-window","--disable-extensions","--disable-telemetry","--disable-updates",
                    "--skip-welcome","--skip-release-notes","--disable-gpu","--user-data-dir",data,
                    "--extensions-dir",Path.Combine(root,"extensions"),folder.FullName,file} };
            foreach(var key in new[]{"VSCODE_IPC_HOOK_CLI","VSCODE_PORTABLE","ELECTRON_RUN_AS_NODE"}) start.Environment.Remove(key);
            children.Add(Process.Start(start)??throw new IOException());
        }
        var ops=new WorkspaceOps();
        async Task<WorkspaceScan> WaitFor(int count)
        {
            for(int i=0;i<45;i++)
            {
                await Task.Delay(400);
                var scan=await ops.Scan(default);
                var windows=scan.Windows.Where(w=>w.Pid==children[0].Id &&
                    w.Item.Target.Equals(exe,StringComparison.OrdinalIgnoreCase) && w.Caption.Contains("SameProject")).ToList();
                if(scan.Complete && windows.Count==count && windows.All(w=>w.Caption.Contains("index.txt")))
                    return scan with { Windows=windows };
            }
            throw new TimeoutException($"Expected {count} private Code windows. Primary exited={children[0].HasExited}");
        }
        try
        {
            Start("Blue");
            var first=(await WaitFor(1)).Windows.Single();
            Start("Green");
            await WaitFor(2);
            await Task.Delay(800);
            var scan=await WaitFor(2);
            var blue=scan.Windows.Single(first.SameLife);
            var green=scan.Windows.Single(w=>w.Handle!=blue.Handle);
            Pass(scan.Collides(blue) && green.Pid==blue.Pid,"real VS Code same process, same project leaf and file name");
            var home=scan.Screens.Single(d=>d.Id==blue.Frame.Display);
            var right=scan.Screens.FirstOrDefault(d=>d.Bounds.Left>home.Bounds.Left && d.Work.Height>950)??home;
            var frame=new WorkspaceFrame(right.Id,.12,.14,.64,.68,1);
            var store=new QuickLauncherStore(root,null);
            var seat=new WorkspaceSeat(LauncherWorkspace.Key(blue.Item),blue.Identity,frame,right.Label,ConfirmWindow:scan.Collides(blue));
            var state=store.SaveWorkspace(0,null,0,"Code pair",[blue.Item],
                new(LauncherWorkspace.Here,"★",[seat],-1,null,true));
            var group=state.Groups.Single();
            var page=store.LinkedDeck.LinkPages().First(p=>p.Vacant.Length>0);
            store.LinkToDeck(state.Revision,state.ActiveProfileId,group.Id,page,page.Vacant[0],false);
            var reopened=new QuickLauncherStore(root,null);
            var link=reopened.LinkedDeck.Read().Pages.Single(p=>p.Id==page.Page).Keys[page.Vacant[0]].Target;
            var refused=await reopened.RunLinkAsync(link,()=>true,_=>throw new InvalidOperationException("unexpected launch"),
                confirm:_=>GroupApproval.Once,fixture:ops);
            var still=await WaitFor(2);
            Pass(refused.Failed==1 && still.Windows.All(w=>scan.Windows.Single(w.SameLife).Frame==w.Frame),
                "real same-name linked key refuses ambiguous move after store reopen");
            var restore=new WorkspaceRestore(ops);
            var result=await restore.Restore(reopened.Read().Groups.Single(),()=>true,
                _=>throw new Exception("launch"),_=>false,_=>false,default,choose:(_,_,_,options,_)=>new(options.Single(blue.SameLife)));
            var observed=await WaitFor(2);
            var moved=observed.Windows.Single(blue.SameLife);
            var actual=moved.Frame.Fit(right);
            Console.WriteLine($"INFO monitors={scan.Screens.Length} differentDisplay={home.Id!=right.Id} goal={frame.Fit(right)} pixelBounds={actual}");
            Pass(result.Moves is [{Existing:true}] && observed.Windows.Single(green.SameLife).Frame==green.Frame &&
                moved.Frame.Display==right.Id && WorkspaceFrame.Near(frame.Fit(right),actual),
                "explicit Code choice reaches the target display and bounds, identical peer unchanged");
            var undone=await restore.Reflow(result.Moves,true,()=>true,default);
            var final=await WaitFor(2);
            var original=final.Windows.Single(blue.SameLife);
            Pass(undone.Length==1 && original.Frame.Display==home.Id &&
                WorkspaceFrame.Near(blue.Frame.Fit(home),original.Frame.Fit(home)) && final.Windows.Single(green.SameLife).Frame==green.Frame,
                "real Code choice undo restores only the moved project");

            var edge = scan.Screens.FirstOrDefault(d => d.Bounds.Width == 2560 && d.Bounds.Height == 720 && d.Id != home.Id);
            if (edge != null)
            {
                var goal = new WorkspaceFrame(edge.Id, .03, .04, .86, .91, 1);
                Pass(await ops.Move(original, edge, goal, default), "real Code project moves to the wide display");
                var wide = await WaitFor(2);
                var selected = wide.Windows.Single(blue.SameLife);
                Console.WriteLine($"INFO wide display goal={goal.Fit(edge)} observed={selected.Frame.Fit(edge)}");
                Pass(selected.Frame.Display == edge.Id && WorkspaceFrame.Near(selected.Frame.Fit(edge), goal.Fit(edge)) &&
                    wide.Windows.Single(green.SameLife).Frame == green.Frame, "only the selected Code project stays at the wide display bounds");
                Pass(await ops.Move(selected, home, blue.Frame, default), "real Code project returns across display scales");
                var back = await WaitFor(2);
                var actualHome = back.Windows.Single(blue.SameLife);
                Pass(actualHome.Frame.Display == home.Id && WorkspaceFrame.Near(blue.Frame.Fit(home), actualHome.Frame.Fit(home)) &&
                    back.Windows.Single(green.SameLife).Frame == green.Frame, "both Code windows keep their original bounds after wide display restore");
            }
            else Console.WriteLine("SKIP separate 2560x720 display unavailable");
        }
        finally
        {
            foreach(var child in children)
            {
                using(child)
                {
                    if(child.HasExited) continue;
                    // Only processes started above, with disposable projects under this unique root.
                    child.Kill(entireProcessTree:true);
                    child.WaitForExit(6000);
                }
            }
            for(int i=0;i<20 && Directory.Exists(root);i++)
            {
                try { Directory.Delete(root,true); }
                catch(IOException) when(i<19) { await Task.Delay(250); }
            }
        }
    }
}
