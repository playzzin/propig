using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using static ProPig.Habits.LauncherTools;
using Screen = ProPig.Habits.WindowsLaunchMonitor.Display;

namespace ProPig.Habits;

internal static class WorkspacePicker
{
    internal sealed record Definition(string Name,List<LauncherItem> Items,LauncherWorkspace Plan,bool Connect);
    private sealed record Choice(LauncherItem Item,CheckBox Include,ComboBox Monitor,TextBox Alias,
        TextBox Title,WorkspaceSeat? Seat,RadioButton Focus,StackPanel Panel)
    {
        public string? Project { get; set; }=Seat?.Project;
        public Action<int,int>? Render { get; set; }
    }

    private static string Label(Screen s) => $"{s.Label}   {s.Bounds.Width}×{s.Bounds.Height}"+
        (s.Bounds is { Width:2560, Height:720 } ? " · 제논엣지" : "");

    private static string DefaultAlias(Screen s) => s.Bounds is { Width:2560,Height:720 } ? "제논엣지" : s.Label;
    internal static string Alias(string name,Screen target,params Screen[] screens)
    {
        bool automatic=string.IsNullOrWhiteSpace(name) || name=="제논엣지" || screens.Any(s=>s.Label==name) ||
            name.Split(" · ") is [var n,"기본" or "화면" or "왼쪽" or "오른쪽" or "위" or "아래" or
                "아래 왼쪽" or "아래 오른쪽" or "위 왼쪽" or "위 오른쪽"] && int.TryParse(n,out _);
        return automatic ? DefaultAlias(target) : name;
    }

    internal static string Location(WorkspaceWindow w,WorkspaceScan scan)
    {
        if (scan.Screens.FirstOrDefault(d=>d.Id==w.Frame.Display) is not {} d) return "연결 대기";
        var r=w.Frame.Fit(d);
        var state=w.Frame.Show switch { 2=>"최소화",3=>"최대화",_=>$"{r.Width}×{r.Height}" };
        return $"{d.Label}   ·   {state}   ·   X {r.X-d.Work.Left}   Y {r.Y-d.Work.Top}";
    }

    internal static WorkspaceChoice Choose(Window owner,LauncherItem item,WorkspaceSeat seat,WorkspaceScan scan,
        WorkspaceWindow[] windows,bool allowLaunch)
    {
        var dialog=Dialog("복원할 창 선택",520,420,owner);
        WorkspaceChoice result=new();
        var skip=Action("건너뛰기",dialog.Close);
        skip.IsCancel=true;
        var bar=Row(skip);
        if (allowLaunch) bar.Children.Add(Action("새 창 요청",()=>{result=new(Launch:true);dialog.Close();}));
        var body=Body(dialog,bar);
        body.Children.Add(Heading(item.Title+"  ·  "+seat.Alias+"에 복원"));
        body.Children.Add(Text(seat.Project is {} path ? "연결한 폴더를 확인해 주세요.  "+path :
            "제목만으로 구분하기 어려워요. 지금 열려 있는 창의 위치를 확인해 주세요.",true));
        foreach (var w in windows)
        {
            var button=Action("이 창 선택",()=>{ result=new(w);dialog.Close(); },true);
            var caption=Text(w.Caption);
            var position=Location(w,scan);
            var identify=Action("창 보기",()=>WindowsLaunchMonitor.Focus(w));
            identify.IsEnabled=w.Frame.Show!=2;
            System.Windows.Automation.AutomationProperties.SetName(button,"이 창 선택 · "+w.Caption+" · "+position);
            var details=new StackPanel();
            details.Children.Add(caption);
            details.Children.Add(Text(position,true));
            details.Children.Add(Row(identify,button));
            body.Children.Add(Card(details));
        }
        dialog.ShowDialog();
        return result;
    }

    internal static Definition? Show(Window? owner,QuickLauncherStore store,LauncherState state,LauncherGroup? group,WorkspaceScan scan)
    {
        if (!scan.Complete || scan.Screens.Length==0) throw new InvalidOperationException("화면과 창을 모두 확인할 수 없습니다.");
        var dialog=Dialog(group==null?"현재 작업 환경 저장":"현재 창 배치 추가",750,716,owner);
        var save=Action("저장",()=>dialog.DialogResult=true,true);
        var info=Text("",true);
        var footer=Row(info);
        var connect=Check("저장 후 그뚠뎃에 연결");
        var rightActions=Row(connect,Action("취소",dialog.Close),save);
        var bottom=new DockPanel();
        DockPanel.SetDock(rightActions,Dock.Right);
        bottom.Children.Add(rightActions);
        bottom.Children.Add(footer);
        var panel=Body(dialog,bottom);
        var plan=group?.Workspace;
        var name=Input("작업 이름",group?.Name??"내 작업 환경",GeuttunDeckTargets.LabelLimit);
        name.Width=193;
        var icon=Pick("작업 아이콘",LauncherWorkspace.Icons,Math.Max(0,Array.IndexOf(LauncherWorkspace.Icons,plan?.Icon)));
        var profiles=state.Profiles.ToArray();
        var profile=Pick("복원할 런처 프로필",profiles.Select(p=>p.Name),Math.Max(0,Array.FindIndex(profiles,
            p=>p.Id==(plan?.SwitchTo??state.ActiveProfileId))));
        var nameLabel=Heading("작업 버튼");
        icon.MinWidth=67;
        panel.Children.Add(Row(nameLabel,icon,name,Text("복원할 프로필",true),profile));
        var screens=scan.Screens;
        int Index(string? id) => Array.FindIndex(screens,d=>d.Id==id);
        // A disconnected destination is not an instruction to save the temporary primary-screen position.
        bool Offline(WorkspaceFrame? frame) => frame!=null && Index(frame.Display)<0;
        ComboBox DisplayChoice(string label,WorkspaceFrame? home,int fallback)
        {
            var labels=screens.Select(Label);
            if (Offline(home)) return Pick(label,labels.Append("연결 대기 · 원래 화면 유지"),screens.Length);
            return Pick(label,labels,home==null ? fallback : Index(home.Display));
        }
        var mode=Pick("창 배치",WorkspaceZones.Names);
        Slider Edge(string caption)
        {
            var slider=new Slider { Minimum=10,Maximum=90,Value=50,Width=134,TickFrequency=1,
                IsSnapToTickEnabled=true,ToolTip=caption,Margin=new(6),VerticalAlignment=VerticalAlignment.Center };
            System.Windows.Automation.AutomationProperties.SetName(slider,caption);
            return slider;
        }
        var left=Edge("첫 가로 경계");
        var right=Edge("둘째 가로 경계");
        var top=Edge("세로 경계");
        var split=Text("",true);
        var controls=Row(left,right,top,split);
        panel.Children.Add(Row(Text("화면별 배치"),mode));
        panel.Children.Add(controls);
        WorkspaceZones Zones()=>new(mode.SelectedIndex,(int)left.Value,(int)right.Value,(int)top.Value);
        WorkspaceFrame Frame(Choice row,Choice[] chosen)
        {
            if (row.Monitor.SelectedIndex==screens.Length) return row.Seat!.Frame;
            int position=chosen.TakeWhile(c=>c!=row).Count(c=>c.Seat!=null && c.Monitor.SelectedIndex==row.Monitor.SelectedIndex);
            var original=row.Seat!.Frame with { Display=screens[row.Monitor.SelectedIndex].Id };
            return Zones().At(position,original);
        }
        var map=new Canvas { Width=648,Height=120,Background=Brushes.Transparent };
        var preview=new StackPanel();
        preview.Children.Add(new Viewbox { Child=map,Height=128,Stretch=Stretch.Uniform,StretchDirection=StretchDirection.DownOnly });
        var legend=Text("",true,12);
        preview.Children.Add(legend);
        panel.Children.Add(Card(preview));
        var rows=new List<Choice>();
        var list=new StackPanel();
        var query=Input("앱 이름 또는 창 제목 검색");
        query.Width=186;
        var selectedOnly=Check("선택한 창만");
        var status=Text("",true,12);
        var clear=Action("초기화",()=>{ query.Clear();selectedOnly.IsChecked=false;query.Focus(); });
        panel.Children.Add(Row(Heading("복원할 창"),Text("검색",true),query,selectedOnly,clear,status));
        query.TextChanged+=(_,_)=>Filter();
        selectedOnly.Checked+=(_,_)=>Filter();
        selectedOnly.Unchecked+=(_,_)=>Filter();
        void Filter()
        {
            int visible=0;
            foreach (var c in rows)
            {
                bool chosen=c.Include.IsChecked==true;
                var term=query.Text.Trim();
                bool show=chosen || selectedOnly.IsChecked!=true &&
                    (c.Title.Text.Contains(term,StringComparison.OrdinalIgnoreCase) ||
                        c.Include.ToolTip?.ToString()?.Contains(term,StringComparison.OrdinalIgnoreCase)==true);
                if (c.Panel.Parent is Border host) host.Visibility=show?Visibility.Visible:Visibility.Collapsed;
                if(show) visible++;
            }
            clear.IsEnabled=query.Text.Length>0 || selectedOnly.IsChecked==true;
            query.IsEnabled=selectedOnly.IsChecked!=true;
            status.Text=visible==0?"표시할 창이 없어요":$"{visible} / {rows.Count} 표시";
        }
        panel.Children.Add(list);
        var deckStore=store.LinkedDeck;
        var deck=deckStore.Read();
        var pages=deckStore.Profiles(deck).SelectMany(p=>(deckStore.ActiveProfile(deck)==p.Id ? deck.Pages :
            deck.Profiles?.FirstOrDefault(v=>v.Id==p.Id)?.Pages??[]).Where(page=>!page.IsGroup)
            .Select(page=>(Profile:p.Id,Page:page.Id,Label:p.Name+"  /  "+page.Name))).ToArray();
        var pageBox=Pick("그뚠뎃 페이지",new[]{"그뚠뎃 유지"}.Concat(pages.Select(p=>p.Label)),
            1+Array.FindIndex(pages,p=>p.Page==plan?.Deck?.Page && p.Profile==plan.Deck.Profile));
        var currentDeck=LauncherWorkspaceSession.Host?.CurrentDeckFrame();
        var basis=plan?.Deck?.Frame??currentDeck;
        int monitor=Index(plan?.Deck?.Frame.Display??basis?.Display);
        if (monitor<0) monitor=Array.FindIndex(screens,s=>s.Bounds is {Width:2560,Height:720});
        var deckMonitor=DisplayChoice("그뚠뎃 화면",plan?.Deck?.Frame,Math.Max(0,monitor));
        var deckAlias=Input("화면 별칭",plan?.Deck?.Alias??"",32);
        void TrackAlias(ComboBox chooser,TextBox alias,string? original)
        {
            void Update()
            {
                if (chooser.SelectedIndex==screens.Length) alias.Text=original??"";
                else if (chooser.SelectedIndex>=0)
                    alias.Text=Alias(alias.Text,screens[chooser.SelectedIndex],screens);
            }
            Update();
            chooser.SelectionChanged+=(_,_)=>{Update();Draw();};
        }
        void DeckOptions()=>deckAlias.IsEnabled=deckMonitor.IsEnabled=pageBox.SelectedIndex>0;
        pageBox.SelectionChanged+=(_,_)=>{DeckOptions();Draw();};
        TrackAlias(deckMonitor,deckAlias,plan?.Deck?.Alias);
        DeckOptions();
        panel.Children.Add(Heading("그뚠뎃  ·  페이지와 화면"));
        panel.Children.Add(Row(pageBox,deckMonitor,deckAlias));
        var reconnect=Check("화면이 다시 연결되면 원래 배치로 복귀",plan?.Reconnect??true);
        panel.Children.Add(reconnect);
        void Draw()
        {
            var chosen=rows.Where(c=>c.Include.IsChecked==true).ToArray();
            int count=chosen.Length;
            foreach (var c in rows) c.Render?.Invoke(Array.IndexOf(chosen,c),count);
            Filter();
            var zones=Zones();
            bool over=chosen.Where(c=>c.Seat!=null && c.Monitor.SelectedIndex<screens.Length).GroupBy(c=>c.Monitor.SelectedIndex).Any(g=>g.Count()>zones.Capacity);
            split.Text=zones.Mode switch {
                2=>$"{zones.Left}%  ·  {zones.Right-zones.Left}%  ·  {100-zones.Right}%",
                3=>$"가로 {zones.Left}%   세로 {zones.Top}%",
                _=>$"{zones.Left}%   ·   {100-zones.Left}%" };
            save.IsEnabled=!over && count is >0 and <=QuickLauncherStore.MaxItems && GeuttunDeckTargets.ValidLabel(name.Text.Trim()) &&
                chosen.All(c=>GeuttunDeckTargets.ValidLabel(c.Title.Text.Trim()) && (c.Seat==null||c.Monitor.SelectedIndex>=0));
            info.Text=over ? $"화면당 창 {zones.Capacity}개까지 선택하세요." : count>QuickLauncherStore.MaxItems ? $"한도 초과 · {count-QuickLauncherStore.MaxItems}개를 빼 주세요." :
                $"선택 {count} / {QuickLauncherStore.MaxItems}   ·   위에서부터 실행";
            legend.Text=count==0?"아래 목록에서 창을 선택하세요.":string.Join("    ",chosen.Select((c,i)=>$"{i+1}   {c.Title.Text}"));
            map.Children.Clear();
            int x=screens.Min(s=>s.Bounds.Left),y=screens.Min(s=>s.Bounds.Top);
            double k=Math.Min(638d/(screens.Max(s=>s.Bounds.Right)-x),110d/(screens.Max(s=>s.Bounds.Bottom)-y));
            double originX=(648-(screens.Max(s=>s.Bounds.Right)-x)*k)/2;
            double originY=(120-(screens.Max(s=>s.Bounds.Bottom)-y)*k)/2;
            void Rect(System.Drawing.Rectangle r,Brush border,Brush fill,string caption)
            {
                var b=new Border { BorderThickness=new(1),BorderBrush=border,Background=fill,
                    Width=Math.Max(2,r.Width*k-2),Height=Math.Max(2,r.Height*k-2),CornerRadius=new(4),ClipToBounds=true };
                if (caption!="" && b.Width>=18 && b.Height>=18)
                {
                    var label=Text(caption,false,11);
                    label.VerticalAlignment=VerticalAlignment.Center;
                    label.HorizontalAlignment=HorizontalAlignment.Center;
                    b.Child=label;
                }
                Canvas.SetLeft(b,originX+(r.Left-x)*k); Canvas.SetTop(b,originY+(r.Top-y)*k);map.Children.Add(b);
            }
            foreach(var screen in screens)
                Rect(screen.Bounds,Brushes.SlateGray,new SolidColorBrush(Color.FromArgb(48,110,140,146)),
                    chosen.Any(c=>c.Monitor.SelectedIndex==Index(screen.Id)) ? "" : screen.Label);
            if(pageBox.SelectedIndex>0 && deckMonitor.SelectedIndex>=0 && deckMonitor.SelectedIndex<screens.Length)
            {
                var display=screens[deckMonitor.SelectedIndex];
                Rect((basis??new(display.Id,.04,.04,.92,.92,1)).Fit(display),Brushes.SkyBlue,
                    new SolidColorBrush(Color.FromArgb(65,105,161,248)),"그뚠뎃");
            }
            for(int i=0;i<count;i++)
                if(!over && chosen[i] is { Seat:not null, Monitor.SelectedIndex:>=0 } c && c.Monitor.SelectedIndex<screens.Length)
                    Rect(Frame(c,chosen).Fit(screens[c.Monitor.SelectedIndex]),Brushes.MediumAquamarine,
                        new SolidColorBrush(Color.FromArgb(58,39,195,130)),(i+1).ToString());
        }
        void Refresh()
        {
            list.Children.Clear();
            foreach(var row in rows)
            {
                if(row.Panel.Parent is Border old) old.Child=null;
                list.Children.Add(Card(row.Panel));
            }
            Draw();
        }
        void Add(LauncherItem item,WorkspaceSeat? seat,string caption,bool keep,bool focused)
        {
            var section=new StackPanel();
            var check=Check("",keep);
            check.IsEnabled=!keep;
            check.ToolTip=caption;
            var indexText=Text("",false,15);
            indexText.FontWeight=FontWeights.SemiBold;
            indexText.MinWidth=18;
            var brief=Text(caption);
            brief.TextTrimming=TextTrimming.CharacterEllipsis;
            brief.TextWrapping=TextWrapping.NoWrap;
            brief.MaxWidth=490;
            brief.ToolTip=caption;
            brief.Cursor=System.Windows.Input.Cursors.Hand;
            brief.MouseLeftButtonUp+=(_,e)=>{if(!keep) {check.IsChecked=true; Draw();e.Handled=true;} };
            var title=Input("항목 이름",item.Title,GeuttunDeckTargets.LabelLimit);
            title.Width=130;
            var display=DisplayChoice("배치 화면",seat?.Frame,-1);
            display.IsEnabled=seat!=null;
            var alias=Input("화면 별칭",seat?.Alias??"",32);
            alias.Width=100;
            alias.IsEnabled=seat!=null;
            var focus=new RadioButton { Content="마지막",IsChecked=focused,GroupName="Focus",IsEnabled=seat!=null,
                VerticalAlignment=VerticalAlignment.Center,ToolTip="마지막에 이 창으로 돌아가기",Margin=new(4) };
            focus.SetResourceReference(FrameworkElement.StyleProperty,"WidgetChoice");
            System.Windows.Automation.AutomationProperties.SetName(check,"복원할 창 선택 · "+caption);
            var c=new Choice(item,check,display,alias,title,seat,focus,section);
            rows.Add(c);
            var detail=Text(caption,true,12);
            detail.ToolTip=caption;
            var secondary=new StackPanel();
            void Move(int by)
            {
                int index=rows.IndexOf(c);
                int next=index+by;
                while ((uint)next<rows.Count && rows[next].Include.IsChecked!=true) next+=by;
                if ((uint)next>=rows.Count) return;
                (rows[index],rows[next])=(rows[next],rows[index]);
                Refresh();
                c.Panel.BringIntoView();
            }
            var up=Action("↑",()=>Move(-1));up.ToolTip="먼저 실행";
            var down=Action("↓",()=>Move(1));down.ToolTip="나중에 실행";
            System.Windows.Automation.AutomationProperties.SetName(up,caption+" 먼저 실행");
            System.Windows.Automation.AutomationProperties.SetName(down,caption+" 나중에 실행");
            var tools=Row(indexText,title,display,alias,focus,up,down);
            section.Children.Add(Row(check,brief,tools));
            secondary.Children.Add(detail);
            section.Children.Add(secondary);
            c.Render=(index,count)=>
            {
                bool on=index>=0;
                indexText.Text=(index+1).ToString();
                tools.Visibility=secondary.Visibility=on?Visibility.Visible:Visibility.Collapsed;
                brief.Visibility=on?Visibility.Collapsed:Visibility.Visible;
                detail.Visibility=title.Text==caption?Visibility.Collapsed:Visibility.Visible;
                up.IsEnabled=index>0;
                down.IsEnabled=on && index<count-1;
                if(c.Panel.Parent is Border host)
                    host.SetResourceReference(Border.BorderBrushProperty,on?"HabitMint":"HabitLine");
            };
            if (seat!=null && item.Action=="app" && System.IO.Path.GetFileName(item.Target).Equals("Code.exe",StringComparison.OrdinalIgnoreCase))
            {
                var path=Text(c.Project??"프로젝트 폴더를 직접 연결하면 새 창에서 엽니다.",true,11);
                secondary.Children.Add(Row(Action("프로젝트 폴더",()=>
                {
                    var pick=new Microsoft.Win32.OpenFolderDialog();
                    if (pick.ShowDialog(dialog)!=true || !GeuttunDeckDropTargets.IsLocalShape(pick.FolderName)) return;
                    c.Project=path.Text=pick.FolderName;
                }),path,Action("해제",()=>{ c.Project=null; path.Text="폴더 연결 없음"; })));
            }
            check.Click+=(_,_)=>{ if(check.IsChecked!=true) focus.IsChecked=false; Draw(); };
            title.TextChanged+=(_,_)=>Draw();
            if (seat!=null) TrackAlias(display,alias,seat.Alias);
        }
        var remaining=scan.Windows.ToList();
        if (group!=null)
            for (int i=0;i<group.Items.Count;i++)
            {
                var item=group.Items[i];
                var seat=plan?.Seats.ElementAtOrDefault(i);
                if (seat?.TargetKey!=LauncherWorkspace.Key(item)) seat=null;
                var found=remaining.Where(w=>LauncherWorkspace.Key(w.Item)==LauncherWorkspace.Key(item) &&
                    (seat==null || w.Identity==seat.Identity)).ToArray();
                if (seat!=null && scan.Match(item,seat).Window==null)
                {
                    if (found.Length>1) seat=seat with {ConfirmWindow=true};
                    found=[];
                }
                if (found.Length==1)
                {
                    var w=found[0];remaining.Remove(w);
                    if (!Offline(seat?.Frame))
                        seat=new(LauncherWorkspace.Key(item),w.Identity,w.Frame,seat?.Alias??"",seat?.Project,scan.Collides(w));
                }
                Add(item,seat,found.Length==1?found[0].Caption:seat==null?"기존 대상 유지 · 실행만":"저장된 배치 유지 · "+seat.Alias,true,plan?.Focus==i);
            }
        foreach(var w in remaining)
            Add(w.Item,new(LauncherWorkspace.Key(w.Item),w.Identity,w.Frame,DefaultAlias(screens.First(s=>s.Id==w.Frame.Display)),ConfirmWindow:scan.Collides(w)),
                scan.Collides(w) ? w.Caption+"   ·   "+Location(w,scan)+"   ·   복원 시 확인" : w.Caption,false,false);
        controls.Visibility=Visibility.Collapsed;
        mode.SelectionChanged+=(_,_)=>
        {
            int n=mode.SelectedIndex;
            controls.Visibility=n>0?Visibility.Visible:Visibility.Collapsed;
            right.Visibility=n==2?Visibility.Visible:Visibility.Collapsed;
            top.Visibility=n==3?Visibility.Visible:Visibility.Collapsed;
            right.Minimum=55;
            left.Maximum=n==2?45:90;
            left.Value=n==2?25:50;
            right.Value=75;
            top.Value=50;
            Draw();
        };
        foreach(var boundary in new[]{left,right,top}) boundary.ValueChanged+=(_,_)=>Draw();
        name.TextChanged+=(_,_)=>Draw();
        Refresh();
        if (dialog.ShowDialog()!=true) return null;
        var selected=rows.Where(c=>c.Include.IsChecked==true).ToArray();
        WorkspaceDeck? target=null;
        if(pageBox.SelectedIndex>0)
        {
            var page=pages[pageBox.SelectedIndex-1];
            var frame=deckMonitor.SelectedIndex==screens.Length ? plan!.Deck!.Frame :
                (basis??new WorkspaceFrame("",.04,.04,.92,.92,1)) with { Display=screens[deckMonitor.SelectedIndex].Id,Show=1 };
            target=new(page.Profile,page.Page,frame,deckAlias.Text.Trim());
        }
        return new(name.Text.Trim(),selected.Select(c=>c.Item with { Title=c.Title.Text.Trim() }).ToList(),
            new(LauncherWorkspace.Here,LauncherWorkspace.Icons[icon.SelectedIndex],selected.Select(c=>
                c.Seat==null ? null : c.Seat with { Frame=Frame(c,selected),
                    Alias=c.Alias.Text.Trim(),Project=c.Project }).ToArray(),Array.FindIndex(selected,c=>c.Focus.IsChecked==true),target,
                reconnect.IsChecked==true,profiles[profile.SelectedIndex].Id),connect.IsChecked==true);
    }
}
