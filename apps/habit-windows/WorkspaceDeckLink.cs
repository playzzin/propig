using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using static ProPig.Habits.LauncherTools;

namespace ProPig.Habits;

internal sealed record LinkPage(string Profile,string ProfileName,string Page,string Name,
    GeuttunDeckGrid Grid,int[] Vacant);

internal sealed partial class GeuttunDeckStore
{
    internal LinkPage[] LinkPages()
    {
        List<ReservedDeckKey> reserved=[];
        var state=Load(historyKeys:reserved);
        return Profiles(state).SelectMany(p=>
        {
            var profile=state.Profiles?.FirstOrDefault(d=>d.Id==p.Id);
            var pages=p.Id==ActiveProfile(state)?state.Pages:profile?.Pages??[];
            var grid=profile?.Grid??GeuttunDeckGrid.Default;
            return pages.Where(page=>!page.IsGroup).Select(page=>new LinkPage(p.Id,p.Name,page.Id,page.Name,grid,
                Enumerable.Range(0,grid.Capacity).Where(slot=>!page.Keys.ContainsKey(slot) &&
                    !reserved.Any(key=>key.Keys==page.Keys && key.Slot==slot)).ToArray()));
        }).ToArray();
    }

    // Do not switch the user's profile to install a key. Hidden historic keys are occupied too.
    internal void LinkEmpty(LinkPage destination,int slot,GeuttunDeckKey key)
    {
        List<ReservedDeckKey> protectedSlots=[];
        string Add(GeuttunDeckState state)
        {
            var profile=state.Profiles?.FirstOrDefault(d=>d.Id==destination.Profile);
            var pages=destination.Profile==ActiveProfile(state)?state.Pages:profile?.Pages;
            var page=pages?.SingleOrDefault(p=>p.Id==destination.Page && !p.IsGroup);
            if(page==null || destination.Grid!=(profile?.Grid??GeuttunDeckGrid.Default) ||
                (uint)slot>=destination.Grid.Capacity || !destination.Vacant.Contains(slot) || page.Keys.ContainsKey(slot) ||
                protectedSlots.Any(k=>k.Keys==page.Keys && k.Slot==slot)) throw new InvalidOperationException(Changed);
            WriteSlot(state,page.Keys,slot,null,key,restoring:false);
            return $"‘{key.Title}’ 연결";
        }
        if(ActiveProfile(Read())==destination.Profile)
            EditLayout(state=>ActiveProfile(state)==destination.Profile?Add(state):throw new InvalidOperationException(Changed),
                registration:true,protectedSlots:protectedSlots);
        else Load(state=>
        {
            if(ActiveProfile(state)==destination.Profile) throw new InvalidOperationException(Changed);
            Add(state);
        },forceSnapshot:true,historyKeys:protectedSlots);
    }
}

internal sealed partial class QuickLauncherStore
{
    internal void LinkToDeck(long revision,string profile,string id,LinkPage page,int slot,bool copy, EditProof? expected = null)
    {
        var state=Destination(revision,profile);
        if (expected != null && state.SourceProof != expected) throw new HistoryConflict();
        if(state.ActiveProfileId!=profile) throw new InvalidOperationException(Stale);
        var original=Find(state.Groups,id);
        if(original.Items.Count==0) throw new InvalidOperationException(Stale);
        var group=original;
        Func<LauncherState>? rollback=null;
        if(copy)
        {
            if(state.Groups.Count>=MaxGroups) throw new InvalidOperationException("독립 사본을 만들 런처 빈칸이 없습니다.");
            var free=FreeInOrder(state.Groups,1).First();
            var clone=original with {Name=ShortName(original.Name," 복사본")};
            var (updated, undo) = ReversibleEdit(
                () => PlaceButton(revision, new(profile, clone, false), profile, free), state.SourceProof);
            group=updated.Groups.Single(g=>g.Slot==free);
            rollback=undo;
        }
        try
        {
            LinkedDeck.LinkEmpty(page,slot,new(group.Name,"launcher-group",profile+"/"+group.Id,"#23584F","grid"));
        }
        catch
        {
            rollback?.Invoke();
            throw;
        }
    }
}

internal sealed partial class HabitApp
{
    internal void LinkReady(QuickLauncherStore store,bool refresh)
    {
        if(!WorkspaceReady(store)) throw new InvalidOperationException("현재 계정을 다시 확인해 주세요.");
        if(WorkspaceDeckWindow is {} window && DeckView(window) is {} view)
        {
            if(view.IsEditing || view.IsSequenceRunning) throw new InvalidOperationException("그뚠뎃 편집이나 실행을 마치고 연결하세요.");
            if(refresh) view.ReloadProfiles();
        }
    }
}

internal sealed partial class QuickLauncherView
{
    private void ConnectDeck(At at,LauncherGroup group)
    {
        if(!Valid(at) || busy) return;
        var pages=store.LinkedDeck.LinkPages();
        var profiles=pages.DistinctBy(p=>p.Profile).ToArray();
        var dialog=Dialog("그뚠뎃에 연결",640,590,Window.GetWindow(this));
        var preview=Text("");
        var confirm=Action("연결",()=>dialog.DialogResult=true,true);
        var back=Action("취소",dialog.Close);
        back.IsCancel=true;
        var bottom=new DockPanel();
        var buttons=Row(back,confirm);
        DockPanel.SetDock(buttons,Dock.Right);
        bottom.Children.Add(buttons);
        bottom.Children.Add(preview);
        var body=Body(dialog,bottom);
        var profile=LauncherTools.Pick("프로필",profiles.Select(p=>p.ProfileName),Math.Max(0,Array.FindIndex(profiles,
            p=>p.Profile==group.Workspace?.Deck?.Profile)));
        var page=LauncherTools.Pick("페이지",[]);
        var grid=new UniformGrid();
        var copy=Check("독립 사본 만들기");
        var hint=Text("",true);
        var title=Text(group.Name,false,18);
        var image=GeuttunDeckArtwork.LoadKeyImage(group.Items[0].ValidImage?.Text)?.Create(36);
        var stats=Text("",true,12);
        var vacant=Action("첫 빈 키",()=>{});
        var header=new DockPanel();
        var summary=Row(stats,vacant);
        DockPanel.SetDock(summary,Dock.Right);
        header.Children.Add(summary);
        title.TextTrimming=TextTrimming.CharacterEllipsis;
        title.TextWrapping=TextWrapping.NoWrap;
        title.ToolTip=group.Name;
        header.Children.Add(Row((FrameworkElement?)image??Text(group.Workspace?.Icon??"▦",false,26),title));
        body.Children.Add(header);
        body.Children.Add(Row(Text("프로필",true),profile,Text("페이지",true),page));
        body.Children.Add(Card(grid));
        var notice=Text("",true,12);
        body.Children.Add(notice);
        body.Children.Add(copy);
        body.Children.Add(hint);
        int selected=-1;
        LinkPage? target=null;
        LinkPage[] available=[];
        void Update()
        {
            bool clone=copy.IsChecked==true;
            confirm.Content=clone?"복사 후 연결":"연결";
            System.Windows.Automation.AutomationProperties.SetName(confirm,confirm.Content.ToString());
            vacant.IsEnabled=target?.Vacant.Length>0;
            stats.Text=target==null?"":$"{target.Grid.Label}   ·   빈 키 {target.Vacant.Length}개";
            notice.Text=target?.Grid.DeviceNotice(target.Grid,false)??"";
            notice.Visibility=notice.Text.Length>0?Visibility.Visible:Visibility.Collapsed;
            confirm.IsEnabled=selected>=0 && (!clone || state!.Groups.Count<QuickLauncherStore.MaxGroups);
            preview.Text=selected<0?(target?.Vacant.Length==0?"이 페이지에 빈 키가 없습니다.":"빈 키 번호를 선택하세요."):
                $"{target!.ProfileName}   ›   {target.Name}   ›   {selected+1}번 키"+
                (selected>=GeuttunDeckGrid.Default.Capacity?"   ·   화면 전용":"");
            hint.Text=!clone?"연결하면 런처에서 바꾼 이름과 그림, 실행 항목이 키에 반영됩니다.":
                state!.Groups.Count>=QuickLauncherStore.MaxGroups?"런처에 사본을 만들 빈칸이 없습니다.":
                "런처 빈칸에 새 버튼을 만들고 연결합니다. 원본을 바꿔도 사본은 그대로입니다.";
        }
        void SelectKey(int slot)
        {
            if(target==null || !target.Vacant.Contains(slot)) return;
            if(selected>=0)
            {
                var old=(Button)grid.Children[selected];
                old.Content=(selected+1).ToString();
                old.SetResourceReference(StyleProperty,"HabitButton");
                System.Windows.Automation.AutomationProperties.SetItemStatus(old,"빈 키");
            }
            selected=slot;
            var key=(Button)grid.Children[slot];
            key.Content=$"✓ {slot+1}";
            key.SetResourceReference(StyleProperty,"HabitPrimaryButton");
            System.Windows.Automation.AutomationProperties.SetItemStatus(key,"선택됨");
            key.Focus();
            key.BringIntoView();
            Update();
        }
        vacant.Click+=(_,_)=>{if(target?.Vacant is [var first,..]) SelectKey(first);};
        void Fill()
        {
            selected=-1;
            grid.Children.Clear();
            target=available.ElementAtOrDefault(page.SelectedIndex);
            if(target!=null)
            {
                grid.Columns=target.Grid.Columns;
                foreach(int i in Enumerable.Range(0,target.Grid.Capacity))
                {
                    var b=Action((i+1).ToString(),()=>SelectKey(i));
                    b.IsEnabled=target.Vacant.Contains(i);
                    b.MinHeight=40;
                    b.Padding=new(2);
                    b.ToolTip=b.IsEnabled?"빈 키":"사용 중";
                    System.Windows.Automation.AutomationProperties.SetName(b,$"{i+1}번 키 · {b.ToolTip}"+
                        (i>=GeuttunDeckGrid.Default.Capacity?" · 화면 전용":""));
                    if(!b.IsEnabled) b.Content="–";
                    grid.Children.Add(b);
                }
            }
            Update();
        }
        void Pages()
        {
            if(profile.SelectedIndex<0) return;
            available=pages.Where(p=>p.Profile==profiles[profile.SelectedIndex].Profile).ToArray();
            page.ItemsSource=available.Select(p=>p.Name).ToArray();
            page.SelectedIndex=Math.Max(0,Array.FindIndex(available,p=>p.Page==group.Workspace?.Deck?.Page));
            Fill();
        }
        profile.SelectionChanged+=(_,_)=>Pages();
        page.SelectionChanged+=(_,_)=>Fill();
        copy.Click+=(_,_)=>Update();
        Pages();
        if(dialog.ShowDialog()!=true || target==null || !Valid(at)) return;
        try
        {
            LauncherWorkspaceSession.Host?.LinkReady(store,false);
            store.LinkToDeck(at.Revision,state!.ActiveProfileId,group.Id,target,selected,copy.IsChecked==true,at.SourceProof);
            LauncherWorkspaceSession.Host?.LinkReady(store,true);
            Reload();
            Say($"{target.Name} {selected+1}번 키에 연결했습니다.");
        }
        catch(Exception e) when(Expected(e)) { Report(at,e); }
    }
}
