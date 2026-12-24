using System.Text;
using System.Text.Json;
using static ActivityMonitor;

internal static class ActivityChecks
{
    internal static async Task Run()
    {
        int count=0;
        void Check(bool ok,string label){
            if(!ok)throw new InvalidOperationException(label);
            count++;
        }
        const long now=1_800_000_000_000;
        Check(TaskLabels.Project(@"D:\Private\workspace\demo\")=="demo","project basename");
        Check(TaskLabels.Workspace("""["file:///C%3A/work/demo%20app"]""")=="demo app","workspace URI");
        Check(TaskLabels.Workspace("""["https://example.org/demo"]""")==""&&TaskLabels.Workspace("x")=="","unknown URI");
        Check(TaskLabels.Workspace("""["file:///D:/run-XyAb12","file:///D:/demo"]""")=="demo","skip transient runs");
        Check(TaskLabels.IdeFolder("file.cs - demo - Antigravity IDE")=="demo","IDE workspace only");
        Check(TaskLabels.IdeFolder("document.md - Antigravity IDE")==""&&TaskLabels.IdeFolder("Welcome - Antigravity IDE")==""&&
            TaskLabels.IdeFolder(@"D:\work\demo - Antigravity IDE")=="","no document name or path");
        foreach(string name in new[]{"a@example.org","https://example.org/a","sk-test123","ghp_private","password abc",
            "abc\u202ex","token=private",@"C:\work\demo","first\nsecond","<img>","0123456789012345"})
            Check(TaskLabels.Title(name)=="","unsafe title");
        Check(TaskLabels.Title("테스트 · 창 전환")=="테스트 · 창 전환","Korean title");
        Check(TaskLabels.Title(new string('가',60)).Length==49,"limited title");
        Check(TaskLabels.Phase("""{"timestamp":"x","type":"response_item","payload":{"type":"message","name":"build"}}"""u8)=="","ignore non-tools");
        Check(TaskLabels.Phase("""{"timestamp":"x","type":"response_item","payload":{"type":"function_call","name":"run_tests"}}"""u8)=="test","tests");
        Check(TaskLabels.Phase("""{"timestamp":"x","type":"response_item","payload":{"type":"custom_tool_call","name":"exec"}}"""u8)=="tool","opaque tool");
        Check(TaskLabels.Phase("""{"timestamp":"x","type":"response_item","payload":{"type":"reasoning"}}"""u8)=="analysis","reasoning");
        var b=Board([new("done",now),new("working",now-200,now-700,"app","Build"),new("approval",now-300),
            new("error",now+1_000_000),new("idle",now-4_000_000_000,0,"archive")],now);
        Check(b.Status is {State:"approval",Running:1,Approval:1}&&b.Tasks.Length==3&&b.Tasks[0].State=="approval","attention first");
        Check(!JsonSerializer.Serialize(b.Status).Contains("Build"),"no labels on approval channel");
        Check(Board([],now).Status.State=="idle","empty");
        var older=new Signal("working",now-2000,now-9000,"project","older");
        var newer=new Signal("working",now-4000,now-5000,"project","newer");
        Check(Board([older,newer],now).Tasks[0]==newer&&
            Board([older with {At=now-4800},newer],now).Tasks[0]==newer,"stable order while streaming");
        Check(Board([older,new("done",now-3000,0,TaskLabels.Project(@"C:\Temp"))],now).Tasks.Length==1,"skip unnamed temporary history");
        Check(Board([new("done",now-720_000)],now).Status.State=="idle","old completion");
        Check(Board([new("idle",now-720_000,0,"sample","record")],now).Tasks.Length==1,"retains named history");
        Check(Board(Enumerable.Range(1,20).Select(i=>new Signal("idle",now-i,0,"sample","log")),now).Tasks.Length==8,"bounded history");
        Check(GeminiState("CASCADE_RUN_STATUS_RUNNING",false,false)=="working"&&ClaudeState("waiting_for_permission")=="approval","session stages");
        Check(Combine(new("working",now-200,0,"","draft"),new("idle",now,0,"demo","")) is
            {State:"idle",Title:"draft",Project:"demo"},"merge imported Antigravity copy without resurrecting old work");
        using var stream=new FileStream(Path.GetTempFileName(),FileMode.Open,FileAccess.ReadWrite,
            FileShare.None,4096,FileOptions.DeleteOnClose);
        void Append(string line){
            stream.Position=stream.Length;
            stream.Write(Encoding.UTF8.GetBytes(line+"\n"));
            stream.Flush();
        }
        Append("""{"timestamp":"2026-12-01T10:00:00Z","type":"event_msg","payload":{"type":"task_started"}}""");
        Append("""{"timestamp":"2026-12-01T10:00:01Z","type":"response_item","payload":{"type":"custom_tool_call","name":"apply_patch"}}""");
        var edit=LatestEdge(stream,stream.Length,0);
        Check(edit is {State:"working",Phase:"edit",Since:>0},"turn start and stage");
        long prior=stream.Length;
        Append("""{"timestamp":"2026-12-01T10:00:03Z","type":"response_item","payload":{"type":"function_call","name":"build"}}""");
        var build=LatestEdge(stream,stream.Length,prior,edit);
        Check(build is {State:"working",Phase:"build"}&&build.Since==edit?.Since,"incremental phase");
        prior=stream.Length;
        Append("""{"timestamp":"2026-12-01T10:00:04Z","type":"event_msg","payload":{"type":"task_complete"}}""");
        Check(LatestEdge(stream,stream.Length,prior,build) is {State:"done",Phase:""},"finish clears tool");
        var a=new Signal("working",now,now-4000,"demo","same"){Conversation=Guid.NewGuid()};
        var other=a with {Conversation=Guid.NewGuid()};
        var local=a with {Conversation=Guid.NewGuid(),State="idle"};
        Snapshot snapshot=new(now,Board([a,other],now),Board([local],now),Board([],now));
        Check(a.ChatKey!=other.ChatKey&&a.ChatKey==(a with {At=now-1}).ChatKey,"stable unique chat keys");
        string json=JsonSerializer.Serialize(snapshot);
        Check(!json.Contains(a.Conversation.ToString())&&!json.Contains(local.Conversation.ToString())&&
            !json.Contains("Conversation")&&!json.Contains("://"),"private targets never serialized");
        Check(snapshot.Resolve("codex",other.ChatKey!)==other.Conversation&&
            snapshot.Resolve("claude",other.ChatKey!)==Guid.Empty,"no cross-app reuse");
        Check(ConversationLinks.Destination("gemini",a.Conversation)==null&&
            ConversationLinks.Destination("codex",Guid.Empty)==null,"unknown destinations");
        string pipe="xeneon-link-test-"+Guid.NewGuid().ToString("N");
        using var stop=new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var server=ConversationLinks.Serve((app,key)=>snapshot.Resolve(app,key),stop.Token,pipe);
        try{
            foreach(var task in new[]{other,a,other}){
                var result=await ConversationLinks.Resolve("codex",task.ChatKey,pipe);
                Check(result?.AbsoluteUri==$"codex://threads/{task.Conversation:D}","exact alternating destinations");
            }
            Check((await ConversationLinks.Resolve("claude",local.ChatKey,pipe))?.AbsoluteUri==
                $"claude://code/continue?session=local_{local.Conversation:D}","desktop session, no prompt");
            snapshot=snapshot with {Codex=Board([a],now)};
            Check(await ConversationLinks.Resolve("codex",other.ChatKey,pipe)==null,"removed row");
            Check(await ConversationLinks.Resolve("codex","codex://threads/new",pipe)==null,"reject link input");
        }finally{stop.Cancel();await server;}
        Console.WriteLine($"PASS {count} activity cases");
    }
}
