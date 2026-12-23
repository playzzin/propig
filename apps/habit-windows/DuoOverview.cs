using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace ProPig.Habits;

internal sealed partial class GeuttunDeckStore
{
    // A copy gets fresh IDs for its own page and key folders. Links to other pages
    // still point to their originals, including shortcuts embedded in sequences.
    internal GeuttunDeckState ArrangePage(PageEdit expected, string id, int delta) => EditLayout(state =>
    {
        RequirePageEdit(state,expected);
        var pages = VisiblePages(state);
        int from = pages.FindIndex(p => p.Id == id);
        if (from < 0 || delta is < -1 or > 1 || (uint)(from+delta) >= pages.Count)
            throw new InvalidOperationException("페이지 순서를 다시 확인해 주세요.");
        var source = pages[from];
        int position = state.Pages.IndexOf(source);
        if (delta != 0)
        {
            int other = state.Pages.IndexOf(pages[from+delta]);
            (state.Pages[position],state.Pages[other]) = (state.Pages[other],state.Pages[position]);
            return "페이지 순서 변경";
        }
        if (pages.Count >= MaxPages) throw new InvalidOperationException($"페이지는 {MaxPages}개까지 만들 수 있어요.");
        var owned = source.Keys.Values.Where(k => k.Action=="group").Select(k => k.Target).ToHashSet();
        var bundle = state.Pages.Where(p => p.Id==id || p.IsGroup && owned.Contains(p.Id)).ToList();
        if (bundle.Count != owned.Count + 1 || bundle.Any(p => p.Unavailable != 0))
            throw new InvalidOperationException("읽을 수 없는 키가 있어 원본을 유지했어요. 먼저 연결을 확인하세요.");
        var map = bundle.ToDictionary(p => p.Id,_ => NewId());
        var title = DuplicateName(source.Name,pages.Select(p => p.Name));
        var copies = bundle.Select(page => page with
        {
            Id = map[page.Id], Name = page.Id==id ? title : page.Name,
            Keys = page.Keys.ToDictionary(p => p.Key,p => p.Value.MapPageLinks(link => map.GetValueOrDefault(link,link)))
        }).ToArray();
        state.Pages.InsertRange(position+1,copies);
        state.ActivePageId = map[id];
        return "페이지 복제";
    }, forceSnapshot:true);

    internal static string DuplicateName(string name, IEnumerable<string> existing)
    {
        var used = existing.ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (int i=1;;i++)
        {
            var suffix = i==1 ? " 복사" : $" 복사 {i}";
            var end = Math.Min(name.Length, PageNameLimit-suffix.Length);
            if (end > 0 && char.IsHighSurrogate(name[end-1])) end--;
            var result = name[..end].TrimEnd()+suffix;
            if (!used.Contains(result)) return result;
        }
    }

    internal GeuttunDeckState ArrangeProfile(GeuttunDeckHistory.FileRevision? expected, string id, int delta) =>
        EditProfiles(expected,delta==0 ? "프로필 복제" : "프로필 순서 변경",(state,before) =>
        {
            var profiles = state.Profiles!;
            var i = profiles.FindIndex(p => p.Id==id);
            if (i<0 || delta is < -1 or > 1 || (uint)(i+delta) >= profiles.Count)
                throw new InvalidOperationException(MissingProfile);
            if (delta == 0) InsertCopies(state,[before.Profiles.Single(p => p.Id==id)]);
            else (profiles[i],profiles[i+delta]) = (profiles[i+delta],profiles[i]);
        });
}

internal static class DuoOverview
{
    internal sealed record Row(string Id,string Name,string Summary,bool Active,GeuttunDeckKey[] Keys);
    internal sealed record Choice(string Id,int? Move);

    // Use the saved artwork or built-in icons only. Browsing never fetches a web logo.
    internal static FrameworkElement Portrait(IEnumerable<GeuttunDeckKey> source, double size)
    {
        var pictures = source.Take(4).ToArray();
        var count = pictures.Length > 1 ? 2 : 1;
        var grid = new UniformGrid { Columns=count, Rows=pictures.Length > 2 ? 2 : 1, IsHitTestVisible=false };
        foreach (var key in pictures)
        {
            FrameworkElement icon = GeuttunDeckArtwork.Preview(key.Image) is { } poster
                ? new Image { Source=poster, Stretch=Stretch.Uniform }
                : GeuttunDeckEditor.Graphic(key.Icon,size/count*.7);
            icon.Margin = new(1);
            grid.Children.Add(icon);
        }
        if (pictures.Length==0) grid.Children.Add(GeuttunDeckEditor.Glyph("\uE8A9",size*.56));
        var plate = new Border { Width=size, Height=size, Margin=new(0,0,8,0), Child=grid, Padding=new(2),
            CornerRadius=new(7), VerticalAlignment=VerticalAlignment.Center, IsHitTestVisible=false };
        plate.SetResourceReference(Border.BackgroundProperty,"GeuttunBrushSurfaceSunken");
        return plate;
    }

    internal static Choice? Show(Window owner, bool profiles, IReadOnlyList<Row> rows,int capacity)
    {
        var kind = profiles ? "프로필" : "페이지";
        var work = (owner as ProPigWindow)?.MonitorWorkArea() ?? SystemParameters.WorkArea;
        var dialog = new ProPigWindow(kind+" 한눈에 보기",Math.Min(448,work.Width),
            Math.Min(work.Height-8,Math.Clamp(152+rows.Count*70,285,572)))
            { Owner=owner, ShowInTaskbar=false, WindowStartupLocation=WindowStartupLocation.CenterOwner };
        Choice? result=null;
        var root = new DockPanel { Margin=new(12,6,12,12) };
        dialog.Content = root;
        var header = new TextBlock { Text=$"{kind} {rows.Count}개   ·   그림을 누르면 이동합니다.",Margin=new(5,3,0,9), TextWrapping=TextWrapping.Wrap };
        DockPanel.SetDock(header,Dock.Top);
        root.Children.Add(header);
        var cancel = new Button { IsCancel=true, Content="닫기", MinHeight=38, Margin=new(0,7,0,0) };
        cancel.SetResourceReference(FrameworkElement.StyleProperty,"HabitButton");
        cancel.Click+=(_,_)=>dialog.Close();
        DockPanel.SetDock(cancel,Dock.Bottom);
        root.Children.Add(cancel);
        var list = new StackPanel();
        root.Children.Add(new ScrollViewer { Content=list,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled });
        for(int i=0;i<rows.Count;i++)
        {
            var row=rows[i];
            var line=new DockPanel { Margin=new(0,2,2,2) };
            list.Children.Add(line);
            void Add(object content, string id, string label, int? delta, bool enabled=true)
            {
                var button=new Button { Content=content, Padding=new(4), MinHeight=48, MinWidth=44, IsEnabled=enabled,
                    Margin=new(2), ToolTip=$"{row.Name} · {label}", HorizontalContentAlignment=delta==null ? HorizontalAlignment.Stretch : HorizontalAlignment.Center };
                button.SetResourceReference(FrameworkElement.StyleProperty,delta==null && row.Active ? "HabitPrimaryButton" : "HabitButton");
                // The shared button template centers its presenter. Align the thumbnails even for short titles.
                if (content is DockPanel cell) button.SizeChanged += (_,e) => cell.Width=Math.Max(0,e.NewSize.Width-18);
                AutomationProperties.SetName(button,$"{row.Name} {label}");
                AutomationProperties.SetAutomationId(button,"Duo"+id+"-"+row.Id);
                button.Click+=(_,_)=>{ result=new(row.Id,delta); dialog.DialogResult=true; };
                if(delta!=null) DockPanel.SetDock(button,Dock.Right);
                line.Children.Add(button);
            }
            Add("복제","Copy","복제",0,rows.Count<capacity);
            Add("↓","Down","아래로",1,i+1<rows.Count);
            Add("↑","Up","위로",-1,i>0);
            var body=new DockPanel { IsHitTestVisible=false,Margin=new(3,1,2,1) };
            body.Children.Add(Portrait(row.Keys,44));
            var text=new StackPanel { VerticalAlignment=VerticalAlignment.Center };
            text.Children.Add(new TextBlock { Text=(row.Active ? "✓  " : "")+row.Name,TextTrimming=TextTrimming.CharacterEllipsis,FontWeight=FontWeights.SemiBold });
            text.Children.Add(new TextBlock { Text=row.Summary, FontSize=11.5,Margin=new(0,2,0,0),TextTrimming=TextTrimming.CharacterEllipsis });
            body.Children.Add(text);
            Add(body,"Select",row.Active ? "현재 선택됨" : "열기",null);
        }
        return dialog.ShowDialog()==true ? result : null;
    }
}

internal sealed partial class GeuttunDeckView
{
    private void BrowseLayouts(bool profiles)
    {
        if (!CanLocate || !FlushInspectorEdit() || state is not { } visible || Window.GetWindow(this) is not { } owner) return;
        WithFeedback(() =>
        {
            var expected = store.BeginPageEdit(visible);
            var version = revision;
            var active = store.ActiveProfile(visible);
            var rows = new List<DuoOverview.Row>();
            static GeuttunDeckKey[] Icons(IEnumerable<GeuttunDeckPage> pages) =>
                pages.Where(p => !p.IsGroup).SelectMany(p => p.Keys.OrderBy(k=>k.Key).Select(k=>k.Value)).Take(4).ToArray();
            if (profiles)
            {
                foreach (var (id,name) in store.Profiles(visible))
                {
                    var pages = id==active ? visible.Pages : visible.Profiles!.Single(p=>p.Id==id).Pages!;
                    rows.Add(new(id,name,$"페이지 {pages.Count(p=>!p.IsGroup)}개 · 키 {pages.Sum(p=>p.Keys.Count)}개",
                        id==active,Icons(pages)));
                }
            }
            else foreach (var page in GeuttunDeckStore.VisiblePages(visible))
                rows.Add(new(page.Id,page.Name,$"키 {page.Keys.Count}개",page.Id==visible.ActivePageId,Icons([page])));
            DuoOverview.Choice? choice=null;
            if (!ShowEditorDialog(()=> (choice=DuoOverview.Show(owner,profiles,rows,
                profiles ? GeuttunDeckStore.MaxProfiles : GeuttunDeckStore.MaxPages))!=null) || choice==null) return;
            if (!CanLocate || revision!=version || store.ProfileRevision!=expected.Revision)
                throw new InvalidOperationException("배치가 바뀌었어요. 다시 확인해 주세요.");
            if (choice.Move is not int delta)
            {
                if (profiles && choice.Id!=active) Change(()=>store.SelectProfile(choice.Id));
                else if (!profiles && choice.Id!=visible.ActivePageId) SelectPageFromView(choice.Id);
                return;
            }
            ChangeLayout(()=>profiles ? store.ArrangeProfile(expected.Revision,choice.Id,delta) :
                store.ArrangePage(expected,choice.Id,delta), (delta==0 ? "복제했어요." : "순서를 바꿨어요.")+"  Ctrl+Z로 되돌리기");
        });
    }
}
