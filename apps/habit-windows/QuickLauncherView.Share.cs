using Microsoft.Win32;
using System.Windows;
using System.Windows.Controls;
using static ProPig.Habits.LauncherTools;

namespace ProPig.Habits;

internal sealed partial class QuickLauncherView
{
    private const string ShareFilter="그뚠 공유 파일|*"+LauncherShare.Extension;
    private void ExportSelection(At at)
    {
        if(!Valid(at)) return;
        var dialog=Dialog("외부 공유 파일 만들기",500,560,ManagerWindow??Window.GetWindow(this));
        var include=Check("버튼",true);
        var group=Check("실행 그룹",true);
        var workspace=Check("작업 환경",true);
        var theme=Check("테마와 캐릭터",true);
        var art=Check("그림 포함");
        var names=Check("직접 지정한 이름 포함");
        var links=Check("그뚠뎃 연결 키");
        var preview=Text("");
        var panel=Body(dialog,Row(Action("취소",dialog.Close),Action("파일 만들기",()=>
        {
            if(!Valid(at)) return;
            var data=Collect();
            var picker=new SaveFileDialog { Title="외부 공유 파일 만들기",Filter=ShareFilter,OverwritePrompt=true,
                DefaultExt=LauncherShare.Extension, FileName="그뚠"+LauncherShare.Extension };
            if(picker.ShowDialog(dialog)!=true || !Valid(at) || store.Read().Revision!=at.Revision) return;
            data.Write(picker.FileName);
            dialog.Close();
            Say("실행 대상과 화면 정보를 제외한 공유 파일을 저장했습니다.");
        },true)));
        LauncherShare Collect()=>LauncherShare.Create(state!,appearance,links.IsChecked==true?store.LinkedDeck.Read():null,
            include.IsChecked==true,group.IsChecked==true,workspace.IsChecked==true,theme.IsChecked==true,
            art.IsChecked==true,names.IsChecked==true);
        void Preview()
        {
            var bundle=Collect();
            preview.Text=$"버튼 {bundle.Buttons.Length}개 · 연결 키 {bundle.Links.Length}개\n"+
                string.Join("\n",bundle.Buttons.Select(b=>$"{b.Slot+1}   {b.Name}   ·   "+string.Join(" / ",b.Items.Select(i=>i.Name))));
        }
        panel.Children.Add(Text("계정, 실행 경로, 웹 주소와 화면 정보는 제외합니다. 이름과 그림을 포함하면 개인정보가 없는지 확인하세요.",true));
        panel.Children.Add(Row(include,group,workspace));
        panel.Children.Add(Row(theme,links,art,names));
        panel.Children.Add(preview);
        foreach(var choice in new[]{include,group,workspace,theme,links,art,names})
            choice.Click+=(_,_)=>LauncherTools.Safe(Preview);
        Preview();
        dialog.ShowDialog();
    }

    private async Task ImportSelection(At at)
    {
        if(!Valid(at) || state==null) return;
        var owner=ManagerWindow??Window.GetWindow(this);
        try
        {
            var pick=new OpenFileDialog { Title="공유 파일 미리보기",Filter=ShareFilter,CheckFileExists=true };
            if(pick.ShowDialog(owner)!=true) return;
            var data=await Task.Run(()=>LauncherShare.Read(pick.FileName));
            if(!Valid(at)) return;
            var dialog=Dialog("공유 파일 미리보기",605,620,owner);
            var settings=Check("테마를 런처 전체에 적용");
            settings.IsEnabled=data.Theme!=null;
            var links=Check($"그뚠뎃 새 프로필에 연결 키 {data.Links.Length}개 추가");
            links.IsEnabled=data.Links.Length>0;
            var capture=Check("작업 환경에 현재 열린 창의 배치 연결");
            capture.IsEnabled=data.Buttons.Any(b=>b.WorkspaceIcon!=null);
            var panel=Body(dialog,Row(Action("취소",dialog.Close),Action("새 프로필로 가져오기",()=>dialog.DialogResult=true,true)));
            panel.Children.Add(Text($"{data.Name}   ·   {data.Buttons.Length}개   ·   {data.Layout}",false,16));
            panel.Children.Add(Text("각 대상을 이 PC에서 지정하세요. 배치가 없는 항목은 실행만 합니다. 가져온 뒤 버튼에서 현재 창 배치를 추가할 수 있습니다.",true));
            panel.Children.Add(Row(settings,links,capture));
            var fields=new Dictionary<(int,int),TextBox>();
            foreach(var row in data.Buttons)
            {
                panel.Children.Add(Text($"{row.Slot+1}   {row.Name}   {row.WorkspaceIcon}"));
                for(int i=0;i<row.Items.Length;i++)
                {
                    var item=row.Items[i];
                    var field=Input(item.Name+" · "+item.Kind,"",2048);
                    field.Width=320;
                    fields[(row.Slot,i)]=field;
                    var entry=Row(field);
                    if (item.Kind!="web") entry.Children.Add(Action("찾기…",()=>
                    {
                        if (item.Kind=="folder")
                        {
                            var folder=new OpenFolderDialog();
                            if(folder.ShowDialog(dialog)==true) field.Text=folder.FolderName;
                        }
                        else
                        {
                            var file=new OpenFileDialog();
                            if(file.ShowDialog(dialog)==true) field.Text=file.FileName;
                        }
                    }));
                    panel.Children.Add(Text($"   {item.Name}  ·  {item.Kind}",true));
                    panel.Children.Add(entry);
                }
            }
            Dictionary<(int,int),LauncherItem> targets=[];
            dialog.Closing+=(_,args)=>
            {
                if(dialog.DialogResult!=true) return;
                foreach(var (position,field) in fields)
                {
                    var expected=data.Buttons.Single(b=>b.Slot==position.Item1).Items[position.Item2];
                    try
                    {
                        var target=QuickLauncherStore.FromEntry(new(false,field.Text));
                        if(target.Action!=expected.Kind) throw new ArgumentException();
                        targets[position]=target;
                    }
                    catch(Exception e) when(WorkspaceRestore.Recoverable(e))
                    {
                        args.Cancel=true;field.Focus();field.BringIntoView();
                        MessageBox.Show(dialog,"‘"+expected.Name+"’의 "+expected.Kind+" 대상을 연결해 주세요.","대상 확인");
                        break;
                    }
                }
            };
            if(dialog.ShowDialog()!=true || !Valid(at)) return;
            var scan=capture.IsChecked==true ? await QuickLauncherOpenWindows.ReadWorkspace(default) : null;
            if(!Valid(at)) return;
            const string message="새 공유 프로필을 추가했습니다.";
            ChangeConfiguration(at,()=>
            {
                var added=store.ImportShare(at.Revision,data,targets,scan,settings.IsChecked==true,links.IsChecked==true,at.SourceProof);
                void RefreshBoth()
                {
                    ReadDockAppearance();
                    LauncherWorkspaceSession.Host?.RefreshLinkedDeck();
                }
                ForgetEdits();
                editTip = added.State.SourceProof;
                lastEdit=new(added.State.Revision,()=>{ var old=added.Undo();RefreshBoth();return old; },message);
                RefreshBoth();
                return added.State;
            },message,InProfiles,focusId:"QuickLauncherConfigProfile");
        }
        catch(OperationCanceledException) { Say("가져오기를 취소했습니다.",true); }
        catch(Exception e) when(WorkspaceRestore.Recoverable(e)) { if(Valid(at)) Report(at,e); }
    }
}

internal sealed partial class HabitApp
{
    internal void RefreshLinkedDeck()
    {
        if (WorkspaceDeckWindow is {} window && DeckView(window) is { IsEditing:false } view) view.ReloadProfiles();
    }
}
