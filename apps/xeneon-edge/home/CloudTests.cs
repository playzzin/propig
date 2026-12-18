using System.Text.Json;
using Google.Apis.Auth.OAuth2;
using Google.Apis.Auth.OAuth2.Responses;
using XeneonDashboard;

// Drives the real Briefing on a WinForms message loop with a synthetic sign-in and FakeGoogle.
// Nothing is shown, and the installed dashboard and its files are not opened.
static class CloudTests
{
    static int passed;
    static void Expect(bool ok,string what){if(!ok)throw new Exception(what);passed++;}
    [STAThread]
    static int Main()
    {
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        int code=1;
        async void Go(){
            try{await Play();Console.WriteLine($"PASS {passed} app checks • real Briefing, synthetic sign-in, in-memory Google.");code=0;}
            catch(Exception e){Console.Error.WriteLine(e);}
            finally{Application.ExitThread();}
        }
        Go();Application.Run();return code;
    }
    static async Task Play()
    {
        await MailTests.Run(Expect);
        var root=Directory.CreateTempSubdirectory("xeneon-cloud-tests-").FullName;
        var dir=Path.Combine(root,"Briefing");
        var cloud=new FakeGoogle();GoogleHttp.Transport=cloud;
        var vault=new TaskVault(Path.Combine(dir,"GoogleTasks"));
        await vault.StoreAsync("desktop",new ClientSecrets{ClientId="check.apps.googleusercontent.com",ClientSecret="check"});
        await vault.StoreAsync("google",new TokenResponse{AccessToken="token",RefreshToken="refresh",ExpiresInSeconds=3600,IssuedUtc=DateTime.UtcNow,
            Scope="https://www.googleapis.com/auth/tasks https://www.googleapis.com/auth/calendar.events https://www.googleapis.com/auth/userinfo.email"});
        await vault.StoreAsync("identity",GoogleTasksLogin.IdentityHash("person@example.test"));
        Expect(!Directory.EnumerateFiles(Path.Combine(dir,"GoogleTasks")).Any(f=>File.ReadAllText(f).Contains("refresh")),"sign-in is encrypted");
        JsonElement view=default;var receipts=new Dictionary<string,string?>();
        int mailReads=0;
        Task<MailSnapshot> FakeMail(string folder,string account,CancellationToken stop){
            mailReads++;
            if(mailReads>1)throw new UnauthorizedAccessException();
            return Task.FromResult(new MailSnapshot("person@example.test",42,
                [new("1234abcd","Fixture","Test subject",null,true)],[],DateTimeOffset.Now));
        }
        var letters=new List<JsonElement>();
        var slow=new TaskCompletionSource<MailContent>();
        int opened=0;
        Task<MailContent> FakeBody(string folder,string account,string id,CancellationToken stop){
            Expect(id=="1234abcd"&&account==GoogleTasksLogin.IdentityHash("person@example.test"),"open current mailbox item");
            return ++opened==1?Task.FromResult(new MailContent("Private fixture",[])):slow.Task;
        }
        using var home=new Briefing(root,json=>{
            var d=JsonSerializer.Deserialize<JsonElement>(json);
            if(d.GetProperty("type").GetString()=="letter"){letters.Add(d);return;}
            if(d.GetProperty("type").GetString()!="brief")return;
            view=d;if(d.GetProperty("receipt").GetString() is string r)receipts[r]=d.GetProperty("refusal").GetString();
        }){ReadMail=FakeMail,ReadBody=FakeBody,
            ReadFiles=(_,_,_)=>Task.FromResult<MailHeader[]>([new("9876ffab","Test","Test file",null,false)])};
        async Task Until(Func<bool> done,string what,int seconds=12){
            var end=DateTime.UtcNow.AddSeconds(seconds);
            while(!done()){if(DateTime.UtcNow>end)throw new Exception("timeout: "+what);await Task.Delay(20);}
            passed++;
        }
        JsonElement Todo()=>view.GetProperty("todo");
        string State()=>view.GetProperty("state").GetString()!;
        JsonElement[] Items()=>view.GetProperty("board").GetProperty("items").EnumerateArray().ToArray();
        int n=0;
        string Plan(object change){var id="p"+ ++n;var o=JsonSerializer.SerializeToNode(change)!.AsObject();o["revision"]=view.GetProperty("board").GetProperty("revision").GetInt32();home.UpdatePlanner("plan:"+id+":"+o.ToJsonString());return id;}
        string List(object change,string channel="list"){var id="q"+ ++n;var o=JsonSerializer.SerializeToNode(change)!.AsObject();o["request"]=id;home.DayMessage(channel+":"+o.ToJsonString());return id;}
        var today=DateTime.Now.ToString("yyyy-MM-dd");

        cloud.Add("내 할 일","구글 할 일",due:today);
        home.Activate(true);
        await Until(()=>view.ValueKind==JsonValueKind.Object&&Todo().GetProperty("items").GetArrayLength()==1&&State()=="idle","first automatic sync");
        Expect(Todo().GetProperty("signed").GetBoolean()&&Todo().GetProperty("link").GetString()=="linked"&&cloud.Lists.Count==3,"signed in without a browser");

        JsonElement Mail()=>view.GetProperty("mail");
        home.Activate(false);home.Activate(true);
        Expect(Mail().GetProperty("count").GetInt32()==42&&Mail().GetProperty("recent").ValueKind==JsonValueKind.Null,"count only on home");
        home.MailMessage("mail:show");
        Expect(Mail().GetProperty("recent").GetArrayLength()==1&&!view.GetRawText().Contains("person@example.test"),"headers on request only");
        Expect(Mail().GetProperty("files").ValueKind==JsonValueKind.Null,"no automatic attachment search");
        home.MailMessage("mail:files");
        Expect(Mail().GetProperty("files").GetArrayLength()==1&&Mail().GetProperty("recent").GetArrayLength()==1,"separate inbox and file results");
        home.MailMessage("mail:body:g:first:deadbeef");
        Expect(opened==0&&letters.Single().GetProperty("code").GetString()=="changed","block missing header");
        home.MailMessage("mail:body:g:second:1234abcd");
        Expect(letters.Count==2&&letters[1].GetProperty("request").GetString()=="second"&&
            letters[1].GetProperty("body").GetString()=="Private fixture","body delivered separately");
        Expect(!view.GetRawText().Contains("Private fixture")&&!JsonSerializer.Serialize(home.Status).Contains("Private fixture"),"body stays out of snapshots");
        home.MailMessage("mail:body:g:third:1234abcd");home.MailMessage("mail:cancel");
        slow.SetResult(new("Too late",[]));await Task.Yield();
        Expect(letters.Count==2&&opened==2,"suppress cancelled reply");
        home.MailMessage("mail:hide");home.MailMessage("mail:refresh");
        home.MailMessage("mail:body:g:hidden:1234abcd");
        Expect(opened==2&&letters.Count==2,"hidden mailbox cannot open messages");
        Expect(mailReads==1&&!JsonSerializer.Serialize(home.Status).Contains("Test subject"),"no hidden refresh or mail on disk status");
        home.MailMessage("mail:show");home.MailMessage("mail:refresh");
        Expect(mailReads==2&&Mail().GetProperty("state").GetString()=="link"&&Mail().GetProperty("count").ValueKind==JsonValueKind.Null,"clear stale inbox on permission failure");
        home.MailMessage("mail:hide");

        var note=Plan(new{op="put",id="",item=new{kind="note",title="자동 전송"}});
        Expect(receipts[note]==null&&Todo().GetProperty("waiting").GetInt32()==1,"saved at once, then waiting");
        await Until(()=>cloud.In(PlannerSync.NoteTitle).Any(t=>t.title=="자동 전송")&&Todo().GetProperty("waiting").GetInt32()==0,"sent a few seconds later");

        // Touch input while a slow exchange is running.
        cloud.Delay=120;cloud.In(PlannerSync.NoteTitle).Single().notes="폰 추가";
        home.DayMessage("calendar-sync");
        await Until(()=>Todo().GetProperty("link").GetString()=="exchanging","manual sync started");
        await Task.Delay(400);
        var during=Plan(new{op="put",id="",item=new{kind="habit",title="동기화 중 습관",days="1111111",on=true}});
        var task=List(new{action="add",day=today,title="동기화 중 할 일"});
        await Until(()=>receipts.ContainsKey(during)&&receipts.ContainsKey(task),"queued edits are answered",4);
        Expect(receipts[during]==null&&receipts[task]==null,"queued edits are saved");
        home.Activate(false); // Leaving page 1 must not stop the exchange.
        await Until(()=>cloud.In(PlannerSync.HabitTitle).Count==1&&cloud.In("내 할 일").Count==2,"both reach Google in the background",20);
        cloud.Delay=0;home.Activate(true);
        await Until(()=>Todo().GetProperty("waiting").GetInt32()==0&&State()=="idle"&&Items().Any(i=>i.GetProperty("title").GetString()=="자동 전송\n폰 추가"),"phone edit arrives too");

        // An edit that arrives during the very last write must not wait for the next five-minute round.
        var ui=SynchronizationContext.Current!;
        var daily=Items().Single(i=>i.GetProperty("kind").GetString()=="habit").GetProperty("id").GetString();
        cloud.Seen=m=>{if(m.Method!=HttpMethod.Patch)return;cloud.Seen=null;ui.Send(_=>Plan(new{op="put",id="",item=new{kind="note",title="마지막 전송 중 메모"}}),null);};
        Plan(new{op="mark",id=daily,day=today,on=true});
        await Until(()=>cloud.In(PlannerSync.HabitTitle).Single().done!=null&&cloud.In(PlannerSync.NoteTitle).Any(t=>t.title=="마지막 전송 중 메모"),"late edit follows at once");
        await Until(()=>Todo().GetProperty("waiting").GetInt32()==0,"and is recorded");

        var at=DateTime.Today.AddDays(1).ToString("yyyy-MM-dd");
        Plan(new{op="put",id="",item=new{kind="event",title="점심",day=at,time="12:00",lead=10}});
        await Until(()=>cloud.Events.Count==1&&view.GetProperty("calendar").GetProperty("events").EnumerateArray().Any(e=>e.GetProperty("title").GetString()=="점심"),"event sent");
        JsonElement Lunch()=>view.GetProperty("calendar").GetProperty("events").EnumerateArray().Single(e=>!e.GetProperty("holiday").GetBoolean());
        var key=Lunch().GetProperty("key").GetString();
        var move=List(new{action="put",key,title="늦은 점심",time="13:30",lead=30},"gcal");
        await Until(()=>receipts.ContainsKey(move),"event change answered");
        Expect(receipts[move]==null&&Lunch().GetProperty("start").GetString()==at+"T13:30:00+09:00"&&Lunch().GetProperty("end").GetString()==at+"T14:30:00+09:00","event moved");
        var alarm=Items().Single(i=>i.GetProperty("kind").GetString()=="reminder");
        Expect(alarm.GetProperty("lead").GetInt32()==30&&alarm.GetProperty("link").GetString()==Lunch().GetProperty("key").GetString(),"alarm moved with it");
        var bad=List(new{action="put",key=Lunch().GetProperty("key").GetString(),title="",time="13:30",lead=30},"gcal");
        await Until(()=>receipts.ContainsKey(bad),"invalid change answered");Expect(receipts[bad]!=null,"invalid change refused");

        cloud.Offline=true;
        var lost=List(new{action="remove",key=Lunch().GetProperty("key").GetString()},"gcal");
        await Until(()=>receipts.ContainsKey(lost),"offline answered");
        Expect(receipts[lost]!.Contains("연결")&&cloud.Events.Count==1,"offline change is refused, not pretended");
        var kept=List(new{action="add",day=today,title="오프라인 할 일"});
        Expect(receipts[kept]==null,"tasks can be added offline");
        await Until(()=>State()=="offline"&&Todo().GetProperty("signed").GetBoolean(),"offline is shown");
        cloud.Offline=false;home.DayMessage("calendar-sync");
        await Until(()=>State()=="done"&&cloud.In("내 할 일").Any(t=>t.title=="오프라인 할 일"),"sent after reconnecting");
        var drop=List(new{action="remove",key=Lunch().GetProperty("key").GetString()},"gcal");
        await Until(()=>receipts.ContainsKey(drop),"deletion answered");
        Expect(receipts[drop]==null&&cloud.Events.Count==0&&!Items().Any(i=>i.GetProperty("kind").GetString()=="reminder"),"event and alarm deleted");

        cloud.NoAuth=true;home.DayMessage("calendar-sync");
        await Until(()=>State()=="partial"&&Todo().GetProperty("link").GetString()=="auth"&&!Todo().GetProperty("signed").GetBoolean(),"expired sign-in is shown");
        int reads=cloud.Reads;Plan(new{op="put",id="",item=new{kind="note",title="만료 뒤 메모"}});
        await Task.Delay(4500);
        Expect(cloud.Reads==reads&&Items().Any(i=>i.GetProperty("title").GetString()=="만료 뒤 메모"),"no retries while signed out, and edits stay here");
        Expect(File.Exists(Path.Combine(dir,"planner-v1.json"))&&File.ReadAllText(Path.Combine(dir,"calendar.json")).Contains("-12-25"),"local copies remain");

        // Closing the dashboard in the middle of an exchange keeps the queued edit and stops cleanly.
        home.Dispose();cloud.NoAuth=false;cloud.Delay=150;
        using(var again=new Briefing(root,json=>view=JsonSerializer.Deserialize<JsonElement>(json) is var d&&d.GetProperty("type").GetString()=="brief"?d:view)){
            int before=cloud.Reads;again.Activate(true);
            await Until(()=>cloud.Reads>before,"second start syncs by itself");
            again.UpdatePlanner("plan:last:"+JsonSerializer.Serialize(new{op="put",id="",revision=view.GetProperty("board").GetProperty("revision").GetInt32(),item=new{kind="note",title="닫기 직전"}}));
        }
        await Task.Delay(900);
        Expect(new HomeBoard(dir).Data.items.Any(i=>i.title=="닫기 직전"),"an edit made just before closing is saved");
        Directory.Delete(root,true);
    }
}
