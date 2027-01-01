using System.Text.Json;
using XeneonDashboard;

// Runs the production sync code against FakeGoogle. No network, account or user files.
int passed=0;
void Expect(bool ok,string what){if(!ok)throw new Exception(what);passed++;}
static string D(DateTime d)=>d.ToString("yyyy-MM-dd");
async Task Scene(string name,Func<Desk,Task> play)
{
    var desk=new Desk();
    try{await play(desk);}
    catch(Exception e){throw new Exception(name+": "+e.Message,e);}
    finally{Directory.Delete(desk.Folder,true);}
}

await Scene("first link",async d=>{
    d.Todo("장보기");d.Todo("끝낸 일",true);
    var note=d.Put(new{kind="note",title="첫 줄\n둘째 줄",pin=true});
    var habit=d.Put(new{kind="habit",title="물 마시기",days="1111111",on=true});
    d.Mark(habit,D(d.Now),true);
    var at=d.Now.Date.AddDays(1);
    var evt=d.Put(new{kind="event",title="치과",day=D(at),time="15:30",lead=10});
    d.Cloud.Add("내 할 일","폰에서 만든 일",due:D(d.Now));
    Expect(await d.Sync()==null,"clean result");
    Expect(d.Cloud.In("내 할 일").Select(t=>t.title).Order().SequenceEqual(new[]{"끝낸 일","장보기","폰에서 만든 일"}.Order()),"tasks sent");
    Expect(d.Cloud.In("내 할 일").Single(t=>t.title=="끝낸 일").done!=null,"check sent");
    var memo=d.Cloud.In(PlannerSync.NoteTitle).Single();
    Expect(memo.title=="첫 줄"&&memo.notes=="둘째 줄","note split into title and body");
    var daily=d.Cloud.In(PlannerSync.HabitTitle).Single();
    Expect(daily.title=="물 마시기"&&daily.done!=null&&daily.due==D(d.Now),"habit sent with its check");
    var sent=d.Cloud.Events[evt];
    Expect(sent["summary"]!.GetValue<string>()=="치과"&&sent["start"]!["dateTime"]!.GetValue<string>()==D(at)+"T15:30:00"&&sent["end"]!["dateTime"]!.GetValue<string>()==D(at)+"T16:30:00","event sent");
    var alarm=d.Board.Data.items.Single(i=>i.kind=="reminder");
    Expect(!d.Board.Data.items.Any(i=>i.kind=="event")&&alarm.lead==10&&alarm.link==d.Events().Single(e=>e.title=="치과").key,"alarm follows the Google event");
    Expect(d.Events().Single(e=>e.title=="성탄절").holiday,"holidays");
    Expect(!d.File.items.Any(i=>i.title is "첫 줄" or "물 마시기"),"notes and habits stay out of tasks");
    int writes=d.Cloud.Writes;var revision=d.Board.Data.revision;
    Expect(await d.Sync()==null&&await d.Sync(restart:true)==null&&d.Cloud.Writes==writes&&d.Board.Data.revision==revision,"a second sync changes nothing");
    Expect(d.Board.Data.items.Single(i=>i.id==note).pin,"pin kept");
});
await Scene("changes on the phone",async d=>{
    d.Todo("보고서");
    var note=d.Put(new{kind="note",title="원본"});
    var habit=d.Put(new{kind="habit",title="독서",days="1111111",on=true});
    await d.Sync();
    var memo=d.Cloud.In(PlannerSync.NoteTitle).Single();memo.title="폰에서 수정";memo.notes="본문";
    d.Cloud.In(PlannerSync.HabitTitle).Single().done=d.Cloud.Now;
    d.Cloud.In("내 할 일").Single().done=d.Cloud.Now;
    d.Cloud.Add(PlannerSync.NoteTitle,"폰 메모");
    d.Cloud.Add(PlannerSync.NoteTitle,"");
    d.Cloud.Add(PlannerSync.HabitTitle,"산책");
    d.Cloud.AddEvent("ev1","회의",D(d.Now)+"T10:00:00+09:00",D(d.Now)+"T11:00:00+09:00");
    Expect(await d.Sync()==null,"clean result");
    Expect(d.Board.Data.items.Single(i=>i.id==note).title=="폰에서 수정\n본문","note updated");
    Expect(d.Board.Data.items.Count(i=>i.kind=="note")==2&&d.Board.Data.items.Any(i=>i.title=="폰 메모"),"note imported, blank one ignored");
    Expect(d.Board.Data.checks.Contains(habit+"/"+D(d.Now)),"habit checked");
    var walk=d.Board.Data.items.Single(i=>i.title=="산책");
    Expect(walk.kind=="habit"&&walk.days=="1111111"&&d.Cloud.In(PlannerSync.HabitTitle).Single(t=>t.title=="산책").due==D(d.Now),"habit added from the phone");
    Expect(d.File.done.Count==1&&d.Events().Single(e=>e.title=="회의") is {edit:true,id:"ev1"},"task and event arrive");
    d.Cloud.In(PlannerSync.HabitTitle).Single(t=>t.title=="독서").done=null;
    d.Cloud.In(PlannerSync.NoteTitle).Single(t=>t.title=="폰에서 수정").done=d.Cloud.Now;
    d.Cloud.In(PlannerSync.HabitTitle).Single(t=>t.title=="산책").title="저녁 산책";
    await d.Sync();
    Expect(d.Board.Data.checks.Count==0,"habit unchecked");
    Expect(!d.Board.Data.items.Any(i=>i.id==note)&&d.Cloud.In(PlannerSync.NoteTitle).Any(t=>t.title=="폰에서 수정"),"ticked note leaves the display but stays in Google");
    Expect(d.Board.Data.items.Single(i=>i.id==walk.id).title=="저녁 산책","habit renamed");
});
await Scene("changes on the display",async d=>{
    d.Todo("이름 바꿀 일");d.Todo("지울 일");d.Todo("남길 일");
    var keep=d.Put(new{kind="note",title="남길 메모"});var drop=d.Put(new{kind="note",title="지울 메모"});
    var habit=d.Put(new{kind="habit",title="운동",days="1111111",on=true});
    await d.Sync();
    d.Put(new{kind="note",title="고친 메모\n더"},keep);d.Remove(drop);
    d.Mark(habit,D(d.Now),true);
    d.Edit("이름 바꿀 일",x=>x with{title="새 이름",renamed=true});d.Edit("지울 일",x=>x with{gone=true});
    Expect(d.Planner.Waiting==1,"waiting count");
    await d.Sync();
    var memo=d.Cloud.In(PlannerSync.NoteTitle).Single();
    Expect(memo.title=="고친 메모"&&memo.notes=="더","note edited and the other one deleted");
    Expect(d.Cloud.In("내 할 일").Select(t=>t.title).Order().SequenceEqual(new[]{"남길 일","새 이름"}),"task renamed and deleted");
    Expect(d.Cloud.In(PlannerSync.HabitTitle).Single().done!=null,"habit checked");
    d.Mark(habit,D(d.Now),false);d.Put(new{kind="habit",title="아침 운동",days="1111111",on=true},habit);await d.Sync();
    Expect(d.Cloud.In(PlannerSync.HabitTitle).Single() is {done:null,title:"아침 운동"},"habit unchecked and renamed");
    d.Remove(habit);await d.Sync();
    Expect(d.Cloud.In(PlannerSync.HabitTitle).Count==0&&d.Planner.Waiting==0,"habit removed");
});
await Scene("both sides edit one note",async d=>{
    var note=d.Put(new{kind="note",title="처음"});await d.Sync();
    d.Cloud.In(PlannerSync.NoteTitle).Single().title="폰 버전";
    d.Put(new{kind="note",title="제논 버전"},note);
    await d.Sync();
    var both=new[]{"제논 버전","폰 버전"};
    Expect(d.Board.Data.items.Select(i=>i.title).Order().SequenceEqual(both)&&d.Cloud.In(PlannerSync.NoteTitle).Select(t=>t.title).Order().SequenceEqual(both),"both versions survive on both sides");
    d.Cloud.In(PlannerSync.NoteTitle).RemoveAll(t=>t.title=="폰 버전");
    d.Put(new{kind="note",title="지워진 뒤 수정"},d.Board.Data.items.Single(i=>i.title=="폰 버전").id);
    await d.Sync();
    Expect(d.Cloud.In(PlannerSync.NoteTitle).Any(t=>t.title=="지워진 뒤 수정"),"an edit beats a deletion");
});
await Scene("lost replies",async d=>{
    d.Todo("한 번만");d.Put(new{kind="note",title="메모 하나"});d.Put(new{kind="habit",title="습관 하나",days="1111111",on=true});
    d.Put(new{kind="event",title="일정 하나",day=D(d.Now.AddDays(2)),time="09:00",lead=-1});
    d.Cloud.LoseReply=m=>m.Method==HttpMethod.Post;
    for(int i=0;i<8;i++)try{await d.Sync();}catch(HttpRequestException){}
    d.Cloud.LoseReply=null;
    Expect(await d.Sync()==null,"recovers");
    Expect(d.Cloud.Lists.Count==3&&d.Cloud.In("내 할 일").Count==1&&d.Cloud.In(PlannerSync.NoteTitle).Count==1&&d.Cloud.In(PlannerSync.HabitTitle).Count==1&&d.Cloud.Events.Count==1,"nothing is duplicated");
    Expect(d.Board.Data.items.Count(i=>i.kind=="note")==1&&d.Board.Data.items.Count(i=>i.kind=="habit")==1&&d.File.items.Count==1,"and nothing is imported twice");
});
await Scene("days pass",async d=>{
    while(d.Now.DayOfWeek!=DayOfWeek.Thursday)d.Now=d.Now.AddDays(-1);
    var work=d.Put(new{kind="habit",title="평일 습관",days="1111100",on=true});
    var all=d.Put(new{kind="habit",title="매일 습관",days="1111111",on=true});
    await d.Sync();d.Mark(all,D(d.Now),true);await d.Sync();
    var thursday=d.Now;d.Now=d.Now.AddDays(1);await d.Sync();
    var list=d.Cloud.In(PlannerSync.HabitTitle);
    Expect(list.Single(t=>t.title=="평일 습관").due==D(d.Now),"an unfinished habit moves to the next day");
    Expect(list.Count(t=>t.title=="매일 습관")==2&&list.Single(t=>t.title=="매일 습관"&&t.done==null).due==D(d.Now),"a finished one stays as history and starts again");
    d.Now=d.Now.AddDays(1);await d.Sync();
    Expect(list.Single(t=>t.title=="평일 습관").due==D(d.Now.AddDays(-1)),"nothing is scheduled on Saturday");
    // PC off until Tuesday; the habit was ticked on the phone on Monday.
    var monday=d.Now.AddDays(2);list.Single(t=>t.title=="평일 습관").done=new DateTimeOffset(monday);
    d.Now=monday.AddDays(1);await d.Sync();
    Expect(d.Board.Data.checks.Contains(work+"/"+D(monday))&&!d.Board.Data.checks.Contains(work+"/"+D(d.Now))&&list.Count(t=>t.title=="평일 습관"&&t.done==null)==1,"credited to the day it was done");
    Expect(d.Board.Data.checks.Contains(all+"/"+D(thursday)),"older checks are untouched");
    list.RemoveAll(t=>t.title=="평일 습관"&&t.done==null);
    await d.Sync();await d.Sync();
    Expect(!list.Any(t=>t.title=="평일 습관"&&t.done==null)&&d.Board.Data.items.Any(i=>i.id==work),"deleting today's task skips only today");
    d.Now=d.Now.AddDays(1);await d.Sync();
    Expect(list.Single(t=>t.title=="평일 습관"&&t.done==null).due==D(d.Now),"and returns tomorrow");
});
await Scene("nothing is lost by accident",async d=>{
    d.Put(new{kind="note",title="가"});d.Put(new{kind="note",title="나"});d.Put(new{kind="habit",title="다",days="1111111",on=true});
    await d.Sync();
    foreach(var id in d.Cloud.Lists.Where(l=>l.Key!="main").Select(l=>l.Key).ToArray())d.Cloud.Lists.Remove(id);
    await d.Sync();
    Expect(d.Board.Data.items.Count==3&&d.Cloud.In(PlannerSync.NoteTitle).Count==2&&d.Cloud.In(PlannerSync.HabitTitle).Count==1,"deleted lists are refilled");
    File.Delete(Path.Combine(d.Folder,"planner-v1.json"));d.Reload();
    await d.Sync();
    Expect(d.Cloud.In(PlannerSync.NoteTitle).Count==2&&d.Board.Data.items.Count(i=>i.kind=="note")==2&&d.Board.Data.items.Count(i=>i.kind=="habit")==1,"a missing local file restores from Google");
    File.Delete(Path.Combine(d.Folder,"google-links.json"));d.Reload();
    await d.Sync();
    Expect(d.Cloud.In(PlannerSync.NoteTitle).Count==2&&d.Cloud.In(PlannerSync.HabitTitle).Count==1&&d.Board.Data.items.Count==3,"missing links are matched again");
    File.WriteAllText(Path.Combine(d.Folder,"planner-v1.json"),"{broken");d.Reload();
    int writes=d.Cloud.Writes;
    Expect(await d.Sync()=="storage"&&d.Cloud.Writes==writes&&File.ReadAllText(Path.Combine(d.Folder,"planner-v1.json"))=="{broken","a damaged file stops the planner");
});
await Scene("long notes",async d=>{
    var wide=new string('가',2500);
    var id=d.Put(new{kind="note",title=wide});
    var big=d.Cloud;await d.Sync();
    big.Add(PlannerSync.NoteTitle,"긴 글",string.Join('\n',Enumerable.Repeat("문장입니다.",900)));
    await d.Sync();int writes=big.Writes;await d.Sync();
    Expect(d.Board.Data.items.Single(i=>i.id==id).title==wide&&big.In(PlannerSync.NoteTitle).Single(t=>t.title!="긴 글").notes==wide,"a long first line is preserved");
    Expect(d.Board.Data.items.Single(i=>i.title.StartsWith("긴 글")).title.Length>5000&&big.Writes==writes,"a long Google note is not truncated or rewritten");
});
await Scene("errors",async d=>{
    d.Todo("보관");d.Put(new{kind="note",title="보관 메모"});
    d.Cloud.Offline=true;
    try{await d.Sync();Expect(false,"offline");}catch(HttpRequestException){passed++;}
    d.Cloud.Offline=false;d.Cloud.NoAuth=true;
    try{await d.Sync();Expect(false,"auth");}catch(TaskLinkIssue e){Expect(e.Code=="auth","signed out");}
    d.Cloud.NoAuth=false;d.Cloud.CalendarOff=true;
    Expect(await d.Sync()=="api"&&d.Cloud.In(PlannerSync.NoteTitle).Count==1,"tasks and notes still work without the Calendar API");
    d.Cloud.CalendarOff=false;
    d.Edit("보관",x=>x with{title="거절",renamed=true});
    var other=d.Put(new{kind="note",title="다음 메모"});
    d.Cloud.Reject=m=>m.Method==HttpMethod.Patch;
    Expect(await d.Sync()=="rejected"&&d.Cloud.In(PlannerSync.NoteTitle).Count==2&&d.File.items.Single().title=="보관","one refused change does not block the rest");
    d.Cloud.Reject=null;Expect(await d.Sync()==null,"and clears");
});
await Scene("edits during a sync",async d=>{
    for(int i=0;i<4;i++)d.Put(new{kind="note",title="메모 "+i});
    for(int stopAt=1;stopAt<40;stopAt++){
        int n=0;using var soft=new CancellationTokenSource();
        d.Cloud.Seen=_=>{if(++n==stopAt)soft.Cancel();};
        try{await d.Sync(soft.Token);}catch(OperationCanceledException){}
    }
    d.Cloud.Seen=null;Expect(await d.Sync()==null,"recovers");
    Expect(d.Cloud.Lists.Count==3&&d.Cloud.In(PlannerSync.NoteTitle).Count==4&&d.Board.Data.items.Count==4,"interrupted syncs never duplicate");
    var ids=d.Board.Data.items.Select(i=>i.id).ToArray();int seen=d.Board.Data.revision;
    d.Cloud.In(PlannerSync.NoteTitle).Single(t=>t.title=="메모 0").title="폰";
    await d.Sync();
    var changed=d.Board.Data.items.Single(i=>i.title=="폰").id;
    Expect(d.Try(new{op="remove",revision=seen,id=ids.First(i=>i!=changed)})==null,"an edit based on an older view is accepted for another item");
    Expect(d.Try(new{op="remove",revision=seen,id=changed})!=null,"but not for an item Google just changed");
});
await Scene("calendar edits",async d=>{
    var day=D(d.Now.AddDays(3));
    d.Cloud.AddEvent("own","내 일정",day+"T09:00:00+09:00",day+"T10:30:00+09:00");
    d.Cloud.AddEvent("meet","모임",day+"T12:00:00+09:00",day+"T13:00:00+09:00",e=>e["attendees"]=new System.Text.Json.Nodes.JsonArray(new System.Text.Json.Nodes.JsonObject{["self"]=true}));
    d.Cloud.AddEvent("weekly_1","반복",day+"T14:00:00+09:00",day+"T15:00:00+09:00",e=>e["recurringEventId"]="weekly");
    d.Cloud.AddEvent("trip","여행",day,D(d.Now.AddDays(5)));
    d.Cloud.AddEvent("no","거절함",day+"T16:00:00+09:00",day+"T17:00:00+09:00",e=>e["attendees"]=new System.Text.Json.Nodes.JsonArray(new System.Text.Json.Nodes.JsonObject{["self"]=true,["responseStatus"]="declined"}));
    await d.Sync();
    Expect(d.Events().Where(e=>e.edit).Single().id=="own"&&!d.Events().Any(e=>e.title=="거절함"),"only simple own events can be edited");
    var old=d.Events().Single(e=>e.edit);
    d.Planner.Relink(old.key,old.key,15);
    var api=new CalendarApi(d.Http());var start=PlannerSync.Start(day,"11:00");
    await api.Change("own","옮긴 일정",start,start.AddMinutes(90),default);
    d.Planner.Relink(old.key,PlannerSync.Key("own",day,"11:00"),15);
    await d.Sync();
    var moved=d.Events().Single(e=>e.edit);
    Expect(moved.title=="옮긴 일정"&&moved.end==day+"T12:30:00+09:00"&&d.Board.Data.items.Single().link==moved.key,"moved with its length and alarm");
    await api.Delete("own",default);await api.Delete("own",default);d.Planner.Relink(moved.key,null,-1);await d.Sync();
    Expect(!d.Events().Any(e=>e.edit)&&d.Board.Data.items.Count==0,"deleted once");
    // Sent, then removed on the phone before the display could record it.
    var id=d.Put(new{kind="event",title="사라진 일정",day,time="08:00",lead=-1});
    d.Cloud.DeletedEvents.Add(id);await d.Sync();
    Expect(d.Board.Data.items.Count==0&&!d.Cloud.Events.ContainsKey(id),"a deleted event is not revived");
});
Console.WriteLine($"PASS {passed} sync checks • in-memory Google, zero network calls.");

sealed class Desk
{
    public readonly string Folder=Directory.CreateTempSubdirectory("xeneon-sync-tests-").FullName;
    public readonly FakeGoogle Cloud=new();
    public HomeBoard Board;public PlannerSync Planner;
    public TaskFile File=new(new(),new());
    DateTime now=DateTime.Today.AddHours(9);
    JsonElement? calendar;
    public DateTime Now{get=>now;set{now=value;Cloud.Now=new(value);}}
    public Desk(){Cloud.Now=new(now);Board=new(Folder);Planner=new(Board,Folder);}
    public void Reload(){Board=new(Folder);Planner=new(Board,Folder);}
    public GoogleHttp Http()=>new(_=>Task.FromResult("token"),default,Cloud);
    public List<CalendarEvent> Events()=>CalendarFile.Events(calendar);
    // The same order as Briefing.Exchange.
    public async Task<string?> Sync(CancellationToken soft=default,bool restart=false)
    {
        if(restart)Reload();
        // Retries after an unanswered insert wait 45 seconds in production.
        foreach(var path in new[]{"google-links.json"}.Select(f=>Path.Combine(Folder,f)).Where(System.IO.File.Exists)){
            var links=JsonSerializer.Deserialize<PlannerLinks>(System.IO.File.ReadAllText(path))!;
            if(links.notes.Values.All(l=>l.attempted==null)&&links.habits.Values.All(l=>l.attempted==null))continue;
            foreach(var (k,v) in links.notes.ToArray())links.notes[k]=v with{attempted=v.attempted?.AddMinutes(-2)};
            foreach(var (k,v) in links.habits.ToArray())links.habits[k]=v with{attempted=v.attempted?.AddMinutes(-2)};
            System.IO.File.WriteAllText(path,JsonSerializer.Serialize(links));Reload();
        }
        File=File with{items=File.items.Select(i=>i with{attempted=i.attempted?.AddMinutes(-2)}).ToList()};
        var http=Http();string? issue=null;
        try{calendar=await Planner.Calendar(new CalendarApi(http),Folder,calendar,soft);}
        catch(TaskLinkIssue e)when(e.Code!="auth"){issue=e.Code;}
        var api=new TasksApi(http);var data=await api.Pull(soft);
        issue=await TaskMerge.Run(api,data,"me",File,Planner.Reserved(data),f=>File=f,Now,soft)??issue;
        return await Planner.Run(api,data,Now,soft)??issue;
    }
    public string? Try(object change)
    {
        var before=Board.Data.items.Select(i=>i.id).ToArray();
        var error=Board.Change(JsonSerializer.Serialize(change),Now);
        if(error==null)Planner.Forget(before.Except(Board.Data.items.Select(i=>i.id)));
        return error;
    }
    void Must(object change){if(Try(change) is {} error)throw new Exception(error);}
    public string Put(object item,string id="")
    {
        var known=Board.Data.items.Select(i=>i.id).ToHashSet();
        Must(new{op="put",revision=Board.Data.revision,id,item});
        return id!=""?id:Board.Data.items.Single(i=>!known.Contains(i.id)).id;
    }
    public void Mark(string id,string day,bool on)=>Must(new{op="mark",revision=Board.Data.revision,id,day,on});
    public void Remove(string id)=>Must(new{op="remove",revision=Board.Data.revision,id});
    public void Todo(string title,bool done=false)
    {
        var item=new LocalItem(Now.ToString("yyyy-MM-dd"),Guid.NewGuid().ToString("N"),title);
        File.items.Add(item);if(done)File.done.Add(item.day+"/"+item.key);
    }
    public void Edit(string title,Func<LocalItem,LocalItem> change){int i=File.items.FindIndex(x=>x.title==title);File.items[i]=change(File.items[i]);}
}
