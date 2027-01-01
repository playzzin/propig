using System.Globalization;
using System.Text.Json;
using Google.Apis.Auth.OAuth2.Responses;
namespace XeneonDashboard;

// Keeps tasks, events, notes and habits equal to the linked Google account. Runs on the UI thread;
// `merging` is the only period in which local data may not be edited, so edits wait their turn.
sealed partial class Briefing
{
    PlannerSync planner=null!;
    bool signedIn,merging,edited;
    int misses;
    DateTimeOffset nextSync=DateTimeOffset.MinValue;
    CancellationTokenSource? soft,browser;
    readonly Queue<Action> waiting=new();
    readonly System.Windows.Forms.Timer cloud=new(){Interval=1000};
    void StartCloud()
    {
        cloud.Tick+=async(_,_)=>{
            if(disposed||!signedIn||merging||SyncState=="busy"||DateTimeOffset.UtcNow<nextSync)return;
            nextSync=DateTimeOffset.MaxValue;
            Settle(await Attempt(stop.Token),false);
            Publish();
        };
        cloud.Start();
    }
    void StopCloud(){cloud.Stop();cloud.Dispose();}
    void Soon(int seconds=3){edited=true;if(signedIn)nextSync=DateTimeOffset.UtcNow.AddSeconds(seconds);}
    // Reads are dropped and a started write is finished before the edit is applied.
    bool Later(Action edit)
    {
        if(!merging)return false;
        waiting.Enqueue(edit);soft?.Cancel();return true;
    }
    void Release()
    {
        merging=false;soft=null;
        while(!merging&&waiting.TryDequeue(out var edit))edit();
    }
    GoogleHttp Channel(Google.Apis.Auth.OAuth2.UserCredential user,CancellationToken hard)=>
        new(ct=>user.GetAccessTokenForRequestAsync(null,ct),hard);
    void UseCalendar(JsonElement value)
    {
        calendar=value;lastCalendar=File.GetLastWriteTimeUtc(Path.Combine(dir,"calendar.json"));CalendarChanged();
    }
    async Task<string?> Exchange(CancellationToken hard)
    {
        merging=true;edited=false;
        using var edits=new CancellationTokenSource();soft=edits;
        try{
            if(await new GoogleTasksLogin(dir).Resume() is not {} session)return "auth";
            if(todo.account!=null&&todo.account!=session.identity)return "account";
            string plan=Path.Combine(dir,"planner-v1.json"),first=Path.Combine(dir,"planner-v1.before-google.json");
            if(File.Exists(plan)&&!File.Exists(first))File.Copy(plan,first);
            var http=Channel(session.user,hard);
            string? issue=null;
            try{UseCalendar(await planner.Calendar(new CalendarApi(http),dir,calendar,edits.Token));}
            catch(TaskLinkIssue e)when(e.Code!="auth"){issue=e.Code;}
            var api=new TasksApi(http);
            var data=await api.Pull(edits.Token);
            if(BadFile)issue??="storage";
            else issue=await TaskMerge.Run(api,data,session.identity,todo,planner.Reserved(data),SaveList,DateTime.Now,edits.Token)??issue;
            return await planner.Run(api,data,DateTime.Now,edits.Token)??issue;
        }finally{Release();}
    }
    async Task<string?> Attempt(CancellationToken hard)
    {
        try{return await Exchange(hard);}
        catch(TaskLinkIssue e){return e.Code;}
        catch(TokenResponseException e){return e.Error?.Error=="invalid_grant"?"auth":e.StatusCode is {} code&&(int)code<500?"client":"offline";}
        catch(OperationCanceledException){return hard.IsCancellationRequested?"timeout":"again";}
        catch(HttpRequestException){return "offline";}
        catch(Exception){return "retry";}
    }
    void Settle(string? result,bool manual)
    {
        if(result is "auth" or "scope" or "account" or "client")signedIn=false;
        bool later=result is "offline" or "busy" or "timeout" or "retry";
        misses=later?misses+1:0;
        nextSync=DateTimeOffset.UtcNow.AddSeconds(result switch{"again"=>3,"wait"=>50,_ when edited&&!later=>3,_=>later?Math.Min(300,30<<Math.Min(misses,4)):300});
        TaskState=result is null or "again" or "wait"||later?"linked":result;
        SyncState=result is null?manual?"done":"idle":result is "again" or "wait"?"idle":later?"offline":"partial";
    }
    async void ManualSync(string action){
        if(action=="tasks:cancel"){browser?.Cancel();return;}
        // Posted, so that the interrupted exchange can report its own state first.
        if(Later(()=>SynchronizationContext.Current?.Post(_=>ManualSync(action),null)))return;
        if(SyncState=="busy"||!enabled||disposed)return;
        SyncState="busy";Publish();
        try{
            await Task.Yield();if(disposed)return;
            var login=new GoogleTasksLogin(dir);
            if(action=="tasks:select"){
                string? client=GoogleTasksLogin.PickClient();
                if(string.IsNullOrEmpty(client)){SyncState="idle";return;}
                try{await login.SetClient(client);hasDesktopClient=true;}
                catch{TaskState="client";SyncState="partial";return;}
            }
            if(!hasDesktopClient){
                UseCalendar(await CalendarReader.Read(dir,stop.Token));
                TaskState="setup";SyncState="calendar";return;
            }
            using var limit=CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
            limit.CancelAfter(TimeSpan.FromMinutes(4));
            if(action!="calendar-sync"||!signedIn){
                browser=limit;TaskState="authorizing";Publish();
                string? problem=null;
                try{await login.Authorize(todo.account,limit.Token);signedIn=true;}
                catch(TaskLinkIssue e){problem=e.Code;}
                catch(TokenResponseException){problem="auth";}
                catch(OperationCanceledException){problem="timeout";}
                catch(Exception){problem="retry";}
                finally{browser=null;}
                if(problem!=null){TaskState=problem;SyncState="partial";return;}
            }
            TaskState="exchanging";Publish();
            Settle(await Attempt(limit.Token),true);
        }catch(FileNotFoundException){SyncState="app";}
        catch(UnauthorizedAccessException){SyncState="login";}
        catch(Exception){SyncState="failed";}
        finally{Publish();}
    }
    // Changes an existing Google event at once, because only Google holds it.
    async void EventEdit(string raw)
    {
        if(Later(()=>EventEdit(raw)))return;
        merging=true;
        string? request=null,problem=null;
        try{
            using var doc=JsonDocument.Parse(raw,new JsonDocumentOptions{MaxDepth=3});
            var m=doc.RootElement;
            request=m.GetProperty("request").GetString();
            string? key=m.GetProperty("key").GetString(),action=m.GetProperty("action").GetString();
            var item=CalendarFile.Events(calendar).Find(e=>e.key==key&&e.edit)??throw new TaskLinkIssue("gone");
            if(!signedIn||await new GoogleTasksLogin(dir).Resume() is not {} session)throw new TaskLinkIssue("auth");
            using var limit=CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
            limit.CancelAfter(TimeSpan.FromSeconds(20));
            var api=new CalendarApi(Channel(session.user,limit.Token));
            if(action=="remove"){
                await api.Delete(item.id!,limit.Token);planner.Relink(item.key,null,-1);
            }else if(action=="put"){
                string title=(m.GetProperty("title").GetString()??"").Trim(),time=m.GetProperty("time").GetString()??"";
                int lead=m.GetProperty("lead").GetInt32();
                DateTime from=DateTimeOffset.Parse(item.start,CultureInfo.InvariantCulture).DateTime,to=DateTimeOffset.Parse(item.end,CultureInfo.InvariantCulture).DateTime;
                var day=from.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
                var start=PlannerSync.Start(day,time);
                if(!HomeBoard.Accepts(new(item.id!.Length==32&&item.id.All(Uri.IsHexDigit)?item.id:new('0',32),"event",title,day,time,lead:lead)))throw new InvalidDataException();
                if(title!=item.title||start!=from)await api.Change(item.id,title,start,start+(to-from),limit.Token);
                planner.Relink(item.key,start==from?item.key:PlannerSync.Key(item.id,day,time),lead);
            }else throw new InvalidDataException();
            try{UseCalendar(await api.Read(dir,calendar,limit.Token));}
            catch(Exception e)when(e is TaskLinkIssue or HttpRequestException or OperationCanceledException or IOException){Soon();}
        }catch(TaskLinkIssue e){
            problem=e.Code switch{"gone"=>"Google에서 이미 바뀐 일정이에요. 동기화 후 다시 확인해 주세요.","auth"=>"Google에 다시 연결해 주세요.",_=>"Google이 이 변경을 받지 않았어요."};
            Soon();
        }catch(Exception e)when(e is HttpRequestException or OperationCanceledException or TokenResponseException){problem="Google에 연결하지 못했어요. 잠시 후 다시 시도해 주세요.";}
        catch(Exception){problem="일정을 바꾸지 못했어요. 입력한 내용을 확인해 주세요.";}
        finally{receipt=request;refusal=problem;Publish();receipt=null;refusal=null;Release();}
    }
}
