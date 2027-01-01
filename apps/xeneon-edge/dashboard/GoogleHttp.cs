using System.Net;
using System.Text;
using System.Text.Json;
namespace XeneonDashboard;

internal sealed class TaskLinkIssue(string reason):Exception(reason) {public string Code=>Message;}

// One authorized channel for Google Tasks and Calendar.
// `soft` is raised when the user edits something on the display. It stops reads at once, but a
// write that has started always runs to its answer so the result can be recorded. Only `hard`
// (timeout or shutdown) may interrupt a write.
internal sealed class GoogleHttp(Func<CancellationToken,Task<string>> bearer,CancellationToken hard,HttpMessageHandler? handler=null)
{
    internal static HttpMessageHandler? Transport=null; // Set only by the isolated checks.
    static readonly Lazy<HttpClient> Shared=new(()=>Build(Transport??new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false,AutomaticDecompression=DecompressionMethods.All}));
    static HttpClient Build(HttpMessageHandler channel)=>new(channel){Timeout=TimeSpan.FromSeconds(22),MaxResponseContentBufferSize=4*1024*1024};
    readonly HttpClient client=handler==null?Shared.Value:Build(handler);
    public static string Enc(string part)=>Uri.EscapeDataString(part);
    public static string? Text(JsonElement obj,string name)=>
        obj.ValueKind==JsonValueKind.Object&&obj.TryGetProperty(name,out var x)&&x.ValueKind==JsonValueKind.String?x.GetString():null;

    public async Task<JsonElement> Call(HttpMethod method,string uri,object? data,CancellationToken soft)
    {
        using var either=CancellationTokenSource.CreateLinkedTokenSource(hard,soft);
        var ct=method==HttpMethod.Get?either.Token:hard;
        try{
            using var message=new HttpRequestMessage(method,uri);
            message.Headers.Authorization=new("Bearer",await bearer(ct));
            if(data!=null)message.Content=new StringContent(JsonSerializer.Serialize(data),Encoding.UTF8,"application/json");
            using var response=await client.SendAsync(message,ct);
            var body=await response.Content.ReadAsByteArrayAsync(ct);
            if(response.IsSuccessStatusCode)return body.Length==0?default:JsonSerializer.Deserialize<JsonElement>(body);
            if((int)response.StatusCode>=500)throw new HttpRequestException("Google "+(int)response.StatusCode);
            throw new TaskLinkIssue(Reason(response.StatusCode,body));
        }catch(OperationCanceledException)when(!ct.IsCancellationRequested){
            throw new HttpRequestException("timeout");
        }
    }
    // Pages the standard { items, nextPageToken } shape shared by both services.
    public async Task Pages(string uri,Action<JsonElement> visit,CancellationToken soft)
    {
        var tokens=new HashSet<string>();
        string? token=null;
        do{
            var data=await Call(HttpMethod.Get,uri+(token==null?"":"&pageToken="+Enc(token)),null,soft);
            if(data.ValueKind==JsonValueKind.Object&&data.TryGetProperty("items",out var rows)&&rows.ValueKind==JsonValueKind.Array)
                foreach(var row in rows.EnumerateArray())visit(row);
            token=Text(data,"nextPageToken");
            if(string.IsNullOrEmpty(token))return;
            if(!tokens.Add(token)||tokens.Count>350)throw new InvalidDataException();
        }while(true);
    }
    static string Reason(HttpStatusCode status,byte[] body)
    {
        switch(status){
            case HttpStatusCode.Unauthorized:return "auth";
            case HttpStatusCode.NotFound or HttpStatusCode.Gone:return "gone";
            case HttpStatusCode.Conflict:return "exists";
            case HttpStatusCode.TooManyRequests:return "busy";
            case HttpStatusCode.Forbidden:break;
            default:return "rejected";
        }
        var text=Encoding.UTF8.GetString(body);
        bool Says(params string[] words)=>words.Any(w=>text.Contains(w,StringComparison.OrdinalIgnoreCase));
        if(Says("accessNotConfigured","SERVICE_DISABLED"))return "api";
        if(Says("insufficientPermissions","SCOPE_INSUFFICIENT"))return "scope";
        if(Says("rateLimitExceeded","RATE_LIMIT_EXCEEDED","quotaExceeded"))return "busy";
        return "rejected";
    }
}
