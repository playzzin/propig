using System.Text.Json;
using static QuotaMonitor;
using System.Runtime.Versioning;
[assembly: SupportedOSPlatform("windows")]

if (args is ["--tasks"])
{
    var board=new ActivityMonitor().Tasks();
    foreach(var (app,provider) in new[]{("codex",board.Codex),("claude",board.Claude),("antigravity",board.Gemini)}){
        Console.WriteLine($"{app} {provider.Status.State} running={provider.Status.Running} rows={provider.Tasks.Length} projects={provider.Tasks.Count(t=>t.Project!="")} named={provider.Tasks.Count(t=>t.Title!="")} linked={provider.Tasks.Count(t=>t.ChatKey!=null)}");
        foreach(var t in provider.Tasks.Take(2))Console.WriteLine($"  {t.State} {t.Phase} project={t.Project.Length>0} title={t.Title.Length>0} age={(board.Now-t.At)/1000}s");
    }
    return;
}

if (args is ["--live"])
{
    // Explicit, read-only provider probe. No account IDs, raw responses or CLI diagnostics.
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(35));
    var monitor = new QuotaMonitor(timeout.Token);
    var state = monitor.Read();
    while (state.Checking)
    {
        await Task.Delay(250, timeout.Token);
        state = monitor.Read();
    }
    Console.WriteLine(JsonSerializer.Serialize(state, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
    return;
}

const long now = 1_800_000_000_000;
int checks = 0;
void Check(bool pass, string label)
{
    if (!pass) throw new InvalidOperationException(label);
    checks++;
}
Result Codex(string json)
{
    using var doc = JsonDocument.Parse(json);
    return QuotaProviders.ParseCodex(doc.RootElement, now);
}
var sample = Codex("""
{
  "result": {
    "rateLimits":{"primary":{"usedPercent":99,"windowDurationMins":300}},
    "rateLimitsByLimitId":{"codex":{"limitId":"codex",
      "primary":{"usedPercent":22,"windowDurationMins":10080,"resetsAt":1800010000},
      "secondary":{"usedPercent":40.5,"windowDurationMins":300,"resetsAt":1800003600000}
    }},
    "rateLimitResetCredits":{"availableCount":1,"credits":[
      {"id":"test-private","description":"test-private","status":"available","resetType":"codexRateLimits","expiresAt":1800000100},
      {"status":"available","resetType":"codexRateLimits","expiresAt":1799999999},
      {"status":"used","resetType":"codexRateLimits","expiresAt":1800000020},
      {"status":"available","resetType":"other","expiresAt":1800000010}
    ]}
  }
}
""");
Check(sample.Value?.Windows is [{Id:"7d",Used:22,Reset:now+10000000},{Id:"5h",Used:40.5,Reset:now+3600000}], "dedicated bucket and epochs");
Check(sample.Resets is { Available:1, Expirations:[now+100000] }, "available count and expiry filter");
Check(!JsonSerializer.Serialize(sample).Contains("test-private"), "aggregate credit fields only");
Check(Codex("""{"result":{"rateLimits":{"primary":{"usedPercent":0,"windowDurationMins":10080}}}}""").Value?.Windows is [{ Used:0 }], "zero usage");
Check(Codex("""{"result":{"rateLimits":{"limitId":"other","primary":{"usedPercent":2,"windowDurationMins":10080}}}}""").Value == null, "unrelated model");
Check(Codex("""{"result":{"rateLimitResetCredits":{"availableCount":0}}}""").Resets is {Available:0}, "confirmed zero");
Check(Codex("""{"result":{"rateLimitResetCredits":{"credits":[]}}}""").Resets == null, "unreported count");
Check(Codex("""{"result":{"rateLimits":{"primary":{"usedPercent":110,"windowDurationMins":300}}}}""").Value == null,"reject invalid percent");
Check(Codex("""{"error":{"code":429}}""").Status == "busy", "429");
Check(Codex("""{"error":{"code":401}}""").Status == "login", "auth");
Check(Current(new(now-21600001,[new("7d",1,null)]),now) == null,"discard stale file");
Check(Current(new(now,[new("5h",1,now),new("7d",2,now+1000)]),now)?.Windows is [{Id:"7d"}],"discard stale window only");
Check(ParseGemini("""{"status":"SUCCESS","command":{"data":{"groups":[{"buckets":[{"id":"gemini-weekly","remaining_fraction":0.25}]}]}}}""", now)?.Windows is [{Used:75}],"fraction inversion");

var dir = Directory.CreateTempSubdirectory("xeneon-quota-checks-");
try
{
    long tick=now;
    int codex=0, claude=0, gemini=0;
    var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    async Task<Result> Probe(string name,CancellationToken cancel)
    {
        if (name == "codex")
        {
            int round=Interlocked.Increment(ref codex);
            await release.Task.WaitAsync(cancel);
            return round switch { 1 => sample, 2 => new("busy"), _ => new("login") };
        }
        if (name == "gemini") { Interlocked.Increment(ref gemini); throw new IOException("test-private"); }
        Interlocked.Increment(ref claude);
        return new("ok",new(tick,[new("7d",53,tick+1000000)]));
    }
    var monitor=new QuotaMonitor(CancellationToken.None,dir.FullName,Probe,()=>tick);
    async Task<Snapshot> Settle()
    {
        for (int i=0; i<150; i++)
        {
            var snapshot=monitor.Read();
            if (!snapshot.Checking) return snapshot;
            await Task.Delay(10);
        }
        throw new TimeoutException();
    }
    string Local(string file)=>Path.Combine(dir.FullName,file);
    File.WriteAllText(Local("usage-ledger.json"),"""{"limits":{"codex":{"at":1799900000000,"windows":[{"id":"7d","used":83}]}}}""");
    File.WriteAllText(Local("claude-auto.json"),"""{"enabled":false}""");
    File.WriteAllText(Local("claude.json"),"""{"status":"OK","measuredAt":1799999999000,"short":88}""");
    var first=monitor.Read();
    Check(first.Codex == null && first.Checking && first.Sources["codex"].LastAt>0, "old ledger triggers independent poll");
    Check(first.Claude?.Windows is [{Used:12}],"status line with consent disabled");
    for (int i=0;i<10;i++) monitor.Read("codex");
    release.SetResult();
    var state=await Settle();
    Check(codex==1 && claude==0 && gemini==1,"coalesce and honor opt-out");
    Check(state.Codex?.Windows.Length==2 && state.Sources["gemini"].Status=="error","failure isolation");
    Check(!JsonSerializer.Serialize(state).Contains("test-private"),"no raw errors");
    File.WriteAllText(Local("claude-auto.json"),"""{"enabled":true}""");
    File.WriteAllText(Local("usage-ledger.json"),"""{"limits":{"codex":{"at":1799999900000,"windows":[{"id":"7d","used":83}]}}}""");
    tick+=16000;
    monitor.Read("codex");
    state=await Settle();
    Check(codex==1 && state.Codex?.Windows[0].Used==22,"manual cooldown and no rollback");
    Check(claude==0,"recent desktop result suppresses duplicate call");
    tick+=45000;
    monitor.Read("claude");
    state=await Settle();
    Check(claude==1 && state.Claude?.Windows is [{Used:53}],"manual account refresh");
    monitor.Read("codex");
    state=await Settle();
    Check(codex==2 && state.Resets?.Available==1 && state.Sources["codex"].Status=="busy","429 preserves last verified count");
    File.WriteAllText(Local("claude-auto.json"),"""{"enabled":false}""");
    tick+=65000;
    monitor.Read("codex");
    state=await Settle();
    Check(state.Resets==null && codex==2,"expired credits suppressed and 429 not bypassed");
    Check(state.Claude==null && claude==1 && state.Sources["claude"].Status=="off","consent revocation");
    tick+=360000;
    state=await Settle();
    Check(codex==3 && state.Codex==null && state.Resets==null && state.Sources["codex"].Status=="login","sign-out clears previous values");
}
finally { dir.Delete(true); }
Console.WriteLine($"PASS {checks} quota cases");
await ActivityChecks.Run();
