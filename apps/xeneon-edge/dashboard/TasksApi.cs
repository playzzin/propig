using System.Globalization;
using System.Text.Json;
namespace XeneonDashboard;

internal sealed class TasksApi(GoogleHttp http)
{
    const string Root="https://tasks.googleapis.com/tasks/v1/";
    const string Fields="id,title,notes,status,due,completed,deleted";
    static string Tasks(string list)=>Root+"lists/"+GoogleHttp.Enc(list)+"/tasks";
    static string One(GTask t)=>Tasks(t.list)+"/"+GoogleHttp.Enc(t.id);
    static string Stamp(string day)=>day+"T00:00:00.000Z";

    static GTask Parse(JsonElement row,string list,string name){
        var due=GoogleHttp.Text(row,"due");
        DateTimeOffset? finished=DateTimeOffset.TryParse(GoogleHttp.Text(row,"completed"),CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal,out var at)?at:null;
        return new(list,GoogleHttp.Text(row,"id")??throw new InvalidDataException(),due is {Length:>=10}?due[..10]:"",
            GoogleHttp.Text(row,"title")??"",GoogleHttp.Text(row,"status")=="completed",name,GoogleHttp.Text(row,"notes")??"",finished);
    }
    public async Task<TaskSnapshot> Pull(CancellationToken soft){
        const string container=Root+"users/@me/lists";
        var primary=await http.Call(HttpMethod.Get,container+"/@default?fields=id,title",null,soft);
        string main=GoogleHttp.Text(primary,"id")??throw new InvalidDataException();
        var lists=new Dictionary<string,string>{[main]=GoogleHttp.Text(primary,"title")??"Google"};
        await http.Pages(container+"?maxResults=100&fields=nextPageToken,items(id,title)",v=>{
            if(GoogleHttp.Text(v,"id") is string id)lists[id]=GoogleHttp.Text(v,"title")??"Google";
        },soft);
        var all=new Dictionary<string,GTask>();
        // Open tasks and recent completions are separate reads, so years of history are never paged.
        var since=DateTime.UtcNow.AddDays(-31).ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
        foreach(var pair in lists)
            foreach(var part in new[]{"showCompleted=false","showCompleted=true&showHidden=true&completedMin="+GoogleHttp.Enc(Stamp(since))})
                await http.Pages(Tasks(pair.Key)+"?maxResults=100&showDeleted=false&showAssigned=true&"+part+"&fields=nextPageToken,items("+Fields+")",row=>{
                    if(row.TryGetProperty("deleted",out var deleted)&&deleted.ValueKind==JsonValueKind.True)return;
                    var t=Parse(row,pair.Key,pair.Value);
                    all[t.Uid]=t;
                },soft);
        return new(main,lists[main],all,lists);
    }
    public async Task<string> CreateList(string title,CancellationToken soft)=>
        GoogleHttp.Text(await http.Call(HttpMethod.Post,Root+"users/@me/lists?fields=id",new{title},soft),"id")??throw new InvalidDataException();
    public async Task<GTask> Create(string list,string name,string title,string notes,string day,CancellationToken soft){
        var body=new Dictionary<string,object?>{["title"]=title};
        if(notes!="")body["notes"]=notes;
        if(day!="")body["due"]=Stamp(day);
        return Parse(await http.Call(HttpMethod.Post,Tasks(list)+"?fields="+Fields,body,soft),list,name);
    }
    public async Task<GTask> Change(GTask task,CancellationToken soft,string? title=null,string? notes=null,string? day=null,bool? done=null){
        var body=new Dictionary<string,object?>();
        if(title!=null)body["title"]=title;
        if(notes!=null)body["notes"]=notes;
        if(day!=null)body["due"]=Stamp(day);
        if(done==true)body["status"]="completed";
        if(done==false){body["status"]="needsAction";body["completed"]=null;}
        var now=Parse(await http.Call(HttpMethod.Patch,One(task)+"?fields="+Fields,body,soft),task.list,task.listName);
        if(done!=null&&now.completed!=done)throw new InvalidDataException();
        return now;
    }
    public async Task Delete(string list,string id,CancellationToken soft){
        try{await http.Call(HttpMethod.Delete,Tasks(list)+"/"+GoogleHttp.Enc(id),null,soft);}
        catch(TaskLinkIssue e)when(e.Code=="gone"){}
    }
}
