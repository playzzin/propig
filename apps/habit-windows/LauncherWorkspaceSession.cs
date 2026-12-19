using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using static ProPig.Habits.LauncherTools;

namespace ProPig.Habits;

// All entry points (including linked deck keys) call this on the WPF dispatcher after group approval.
internal static partial class LauncherWorkspaceSession
{
    internal sealed record History(string Path,string Profile,long Revision,LauncherGroup Group,WorkspaceResult Result,
        WorkspaceDeckPlacement? DeckPlacement = null);
    private static readonly Dictionary<string,History> Results=new();
    private static History? last;
    private static CancellationTokenSource? session;
    internal static bool CanUndo(QuickLauncherStore store)=>last?.Path==store.FilePath && !Busy;
    internal static bool Busy => session!=null;
    internal static HabitApp? Host;
    internal static void CancelActive()=>session?.Cancel();
    internal static void Reset()
    {
        session?.Cancel();
        Results.Clear();
        last=null;
    }
    internal static History? Find(QuickLauncherStore store,LauncherState state,LauncherGroup group) =>
        Results.TryGetValue(group.Id,out var h) && h.Path==store.FilePath && h.Profile==state.ActiveProfileId &&
        LauncherWorkspace.Signature(group)==LauncherWorkspace.Signature(h.Group) ? h with { Revision=state.Revision,Group=group } : null;

    internal static async Task<LauncherRunResult> Run(QuickLauncherStore store,LauncherState state,LauncherGroup group,
        Func<bool> current,Func<int,Task<bool>> launch,bool retry,WorkspaceOps? fixture=null)
    {
        if (Busy) return new(0,0,true,"이미 작업 환경을 복원 중입니다.");
        var previous=retry?Find(store,state,group):null;
        if (retry && previous==null) return new(0,0,true,"목록이 바뀌었습니다. 작업 환경을 다시 확인하세요.");
        using var stop=new CancellationTokenSource();
        session=stop;
        var engine=new WorkspaceRestore(fixture??new());
        ProPigWindow? progress=null;
        try
        {
            if (fixture==null && Application.Current!=null)
            {
                progress=Dialog("작업 환경 복원",360,178);
                var body=Body(progress,Row(Action("복원 취소",stop.Cancel)));
                body.Children.Add(Text(group.Name+" · 창과 화면을 확인하고 있습니다."));
                progress.Closed+=(_,_)=>stop.Cancel();
                progress.Show();
            }
            bool Ask(LauncherItem item) => fixture==null && Application.Current!=null &&
                MessageBox.Show($"‘{item.Title}’와 일치하는 창을 구분하지 못했습니다. 새로 열까요?\n기존 창은 옮기지 않습니다.",
                    "창 확인",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes;
            bool placed=false;
            var placement = previous?.DeckPlacement;
            var result=await engine.Restore(group,current,launch,Ask,d =>
            {
                // A retry from a temporary screen still belongs to the original undo point.
                if (placement != null)
                    return placed = Host?.ApplyWorkspaceDeck(store, placement, d, undo:false) == true;
                placement = Host?.BeginWorkspaceDeck(store, d);
                return placed = placement != null;
            },
                stop.Token,previous?.Result.Steps,progress==null ? null :
                    (item,seat,scan,windows,open)=>WorkspacePicker.Choose(progress,item,seat,scan,windows,open));
            // A linked deck key can intentionally change its own source page as the last step.
            // Confirm account and revision instead of treating that single transition as cancellation.
            if (!current() && !(placed && Host?.WorkspaceReady(store)==true && !stop.IsCancellationRequested &&
                store.Read().Revision==state.Revision)) return new(0,0,true,"목록이 변경되어 중단했습니다.");
            if (previous!=null)
            {
                var replaced=result.Steps.Select(s=>s.Index).ToHashSet();
                result=result with { Steps=[..previous.Result.Steps.Where(s=>!replaced.Contains(s.Index)),..result.Steps],
                    Moves=[..previous.Result.Moves.Where(p=>!result.Moves.Any(m=>p.Before.SameLife(m.Before))),
                        ..result.Moves.Select(m=>previous.Result.Moves.FirstOrDefault(p=>p.Before.SameLife(m.Before)) is {} prior
                            ?m with {Before=prior.Before,Existing=prior.Existing}:m)] };
            }
            long rev=state.Revision;
            if (fixture==null && !result.Canceled && group.Workspace!.Machine==LauncherWorkspace.Here && group.Workspace.Bound(group))
            {
                var target=group.Workspace.SwitchTo??state.ActiveProfileId;
                if (result.Steps.All(s=>!s.Failed) && store.Read().ActiveProfileId!=target && state.Profiles.Any(p=>p.Id==target) && !store.LinkedDeck.Read().AutoProfilesLocked)
                {
                    rev=store.SelectProfile(rev,target).Revision;
                    Host?.RefreshWorkspaceProfile();
                }
                if (result.Steps.All(s=>!s.Failed))
                    LauncherPreferences.For(store,p=> { p.Last=state.ActiveProfileId+"/"+group.Id; p.Signature=LauncherWorkspace.Signature(group); });
            }
            last=Results[group.Id]=new(store.FilePath,state.ActiveProfileId,rev,group,result,placement);
            if (Results.Count>32) Results.Remove(Results.Keys.First());
            var summary=result.Summary();
            if (fixture==null && summary.Failed>0 && !summary.Canceled && Application.Current!=null)
                Details(last,store);
            return summary;
        }
        finally
        {
            if (progress?.IsVisible==true) progress.Close();
            session=null;
        }
    }

    internal static void Details(History h,QuickLauncherStore store,Action<int>? repair=null,Action? retry=null)
    {
        if (h.Path!=store.FilePath) return;
        var dialog=Dialog("작업 결과",478,400);
        var actions=Row(Action("닫기",dialog.Close));
        var panel=Body(dialog,actions);
        panel.Children.Add(Text(h.Group.Name,false,17));
        foreach(var s in h.Result.Steps.OrderBy(s=>s.Index<0?int.MaxValue:s.Index))
        {
            var row=Row(Text((s.Failed?"!  ":"✓  ")+s.Name+"   ·   "+s.Status));
            if(s.Failed && s.Index>=-1 && repair!=null)
                row.Children.Add(Action(s.Index<0?"화면 변경":"경로 수정 · 화면 변경",()=>{dialog.Close();repair(s.Index);}));
            panel.Children.Add(row);
        }
        if (repair!=null)
        {
            if (h.Result.Steps.Any(s=>s.Failed && s.Index>=-1) && retry!=null)
                actions.Children.Add(Action(h.Result.Steps.Where(s=>s.Failed).All(s=>s.OnlyPlace) ?
                    "배치만 다시 시도":"실패 항목 다시 시도",()=>{dialog.Close();retry();},true));
        }
        else panel.Children.Add(Text("런처 버튼 우클릭 → 작업 결과에서 경로·화면 변경과 재시도를 할 수 있습니다.",true));
        dialog.ShowDialog();
    }

    internal static async Task<bool> Rearrange(QuickLauncherStore store,bool undo,Func<bool> current,bool automatic=false)
    {
        if (Busy) return false;
        if (last is not {} h || h.Path!=store.FilePath || automatic && !h.Group.Workspace!.Reconnect) return true;
        if (!current()) return false;
        using var stop=new CancellationTokenSource();
        session=stop;
        try
        {
            bool Valid() => current() && !stop.IsCancellationRequested && last==h &&
                store.LinkedProfile(h.Profile) is {} profile && profile.Groups.FirstOrDefault(g=>g.Id==h.Group.Id) is {} g &&
                LauncherWorkspace.Signature(g)==LauncherWorkspace.Signature(h.Group);
            if (!Valid()) return true;
            var moved=await new WorkspaceRestore(new()).Reflow(h.Result.Moves,undo,Valid,stop.Token);
            if (!Valid()) return true;
            bool settled=!moved.Any(m=>m.Pending);
            bool deckMoved = false;
            if (h.Group.Workspace!.Deck is {} d && h.DeckPlacement is { Released: false } placement)
            {
                deckMoved = Host?.ApplyWorkspaceDeck(store, placement, d, undo) == true;
                if (!undo) settled &= deckMoved && !placement.WaitingForDisplay;
            }
            last=undo ? null : h with { Result=h.Result with { Moves=moved } };
            if (undo) MessageBox.Show($"기존 창 {moved.Length + (deckMoved ? 1 : 0)}개를 되돌렸습니다. 새 앱과 직접 이동한 창은 그대로 유지합니다.","배치 되돌리기");
            return settled;
        }
        catch(Exception e) when (WorkspaceRestore.Recoverable(e)||e is OperationCanceledException)
        {
            if (!automatic && !stop.IsCancellationRequested && current())
                MessageBox.Show("창이나 화면 목록을 확인하지 못했습니다. 연결이 안정되면 다시 시도하세요.","작업 환경");
            return false;
        }
        finally { session=null; }
    }
}
