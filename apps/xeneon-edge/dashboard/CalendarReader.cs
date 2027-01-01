using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace XeneonDashboard;

// Stdio-only client. No chat turn, authorization material, server port, or model invocation.
// Used only until Google is linked directly. Reads events through the configured Google Calendar connector.
internal static class CalendarReader
{
    static string? Value(JsonElement obj,string name)=>obj.TryGetProperty(name,out var x)&&x.ValueKind==JsonValueKind.String?x.GetString():null;
    public static async Task<JsonElement> Read(string folder,CancellationToken stop)
    {
        string exe=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs","OpenAI","Codex","bin","codex.exe");
        if(!File.Exists(exe))throw new FileNotFoundException();
        var p=new ProcessStartInfo(exe){
            UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=folder,
            RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,
            StandardInputEncoding=new UTF8Encoding(false),StandardOutputEncoding=Encoding.UTF8
        };
        p.ArgumentList.Add("app-server");p.ArgumentList.Add("--listen");p.ArgumentList.Add("stdio://");
        using var proc=Process.Start(p)??throw new IOException();
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(stop);
        limit.CancelAfter(TimeSpan.FromSeconds(70));
        var token=limit.Token;
        int seq=0;
        var drain=proc.StandardError.BaseStream.CopyToAsync(Stream.Null,token);
        async Task SendAsync(object packet){
            await proc.StandardInput.WriteLineAsync(JsonSerializer.Serialize(packet).AsMemory(),token);
            await proc.StandardInput.FlushAsync(token);
        }
        async Task<JsonElement> Rpc(string method,object args)
        {
            int msg=++seq;
            await SendAsync(new{id=msg,method,@params=args});
            while(true){
                var line=await proc.StandardOutput.ReadLineAsync(token)??throw new EndOfStreamException();
                using var parsed=JsonDocument.Parse(line);
                var data=parsed.RootElement;
                if(!data.TryGetProperty("id",out var id))continue;
                if(data.TryGetProperty("method",out _))throw new UnauthorizedAccessException();
                if(id.ValueKind!=JsonValueKind.Number||id.GetInt32()!=msg)continue;
                if(!data.TryGetProperty("result",out var result))throw new InvalidDataException();
                return result.Clone();
            }
        }
        try{
            await Rpc("initialize",new{clientInfo=new{name="xeneon_calendar",title="XENEON EDGE Calendar",version="1.0"}});
            await SendAsync(new{method="initialized",@params=new{}});
            var init=await Rpc("thread/start",new{ephemeral=true,sandbox="read-only",cwd=folder});
            var threadId=init.GetProperty("thread").GetProperty("id").GetString()??throw new InvalidDataException();
            var range=CalendarFile.Range();
            var events=new List<CalendarEvent>();
            var ids=new HashSet<string>();
            foreach(string cal in new[]{"primary",CalendarFile.Korea}){
                bool holiday=cal==CalendarFile.Korea;
                string? cursor=null;
                var visited=new HashSet<string>();
                do{
                    var args=new Dictionary<string,object>{
                        ["calendar_id"]=cal,["timezone_str"]="Asia/Seoul",["max_results"]=250,
                        ["time_min"]=range.start+"T00:00:00+09:00",["time_max"]=range.end+"T00:00:00+09:00"};
                    if(cursor!=null)args["next_page_token"]=cursor;
                    var reply=await Rpc("mcpServer/tool/call",new{threadId,server="codex_apps",tool="google_calendar.search_events",arguments=args});
                    if(reply.TryGetProperty("isError",out var failed)&&failed.ValueKind==JsonValueKind.True)throw new UnauthorizedAccessException();
                    var list=reply.GetProperty("structuredContent");
                    foreach(var item in list.GetProperty("events").EnumerateArray()){
                        if(Value(item,"status")=="cancelled"||Value(item,"my_response_status")=="declined")continue;
                        string? start=Value(item,"start_date")??Value(item,"start");
                        string? end=Value(item,"end_date")??Value(item,"end");
                        if(string.IsNullOrWhiteSpace(start)||string.IsNullOrWhiteSpace(end))continue;
                        string title=(Value(item,"summary")??Value(item,"display_title")??"일정").Trim();
                        if(title.Length==0)title="제목 없는 일정";
                        if(title.Length>220)title=title[..219]+"…";
                        var key=CalendarFile.Occurrence(Value(item,"id")??title,start,holiday);
                        if(ids.Add(key))events.Add(new(key,title,start,end,holiday));
                    }
                    cursor=Value(list,"next_page_token");
                    if(string.IsNullOrWhiteSpace(cursor))cursor=null;
                    if(cursor!=null&&(!visited.Add(cursor)||visited.Count>50))throw new InvalidDataException();
                }while(cursor!=null);
            }
            return await CalendarFile.Write(folder,range,events,token);
        }finally{
            try{proc.StandardInput.Close();}catch{}
            try{
                using var wait=new CancellationTokenSource(2500);
                await proc.WaitForExitAsync(wait.Token);
            }catch{try{if(!proc.HasExited)proc.Kill(entireProcessTree:true);}catch{}}
            try{await drain.WaitAsync(TimeSpan.FromSeconds(1));}catch{}
        }
    }
}