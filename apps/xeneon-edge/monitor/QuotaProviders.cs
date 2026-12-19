using System.Diagnostics;
using System.Text;
using System.Text.Json;
using ProPig.Habits;
using static QuotaMonitor;

// Account queries only. No prompts, credit redemption, writes, token refresh or account discovery.
internal sealed class QuotaProviders(string directory)
{
    private readonly PcClaudeLimits claude = new();
    private static readonly string Local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    public async Task<Result> Fetch(string service, CancellationToken cancel)
    {
        if (service == "claude")
        {
            if (!AutoEnabled(directory)) return new("off");
            var response = await claude.Fetch(Now(), cancel).ConfigureAwait(false);
            if (!AutoEnabled(directory)) return new("off");
            if (response.Outcome != PcClaudeLimits.Outcome.Ok)
                return new(response.Outcome switch {
                    PcClaudeLimits.Outcome.NoLogin or PcClaudeLimits.Outcome.Unauthorized => "login",
                    PcClaudeLimits.Outcome.Expired => "expired",
                    PcClaudeLimits.Outcome.Busy => "busy", _ => "error"
                });
            var rows = response.Windows.Select(w => new Window(w.Id, w.Used, w.ResetsAt)).ToArray();
            return FromRows(Now(), rows);
        }
        if (service == "codex")
            return await RunCli(FindCodex(), "app-server", ReadCodex, cancel).ConfigureAwait(false);
        return await RunCli(Path.Combine(Local, "agy", "bin", "agy.exe"), "usage", ReadGemini, cancel).ConfigureAwait(false);
    }

    private static string? FindCodex()
    {
        string installed = Path.Combine(Local, "Programs", "OpenAI", "Codex", "bin", "codex.exe");
        if (File.Exists(installed)) return installed;
        foreach (var part in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            var folder = part.Trim().Trim('"');
            if (!Path.IsPathFullyQualified(folder) || folder.StartsWith(@"\\", StringComparison.Ordinal)) continue;
            string exe = Path.Combine(folder, "codex.exe");
            if (File.Exists(exe)) return exe;
        }
        return null;
    }

    private static async Task<Result> RunCli(string? path, string command,
        Func<Process,CancellationToken,Task<Result>> read, CancellationToken cancel)
    {
        if (!File.Exists(path)) return new("install");
        var start = new ProcessStartInfo(path) {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
            RedirectStandardError = true, RedirectStandardInput = true,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8,
            WorkingDirectory = Environment.SystemDirectory
        };
        start.ArgumentList.Add(command);
        if (command == "usage") start.ArgumentList.Add("--json");
        using var process = Process.Start(start);
        if (process == null) return new("error");
        var discard = process.StandardError.BaseStream.CopyToAsync(Stream.Null, cancel);
        try { return await read(process, cancel).ConfigureAwait(false); }
        finally
        {
            try { process.StandardInput.Close(); } catch (IOException) { }
            using var grace = new CancellationTokenSource(TimeSpan.FromSeconds(1));
            try { await process.WaitForExitAsync(grace.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) {
                try { if (!process.HasExited) process.Kill(entireProcessTree:true); }
                catch (InvalidOperationException) { }
            }
            try { await discard.WaitAsync(grace.Token).ConfigureAwait(false); }
            catch (Exception e) when (e is IOException or OperationCanceledException) { }
        }
    }

    private static async Task<Result> ReadGemini(Process child, CancellationToken cancel)
    {
        child.StandardInput.Close();
        string text = await child.StandardOutput.ReadToEndAsync(cancel).ConfigureAwait(false);
        await child.WaitForExitAsync(cancel).ConfigureAwait(false);
        if (child.ExitCode != 0 || text.Length > 262144) return new("error");
        return ParseGemini(text, Now()) is { } reading ? new("ok", reading) : new("none");
    }

    private static async Task<Result> ReadCodex(Process process, CancellationToken cancel)
    {
        async Task Send(string message)
        {
            await process.StandardInput.WriteLineAsync(message.AsMemory(), cancel);
            await process.StandardInput.FlushAsync(cancel);
        }
        async Task<JsonDocument> Reply(int id)
        {
            for (int i = 0; i < 128; i++)
            {
                string? line = await process.StandardOutput.ReadLineAsync(cancel);
                if (line == null || line.Length > 1_048_576) throw new InvalidDataException();
                var json = JsonDocument.Parse(line, new JsonDocumentOptions {MaxDepth=32});
                if (Integer(json.RootElement, "id") == id) return json;
                json.Dispose();
            }
            throw new InvalidDataException();
        }
        await Send("""{"id":1,"method":"initialize","params":{"clientInfo":{"name":"xeneon_edge_monitor","title":"XENEON EDGE","version":"1.0"},"capabilities":{"explicitGatewayOauth":true}}}""");
        using var hello = await Reply(1);
        if (Field(hello.RootElement, "result").ValueKind != JsonValueKind.Object) return new("error");
        await Send("""{"method":"initialized","params":{}}""");
        await Send("""{"id":2,"method":"account/rateLimits/read","params":{}}""");
        using var reply = await Reply(2);
        return ParseCodex(reply.RootElement, Now());
    }

    private static JsonElement Field(JsonElement node, string name) =>
        node.ValueKind == JsonValueKind.Object && node.TryGetProperty(name, out var value) ? value : default;
    private static long? Integer(JsonElement node, string key) =>
        Field(node,key) is {ValueKind:JsonValueKind.Number} number && number.TryGetInt64(out long n) ? n : null;
    private static string? Text(JsonElement node, string key) =>
        Field(node, key) is {ValueKind:JsonValueKind.String} value ? value.GetString() : null;
    private static long? Epoch(JsonElement node, string key) => Integer(node,key) switch
    {
        >= 1_000_000_000 and <= 4_102_444_800 and long seconds => seconds * 1000,
        >= 1_000_000_000_000 and <= 4_102_444_800_000 and long millis => millis,
        _ => null
    };

    internal static Result ParseCodex(JsonElement reply, long now)
    {
        var result = Field(reply, "result");
        if (result.ValueKind != JsonValueKind.Object)
        {
            var error = Field(reply, "error");
            string message = Text(error,"message") ?? "";
            bool Has(string term) => message.Contains(term, StringComparison.OrdinalIgnoreCase);
            if (Integer(error, "code") == 429 || Has("429") || Has("too many requests")) return new("busy");
            if (Integer(error, "code") == 401 || Has("login") || Has("logged in") || Has("sign in") ||
                Has("unauthorized") || Has("authentication")) return new("login");
            return new("error");
        }

        var bucket = Field(Field(result, "rateLimitsByLimitId"), "codex");
        if (bucket.ValueKind != JsonValueKind.Object) bucket = Field(result, "rateLimits");
        var rows = new List<Window>();
        if (Text(bucket, "limitId") is null or "codex")
        {
            foreach (string part in new[] { "primary", "secondary" })
            {
                var window = Field(bucket, part);
                string? id = Integer(window, "windowDurationMins") switch { 300 => "5h", 10080 => "7d", _ => null };
                if (id == null || Field(window,"usedPercent") is not { ValueKind:JsonValueKind.Number } percent ||
                    !percent.TryGetDouble(out var used) || used is not (>= 0 and <= 100)) continue;
                long? reset = Epoch(window, "resetsAt");
                if (reset == null && Field(window,"resetsAt").ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined)) continue;
                rows.Add(new(id, used, reset));
            }
        }
        var credits = Field(result, "rateLimitResetCredits");
        Stock? stock = null;
        // availableCount is authoritative. An absent field must never be rendered as zero.
        if (Integer(credits,"availableCount") is long count and >= 0 and <= 10000)
        {
            var expiry = new List<long>();
            if (count > 0 && Field(credits,"credits") is { ValueKind:JsonValueKind.Array } items)
                foreach (var item in items.EnumerateArray())
                    if (Text(item,"status") == "available" && Text(item,"resetType") == "codexRateLimits" &&
                        Epoch(item,"expiresAt") is long end && end > now) expiry.Add(end);
            stock = new(now, (int)count, expiry.Order().Take((int)Math.Min(count, 32)).ToArray());
        }
        return FromRows(now, rows.ToArray()) with { Resets = stock };
    }
}
