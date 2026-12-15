using System.IO;
using ProPig.Habits;

internal static partial class LauncherFeatureChecks
{
    private static async Task Commands()
    {
        var root=Directory.CreateTempSubdirectory();
        try
        {
            var store=new QuickLauncherStore(root.FullName,"assistant");
            Save(store);
            var deck=store.LinkedDeck;
            var first=deck.Read().ActivePageId;
            var page=deck.AddPage("개발").ActivePageId;
            deck.SelectPage(first);
            var state=store.Read();
            var group=state.Groups.Single();
            state=store.Rename(state.Revision,group.Id,"청연 개발");
            group=state.Groups.Single();
            var prefs=LauncherPreferences.For(store,p=>p.VoiceNames=new(){[state.ActiveProfileId+"/"+group.Id]="코딩"});
            var names=GeuttunCommand.Catalog(store,state,prefs);
            VoiceChoice[] voice=[new(group,"코딩"),new(new("other","문서",[]),"쓰기")];
            Pass(VoiceChoice.AliasConflict(voice,group,"쓰 기",[]) &&
                VoiceChoice.AliasConflict(voice,group,"그뚠뎃 개발 페이지 보여 줘",["개발"]) &&
                VoiceChoice.AliasConflict(voice,group,"방금 배치 되돌려",[]) &&
                !VoiceChoice.AliasConflict(voice,group,"편집",[]) &&
                VoiceChoice.Match(voice,"코딩 작업 환경 열어").Single().Button==group &&
                VoiceChoice.Match(voice,"코딩 환경 열어 줘").Single().Button==group,
                "speech vocabulary matches Rust workspace forms and rejects alias collisions");
            const string query="청연 개발 환경 열어";
            Task<(GeuttunCommand? Match,string Message)> Ask(string text)=>GeuttunCommand.Interpret(text,names,default);
            Pass((await GeuttunCommand.Interpret(query,names,default,(_,_)=>Task.FromResult("old\tworkspace\t0"))).Match==null &&
                (await GeuttunCommand.Interpret(query,names,default,(s,_)=>Task.FromResult(s[..32]+"\tworkspace\t300"))).Match==null,
                "Jarvis rejects stale response and invalid target");
            var timeout=await GeuttunCommand.Interpret(query,names,default,async (_,token)=>
                {await Task.Delay(1000,token);return "";},15);
            var exited=await GeuttunCommand.Interpret(query,names,default,(_,_)=>throw new EndOfStreamException());
            var canceled=await GeuttunCommand.Interpret(query,names,new CancellationToken(true),(_,t)=>Task.FromCanceled<string>(t));
            Pass(timeout.Match==null && exited.Match==null && canceled.Match==null &&
                store.Read().Revision==state.Revision && deck.Read().ActivePageId==first,"timeout, exit and cancellation have no side effects");
            if(GeuttunCommand.BundledHash==null)
            {
                Pass((await Ask(query)).Match==null && VoiceChoice.Match([new(group,"코딩")],query).Length==1,"without optional core, manual lookup remains available");
                Console.WriteLine("SKIP Rust process integration not bundled");
                return;
            }
            var work=await Ask(query);
            if(work.Match==null) throw new Exception("resolver failed: "+work.Message+" "+File.Exists(GeuttunCommand.Bundled));
            Pass(work.Match.Id==group.Id && work.Match.Kind=="workspace" && (await Ask("코딩 시작")).Match==work.Match,
                "native Rust query and alias map to one registered workspace");
            var duplicate=await GeuttunCommand.Interpret(query,[..names,work.Match with {Id="second"}],default);
            Pass((await Ask("앱 삭제")).Match==null && duplicate.Match==null && duplicate.Message.Contains("겹") &&
                (await Ask("코딩\n실행")).Match==null,"unregistered, ambiguous and multiline commands rejected");
            var change=await Ask("그뚠뎃 개발 페이지 보여줘");
            deck.SelectCommandPage(change.Match!);
            Pass(deck.Read().ActivePageId==page,"registered Korean deck page selected");
            deck.SelectPage(first);
            var fake=new Fake();
            var result=await QuickLauncherRunner.RunAsync(store,state,work.Match.Id,null,()=>true,_=>throw new Exception(),
                confirm:_=>GroupApproval.Once,fixture:fake);
            var recorded=LauncherWorkspaceSession.Find(store,state,group)!;
            Pass(!result.Canceled && recorded.Result.Moves.Length==3 && recorded.Result.Steps.Single(s=>s.Failed).Index==-1,
                "command runs existing restore path, reports absent physical deck host");
            var undo=await Ask("방금 배치 되돌려");
            Pass(undo.Match?.Kind=="undo" && (await new WorkspaceRestore(fake).Reflow(recorded.Result.Moves,true,
                ()=>true,default)).Length==3,"Korean undo restores simulated existing windows");
            try
            {
                await GeuttunCommand.Communicate(GeuttunCommand.Bundled,GeuttunCommand.BundledHash,"invalid\n",default);
                throw new Exception();
            }
            catch(InvalidDataException){}
            Pass((await Ask(query)).Match!=null,"real engine rejects invalid frame and restarts");
        }
        finally {LauncherWorkspaceSession.Reset();root.Delete(true);}
    }
}
