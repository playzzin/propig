using System.Windows;
using System.Windows.Controls;
using static ProPig.Habits.LauncherTools;

namespace ProPig.Habits;

internal static partial class LauncherWorkspaceSession
{
    internal static LauncherState Repair(QuickLauncherStore store,History h,int index,LauncherItem? item,
        WorkspaceWindow? window,WindowsLaunchMonitor.Display? display,bool ambiguous=false)
    {
        var group=h.Group;
        var plan=group.Workspace!;
        var state=store.Read();
        if(h.Path!=store.FilePath || state.Revision!=h.Revision || h.Profile!=state.ActiveProfileId ||
            !h.Result.Steps.Any(s=>s.Index==index && s.Failed) ||
            state.Groups.FirstOrDefault(g=>g.Id==group.Id) is not {} current ||
            LauncherWorkspace.Signature(current)!=LauncherWorkspace.Signature(group))
            throw new InvalidOperationException("목록이 바뀌었습니다. 작업 환경을 다시 확인하세요.");
        var items=current.Items.ToList();
        WorkspaceSeat?[] seats=[..plan.Seats];
        if(index==-1 && plan.Deck is {} deck && display!=null)
            plan=plan with { Deck=deck with { Frame=deck.Frame with { Display=display.Id },Alias=WorkspacePicker.Alias(deck.Alias,display) } };
        else if((uint)index<items.Count)
        {
            var previous=items[index];
            var seat=seats[index];
            if((window?.Item??item) is {} replacement)
            {
                if(replacement.Action!=previous.Action) throw new ArgumentException("같은 종류의 대상을 선택하세요.");
                items[index]=previous with { Target=replacement.Target };
                if(window!=null)
                    seat=new(LauncherWorkspace.Key(replacement),window.Identity,seat?.Frame??window.Frame,
                        seat?.Alias??"",replacement.Target==previous.Target && window.Identity==seat?.Identity ? seat.Project : null,
                        ambiguous || seat?.ConfirmWindow==true && seat.Identity==window.Identity);
                else if(replacement.Target!=previous.Target) seat=null;
            }
            seats[index]=display!=null && seat!=null?seat with {Frame=seat.Frame with {Display=display.Id},Alias=WorkspacePicker.Alias(seat.Alias,display)}:seat;
            plan=plan with { Seats=seats };
        }
        else throw new InvalidOperationException("항목을 다시 선택하세요.");
        var result=store.SaveWorkspace(h.Revision,group.Id,null,current.Name,items,plan);
        var steps=h.Result.Steps.Select(s=>s.Index==index?s with {
            Status="변경됨 · 다시 시도하세요.",OnlyPlace=window!=null || item==null && s.OnlyPlace }:s).ToArray();
        var revised=h with {Revision=result.Revision,Group=result.Groups.Single(g=>g.Id==group.Id),
            Result=h.Result with { Steps=steps }};
        if(last==h) last=revised;
        Results[group.Id]=revised;
        return result;
    }
}

internal sealed partial class QuickLauncherView
{
    private async Task RepairStep(At at,LauncherWorkspaceSession.History h,int index)
    {
        if(!Valid(at) || busy) return;
        try
        {
            var scan=await QuickLauncherOpenWindows.ReadWorkspace(CancellationToken.None);
            if(!Valid(at) || !scan.Complete) return;
            var group=h.Group;
            var seat=index<0?null:group.Workspace!.Seats[index];
            var old=index<0?null:group.Items[index];
            var dialog=Dialog("작업 항목 복구",540,428,Window.GetWindow(this));
            var apply=Action("수정 저장",()=>dialog.DialogResult=true,true);
            var panel=Body(dialog,Row(Action("취소",dialog.Close),apply));
            panel.Children.Add(Heading(old?.Title??"그뚠뎃"));
            var displays=scan.Screens;
            var monitor=LauncherTools.Pick("변경할 화면",new[]{"화면 유지"}.Concat(displays.Select(s=>s.Label)));
            panel.Children.Add(Row(Text("배치"),monitor));
            var windows=scan.Windows.Where(w=>w.Item.Action==old?.Action).ToArray();
            var choice=LauncherTools.Pick("다시 연결할 창",new[]{"현재 연결 유지"}.Concat(windows.Select(w=>w.Caption+" · "+WorkspacePicker.Location(w,scan))));
            var target=Input("실행 경로",old?.Target??"",4096);
            if(old!=null)
            {
                panel.Children.Add(Text("실행 중인 창을 고르면 원래 구역에 연결합니다.",true));
                panel.Children.Add(choice);
                var title=Text("",true);
                panel.Children.Add(title);
                panel.Children.Add(Text("실행 경로"));
                panel.Children.Add(target);
                panel.Children.Add(Text("경로만 바꾸면 실행만 합니다. 위치도 복구하려면 해당 창을 연 뒤 위에서 선택하세요.",true));
                choice.SelectionChanged+=(_,_)=>
                {
                    var w=windows.ElementAtOrDefault(choice.SelectedIndex-1);
                    title.Text=w?.Caption??"";
                    target.Text=w?.Item.Target??old.Target;
                    target.IsEnabled=w==null;
                    monitor.IsEnabled=w!=null || seat!=null;
                };
                monitor.IsEnabled=seat!=null;
            }
            if(dialog.ShowDialog()!=true || !Valid(at)) return;
            var replacement=windows.ElementAtOrDefault(choice.SelectedIndex-1);
            var display=displays.ElementAtOrDefault(monitor.SelectedIndex-1);
            LauncherItem? item=null;
            if(old!=null && replacement==null && !string.Equals(old.Target,target.Text.Trim(),StringComparison.Ordinal))
                { var text=target.Text.Trim(); item=await Task.Run(()=>QuickLauncherStore.FromEntry(new(false,text))); }
            if(!Valid(at) || replacement==null && item==null && display==null) return;
            Save(at,()=>LauncherWorkspaceSession.Repair(store,h,index,item,replacement,display,replacement!=null && scan.Collides(replacement)),
                "수정했습니다. 작업 결과에서 실패한 항목만 다시 시도하세요.",group.Id);
            if(Position() is {} saved && saved.Revision==at.Revision+1)
                WorkspaceDetails(saved,state!.Groups.Single(g=>g.Id==group.Id));
        }
        catch(OperationCanceledException) { Say("창 확인 시간이 초과됐습니다.",true); }
        catch(Exception e) when(WorkspaceRestore.Recoverable(e)) { Report(at,e); }
    }
}
