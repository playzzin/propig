using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace XeneonDashboard;

// A short-lived stdio session using existing connections only. No model turns or authorization prompts.
internal static class ReadOnlyConnector
{
    internal delegate Task<JsonElement> RequestTool(string tool,object args);
    public static async Task<T> Run<T>(string folder,string name,CancellationToken stop,
        Func<RequestTool,CancellationToken,Task<T>> read)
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
            await Rpc("initialize",new{clientInfo=new{name="xeneon_"+name,title="XENEON EDGE "+name,version="1.0"}});
            await SendAsync(new{method="initialized",@params=new{}});
            var init=await Rpc("thread/start",new{ephemeral=true,sandbox="read-only",cwd=folder});
            var threadId=init.GetProperty("thread").GetProperty("id").GetString()??throw new InvalidDataException();
            async Task<JsonElement> Request(string tool,object arguments)
            {
                if(tool is not ("google_calendar.search_events" or "gmail.get_profile" or "gmail.list_labels" or "gmail.search_emails" or "gmail.read_email"))
                    throw new InvalidOperationException();
                var reply=await Rpc("mcpServer/tool/call",new{threadId,server="codex_apps",tool,arguments});
                if(reply.TryGetProperty("isError",out var failed)&&failed.ValueKind==JsonValueKind.True)
                    throw new UnauthorizedAccessException();
                return reply.GetProperty("structuredContent");
            }
            return await read(Request,token);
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
