using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

bool preview = args is ["--preview"];
int port=preview ? 17836 : 17856;
using var single=new Mutex(true,$@"Local\XeneonEdgePanels_{port}",out bool first);
if(!first)return;
var builder=WebApplication.CreateSlimBuilder(new WebApplicationOptions {
    ContentRootPath=AppContext.BaseDirectory,Args=[]
});
builder.Logging.ClearProviders();
builder.WebHost.ConfigureKestrel(k=>{
    k.AddServerHeader=false;
    k.Limits.MaxConcurrentConnections=32;
    k.Limits.MaxRequestBodySize=512;
    k.Limits.RequestHeadersTimeout=TimeSpan.FromSeconds(5);
    k.Listen(IPAddress.Loopback,port);
});
using var local=new HttpClient(new SocketsHttpHandler {UseProxy=false,AllowAutoRedirect=false,UseCookies=false}) {
    BaseAddress=new Uri("http://127.0.0.1:17835/"),Timeout=TimeSpan.FromSeconds(3),MaxResponseContentBufferSize=16384
};
var app=builder.Build();
app.Use(async (ctx,next)=>{
    var r=ctx.Request;
    if(r.Host.Host!="127.0.0.1" || r.Host.Port!=port ||
        !(r.Method=="GET" || (r.Method=="POST" && r.Path=="/mixer/change"))){
        ctx.Response.StatusCode=404;return;
    }
    ctx.Response.Headers.CacheControl="no-store";
    ctx.Response.Headers["X-Content-Type-Options"]="nosniff";
    ctx.Response.Headers["Referrer-Policy"]="no-referrer";
    ctx.Response.Headers["Content-Security-Policy"]="default-src 'none'; style-src 'unsafe-inline'; script-src 'unsafe-inline'; connect-src 'self'";
    await next();
});
PanelEndpoints.Map(app,port,preview);
app.MapGet("/compute",()=>Results.Text(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"compute.html")),"text/html; charset=utf-8"));

// Read only these two fixed summaries from the already installed monitor.
foreach(string path in new[]{"data","activity/data"}){
    app.MapGet("/"+path,async (HttpContext ctx)=>{
        using var request=new HttpRequestMessage(HttpMethod.Get,path);
        if(path=="activity/data"){
            if(ctx.Request.Headers["X-Edge-Widget"]!="activity")return Results.NotFound();
            request.Headers.Add("X-Edge-Widget","activity");
        }
        ctx.Response.Headers["Cross-Origin-Resource-Policy"]="same-origin";
        try{
            using var response=await local.SendAsync(request,ctx.RequestAborted);
            if(response.IsSuccessStatusCode && response.Content.Headers.ContentType?.MediaType=="application/json"){
                byte[] bytes=await response.Content.ReadAsByteArrayAsync(ctx.RequestAborted);
                return Results.Bytes(bytes,"application/json");
            }
        }catch(Exception e) when(e is HttpRequestException or OperationCanceledException){}
        return Results.StatusCode(503);
    });
}
try{await app.RunAsync();}
catch(IOException){return;}
