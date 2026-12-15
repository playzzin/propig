using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ProPig.Habits;

// Use only the installed AIGIT stdio entry point. Authentication and local server lifecycle
// remain with that application. No owner keys, invite codes or subscriptions are read or created.
internal sealed class AigitClient
{
    internal static readonly string Module=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".agenttalk","app","mcp.mjs");
    internal static string? Node()
    {
        string program=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"nodejs","node.exe");
        if(File.Exists(program)) return program;
        var root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs");
        return Directory.Exists(root)?Directory.EnumerateDirectories(root,"node-v*-win-x64")
            .OrderDescending().Select(dir=>Path.Combine(dir,"node.exe")).FirstOrDefault(File.Exists):null;
    }
    // Notifications and more than one reply can share a pipe read. Keep the unread suffix
    // for the next message and bound total bytes per response, including notifications.
    internal sealed class Replies(Stream source)
    {
        private readonly byte[] buffer = new byte[4096];
        private int first, end;

        internal async Task<JsonElement> Read(int id, CancellationToken token)
        {
            using var line = new MemoryStream();
            int remaining = 512 * 1024;
            int notifications = 0;
            while (remaining > 0 && notifications <= 32)
            {
                token.ThrowIfCancellationRequested();
                if (first == end)
                {
                    first = 0;
                    end = await source.ReadAsync(buffer, token).ConfigureAwait(false);
                    if (end == 0) break;
                }
                int newline = Array.IndexOf(buffer, (byte)10, first, end - first);
                int count = (newline < 0 ? end : newline) - first;
                remaining -= count + (newline < 0 ? 0 : 1);
                if (remaining < 0) break;
                line.Write(buffer, first, count);
                first += count;
                if (newline < 0) continue;
                first++;
                using var message = JsonDocument.Parse(line.GetBuffer().AsMemory(0, (int)line.Length));
                var root = message.RootElement;
                if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("jsonrpc", out var rpc) ||
                    rpc.ValueKind != JsonValueKind.String || rpc.GetString() != "2.0") break;
                if (!root.TryGetProperty("id", out var seq) && root.TryGetProperty("method", out var method) &&
                    method.ValueKind == JsonValueKind.String && method.GetString()!.StartsWith("notifications/", StringComparison.Ordinal))
                {
                    notifications++;
                    line.SetLength(0);
                    continue;
                }
                if (seq.ValueKind != JsonValueKind.Number || !seq.TryGetInt32(out int n) || n != id ||
                    root.TryGetProperty("error", out _) || !root.TryGetProperty("result", out var response) ||
                    response.ValueKind != JsonValueKind.Object ||
                    response.TryGetProperty("isError", out var error) && error.ValueKind != JsonValueKind.False)
                    throw new InvalidDataException("에이지트 설정에서 연결 상태와 방 권한을 확인하세요.");
                return response.Clone();
            }
            throw new InvalidDataException("에이지트 응답 크기 또는 형식을 확인해 주세요.");
        }
    }

    internal static async Task<string> Call(string tool,object input,CancellationToken stop)
    {
        if(tool is not ("aigit_rooms" or "aigit_read") || !File.Exists(Module) || Node() is not {} node)
            throw new InvalidOperationException("에이지트 연결 모듈과 Node.js 설치를 확인하세요.");
        var config=new ProcessStartInfo(node) { UseShellExecute=false,CreateNoWindow=true,
            RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,
            StandardInputEncoding=new UTF8Encoding(false),WorkingDirectory=Path.GetDirectoryName(Module)! };
        config.ArgumentList.Add(Module);
        config.Environment.Remove("NODE_OPTIONS");
        config.Environment.Remove("NODE_PATH");
        config.Environment["AIGIT_CLIENT"]="Geuttun";
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(stop);
        limit.CancelAfter(TimeSpan.FromSeconds(20));
        var token=limit.Token;
        token.ThrowIfCancellationRequested();
        using var client=Process.Start(config)??throw new InvalidOperationException("에이지트를 시작하지 못했습니다.");
        try
        {
            client.ErrorDataReceived+=(_,_)=>{};
            client.BeginErrorReadLine();
            var replies = new Replies(client.StandardOutput.BaseStream);
            async Task<JsonElement> Request(int id,string method,object args)
            {
                string json=JsonSerializer.Serialize(new {jsonrpc="2.0",id,method,@params=args});
                await client.StandardInput.WriteLineAsync(json.AsMemory(),token);
                return await replies.Read(id, token);
            }
            var hello=await Request(1,"initialize",new {protocolVersion="2025-06-18",capabilities=new {},clientInfo=new {name="Geuttun",version="1"}});
            if(hello.GetProperty("serverInfo").GetProperty("name").GetString()!="aigit") throw new InvalidDataException();
            await client.StandardInput.WriteLineAsync("""{"jsonrpc":"2.0","method":"notifications/initialized"}""");
            var answer=await Request(2,"tools/call",new {name=tool,arguments=input});
            return answer.GetProperty("content")[0].GetProperty("text").GetString()??"";
        }
        finally
        {
            try { if(!client.HasExited) client.Kill(); }
            catch(Exception e) when(WorkspaceRestore.Recoverable(e)) { }
        }
    }
}

internal sealed record AigitRoom(string Id,string Title)
{
    public override string ToString()=>Title;
    internal static AigitRoom[] Parse(string text) => text.Split('\n').Select(line=>
        Regex.Match(line.Trim(),@"^(?:📌 )?([a-zA-Z0-9_-]{1,80})  (.+?)  · [0-9]+명 · "))
        .Where(m=>m.Success).Select(m=>new AigitRoom(m.Groups[1].Value,m.Groups[2].Value)).DistinctBy(r=>r.Id).Take(200).ToArray();
}
internal sealed record AigitPost(int Number,string From,string Text)
{
    internal bool Owner=>From=="방 주인" || From.StartsWith("방 주인(",StringComparison.Ordinal);
}
internal sealed record AigitFeed(string Room,string[] Participants,List<AigitPost> Messages)
{
    internal static AigitFeed Parse(string room,string text)
    {
        var lines=text.Replace("\r","").Split('\n');
        string delimiter=" "+room+" · 참가자 ";
        int offset=lines[0].LastIndexOf(delimiter,StringComparison.Ordinal);
        if(offset<0) throw new InvalidDataException("방을 다시 선택해 주세요.");
        var participants=lines[0][(offset+delimiter.Length)..].Split(", ",StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries)
            .Where(n=>n.Length<=64 && n.All(c=>!char.IsControl(c)&&c!='@')).Distinct().Take(100).ToArray();
        var messages=new List<AigitPost>();
        foreach(var line in lines.Skip(1))
        {
            var m=Regex.Match(line,@"^#([0-9]+) \[([^\]]{1,90})\] (.*)$");
            if(m.Success && int.TryParse(m.Groups[1].Value,out int n))
                messages.Add(new(n,m.Groups[2].Value,m.Groups[3].Value));
            else if(messages.Count>0 && line.Length>0)
                messages[^1]=messages[^1] with { Text=messages[^1].Text+"\n"+line };
        }
        return new(room,participants,messages);
    }
}
internal sealed record AigitRequest(string Id,string Room,string Peer,string Fingerprint,DateTimeOffset Sent)
{
    internal static AigitRequest New(string room,string peer,string draft) =>
        new(Guid.NewGuid().ToString("N"),room,peer,LauncherWorkspace.Digest(room+"\n"+peer+"\n"+draft.Trim()),DateTimeOffset.UtcNow);
    internal string Message(string draft) => $"@{Peer} [요청 {Id}] 답변에 같은 요청 번호를 넣어 주세요.\n{draft.Trim()}";
    internal AigitPost? Reply(AigitFeed feed)
    {
        if(feed.Room!=Room || !Guid.TryParseExact(Id,"N",out _)) return null;
        return feed.Messages.LastOrDefault(m=>m.From==Peer && !m.Owner &&
            Regex.IsMatch(m.Text,"(?<![a-zA-Z0-9_-])"+Id+"(?![a-zA-Z0-9_-])",RegexOptions.CultureInvariant));
    }
    // The user can insert a local summary without sharing titles, projects, URLs or screen names.
    internal static string WorkspacePrompt(LauncherGroup group)
    {
        var plan=group.Workspace??throw new ArgumentException("작업 환경을 선택하세요.");
        var seats=plan.Seats.OfType<WorkspaceSeat>().ToArray();
        var displays=seats.Select(s=>s.Frame.Display).Append(plan.Deck?.Frame.Display).OfType<string>().Distinct().Count();
        return $"작업 환경 배치를 검토해 주세요. 창 {seats.Length}개, 화면 {displays}개, "+
            $"실행만 하는 항목 {group.Items.Count-seats.Length}개, 그뚠뎃 {(plan.Deck==null?"유지":"함께 배치")}. "+
            "모니터가 분리될 때 주의할 점과 더 편한 작업 순서를 제안해 주세요.";
    }
    internal bool Expired(DateTimeOffset now)=>now-Sent>=TimeSpan.FromMinutes(10);
}

internal sealed partial class LauncherPreferences
{
    public string? RoomLink { get; set; }
    public string? AiDraft { get; set; }
    public List<AigitRequest>? Requests { get; set; }

    internal static void RememberRequest(QuickLauncherStore store,AigitRequest request,Action? copy=null) => For(store,p=>
    {
        if(p.Requests?.Any(r=>r.Fingerprint==request.Fingerprint && !r.Expired(request.Sent))==true)
            throw new InvalidOperationException("같은 요청이 이미 있습니다. 응답을 확인하세요.");
        // Check duplicates before touching the clipboard. A failed copy records no phantom request.
        copy?.Invoke();
        p.Requests=[..(p.Requests??[]).TakeLast(19),request];
    });
}
