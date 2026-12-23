using System.Windows;
using System.Windows.Controls;

namespace ProPig.Habits;

internal sealed partial class QuickLauncherView
{
    internal void RefreshWorkspaceProfile()
    {
        if(!Live || !IsVisible || dockFolded) return;
        HoldManualProfile();
        Reload();
    }
    private async Task SaveWorkspace(At at,LauncherGroup? group=null,int? slot=null)
    {
        if (!Valid(at) || busy) return;
        if (PreviewExternal != null) { Say(PreviewExternal("창 배치 저장")); return; }
        try
        {
            if (group==null && state!.Groups.Count>=QuickLauncherStore.MaxGroups)
                throw new ArgumentException("프로필에 빈칸이 없습니다. 다른 프로필을 선택하세요.");
            WorkspaceScan scan;
            SetBusy(true);
            try { scan=await QuickLauncherOpenWindows.ReadWorkspace(CancellationToken.None); }
            finally { if (lifetime==at.Lifetime) SetBusy(false); }
            if (!Valid(at)) return;
            var definition=WorkspacePicker.Show(Window.GetWindow(this),store,state!,group,scan);
            if (definition==null || !Valid(at)) return;
            var original=state!;
            Save(at,()=>store.SaveWorkspace(at.Revision,group?.Id,slot,definition.Name,definition.Items,definition.Plan),
                "작업 환경을 저장했습니다.",group?.Id,showCreated:group==null);
            if(definition.Connect && Position() is {} saved && saved.Revision==at.Revision+1 &&
                state!.Groups.FirstOrDefault(g=>group==null?original.Groups.All(o=>o.Id!=g.Id):g.Id==group.Id) is {} added)
                ConnectDeck(saved,added);
        }
        catch (OperationCanceledException) { Say("창 확인 시간이 초과됐습니다. 다시 시도하세요.",true); }
        catch (Exception e) when (WorkspaceRestore.Recoverable(e)) { Report(at,e); }
    }
    private void WorkspaceActions(ContextMenu options,At at)
    {
        if (PreviewExternal != null) return;
        var item=Identify(new MenuItem { Header="현재 작업 환경 저장…" },"QuickLauncherSaveWorkspace","현재 작업 환경 저장");
        item.Click+=(_,_)=>_ = SaveWorkspace(at);
        var actions=Identify(new MenuItem { Header="작업 환경 · 도구" },"QuickLauncherTools","작업 환경 · 도구");
        actions.Items.Add(item);
        MenuItem Add(string label,Action click)
        {
            var entry=new MenuItem { Header=label };
            entry.Click+=(_,_)=> { if(Valid(at)) LauncherTools.Safe(click); };
            actions.Items.Add(entry);
            return entry;
        }
        var undo=Add("배치 되돌리기",()=>_ = LauncherWorkspaceSession.Rearrange(store,true,()=>Valid(at)));
        var detect=Add("화면 다시 감지",()=>_ = LauncherWorkspaceSession.Rearrange(store,false,()=>Valid(at)));
        undo.ToolTip=detect.ToolTip="이 계정에서 마지막으로 복원한 배치에 적용합니다.";
        actions.SubmenuOpened+=(_,_)=>undo.IsEnabled=detect.IsEnabled=LauncherWorkspaceSession.CanUndo(store);
        var startup=new MenuItem { Header="로그인 후 마지막 작업 복원", IsCheckable=true };
        actions.SubmenuOpened+=(_,_)=>LauncherTools.Safe(()=>startup.IsChecked=LauncherPreferences.For(store).Resume);
        startup.ToolTip="그뚠뎃이 로그인 시 시작될 때만 동작합니다. 시작 프로그램 등록은 유지합니다.";
        startup.Click+=(_,_)=> { if (Valid(at)) LauncherTools.Safe(()=>LauncherPreferences.For(store,p=>p.Resume=startup.IsChecked)); };
        actions.Items.Add(startup);
        var devices = Add("화면 · 장치 점검…", () =>
        {
            var dialog = LauncherDeviceCheck.Dialog(Window.GetWindow(this), () =>
                !appearance.KnobEnabled ? "꺼짐" : knob == null ? "대기" :
                $"{Enumerable.Range(1,3).Count(id => knob.ErrorFor(id) == null)} / 3개 등록");
            if (dialog.ShowDialog() == true && Valid(at)) ShowLauncherConfiguration(showDial: true);
        });
        System.Windows.Automation.AutomationProperties.SetAutomationId(devices, "QuickLauncherDevices");
        actions.Items.Add(new Separator());
        Add("통합 검색   Ctrl+K",FindProgram);
        Add("전역 검색 단축키…",()=>LauncherWorkspaceSession.Host?.ConfigureSearch(store,Window.GetWindow(this)));
        Add("AI 단톡방…",()=>AiRoom(at));
        Add("자비스 · 글로 쓰기 / 말하기…",()=>ShowVoice(at));
        Add("스마트홈…",()=>SmartHome(at));
        options.Items.Add(actions);
    }

    private void WorkspaceDetails(At at,LauncherGroup group)
    {
        if(!Valid(at) || LauncherWorkspaceSession.Find(store,state!,group) is not {} h) return;
        LauncherWorkspaceSession.Details(h,store,index=>_ = RepairStep(at,h,index),()=>
        {
            retryGroup=new(at,group.Id,h.Result.Steps.Where(s=>s.Failed && s.Index>=0).Select(s=>s.Index).ToArray());
            _=Run(at,group.Id,null,retryGroup);
        });
    }
}
