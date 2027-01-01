using System.Globalization;
using System.Text;
using System.Text.Json;
namespace XeneonDashboard;

// `text` is the note as last sent or received, `remote` is how Google returned it. An empty task means
// that an insert was started and its answer never arrived.
internal sealed record NoteLink(string task,string text,string remote,DateTimeOffset? attempted=null);
// One open Google task follows each habit from day to day. `skip` respects a task deleted in Google today.
internal sealed record HabitLink(string task,string day,string title,bool done,bool skip=false,DateTimeOffset? attempted=null);
internal sealed record PlannerLinks(string? noteList,string? habitList,Dictionary<string,NoteLink> notes,Dictionary<string,HabitLink> habits,HashSet<string> removed)
{
    public static PlannerLinks Empty()=>new(null,null,new(),new(),new());
}
// Google has no public notes API for personal accounts and no habit service, so both live in their own
// Google Tasks lists. Nothing is deleted in Google because an item is merely missing here: only an
// explicit delete on the display is passed on.
internal sealed class PlannerSync
{
    public const string NoteTitle="제논 메모",HabitTitle="제논 습관";
    static readonly TimeSpan Settle=TimeSpan.FromSeconds(45);
    static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
    readonly HomeBoard board;
    readonly string file;
    PlannerLinks links=PlannerLinks.Empty();
    public PlannerSync(HomeBoard board,string dir)
    {
        this.board=board;file=Path.Combine(dir,"google-links.json");
        if(!File.Exists(file))return;
        try{
            var saved=JsonSerializer.Deserialize<PlannerLinks>(File.ReadAllText(file));
            if(saved is {notes:not null,habits:not null,removed:not null})links=saved;
        }catch(JsonException){} // Identical texts are matched again instead of being sent twice.
    }
    void Save()
    {
        File.WriteAllText(file+".new",JsonSerializer.Serialize(links));
        File.Move(file+".new",file,true);
    }
    static string Day(DateTime d)=>d.ToString("yyyy-MM-dd",Inv);
    static string NewId()=>Guid.NewGuid().ToString("N");
    static string Clean(string s)=>new(s.Replace("\r\n","\n").Replace('\r','\n').Replace('\t',' ').Where(c=>c=='\n'||!char.IsControl(c)).ToArray());
    static string Text(GTask t)=>Clean(t.notes==""?t.title:t.title+"\n"+t.notes).Trim();
    // Google limits a title to 1024 characters and notes to 8192.
    static (string title,string notes)? Split(string text)
    {
        int line=text.IndexOf('\n');
        var title=line<0?text:text[..line];var notes=line<0?"":text[(line+1)..];
        if(title.Length>1000){notes=text;title=text[..999]+"…";}
        return notes.Length>8192?null:(title,notes);
    }
    public IReadOnlySet<string> Reserved(TaskSnapshot data)=>
        data.lists.Where(p=>p.Key!=data.primary&&(p.Key==links.noteList||p.Key==links.habitList||p.Value is NoteTitle or HabitTitle)).Select(p=>p.Key).ToHashSet();
    public int Waiting=>board.Data.items.Count(i=>i.kind=="event"||i.kind=="note"&&links.notes.GetValueOrDefault(i.id)?.text!=i.title);

    // Called after the user deletes something on the display.
    public void Forget(IEnumerable<string> ids)
    {
        bool changed=false;
        foreach(var id in ids){
            if(links.notes.Remove(id,out var note)){changed=true;if(note.task!="")links.removed.Add(links.noteList+"/"+note.task);}
            if(links.habits.Remove(id,out var habit)){changed=true;if(habit.task!=""&&!habit.done)links.removed.Add(links.habitList+"/"+habit.task);}
        }
        if(changed)Save();
    }

    // Events made on the display become Google events; their alarm stays here as a linked reminder.
    public async Task<JsonElement> Calendar(CalendarApi api,string folder,JsonElement? previous,CancellationToken soft)
    {
        var sent=new List<HomeItem>();
        if(!board.Blocked)foreach(var item in board.Data.items.Where(i=>i.kind=="event").ToArray()){
            soft.ThrowIfCancellationRequested();
            try{await api.Put(item.id,item.title,Start(item.day,item.time),soft);sent.Add(item);}
            catch(TaskLinkIssue e)when(e.Code=="rejected"){} // Stays on the display and is counted as waiting.
        }
        var calendar=await api.Read(folder,previous,soft);
        if(sent.Count>0)board.Merge(next=>{
            foreach(var item in sent){
                next.items.RemoveAll(i=>i.id==item.id);
                if(item.lead>=0)next.items.Add(new(item.id,"reminder","일정",lead:item.lead,link:Key(item.id,item.day,item.time)));
                else{next.fired.Remove(item.id);next.snoozes.Remove(item.id);}
            }
        },sent.Select(i=>i.id).ToArray());
        return calendar;
    }
    public static DateTime Start(string day,string time)=>DateTime.ParseExact(day+" "+time,"yyyy-MM-dd HH:mm",Inv);
    public static string Key(string id,string day,string time)=>CalendarFile.Occurrence(id,day+"T"+time+":00+09:00",false);
    // Moves, changes or drops the local alarm when its Google event is changed from the display.
    public void Relink(string from,string? to,int lead)
    {
        var old=board.Data.items.Find(i=>i.kind=="reminder"&&i.link==from);
        if(old==null&&(to==null||lead<0))return;
        var id=old?.id??NewId();
        board.Merge(next=>{
            next.items.RemoveAll(i=>i.id==id);next.fired.Remove(id);next.snoozes.Remove(id);
            if(to!=null&&lead>=0)next.items.Add(new(id,"reminder","일정",lead:lead,link:to));
        },id);
    }

    public async Task<string?> Run(TasksApi api,TaskSnapshot data,DateTime now,CancellationToken soft)
    {
        if(board.Blocked)return "storage";
        async Task<string> Own(string? known,string title){
            if(known!=null&&data.lists.ContainsKey(known))return known;
            soft.ThrowIfCancellationRequested();
            return data.lists.FirstOrDefault(p=>p.Value==title&&p.Key!=data.primary).Key??await api.CreateList(title,soft);
        }
        // A list that was deleted in Google is made again and refilled from here.
        var noteList=await Own(links.noteList,NoteTitle);
        if(noteList!=links.noteList){links=links with{noteList=noteList,notes=new()};Save();}
        var habitList=await Own(links.habitList,HabitTitle);
        if(habitList!=links.habitList){links=links with{habitList=habitList,habits=new()};Save();}
        foreach(var gone in links.removed.ToArray()){
            soft.ThrowIfCancellationRequested();
            int cut=gone.IndexOf('/');
            if(cut>0&&data.lists.ContainsKey(gone[..cut]))await api.Delete(gone[..cut],gone[(cut+1)..],soft);
            data.all.Remove(gone);links.removed.Remove(gone);Save();
        }
        var issue=await Notes(api,data,soft);
        return await Habits(api,data,now,soft)??issue;
    }

    async Task<string?> Notes(TasksApi api,TaskSnapshot data,CancellationToken soft)
    {
        string list=links.noteList!;string? issue=null;
        var open=data.all.Values.Where(t=>t.list==list&&!t.completed).ToDictionary(t=>t.id);
        void Link(string id,NoteLink? link){if(link==null)links.notes.Remove(id);else links.notes[id]=link;Save();}
        foreach(var (id,link) in links.notes.ToArray()){
            soft.ThrowIfCancellationRequested();
            var item=board.Data.items.Find(i=>i.id==id&&i.kind=="note");
            if(item==null){Link(id,null);continue;}
            if(link.task=="")continue;
            bool mine=item.title!=link.text;
            if(!open.Remove(link.task,out var there)){
                // Deleted or ticked off in Google. A newer local edit is kept and sent again.
                if(!mine)board.Merge(next=>next.items.RemoveAll(i=>i.id==id),id);
                Link(id,null);continue;
            }
            var text=Text(there);
            bool theirs=text!=link.remote&&text!="";
            if(theirs&&text!=item.title){
                board.Merge(next=>{
                    int at=next.items.FindIndex(i=>i.id==id);
                    next.items[at]=item with{title=text};
                    if(mine)next.items.Insert(at+1,item with{id=NewId(),pin=false}); // Both edits survive.
                },id);
                Link(id,new(link.task,text,text));
            }else if(theirs)Link(id,new(link.task,item.title,text));
            else if(mine){
                if(Split(item.title) is not {} part){issue??="rejected";continue;}
                try{Link(id,new(link.task,item.title,Text(await api.Change(there,soft,title:part.title,notes:part.notes))));}
                catch(TaskLinkIssue e)when(e.Code is "rejected" or "gone"){if(e.Code=="rejected")issue??=e.Code;}
            }
        }
        foreach(var item in board.Data.items.Where(i=>i.kind=="note").ToArray()){
            soft.ThrowIfCancellationRequested();
            var link=links.notes.GetValueOrDefault(item.id);
            if(link is {task.Length:>0})continue;
            var same=open.Values.FirstOrDefault(t=>Text(t)==item.title);
            if(same!=null){open.Remove(same.id);Link(item.id,new(same.id,item.title,item.title));continue;}
            if(link?.attempted is {} tried&&DateTimeOffset.UtcNow-tried<Settle){issue??="wait";continue;}
            if(Split(item.title) is not {} part){issue??="rejected";continue;}
            Link(item.id,new("","","",DateTimeOffset.UtcNow));
            try{
                var made=await api.Create(list,NoteTitle,part.title,part.notes,"",soft);
                Link(item.id,new(made.id,item.title,Text(made)));
            }catch(TaskLinkIssue){Link(item.id,null);throw;}
        }
        var fresh=open.Values.Select(t=>(t.id,item:new HomeItem(NewId(),"note",Text(t)))).Where(x=>HomeBoard.Accepts(x.item)).ToArray();
        if(fresh.Length>0){
            board.Merge(next=>next.items.InsertRange(0,fresh.Select(x=>x.item)));
            foreach(var (task,item) in fresh)links.notes[item.id]=new(task,item.title,item.title);
            Save();
        }
        return issue;
    }

    async Task<string?> Habits(TasksApi api,TaskSnapshot data,DateTime now,CancellationToken soft)
    {
        string list=links.habitList!,today=Day(now);string? issue=null;
        var remote=data.all.Values.Where(t=>t.list==list).ToDictionary(t=>t.id);
        foreach(var id in links.habits.Keys.Where(k=>!board.Data.items.Any(i=>i.id==k&&i.kind=="habit")).ToArray()){links.habits.Remove(id);Save();}
        var used=links.habits.Values.Select(l=>l.task).ToHashSet();
        bool Marked(string id,string day)=>board.Data.checks.Contains(id+"/"+day);
        void Mark(string id,string day,bool on)=>board.Merge(next=>{
            if(on){next.checks.Add(id+"/"+day);if(day==today)next.snoozes.Remove(id);}else next.checks.Remove(id+"/"+day);
        },id);
        foreach(var id in board.Data.items.Where(i=>i.kind=="habit").Select(i=>i.id).ToArray()){
            soft.ThrowIfCancellationRequested();
            HomeItem habit()=>board.Data.items.First(i=>i.id==id);
            var link=links.habits.GetValueOrDefault(id);
            var t=link is {task.Length:>0}?remote.GetValueOrDefault(link.task):null;
            void Link(HabitLink? next){link=next;if(next==null)links.habits.Remove(id);else links.habits[id]=next;Save();}
            async Task Send(bool done){
                if(t!.completed!=done)t=await api.Change(t,soft,done:done);
                Link(link! with{done=done});
            }
            try{
                if(link!=null&&t!=null){
                    if(habit().title!=link.title){
                        if(t.title!=habit().title)t=await api.Change(t,soft,title:habit().title);
                        Link(link with{title=habit().title});
                    }else if(t.title!=link.title){
                        var renamed=habit() with{title=Clean(t.title).Replace('\n',' ').Trim()};
                        if(HomeBoard.Accepts(renamed)&&renamed.title==t.title){
                            board.Merge(next=>next.items[next.items.FindIndex(i=>i.id==id)]=renamed,id);
                            Link(link with{title=t.title});
                        }
                    }
                    bool mine=Marked(id,link.day);
                    if(mine!=link.done)await Send(mine);
                    else if(t.completed!=link.done){
                        var day=link.day;
                        // Ticked on the phone while this PC was off: count it on the day it was done.
                        if(t.completed&&t.finished is {} at&&Day(at.LocalDateTime) is var done&&string.CompareOrdinal(done,day)>0&&
                           string.CompareOrdinal(done,today)<=0&&HomeBoard.Scheduled(habit(),at.LocalDateTime))day=done;
                        Mark(id,day,t.completed);
                        Link(link with{day=day,done=t.completed});
                    }
                }else if(link is {task.Length:>0})Link(link.day==today?link with{task="",skip=true}:null);
                if(!HomeBoard.Scheduled(habit(),now))continue;
                if(link!=null&&string.CompareOrdinal(link.day,today)<0){
                    if(t!=null&&!link.done){
                        t=await api.Change(t,soft,day:today); // The unfinished task moves on instead of piling up.
                        Link(link with{day=today});
                    }else{Link(null);t=null;}
                }
                if(link is null or {task:"",skip:false}){
                    var name=habit().title;
                    t=remote.Values.FirstOrDefault(x=>!x.completed&&!used.Contains(x.id)&&x.title==name);
                    if(t!=null){if(t.day!=today)t=await api.Change(t,soft,day:today);}
                    else{
                        if(link?.attempted is {} tried&&DateTimeOffset.UtcNow-tried<Settle){issue??="wait";continue;}
                        Link(new("",today,name,false,attempted:DateTimeOffset.UtcNow));
                        try{t=await api.Create(list,HabitTitle,name,"",today,soft);}
                        catch(TaskLinkIssue){Link(null);throw;}
                    }
                    used.Add(t.id);
                    Link(new(t.id,today,name,false));
                }
                if(t!=null&&link is {skip:false}&&link.day==today&&Marked(id,today)!=link.done)await Send(Marked(id,today));
            }catch(TaskLinkIssue e)when(e.Code is "rejected" or "gone"){if(e.Code=="rejected")issue??=e.Code;}
        }
        // A task typed into this list on the phone starts a new daily habit.
        foreach(var t in remote.Values.Where(x=>!x.completed&&!used.Contains(x.id)).ToArray()){
            soft.ThrowIfCancellationRequested();
            var item=new HomeItem(NewId(),"habit",t.title.Trim(),today,days:"1111111");
            if(!HomeBoard.Accepts(item)||item.title!=t.title)continue;
            var there=t.day==today?t:await api.Change(t,soft,day:today);
            board.Merge(next=>next.items.Add(item));
            links.habits[item.id]=new(there.id,today,item.title,false);Save();
        }
        return issue;
    }
}
