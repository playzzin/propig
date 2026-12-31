using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;

internal static class PanelEndpoints
{
    static readonly string RequestKey = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));

    internal static void Map(WebApplication app, int port, bool preview)
    {
        foreach (string path in new[] { "approvals","network","mixer" })
        {
            string file = Path.Combine(AppContext.BaseDirectory, path + ".html");
            app.MapGet("/" + path, () => Results.Text(File.ReadAllText(file), "text/html; charset=utf-8"));
        }

        var network = new LinkMonitor();
        var cloud = new DriveUsage();
        var mixer = new OutputMixer();
        app.MapGet("/network/data", (HttpContext ctx) => {
            if (!ReadPanel(ctx,"network")) return Results.NotFound();
            return Results.Json(network.Read());
        });
        app.MapGet("/network/storage", async (HttpContext ctx) => {
            if (!ReadPanel(ctx,"network")) return Results.NotFound();
            return Results.Json(await cloud.ReadAsync());
        });
        app.MapGet("/mixer/data", (HttpContext ctx) => {
            if (!ReadPanel(ctx,"mixer")) return Results.NotFound();
            return Results.Json(new { key=RequestKey, audio=mixer.Read() });
        });
        // Only the local mixer page can send changes. Read-only preview never calls a setter.
        app.MapPost("/mixer/change", async (HttpContext ctx) => {
            var r=ctx.Request;
            if (!ReadPanel(ctx,"mixer") || r.Headers["X-Panel-Key"]!=RequestKey
                || r.Headers.Origin!=$"http://127.0.0.1:{port}" || !r.HasJsonContentType())
                return Results.NotFound();
            if (r.ContentLength is null or <=0 or >512) return Results.BadRequest();
            if (ctx.Features.Get<IHttpMaxRequestBodySizeFeature>() is {IsReadOnly:false} limits)
                limits.MaxRequestBodySize=512;
            MixerChange? change;
            try { change=await r.ReadFromJsonAsync<MixerChange>(); }
            catch (Exception ex) when (ex is JsonException or IOException) {return Results.BadRequest();}
            if(change is null || change.Id is not {Length:24} || change.Level is <0 or >100 ||
               change.Level.HasValue==change.Muted.HasValue) return Results.BadRequest();
            if(preview) return Results.StatusCode(403);
            return mixer.Apply(change) ? Results.NoContent() : Results.Conflict();
        });
    }

    static bool ReadPanel(HttpContext ctx,string name)
    {
        ctx.Response.Headers["Cross-Origin-Resource-Policy"]="same-origin";
        return ctx.Request.Headers["X-Edge-Widget"]==name;
    }
}
