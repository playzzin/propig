using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;

namespace ProPig.Habits;

// Claude Code account limits without a status line, after AgentMeter's Claude provider (MIT License).
// With the user's one-time consent this reads the OAuth access token Claude Code keeps in
// `<CLAUDE_CONFIG_DIR or ~/.claude>/.credentials.json` and asks Anthropic's usage endpoint.
// * Read-only: the token is never refreshed and the file is never written. Claude Code rotates its
//   refresh token, so a second writer could sign Claude Code out.
// * The token stays in memory for the request and is sent only to api.anthropic.com. It is never
//   logged, cached, written to a file or included in a snapshot.
// * This is an unofficial endpoint: callers keep the status-line value as a fallback.
internal sealed class PcClaudeLimits(string? configDirectory = null, HttpMessageHandler? handler = null)
{
    internal const string UsageUrl = "https://api.anthropic.com/api/oauth/usage";
    internal const string ConsentFile = "claude-auto.json";
    private const int MaxCredentialBytes = 256 * 1024, MaxResponseBytes = 1024 * 1024;
    private static readonly Lazy<HttpClient> Shared = new(() => Client(new SocketsHttpHandler
    {
        AllowAutoRedirect = false, UseCookies = false, PooledConnectionLifetime = TimeSpan.FromMinutes(10)
    }));
    private readonly Lazy<HttpClient> http = handler == null ? Shared : new(() => Client(handler));

    internal enum Outcome { Ok, NoLogin, Expired, Unauthorized, Busy, Failed }
    internal sealed record Result(Outcome Outcome, PcLimitReading[] Windows);

    private static HttpClient Client(HttpMessageHandler inner) => new(inner, disposeHandler: false) { Timeout = TimeSpan.FromSeconds(15) };

    internal static bool Enabled(string dataDirectory) => File.Exists(Path.Combine(dataDirectory, ConsentFile));

    // The widget's "자동 확인 켜기" consent. It never changes Claude Code's own settings.
    internal static string SetConsent(bool enabled, string? dataDirectory = null)
    {
        var directory = dataDirectory ?? PcAiUsage.DataDirectory;
        var file = Path.Combine(directory, ConsentFile);
        try
        {
            if (enabled)
            {
                Directory.CreateDirectory(directory);
                File.WriteAllText(file, JsonSerializer.Serialize(new
                {
                    enabled = true, at = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
                }));
                return "Claude Code 한도 자동 확인을 켰습니다. 이 PC의 Claude Code 로그인으로 Anthropic에서 한도를 읽습니다.";
            }
            if (File.Exists(file)) File.Delete(file);
            return "Claude Code 한도 자동 확인을 껐습니다.";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return "설정을 저장하지 못했습니다. 다시 시도해 주세요.";
        }
    }

    internal static IEnumerable<string> ConfigDirectories(string? configured = null)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var listed = configured ?? Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR");
        var candidates = (listed ?? "").Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Concat(configured == null ? [Path.Combine(home, ".config", "claude"), Path.Combine(home, ".claude")] : []);
        foreach (var raw in candidates)
        {
            var dir = raw.Trim('"');
            if (!Path.IsPathFullyQualified(dir) || dir.StartsWith(@"\\", StringComparison.Ordinal)) continue;
            if (seen.Add(Path.GetFullPath(dir))) yield return dir;
        }
    }

    internal async Task<Result> Fetch(long now, CancellationToken cancel)
    {
        string? token = null;
        long? expires = null;
        foreach (var directory in ConfigDirectories(configDirectory))
        {
            (token, expires) = ReadCredentials(Path.Combine(directory, ".credentials.json"));
            if (token != null) break;
        }
        if (token == null) return new(Outcome.NoLogin, []);
        // An expired token is not refreshed here: Claude Code renews it the next time it runs.
        if (expires is long until && until <= now) return new(Outcome.Expired, []);
        using var request = new HttpRequestMessage(HttpMethod.Get, UsageUrl);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.TryAddWithoutValidation("anthropic-beta", "oauth-2025-04-20");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("geuttun-desktop", "1.0"));
        token = null;
        try
        {
            using var response = await http.Value.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancel).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.TooManyRequests) return new(Outcome.Busy, []);
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) return new(Outcome.Unauthorized, []);
            if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > MaxResponseBytes) return new(Outcome.Failed, []);
            await using var body = await response.Content.ReadAsStreamAsync(cancel).ConfigureAwait(false);
            using var buffer = new MemoryStream();
            var chunk = new byte[16 * 1024];
            int read;
            while ((read = await body.ReadAsync(chunk, cancel).ConfigureAwait(false)) > 0)
            {
                if (buffer.Length + read > MaxResponseBytes) return new(Outcome.Failed, []);
                buffer.Write(chunk, 0, read);
            }
            using var json = JsonDocument.Parse(buffer.ToArray(), new JsonDocumentOptions { MaxDepth = 32 });
            return new(Outcome.Ok, Parse(json.RootElement));
        }
        catch (Exception error) when (error is HttpRequestException or IOException or JsonException or TaskCanceledException)
        {
            // Fixed outcomes only: a transport message is never shown or stored.
            cancel.ThrowIfCancellationRequested();
            return new(Outcome.Failed, []);
        }
    }

    private static (string? Token, long? Expires) ReadCredentials(string file)
    {
        try
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length is < 2 or > MaxCredentialBytes) return (null, null);
            using var json = JsonDocument.Parse(stream, new JsonDocumentOptions { MaxDepth = 16 });
            var oauth = Field(json.RootElement, "claudeAiOauth");
            if (Field(oauth, "accessToken") is not { ValueKind: JsonValueKind.String } access ||
                access.GetString() is not { Length: > 0 and <= 8192 } token) return (null, null);
            long? expires = Field(oauth, "expiresAt") is { ValueKind: JsonValueKind.Number } at && at.TryGetDouble(out var value) &&
                double.IsFinite(value) ? (long)value : null;
            return (token, expires);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            return (null, null);
        }
    }

    // `/api/oauth/usage` in its classic form (five_hour, seven_day, seven_day_<model>) and the newer `limits[]`
    // list. Unknown fields are ignored.
    internal static PcLimitReading[] Parse(JsonElement json)
    {
        var output = new List<PcLimitReading>();
        if (json.ValueKind != JsonValueKind.Object) return [];
        void Add(string id, double used, long? reset, int minutes, string? model)
        {
            if (output.Count < 24 && !output.Any(window => window.Id == id)) output.Add(new(id, used, reset, minutes, model));
        }
        foreach (var (field, id, minutes, model) in new (string, string, int, string?)[]
            { ("five_hour", "5h", 300, null), ("seven_day", "7d", 10080, null), ("seven_day_opus", "7d_opus", 10080, "Opus"),
              ("seven_day_sonnet", "7d_sonnet", 10080, "Sonnet") })
        {
            var window = Field(json, field);
            if (Percent(window, "utilization") is double used) Add(id, used, Time(Field(window, "resets_at")), minutes, model);
        }
        foreach (var property in json.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal))
        {
            var name = property.Name;
            var (prefix, minutes) = name.StartsWith("seven_day_", StringComparison.Ordinal) ? (name[10..], 10080)
                : name.StartsWith("five_hour_", StringComparison.Ordinal) ? (name[10..], 300) : ("", 0);
            if (prefix.Length == 0 || prefix is "opus" or "sonnet" or "oauth_apps" || prefix.Contains("overage", StringComparison.Ordinal) ||
                prefix.Contains("breakdown", StringComparison.Ordinal) || prefix.EndsWith("dollars", StringComparison.Ordinal)) continue;
            if (Percent(property.Value, "utilization") is double used)
                AddModel(output, ModelLabel(prefix), used, Time(Field(property.Value, "resets_at")), minutes);
        }
        if (Field(json, "limits") is { ValueKind: JsonValueKind.Array } limits)
        {
            foreach (var limit in limits.EnumerateArray().Take(64))
            {
                var kind = Text(Field(limit, "kind")) ?? "";
                var group = Text(Field(limit, "group")) ?? "";
                if ((Percent(limit, "percent") ?? Percent(limit, "utilization")) is not double used) continue;
                var reset = Time(Field(limit, "resets_at"));
                var session = kind.Contains("session", StringComparison.Ordinal) || group == "session";
                var scope = Field(Field(limit, "scope"), "model");
                var model = Text(Field(scope, "display_name")) ?? Text(Field(scope, "id"));
                if (model != null) AddModel(output, model, used, reset, session ? 300 : 10080);
                else if (kind == "session") { if (!output.Any(w => w.Id == "5h")) output.Insert(0, new("5h", used, reset, 300)); }
                else if (kind == "weekly_all" && !output.Any(w => w.Id == "7d"))
                {
                    var at = output.FindIndex(w => w.Id != "5h");
                    output.Insert(at >= 0 ? at : output.Count, new("7d", used, reset, 10080));
                }
            }
        }
        if (Field(json, "model_scoped") is { ValueKind: JsonValueKind.Array } scoped)
            foreach (var model in scoped.EnumerateArray().Take(32))
                if (Text(Field(model, "display_name")) is string name && (Percent(model, "utilization") ?? Percent(model, "percent")) is double used)
                    AddModel(output, name, used, Time(Field(model, "resets_at")), 10080);
        return output.ToArray();
    }

    private static void AddModel(List<PcLimitReading> output, string name, double used, long? reset, int minutes)
    {
        name = name.Trim();
        var slug = string.Join('_', new string(name.ToLowerInvariant().Select(c => char.IsAsciiLetterOrDigit(c) ? c : '_').ToArray())
            .Split('_', StringSplitOptions.RemoveEmptyEntries));
        if (slug.Length == 0 || name.Length > 40 || name.Any(char.IsControl)) return;
        var id = (minutes == 300 ? "5h_" : "7d_") + slug;
        if (output.Count < 24 && !output.Any(window => window.Id == id)) output.Add(new(id, used, reset, minutes, name));
    }

    // "fable" -> "Fable", "opus_4" -> "Opus 4".
    private static string ModelLabel(string key) => string.Join(' ', key.Split('_', StringSplitOptions.RemoveEmptyEntries)
        .Select(word => char.ToUpperInvariant(word[0]) + word[1..]));

    internal static JsonElement Field(JsonElement j, string name) =>
        j.ValueKind == JsonValueKind.Object && j.TryGetProperty(name, out var value) ? value : default;

    private static string? Text(JsonElement value) =>
        value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } text ? text : null;

    private static double? Percent(JsonElement j, string name) =>
        Field(j, name) is { ValueKind: JsonValueKind.Number } v && v.TryGetDouble(out var n) && double.IsFinite(n) ? Math.Clamp(n, 0, 100) : null;

    // An ISO-8601 string or an epoch number in seconds or milliseconds.
    internal static long? Time(JsonElement value)
    {
        long? ms = value.ValueKind switch
        {
            JsonValueKind.Number when value.TryGetDouble(out var n) && double.IsFinite(n) && n > 0 =>
                n < 100_000_000_000 ? (long)(n * 1000) : (long)n,
            JsonValueKind.String when DateTimeOffset.TryParse(value.GetString(), CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal, out var parsed) => parsed.ToUnixTimeMilliseconds(),
            _ => null
        };
        return ms is >= 1_000_000_000_000 and <= 4_102_444_800_000 ? ms : null;
    }
}
