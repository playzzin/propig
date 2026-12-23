using System.Net;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using ProPig.Habits;

[assembly: SupportedOSPlatform("windows")]

const int port = 17835;
using var single = new Mutex(true, @"Local\XeneonEdgeHealth_17835", out var owner);
if (!owner) return;
var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions {
    ContentRootPath = AppContext.BaseDirectory, Args = []
});
builder.Logging.ClearProviders();
builder.WebHost.ConfigureKestrel(k => {
    k.AddServerHeader = false;
    k.Limits.MaxConcurrentConnections = 24;
    k.Limits.MaxRequestBodySize = 0;
    k.Limits.RequestHeadersTimeout = TimeSpan.FromSeconds(5);
    k.Listen(IPAddress.Loopback,port);
});
var app = builder.Build();
using var sampler = new Metrics();
var quotas = new QuotaMonitor(app.Lifetime.ApplicationStopping);
var activity = new ActivityMonitor();
var conversations=ConversationLinks.Serve(activity.Resolve,app.Lifetime.ApplicationStopping);
string pagePath = Path.Combine(AppContext.BaseDirectory,"tiles.html");
app.Use(async (ctx, next) => {
    var req = ctx.Request;
    if (req.Method != "GET" || req.Host.Host != "127.0.0.1" || req.Host.Port != port) {
        ctx.Response.StatusCode = 404;
        return;
    }
    ctx.Response.Headers.CacheControl = "no-store";
    ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
    ctx.Response.Headers["Referrer-Policy"] = "no-referrer";
    ctx.Response.Headers["Content-Security-Policy"] = "default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; connect-src 'self'";
    await next();
});
foreach (string path in new[]{"/","/compute","/storage"})
    app.MapGet(path, () => Results.Text(File.ReadAllText(pagePath),"text/html; charset=utf-8"));
app.MapGet("/data", () => Results.Json(sampler.Read()));
app.MapGet("/activity", () => Results.Text(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"activity.html")),"text/html; charset=utf-8"));
app.MapGet("/activity/data", (HttpContext ctx) => {
    if (ctx.Request.Headers["X-Edge-Widget"] != "activity") return Results.NotFound();
    ctx.Response.Headers["Cross-Origin-Resource-Policy"]="same-origin";
    return Results.Json(activity.Read());
});
app.MapGet("/activity/tasks", (HttpContext ctx) => {
    // The parent is a data: WebView document. Same-frame fetches can be
    // classified as cross-site, so require a non-simple header and deny CORS.
    if (ctx.Request.Headers["X-Edge-Widget"] != "tasks" ||
        (ctx.Request.Headers.Origin.Count>0 && ctx.Request.Headers.Origin != "http://127.0.0.1:17835"))
        return Results.NotFound();
    ctx.Response.Headers["Cross-Origin-Resource-Policy"]="same-origin";
    return Results.Json(activity.Tasks());
});
app.MapGet("/usage", () => Results.Text(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"usage.html")),"text/html; charset=utf-8"));
app.MapGet("/usage/data", (HttpContext ctx) => {
    if (ctx.Request.Headers["X-Edge-Widget"] != "usage") return Results.NotFound();
    ctx.Response.Headers["Cross-Origin-Resource-Policy"]="same-origin";
    return Results.Json(quotas.Read(ctx.Request.Query["refresh"].ToString()));
});
try { await app.RunAsync(); await conversations; }
catch (IOException) { return; } // Another copy may own the loopback port.

internal sealed class Metrics : IDisposable
{
    readonly object gate = new();
    readonly DriveInfo drive = new(@"C:\");
    readonly PcWindowsSensors sensor = new(GraphicsDisplay(), refreshMilliseconds:1450);
    ulong lastTotal, lastIdle;
    long cpuTick, gpuTick, lastProbe;
    double? cpu, ram, availableRam, usedRam, disk, totalDisk, usedDisk;
    double? cpuTemp,gpuTemp,load;
    long seenCpuTemp,seenGpuTemp,seenLoad;
    public Metrics() { Read(); }
    public object Read()
    {
        lock(gate)
        {
            long tick=Environment.TickCount64;
            if (tick-lastProbe>=650 || lastProbe==0)
            {
                lastProbe=tick;
                if (GetSystemTimes(out var idle,out var kernel,out var user))
                {
                    ulong total = kernel+user;
                    cpu = cpuTick!=0 && tick-cpuTick < 15000 && total>lastTotal && idle>=lastIdle
                        ? Percent(total-lastTotal,idle-lastIdle) : null;
                    lastIdle=idle; lastTotal=total; cpuTick=tick;
                }
                else cpu=null;
                var mem=new MemoryStatus { Size=(uint)Marshal.SizeOf<MemoryStatus>() };
                if (GlobalMemoryStatusEx(ref mem) && mem.TotalPhysical>=mem.FreePhysical && mem.TotalPhysical>0)
                {
                    ram=Percent(mem.TotalPhysical,mem.FreePhysical);
                    availableRam=GiB(mem.TotalPhysical); usedRam=GiB(mem.TotalPhysical-mem.FreePhysical);
                }
                else ram=usedRam=availableRam=null;
                try {
                    long capacity=drive.TotalSize, used=capacity-drive.TotalFreeSpace;
                    disk=capacity>0?Math.Round(100.0*used/capacity,1):null;
                    totalDisk=GiB(capacity); usedDisk=GiB(used);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {disk=totalDisk=usedDisk=null;}
                var s=sensor.Sample();
                long now=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                if(s!=null && now-s.UpdatedAt<9000 && now>=s.UpdatedAt && s.UpdatedAt!=gpuTick)
                {
                    gpuTick=s.UpdatedAt;
                    if(s.CpuTemp.HasValue){cpuTemp=s.CpuTemp;seenCpuTemp=tick;}
                    if(s.GpuTemp.HasValue){gpuTemp=s.GpuTemp;seenGpuTemp=tick;}
                    if(s.Gpu.HasValue){load=s.Gpu;seenLoad=tick;}
                }
                if (tick-seenCpuTemp>10500) cpuTemp=null;
                if (tick-seenGpuTemp>8500) gpuTemp=null;
                if (tick-seenLoad>8500) load=null;
            }
            return new { time=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), cpu,cpuTemp,
                gpu=load,gpuTemp,ram,ramUsed=usedRam,ramTotal=availableRam,disk,diskUsed=usedDisk,diskTotal=totalDisk };
        }
    }
    static double GiB(double size)=>Math.Round(size/1073741824.0,1);
    static double? Percent(ulong total,ulong free)=>total==0||free>total?null:Math.Round(100.0*(total-free)/total,1);
    static string? GraphicsDisplay()
    {
        for (uint n=0;n<40;n++)
        {
            var d=new Display{Size=Marshal.SizeOf<Display>()};
            if(!EnumDisplayDevices(null,n,ref d,0)) break;
            if(d.Description.Contains("6600 XT",StringComparison.OrdinalIgnoreCase)&&(d.Flags&1)!=0) return d.Name;
        }
        return null;
    }
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct Display {
        public int Size;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)]public string Name;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)]public string Description;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)]public string Id;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)]public string Key;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct MemoryStatus {
        public uint Size,Load;
        public ulong TotalPhysical,FreePhysical,TotalPage,FreePage,TotalVirtual,FreeVirtual,Ext;
    }
    [DllImport("kernel32.dll")]static extern bool GetSystemTimes(out ulong idle,out ulong kernel,out ulong user);
    [DllImport("kernel32.dll")]static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern bool EnumDisplayDevices(string? dev,uint index,ref Display d,uint flags);
    public void Dispose()=>sensor.Dispose();
}
namespace ProPig.Habits {
    internal sealed record PcSensors(long UpdatedAt, double? CpuTemp, double? GpuTemp, double? Gpu, string? CpuTempSource=null);
}
