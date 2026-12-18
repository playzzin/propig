using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;

namespace XeneonDashboard;

sealed partial class NaverFeed
{
    sealed record Draft(string text,string? day=null,string? time=null,string? until=null,bool allDay=false,string? endDay=null,string? heading=null);
    sealed record Request(string request,string tab,string op,string? key=null,string? token=null,Draft? draft=null);
    sealed record Step(string code,Draft? draft=null,string? revision=null,int index=-1);
    sealed record Ticket(string tab,string key,string token,Step snapshot);
    Ticket? ticket;

    static string Digest(object value)=>Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));
    static readonly Lazy<string> Writer=new(()=>{
        using var stream=typeof(NaverFeed).Assembly.GetManifestResourceStream("XeneonDashboard.NaverWriter.js")!;
        using var sr=new StreamReader(stream);
        return sr.ReadToEnd();
    });

    static bool ValidDraft(string tab,Draft? d)
    {
        if(d?.text==null||d.text.Contains('\0'))return false;
        if(tab=="memo"){
            return d.day==null&&d.endDay==null&&d.time==null&&d.until==null&&!d.allDay&&
                d.heading is {Length:<=100}&&d.heading.IndexOfAny(['\0','\n','\r','\t'])<0&&d.text.Length<=4000&&
                (!string.IsNullOrWhiteSpace(d.text)||!string.IsNullOrWhiteSpace(d.heading));
        }
        if(string.IsNullOrWhiteSpace(d.text)||d.text.Length>200||d.text.IndexOfAny(['\n','\r','\t'])>=0||d.heading!=null)return false;
        if(tab=="tasks"&&d.endDay!=null)return false;
        if(tab=="tasks"&&d.day==null)return d.time==null && d.until==null && !d.allDay;
        if(!DateOnly.TryParseExact(d.day,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var date))return false;
        if(tab=="tasks")return d.time==null && d.until==null && !d.allDay;
        if(!DateOnly.TryParseExact(d.endDay,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var last)||last<date)return false;
        if(d.allDay)return d.time==null && d.until==null;
        return TimeOnly.TryParseExact(d.time,"HH:mm",CultureInfo.InvariantCulture,DateTimeStyles.None,out var start)
            && TimeOnly.TryParseExact(d.until,"HH:mm",CultureInfo.InvariantCulture,DateTimeStyles.None,out var end) && (date<last||start<end);
    }

    public async void Change(string json)
    {
        Request? req;
        try{req=JsonSerializer.Deserialize<Request>(json);}
        catch(JsonException){return;}
        if(req==null||req.request is not {Length:>0 and <=48}||!req.request.All(char.IsAsciiLetterOrDigit))return;
        var r=req;
        void Reply(string code,Ticket? edit=null){
            if(!disposed)post(new {type="naver",result=new {r.request,code,token=edit?.token,draft=edit?.snapshot.draft}});
        }
        if(r.tab is not ("memo" or "calendar" or "tasks")||r.op is not ("inspect" or "add" or "edit" or "remove")
            ||(r.op is "add" or "edit") && !ValidDraft(r.tab,r.draft)
            ||r.op=="add" && r.key!=null
            ||(r.op is "remove" or "inspect") && r.draft!=null){Reply("invalid");return;}
        if(disposed||!owner.Visible||busy){Reply("busy");return;}
        if(!cards.TryGetValue(r.tab,out var card)){Reply(WaitingForLogin?"login":"refresh");return;}
        if(r.tab=="calendar"&&r.key!=null&&selected?.items.Any(i=>i.key==r.key)==true)card=selected;
        var old=r.op=="add"?null:card.items.FirstOrDefault(i=>i.key==r.key);
        string? from=r.tab=="calendar"?(old?.day??r.draft?.day)?[..7]:null;
        string? to=r.tab=="calendar"?r.draft?.day?[..7]??from:null;
        if(r.op!="add" && (old==null||card.items.Count(i=>i.key==r.key)!=1)){Reply("changed");return;}
        var previous=ticket;
        if((r.op is "edit" or "remove") && (previous==null||previous.key!=r.key||previous.tab!=r.tab||previous.token!=r.token)){
            Reply("changed");return;
        }
        var current=generation;
        busy=true;
        Publish();
        bool attempted=false;
        bool Alive()=>!disposed && generation==current;
        string answer="unavailable";
        Ticket? prepared=null;
        CoreWebView2? core=null;
        try{
            core=await FreshReader();
            if(!Alive())return;
            if(from!=to&&to!=null){
                var destination=await Read(core,"calendar",current,to);
                if(!Alive())return;
                if(IsLogin(core.Source)){SignedOut();answer="login";return;}
                if(destination==null)return;
                if(destination.items.Any(i=>i.title==r.draft!.text&&i.day==r.draft.day&&
                    (i.time??"")== (r.draft.time??"")&&(old?.anchor==null||old.anchor!=i.anchor))){answer="duplicate";return;}
                core=await FreshReader();
                if(!Alive())return;
            }
            var fresh=await Read(core,r.tab,current,from);
            if(!Alive())return;
            if(IsLogin(core.Source)){SignedOut();answer="login";return;}
            if(fresh==null)return;
            Retain(r.tab,fresh);
            if(old!=null&&fresh.items.Count(i=>i.key==old.key)!=1){answer="changed";return;}
            // Credentials and arbitrary URLs are never part of an edit command.
            var host=new Uri(NaverPane.Service(r.tab)!).IdnHost;
            async Task<Step> Run(string stage,int tries=1,Item? check=null){
                string args=JsonSerializer.Serialize(new {stage,r.tab,op=check==null?r.op:"inspect",old=check??old,r.draft});
                string js="("+Writer.Value+")("+args+",("+Reader.Value+"))";
                for(int i=0;i<tries;i++){
                    if(!Alive()||!NaverPane.Allowed(core.Source)||new Uri(core.Source).IdnHost!=host)return new("unavailable");
                    string raw=await core.ExecuteScriptAsync(js).WaitAsync(TimeSpan.FromSeconds(4));
                    if(!Alive()||raw.Length>48000||raw=="null")return new("unavailable");
                    var result=JsonSerializer.Deserialize<Step>(raw);
                    if(result==null)return new("unavailable");
                    if(result.code!="wait")return result;
                    await Task.Delay(250);
                }
                return new("unavailable");
            }
            var open=await Run("open");
            if(open.code!="opened"){answer=open.code;return;}
            await Task.Delay(480);
            var inspect=await Run("inspect",22);
            if(inspect.code!="draft"||inspect.draft==null){answer=inspect.code;return;}
            if(r.op=="inspect"){
                prepared=ticket=new Ticket(r.tab,old!.key,Guid.NewGuid().ToString("N"),inspect);
                answer="draft";return;
            }
            if(old!=null && inspect!=previous!.snapshot){
                answer="changed";return;
            }
            if(!Alive())return;
            if(r.op=="edit"&&r.draft==inspect.draft){
                ticket=null;answer="ok";return;
            }
            if(r.op!="remove"){
                if(r.tab=="memo"){
                    var focus=await Run("focus");
                    if(focus.code!="focused"){answer=focus.code;return;}
                    await Task.Delay(400);
                    attempted=true;
                }
                var fill=await Run("fill");
                if(fill.code!="filled"){answer=fill.code;return;}
                await Task.Delay(r.tab=="memo"?1000:450);
                if(r.tab=="calendar"&&r.op=="add"){
                    var privacy=await Run("privacy");
                    if(privacy.code!="prepared"){answer=privacy.code;return;}
                    await Task.Delay(350);
                }
            }
            attempted=true;
            bool accepted=false;
            void Confirm(object? sender,CoreWebView2ScriptDialogOpeningEventArgs e){
                if(!Alive()||accepted||r.op!="remove"||old==null||r.tab=="memo"||
                   e.Kind!=CoreWebView2ScriptDialogKind.Confirm||!NaverPane.Allowed(e.Uri)||
                   new Uri(e.Uri).IdnHost!=host||!e.Message.Contains("삭제")||
                   !e.Message.Contains(r.tab=="tasks"?"할 일":"일정")||
                   new[]{"전체","모든","공유","반복","영구","초대","발송","참석"}.Any(e.Message.Contains))return;
                accepted=true;e.Accept();
            }
            // Only the synchronous, single-item confirm spawned by this
            // delete button is eligible. All other dialogs remain dismissed.
            if(r.op=="remove")core.ScriptDialogOpening+=Confirm;
            Step send;
            try{send=await Run("submit");}
            finally{if(!disposed && r.op=="remove")core.ScriptDialogOpening-=Confirm;}
            if(send.code!="sent"){answer=send.code;return;}
            ticket=null;
            await Task.Delay(560);
            var finish=await Run("settle",18);
            if(finish.code=="confirmed")await Task.Delay(800);
            else if(finish.code!="closed"){answer="uncertain";return;}
            // Only read back. Never repeat a possibly successful remote change.
            answer="uncertain";
            for(int i=0;i<2 && Alive();i++){
                await Task.Delay(i==0?900:1600);
                if(!Alive())return;
                core=await FreshReader();
                if(!Alive())return;
                var after=await Read(core,r.tab,current,to);
                if(!Alive())return;
                if(IsLogin(core.Source)){SignedOut();answer="login";return;}
                if(after==null)continue;
                Retain(r.tab,after);
                var verify=await Run("verify");
                if(verify.code!="verified")continue;
                if(r.op=="remove"){answer="ok";return;}
                if(verify.index<0||verify.index>=after.items.Length)continue;
                var saved=after.items[verify.index];
                if((await Run("open",check:saved)).code!="opened")continue;
                await Task.Delay(500);
                var readBack=await Run("inspect",20,saved);
                if(readBack.code=="draft"&&readBack.draft==r.draft){answer="ok";return;}
            }
        }
        catch(Exception){answer=attempted?"uncertain":"unavailable";}
        finally{
            if(!disposed){
                reader?.Dispose();reader=null;
                busy=false;
                if(attempted && answer!="ok" && Alive()){ticket=null;due=DateTimeOffset.Now.AddSeconds(12);}
                if(answer=="ok"&&r.tab=="calendar"&&Alive()){
                    wanted=to;
                    if(to==ThisMonth)selected=null;
                    // A change in an adjacent month can also affect today's count.
                    static bool SpansTodayMonth(Draft? d)=>d?.day is {Length:10} start&&d.endDay is {Length:10} end
                        &&string.CompareOrdinal(start[..7],ThisMonth)<=0&&string.CompareOrdinal(end[..7],ThisMonth)>=0;
                    if(to!=ThisMonth&&(SpansTodayMonth(r.draft)||old!=null&&SpansTodayMonth(previous?.snapshot.draft)))due=default;
                }
                if(Alive()){
                    Publish();
                    Reply(answer,prepared);
                }else{Publish();Reply("login");}
                DrainMonth();
            }
        }
    }
}
