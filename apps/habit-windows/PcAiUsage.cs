using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;

namespace ProPig.Habits;

// AI usage on this PC, after AgentMeter (MIT License):
// * Local logs every 15 seconds: Claude Code transcripts and Codex rollouts go into the usage ledger
//   (tokens, today's cost at API list prices) and Codex rollouts also carry limit snapshots.
// * Account limits every 3 minutes: Codex through its app-server, Claude Code through Anthropic's usage
//   endpoint with the user's consent. New log events bring a check forward, at least 60 seconds apart.
// * Antigravity, and Claude Code without the automatic check, still use the status-line files.
internal sealed class PcAiUsage : IDisposable
{
    internal static string DataDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".propig", "pc-widgets");
    internal const long MaxAgeMs = 6 * PcUsageLedger.Hour;
    internal const long LogEvery = 15_000, ApiEvery = 180_000, ApiMinimum = 60_000, ManualMinimum = 15_000;
    private const long FileEvery = 5_000, LoginEvery = 5 * 60_000, ScanBudget = 128L * 1024 * 1024;
    private readonly object gate = new();
    private readonly CancellationTokenSource lifetime = new();
    private readonly string directory;
    private readonly string? codexOverride;
    private readonly Func<long> clock;
    private readonly long createdAt;
    private readonly PcUsageLedger ledger;
    private readonly PcClaudeUsage claudeLogs;
    private readonly PcCodexLogs codexLogs;
    private readonly PcClaudeLimits claudeApi;
    private readonly Func<CancellationToken, Task<PcClaudeAccount.Login>> readClaudeAccount;
    private readonly Task load;
    private Task? codexTask, fileTask, claudeTask, logTask, loginTask;
    private long nextCodex, nextFiles, nextClaude, nextLogs, nextLogin, nextPrune;
    private long lastCodexCall = long.MinValue / 2, lastClaudeCall = long.MinValue / 2, lastManual = long.MinValue / 2;
    private int codexBackoff = 1, claudeBackoff = 1;
    private bool disposed, refreshedReceiver;
    private bool? claudeHistory;
    private PcClaudeAccount.Login claudeLogin = new("checking");
    private string codexState = "WAIT", claudeState = "WAIT";
    private string? codexPlan;
    private PcProvider claudeLine = State("claude", "WAIT"), antigravity = State("antigravity", "WAIT");
    private PcDay[] daily = [];
    private PcReset[] resets = [];

    internal PcAiUsage(string? dataDirectory = null, string? codexExecutable = null, PcClaudeUsage? history = null,
        Func<CancellationToken, Task<string>>? checkClaudeLogin = null, PcCodexLogs? codexHistory = null,
        PcClaudeLimits? claudeLimits = null, Func<long>? now = null)
    {
        directory = dataDirectory ?? DataDirectory;
        codexOverride = codexExecutable;
        claudeLogs = history ?? new();
        codexLogs = codexHistory ?? new();
        claudeApi = claudeLimits ?? new();
        readClaudeAccount = checkClaudeLogin == null ? PcClaudeAccount.ReadAccount :
            async cancel => new(await checkClaudeLogin(cancel).ConfigureAwait(false));
        clock = now ?? (() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        createdAt = clock();
        ledger = new(directory);
        // Show the saved ledger (today's tokens and cost, the last limits) right after the app starts.
        load = Task.Run(ledger.Load);
    }

    internal static string Diagnose()
    {
        using var reader = new PcAiUsage();
        var now = reader.clock();
        reader.load.Wait(TimeSpan.FromSeconds(5));
        static string Age(long? at, long now) => at is long t ? $" · {Math.Max(0, (now - t) / 60_000)}분 전 측정" : "";
        var codex = reader.ledger.Limits("codex");
        var claude = reader.ledger.Limits("claude");
        var login = PcClaudeAccount.Read(CancellationToken.None).GetAwaiter().GetResult() switch
        {
            "connected" => "로그인됨", "signed-out" => "로그인 필요", _ => "로그인 상태 확인 불가"
        };
        var line = reader.ReadStatusLine("claude");
        return string.Join("\n",
            (File.Exists(FindCodex()) ? "Codex CLI 확인" : "Codex CLI 경로를 찾지 못함") +
                (codex == null ? " · 기록된 한도 없음" : " · 한도 기록 있음" + Age(codex.At, now)),
            "Claude Code · " + login + " · 자동 확인 " + (PcClaudeLimits.Enabled(reader.directory) ? "켜짐" : "꺼짐") +
                (claude == null ? "" : Age(claude.At, now)) + (line.Status == "OK" ? " · 상태줄 값 있음" : ""),
            "Antigravity · " + reader.ReadStatusLine("antigravity").Status);
    }

    internal static string ConfigureStatusLine(string provider, bool remove = false) =>
        PcAiStatusLine.Configure(provider, remove);

    // A manual refresh: logs now, account limits at least 15 seconds after the previous manual request.
    internal bool Refresh()
    {
        lock (gate)
        {
            var now = clock();
            if (disposed || now - lastManual < ManualMinimum) return false;
            lastManual = now;
            nextLogs = nextFiles = now;
            if (claudeBackoff == 1) nextClaude = Math.Min(nextClaude, Math.Max(now, lastClaudeCall + ManualMinimum));
            if (codexBackoff == 1) nextCodex = Math.Min(nextCodex, Math.Max(now, lastCodexCall + ManualMinimum));
            return true;
        }
    }

    // For checks: waits for the work started by the last samples.
    internal Task Idle()
    {
        lock (gate) return Task.WhenAll(new[] { load, codexTask, fileTask, claudeTask, logTask, loginTask }.OfType<Task>());
    }

    internal PcUsage Sample()
    {
        lock (gate)
        {
            var now = clock();
            if (!disposed)
            {
                if (now >= nextLogs && logTask?.IsCompleted != false)
                {
                    nextLogs = now + LogEvery;
                    logTask = Task.Run(RefreshLogs);
                }
                if (now >= nextFiles && fileTask?.IsCompleted != false)
                {
                    nextFiles = now + FileEvery;
                    fileTask = Task.Run(RefreshStatusLines);
                }
                if (now >= nextLogin && loginTask?.IsCompleted != false)
                {
                    nextLogin = now + LoginEvery;
                    loginTask = Task.Run(RefreshLogin);
                }
                if (now >= nextCodex && codexTask?.IsCompleted != false)
                {
                    nextCodex = now + ApiEvery * codexBackoff;
                    lastCodexCall = now;
                    codexTask = Task.Run(RefreshCodex);
                }
                if (now >= nextClaude && claudeTask?.IsCompleted != false)
                {
                    nextClaude = now + ApiEvery * claudeBackoff;
                    lastClaudeCall = now;
                    claudeTask = Task.Run(RefreshClaudeLimits);
                }
            }
            var loaded = load.IsCompleted;
            PcProvider[] providers = [Codex(now, loaded), Claude(now, loaded), FromRemaining(antigravity, now)];
            var observed = providers.Max(p => p.MeasuredAt) ?? createdAt;
            var codexDays = daily.Length == 0 && loaded ? ledger.History("codex", 7, now) : daily;
            PcDay[]? claudeDays = null;
            if (claudeLogin.Status != "signed-out" && claudeHistory != false && loaded)
            {
                var days = ledger.History("claude", 7, now);
                claudeDays = days.Length == 0 && claudeHistory == null ? null : days;
            }
            return new(observed, providers, codexDays, resets, claudeDays);
        }
    }

    private PcProvider Codex(long now, bool loaded)
    {
        var stored = loaded ? ledger.Limits("codex") : null;
        var today = loaded ? ledger.Today("codex", now) : null;
        var plan = codexState is "LOGIN" or "INSTALL" ? null : codexPlan;
        if (stored is { Windows.Length: > 0 } && now - stored.At <= MaxAgeMs && stored.At <= now + 60_000)
            return FromReadings("codex", stored, now) with { Today = today, Plan = plan };
        var status = stored != null && codexState is "OK" or "WAIT" ? "STALE" : codexState;
        return State("codex", status, stored?.At) with { Today = today, Plan = plan };
    }

    private PcProvider Claude(long now, bool loaded)
    {
        var today = loaded ? ledger.Today("claude", now) : null;
        if (claudeLogin.Status == "signed-out")
            return State("claude", "LOGIN") with { AuthStatus = claudeLogin.Status, Today = today };
        var stored = loaded ? ledger.Limits("claude") : null;
        var api = stored is { Windows.Length: > 0 } && now - stored.At <= MaxAgeMs && stored.At <= now + 60_000 ? stored : null;
        var line = claudeLine is { Status: "OK", MeasuredAt: long measured } && now - measured <= MaxAgeMs ? claudeLine : null;
        PcProvider result;
        if (api != null && (line == null || api.At >= line.MeasuredAt))
            // When the token expired after this reading, keep it and say how Claude Code renews it.
            result = FromReadings("claude", api, now) with { Source = claudeState == "EXPIRED" ? "api-expired" : "api" };
        else if (line != null) result = FromRemaining(line, now) with { Source = "statusline" };
        else
        {
            var status = claudeState switch
            {
                // Without consent an old status-line reading is renewed by turning the automatic check on.
                "OFF" => claudeLine.Status switch { "OK" => "SETUP", "INSTALL" or "ERROR" or "NONE" or "WAIT" => claudeLine.Status, _ => "SETUP" },
                "EXPIRED" => "STALE",
                "NOLOGIN" => "LOGIN",
                "WAIT" or "OK" or "NONE" when stored != null => "STALE",
                _ => claudeState
            };
            result = State("claude", status, stored?.At ?? claudeLine.MeasuredAt);
        }
        return result with { AuthStatus = result.AuthStatus ?? claudeLogin.Status, Plan = claudeLogin.Plan, Today = today };
    }

    private PcProvider FromReadings(string id, PcUsageLedger.StoredLimits stored, long now)
    {
        var limits = stored.Windows.Select(window =>
        {
            // A scheduled reset does not tell us what was used since. Keep the actual sample as history.
            if (window.ResetsAt is long reset && reset <= now)
                return new PcLimit(window.Id, Math.Round(100 - window.Used, 1), reset, window.Minutes, window.Model, Expired: true);
            var forecast = PcUsageForecast.Estimate(window, ledger.Samples(id + ":" + window.Id), now);
            return new PcLimit(window.Id, Math.Round(100 - window.Used, 1), window.ResetsAt, window.Minutes, window.Model, forecast.Eta);
        }).ToArray();
        var five = limits.FirstOrDefault(l => l.Id == "5h");
        var week = limits.FirstOrDefault(l => l.Id == "7d");
        return new PcProvider(id, "OK", five is { Expired: false } ? five.Remaining : null,
            week is { Expired: false } ? week.Remaining : null, five?.ResetsAt, week?.ResetsAt, stored.At)
            { Limits = limits, Source = stored.Source };
    }

    // Status-line and app readings carry remaining shares: present them with the same rules.
    private PcProvider FromRemaining(PcProvider value, long now)
    {
        if (value.Status is not ("OK" or "NONE") || value.MeasuredAt is not long observed) return value;
        if (now - observed > MaxAgeMs || observed > now + 60_000) return State(value.Id, "STALE", observed) with { Plan = value.Plan };
        if (value.Status == "NONE") return value;
        var readings = new List<PcLimitReading>();
        if (value.Short is double s) readings.Add(new("5h", 100 - s, value.ShortReset, 300));
        if (value.Weekly is double w) readings.Add(new("7d", 100 - w, value.WeeklyReset, 10080));
        return FromReadings(value.Id, new() { At = observed, Source = value.Source ?? "statusline", Windows = readings.ToArray() }, now)
            with { AuthStatus = value.AuthStatus, Plan = value.Plan };
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            lifetime.Cancel();
            var tasks = Task.WhenAll(new[] { load, codexTask, fileTask, claudeTask, logTask, loginTask }.OfType<Task>());
            _ = tasks.ContinueWith(_ =>
            {
                ledger.Save(clock(), force: true);
                lifetime.Dispose();
            }, TaskScheduler.Default);
        }
    }

    private void RefreshLogs()
    {
        load.Wait(lifetime.Token);
        var now = clock();
        var budget = ScanBudget;
        long? claudeAdded = null;
        long codexAdded = 0;
        try { claudeAdded = claudeLogs.Scan(ledger, now, ref budget, lifetime.Token); }
        catch (OperationCanceledException) { return; }
        try { codexAdded = codexLogs.Scan(ledger, now, ref budget, lifetime.Token); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        catch (OperationCanceledException) { return; }
        if (now >= nextPrune) { ledger.Prune(now); nextPrune = now + 10 * PcUsageLedger.Minute; }
        ledger.Save(now);
        lock (gate)
        {
            claudeHistory = claudeAdded != null;
            // New activity brings the account check forward, at least a minute after the previous one.
            if (claudeAdded > 0 && claudeBackoff == 1) nextClaude = Math.Min(nextClaude, Math.Max(now, lastClaudeCall + ApiMinimum));
            if (codexAdded > 0 && codexBackoff == 1) nextCodex = Math.Min(nextCodex, Math.Max(now, lastCodexCall + ApiMinimum));
            if (budget <= 0) nextLogs = Math.Min(nextLogs, now + 1000);
        }
    }

    private async Task RefreshLogin()
    {
        var auth = await readClaudeAccount(lifetime.Token).ConfigureAwait(false);
        lock (gate) claudeLogin = auth;
    }

    private async Task RefreshClaudeLimits()
    {
        await load.ConfigureAwait(false);
        if (!PcClaudeLimits.Enabled(directory))
        {
            lock (gate) claudeState = "OFF";
            return;
        }
        var now = clock();
        PcClaudeLimits.Result result;
        try { result = await claudeApi.Fetch(now, lifetime.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) { return; }
        lock (gate)
        {
            if (result.Outcome == PcClaudeLimits.Outcome.Busy)
            {
                // 429: wait two, then four check intervals before asking again.
                claudeBackoff = Math.Min(claudeBackoff * 2, 4);
                nextClaude = now + ApiEvery * claudeBackoff;
            }
            else
            {
                claudeBackoff = 1;
                nextClaude = Math.Min(nextClaude, now + ApiEvery);
            }
            claudeState = result.Outcome switch
            {
                PcClaudeLimits.Outcome.Ok => result.Windows.Length == 0 ? "NONE" : "OK",
                PcClaudeLimits.Outcome.Busy => "BUSY",
                PcClaudeLimits.Outcome.Expired or PcClaudeLimits.Outcome.Unauthorized => "EXPIRED",
                PcClaudeLimits.Outcome.NoLogin => "NOLOGIN",
                _ => "ERROR"
            };
        }
        if (result.Outcome == PcClaudeLimits.Outcome.Ok && result.Windows.Length > 0)
        {
            ledger.SetLimits("claude", now, "api", result.Windows);
            ledger.Save(now);
        }
    }

    private void RefreshStatusLines()
    {
        if (!refreshedReceiver)
        {
            refreshedReceiver = true;
            PcAiStatusLine.RefreshInstalledReceiver(directory);
        }
        var c = ReadStatusLine("claude");
        var a = ReadStatusLine("antigravity");
        if (load.IsCompletedSuccessfully)
            foreach (var line in new[] { c, a })
                if (line is { Status: "OK", MeasuredAt: long at })
                {
                    if (line.Short is double s) ledger.RecordSample(line.Id + ":5h", at, 100 - s);
                    if (line.Weekly is double w) ledger.RecordSample(line.Id + ":7d", at, 100 - w);
                }
        lock (gate) { claudeLine = c; antigravity = a; }
    }

    private PcProvider ReadStatusLine(string id)
    {
        var path = Path.Combine(directory, id + ".json");
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length is < 2 or > 4096) return State(id, "ERROR");
            using var doc = JsonDocument.Parse(stream, new JsonDocumentOptions { MaxDepth = 3 });
            var root = doc.RootElement;
            var measured = Integer(root, "measuredAt");
            if (StringValue(root, "status") == "WAIT" && measured == null) return State(id, "WAIT");
            if (measured is not (>= 1_000_000_000_000 and <= 4_102_444_800_000) || measured > clock() + 60_000)
                return State(id, "ERROR");
            var state = StringValue(root, "status");
            var plan = id == "antigravity" ? PcUsagePlans.Gemini(StringValue(root, "planTier")) : null;
            if (state == "NONE") return State(id, "NONE", measured) with { Plan = plan, Source = "statusline" };
            if (state != "OK") return State(id, "ERROR");
            var sh = Percentage(root, "short");
            var wk = Percentage(root, "weekly");
            return sh == null && wk == null ? State(id, "ERROR") :
                new PcProvider(id, "OK", sh, wk, Millis(root, "shortReset"), Millis(root, "weeklyReset"), measured)
                    { Plan = plan, Source = "statusline" };
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return State(id, MissingStatus(id));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return State(id, "ERROR");
        }
    }

    private static string MissingStatus(string id)
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var program = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        if (id == "claude")
        {
            if (FindInPath("claude.exe") != null || FindInPath("claude.cmd") != null ||
                File.Exists(Path.Combine(profile, ".local", "bin", "claude.exe"))) return "SETUP";
            return "INSTALL";
        }
        if (FindInPath("agy.exe") != null || File.Exists(Path.Combine(profile, ".local", "bin", "agy.exe")) ||
            File.Exists(Path.Combine(profile, ".antigravity", "bin", "agy.exe"))) return "SETUP";
        foreach (var folder in new[] { Path.Combine(local, "Programs"), program })
        {
            if (File.Exists(Path.Combine(folder, "Antigravity IDE", "Antigravity IDE.exe")) ||
                File.Exists(Path.Combine(folder, "Antigravity", "Antigravity.exe"))) return "IDE";
        }
        return "INSTALL";
    }

    private async Task RefreshCodex()
    {
        var status = "ERROR";
        PcReset[] credits = [];
        PcDay[] days = [];
        PcLimitReading[]? readings = null;
        try
        {
            var exe = codexOverride ?? FindCodex();
            if (!File.Exists(exe)) { status = "INSTALL"; return; }
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            timeout.CancelAfter(TimeSpan.FromSeconds(18));
            var cancel = timeout.Token;
            var start = new ProcessStartInfo(exe)
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8,
                WorkingDirectory = Environment.SystemDirectory
            };
            start.ArgumentList.Add("app-server");
            using var process = Process.Start(start);
            if (process == null) return;
            var stderr = process.StandardError.BaseStream.CopyToAsync(Stream.Null, cancel);
            try
            {
                const string init = """{"method":"initialize","id":1,"params":{"clientInfo":{"name":"propig_pc_widgets","title":"ProPig PC Widgets","version":"1.0"},"capabilities":{"explicitGatewayOauth":true}}}""";
                await Send(process, init, cancel);
                using var hello = await Reply(process, 1, cancel);
                if (Field(hello.RootElement, "result").ValueKind != JsonValueKind.Object) return;
                await Send(process, """{"method":"initialized","params":{}}""", cancel);
                await Send(process, """{"method":"account/rateLimits/read","id":2,"params":{}}""", cancel);
                using var limits = await Reply(process, 2, cancel);
                var result = Field(limits.RootElement, "result");
                string? plan = null;
                if (result.ValueKind == JsonValueKind.Object)
                {
                    readings = ParseCodexLimits(result);
                    plan = CodexPlan(result);
                    status = readings.Length == 0 ? "NONE" : "OK";
                    credits = ParseResets(result);
                    // Show the quota immediately, even if token history is slower or unsupported by an older CLI.
                    Publish(status, readings, credits, []);
                    readings = null;
                }
                else status = RpcError(Field(limits.RootElement, "error"));
                if (plan == null && status != "LOGIN")
                {
                    await Send(process, """{"method":"account/read","id":4,"params":{"refreshToken":false}}""", cancel);
                    using var account = await Reply(process, 4, cancel);
                    plan = PcUsagePlans.CodexAccount(Field(Field(account.RootElement, "result"), "account"));
                }
                if (plan != null) lock (gate) codexPlan = plan;
                if (result.ValueKind != JsonValueKind.Object) return;
                await Send(process, """{"method":"account/usage/read","id":3,"params":{}}""", cancel);
                using var history = await Reply(process, 3, cancel);
                days = ParseDaily(Field(history.RootElement, "result"), DateTimeOffset.UtcNow);
            }
            finally
            {
                try { process.StandardInput.Close(); }
                catch (IOException) { }
                using var grace = new CancellationTokenSource(TimeSpan.FromMilliseconds(550));
                try { await process.WaitForExitAsync(grace.Token); }
                catch (OperationCanceledException)
                {
                    try { process.Kill(entireProcessTree: true); }
                    catch (Exception e) when (e is InvalidOperationException or Win32Exception) { }
                }
                timeout.Cancel();
                try { await stderr; }
                catch (Exception e) when (e is OperationCanceledException or IOException) { }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or Win32Exception or
                                  JsonException or OperationCanceledException or InvalidOperationException or InvalidDataException or NotSupportedException)
        {
            // Return only fixed status codes. A provider diagnostic may contain private data.
        }
        finally
        {
            Publish(status, readings, credits, days);
        }
    }

    private void Publish(string status, PcLimitReading[]? readings, PcReset[] credits, PcDay[] days)
    {
        if (readings is { Length: > 0 } && !lifetime.IsCancellationRequested)
        {
            load.Wait();
            ledger.SetLimits("codex", clock(), "app", readings);
            codexLogs.ClearHeld();
        }
        lock (gate)
        {
            codexState = status;
            if (status == "BUSY")
            {
                codexBackoff = Math.Min(codexBackoff * 2, 4);
                nextCodex = clock() + ApiEvery * codexBackoff;
            }
            else
            {
                codexBackoff = 1;
                nextCodex = Math.Min(nextCodex, clock() + ApiEvery);
            }
            resets = credits;
            daily = days;
        }
    }

    private static async Task Send(Process process, string message, CancellationToken cancel)
    {
        await process.StandardInput.WriteLineAsync(message.AsMemory(), cancel);
        await process.StandardInput.FlushAsync(cancel);
    }

    private static async Task<JsonDocument> Reply(Process process, int id, CancellationToken cancel)
    {
        for (var i = 0; i < 128; i++)
        {
            var line = await process.StandardOutput.ReadLineAsync(cancel);
            if (line == null || line.Length > 1_048_576) throw new InvalidDataException();
            var json = JsonDocument.Parse(line, new JsonDocumentOptions { MaxDepth = 32 });
            if (Integer(json.RootElement, "id") == id) return json;
            json.Dispose();
        }
        throw new InvalidDataException();
    }

    private static JsonElement CodexBucket(JsonElement result)
    {
        var bucket = Field(Field(result, "rateLimitsByLimitId"), "codex");
        return bucket.ValueKind == JsonValueKind.Object ? bucket : Field(result, "rateLimits");
    }

    private static string? CodexPlan(JsonElement result) => PcUsagePlans.Codex(StringValue(CodexBucket(result), "planType"));

    internal static PcLimitReading[] ParseCodexLimits(JsonElement result)
    {
        var bucket = CodexBucket(result);
        // Another limit (for example a model-specific one) is not the Codex plan limit.
        if (StringValue(bucket, "limitId") is { } id && id != "codex") return [];
        var windows = new SortedDictionary<int, PcLimitReading>();
        foreach (var name in new[] { "primary", "secondary" })
        {
            var window = Field(bucket, name);
            var used = Percentage(window, "usedPercent");
            if (used == null || Integer(window, "windowDurationMins") is not long duration || duration is < 1 or > 525_600) continue;
            var reset = EpochSeconds(window, "resetsAt");
            windows.TryAdd((int)duration, new(duration switch { 300 => "5h", 10080 => "7d", _ => $"{duration}m" },
                used.Value, reset, (int)duration));
        }
        return windows.Values.ToArray();
    }

    private static PcReset[] ParseResets(JsonElement result)
    {
        var rows = Field(Field(result, "rateLimitResetCredits"), "credits");
        if (rows.ValueKind != JsonValueKind.Array) return [];
        string? Label(long? ms) => ms.HasValue ? DateTimeOffset.FromUnixTimeMilliseconds(ms.Value).ToLocalTime()
            .ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : null;
        var list = new List<PcReset>();
        foreach (var row in rows.EnumerateArray())
        {
            if (Label(EpochSeconds(row, "grantedAt")) is string date)
                list.Add(new(date, Label(EpochSeconds(row, "expiresAt"))));
            if (list.Count == 16) break;
        }
        return list.ToArray();
    }

    private static PcDay[] ParseDaily(JsonElement result, DateTimeOffset now)
    {
        var rows = Field(result, "dailyUsageBuckets");
        if (rows.ValueKind != JsonValueKind.Array) return [];
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var oldest = today.AddDays(-6);
        var days = new SortedDictionary<DateOnly, PcDay>();
        foreach (var row in rows.EnumerateArray())
        {
            var date = StringValue(row, "startDate");
            if (!DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ||
                day < oldest || day > today) continue;
            var tokens = Integer(row, "tokens");
            if (tokens is >= 0 and <= 9_007_199_254_740_991) days[day] = new(date!, tokens);
        }
        return days.Values.ToArray();
    }

    private static string RpcError(JsonElement error)
    {
        var code = Integer(error, "code");
        var msg = StringValue(error, "message") ?? "";
        bool Has(string term) => msg.Contains(term, StringComparison.OrdinalIgnoreCase);
        if (code == 429 || Has("429") || Has("too many requests")) return "BUSY";
        if (code == 401 || Has("401") || Has("login") || Has("log in") || Has("logged in") ||
            Has("sign in") || Has("signed in") || Has("unauthenticated") || Has("unauthorized") ||
            Has("authentication required")) return "LOGIN";
        return code == -32601 || Has("not supported") || Has("not available for") ? "NONE" : "ERROR";
    }

    private static string? FindCodex()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var installed = Path.Combine(local, "Programs", "OpenAI", "Codex", "bin", "codex.exe");
        if (File.Exists(installed)) return installed;
        if (FindInPath("codex.exe") is string exe) return exe;
        // npm's Windows shim is a command script; launch its bundled native executable directly.
        var arch = System.Runtime.InteropServices.RuntimeInformation.OSArchitecture ==
            System.Runtime.InteropServices.Architecture.Arm64 ? "arm64" : "x64";
        var triple = arch == "arm64" ? "aarch64-pc-windows-msvc" : "x86_64-pc-windows-msvc";
        var npm = Path.Combine(roaming, "npm");
        if (FindInPath("codex.cmd") is string shim) npm = Path.GetDirectoryName(shim)!;
        var package = Path.Combine(npm, "node_modules", "@openai", "codex");
        var vendor = Path.Combine("vendor", triple, "codex", "codex.exe");
        var native = Path.Combine(package, "node_modules", "@openai", "codex-win32-" + arch, vendor);
        return File.Exists(native) ? native : Path.Combine(package, vendor);
    }

    internal static string? FindInPath(string name)
    {
        foreach (var raw in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            var dir = raw.Trim().Trim('"');
            // Ignore relative working directories and network shares during background detection.
            if (!Path.IsPathFullyQualified(dir) || dir.StartsWith(@"\\", StringComparison.Ordinal)) continue;
            var file = Path.Combine(dir, name);
            if (File.Exists(file)) return file;
        }
        return null;
    }

    private static PcProvider State(string id, string status, long? measured = null) => new(id, status, null, null, null, null, measured);
    private static JsonElement Field(JsonElement j, string name) =>
        j.ValueKind == JsonValueKind.Object && j.TryGetProperty(name, out var value) ? value : default;
    private static string? StringValue(JsonElement j, string name) =>
        Field(j, name) is { ValueKind: JsonValueKind.String } v ? v.GetString() : null;
    private static long? Integer(JsonElement j, string name) =>
        Field(j, name) is { ValueKind: JsonValueKind.Number } v && v.TryGetInt64(out var n) ? n : null;
    private static double? Percentage(JsonElement j, string name) =>
        Field(j, name) is { ValueKind: JsonValueKind.Number } v && v.TryGetDouble(out var n) && n is >= 0 and <= 100 ? n : null;
    private static long? Millis(JsonElement j, string name) =>
        Integer(j, name) is long n && n is >= 1_000_000_000_000 and <= 4_102_444_800_000 ? n : null;
    private static long? EpochSeconds(JsonElement j, string name) =>
        Integer(j, name) is long n && n is >= 1_000_000_000 and <= 4_102_444_800 ? n * 1000 : null;
}
