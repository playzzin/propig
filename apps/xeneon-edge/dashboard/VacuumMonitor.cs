using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace XeneonDashboard;

// The Google routines provide control, not telemetry. Query only one Ecovacs X1
// and its own sensors, never an arbitrary battery from a different device.
sealed class VacuumMonitor : IDisposable
{
    internal const string Readings="""
        {%- set x = namespace(robots=[], batteries=[], filters=[]) -%}
        {%- for e in integration_entities('ecovacs') if e.startswith('vacuum.') -%}
          {%- set d = device_id(e) -%}
          {%- if d and (device_attr(d, 'model') or '') | lower | regex_search('(^|[^a-z0-9])x1([^0-9]|$)') -%}
            {%- set x.robots = x.robots + [e] -%}
          {%- endif -%}
        {%- endfor -%}
        {%- if x.robots | length == 1 -%}
          {%- set v = x.robots[0] -%}
          {%- for e in device_entities(device_id(v)) if e.startswith('sensor.') and state_attr(e, 'unit_of_measurement') == '%' -%}
            {%- if state_attr(e, 'device_class') == 'battery' -%}
              {%- set x.batteries = x.batteries + [e] -%}
            {%- elif e | regex_search('_(filter_lifespan|lifespan_filter|filter_life|filter_remaining|filter|pilteo_sumyeong)$') and not e | regex_search('_(dust_container|hand|station|pre|foam)_') -%}
              {%- set x.filters = x.filters + [e] -%}
            {%- endif -%}
          {%- endfor -%}
          {{- dict(count=1, mode=states(v), battery=states(x.batteries[0]) if x.batteries|length == 1 else state_attr(v,'battery_level'),
                   filter=states(x.filters[0]) if x.filters|length == 1 else none) | to_json -}}
        {%- else -%}
          {{- dict(count=x.robots|length) | to_json -}}
        {%- endif -%}
        """;
    internal sealed record Sample(string mode,int? battery,int? filter,int? hours,int? used,bool replace,DateTimeOffset observed,string source);
    sealed record Reply(int count,string? mode,JsonElement battery,JsonElement filter);
    static string? Activity(string? mode)=>mode switch{
        "cleaning"=>"청소 중","paused"=>"일시정지","returning"=>"충전 복귀 중","docked"=>"충전대 대기",
        "idle"=>"대기 중","error"=>"오류 확인","charging"=>"충전 중","stopped"=>"중단",_=>null};
    static int? Percent(JsonElement e){
        if(e.ValueKind is not (JsonValueKind.Number or JsonValueKind.String)||
           !decimal.TryParse(e.ToString(),NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var n)||n is <0 or >100)return null;
        return (int)Math.Round(n,MidpointRounding.AwayFromZero);
    }
    internal static (string State,Sample? Sample) Parse(string json,DateTimeOffset now){
        Reply? result;
        try{result=JsonSerializer.Deserialize<Reply>(json);}
        catch(JsonException){return ("invalid",null);}
        if(result==null||result.count<0)return ("invalid",null);
        if(result.count!=1)return (result.count==0?"missing":"multiple",null);
        if(Activity(result.mode)==null)return ("offline",null);
        return ("live",new(result.mode!,Percent(result.battery),Percent(result.filter),null,null,false,now,"ha"));
    }
    static bool Valid(Sample s,DateTimeOffset now)=>Activity(s.mode)!=null&&s.source is "ha" or "app"&&
        s.battery is not (<0 or >100)&&s.filter is not (<0 or >100)&&s.hours is not (<0 or >10000)&&s.used is not (<0 or >10000)&&
        (now-s.observed).TotalSeconds is >=-2 and <86400;
    readonly string file;
    readonly VacuumSession? session;
    string state="link";
    Sample? last,stored;
    public bool Enabled=>session!=null;
    internal VacuumMonitor(string directory,Uri? origin,string? household){
        file=Path.Combine(directory,"vacuum-"+Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(household??"")))[..16]+".json");
        if(origin==null||string.IsNullOrEmpty(household))return;
        session=new VacuumSession(Path.ChangeExtension(file,".dpapi"),origin);
        if(session.Linked)state="waiting";
        try{
            if(new FileInfo(file) is {Exists:true,Length:>0 and <1024}&&
               JsonSerializer.Deserialize<Sample>(File.ReadAllText(file)) is {} cached&&Valid(cached,DateTimeOffset.Now))
                last=stored=cached;
        }catch(Exception e)when(e is IOException or JsonException or UnauthorizedAccessException){}
    }
    internal static bool Current(Sample s,string state,DateTimeOffset now)=>
        state=="live"&&s.source=="ha"&&Valid(s,now)&&(now-s.observed).TotalSeconds<22;
    internal object? Status{
        get{
            if(!Enabled)return null;
            var now=DateTimeOffset.Now;
            Sample? s=last!=null&&Valid(last,now)?last:null;
            bool live=s!=null&&Current(s,state,now);
            return new{enabled=Enabled,state=state=="live"&&!live?"stale":state,
                activity=Activity(s?.mode),battery=s?.battery,filter=s?.filter,hours=s?.hours,used=s?.used,
                replace=s?.replace,observed=s?.observed,source=s?.source};
        }
    }
    internal int Interval=>state switch{"live"=>5000,"link" or "login"=>60000,"missing" or "multiple"=>30000,_=>12000};
    internal async Task Update(bool link,CancellationToken cancel){
        if(session==null)return;
        if(!link&&!session.Linked){state="link";return;}
        if(!link&&state=="login")return;
        using var timer=CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timer.CancelAfter(link?TimeSpan.FromMinutes(2):TimeSpan.FromSeconds(9));
        var ct=timer.Token;
        try{
            if(link){
                state="connecting";
                await session.Authorize(ct);
            }
            var raw=await session.Read(Readings,ct);
            ct.ThrowIfCancellationRequested();
            var result=Parse(raw,DateTimeOffset.Now);
            state=result.State;
            if(result.Sample is not {} s)return;
            last=s;
            if(stored!=null&&s.observed-stored.observed<TimeSpan.FromMinutes(5)&&
               stored with{observed=s.observed}==s)return;
            try{
                await File.WriteAllTextAsync(file+".new",JsonSerializer.Serialize(s),ct);
                File.Move(file+".new",file,true);stored=s;
            }catch(Exception e)when(e is IOException or UnauthorizedAccessException){}
        }catch(OperationCanceledException){state=cancel.IsCancellationRequested?session.Linked?"waiting":"link":link?"login":"network";}
        catch(Exception e)when(e is CryptographicException or UnauthorizedAccessException){state="login";}
        catch(Exception e)when(e is IOException or System.Net.HttpListenerException or HttpRequestException
            or System.ComponentModel.Win32Exception or JsonException or InvalidOperationException or KeyNotFoundException
            or FormatException){state=link?"login":"network";}
    }
    public void Dispose()=>session?.Dispose();
}
