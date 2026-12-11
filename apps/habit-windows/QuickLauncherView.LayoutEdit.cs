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
        editingLayout=edit;moveSource=null;drag=null;ClearHighlight();
        RenderDock();
        Say(edit?"배치 편집 중 · 바로가기를 끌거나, 이동할 버튼과 놓을 칸을 차례로 누르세요.":"배치 편집을 마쳤습니다.");
        dockMenu?.Focus();
    }
    private void PaintLayoutMode()
    {
        if(dockMenu==null) return;
        var mark=editingLayout ? GlyphLabel("\uE70F",13) : Mark("menu",Colors.Dim);
        dockMenu.Content=!editingLayout && stripActive && dockAdd?.IsVisible==true
            ? new Viewbox {Width=14,Height=7,Child=mark,IsHitTestVisible=false} : mark;
        if(editingLayout && dockMenu.Content is TextBlock pencil) pencil.Foreground=Accent;
        dockMenu.Background=editingLayout?Colors.Hover:Brushes.Transparent;
        dockMenu.ToolTip=editingLayout?"배치 편집 중 · 메뉴에서 완료 (Esc)":"런처 메뉴 · 이곳에 파일·폴더·링크를 놓아 추가";
        AutomationProperties.SetName(dockMenu,editingLayout?"배치 편집 중 · 런처 메뉴":"런처 메뉴");
        AutomationProperties.SetItemStatus(dockMenu,editingLayout?"배치 편집 중":"");
        AutomationProperties.SetHelpText(dockMenu,"메뉴에서 바로가기를 추가하거나 배치 편집을 시작합니다. 파일이나 링크를 이 버튼에 놓아도 빈칸에 등록됩니다.");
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
    private void AddMoveMark(Grid surface,bool selected)
    {
        var icon=GlyphLabel("\uE72A",7.5);icon.Foreground=selected?Colors.SheetInk:Colors.Dim;
        var grip=new Border { Width=13,Height=9,Child=icon,IsHitTestVisible=false,CornerRadius=new(3),Margin=new(0,0,0,1),
            HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Bottom,
            Background=selected?Accent:Colors.Sheet,BorderBrush=Colors.Edge,BorderThickness=new(.65) };
        surface.Children.Add(grip);
    }
}
