using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ProPig.Habits;

// This wire format deliberately has no target, arguments, arbitrary commands, account or screen fields.
internal sealed record SharedAction(string Name,string Kind,string? Icon,string? Picture);
internal sealed record SharedButton(int Slot,string Name,SharedAction[] Items,string? WorkspaceIcon,int Focus=-1,bool Reconnect=false);
internal sealed record SharedLink(int Page,int Key,int Button,string? Picture);
internal sealed record SharedTheme(string Theme,string Tint,string Mascot);
internal sealed record LauncherShare(int Version,string Name,string Layout,int Count,SharedTheme? Theme,SharedButton[] Buttons,SharedLink[] Links)
{
    internal const string Extension=".geuttun-share.json";
    private const int Limit=4*1024*1024;
    private static readonly JsonSerializerOptions Strict=new() { MaxDepth=10,UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow };
    internal static LauncherShare Create(LauncherState source,LauncherAppearance appearance,GeuttunDeckState? deck,
        bool buttons,bool groups,bool workspaces,bool theme,bool pictures,bool names)
    {
        var chosen=source.Groups.Where(g=>g.Workspace!=null?workspaces:g.Items.Count>1?groups:buttons).ToArray();
        string Name(string input,string fallback)=>names && !input.Contains('\\') && !input.Contains('/') && !input.Contains('@') &&
            !input.Contains('=') && !input.Contains(':') ? input:fallback;
        var rows=chosen.Select(g=>new SharedButton(g.Slot!.Value,Name(g.Name,$"버튼 {g.Slot+1}"),
            g.Items.Select((item,i)=>new SharedAction(Name(item.Title,$"항목 {i+1}"),item.Action,item.Icon,
                pictures?item.ValidImage?.Text:null)).ToArray(),g.Workspace?.Icon,g.Workspace?.Focus??-1,g.Workspace?.Reconnect??false)).ToArray();
        var links=new List<SharedLink>();
        if(deck!=null)
        {
            int n=0;
            foreach(var page in deck.Pages.Where(p=>!p.IsGroup))
            {
                foreach(var (key,value) in page.Keys)
                    if(value.Action==GeuttunDeckActions.LauncherGroup &&
                        chosen.FirstOrDefault(g=>source.ActiveProfileId+"/"+g.Id==value.Target) is { Items.Count:>0 } found)
                        links.Add(new(n,key,found.Slot!.Value,pictures && value.HasValidArtwork?value.Image:null));
                n++;
            }
        }
        string title=source.Profiles.First(p=>p.Id==source.ActiveProfileId).Name;
        return new(1,Name(title,"공유 프로필"),source.Layout,source.ButtonCount,
            theme?new(appearance.Theme,appearance.Tint,appearance.Mascot):null,rows,links.ToArray());
    }

    internal void Write(string path)
    {
        var bytes=JsonSerializer.SerializeToUtf8Bytes(this,Strict);
        Parse(bytes);
        CheckPath(path);
        var temp=Path.Combine(Path.GetDirectoryName(path)!,"."+Guid.NewGuid().ToString("N")+".tmp");
        try
        {
            using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            { stream.Write(bytes);stream.Flush(true); }
            File.Move(temp,path,true);
        }
        finally { if(File.Exists(temp)) File.Delete(temp); }
    }
    private static void CheckPath(string path)
    {
        if(!path.EndsWith(Extension,StringComparison.OrdinalIgnoreCase)||!GeuttunDeckDropTargets.IsLocalShape(path))
            throw new InvalidDataException("이 PC의 그뚠 공유 파일을 선택하세요.");
    }
    internal static LauncherShare Read(string path)
    {
        CheckPath(path);
        using var file=File.OpenRead(path);
        if(file.Length is <=0 or >Limit) throw Invalid();
        var bytes=new byte[file.Length];
        file.ReadExactly(bytes);
        return Parse(bytes);
    }
    private static InvalidDataException Invalid()=>new("공유 파일의 버전, 형식 또는 크기(최대 4MB)를 확인하세요.");
    internal static LauncherShare Parse(byte[] bytes)
    {
        if(bytes.Length is 0 or >Limit) throw Invalid();
        LauncherShare? data;
        try { data=JsonSerializer.Deserialize<LauncherShare>(bytes,Strict); }
        catch(JsonException) { throw Invalid(); }
        if(data is not {Version:1,Count:>=1 and <=QuickLauncherStore.MaxButtonCount,Buttons.Length:<=QuickLauncherStore.MaxGroups,
            Links.Length:<=800, Layout:"square" or "honeycomb" or "vertical" or "horizontal" or "radial"} ||
            !GeuttunDeckTargets.ValidLabel(data.Name) ||
            data.Theme is {} theme && !QuickLauncherSkins.Valid(new(theme.Theme,theme.Mascot,theme.Tint))) throw Invalid();
        HashSet<int> slots=[];
        foreach(var button in data.Buttons)
        {
            if(button==null || (uint)button.Slot>=QuickLauncherStore.MaxGroups || !slots.Add(button.Slot) ||
                !GeuttunDeckTargets.ValidLabel(button.Name) || button.Items is not {Length:<=QuickLauncherStore.MaxItems} ||
                button.WorkspaceIcon!=null && (!LauncherWorkspace.Icons.Contains(button.WorkspaceIcon) || button.Items.Length==0) ||
                button.Focus< -1 || button.Focus>=button.Items.Length) throw Invalid();
            foreach(var item in button.Items)
                if(item==null || !GeuttunDeckTargets.ValidLabel(item.Name) || item.Kind is not ("app" or "folder" or "file" or "web") ||
                    item.Icon!=null && (item.Kind!="web" || !GeuttunDeckStore.IconIds.Contains(item.Icon)) ||
                    item.Picture!=null && !GeuttunDeckArtwork.IsThumbnail(item.Picture)) throw Invalid();
        }
        HashSet<(int,int)> seen=[];
        if(data.Buttons.Length==0 && data.Theme==null) throw Invalid();
        foreach(var link in data.Links)
            if(link==null || (uint)link.Page>=GeuttunDeckStore.MaxPages || (uint)link.Key>=GeuttunDeckGrid.Maximum ||
                !data.Buttons.Any(b=>b.Slot==link.Button && b.Items.Length>0) || !seen.Add((link.Page,link.Key)) ||
                link.Picture!=null && !GeuttunDeckArtwork.IsThumbnail(link.Picture)) throw Invalid();
        return data;
    }
}

internal sealed partial class QuickLauncherStore
{
    internal sealed record ImportReceipt(LauncherState State,Func<LauncherState> Undo);
    internal ImportReceipt ImportShare(long revision,LauncherShare bundle,Dictionary<(int Slot,int Index),LauncherItem> targets,
        WorkspaceScan? scan,bool applyTheme,bool deck, EditProof? expected = null)
    {
        var old=ReadAppearance();
        var groups=new List<LauncherGroup>();
        foreach(var row in bundle.Buttons)
        {
            var items=new List<LauncherItem>();
            var seats=new List<WorkspaceSeat?>();
            for(int i=0;i<row.Items.Length;i++)
            {
                var source=row.Items[i];
                if(!targets.TryGetValue((row.Slot,i),out var target) || target.Action!=source.Kind)
                    throw new ArgumentException($"{row.Name} · {source.Name} 대상을 이 PC에서 연결하세요.");
                var item=new LauncherItem(source.Name,target.Action,target.Target) { Icon=source.Icon,
                    DeckImage=GeuttunDeckStoredArtwork.FromText(source.Picture) };
                items.Add(item);
                var matches=scan?.Windows.Where(w=>LauncherWorkspace.Key(w.Item)==LauncherWorkspace.Key(item)).ToArray();
                if(matches is [var window]) seats.Add(new(LauncherWorkspace.Key(item),window.Identity,window.Frame,""));
                else seats.Add(null);
            }
            groups.Add(new(Guid.NewGuid().ToString("N"),row.Name,items) { Slot=row.Slot,
                Workspace=row.WorkspaceIcon==null?null:new(LauncherWorkspace.Here,row.WorkspaceIcon,seats.ToArray(),row.Focus,null,row.Reconnect) });
        }
        ValidateGroups(groups,true);
        var (next, undo) = ReversibleEdit(() => ProfilesAccess(revision,data=>
        {
            if(data.Profiles!.Count>=MaxProfiles) throw new ArgumentException("프로필 수를 확인하세요.");
            var p=NewProfile(Guid.NewGuid().ToString("N"),AvailableName(data,bundle.Name),groups);
            p.Layout=bundle.Layout; p.ButtonCount=bundle.Count;
            p.Mascot=bundle.Theme?.Mascot??old.Mascot;
            SortGroups(p.Groups);
            data.Profiles.Add(p);data.ActiveProfileId=p.Id;data.ManualProfileId=null;
            return true;
        },forceBackup:true), expected);
        LauncherAppearance? applied=null;
        GeuttunDeckState? added=null;
        string? before=null;
        LauncherState Restore()
        {
            if (Read().SourceProof != next.SourceProof) throw new HistoryConflict();
            if(added!=null) LinkedDeck.UndoLinkedImport(added,before!);
            if(applied!=null && ReadAppearance()==applied) SaveAppearance(old);
            return undo();
        }
        try
        {
            if(applyTheme && bundle.Theme is {} palette)
                applied=SaveAppearance(old with { Theme=palette.Theme,Tint=palette.Tint });
            if(deck && bundle.Links.Length>0)
            {
                var layout=LinkedDeck.Read();
                before=LinkedDeck.ActiveProfile(layout);
                if(layout.AutoProfilesLocked) throw new InvalidOperationException("그뚠뎃 프로필 잠금을 먼저 풀어 주세요.");
                var pages=bundle.Links.GroupBy(l=>l.Page).OrderBy(g=>g.Key).Select(g=>
                    new GeuttunDeckPage(Guid.NewGuid().ToString("N"),$"공유 {g.Key+1}",g.ToDictionary(l=>l.Key,l=>
                    {
                        var group=groups.Single(b=>b.Slot==l.Button);
                        return new GeuttunDeckKey(group.Name,GeuttunDeckActions.LauncherGroup,
                            next.ActiveProfileId+"/"+group.Id,"#27554F","grid",l.Picture);
                    }))).ToList();
                added=LinkedDeck.AddImportedProfile("런처 공유 "+DateTime.Now.ToString("MMdd HHmmss"),pages,pages[0].Id,
                    bundle.Links.Any(l=>l.Key>=32)?new GeuttunDeckGrid(10,5):null);
            }
            return new(next,Restore);
        }
        catch { Restore();throw; }
    }
}

internal sealed partial class GeuttunDeckStore
{
    internal void UndoLinkedImport(GeuttunDeckState expected,string previous)
    {
        var before=JsonSerializer.Serialize(expected);
        displayed=Load(state=>
        {
            if (JsonSerializer.Serialize(state)!=before || ActiveProfile(state)==previous)
                throw new InvalidOperationException("그뚠뎃 프로필이 변경되어 가져오기 취소를 중단했습니다.");
            var index=ProfileIndex(state,ActiveProfile(state));
            Activate(state,ProfileIndex(state,previous));
            state.Profiles!.RemoveAt(index);
        },forceSnapshot:true);
    }
}
