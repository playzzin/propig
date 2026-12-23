using System.Globalization;
using System.Text.Json;

namespace XeneonDashboard;

// Only user-created items live here. Google event titles, credentials and forecast data never enter this file.
internal sealed record HomeItem(string id, string kind, string title, string day="", string time="",
    string days="0000000", bool on=true, int lead=-1, bool pin=false, string link="");
internal sealed record Bell(string id, string title, DateTime when, string code);
internal sealed record HomeData(int revision, List<HomeItem> items, HashSet<string> checks,
    Dictionary<string,string> fired, Dictionary<string,DateTime> snoozes)
{
    public static HomeData Empty()=>new(0,new(),new(),new(),new());
    public HomeData Fork()=>new(revision+1,new(items),new(checks),new(fired),new(snoozes));
}
internal sealed class HomeBoard
{
    readonly string file;
    static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
    static readonly JsonSerializerOptions json=new(){MaxDepth=8};
    internal HomeData Data {get;private set;}=HomeData.Empty();
    internal bool Blocked {get;private set;}
    public HomeBoard(string dir)
    {
        file=Path.Combine(dir,"planner-v1.json");
        if(!File.Exists(file))return;
        try{
            var x=JsonSerializer.Deserialize<HomeData>(File.ReadAllText(file),json)??throw new InvalidDataException();
            if(x.revision<0||x.items==null||x.checks==null||x.fired==null||x.snoozes==null||
               x.items.Any(i=>!Valid(i))||x.items.Select(i=>i.id).Distinct().Count()!=x.items.Count)
                throw new InvalidDataException();
            Data=x;local=x.revision;
        }catch{Blocked=true;}
    }
    // Google updates advance the revision too. An edit made against an older revision is still safe
    // when only Google has written since then and it did not touch the same item.
    int local;
    readonly Dictionary<string,int> touched=new();
    bool Current(int revision,string id)=>
        revision<=Data.revision&&revision>=local&&touched.GetValueOrDefault(id)<=revision;
    internal static bool Accepts(HomeItem item)=>Valid(item);
    internal void Merge(Action<HomeData> edit,params string[] ids)
    {
        var next=Data.Fork();edit(next);
        if(next.items.Any(i=>!Valid(i)))throw new InvalidDataException();
        int keep=local;
        Commit(next);local=keep;
        foreach(var id in ids)touched[id]=next.revision;
    }
    static bool Day(string s)=>DateOnly.TryParseExact(s,"yyyy-MM-dd",Inv,DateTimeStyles.None,out _);
    static bool Time(string s)=>TimeOnly.TryParseExact(s,"HH:mm",Inv,DateTimeStyles.None,out _);
    static bool Valid(HomeItem a)
    {
        if(a is null || a.id is not {Length:32}||!a.id.All(Uri.IsHexDigit)||
           a.title is null || a.link is null || a.day is null || a.time is null ||
           a.days is not {Length:7} || a.days.Any(c=>c!='0'&&c!='1')||
           a.title.Any(c=>char.IsControl(c)&&c!='\n') || a.title.Trim().Length==0||
           a.lead is not(-1 or 0 or 5 or 10 or 15 or 30 or 60))return false;
        return a.kind switch{
            "note" => a.title.Length<=10000 && a.time=="" && a.link=="",
            "event"=> a.title.Length<=180 && Day(a.day) && Time(a.time) && a.link=="",
            "reminder"=> a.title=="일정" && a.link.Length is >0 and <=96 && a.link.All(Uri.IsHexDigit) && a.lead>=0,
            "habit"=> a.title.Length<=40 && Day(a.day) && a.days.Contains('1') && (a.time==""||Time(a.time)),
            "alarm"=> a.title.Length<=60 && Time(a.time) && Day(a.day),
            _=>false
        };
    }
    void Commit(HomeData x)
    {
        if(Blocked)throw new InvalidDataException();
        var bytes=JsonSerializer.SerializeToUtf8Bytes(x,json);
        if(bytes.Length>8_000_000)throw new InvalidDataException();
        using(var f=new FileStream(file+".pending",FileMode.Create,FileAccess.Write,FileShare.None)){
            f.Write(bytes);f.Flush(true);
        }
        if(File.Exists(file))File.Replace(file+".pending",file,file+".prev",true);
        else File.Move(file+".pending",file);
        Data=x;local=x.revision;
    }
    static int WeekIndex(DateTime day)=>((int)day.DayOfWeek+6)%7;
    public static bool Scheduled(HomeItem a,DateTime day)=>
        string.CompareOrdinal(a.day,day.ToString("yyyy-MM-dd",Inv))<=0&&a.days[WeekIndex(day)]=='1';
    public string? Change(string request, DateTime now)
    {
        if(Blocked)return "기존 기록을 읽지 못해 덮어쓰지 않았어요.";
        try{
            if(request.Length>32000)throw new InvalidDataException();
            using var doc=JsonDocument.Parse(request,new JsonDocumentOptions{MaxDepth=5});
            var m=doc.RootElement;
            var id=m.TryGetProperty("id",out var v)?v.GetString()??"":"";
            if(!Current(m.GetProperty("revision").GetInt32(),id))return "기록이 바뀌었어요. 한 번 더 눌러 주세요.";
            var op=m.GetProperty("op").GetString();
            var next=Data.Fork();
            var old=next.items.Find(i=>i.id==id);
            if(id.Length>0&&old==null)throw new InvalidDataException();
            switch(op){
                case "put":{
                    var item=m.GetProperty("item").Deserialize<HomeItem>(json)??throw new InvalidDataException();
                    item=item with{id=old?.id??Guid.NewGuid().ToString("N"),title=item.title.Trim()};
                    if(item.kind=="habit")item=item with{day=old?.day??now.ToString("yyyy-MM-dd",Inv)};
                    if(item.kind=="alarm"&&item.on&&item.days=="0000000"&&Time(item.time)){
                        var target=now.Date.Add(TimeOnly.ParseExact(item.time,"HH:mm",Inv).ToTimeSpan());
                        item=item with{day=(target<=now?target.AddDays(1):target).ToString("yyyy-MM-dd",Inv)};
                    }
                    if(old is not null&&old.kind!=item.kind ||!Valid(item))throw new InvalidDataException();
                    if(item.kind=="reminder"&&next.items.Any(i=>i.link==item.link&&i.id!=item.id))return "이미 이 일정의 알림이 있어요.";
                    if(old is not null){
                        next.items.Remove(old);next.snoozes.Remove(id);
                        if(old.time!=item.time||old.day!=item.day||old.lead!=item.lead)next.fired.Remove(id);
                    }
                    if(item.kind=="note"&&item.pin)
                        for(int i=0;i<next.items.Count;i++)if(next.items[i].kind=="note")next.items[i]=next.items[i] with{pin=false};
                    if(item.kind=="note")next.items.Insert(0,item);else next.items.Add(item);
                    break;
                }
                case "mark" when old?.kind=="habit":{
                    var day=m.GetProperty("day").GetString()!;
                    if(!Day(day))throw new InvalidDataException();
                    var date=DateTime.ParseExact(day,"yyyy-MM-dd",Inv);
                    if(date>now.Date||!Scheduled(old,date))return "해당 날짜는 체크할 수 없어요.";
                    if(m.GetProperty("on").GetBoolean()){
                        next.checks.Add(id+"/"+day);
                        if(date==now.Date)next.snoozes.Remove(id);
                    }else next.checks.Remove(id+"/"+day);
                    break;
                }
                case "remove" when old is not null:
                    next.items.Remove(old);next.fired.Remove(id);next.snoozes.Remove(id);
                    next.checks.RemoveWhere(s=>s.StartsWith(id+"/",StringComparison.Ordinal));break;
                case "cancelSnooze" when old is not null:
                    next.snoozes.Remove(id);break;
                default:throw new InvalidDataException();
            }
            Commit(next);return null;
        }catch{return "기록을 저장하지 못했어요. 입력한 내용을 확인해 주세요.";}
    }
    public static IEnumerable<Bell> Candidates(HomeData data,DateTime now,IReadOnlyDictionary<string,(string title,DateTime start)> events)
    {
        foreach(var a in data.items){
            if(data.snoozes.TryGetValue(a.id,out var retry)){
                var title=a.kind=="reminder"?events.GetValueOrDefault(a.link).title:a.title;
                if(title!=null)yield return new(a.id,title,retry,"snooze");
            }
            if(!a.on)continue;
            var name=a.title;DateTime when;
            if(a.kind=="reminder"){
                if(!events.TryGetValue(a.link,out var appt))continue;
                name=appt.title;when=appt.start.AddMinutes(-a.lead);
            }else if(a.kind=="event"){
                if(a.lead<0)continue;
                when=DateTime.ParseExact(a.day+" "+a.time,"yyyy-MM-dd HH:mm",Inv).AddMinutes(-a.lead);
            }else{
                if(a.kind is not ("habit" or "alarm")||a.time=="")continue;
                var mins=TimeOnly.ParseExact(a.time,"HH:mm",Inv);
                if(a.days=="0000000")when=DateTime.ParseExact(a.day,"yyyy-MM-dd",Inv).Add(mins.ToTimeSpan());
                else{
                    when=now.Date.Add(mins.ToTimeSpan());
                    if(when.AddDays(-1)>=now.AddMinutes(-5))when=when.AddDays(-1);
                    if(!Scheduled(a,when))continue;
                    if(a.kind=="habit"&&data.checks.Contains(a.id+"/"+when.ToString("yyyy-MM-dd",Inv)))continue;
                }
            }
            var code=when.ToString("yyyyMMddHHmm",Inv);
            if(data.fired.GetValueOrDefault(a.id)!=code)yield return new(a.id,name,when,code);
        }
    }
    public List<Bell> Due(DateTime now,IReadOnlyDictionary<string,(string title,DateTime start)> events)
    {
        if(Blocked)return new();
        var due=new List<Bell>();
        HomeData? next=null;
        foreach(var bell in Candidates(Data,now,events)){
            if(bell.when>now)continue;
            if(now-bell.when<=TimeSpan.FromMinutes(5))due.Add(bell);
            else if(bell.code!="snooze" && !Data.items.Any(i=>i.id==bell.id&&i.kind=="alarm"&&i.days=="0000000"))continue;
            next??=Data.Fork();
            if(bell.code=="snooze")next.snoozes.Remove(bell.id);
            else{
                next.fired[bell.id]=bell.code;
                int idx=next.items.FindIndex(i=>i.id==bell.id);
                var item=next.items[idx];
                if(item.kind=="alarm"&&item.days=="0000000")next.items[idx]=item with{on=false};
            }
        }
        if(next!=null)Commit(next);
        return due.DistinctBy(b=>b.id).ToList();
    }
    internal void Snooze(IEnumerable<Bell> alarms,DateTime now)
    {
        var next=Data.Fork();
        foreach(var bell in alarms)if(next.items.Any(i=>i.id==bell.id))next.snoozes[bell.id]=now.AddMinutes(5);
        Commit(next);
    }
}
