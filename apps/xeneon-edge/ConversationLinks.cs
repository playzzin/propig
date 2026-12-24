using System.Diagnostics;
using System.IO.Pipes;
using System.Security.Cryptography;
using System.Security.Principal;

// The WebView sees opaque, monitor-lifetime keys, never a raw conversation ID.
// Only the native dashboard resolves a key, using a same-user, local pipe.
// The monitor has no command to activate a window or start an app.
internal static class ConversationLinks
{
    private static readonly byte[] Secret=RandomNumberGenerator.GetBytes(32);
    internal static string Key(Guid id)=>Convert.ToHexString(HMACSHA256.HashData(Secret,id.ToByteArray()).AsSpan(0,16));
    internal static bool Supported(string app)=>app is "codex" or "claude";
    internal static Uri? Destination(string app,Guid id)=>id==Guid.Empty?null:app switch {
        "codex"=>new Uri($"codex://threads/{id:D}"),
        "claude"=>new Uri($"claude://code/continue?session=local_{id:D}"),
        _=>null
    };

    private static string Name()
    {
        using var current=Process.GetCurrentProcess();
        return $"XeneonEdge.Conversations.v1.{current.SessionId}";
    }
    private const PipeOptions Options=PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly;

    // Exactly one provider byte, a 16-byte key and a 16-byte answer.
    internal static async Task Serve(Func<string,string,Guid> resolve,CancellationToken stop,string? testPipe=null)
    {
        string name=testPipe??Name();
        while(!stop.IsCancellationRequested){
            try{
                using var server=new NamedPipeServerStream(name,PipeDirection.InOut,1,PipeTransmissionMode.Byte,Options);
                await server.WaitForConnectionAsync(stop).ConfigureAwait(false);
                using var limit=CancellationTokenSource.CreateLinkedTokenSource(stop);
                limit.CancelAfter(1800);
                var request=new byte[17];
                await server.ReadExactlyAsync(request,limit.Token).ConfigureAwait(false);
                string app=request[0] switch {1=>"codex",2=>"claude",_=>""};
                Guid match=Supported(app)?resolve(app,Convert.ToHexString(request.AsSpan(1))):Guid.Empty;
                await server.WriteAsync(match.ToByteArray(),limit.Token).ConfigureAwait(false);
            }catch(OperationCanceledException){}catch(Exception e)when(e is IOException or UnauthorizedAccessException){
                if(!stop.IsCancellationRequested)await Task.Delay(250).ConfigureAwait(false);
            }
        }
    }

    internal static async Task<Uri?> Resolve(string app,string? key,string? testPipe=null)
    {
        if(!Supported(app)||key is not {Length:32}||!key.All(char.IsAsciiHexDigit))return null;
        using var limit=new CancellationTokenSource(2200);
        using var client=new NamedPipeClientStream(".",testPipe??Name(),PipeDirection.InOut,Options,TokenImpersonationLevel.Identification);
        try{
            await client.ConnectAsync(limit.Token);
            byte[] request=new byte[17];
            request[0]=app=="codex"?(byte)1:(byte)2;
            Convert.FromHexString(key).CopyTo(request,1);
            await client.WriteAsync(request,limit.Token);
            var answer=new byte[16];
            await client.ReadExactlyAsync(answer,limit.Token);
            return Destination(app,new Guid(answer));
        }catch(Exception e)when(e is OperationCanceledException or IOException or UnauthorizedAccessException){return null;}
    }
}
