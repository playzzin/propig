using System.Security.Cryptography;
using System.Text;
namespace XeneonDashboard;

internal sealed record GTask(string list,string id,string day,string title,bool completed,string listName)
{
    public string Uid=>list+"/"+id;
    public string Key=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Uid)))[..32];
}
internal sealed record TaskSnapshot(string primary,string primaryName,Dictionary<string,GTask> all);
internal interface ITaskEndpoint{
    Task<TaskSnapshot> Pull(CancellationToken ct);
    Task<GTask> Create(string list,string name,LocalItem t,CancellationToken ct);
    Task SetStatus(GTask task,bool done,CancellationToken ct);
}
internal sealed record LocalItem(string day,string key,string title,string? list=null,string? id=null,
    string? provider=null,bool dirty=true,string[]? seen=null,DateTimeOffset? attempted=null);
internal sealed record TaskFile(List<LocalItem> items,HashSet<string> done,string? account=null,DateTimeOffset? lastSync=null)
{
    public bool Checked(LocalItem x)=>done.Contains(x.day+"/"+x.key);
    public TaskFile Copy()=>new(new(items),new(done),account,lastSync);
}
internal static class TaskMerge
{
    static string Remote(LocalItem item)=>item.list+"/"+item.id;
    static LocalItem Imported(GTask x,string? key=null)=>new(x.day,key??x.Key,x.title,x.list,x.id,x.listName,false);
    public static async Task Run(ITaskEndpoint api,string identity,TaskFile last,Action<TaskFile> save,CancellationToken ct){
        if(last.account!=null&&identity!=last.account)throw new TaskLinkIssue("account");
        var data=await api.Pull(ct);
        var state=last.Copy() with{account=identity};
        void Commit(){save(state.Copy());}
        // Match the returned Google ID on all later syncs. A failed insert reply is reconciled
        // against the pre-insert set before another POST can be sent.
        for(int i=0;i<state.items.Count;i++){
            ct.ThrowIfCancellationRequested();
            var row=state.items[i];bool desired=state.Checked(row);
            if(row.id==null){
                var matches=data.all.Values.Where(x=>x.list==data.primary&&x.title==row.title&&x.day==row.day).ToArray();
                GTask? found=null;
                if(row.seen!=null){
                    var candidates=matches.Where(x=>!row.seen.Contains(x.id)).ToArray();
                    if(candidates.Length>1)throw new TaskLinkIssue("review");
                    if(candidates.Length==1)found=candidates[0];
                    if(found==null&&row.attempted.HasValue&&DateTimeOffset.UtcNow-row.attempted.Value<TimeSpan.FromSeconds(45))throw new TaskLinkIssue("wait");
                }
                if(found==null){
                    state.items[i]=row with{seen=matches.Select(m=>m.id).ToArray(),attempted=DateTimeOffset.UtcNow};
                    Commit();
                    try{found=await api.Create(data.primary,data.primaryName,row,ct);}
                    catch(TaskLinkIssue ex)when(ex.Code is "auth" or "rejected"){
                        state.items[i]=row with{seen=null,attempted=null};Commit();throw;
                    }
                }
                data.all[found.Uid]=found;
                row=Imported(found,row.key) with{dirty=desired!=found.completed};
                state.items[i]=row;Commit();
            }
            if(!row.dirty||!data.all.TryGetValue(Remote(row),out var current))continue;
            if(current.completed!=desired){
                await api.SetStatus(current,desired,ct);
                data.all[current.Uid]=current with{completed=desired};
            }
            state.items[i]=row with{dirty=false};Commit();
        }
        // The server remains authoritative for titles, dates, removals and clean check marks.
        var keymap=state.items.Where(t=>t.id!=null).GroupBy(Remote).ToDictionary(g=>g.Key,g=>g.First().key);
        var result=new TaskFile(new(),new(),identity,DateTimeOffset.Now);
        foreach(var x in data.all.Values){
            var local=Imported(x,keymap.GetValueOrDefault(x.Uid));
            result.items.Add(local);
            if(x.completed)result.done.Add(local.day+"/"+local.key);
        }
        save(result);
    }
}