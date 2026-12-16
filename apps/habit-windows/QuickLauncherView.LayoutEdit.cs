using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace ProPig.Habits;

internal sealed partial class QuickLauncherView
{
    private bool editingLayout;
    private string? moveSource;
    private void ClearLayoutEditing() { editingLayout=false; moveSource=null; }
    private void SetLayoutEditing(bool edit)
    {
        if(Position()==null || dockFolded) return;
        if (KeepProfileDraft()) return;
        if (showingConfiguration) ManagerWindow?.Close();
        editingLayout=edit;moveSource=null;drag=null;ClearHighlight();
        RenderDock();
        Say(edit?"배치 편집 중 · 바로가기를 끌거나, 이동할 버튼과 놓을 칸을 차례로 누르세요.":"배치 편집을 마쳤습니다.");
        CharacterButton?.Focus();
    }
    private void PaintLayoutMode()
    {
        if (CharacterButton is not { } handle) return;
        string title = QuickLauncherCompanion.Supports(appearance.Mascot) ? "그뚠이" : "런처 설정";
        string prefix = stripActive ? (state?.Profiles.FirstOrDefault(p => p.Id == state.ActiveProfileId)?.Name ?? "기본") + " · " : "";
        string action = editingLayout ? "배치 편집 중 · 메뉴에서 완료 (Esc)" : "클릭하면 바로가기 추가와 런처 관리";
        string help = "끌어서 이동 · 우클릭으로 메뉴" + (showDropHint ? " · 파일이나 링크를 놓아 등록" : "");
        handle.ToolTip = $"{prefix}{title} · {action}\n{help}";
        handle.Background = editingLayout ? Colors.Hover : Brushes.Transparent;
        handle.ClearValue(BorderBrushProperty);
        AutomationProperties.SetName(handle, $"{prefix}{title} · 바로가기 추가 및 런처 관리");
        AutomationProperties.SetItemStatus(handle, editingLayout ? "배치 편집 중" : "");
        AutomationProperties.SetHelpText(handle, action + " · " + help);
    }
    private void PickMoveSource(At at,LauncherGroup group)
    {
        if(!editingLayout || busy || !Valid(at)) return;
        if(moveSource is {} from && from!=group.Id)
        {
            moveSource=null;Reorder(at,from,group.Id,false);return;
        }
        moveSource=moveSource==group.Id?null:group.Id;
        RenderDock();
        if(dockButtons.TryGetValue(group.Id,out var selected)) selected.Focus();
        Say(moveSource==null?"이동 선택을 해제했습니다.":$"‘{group.Name}’ 이동 · 빈칸 또는 앞에 놓을 바로가기를 누르세요.");
    }
    private bool PlaceSelectionInVacancy(At at,int slot)
    {
        if(!editingLayout || moveSource is not {} source || !Valid(at)) return false;
        moveSource=null;
        Save(at,()=>store.MoveTo(at.Revision,source,slot),$"{slot+1}번 칸으로 옮겼습니다.",source);
        return true;
    }
    private Border? cutMark;

    private void PaintCutMark()
    {
        if (cutMark?.Parent is Grid previous) previous.Children.Remove(cutMark);
        cutMark = null;
        if (editingLayout || clip?.Button is not { Move: true } cut || cut.Profile != state?.ActiveProfileId ||
            !dockButtons.TryGetValue(cut.Group.Id, out var button) || button.Content is not Grid art) return;
        cutMark = Identify(AddMoveMark(art, true), "QuickLauncherCutSource", "이동할 바로가기");
    }

    private Border AddMoveMark(Grid surface,bool selected)
    {
        var icon=GlyphLabel("\uE72A",7.5);icon.Foreground=selected?Colors.SheetInk:Colors.Dim;
        var grip=new Border { Width=13,Height=9,Child=icon,IsHitTestVisible=false,CornerRadius=new(3),Margin=new(0,0,0,1),
            HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Bottom,
            Background=selected?Accent:Colors.Sheet,BorderBrush=Colors.Edge,BorderThickness=new(.65) };
        surface.Children.Add(grip);
        return grip;
    }
}
