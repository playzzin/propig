using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;

namespace ProPig.Habits;

internal sealed class PcAiUsage : IDisposable
{
    internal static string DataDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".propig", "pc-widgets");
    private const long FreshForMs = 15 * 60_000;
    private readonly object gate = new();
    private readonly CancellationTokenSource lifetime = new();
    private readonly string directory;
    private readonly string? codexOverride;
    private readonly long createdAt = UtcNow();
    private Task? codexTask, fileTask, claudeTask;
    private readonly PcClaudeUsage claudeHistory;
    private readonly Func<CancellationToken, Task<PcClaudeAccount.Login>> readClaudeAccount;
    private PcClaudeAccount.Login claudeLogin = new("checking");
    private PcDay[]? claudeDays;
    private long nextCodex, nextFiles, nextClaude;
    private bool disposed, refreshedReceiver;
    private PcProvider codex = State("codex", "WAIT"), claude = State("claude", "WAIT"), antigravity = State("antigravity", "WAIT");
    private PcDay[] daily = [];
    private PcReset[] resets = [];

    internal PcAiUsage(string? dataDirectory = null, string? codexExecutable = null, PcClaudeUsage? history = null,
        Func<CancellationToken, Task<string>>? checkClaudeLogin = null)
    {
        directory = dataDirectory ?? DataDirectory;
        codexOverride = codexExecutable;
        claudeHistory = history ?? new();
        readClaudeAccount = checkClaudeLogin == null ? PcClaudeAccount.ReadAccount :
            async cancel => new(await checkClaudeLogin(cancel).ConfigureAwait(false));
    }

    internal static string Diagnose()
    {
        using var reader = new PcAiUsage();
        static string Describe(string status) => status switch
        {
            "OK" => "연결됨", "WAIT" => "다음 CLI 사용 후 갱신", "STALE" => "마지막 값이 오래됨 · CLI에서 새 세션 열기",
            "SETUP" => "AI 사용량 위젯에서 상태줄 연결", "IDE" => "IDE만 확인됨 · CLI 상태줄 필요",
            "INSTALL" => "CLI 설치 경로를 찾지 못함", "NONE" => "제공된 사용량 없음", _ => "상태 파일 형식과 읽기 권한 확인"
        };
        var login = PcClaudeAccount.Read(CancellationToken.None).GetAwaiter().GetResult() switch
        {
            "connected" => "로그인됨", "signed-out" => "로그인 필요", _ => "로그인 상태 확인 불가"
        };
        return string.Join("\n", File.Exists(FindCodex()) ? "Codex CLI 확인 · 사용량 패널에서 백그라운드 조회" : "Codex CLI 경로를 찾지 못함",
            "Claude Code · " + login + " · 한도 " + Describe(Fresh(reader.ReadStatusLine("claude"), UtcNow()).Status),
            "Antigravity · " + Describe(Fresh(reader.ReadStatusLine("antigravity"), UtcNow()).Status));
    }

    internal static string ConfigureStatusLine(string provider, bool remove = false) =>
        PcAiStatusLine.Configure(provider, remove);

    internal PcUsage Sample()
    {
        lock (gate)
        {
            var ticks = Environment.TickCount64;
            if (!disposed && ticks >= nextCodex && codexTask?.IsCompleted != false)
            {
                nextCodex = ticks + 5 * 60_000;
                codexTask = Task.Run(RefreshCodex);
            }
            if (!disposed && ticks >= nextFiles && fileTask?.IsCompleted != false)
            {
                nextFiles = ticks + 5_000;
                fileTask = Task.Run(RefreshStatusLines);
            }
            if (!disposed && ticks >= nextClaude && claudeTask?.IsCompleted != false)
            {
                nextClaude = ticks + 5 * 60_000;
                claudeTask = Task.Run(RefreshClaude);
            }
            var now = UtcNow();
            var claudeProvider = claudeLogin.Status == "signed-out" ? State("claude", "LOGIN") : Fresh(claude, now);
            PcProvider[] providers = [Fresh(codex, now),
                claudeProvider with { AuthStatus = claudeLogin.Status, Plan = claudeLogin.Plan }, Fresh(antigravity, now)];
            var observed = providers.Max(p => p.MeasuredAt) ?? createdAt;
            return new(observed, providers, daily, resets, claudeLogin.Status == "signed-out" ? null : claudeDays);
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            lifetime.Cancel();
            var tasks = Task.WhenAll(codexTask ?? Task.CompletedTask, fileTask ?? Task.CompletedTask, claudeTask ?? Task.CompletedTask);
            _ = tasks.ContinueWith(_ => lifetime.Dispose(), TaskScheduler.Default);
        }
    }

    private async Task RefreshClaude()
    {
        var auth = await readClaudeAccount(lifetime.Token).ConfigureAwait(false);
        lock (gate) claudeLogin = auth;
        if (lifetime.IsCancellationRequested || auth.Status == "signed-out") return;
        try
        {
            var history = claudeHistory.Read(DateTimeOffset.Now, lifetime.Token);
            lock (gate) claudeDays = history;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or OperationCanceledException)
        {
            lock (gate) claudeDays = null;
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
        lock (gate) { claude = c; antigravity = a; }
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
            if (measured is not (>= 1_000_000_000_000 and <= 4_102_444_800_000) || measured > UtcNow() + 60_000)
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
        PcProvider provider = State("codex", "ERROR");
        PcReset[] credits = [];
        PcDay[] days = [];
        try
        {
            var exe = codexOverride ?? FindCodex();
            if (!File.Exists(exe)) { provider = State("codex", "INSTALL"); return; }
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
                var now = UtcNow();
                if (result.ValueKind == JsonValueKind.Object)
                {
                    provider = ParseCodexLimits(result, now);
                    credits = ParseResets(result);
                }
                else provider = State("codex", RpcError(Field(limits.RootElement, "error")), now);
                // Show the quota immediately, even if token history is slower or unsupported by an older CLI.
                lock (gate) { codex = provider; resets = credits; daily = []; }
                if (provider.Plan == null && provider.Status != "LOGIN")
                {
                    await Send(process, """{"method":"account/read","id":4,"params":{"refreshToken":false}}""", cancel);
                    using var account = await Reply(process, 4, cancel);
                    provider = provider with { Plan = PcUsagePlans.CodexAccount(Field(Field(account.RootElement, "result"), "account")) };
                    lock (gate) codex = provider;
                }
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
            lock (gate) { codex = provider; daily = days; resets = credits; }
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

    internal static PcProvider ParseCodexLimits(JsonElement result, long now)
    {
        var bucket = Field(Field(result, "rateLimitsByLimitId"), "codex");
        if (bucket.ValueKind != JsonValueKind.Object) bucket = Field(result, "rateLimits");
        if (StringValue(bucket, "limitId") is { } id && id != "codex") return State("codex", "NONE", now);
        var windows = new Dictionary<int, PcLimit>();
        foreach (var name in new[] { "primary", "secondary" })
        {
            var window = Field(bucket, name);
            var used = Percentage(window, "usedPercent");
            if (used == null || Integer(window, "windowDurationMins") is not long duration || duration is < 1 or > 525_600) continue;
            var reset = EpochSeconds(window, "resetsAt");
            windows.TryAdd((int)duration, new(duration switch { 300 => "5h", 10080 => "7d", _ => $"{duration}m" },
                100 - used.Value, reset, (int)duration));
        }
        var shortWindow = windows.GetValueOrDefault(300);
        var week = windows.GetValueOrDefault(10080);
        return new PcProvider("codex", windows.Count == 0 ? "NONE" : "OK",
            shortWindow?.Remaining, week?.Remaining, shortWindow?.ResetsAt, week?.ResetsAt, now)
        {
            Limits = windows.Values.OrderBy(window => window.Minutes).ToArray(),
            Plan = PcUsagePlans.Codex(StringValue(bucket, "planType")),
            Source = "app"
        };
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

    private static PcProvider Fresh(PcProvider value, long now)
    {
        if (value.Status is not ("OK" or "NONE") || value.MeasuredAt is not long observed) return value;
        if (now - observed > FreshForMs || observed > now + 60_000) return State(value.Id, "STALE", observed);
        if (value.Status == "NONE") return value;
        var sh = value.ShortReset <= now ? null : value.Short;
        var wk = value.WeeklyReset <= now ? null : value.Weekly;
        var active = value.Limits?.Any(window => window.ResetsAt == null || window.ResetsAt > now) == true;
        return value with
        {
            Short = sh, Weekly = wk, ShortReset = sh == null ? null : value.ShortReset,
            WeeklyReset = wk == null ? null : value.WeeklyReset, Status = sh == null && wk == null && !active ? "STALE" : "OK"
        };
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
    private static long UtcNow() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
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
