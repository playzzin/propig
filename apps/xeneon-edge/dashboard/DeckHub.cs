using System.Text.Json;
using System.Text.Json.Nodes;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace XeneonDashboard;

sealed class DeckHub
{
    public const int WebAppsPage=5;
    public record Unit(int index,string id,int columns,int rows,int page,int slot);
    sealed record Profile(string id,string dir,string[] layers);
    sealed class Panel(Unit cfg)
    {
        public readonly Unit unit=cfg;
        public string layer="", profile="";
        public readonly Stack<string> parents=new();
        public readonly Dictionary<string,Profile> roots=new(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<int,JsonObject> actions=new();
        public readonly Dictionary<int,string> icons=new(),titles=new(),labels=new();
        public int version;
    }
    readonly Dictionary<int,Panel> panels;
    readonly string el=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"Elgato","StreamDeck");
    static JsonObject Read(string p)
    {
        try {using var f=new FileStream(p,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);return JsonNode.Parse(f)?.AsObject()??new();}
        catch(Exception){return new();}
    }
    static string Str(JsonNode? n)=>n?.ToString()??"";
    static string Kind(JsonObject a)=>Str(a["UUID"]).Replace("com.elgato.streamdeck.","");
    public DeckHub(string dir)
    {
        var units=JsonSerializer.Deserialize<Unit[]>(File.ReadAllBytes(Path.Combine(dir,"units.json")))!;
        var initial=Read(Path.Combine(dir,"selected.json"));
        // units.json stores the original layout. Only the web app row moves to the new layout.
        // Never load the retired page 2 keys or rewrite the user's Stream Deck profiles.
        panels=units.Where(u=>u.page is 3 or WebAppsPage)
            .ToDictionary(u=>u.index,u=>new Panel(u with {page=WebAppsPage}));
        foreach(string d in Directory.EnumerateDirectories(Path.Combine(el,"ProfilesV3"),"*.sdProfile")){
            var root=Read(Path.Combine(d,"manifest.json"));
            string key=Str(root["Device"]?["UUID"]);
            var panel=panels.Values.FirstOrDefault(x=>key.Equals("@(32)["+x.unit.id+"]",StringComparison.OrdinalIgnoreCase));
            if(panel==null)continue;
            string id=Path.GetFileNameWithoutExtension(d).ToLowerInvariant();
            string[] pages=root["Pages"]?["Pages"]?.AsArray().Select(Str).Where(v=>Guid.TryParse(v,out _)).ToArray()??[];
            var profile=new Profile(id,d,pages);
            panel.roots[id]=profile;
            string wanted=Str(initial[panel.unit.index.ToString()]).ToLowerInvariant();
            if(pages.Contains(wanted,StringComparer.OrdinalIgnoreCase)||File.Exists(Path.Combine(d,"Profiles",wanted,"manifest.json"))){
                panel.profile=id;panel.layer=wanted;
            }
        }
        foreach(var panel in panels.Values)Load(panel);
    }
    static readonly Dictionary<string,string> pluginNames=new(){
      ["task-selector"]="작업 목록",["model"]="모델",["new-task"]="새 작업",["reasoning"]="추론 강도",
      ["send-prompt"]="요청 보내기",["run-skill"]="스킬 실행",["dictate"]="받아쓰기",["toggle-panel"]="패널 전환"};
    static string ImageData(string p)
    {
        try{
            if(!File.Exists(p)||new FileInfo(p).Length>1_000_000)return "";
            string type=Path.GetExtension(p).ToLowerInvariant() switch{".png"=>"png",".jpg" or ".jpeg"=>"jpeg",".webp"=>"webp",".gif"=>"gif",_=>""};
            return type==""?"":"data:image/"+type+";base64,"+Convert.ToBase64String(File.ReadAllBytes(p));
        }catch(IOException){return "";}
    }
    void Load(Panel p)
    {
        p.icons.Clear();p.actions.Clear();p.labels.Clear();p.titles.Clear();p.version++;
        if(!p.roots.TryGetValue(p.profile,out var profile)||!Guid.TryParse(p.layer,out _))return;
        var root=Path.Combine(profile.dir,"Profiles",p.layer);
        var settings=Read(Path.Combine(root,"manifest.json"));
        var actions=settings["Controllers"]?.AsArray().FirstOrDefault(c=>Str(c?["Type"])=="Keypad")?["Actions"] as JsonObject;
        if(actions==null)return;
        foreach(var row in actions){
            if(row.Value is not JsonObject a)continue;
            var xy=row.Key.Split(',');
            if(xy.Length!=2||!int.TryParse(xy[0],out int x)||!int.TryParse(xy[1],out int y)||x<0||y<0||x>=p.unit.columns||y>=p.unit.rows)continue;
            int i=x+y*p.unit.columns;
            p.actions[i]=a;
            var st=(a["States"] as JsonArray)?.FirstOrDefault();
            string title=Str(st?["Title"]).Trim();
            string img=Str(st?["Image"]).Replace('\\','/');
            string name=Kind(a);
            string data="";
            if(img.StartsWith("Images/")&&img.IndexOf("..",StringComparison.Ordinal)<0)data=ImageData(Path.Combine(root,img));
            if(name.StartsWith("com.elgato.openai-codex.")){
                var cmd=name.Split('.').Last();
                title=pluginNames.GetValueOrDefault(cmd,cmd);
                string icon=cmd switch{"dictate"=>"status-working","toggle-panel"=>"thread-action","send-prompt"=>"prompt-steer",_=>cmd};
                data=ImageData(Path.Combine(el,"Plugins","com.elgato.openai-codex.sdPlugin","imgs","actions","bases",icon+"@2x.png"));
                p.labels[i]=title;
            }
            if(title.Length==0)title=name switch{"profile.backtoparent"=>"뒤로","page.next"=>"다음","page.previous"=>"이전","system.multimedia"=>"미디어",_=>Str(a["Name"])};
            if(data.Length>0)p.icons[i]=data;
            if(data==""||Str(st?["ShowTitle"]).Equals("true",StringComparison.OrdinalIgnoreCase))p.labels[i]=title;
            p.titles[i]=title;
        }
    }
    public void Refresh(int page)
    {
        foreach(var p in panels.Values.Where(p=>p.unit.page==page))Load(p);
    }
    public string? Pack(int page,Dictionary<int,long> versions)
    {
        var list=new List<object>();
        foreach(var s in panels.Values.Where(s=>s.unit.page==page)){
            if(versions.GetValueOrDefault(s.unit.index)==s.version)continue;
            versions[s.unit.index]=s.version;
            list.Add(new {unit=s.unit.index,columns=s.unit.columns,rows=s.unit.rows,slot=s.unit.slot,ver=s.version,
                icons=s.icons,titles=s.titles,labels=s.labels,count=s.actions.Count});
        }
        return list.Count>0?JsonSerializer.Serialize(new {type="icons",page,list}):null;
    }
    public object Summary()=>panels.Values.Select(s=>new {d=s.unit.index,buttons=s.actions.Count,icons=s.icons.Count,version=s.version});
    public string Press(int page,int unit,int index,int version)
    {
        if(!panels.TryGetValue(unit,out var s)||s.unit.page!=page||s.version!=version||!s.actions.TryGetValue(index,out var a))return "";
        string kind=Kind(a);
        var settings=a["Settings"];
        if(!s.roots.TryGetValue(s.profile,out var root))return "";
        string pid=Str(settings?["ProfileUUID"]);
        string path=Environment.ExpandEnvironmentVariables(Str(settings?["path"]).Trim().Trim('"'));
        try{
            switch(kind){
                case "profile.rotate":
                    if(!s.roots.TryGetValue(pid,out var next)||next.layers.Length==0)return "대상 프로필을 찾을 수 없습니다.";
                    s.profile=pid;s.layer=next.layers[0];s.parents.Clear();Load(s);return "";
                case "profile.openchild":
                    if(!Guid.TryParse(pid,out _)||!File.Exists(Path.Combine(root.dir,"Profiles",pid,"manifest.json")))return "폴더를 찾을 수 없습니다.";
                    s.parents.Push(s.layer);s.layer=pid;Load(s);return "";
                case "profile.backtoparent":
                    if(s.parents.TryPop(out string? prior))s.layer=prior;else s.layer=root.layers[0];
                    Load(s);return "";
                case "page.next": case "page.previous":
                    if(root.layers.Length==0)return "";
                    int current=Array.FindIndex(root.layers,v=>v.Equals(s.layer,StringComparison.OrdinalIgnoreCase));
                    s.layer=root.layers[(Math.Max(0,current)+(kind=="page.next"?1:-1)+root.layers.Length)%root.layers.Length];
                    s.parents.Clear();Load(s);return "";
                case "system.website":
                    if(!Uri.TryCreate(path,UriKind.Absolute,out Uri? uri)||uri.Scheme is not ("http" or "https"))return "웹 주소를 확인해 주세요.";
                    Process.Start(new ProcessStartInfo(uri.AbsoluteUri){UseShellExecute=true});return "";
                case "system.open":
                    if(!Path.IsPathFullyQualified(path)||path.StartsWith(@"\\")||(!File.Exists(path)&&!Directory.Exists(path)))return "등록된 앱을 찾을 수 없습니다.";
                    if(!Directory.Exists(path)&&Path.GetExtension(path).ToLowerInvariant() is not (".lnk" or ".exe" or ".url"))return "Stream Deck에서 실행할 수 있습니다.";
                    Process.Start(new ProcessStartInfo(path){UseShellExecute=true});return "";
                case "system.multimedia":
                    int key=Str(settings?["actionIdx"]) switch{"4"=>173,"5"=>175,"6"=>174,"0"=>179,"1"=>178,"2"=>177,"3"=>176,_=>0};
                    return Keypress(key,0);
                case "system.hotkey":
                    if(settings?["Hotkeys"] is not JsonArray sequence)return "단축키 없음";
                    foreach(var h in sequence){
                        if(!int.TryParse(Str(h?["VKeyCode"]),out int k)||k<1||k>254)continue;
                        int.TryParse(Str(h?["KeyModifiers"]),out int flags);
                        var r=Keypress(k,flags);if(r!="")return r;
                    }
                    return "";
                default:
                    return kind.StartsWith("com.elgato.openai-codex.")?"Codex 플러그인 버튼은 iCUE 연결이 필요합니다.":"이 버튼은 원본 Stream Deck에서 사용할 수 있습니다.";
            }
        }catch(Exception){return "이 버튼의 대상이나 연결을 확인해 주세요.";}
    }
    // Only a touch on a saved key can invoke a mapped command.
    [StructLayout(LayoutKind.Explicit,Size=40)]
    struct Input{
        [FieldOffset(0)]public uint type;
        [FieldOffset(8)]public ushort key;
        [FieldOffset(12)]public uint flags;
    }
    [DllImport("user32.dll")]static extern uint SendInput(uint count,Input[] input,int size);
    static string Keypress(int key,int flags){
        if(key<1||key>254)return "";
        var keys=new List<int>();
        if((flags&2)!=0)keys.Add(0x11);
        if((flags&4)!=0)keys.Add(0x12);
        if((flags&1)!=0)keys.Add(0x10);
        if((flags&8)!=0)keys.Add(0x5b);
        keys.Add(key);
        var events=new List<Input>();
        foreach(int k in keys)events.Add(new Input{type=1,key=(ushort)k,flags=k is >=33 and <=40 or >=173 and <=179?1u:0});
        for(int i=keys.Count-1;i>=0;i--){var e=events[i];e.flags|=2;events.Add(e);}
        uint sent=SendInput((uint)events.Count,events.ToArray(),40);
        if(sent==events.Count)return "";
        int held=Math.Min((int)sent,events.Count-(int)sent);
        if(held>0)SendInput((uint)held,events.TakeLast(held).ToArray(),40);
        return "단축키를 보낼 수 없습니다.";
    }
}
