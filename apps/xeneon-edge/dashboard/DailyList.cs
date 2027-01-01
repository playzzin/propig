using System.Text.Json;
using System.Globalization;
using System.Diagnostics;
namespace XeneonDashboard;

sealed partial class Briefing
{
    TaskFile todo=new(new(),new());
    string SyncState="idle",TaskState="setup";
    bool BadFile,hasDesktopClient;
    string TaskPath=>Path.Combine(dir,"checklist.json");
    string? SyncStamp(){
        if(calendar is {} value&&value.TryGetProperty("retrieved",out var text)&&text.ValueKind==JsonValueKind.String)return text.GetString();
        return null;
    }
    object ListView()=>new{
        items=todo.items.Where(i=>!i.gone).Select(i=>new{i.day,i.key,i.title,external=i.id!=null,dirty=i.dirty||i.renamed,i.provider,attempt=i.id==null&&i.seen!=null}),
        todo.done,todo.lastSync,link=TaskState,signed=signedIn,hasClient=hasDesktopClient,bad=BadFile,
        waiting=todo.items.Count(i=>i.dirty||i.renamed||i.gone)+(signedIn?planner.Waiting:0)
    };
    void ReadTodo(){
        planner=new PlannerSync(board,dir);
        try{
            var login=new GoogleTasksLogin(dir);
            hasDesktopClient=login.HasClient().GetAwaiter().GetResult();
            signedIn=login.Resume().GetAwaiter().GetResult()!=null;
            if(hasDesktopClient)TaskState=signedIn?"linked":"ready";
        }catch{TaskState="client";}
        if(!File.Exists(TaskPath))return;
        try{
            var saved=JsonSerializer.Deserialize<TaskFile>(File.ReadAllText(TaskPath),input);
            if(saved?.items==null||saved.done==null||saved.items.Any(i=>i==null||i.day==null||i.key==null||i.title==null))throw new InvalidDataException();
            todo=saved;
        }catch{BadFile=true;TaskState="storage";}
    }
    void SaveList(TaskFile next){
        File.WriteAllText(TaskPath+".new",JsonSerializer.Serialize(next));
        File.Move(TaskPath+".new",TaskPath,true);todo=next;
    }
    void Feedback(string notice){
        if(!disposed&&enabled)send(JsonSerializer.Serialize(new{type="notice",notice}));
    }
    static void ShowGuide(string page){
        var step=page switch{"tasks:api"=>"flows/enableapi?apiid=tasks.googleapis.com,calendar-json.googleapis.com&","tasks:project"=>"auth/overview?",
            "tasks:audience"=>"auth/audience?","tasks:client"=>"auth/clients?",_=>""};
        if(step!="")Process.Start(new ProcessStartInfo("https://console.cloud.google.com/"+step+"project="+GoogleTasksLogin.Project){UseShellExecute=true});
    }
    public void DayMessage(string text)
    {
        if(!enabled||disposed)return;
        if(text is "tasks:api" or "tasks:project" or "tasks:audience" or "tasks:client"){
            try{ShowGuide(text);}catch{Feedback("Google Cloud 콘솔을 열지 못했습니다.");}return;
        }
        if(text is "calendar-sync" or "tasks:select" or "tasks:login" or "tasks:cancel"){ManualSync(text);return;}
        if(text.StartsWith("gcal:")&&text.Length<1600){EventEdit(text[5..]);return;}
        if(!text.StartsWith("list:")||text.Length>650)return;
        if(BadFile){Feedback("할 일 파일을 읽지 못했습니다.");return;}
        ListEdit(text);
    }
    void ListEdit(string text)
    {
        if(Later(()=>ListEdit(text)))return;
        try{
            using var doc=JsonDocument.Parse(text[5..],new JsonDocumentOptions{MaxDepth=3});
            var m=doc.RootElement;
            string? action=m.GetProperty("action").GetString(),day=m.GetProperty("day").GetString();
            if(day==null||!(day==""&&action=="check")&&!DateTime.TryParseExact(day,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out _))return;
            var next=todo.Copy();
            receipt=m.TryGetProperty("request",out var req)?req.GetString():null;
            if(action=="add"){
                string title=(m.GetProperty("title").GetString()??"").Trim();
                if(title.Length is 0 or >100||title.Any(char.IsControl))throw new InvalidDataException();
                next.items.Add(new(day,Guid.NewGuid().ToString("N"),title));
            }else{
                string? key=m.GetProperty("key").GetString();
                if(key==null||key.Length!=32||!key.All(Uri.IsHexDigit))throw new InvalidDataException();
                int idx=next.items.FindIndex(i=>i.key==key&&i.day==day);if(idx<0)throw new InvalidDataException();
                var item=next.items[idx];var id=day+"/"+key;
                if(action=="check"){
                    var on=m.GetProperty("on").GetBoolean();
                    if(on)next.done.Add(id);else next.done.Remove(id);
                    next.items[idx]=item with{dirty=true};
                }else if(action=="rename"&&(item.id!=null||item.seen==null)){
                    var title=(m.GetProperty("title").GetString()??"").Trim();
                    if(title.Length is 0 or >100||title.Any(char.IsControl))throw new InvalidDataException();
                    next.items[idx]=item with{title=title,renamed=item.id!=null};
                }else if(action=="remove"&&item.id!=null)next.items[idx]=item with{gone=true};
                else if(action=="remove"&&item.seen==null){next.items.RemoveAt(idx);next.done.Remove(id);}
                else throw new InvalidDataException();
            }
            SaveList(next);Soon();Publish();receipt=null;
        }catch{refusal="할 일을 저장하지 못했습니다. 다시 시도해 주세요.";Publish();refusal=null;receipt=null;}
    }
}
