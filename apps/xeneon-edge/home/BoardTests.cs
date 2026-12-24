using XeneonDashboard;
using System.Text.Json;

// Standalone console harness. No Forms, real alarm sounds, calendar API or user files.
var dir=Directory.CreateTempSubdirectory("xeneon-home-tests-").FullName;
int passed=0;
void Expect(bool condition,string what){
    if(!condition)throw new Exception(what);
    passed++;
}
try{
    var now=new DateTime(2026,12,14,9,15,0);
    var events = new Dictionary<string,(string title,DateTime start)>();
    var board=new HomeBoard(dir);
    void Reload(){board=new HomeBoard(dir);Expect(!board.Blocked,"Can restore on restart");}
    string? Change(object change)=>board.Change(JsonSerializer.Serialize(change),now);
    string Put(object item,string id=""){
        var before=board.Data.revision;
        Expect(Change(new{op="put",revision=before,id,item})==null,"Can save");
        Expect(board.Data.revision==before+1,"Revision increases only on commit");
        var title=JsonSerializer.SerializeToElement(item).GetProperty("title").GetString();
        return string.IsNullOrEmpty(id)?board.Data.items.Single(a=>a.title==title).id:id;
    }
    void Delete(string id)=>Expect(Change(new{revision=board.Data.revision,op="remove",id})==null,"Can remove");
    List<Bell> Due(DateTime when)=>board.Due(when,events);
    var file=Path.Combine(dir,"planner-v1.json");
    Expect(!File.Exists(file)&&board.Data.items.Count==0,"No demo seed");
    var note=Put(new{kind="note",title="한글\n기록",pin=true});
    var note2=Put(new{kind="note",title="고정",pin=true});
    Reload();
    Expect(board.Data.items.Count(a=>a.pin)==1&&board.Data.items[0].id==note2,"Just one pin");
    Expect(board.Data.items[1].title=="한글\n기록","Multi-line Korean note");
    Put(new{kind="note",title="수정"},note);Reload();
    Expect(board.Data.items[0].title=="수정"&&File.Exists(file+".prev"),"Updated note with backup");
    Expect(Change(new{revision=0,op="remove",id=note})!=null,"Refuse stale change");
    Delete(note);Delete(note2);
    var single=Put(new{kind="alarm",title="1회",time="08:00",day="2026-12-14",days="0000000",on=true});
    var target=now.Date.AddDays(1).AddHours(8);
    Expect(board.Data.items.Single().day=="2026-12-15" && Due(now).Count==0,"Past time moves to tomorrow");
    Expect(!Due(target.AddSeconds(-1)).Any(),"No early firing");
    var bells=Due(target);
    Expect(bells.Single().id==single&&!board.Data.items.Single().on,"One-shot turns off");
    Reload();
    Expect(Due(target.AddSeconds(1)).Count==0,"No duplicate after restart");
    board.Snooze(bells,target);Reload();
    Expect(Due(target.AddMinutes(4).AddSeconds(59)).Count==0,"Snooze remains silent");
    Expect(Due(target.AddMinutes(5)).Single().id==single&&Due(target.AddMinutes(5)).Count==0,"Only one snoozed alarm");
    board.Snooze(bells,target);
    Expect(Change(new{revision=board.Data.revision,op="cancelSnooze",id=single})==null&&Due(target.AddMinutes(5)).Count==0,"Cancel snooze");
    Delete(single);
    var regular=Put(new{kind="alarm",title="평일",time="09:15",day="2026-12-14",days="1111100",on=true});
    Expect(Due(now).Count==1&&Due(now.AddDays(1)).Count==1,"Repeats");
    Expect(Due(now.AddDays(5)).Count==0&&Due(now.AddDays(6)).Count==0,"Skip weekends");
    Expect(Due(now.AddDays(7).AddMinutes(6)).Count==0,"Never announce a stale alarm");
    Delete(regular);
    var habit=Put(new{kind="habit",title="독서",time="09:15",days="1111100",on=true});
    string? Mark(string day,bool on)=>Change(new{revision=board.Data.revision,op="mark",day,id=habit,on});
    Expect(Mark("2026-12-15",true)!=null&&Mark("2026-12-13",true)!=null,"No future or non-scheduled checks");
    Expect(Mark("2026-12-14",true)==null&&Due(now).Count==0,"Done skips alert");
    Reload();
    Expect(board.Data.checks.Contains(habit+"/2026-12-14"),"Habit mark persisted");
    Expect(Mark("2026-12-14",false)==null&&Due(now).Count==1,"Undo");
    Delete(habit);Expect(board.Data.checks.Count==0,"No orphaned history");
    var evt=Put(new{kind="event",title="자정 일정",day="2026-12-15",time="00:04",lead=10});
    Expect(Due(now.Date.AddHours(23).AddMinutes(54)).Single().id==evt,"Lead crosses day boundary");
    Delete(evt);
    var key=new string('A',24);
    var remote=Put(new{kind="reminder",link=key,title="일정",lead=5});
    events[key]=("Synthetic appointment",now.AddMinutes(5));
    Expect(Due(now).Single().title==events[key].title,"Google event joined by occurrence");
    Expect(!File.ReadAllText(file).Contains(events[key].title),"No copy of Google title");
    events.Clear();Delete(remote);
    var rev=board.Data.revision;
    Expect(Change(new{op="put",revision=rev,item=new{kind="alarm",day="2026-12-14",time="27:00",title="잘못된 시각"}})!=null&&board.Data.revision==rev,"Reject invalid time");
    File.WriteAllText(file,"{malformed");board=new HomeBoard(dir);
    Expect(board.Blocked&&Change(new{revision=0,op="remove",id=note})!=null&&File.ReadAllText(file)=="{malformed","Keep corrupt store intact");
    Console.WriteLine($"PASS {passed} checks • isolated storage and simulated clock, zero audio calls.");
}finally{
    foreach(var name in new[]{"planner-v1.json","planner-v1.json.prev","planner-v1.json.pending"})
        File.Delete(Path.Combine(dir,name));
    Directory.Delete(dir);
}
