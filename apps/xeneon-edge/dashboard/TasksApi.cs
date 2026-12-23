using System.Net;
using System.Text;
using System.Text.Json;
using Google.Apis.Auth.OAuth2;
namespace XeneonDashboard;

internal sealed class TasksApi(UserCredential credential):ITaskEndpoint
{
    static readonly HttpClient Client=new(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false,AutomaticDecompression=DecompressionMethods.All}){
        Timeout=TimeSpan.FromSeconds(22),MaxResponseContentBufferSize=4*1024*1024,
        BaseAddress=new Uri("https://tasks.googleapis.com/tasks/v1/")
    };
    static string Enc(string key)=>Uri.EscapeDataString(key);
    static string? V(JsonElement obj,string name)=>obj.TryGetProperty(name,out var x)&&x.ValueKind==JsonValueKind.String?x.GetString():null;
    async Task<JsonElement> Call(HttpMethod method,string target,object? data,CancellationToken ct)
    {
        using var message=new HttpRequestMessage(method,target);
        message.Headers.Authorization=new("Bearer",await credential.GetAccessTokenForRequestAsync(null,ct));
        if(data!=null)message.Content=new StringContent(JsonSerializer.Serialize(data),Encoding.UTF8,"application/json");
        using var response=await Client.SendAsync(message,ct);
        if(!response.IsSuccessStatusCode){
            if(response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized)throw new TaskLinkIssue("auth");
            if((int)response.StatusCode<500)throw new TaskLinkIssue("rejected");
            throw new HttpRequestException();
        }
        return JsonSerializer.Deserialize<JsonElement>(await response.Content.ReadAsByteArrayAsync(ct));
    }
    async Task Pages(string url,Action<JsonElement> visit,CancellationToken ct){
        var tokens=new HashSet<string>();
        string? token=null;
        do{
            var data=await Call(HttpMethod.Get,url+(token==null?"":"&pageToken="+Enc(token)),null,ct);
            if(data.TryGetProperty("items",out var rows)&&rows.ValueKind==JsonValueKind.Array)
                foreach(var row in rows.EnumerateArray())visit(row);
            token=V(data,"nextPageToken");
            if(string.IsNullOrEmpty(token))break;
            if(!tokens.Add(token)||tokens.Count>350)throw new InvalidDataException();
        }while(true);
    }
    public async Task<TaskSnapshot> Pull(CancellationToken ct){
        var lists=new Dictionary<string,string>();
        const string container="users/@me/lists";
        var primary=await Call(HttpMethod.Get,container+"/@default?fields=id,title",null,ct);
        string main=V(primary,"id")??throw new InvalidDataException();
        lists[main]=V(primary,"title")??"Google";
        await Pages(container+"?maxResults=100&fields=nextPageToken,items(id,title)",v=>{
            if(V(v,"id") is string id)lists[id]=V(v,"title")??"Google";
        },ct);
        var all=new Dictionary<string,GTask>();
        foreach(var pair in lists){
            await Pages("lists/"+Enc(pair.Key)+"/tasks?maxResults=100&showCompleted=true&showHidden=true&showDeleted=false&showAssigned=true&fields=nextPageToken,items(id,title,status,due,deleted)",row=>{
                if(row.TryGetProperty("deleted",out var deleted)&&deleted.ValueKind==JsonValueKind.True)return;
                var due=V(row,"due");string day=due is {Length:>=10}?due[..10]:"";
                string title=V(row,"title")??"";
                var id=V(row,"id")??throw new InvalidDataException();
                var t=new GTask(pair.Key,id,day,title.Length==0?"제목 없는 할 일":title,V(row,"status")=="completed",pair.Value);
                all[t.Uid]=t;
            },ct);
        }
        return new(main,lists[main],all);
    }
    public async Task<GTask> Create(string list,string name,LocalItem t,CancellationToken ct){
        var created=await Call(HttpMethod.Post,"lists/"+Enc(list)+"/tasks?fields=id,status",
            new{title=t.title,due=t.day+"T00:00:00Z"},ct);
        return new(list,V(created,"id")??throw new InvalidDataException(),t.day,t.title,V(created,"status")=="completed",name);
    }
    public async Task SetStatus(GTask task,bool done,CancellationToken ct){
        object payload=done?new{status="completed"}:new{status="needsAction",completed=(string?)null};
        var updated=await Call(HttpMethod.Patch,"lists/"+Enc(task.list)+"/tasks/"+Enc(task.id)+"?fields=id,status",payload,ct);
        if(V(updated,"status")!=(done?"completed":"needsAction"))throw new InvalidDataException();
    }
}