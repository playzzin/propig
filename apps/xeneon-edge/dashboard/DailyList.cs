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
        items=todo.items.Select(i=>new{i.day,i.key,i.title,external=i.id!=null,i.dirty,i.provider,attempt=i.seen!=null}),
        todo.done,todo.lastSync,link=TaskState,hasClient=hasDesktopClient,bad=BadFile
    };
    void ReadTodo(){
        try{
            var login=new GoogleTasksLogin(dir);
            hasDesktopClient=login.HasClient().GetAwaiter().GetResult();
        }catch{TaskState="client";}
        if(hasDesktopClient)TaskState="ready";
        if(!File.Exists(TaskPath))return;
        try{
            var saved=JsonSerializer.Deserialize<TaskFile>(File.ReadAllText(TaskPath),input);
            if(saved?.items==null||saved.done==null||saved.items.Any(i=>i==null||i.day==null||i.key==null||i.title==null))throw new InvalidDataException();
            todo=saved;
            if(hasDesktopClient&&todo.lastSync!=null)TaskState="linked";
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
        var step=page switch{"tasks:project"=>"overview","tasks:audience"=>"audience","tasks:client"=>"clients",_=>""};
        if(step!="")Process.Start(new ProcessStartInfo("https://console.cloud.google.com/auth/"+step+"?project="+GoogleTasksLogin.Project){UseShellExecute=true});
    }
    async void ManualSync(string action){
        if(SyncState=="busy"||!enabled||disposed)return;
        string initial=TaskState;
        SyncState="busy";Publish();
        try{
            await Task.Yield();if(disposed)return;
            var login=new GoogleTasksLogin(dir);
            if(action=="tasks:select"){
                string? client=GoogleTasksLogin.PickClient();
                if(string.IsNullOrEmpty(client)){SyncState="idle";return;}
                try{await login.SetClient(client);hasDesktopClient=true;}
                catch{TaskState="client";SyncState="idle";return;}
            }
            var result=await CalendarReader.Read(dir,stop.Token);
            if(disposed)return;
            calendar=result;CalendarChanged();lastCalendar=File.GetLastWriteTimeUtc(Path.Combine(dir,"calendar.json"));
            if(BadFile){TaskState="storage";SyncState="partial";return;}
            if(!hasDesktopClient){TaskState="setup";SyncState="calendar";return;}
            var email=CalendarReader.Account;
            if(string.IsNullOrWhiteSpace(email)){TaskState="identity";SyncState="partial";return;}
            var who=GoogleTasksLogin.IdentityHash(email);
            if(todo.account!=null&&todo.account!=who){TaskState="account";SyncState="partial";return;}
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
            timeout.CancelAfter(TimeSpan.FromMinutes(4));
            try{
                TaskState="authorizing";Publish();
                var credential=await login.Authorize(email,action=="tasks:login"||initial=="account"||initial=="auth",timeout.Token);
                TaskState="exchanging";Publish();
                await TaskMerge.Run(new TasksApi(credential),who,todo,SaveList,timeout.Token);
                TaskState="linked";SyncState="done";
            }catch(TaskLinkIssue e){TaskState=e.Code;SyncState="partial";}
            catch(Google.Apis.Auth.OAuth2.Responses.TokenResponseException){TaskState="auth";SyncState="partial";}
            catch(OperationCanceledException){TaskState="timeout";SyncState="partial";}
            catch(Exception){TaskState="retry";SyncState="partial";}
        }catch(FileNotFoundException){SyncState="app";}
        catch(UnauthorizedAccessException){SyncState="login";}
        catch(Exception){SyncState="failed";}
        finally{Publish();}
    }
    public void DayMessage(string text)
    {
        if(!enabled||disposed)return;
        if(text is "tasks:project" or "tasks:audience" or "tasks:client"){
            try{ShowGuide(text);}catch{Feedback("Google Cloud 콘솔을 열지 못했습니다.");}return;
        }
        if(text is "calendar-sync" or "tasks:select" or "tasks:login"){ManualSync(text);return;}
        if(!text.StartsWith("list:")||text.Length>650)return;
        if(BadFile){Feedback("할 일 파일을 읽지 못했습니다.");return;}
        if(SyncState=="busy"){Feedback("동기화가 끝나면 다시 시도해 주세요.");return;}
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
                }else if(action=="rename"&&item.id==null&&item.seen==null){
                    var title=(m.GetProperty("title").GetString()??"").Trim();
                    if(title.Length is 0 or >100||title.Any(char.IsControl))throw new InvalidDataException();
                    next.items[idx]=item with{title=title};
                }else if(action=="remove"&&item.id==null&&item.seen==null){next.items.RemoveAt(idx);next.done.Remove(id);}
                else throw new InvalidDataException();
            }
            SaveList(next);Publish();receipt=null;
        }catch{refusal="할 일을 저장하지 못했습니다. 다시 시도해 주세요.";Publish();refusal=null;receipt=null;}
    }
}
