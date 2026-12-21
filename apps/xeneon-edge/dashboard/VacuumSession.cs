using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace XeneonDashboard;

// Authorization is separate from the TV webhook and the Android/Phone Link sessions.
// No bearer, refresh token, callback, house id or account name is sent to the WebView.
sealed class VacuumSession(string path,Uri origin,bool forRoom=false) : IDisposable
{
    string Client=>forRoom?"http://127.0.0.1:18763/xeneon-room/":"http://127.0.0.1:18762/xeneon-robot/";
    readonly byte[] purpose=Encoding.UTF8.GetBytes((forRoom?"Xeneon.Room.v1 ":"Xeneon.X1.v1 ")+origin.AbsoluteUri);
    readonly HttpClient client=new(new HttpClientHandler{
        AllowAutoRedirect=false,UseCookies=false,UseProxy=false
    }){BaseAddress=origin,Timeout=TimeSpan.FromSeconds(6),MaxResponseContentBufferSize=16_384};
    string? access;
    long expires;
    internal bool Linked=>File.Exists(path);
    public void Dispose()=>client.Dispose();

    static string Url64(byte[] value)=>Convert.ToBase64String(value).TrimEnd('=').Replace('+','-').Replace('/','_');
    static bool Valid(string? value)=>value is {Length:>=16 and <4096}&&value.All(c=>char.IsAsciiLetterOrDigit(c)||c is '-' or '_' or '.');

    async Task Exchange(Dictionary<string,string> fields,bool first,CancellationToken ct){
        fields["client_id"]=Client;
        using var content=new FormUrlEncodedContent(fields);
        using var response=await client.PostAsync("/auth/token",content,ct);
        if(response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.BadRequest)throw new UnauthorizedAccessException();
        response.EnsureSuccessStatusCode();
        using var doc=JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(ct));
        var root=doc.RootElement;
        string? token=root.GetProperty("access_token").GetString();
        if(!Valid(token))throw new JsonException();
        int seconds=Math.Clamp(root.GetProperty("expires_in").GetInt32(),45,3600);
        if(first){
            string? refresh=root.GetProperty("refresh_token").GetString();
            if(!Valid(refresh))throw new JsonException();
            byte[] clear=Encoding.UTF8.GetBytes(refresh!);
            try{
                byte[] secret=ProtectedData.Protect(clear,purpose,DataProtectionScope.CurrentUser);
                await File.WriteAllBytesAsync(path+".new",secret,ct);
                File.Move(path+".new",path,true);
            }finally{CryptographicOperations.ZeroMemory(clear);}
        }
        access=token;
        expires=Environment.TickCount64+(seconds-30)*1000L;
    }

    // Only the explicit connection action opens the system browser. The callback is
    // loopback-only, short lived, tied to a single random state and PKCE verifier.
    internal async Task Authorize(CancellationToken ct){
        using var callback=new HttpListener();
        callback.Prefixes.Add(Client);
        callback.Start();
        var state=Url64(RandomNumberGenerator.GetBytes(32));
        var verifier=Url64(RandomNumberGenerator.GetBytes(48));
        var challenge=Url64(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        string app=Uri.EscapeDataString(Client);
        var target=new Uri(origin,$"/auth/authorize?response_type=code&client_id={app}&redirect_uri={app}&state={state}&code_challenge={challenge}&code_challenge_method=S256");
        using var browser=Process.Start(new ProcessStartInfo(target.AbsoluteUri){UseShellExecute=true});
        while(true){
            var hit=await callback.GetContextAsync().WaitAsync(ct);
            using var result=hit.Response;
            result.Headers["Cache-Control"]="no-store";
            result.Headers["Referrer-Policy"]="no-referrer";
            var request=hit.Request;
            if(request.HttpMethod!="GET"||!request.RemoteEndPoint.Address.Equals(IPAddress.Loopback)||
               request.Url?.GetLeftPart(UriPartial.Path)!=Client||request.QueryString["state"]!=state){
                result.StatusCode=400;continue;
            }
            var code=request.QueryString["code"];
            if(!Valid(code)){result.StatusCode=400;throw new UnauthorizedAccessException();}
            await Exchange(new(){["grant_type"]="authorization_code",["code"]=code!,["code_verifier"]=verifier},true,ct);
            result.ContentType="text/plain; charset=utf-8";
            await result.OutputStream.WriteAsync(Encoding.UTF8.GetBytes(forRoom?
                "제논엣지 10번에서 우리 집 상태를 확인하세요. 이 창은 닫아도 됩니다.":
                "제논엣지에 Home Assistant를 연결했어요. 10번에서 X1 상태를 확인하세요."),ct);
            return;
        }
    }

    internal async Task<string> Read(string template,CancellationToken ct){
        if(access==null||expires<=Environment.TickCount64){
            if(new FileInfo(path) is not {Exists:true,Length:>0 and <8192})throw new UnauthorizedAccessException();
            var clear=ProtectedData.Unprotect(await File.ReadAllBytesAsync(path,ct),purpose,DataProtectionScope.CurrentUser);
            try{
                var refresh=Encoding.UTF8.GetString(clear);
                if(!Valid(refresh))throw new UnauthorizedAccessException();
                await Exchange(new(){["grant_type"]="refresh_token",["refresh_token"]=refresh},false,ct);
            }finally{CryptographicOperations.ZeroMemory(clear);}
        }
        using var request=new HttpRequestMessage(HttpMethod.Post,"/api/template");
        request.Content=new StringContent(JsonSerializer.Serialize(new{template}),Encoding.UTF8,"application/json");
        request.Headers.Authorization=new("Bearer",access);
        using var response=await client.SendAsync(request,ct);
        if(response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized){
            access=null;throw new UnauthorizedAccessException();
        }
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(ct);
    }
}
