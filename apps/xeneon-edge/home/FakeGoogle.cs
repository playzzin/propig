using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Web;

// In-memory Google Tasks and Calendar behind the real HTTP client. No sockets and no account.
sealed class FakeGoogle:HttpMessageHandler
{
    public sealed class Item{public string id="",title="",notes="",due="";public DateTimeOffset? done;}
    public readonly Dictionary<string,(string title,List<Item> items)> Lists=new(){["main"]=("내 할 일",new())};
    public readonly Dictionary<string,JsonObject> Events=new();
    public readonly HashSet<string> DeletedEvents=new();
    public DateTimeOffset Now=DateTimeOffset.Now;
    public int Writes,Reads,next;
    public bool Offline,CalendarOff,NoAuth;
    public int Delay;
    public Func<HttpRequestMessage,bool>? LoseReply,Reject;
    public Action<HttpRequestMessage>? Seen;
    public List<Item> In(string title)=>Lists.Values.Single(l=>l.title==title).items;
    public Item Add(string list,string title,string notes="",string due=""){var x=new Item{id="t"+ ++next,title=title,notes=notes,due=due};In(list).Insert(0,x);return x;}
    public void AddEvent(string id,string title,string start,string end,Action<JsonObject>? more=null){
        var e=new JsonObject{["id"]=id,["summary"]=title,["status"]="confirmed",["organizer"]=new JsonObject{["self"]=true},
            ["start"]=new JsonObject{[start.Length>10?"dateTime":"date"]=start},["end"]=new JsonObject{[end.Length>10?"dateTime":"date"]=end}};
        more?.Invoke(e);Events[id]=e;
    }
    static HttpResponseMessage Reply(HttpStatusCode code,JsonNode? body=null)=>new(code){Content=new StringContent(body?.ToJsonString()??"",Encoding.UTF8,"application/json")};
    static HttpResponseMessage Fail(HttpStatusCode code,string reason)=>Reply(code,new JsonObject{["error"]=new JsonObject{["errors"]=new JsonArray(new JsonObject{["reason"]=reason})}});
    JsonObject Json(Item t){
        var o=new JsonObject{["id"]=t.id,["title"]=t.title,["status"]=t.done==null?"needsAction":"completed"};
        if(t.notes!="")o["notes"]=t.notes;
        if(t.due!="")o["due"]=t.due+"T00:00:00.000Z";
        if(t.done is {} d)o["completed"]=d.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ");
        return o;
    }
    static JsonObject Page(JsonNode[] rows,string? token,int size){
        int from=int.Parse(token??"0");
        var o=new JsonObject{["items"]=new JsonArray(rows.Skip(from).Take(size).ToArray())};
        if(from+size<rows.Length)o["nextPageToken"]=(from+size).ToString();
        return o;
    }
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage m,CancellationToken ct)
    {
        await Task.Delay(Delay,ct);Seen?.Invoke(m);ct.ThrowIfCancellationRequested();
        if(Offline)throw new HttpRequestException("offline");
        if(NoAuth||m.Headers.Authorization?.Parameter!="token")return Fail(HttpStatusCode.Unauthorized,"authError");
        bool read=m.Method==HttpMethod.Get;
        if(read)Reads++;
        if(!read&&Reject?.Invoke(m)==true)return Fail(HttpStatusCode.BadRequest,"invalid");
        var body=m.Content==null?new JsonObject():JsonNode.Parse(await m.Content.ReadAsStringAsync(ct))!.AsObject();
        if(!read)Writes++;
        bool lose=!read&&LoseReply?.Invoke(m)==true;
        var answer=m.RequestUri!.Host=="tasks.googleapis.com"?Tasks(m,body):Calendar(m,body);
        if(lose)throw new HttpRequestException("reply lost");
        return answer;
    }
    HttpResponseMessage Tasks(HttpRequestMessage m,JsonObject body)
    {
        var path=m.RequestUri!.AbsolutePath["/tasks/v1/".Length..].Split('/').Select(Uri.UnescapeDataString).ToArray();
        var q=HttpUtility.ParseQueryString(m.RequestUri.Query);
        if(path[0]=="users"){
            if(path.Length==4)return Reply(HttpStatusCode.OK,new JsonObject{["id"]="main",["title"]=Lists["main"].title});
            if(m.Method==HttpMethod.Post){var id="L"+ ++next;Lists[id]=(body["title"]!.GetValue<string>(),new());return Reply(HttpStatusCode.OK,new JsonObject{["id"]=id});}
            return Reply(HttpStatusCode.OK,Page(Lists.Select(l=>(JsonNode)new JsonObject{["id"]=l.Key,["title"]=l.Value.title}).ToArray(),q["pageToken"],2));
        }
        if(!Lists.TryGetValue(path[1],out var list))return Fail(HttpStatusCode.NotFound,"notFound");
        if(path.Length==3&&m.Method==HttpMethod.Get){
            // The stricter reading of the API: a completion bound excludes open tasks.
            DateTimeOffset? since=q["completedMin"] is string s?DateTimeOffset.Parse(s):null;
            var rows=list.items.Where(t=>since!=null?t.done>=since:q["showCompleted"]!="false"||t.done==null);
            return Reply(HttpStatusCode.OK,Page(rows.Select(t=>(JsonNode)Json(t)).ToArray(),q["pageToken"],2));
        }
        Item t;
        if(m.Method==HttpMethod.Post){t=new Item{id="t"+ ++next};list.items.Insert(0,t);}
        else if(list.items.Find(x=>x.id==path[3]) is {} known)t=known;
        else return Fail(HttpStatusCode.NotFound,"notFound");
        if(m.Method==HttpMethod.Delete){list.items.Remove(t);return Reply(HttpStatusCode.NoContent);}
        if(body.TryGetPropertyValue("title",out var v)){if(v!.GetValue<string>().Length>1024)throw new Exception("title too long");t.title=v.GetValue<string>();}
        if(body.TryGetPropertyValue("notes",out v)){if(v!.GetValue<string>().Length>8192)throw new Exception("notes too long");t.notes=v.GetValue<string>();}
        if(body.TryGetPropertyValue("due",out v))t.due=v!.GetValue<string>()[..10];
        if(body.TryGetPropertyValue("status",out v))t.done=v!.GetValue<string>()=="completed"?t.done??Now:null;
        return Reply(HttpStatusCode.OK,Json(t));
    }
    static string Seoul(JsonNode side)=>side["dateTime"] is {} at?at.GetValue<string>() is var s&&s.Length==19?s+"+09:00":s:side["date"]!.GetValue<string>();
    HttpResponseMessage Calendar(HttpRequestMessage m,JsonObject body)
    {
        if(CalendarOff)return Fail(HttpStatusCode.Forbidden,"accessNotConfigured");
        var path=m.RequestUri!.AbsolutePath["/calendar/v3/calendars/".Length..].Split('/').Select(Uri.UnescapeDataString).ToArray();
        var q=HttpUtility.ParseQueryString(m.RequestUri.Query);
        if(m.Method==HttpMethod.Get){
            var rows=path[0]=="primary"?Events.Values.Select(e=>{
                var copy=e.DeepClone().AsObject();
                foreach(var side in new[]{"start","end"})if(copy[side]!["dateTime"]!=null)copy[side]=new JsonObject{["dateTime"]=Seoul(copy[side]!)};
                return (JsonNode)copy;
            }).ToArray():new JsonNode[]{new JsonObject{["id"]="xmas",["summary"]="성탄절",["start"]=new JsonObject{["date"]=Now.Year+"-12-25"},["end"]=new JsonObject{["date"]=Now.Year+"-12-26"}}};
            return Reply(HttpStatusCode.OK,Page(rows,q["pageToken"],2));
        }
        if(m.Method==HttpMethod.Post){
            var id=body["id"]!.GetValue<string>();
            if(id.Any(c=>c is not(>='a' and <='v' or >='0' and <='9')))throw new Exception("bad event id");
            if(Events.ContainsKey(id)||DeletedEvents.Contains(id))return Fail(HttpStatusCode.Conflict,"duplicate");
            body["status"]="confirmed";body["organizer"]=new JsonObject{["self"]=true};Events[id]=body;
            return Reply(HttpStatusCode.OK,new JsonObject{["id"]=id});
        }
        if(!Events.TryGetValue(path[2],out var item))return Fail(HttpStatusCode.NotFound,"notFound");
        if(m.Method==HttpMethod.Delete){Events.Remove(path[2]);DeletedEvents.Add(path[2]);return Reply(HttpStatusCode.NoContent);}
        foreach(var p in body.ToArray())item[p.Key]=p.Value!.DeepClone();
        return Reply(HttpStatusCode.OK,new JsonObject{["id"]=path[2]});
    }
}
