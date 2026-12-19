using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;

namespace ProPig.Habits;

internal sealed partial class GeuttunDeckView
{
    internal void PickWorkspace(int? requested = null) => WithFeedback(() =>
    {
        if (!CanLocate || !FlushInspectorEdit() || Page is not { IsGroup:false } page)
        {
            Say("키 폴더를 닫고 연결할 페이지를 열어 주세요.");
            return;
        }
        int slot=requested ?? Enumerable.Range(0,buttons.Count)
            .FirstOrDefault(i=>!page.IsReserved(i) && !page.Keys.ContainsKey(i),-1);
        if (slot<0 || page.IsReserved(slot) || page.Keys.ContainsKey(slot))
        {
            Say("작업 환경을 연결할 빈칸이 필요해요. 다른 페이지를 선택해 주세요.",warning:true);
            return;
        }
        var at=RegistrationAt(slot,GeuttunDeckBatchKind.Registration);
        var choices=store.LinkedLauncher.GroupChoices().Where(c=>c.Symbol!=null).ToArray();
        var dialog=LauncherTools.Dialog("작업 환경 연결",435,400,Window.GetWindow(this));
        bool create=false;
        LauncherGroupChoice? pick=null;
        var body=LauncherTools.Body(dialog,LauncherTools.Row(LauncherTools.Action("취소",dialog.Close),
            LauncherTools.Action("현재 창 배치 저장…",()=>{ create=true; dialog.Close(); },true)));
        body.Children.Add(LauncherTools.Text($"‘{page.Name}’ {slot+1}번에 연결",false,16));
        body.Children.Add(LauncherTools.Text("저장한 환경을 고르면 버튼 하나로 앱과 창 배치를 불러올 수 있어요. 프로필 전환은 작업 환경에 저장한 경우에만 적용돼요.",true));
        if (choices.Length==0) body.Children.Add(LauncherTools.Text("아직 저장한 환경이 없어요. 먼저 ‘현재 창 배치 저장’을 눌러 앱과 위치를 선택하세요."));
        foreach(var choice in choices)
        {
            var button=LauncherTools.Action(choice.Symbol+"   "+choice.Caption,()=>{pick=choice; dialog.Close();});
            button.ToolTip=choice.Details;
            AutomationProperties.SetAutomationId(button,"DeckWorkspace-"+choice.Target);
            body.Children.Add(button);
        }
        dialog.ShowDialog();
        if (!SameRegistration(at)) return;
        if (create)
        {
            if (FindLauncher?.Invoke() is not { IsVisible:true }) OpenLinkedLauncher();
            _=Dispatcher.InvokeAsync(()=>
            {
                if (!current() || !IsLoaded) return;
                if (FindLauncher?.Invoke() is { } view) view.SaveWorkspaceForDeck();
                else Say("그뚠런처에서 ‘작업 환경 저장’을 선택해 주세요.");
            },DispatcherPriority.ContextIdle);
            return;
        }
        if (pick==null) return;
        var parts=pick.Target.Split('/');
        var group=store.LinkedLauncher.LinkedProfile(parts[0]).Groups.FirstOrDefault(g=>g.Id==parts[1]);
        if (group is not { Workspace:not null } || group.Name!=pick.Name || !group.Items.Select(i=>i.Title).SequenceEqual(pick.Titles))
            throw new InvalidOperationException("작업 환경이 바뀌었어요. 목록을 다시 열어 주세요.");
        var key=ProgramTransfer.AsKey(parts[0],group);
        if (CommitSlotChanges(at,[new(slot,null,key)],false,"작업 환경 연결"))
            ShowLayoutNotice($"{slot+1}번에 ‘{pick.Name}’ 환경을 연결했어요");
    });
}

internal sealed partial class QuickLauncherView
{
    internal void SaveWorkspaceForDeck()
    {
        if (Position() is { } at && !busy) _=SaveWorkspace(at);
        else Say("진행 중인 작업을 마친 뒤 ‘작업 환경 저장’을 선택하세요.");
    }
}
