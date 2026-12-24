using System.Globalization;
using System.Security.Cryptography;
using System.Text;
namespace XeneonDashboard;

internal sealed record GTask(string list,string id,string day,string title,bool completed,string listName,string notes="",DateTimeOffset? finished=null)
{
    public string Uid=>list+"/"+id;
    public string Key=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Uid)))[..32];
}
internal sealed record TaskSnapshot(string primary,string primaryName,Dictionary<string,GTask> all,Dictionary<string,string> lists);
internal sealed record LocalItem(string day,string key,string title,string? list=null,string? id=null,
    string? provider=null,bool dirty=true,string[]? seen=null,DateTimeOffset? attempted=null,bool renamed=false,bool gone=false);
internal sealed record TaskFile(List<LocalItem> items,HashSet<string> done,string? account=null,DateTimeOffset? lastSync=null)
{
    public bool Checked(LocalItem x)=>done.Contains(x.day+"/"+x.key);
    public TaskFile Copy()=>new(new(items),new(done),account,lastSync);
}
internal static class TaskMerge
{
    static string Remote(LocalItem item)=>item.list+"/"+item.id;
    static LocalItem Imported(GTask x,string? key=null)=>new(x.day,key??x.Key,x.title.Trim().Length==0?"제목 없는 할 일":x.title,x.list,x.id,x.listName,false);
    // Returns the first problem that did not stop the exchange. `reserved` lists belong to notes and habits.
    public static async Task<string?> Run(TasksApi api,TaskSnapshot data,string identity,TaskFile last,IReadOnlySet<string> reserved,Action<TaskFile> save,DateTime now,CancellationToken soft){
        if(last.account!=null&&identity!=last.account)throw new TaskLinkIssue("account");
        var today=now.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
        var all=data.all.Where(p=>!reserved.Contains(p.Value.list)).ToDictionary();
        var state=last.Copy() with{account=identity};
        string? issue=null;
        void Commit(){save(state.Copy());}
        // Match the returned Google ID on all later syncs. A failed insert reply is reconciled
        // against the pre-insert set before another POST can be sent.
        for(int i=0;i<state.items.Count;i++){
            soft.ThrowIfCancellationRequested();
            var row=state.items[i];bool desired=state.Checked(row);
            if(row.gone){
                if(row.id!=null)await api.Delete(row.list!,row.id,soft);
                all.Remove(Remote(row));
                state.items.RemoveAt(i--);state.done.Remove(row.day+"/"+row.key);Commit();
                continue;
            }
            if(row.id==null){
                var matches=all.Values.Where(x=>x.list==data.primary&&x.title==row.title&&x.day==row.day).ToArray();
                GTask? found=null;
                if(row.seen!=null){
                    var candidates=matches.Where(x=>!row.seen.Contains(x.id)).ToArray();
                    if(candidates.Length>1){issue??="review";continue;}
                    if(candidates.Length==1)found=candidates[0];
                    if(found==null&&row.attempted.HasValue&&DateTimeOffset.UtcNow-row.attempted.Value<TimeSpan.FromSeconds(45)){issue??="wait";continue;}
                }
                if(found==null){
                    state.items[i]=row with{seen=matches.Select(m=>m.id).ToArray(),attempted=DateTimeOffset.UtcNow};
                    Commit();
                    try{found=await api.Create(data.primary,data.primaryName,row.title,"",row.day,soft);}
                    catch(TaskLinkIssue){
                        // Google answered that nothing was created.
                        state.items[i]=row with{seen=null,attempted=null};Commit();throw;
                    }
                }
                all[found.Uid]=found;
                row=Imported(found,row.key) with{dirty=desired!=found.completed};
                state.items[i]=row;Commit();
            }
            if(!row.dirty&&!row.renamed)continue;
            if(all.TryGetValue(Remote(row),out var current)){
                string? title=row.renamed&&current.title!=row.title?row.title:null;
                bool? check=row.dirty&&current.completed!=desired?desired:null;
                if(title!=null||check!=null)
                    try{all[current.Uid]=await api.Change(current,soft,title:title,done:check);}
                    catch(TaskLinkIssue e)when(e.Code is "rejected" or "gone"){
                        // Google keeps its own version; the rebuild below shows it again.
                        if(e.Code=="gone")all.Remove(current.Uid);else issue??="rejected";
                    }
            }
            state.items[i]=row with{dirty=false,renamed=false};Commit();
        }
        // The server remains authoritative for titles, dates, removals and clean check marks.
        var keymap=state.items.Where(t=>t.id!=null).GroupBy(Remote).ToDictionary(g=>g.Key,g=>g.First().key);
        var result=new TaskFile(new(),new(),identity,DateTimeOffset.Now);
        foreach(var row in state.items.Where(t=>t.id==null)){
            result.items.Add(row);
            if(state.Checked(row))result.done.Add(row.day+"/"+row.key);
        }
        foreach(var x in all.Values){
            // Undated tasks have no day to age out by, so drop them the day after they are finished.
            if(x.day==""&&x.completed&&x.finished is {} end&&string.CompareOrdinal(end.LocalDateTime.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture),today)<0)continue;
            var local=Imported(x,keymap.GetValueOrDefault(x.Uid));
            result.items.Add(local);
            if(x.completed)result.done.Add(local.day+"/"+local.key);
        }
        save(result);
        return issue;
    }
}
