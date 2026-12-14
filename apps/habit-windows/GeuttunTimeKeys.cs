using System.IO;

namespace ProPig.Habits;

// No background alarm or elapsed-time writes. The visible deck samples the UTC end time.
internal sealed class GeuttunTimeKeys(string deckPath)
{
    private sealed record Stamp(long Clock,bool Paused);
    private sealed class Data
    {
        public int Version { get; set; }=1;
        public Dictionary<string,Stamp> Entries { get; set; }=[];
    }

    private readonly string path=Path.Combine(Path.GetDirectoryName(deckPath)!,"xl-clocks.json");
    private Data? cache;
    private static string Id(string profile,string page,int slot,GeuttunDeckKey key) =>
        LauncherWorkspace.Digest($"{profile}/{page}/{slot}/{key.Action}/{key.Target}");

    private Data Load(Action<Data>? edit=null)
    {
        if(edit==null && cache!=null) return cache;
        if(new FileInfo(path) is {Exists:true,Length:>524288}) throw new InvalidDataException();
        return cache=new WidgetSettingsFile<Data>(path).ReadOrUpdate(()=>new(),edit,inspect:data=>
        {
            if(data.Version!=1 || data.Entries==null || data.Entries.Count>2048 ||
                data.Entries.Any(p=>p.Key.Length!=64 || p.Value is not {Clock:>=0 and <=253402300799}))
                throw new InvalidDataException();
        });
    }

    internal static bool Minutes(string s) => s.Length is >=1 and <=3 && s.All(char.IsAsciiDigit) &&
        int.TryParse(s,out int n) && n is >=1 and <=720;

    internal string Toggle(string profile,string page,int slot,GeuttunDeckKey key,long now)
    {
        string id=Id(profile,page,slot,key);
        bool timer=key.Action=="timer";
        var label="초기화";
        Load(data=>
        {
            if(!data.Entries.Remove(id,out var old) || timer && old.Clock<=now)
            {
                if(data.Entries.Count>=2048) throw new InvalidOperationException("저장된 시계가 너무 많습니다.");
                data.Entries[id]=new(timer?now+60*int.Parse(key.Target):now,false);
                label=timer?$"{key.Target}분 시작":"측정 시작";
            }
            else if(!timer && !old.Paused)
            {
                data.Entries[id]=new(Math.Max(0,now-old.Clock),true);
                label="측정 정지 · 다시 누르면 초기화";
            }
        });
        return "✓ "+label;
    }

    internal GeuttunDeckLiveFace.Reading Read(string profile,string page,int slot,GeuttunDeckKey key,long now)
    {
        try
        {
            var timer=key.Action=="timer";
            var value=Load().Entries.GetValueOrDefault(Id(profile,page,slot,key));
            long seconds=timer ? (value==null ? 60*int.Parse(key.Target) : Math.Max(0,value.Clock-now))
                : value==null?0:value.Paused?value.Clock:Math.Max(0,now-value.Clock);
            var time=seconds>=3600?$"{seconds/3600}:{seconds/60%60:00}:{seconds%60:00}":$"{seconds/60:00}:{seconds%60:00}";
            string label=value==null?"시작":timer?seconds==0?"완료":"남음":value.Paused?"정지":"측정 중";
            return new(time+"\n"+label,label+" "+time);
        }
        catch(Exception e) when(WorkspaceRestore.Recoverable(e)||e is FormatException) { return new("미확인","시계 상태 미확인"); }
    }
}
