using System.Text.Json;
using System.Text.RegularExpressions;

namespace XeneonDashboard;

// All personal layout, catalog and HA entity names live outside the application.
// Views are offline PNG projections. Never interpret markup or scripts from a profile.
sealed class RoomMap : IDisposable
{
    internal record Device(string name,string info,string status);
    internal record Zone(string key,string title,Device[] items);
    internal record Pin(string key,double x,double y);
    internal record View(Pin[] pins);
    internal record Profile(int version,string name,Zone[] zones,View[] views,string[] furniture);
    internal record Sources(string temperature,string humidity,string motion,string leftName,string rightName);
    internal record Sample(double? temp,double? humidity,string? motion,int? left,int? right);
    internal readonly object Plan;
    readonly VacuumSession? login;
    readonly string? template;
    string state="link";
    Sample? sample;
    DateTimeOffset? updated;
    long next;
    CancellationTokenSource? reading;
    bool disposed;
    public object Status=>new {state,updated,available=login!=null,reading=reading!=null,
        sample=state=="live" && updated is {} at && (DateTimeOffset.Now-at).TotalSeconds is >=-1 and <15 ? sample:null};

    static byte[] Bounded(string file,int limit){
        using var s=File.OpenRead(file);
        if(s.Length<1||s.Length>limit)throw new InvalidDataException();
        var b=new byte[s.Length];s.ReadExactly(b);return b;
    }
    internal static bool Valid(Profile? p){
        if(p is not {version:1,name.Length:>0 and <=60,zones.Length:6,views.Length:>=2 and <=26,furniture.Length:<=128}||
            p.furniture.Any(n=>n is not {Length:>0 and <=80}))return false;
        string[] keys=["desk","window","tv","water","vacuum","bath"];
        if(p.zones.Any(z=>z is not {title.Length:>0 and <=30,items.Length:<=80}||
            z.items.Any(i=>i is not {name.Length:>0 and <=100,info.Length:<=180,status.Length:<=50}))||
            !p.zones.Select(z=>z.key).Order().SequenceEqual(keys.Order()))return false;
        return p.views.All(v=>v is {pins.Length:6}&&
            v.pins.All(pin=>pin is {x:>=0 and <=100,y:>=0 and <=100})&&
            v.pins.Select(pin=>pin.key).Order().SequenceEqual(keys.Order()));
    }
    public static RoomMap? Load(string directory,Uri origin){
        try{
            var dir=Path.Combine(directory,"RoomMap");
            var file=Path.Combine(dir,"plan.json");
            if(!File.Exists(file))return null;
            var p=JsonSerializer.Deserialize<Profile>(Bounded(file,96000));
            if(!Valid(p))return null;
            var images=new List<string>();int size=0;
            for(int i=0;i<p!.views.Length;i++){
                var b=Bounded(Path.Combine(dir,i+".png"),320000);
                if((size+=b.Length)>2400000||b.Length<24||
                    !b.AsSpan(0,8).SequenceEqual(new byte[]{137,80,78,71,13,10,26,10})||
                    System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(16)) is 0 or >4096||
                    System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(20)) is 0 or >2160)return null;
                images.Add("data:image/png;base64,"+Convert.ToBase64String(b));
            }
            return new RoomMap(dir,origin,new {p.name,p.zones,p.furniture,p.views,images});
        }catch(Exception e)when(e is IOException or UnauthorizedAccessException or JsonException or InvalidDataException){return null;}
    }

    RoomMap(string dir,Uri origin,object plan){
        Plan=plan;
        try{
            var s=JsonSerializer.Deserialize<Sources>(Bounded(Path.Combine(dir,"sensors.json"),2000));
            if(s==null||!Safe(s.temperature,"sensor")||!Safe(s.humidity,"sensor")||s.temperature==s.humidity||
                !Safe(s.motion,"binary_sensor")||s.leftName==s.rightName||
                !Name(s.leftName)||!Name(s.rightName))return;
            // Match an exact, unique friendly name, never infer left/right from array order.
            template=$$$$"""
            {% macro position(label) -%}
              {% set found = states.cover | selectattr('name','eq',label) | list %}
              {{ (found[0].attributes.get('current_position') if found | count == 1 and has_value(found[0].entity_id) else none) | to_json }}
            {%- endmacro %}
            {"temp":{{ states('{{{{s.temperature}}}}') | float(none) | to_json }},
            "humidity":{{ states('{{{{s.humidity}}}}') | float(none) | to_json }},
            "motion":{{ states('{{{{s.motion}}}}') | to_json }},
            "left":{{ position('{{{{s.leftName}}}}') }},"right":{{ position('{{{{s.rightName}}}}') }}}
            """;
            login=new VacuumSession(Path.Combine(dir,"room.dpapi"),origin,true);
            if(login.Linked)state="waiting";
        }catch(Exception e)when(e is IOException or UnauthorizedAccessException or JsonException or InvalidDataException){}
    }
    static bool Safe(string? id,string domain)=>id is {Length:<=120}&&Regex.IsMatch(id,@"\A"+domain+@"\.[a-z0-9_]+\z");
    static bool Name(string? n)=>n is {Length:>0 and <=80}&&Regex.IsMatch(n,@"\A[가-힣a-zA-Z0-9 _()-]+\z");
    internal static Sample Parse(string raw){
        var s=JsonSerializer.Deserialize<Sample>(raw)??throw new JsonException();
        return new(s.temp is >=-50 and <=85?s.temp:null,s.humidity is >=0 and <=100?s.humidity:null,
            s.motion is "on" or "off"?s.motion:null,s.left is >=0 and <=100?s.left:null,s.right is >=0 and <=100?s.right:null);
    }
    public void Stop()=>reading?.Cancel();
    public async void Poll(bool authorize,Action changed){
        if(login==null||disposed||reading!=null||!authorize&&(!login.Linked||Environment.TickCount64<next))return;
        using var request=new CancellationTokenSource(TimeSpan.FromSeconds(authorize?150:9));
        reading=request;
        try{
            if(authorize){state="authorizing";await login.Authorize(request.Token);}
            var result=Parse(await login.Read(template!,request.Token));
            request.Token.ThrowIfCancellationRequested();
            sample=result;state="live";updated=DateTimeOffset.Now;
        }catch(Exception e)when(e is not OutOfMemoryException){
            state=e is UnauthorizedAccessException||!login.Linked?"link":"offline";
        }finally{
            next=Environment.TickCount64+(state=="live"?4500:state=="link"?60000:12000);
            reading=null;
            if(!disposed&&!request.IsCancellationRequested)changed();
        }
    }
    public void Dispose(){disposed=true;Stop();login?.Dispose();}
}
