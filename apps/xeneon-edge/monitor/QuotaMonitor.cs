using System.Diagnostics;
using System.Globalization;
using System.Text.Json;

// Only display aggregate quota windows. Do not read conversations or account credentials.
internal sealed class QuotaMonitor(CancellationToken stopping)
{
    internal record Window(string Id, double Used, long? Reset);
    internal record Reading(long At, Window[] Windows);
    private sealed record Entry(string? Id, double? Used, long? ResetsAt);
    private sealed record Provider(long At, Entry[]? Windows);
    private sealed record Providers(Provider? Codex, Provider? Claude);
    private sealed record Ledger(Providers? Limits);
    private sealed record Line(string? Status, long MeasuredAt, double? Short, double? Weekly, long? ShortReset, long? WeeklyReset);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly string DirectoryPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".propig", "pc-widgets");
    private static readonly string Agy = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "agy","bin","agy.exe");
    private readonly object gate = new();
    private Reading? codex, claude, gemini;
    private Task? request;
    private long nextFiles, nextGemini;
    private long ledgerRevision;
    private int failures;

    public object Read()
    {
        lock (gate)
        {
            long now = Now();
            if (now >= nextFiles) {
                nextFiles = now + 15_000;
                ReadLocal(now);
            }
            if (now >= nextGemini && request?.IsCompleted != false && !stopping.IsCancellationRequested) {
                nextGemini = now + 300_000;
                request = Task.Run(UpdateGemini);
            }
            return new { now, codex = Current(codex, now), claude = Current(claude, now),
                gemini = Current(gemini, now), checking = request?.IsCompleted == false };
        }
    }
    private static long Now() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    internal static Reading? Current(Reading? value, long now)
    {
        if (value == null || value.At < now - 6 * 3600_000L || value.At > now + 60_000) return null;
        var valid = value.Windows.Where(w =>
            (w.Id is "5h" or "7d" or "7d_fable" or "7d_sonnet" or "7d_opus") &&
            w.Used is >= 0 and <= 100 && (w.Reset == null || (w.Reset > now && w.Reset < now + 32L*86400_000)))
            .DistinctBy(w => w.Id).ToArray();
        return valid.Length == 0 ? null : new Reading(value.At, valid);
    }
    private static Reading? FromProvider(Provider? p) => p?.Windows == null ? null :
        new Reading(p.At,p.Windows.Where(w=>w is {Id:not null, Used:not null})
            .Select(w=>new Window(w.Id!,w.Used!.Value,w.ResetsAt)).ToArray());

    private static T? FileData<T>(string path,long maxBytes) where T : class
    {
        try {
            using var stream = new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite | FileShare.Delete);
            if(stream.Length == 0 || stream.Length > maxBytes) return null;
            return JsonSerializer.Deserialize<T>(stream,Json);
        }
        catch (Exception e) when(e is IOException or UnauthorizedAccessException or JsonException){return null;}
    }
    private static Reading? FromStatus(string file)
    {
        var line = FileData<Line>(Path.Combine(DirectoryPath,file),32_768);
        if (line?.Status != "OK") return null;
        var rows = new List<Window>();
        if(line.Short is double s) rows.Add(new Window("5h",100-s,line.ShortReset));
        if(line.Weekly is double w) rows.Add(new Window("7d",100-w,line.WeeklyReset));
        return new Reading(line.MeasuredAt, rows.ToArray());
    }
    private static Reading? Latest(Reading? older,Reading? candidate,long now)
    {
        var fresh = Current(candidate,now);
        if(fresh != null && (older == null || fresh.At >= older.At || Current(older,now) == null)) return fresh;
        return older;
    }
    private void ReadLocal(long now)
    {
        // The ledger also contains unrelated totals. Deserialize just the two limit entries.
        var path = Path.Combine(DirectoryPath,"usage-ledger.json");
        try {
            long stamp = File.GetLastWriteTimeUtc(path).Ticks;
            if(stamp != ledgerRevision && FileData<Ledger>(path,64L*1024*1024)?.Limits is { } limits) {
                codex = Current(FromProvider(limits.Codex),now);
                claude = Current(FromProvider(limits.Claude),now);
                ledgerRevision = stamp;
            }
        } catch(Exception e) when(e is IOException or UnauthorizedAccessException) { }
        claude = Latest(claude,FromStatus("claude.json"),now);
        gemini = Latest(gemini,FromStatus("antigravity.json"),now);
    }

    // The Antigravity usage command returns remaining fractions, not percentages used.
    internal static Reading? ParseGemini(string json, long now)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if(!root.TryGetProperty("status",out var st) || st.GetString() != "SUCCESS" ||
           !root.TryGetProperty("command",out var cmd) || !cmd.TryGetProperty("data",out var data) ||
           !data.TryGetProperty("groups",out var groups)) return null;
        var rows = new List<Window>();
        foreach(var group in groups.EnumerateArray()){
            if(!group.TryGetProperty("buckets",out var buckets)) continue;
            foreach(var bucket in buckets.EnumerateArray()){
                if(!bucket.TryGetProperty("id",out var name) ||
                    !bucket.TryGetProperty("remaining_fraction",out var f) ||
                    f.ValueKind != JsonValueKind.Number || !f.TryGetDouble(out double remaining) ||
                    remaining is <0 or >1) continue;
                string? id = name.GetString() switch {
                    "gemini-weekly" or "gemini-7d" or "gemini-seven-day" => "7d",
                    "gemini-5h" or "gemini-5-hour" or "gemini-five-hour" => "5h",
                    _ => null
                };
                if(id == null) continue;
                long? reset = null;
                if(bucket.TryGetProperty("reset_time",out var r) && r.ValueKind != JsonValueKind.Null){
                    if(!DateTimeOffset.TryParse(r.GetString(),CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal,out var dt)) continue;
                    reset = dt.ToUnixTimeMilliseconds();
                }
                rows.Add(new Window(id,Math.Round((1-remaining)*100,2),reset));
            }
        }
        return Current(new Reading(now,rows.ToArray()),now);
    }

    private async Task UpdateGemini()
    {
        Reading? result = null;
        try {
            if (!File.Exists(Agy)) return;
            using var child = new Process {StartInfo = new ProcessStartInfo(Agy) {
                UseShellExecute=false, CreateNoWindow=true, RedirectStandardOutput=true,
                RedirectStandardInput=true, RedirectStandardError=true, WorkingDirectory=AppContext.BaseDirectory
            }};
            child.StartInfo.ArgumentList.Add("usage");
            child.StartInfo.ArgumentList.Add("--json");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stopping);
            timeout.CancelAfter(TimeSpan.FromSeconds(28));
            if (!child.Start()) return;
            try {
                child.StandardInput.Close();
                var output = child.StandardOutput.ReadToEndAsync(timeout.Token);
                var errors = child.StandardError.BaseStream.CopyToAsync(Stream.Null,timeout.Token);
                await child.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
                await errors.ConfigureAwait(false);
                string raw = await output.ConfigureAwait(false);
                if (child.ExitCode == 0 && raw.Length <= 262144) result = ParseGemini(raw,Now());
            } finally {
                if(!child.HasExited) child.Kill();
            }
        } catch(Exception e) when(e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception
              or OperationCanceledException or InvalidOperationException or JsonException or FormatException or NotSupportedException) { }
        finally {
            lock(gate){
                long now = Now();
                gemini = Latest(gemini,result,now);
                failures = result != null ? 0 : Math.Min(4,failures+1);
                // Refresh every five minutes on demand, including shortly after a scheduled reset.
                var wait = failures switch {0=>300_000,1=>90_000,2=>180_000,3=>360_000,_=>900_000};
                nextGemini = now + wait;
                if(result != null) foreach(var w in result.Windows)
                    if(w.Reset is long reset && reset>now) nextGemini=Math.Min(nextGemini,Math.Max(now+60_000,reset+4000));
            }
        }
    }
}
