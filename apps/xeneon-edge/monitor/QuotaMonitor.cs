using System.Globalization;
using System.Text.Json;
using ProPig.Habits;

// /usage/data is polled only while the AI activity page is mounted. A slow account never blocks another card.
internal sealed class QuotaMonitor
{
    internal record Window(string Id, double Used, long? Reset);
    internal record Reading(long At, Window[] Windows);
    internal record Stock(long At, int Available, long[] Expirations);
    internal record Result(string Status, Reading? Value = null, Stock? Resets = null);
    internal record State(string Status, bool Checking, long? LastAt, long RetryAt);
    internal record Snapshot(long Now, Reading? Codex, Reading? Claude, Reading? Gemini,
        bool Checking, Stock? Resets, Dictionary<string,State> Sources);
    private sealed record Entry(string? Id, double? Used, long? ResetsAt);
    private sealed record Provider(long At, Entry[]? Windows);
    private sealed record Providers(Provider? Codex, Provider? Claude);
    private sealed record Ledger(Providers? Limits);
    private sealed record Consent(bool Enabled);
    private sealed record Line(string? Status, long MeasuredAt, double? Short, double? Weekly, long? ShortReset, long? WeeklyReset);
    private sealed class Slot(string id, int interval)
    {
        public readonly string Id = id;
        public readonly int Interval = interval;
        public Reading? Value;
        public Stock? Resets;
        public string Status = "wait";
        public long Next, Manual, LastAt, RejectThrough;
        public int Failures;
        public bool Busy;
    }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly object gate = new();
    private readonly Slot codex = new("codex",180_000), claude = new("claude",180_000), gemini = new("gemini",300_000);
    private readonly CancellationToken stopping;
    private readonly string directory;
    private readonly Func<string,CancellationToken,Task<Result>> fetch;
    private readonly Func<long> clock;
    private long nextFiles, ledgerRevision;
    private bool automatic;

    internal QuotaMonitor(CancellationToken stopping, string? directory = null,
        Func<string,CancellationToken,Task<Result>>? fetch = null, Func<long>? clock = null)
    {
        this.stopping = stopping;
        this.directory = directory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".propig", "pc-widgets");
        this.fetch = fetch ?? new QuotaProviders(this.directory).Fetch;
        this.clock = clock ?? Now;
    }

    internal Snapshot Read(string? refresh = null)
    {
        lock (gate)
        {
            long now = clock();
            if (now >= nextFiles || refresh is "claude" or "codex" or "gemini")
            {
                nextFiles = now + 15_000;
                ReadLocal(now);
            }
            var states = new Dictionary<string,State>();
            foreach (var slot in new[] { codex, claude, gemini })
            {
                bool backingOff = slot.Status is "busy" or "error";
                bool manual = refresh == slot.Id && now >= slot.Manual && !backingOff;
                if (!slot.Busy && !stopping.IsCancellationRequested && (now >= slot.Next || manual) &&
                    (slot != claude || automatic))
                {
                    slot.Busy = true;
                    slot.Manual = now + 60_000;
                    _ = Task.Run(() => Update(slot));
                }
                states[slot.Id] = new(slot.Status, slot.Busy, slot.LastAt > 0 ? slot.LastAt : null,
                    backingOff ? slot.Next : slot.Manual);
            }
            var credits = codex.Resets;
            if (credits != null && (now - credits.At > 600_000 || credits.Expirations.Any(t => t <= now))) credits = null;
            return new(now, Current(codex.Value, now), Current(claude.Value, now), Current(gemini.Value, now),
                codex.Busy || claude.Busy || gemini.Busy, credits, states);
        }
    }

    private async Task Update(Slot slot)
    {
        Result result;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stopping);
            timeout.CancelAfter(TimeSpan.FromSeconds(slot == gemini ? 28 : 20));
            result = await fetch(slot.Id, timeout.Token).ConfigureAwait(false);
        }
        // Local API responses and process errors can contain private data. Publish fixed states only.
        catch (Exception) { result = new("error"); }
        lock (gate)
        {
            long now = clock();
            slot.Busy = false;
            if (slot == claude && (!automatic || !AutoEnabled(directory))) result = new("off");
            slot.Status = result.Status;
            // A previous account's ledger must not reappear after sign-out or a consent change.
            if (result.Status is "login" or "expired" or "none" or "off") slot.RejectThrough = now;
            if (result.Status is "ok" or "none" or "login" or "expired" or "off")
            {
                slot.Value = Current(result.Value, now);
                slot.Resets = result.Resets;
                if (slot.Value != null) slot.LastAt = slot.Value.At;
            }
            bool success = result.Status is "ok" or "none";
            slot.Failures = success ? 0 : Math.Min(4, slot.Failures + 1);
            int interval = result.Status switch
            {
                "busy" => Math.Min(1800_000, 360_000 << (slot.Failures - 1)),
                "error" => Math.Min(900_000, 90_000 << (slot.Failures - 1)),
                _ => slot.Interval
            };
            slot.Next = now + interval;
            if (!success) return;
            // Request new values just after a reset. Never synthesize a full quota at the boundary.
            foreach (var w in slot.Value?.Windows ?? [])
                if (w.Reset is long reset) slot.Next = Math.Min(slot.Next, Math.Max(now + 15_000, reset + 4_000));
            if (slot.Resets is { Expirations.Length: > 0 } stock)
                slot.Next = Math.Min(slot.Next, Math.Max(now + 15_000, stock.Expirations[0] + 4_000));
        }
    }

    internal static long Now() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    internal static Result FromRows(long now, Window[] rows) =>
        Current(new(now,rows), now) is { } value ? new("ok",value) : new("none");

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
        new Reading(p.At, p.Windows.Where(w => w is {Id:not null, Used:not null})
            .Select(w => new Window(w.Id!,w.Used!.Value,w.ResetsAt)).ToArray());

    private static T? FileData<T>(string path, long maxBytes) where T : class
    {
        try
        {
            using var stream = new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length == 0 || stream.Length > maxBytes) return null;
            return JsonSerializer.Deserialize<T>(stream, Json);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    internal static bool AutoEnabled(string directory) =>
        FileData<Consent>(Path.Combine(directory,PcClaudeLimits.ConsentFile),4096)?.Enabled == true;

    private Reading? FromStatus(string file)
    {
        var line = FileData<Line>(Path.Combine(directory,file),32_768);
        if (line?.Status != "OK") return null;
        var rows = new List<Window>();
        if (line.Short is double s) rows.Add(new Window("5h",100-s,line.ShortReset));
        if (line.Weekly is double w) rows.Add(new Window("7d",100-w,line.WeeklyReset));
        return new Reading(line.MeasuredAt, rows.ToArray());
    }

    private void ReadLocal(long now)
    {
        bool enabled = AutoEnabled(directory);
        if (enabled != automatic)
        {
            automatic = enabled;
            claude.Next = claude.Manual = 0;
            claude.Failures = 0;
            if (!automatic) { claude.Value = null; claude.Status = "off"; claude.RejectThrough = now; }
        }
        if (!automatic) claude.Status = "off";
        void Accept(Slot slot, Reading? candidate)
        {
            if (candidate == null || candidate.At > now + 60_000 || candidate.At < slot.LastAt) return;
            if (candidate.At <= slot.RejectThrough) return;
            slot.LastAt = candidate.At;
            if (Current(candidate, now) is not { } current) return;
            slot.Value = current;
            if (slot.Status is "off" or "wait" or "cached") slot.Status = "cached";
            // Avoid polling Anthropic twice when the desktop widget just checked the same account.
            if (slot == claude && automatic && now - current.At < claude.Interval && slot.Failures == 0)
                slot.Next = Math.Max(slot.Next, current.At + claude.Interval);
        }
        var path = Path.Combine(directory,"usage-ledger.json");
        try
        {
            long stamp = File.GetLastWriteTimeUtc(path).Ticks;
            if (stamp != ledgerRevision && FileData<Ledger>(path,64L*1024*1024)?.Limits is { } limits)
            {
                Accept(codex, FromProvider(limits.Codex));
                Accept(claude, FromProvider(limits.Claude));
                ledgerRevision = stamp;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        Accept(claude, FromStatus("claude.json"));
        Accept(gemini, FromStatus("antigravity.json"));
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
}
