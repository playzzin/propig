using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Runtime.InteropServices;
using System.Buffers;

internal sealed class ActivityMonitor
{
    internal record Signal(string State, long At, long Since=0, string Project="", string Title="", string Phase="")
    {
        internal Guid Conversation {get;init;}
        public string? ChatKey=>Conversation==Guid.Empty?null:ConversationLinks.Key(Conversation);
    }
    internal record Provider(Summary Status, Signal[] Tasks, string OpenProject="");
    internal record Snapshot(long Now,Provider Codex,Provider Claude,Provider Gemini)
    {
        internal Guid Resolve(string app,string key)
        {
            var provider=app switch {"codex"=>Codex,"claude"=>Claude,_=>null};
            return provider?.Tasks.FirstOrDefault(t=>t.ChatKey==key)?.Conversation??Guid.Empty;
        }
    }
    internal record Summary(string State, int Running, int Approval, int Input, long? Since, long? Last,
        long? Finished, int? Open);
    private static readonly string Home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    private static readonly string CodexDir = Path.Combine(Home,".codex","sessions");
    private static readonly string ClaudeDir = Path.Combine(Home,".claude");
    private static readonly string GeminiDir = Path.Combine(Home,".gemini");
    private readonly object gate = new();
    private long next;
    private Snapshot? cached;
    private static readonly Summary Unavailable = new("unknown",0,0,0,null,null,null,null);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static bool LocalError(Exception e) => e is IOException or UnauthorizedAccessException or
        JsonException or FormatException or InvalidOperationException or ArgumentException or
        System.ComponentModel.Win32Exception or NotSupportedException or DllNotFoundException or EntryPointNotFoundException;

    internal object Read()
    {
        // The approvals panel still receives only counts, state and timestamps.
        var s=Tasks();
        return new {now=s.Now,codex=s.Codex.Status,claude=s.Claude.Status,gemini=s.Gemini.Status};
    }

    internal Guid Resolve(string app,string key)=>Tasks().Resolve(app,key);

    internal Snapshot Tasks()
    {
        lock (gate)
        {
            long now=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            if(cached!=null && now<next && next-now<=2500)return cached;
            Provider Sample(Func<long,Provider> source)
            {
                try {return source(now);} catch(Exception ex) when(LocalError(ex)){return new(Unavailable,[]);}
            }
            next=now+2400;
            return cached=new(now,Sample(Codex),Sample(Claude),Sample(Gemini));
        }
    }

    internal static Provider Board(IEnumerable<Signal> signals,long now,int? open=null)
    {
        var rows=signals.Where(s=>s.At>0&&s.At<=now+60_000).OrderByDescending(s=>s.At).ToArray();
        var status=Aggregate(rows,now,open);
        static int Priority(Signal s)=>s.State switch {
            "approval"=>0,"input"=>1,"working"=>2,"stale"=>3,_=>4
        };
        // Last-write time changes on every tool call. A row under the user's
        // finger must stay put while other sessions stream progress.
        var active=rows.Where(r=>Priority(r)<4).OrderBy(Priority).ThenByDescending(r=>r.Since)
            .ThenBy(r=>r.Project,StringComparer.Ordinal).ThenBy(r=>r.Title,StringComparer.Ordinal);
        var recent=rows.Where(r=>Priority(r)==4&&now-r.At<30L*24*60*Minute)
            .Where(r=>r.Title!=""||r.Project!=""||r==rows[0]&&now-r.At<=10*Minute).Take(8);
        return new(status,[..active,..recent]);
    }

    internal static Summary Aggregate(IEnumerable<Signal> signals,long now,int? open=null)
    {
        var all=signals.Where(s=>s.At>0 && s.At<=now+60_000).OrderByDescending(s=>s.At).ToList();
        int Count(string state)=>all.Count(s=>s.State==state);
        int running=Count("working"), approval=Count("approval"),input=Count("input");
        var last=all.FirstOrDefault();
        var finished=all.FirstOrDefault(s=>s.State=="done");
        string state = approval>0?"approval":input>0?"input":running>0?"working":
            all.Any(s=>s.State=="stale" && now-s.At<3600_000)?"stale":
            last?.State=="unknown"?"unknown":
            last!=null && now-last.At<600_000 && last.State is "done" or "stopped" or "error"?last.State:"idle";
        long? since=state is "approval" or "input" or "working"
            ? all.Where(s=>s.State==state && s.Since>0 && s.Since<=now+60_000)
                .Select(s=>(long?)s.Since).Min() : null;
        return new(state,running,approval,input,since,last?.At,finished?.At,open);
    }

    private static FileStream OpenRead(string file)=>new(file,FileMode.Open,FileAccess.Read,
        FileShare.ReadWrite|FileShare.Delete,4096,FileOptions.RandomAccess);
    private sealed record CodexFile(long Updated,long Size,Signal? Status,bool Subagent);
    private readonly Dictionary<string,CodexFile> rollouts=new(StringComparer.OrdinalIgnoreCase);
    private const long Minute=60_000;
    private static bool Live(string name)
    {
        var pp=Process.GetProcessesByName(name);
        foreach(var p in pp)p.Dispose();
        return pp.Length!=0;
    }
    private Provider Codex(long now)
    {
        if(!Directory.Exists(CodexDir))return new(Unavailable,[]);
        var recent = new DirectoryInfo(CodexDir).EnumerateFiles("rollout-*.jsonl",
            new EnumerationOptions{RecurseSubdirectories=true,MaxRecursionDepth=4,IgnoreInaccessible=true,
                                   AttributesToSkip=FileAttributes.ReparsePoint})
            .OrderByDescending(f=>f.LastWriteTimeUtc).Take(48).ToArray();
        var rows=new List<Signal>();
        bool live=Live("codex");
        var labels=CodexLabels();
        foreach(var f in recent)
        {
            long updated=new DateTimeOffset(f.LastWriteTimeUtc).ToUnixTimeMilliseconds();
            if(now-updated>24*3600_000L && rows.Count>0) break;
            if(!rollouts.TryGetValue(f.FullName,out var memo) || memo.Updated!=updated || memo.Size!=f.Length)
            {
                try{
                    using var file=OpenRead(f.FullName);
                    bool child=memo?.Subagent??IsChild(file);
                    long end=file.Length;
                    var prev=memo!=null && memo.Size<=end?memo:null;
                    Signal? read=child?null:LatestEdge(file,end,prev?.Size??0,prev?.Status);
                    rollouts[f.FullName]=memo=new(updated,end,read,child);
                }catch(Exception e)when(LocalError(e)){continue;}
            }
            if(memo.Status is not Signal current || memo.Subagent)continue;
            string stem=Path.GetFileNameWithoutExtension(f.Name);
            if(stem.Length>=36&&labels.TryGetValue(stem[^36..],out var label)){
                if(label.Archived)continue;
                Guid.TryParseExact(stem[^36..],"D",out var thread);
                current=current with {Project=label.Project,Title=label.Title,Conversation=thread};
            }
            if(current.State is "working" or "approval" or "input"){
                if(!live)continue;
                long age=now-updated;
                if(age>3600_000)continue;
                rows.Add(current with {At=updated,State=age>20*Minute?"stale":current.State});
            }else rows.Add(current);
        }
        if(rollouts.Count>72)rollouts.Clear();
        return Board(rows,now);
    }

    private sealed record CodexLabel(string Project,string Title,bool Archived);
    private static Dictionary<string,CodexLabel> CodexLabels()
    {
        var labels=new Dictionary<string,CodexLabel>(StringComparer.OrdinalIgnoreCase);
        // Codex "title" can be the entire first user prompt. Only read "name".
        const string sql="SELECT id,cwd,name,archived FROM threads ORDER BY updated_at_ms DESC LIMIT 192";
        try{
            Query(Path.Combine(Home,".codex","state_5.sqlite"),sql,row=>{
                labels[Text(row,0)]=new(TaskLabels.Project(Text(row,1)),TaskLabels.Title(Text(row,2)),sqlite3_column_int64(row,3)!=0);
            });
        }catch(Exception e)when(LocalError(e)){}
        return labels;
    }

    private static bool IsChild(FileStream file)
    {
        Span<byte> meta=stackalloc byte[4096];
        int n=RandomAccess.Read(file.SafeFileHandle,meta,0);
        var line=meta[..n];int nl=line.IndexOf((byte)10);if(nl>=0)line=line[..nl];
        return line.IndexOf("\"thread_source\":\"subagent\""u8)>=0 ||
               line.IndexOf("\"source\":{\"subagent\":"u8)>=0;
    }

    // A turn can include huge tool output or pictures. Search backwards in small blocks.
    // Only accept the top-level event header at a record boundary, never quoted text.
    internal static Signal? LatestEdge(FileStream file,long end,long previous,Signal? prior=null)
    {
        const int block=128*1024, overlap=512;
        long floor=Math.Max(0,Math.Max(end-24L*1024*1024,previous-overlap));
        long continued=0;
        string phase="";
        Signal? Resolve(Signal? signal){
            if(continued>0&&signal?.State is "approval" or "input")signal=new("working",continued,continued);
            return phase!=""&&signal?.State=="working"?signal with {Phase=phase}:signal;
        }
        var buf=ArrayPool<byte>.Shared.Rent(block+overlap+1);
        try {
            for(long stop=end;stop>floor;){
                long start=Math.Max(floor,stop-block);
                int length=(int)Math.Min(end-start,stop-start+overlap);
                var bytes=buf.AsSpan(0,length);
                file.Position=start;
                file.ReadExactly(bytes);
                int limit=(int)(stop-start);
                while(limit>0){
                    int at=bytes[..limit].LastIndexOf((byte)10)+1;
                    if(at==0 && start!=0)break;
                    if(at<length){
                        var head=bytes.Slice(at,Math.Min(overlap,length-at));
                        if(phase==""&&start+at>=previous)phase=TaskLabels.Phase(head);
                        if(head.StartsWith("{\"timestamp\":"u8) && head.IndexOf("\"event_msg\""u8)>=0 &&
                           Edge(head) is Signal s){
                            if(s.State!="progress")return Resolve(s);
                            if(start+at>=previous)continued=s.At;
                        }
                    }
                    limit=at-1;
                }
                stop=start;
            }
            return Resolve(prior);
        } finally {ArrayPool<byte>.Shared.Return(buf,clearArray:true);}
    }

    internal static Signal? Edge(ReadOnlySpan<byte> prefix)
    {
        try{
            var r=new Utf8JsonReader(prefix,false,default);
            long at=0;bool eventMessage=false;
            while(r.Read()){
                if(r.TokenType!=JsonTokenType.PropertyName || r.CurrentDepth!=1)continue;
                if(r.ValueTextEquals("timestamp"u8)){
                    if(!r.Read()||!r.TryGetDateTimeOffset(out var t))return null;
                    at=t.ToUnixTimeMilliseconds();
                }else if(r.ValueTextEquals("type"u8)){
                    if(!r.Read()||!r.ValueTextEquals("event_msg"u8))return null;
                    eventMessage=true;
                }else if(r.ValueTextEquals("payload"u8)){
                    if(!eventMessage||at==0||!r.Read()||r.TokenType!=JsonTokenType.StartObject||
                       !r.Read()||!r.ValueTextEquals("type"u8)||!r.Read())return null;
                    return r.GetString() switch {
                        "task_started" or "turn_started" => new("working",at,at),
                        "task_complete" or "task_completed" or "turn_completed" => new("done",at),
                        "turn_aborted" or "task_aborted" => new("stopped",at),
                        "task_failed" or "turn_failed" => new("error",at),
                        "exec_approval_request" or "apply_patch_approval_request" or "request_permissions" => new("approval",at,at),
                        "request_user_input"=>new("input",at,at),
                        "item_completed"=>new("progress",at),
                        "approval_resolved" or "server_request_resolved" or "user_input_response"=>new("working",at),
                        _=>null
                    };
                }
            }
        }catch(JsonException){}catch(InvalidOperationException){}
        return null;
    }

    private sealed record ClaudeSession(int Pid,string? SessionId,long StartedAt,long ProcStart,
        string? Kind,string? Status,long UpdatedAt,long StatusUpdatedAt,string? Cwd,string? Name);
    private sealed record DesktopSession(string? RecordKind,string? SessionId,string? CliSessionId,string? Title,string? TitleSource,
        string? Cwd,string? OriginCwd,bool IsArchived,long LastActivityAt);
    private sealed record DesktopFile(long Stamp,long Size,Signal? Entry,string? Id);
    private readonly Dictionary<string,DesktopFile> desktops=new();
    private Dictionary<string,Signal> ClaudeDesktop()
    {
        var result=new Dictionary<string,Signal>(StringComparer.OrdinalIgnoreCase);
        var root=new DirectoryInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Claude","claude-code-sessions"));
        if(!root.Exists)return result;
        if(desktops.Count>80)desktops.Clear();
        try{
            foreach(var file in root.EnumerateFiles("local_*.json",new EnumerationOptions{
                RecurseSubdirectories=true,MaxRecursionDepth=2,IgnoreInaccessible=true,AttributesToSkip=FileAttributes.ReparsePoint
            }).OrderByDescending(f=>f.LastWriteTimeUtc).Take(48)){
                try{
                    if(file.Length>2*1024*1024)continue;
                    if(!desktops.TryGetValue(file.FullName,out var hit)||hit.Stamp!=file.LastWriteTimeUtc.Ticks||hit.Size!=file.Length){
                        using var stream=OpenRead(file.FullName);
                        var d=JsonSerializer.Deserialize<DesktopSession>(stream,Json);
                        Signal? entry=null;
                        if(d is {RecordKind:"ccd",IsArchived:false,LastActivityAt:>0}&&Guid.TryParse(d.CliSessionId,out _)){
                            string title=d.TitleSource is "auto" or "tool" or "user" or "manual"?TaskLabels.Title(d.Title):"";
                            // Claude Code's CLI id and its Desktop local_ id are different.
                            Guid local=Guid.Empty;
                            if(d.SessionId?.StartsWith("local_",StringComparison.Ordinal)==true&&
                               d.SessionId==Path.GetFileNameWithoutExtension(file.Name))
                                Guid.TryParseExact(d.SessionId[6..],"D",out local);
                            entry=new("idle",d.LastActivityAt,0,TaskLabels.Project(d.OriginCwd??d.Cwd),title){Conversation=local};
                        }
                        desktops[file.FullName]=hit=new(file.LastWriteTimeUtc.Ticks,file.Length,entry,d?.CliSessionId);
                    }
                    if(hit.Entry!=null&&hit.Id!=null)result.TryAdd(hit.Id,hit.Entry);
                }catch(Exception e)when(LocalError(e)){}
            }
        }catch(Exception e)when(LocalError(e)){}
        return result;
    }
    private readonly Dictionary<string,(long Tick,bool End)> claudeEnds=new();
    private Provider Claude(long now)
    {
        string dir=Path.Combine(ClaudeDir,"sessions");
        var desktop=ClaudeDesktop();
        if(!Directory.Exists(dir))return desktop.Count==0?new(Unavailable,[]):Board(desktop.Values,now,0);
        var signals=new List<Signal>();
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(string path in Directory.EnumerateFiles(dir,"*.json").Take(160)){
            try{
                if(!int.TryParse(Path.GetFileNameWithoutExtension(path),out int pid)||pid<=0)continue;
                using var f=OpenRead(path);if(f.Length>96*1024)continue;
                var s=JsonSerializer.Deserialize<ClaudeSession>(f,Json);
                if(s==null||s.Pid!=pid||s.Kind is "subagent" or "background" || !Guid.TryParse(s.SessionId,out var id))continue;
                using var proc=Process.GetProcessById(pid);
                if(!proc.ProcessName.Equals("claude",StringComparison.OrdinalIgnoreCase)||
                   (s.ProcStart!=0 && s.ProcStart!=proc.StartTime.ToFileTimeUtc()) || proc.HasExited)continue;
                string session=id.ToString("D");
                if(!seen.Add(session))continue;
                long at=s.StatusUpdatedAt>0?s.StatusUpdatedAt:s.UpdatedAt;
                if(at<=0)at=s.StartedAt;
                string state=ClaudeState(s.Status);
                if(state=="idle" && Ended(session,at))state="done";
                desktop.Remove(session,out var saved);
                string name=TaskLabels.Title(s.Name);
                string cwd=TaskLabels.Project(s.Cwd);
                signals.Add(new(state,at,at,cwd!=""?cwd:saved?.Project??"",name!=""?name:saved?.Title??"",
                    state=="working"&&s.Status=="thinking"?"analysis":""){Conversation=saved?.Conversation??Guid.Empty});
            } catch(Exception ex)when(LocalError(ex)){ }
        }
        if(claudeEnds.Count>96)claudeEnds.Clear();
        return Board(signals.Concat(desktop.Values),now,signals.Count);
    }

    internal static string ClaudeState(string? status)=>status?.ToLowerInvariant() switch {
        "working" or "running" or "busy" or "active" or "thinking" or "processing" or "responding"=>"working",
        "permission" or "awaiting_permission" or "permission_required" or "waiting_for_permission" or
            "waiting_for_approval" or "needs_permission" or "approval_required" or "pending_approval"=>"approval",
        "waiting" or "waiting_for_input" or "waiting_for_user" or "awaiting_input" or "needs_input" or "blocked" or "asking"=>"input",
        "idle" or "ready"=>"idle","complete" or "completed" or "done"=>"done",
        "aborted" or "stopped" or "interrupted"=>"stopped","failed" or "error"=>"error",_=>"unknown"
    };

    // Idle also describes a newly-opened shell. Confirm a finished answer by stop_reason and time.
    private bool Ended(string id,long at)
    {
        if(claudeEnds.TryGetValue(id,out var hit) && hit.Tick==at)return hit.End;
        bool result=false;
        try{
            var dirs=new DirectoryInfo(Path.Combine(ClaudeDir,"projects"));
            foreach(var dir in dirs.EnumerateDirectories("*",new EnumerationOptions{
                IgnoreInaccessible=true,AttributesToSkip=FileAttributes.ReparsePoint})){
                string path=Path.Combine(dir.FullName,id+".jsonl");
                if(!File.Exists(path))continue;
                using var stream=OpenRead(path);
                int amount=(int)Math.Min(stream.Length,256*1024);
                var buffer=ArrayPool<byte>.Shared.Rent(Math.Max(1,amount));
                try{
                    var tail=buffer.AsSpan(0,amount);
                    stream.Position=stream.Length-amount;
                    stream.ReadExactly(tail);
                    while(tail.Length>0){
                        int pos=tail.LastIndexOf((byte)10);
                        var line=tail[(pos+1)..];
                        if(line.IndexOf("\"stop_reason\""u8)>=0 && IsEnd(line,at) is bool end){
                            result=end;break;
                        }
                        if(pos<0)break;
                        tail=tail[..pos];
                    }
                }finally{ArrayPool<byte>.Shared.Return(buffer,true);}
                break;
            }
        }catch(Exception ex)when(LocalError(ex)){}
        claudeEnds[id]=(at,result);
        return result;
    }

    internal static bool? IsEnd(ReadOnlySpan<byte> line,long at)
    {
        bool assistant=false,end=false,error=false;
        long stamp=0;
        try{
            var r=new Utf8JsonReader(line);
            while(r.Read()){
                if(r.TokenType!=JsonTokenType.PropertyName||r.CurrentDepth!=1)continue;
                if(r.ValueTextEquals("type"u8))assistant=r.Read()&&r.ValueTextEquals("assistant"u8);
                else if(r.ValueTextEquals("timestamp"u8)&&r.Read()&&r.TryGetDateTimeOffset(out var ts))stamp=ts.ToUnixTimeMilliseconds();
                else if(r.ValueTextEquals("isApiErrorMessage"u8))error=r.Read()&&r.TokenType==JsonTokenType.True;
                else if(r.ValueTextEquals("message"u8)&&r.Read()&&r.TokenType==JsonTokenType.StartObject){
                    while(r.Read()&&r.TokenType==JsonTokenType.PropertyName){
                        bool key=r.ValueTextEquals("stop_reason"u8);
                        if(!r.Read())break;
                        if(key&&r.TokenType==JsonTokenType.String)end=r.ValueTextEquals("end_turn"u8);
                        r.Skip();
                    }
                }else r.Skip();
            }
        }catch(JsonException){return null;}catch(InvalidOperationException){return null;}
        return assistant ? end&&!error&&Math.Abs(at-stamp)<=120_000 : null;
    }

    private Provider Gemini(long now)
    {
        var rows=new Dictionary<string,Signal>(StringComparer.OrdinalIgnoreCase);
        bool valid=false;
        foreach(string sub in new[]{"antigravity-cli","antigravity","antigravity-ide"}){
            string file=Path.Combine(GeminiDir,sub,"conversation_summaries.db");
            if(!File.Exists(file))continue;
            try{
                if(ReadAntigravity(file,now,rows))valid=true;
            }catch(Exception e)when(LocalError(e)){}
        }
        Provider provider=!valid?new(Unavailable,[]):Board(rows.Values,now);
        return provider with {OpenProject=CurrentIdeFolder()};
    }

    private static string CurrentIdeFolder()
    {
        using var monitor=Process.GetCurrentProcess();
        var folders=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(string name in new[]{"Antigravity IDE","Antigravity"}){
            foreach(var p in Process.GetProcessesByName(name)){
                using(p)try{
                    if(p.SessionId!=monitor.SessionId||p.MainWindowHandle==0||p.MainModule?.FileName is not string exe)continue;
                    if(FileVersionInfo.GetVersionInfo(exe) is not {ProductName:"Antigravity IDE" or "Antigravity",CompanyName:"Google LLC"})continue;
                    var folder=TaskLabels.IdeFolder(p.MainWindowTitle);
                    if(folder!="")folders.Add(folder);
                }catch(Exception ex)when(LocalError(ex)){}
            }
        }
        return folders.Count==1?folders.First():"";
    }

    // The IDE may import CLI records without the title. Count each conversation
    // once, keep the latest lifecycle and fill missing metadata from the other copy.
    internal static Signal Combine(Signal a,Signal b)
    {
        if(a.At<b.At)(a,b)=(b,a);
        return a with {Project=a.Project==""?b.Project:a.Project,Title=a.Title==""?b.Title:a.Title};
    }

    // Local named tasks only. Do not select preview or raw_summary.
    private static bool ReadAntigravity(string file,long now,Dictionary<string,Signal> output)
    {
        const string sql="""
            SELECT status, not_fully_idle, killed,
                   CAST(strftime('%s',last_modified_time) AS INTEGER),
                   CAST(strftime('%s',last_user_input_time) AS INTEGER),
                   title, workspace_uris, conversation_id
            FROM conversation_summaries
            WHERE nesting_depth=0 AND status IS NOT NULL AND status<>''
            ORDER BY last_modified_time DESC LIMIT 48
            """;
        return Query(file,sql,statement=>{
            string raw=Text(statement,0);
            bool pending=sqlite3_column_int64(statement,1)!=0, killed=sqlite3_column_int64(statement,2)!=0;
            long last=sqlite3_column_int64(statement,3)*1000L,first=sqlite3_column_int64(statement,4)*1000L;
            if(last<=0 || last>now+60_000)return;
            string state=GeminiState(raw,pending,killed);
            if(state is "working" or "approval" or "input" && now-last>20*Minute){
                if(now-last>60*Minute)return;
                state="stale";
            }
            string id=Text(statement,7);
            if(id.Length==0)return;
            var item=new Signal(state,last,first>0 && first<=last && last-first<=24*3600_000L ? first:0,
                TaskLabels.Workspace(Text(statement,6)),TaskLabels.Title(Text(statement,5)));
            output[id]=output.TryGetValue(id,out var prior)?Combine(prior,item):item;
        });
    }

    private static string Text(nint statement,int column)=>Marshal.PtrToStringUTF8(sqlite3_column_text(statement,column))??"";
    private static bool Query(string file,string sql,Action<nint> read)
    {
        if(!File.Exists(file))return false;
        nint db=0,statement=0;
        try {
            const int readOnly=1;
            if(sqlite3_open_v2(file,out db,readOnly,0)!=0)return false;
            if(sqlite3_prepare_v2(db,sql,-1,out statement,0)!=0)return false;
            int rc;
            while((rc=sqlite3_step(statement))==100)read(statement);
            return rc==101;
        } finally {
            if(statement!=0)sqlite3_finalize(statement);
            if(db!=0)sqlite3_close(db);
        }
    }

    internal static string GeminiState(string value,bool pending,bool killed)
    {
        if(killed)return "stopped";
        const string prefix="CASCADE_RUN_STATUS_";
        string name=value.StartsWith(prefix,StringComparison.Ordinal)?value[prefix.Length..]:value;
        return name switch {
            "RUNNING" or "BUSY" or "IN_PROGRESS" or "STREAMING" or "STARTING" or "WORKING"=>"working",
            "WAITING_FOR_APPROVAL" or "PENDING_APPROVAL" or "WAITING_FOR_PERMISSION" or "AWAITING_APPROVAL"=>"approval",
            "BLOCKED" or "WAITING_FOR_USER" or "WAITING_FOR_USER_INPUT" or "WAITING_FOR_USER_ACTION" or "AWAITING_USER_INPUT"=>"input",
            "IDLE"=>pending?"unknown":"idle","COMPLETED" or "DONE" or "FINISHED"=>"done",
            "ERROR" or "FAILED"=>"error","STOPPED" or "ABORTED" or "CANCELLED" or "CANCELED"=>"stopped",_=>"unknown"
        };
    }

    private const string SQLite="winsqlite3.dll";
    [DllImport(SQLite,ExactSpelling=true,CallingConvention=CallingConvention.Cdecl)]
    private static extern int sqlite3_open_v2([MarshalAs(UnmanagedType.LPUTF8Str)]string name,out nint db,int flags,nint vfs);
    [DllImport(SQLite,ExactSpelling=true,CallingConvention=CallingConvention.Cdecl)]
    private static extern int sqlite3_prepare_v2(nint db,[MarshalAs(UnmanagedType.LPUTF8Str)]string sql,int length,out nint statement,nint tail);
    [DllImport(SQLite,ExactSpelling=true,CallingConvention=CallingConvention.Cdecl)]
    private static extern int sqlite3_step(nint statement);
    [DllImport(SQLite,ExactSpelling=true,CallingConvention=CallingConvention.Cdecl)]
    private static extern nint sqlite3_column_text(nint statement,int index);
    [DllImport(SQLite,ExactSpelling=true,CallingConvention=CallingConvention.Cdecl)]
    private static extern long sqlite3_column_int64(nint statement,int index);
    [DllImport(SQLite,ExactSpelling=true,CallingConvention=CallingConvention.Cdecl)]
    private static extern int sqlite3_finalize(nint statement);
    [DllImport(SQLite,ExactSpelling=true,CallingConvention=CallingConvention.Cdecl)]
    private static extern int sqlite3_close(nint db);
}
