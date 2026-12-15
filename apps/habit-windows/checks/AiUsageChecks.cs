using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using ProPig.Habits;

// Fixed inputs for the AgentMeter-style usage collection: no network, no real profile folders.
internal static class AiUsageChecks
{
    private const long Minute = 60_000, Hour = 60 * Minute;

    internal static async Task Run(string scratch)
    {
        CheckOAuthUsage();
        CheckCodexLogs(Directory.CreateDirectory(Path.Combine(scratch, "codex")).FullName);
        CheckForecast();
        CheckResetAndDisplay();
        await CheckClaudeAccountLimits(Directory.CreateDirectory(Path.Combine(scratch, "claude-api")).FullName);
        Console.WriteLine("PASS AI usage: Anthropic usage responses, Codex rollouts, ledger, forecast, reset, 429 backoff and token privacy.");
    }

    private static void CheckOAuthUsage()
    {
        using var classic = JsonDocument.Parse("""
            {"five_hour":{"utilization":42.5,"resets_at":"2026-12-07T05:00:00.123456+00:00"},
             "seven_day":{"utilization":150,"resets_at":"2026-12-10T00:00:00Z"},
             "seven_day_opus":{"utilization":70,"resets_at":null},
             "seven_day_sonnet":null,
             "seven_day_oauth_apps":{"utilization":5},
             "seven_day_fable":{"utilization":12,"resets_at":"2026-12-11T00:00:00Z"},
             "five_hour_overage_dollars":{"utilization":9},
             "extra_usage":{"is_enabled":true,"utilization":3},
             "future_field":{"nested":[1,2,3]}}
            """);
        var windows = PcClaudeLimits.Parse(classic.RootElement);
        Check(windows.Select(w => w.Id).SequenceEqual(["5h", "7d", "7d_opus", "7d_fable"]) &&
            windows[0] is { Used: 42.5, Minutes: 300, Model: null } && windows[0].ResetsAt == DateTimeOffset.Parse("2026-12-07T05:00:00.123Z").ToUnixTimeMilliseconds() &&
            windows[1] is { Used: 100, Minutes: 10080 } && windows[2] is { Used: 70, ResetsAt: null, Model: "Opus" } &&
            windows[3] is { Used: 12, Model: "Fable", Minutes: 10080 },
            "Classic usage fields, per-model weekly windows and clamped values parse; unknown and billing fields are ignored.");

        using var listed = JsonDocument.Parse("""
            {"five_hour":null,
             "limits":[{"kind":"session","percent":30,"resets_at":1796600000},
                       {"kind":"weekly_all","utilization":55,"resets_at":"2026-12-10T00:00:00Z"},
                       {"kind":"weekly_scoped","percent":43,"resets_at":"2026-12-12T00:00:00Z","scope":{"model":{"id":null,"display_name":"Fable"}},"is_active":true},
                       {"kind":"session_scoped","group":"session","percent":8,"scope":{"model":{"id":"opus"}}},
                       {"kind":"weird","percent":"x"},
                       "not-an-object"]}
            """);
        var limits = PcClaudeLimits.Parse(listed.RootElement);
        Check(limits.Select(w => w.Id).SequenceEqual(["5h", "7d", "7d_fable", "5h_opus"]) &&
            limits[0] is { Used: 30, ResetsAt: 1_796_600_000_000 } && limits[1].Used == 55 &&
            limits[2] is { Used: 43, Model: "Fable" } && limits[3] is { Used: 8, Minutes: 300, Model: "opus" },
            "The newer limits[] list fills the all-model windows and adds per-model windows.");
        using var odd = JsonDocument.Parse("""["unexpected"]""");
        Check(PcClaudeLimits.Parse(odd.RootElement).Length == 0, "An unexpected response shape yields no windows.");
    }

    private static void CheckCodexLogs(string home)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        // Keep every event on today's local date so today's totals are deterministic near midnight.
        var midnight = new DateTimeOffset(DateTime.Today).ToUnixTimeMilliseconds();
        var start = Math.Max(now - 2 * Hour, midnight + Minute);
        var day = DateTimeOffset.FromUnixTimeMilliseconds(start).ToLocalTime();
        var folder = Directory.CreateDirectory(Path.Combine(home, "sessions", day.ToString("yyyy"), day.ToString("MM"), day.ToString("dd"))).FullName;
        string Iso(long ms) => DateTimeOffset.FromUnixTimeMilliseconds(ms).ToString("O");
        long resetWeek = (now + 3 * 24 * Hour) / 1000;
        string Meta(object source) => JsonSerializer.Serialize(new { type = "session_meta", timestamp = Iso(start), payload = new { id = "PRIVATE_SESSION", cwd = "C:/PRIVATE_PROJECT", source } });
        string Turn(string model) => JsonSerializer.Serialize(new { type = "turn_context", timestamp = Iso(start), payload = new { model, cwd = "C:/PRIVATE_PROJECT" } });
        string Count(long ts, long total, long input, long cached, long output, double used5h, double resetSeconds, string? limitId = "codex") =>
            JsonSerializer.Serialize(new
            {
                type = "event_msg", timestamp = Iso(ts),
                payload = new
                {
                    type = "token_count",
                    info = new
                    {
                        total_token_usage = new { total_tokens = total },
                        last_token_usage = new { input_tokens = input, cached_input_tokens = cached, output_tokens = output, total_tokens = input + output }
                    },
                    rate_limits = new
                    {
                        limit_id = limitId,
                        primary = new { used_percent = used5h, window_minutes = 300, resets_in_seconds = resetSeconds },
                        secondary = new { used_percent = 40.0, window_minutes = 10080, resets_at = resetWeek }
                    }
                }
            });
        void Write(string name, params string[] lines) =>
            File.WriteAllText(Path.Combine(folder, name), string.Join("\n", lines) + "\n", new UTF8Encoding(false));
        var user = Path.Combine(folder, "rollout-user.jsonl");
        Write("rollout-user.jsonl", Meta("cli"), Turn("gpt-5.3-codex"),
            Count(start, 1000, 800, 600, 200, 20, 3600),
            Count(start, 1000, 800, 600, 200, 20, 3600),                       // repeated emission of the same turn
            Count(start + Minute, 2000, 900, 0, 100, 1, 6 * 3600),            // contradicts the running window: held
            Count(start + 2 * Minute, 2500, 300, 0, 200, 99, 3600, "other"));  // another quota: tokens only
        Write("rollout-background.jsonl", Meta(new Dictionary<string, string> { ["internal"] = "memory_consolidation" }),
            Count(start + 3 * Minute, 50, 100, 0, 10, 0, 60));
        var ledger = new PcUsageLedger(Path.Combine(home, "ledger"));
        ledger.Load();
        var logs = new PcCodexLogs(home);
        long budget = 64L * 1024 * 1024;
        var activity = logs.Scan(ledger, now, ref budget, CancellationToken.None);
        // User turns: (800-600)+200+0.1*600 = 460, then 900+100 = 1000, then 300+200 = 500. Background: 110.
        Check(activity == 1960 && ledger.Today("codex", now) is { Tokens: 2070, Unpriced: 110 } today &&
            Math.Abs(today.Cost!.Value - (200 * 1.25 + 200 * 10 + 600 * 0.125 + 900 * 1.25 + 100 * 10 + 300 * 1.25 + 200 * 10) / 1e6) < 1e-12,
            "Cached input is subtracted, duplicates count once and background sessions count only as tokens.");
        var limits = ledger.Limits("codex")!;
        Check(limits is { Source: "log" } && limits.At == start + Minute &&
            limits.Windows.Single(w => w.Id == "5h") is { Used: 20, Minutes: 300 } five && five.ResetsAt == start + 3600_000 &&
            limits.Windows.Single(w => w.Id == "7d") is { Used: 40 } week && week.ResetsAt == resetWeek * 1000,
            "A contradicting snapshot is held, other quotas and background sessions never change the limits, and resets_in_seconds uses the event time.");
        File.AppendAllText(user, Count(start + 32 * Minute, 3000, 10, 0, 10, 2, 5.5 * 3600) + "\n");
        logs.Scan(ledger, now, ref budget, CancellationToken.None);
        Check(ledger.Limits("codex")!.Windows.Single(w => w.Id == "5h").Used == 2,
            "A contradiction that keeps coming for 30 minutes is believed (an early reset).");
        ledger.Save(now, force: true);
        var saved = File.ReadAllText(Path.Combine(home, "ledger", PcUsageLedger.FileName));
        Check(!saved.Contains("PRIVATE_") && !saved.Contains("rollout-"), "Session IDs, folders and file names never reach the ledger.");
        var restarted = new PcUsageLedger(Path.Combine(home, "ledger"));
        restarted.Load();
        Check(new PcCodexLogs(home).Scan(restarted, now, ref budget, CancellationToken.None) == 0 &&
            restarted.Today("codex", now)!.Tokens == ledger.Today("codex", now)!.Tokens,
            "Restarting with the saved ledger does not count Codex turns twice.");
    }

    private static void CheckForecast()
    {
        var now = 1_800_000_000_000L;
        var window = new PcLimitReading("5h", 30, now + 4 * Hour, 300);
        var rising = PcUsageForecast.Estimate(window, [(now - 120 * Minute, 80), (now - 60 * Minute, 10), (now, 30)], now);
        Check(rising.RatePerHour == 20 && rising.Eta == now + (long)(3.5 * Hour),
            "The burn rate uses samples after the last drop within the recent horizon, and the limit runs out before its reset.");
        var paced = PcUsageForecast.Estimate(new("5h", 50, now + 3 * Hour, 300), [], now);
        Check(paced.RatePerHour == 25 && paced.Eta == now + 2 * Hour, "Without samples the pace since the window began is used.");
        var slow = PcUsageForecast.Estimate(new("5h", 10, now + Hour, 300), [(now - 30 * Minute, 9), (now, 10)], now);
        Check(slow.RatePerHour == 2 && slow.Eta == null, "A limit that lasts past its reset has no exhaustion time.");
        var brief = PcUsageForecast.Estimate(new("5h", 10, now + 4 * Hour, 300), [(now - 5 * Minute, 5), (now, 10)], now);
        Check(brief.RatePerHour == 10 && brief.Eta == null, "Samples spanning under ten minutes fall back to the pace since the window began.");
        var weekly = PcUsageForecast.Estimate(new("7d", 40, now + 2 * 24 * Hour, 10080), [(now - 20 * Hour, 20), (now, 40)], now);
        Check(weekly.RatePerHour == 1, "Weekly windows look back 24 hours.");
        var at = DateTimeOffset.FromUnixTimeMilliseconds(now);
        Check(NativeUsageModel.Severity(new("5h", 15, null, 300), at) == NativeUsageModel.Level.Warning &&
            NativeUsageModel.Severity(new("5h", 4, null, 300), at) == NativeUsageModel.Level.Danger &&
            NativeUsageModel.Severity(new("5h", 50, now + Hour, 300, Eta: now + 30 * Minute), at) == NativeUsageModel.Level.Warning &&
            NativeUsageModel.Severity(new("5h", 50, now + Hour, 300, Eta: now + 5 * Minute), at) == NativeUsageModel.Level.Danger &&
            NativeUsageModel.Severity(new("5h", 50, now + Hour, 300, Eta: now + 2 * Hour), at) == NativeUsageModel.Level.Normal &&
            NativeUsageModel.Exhaustion(new("5h", 50, now + Hour, 300, Eta: now + 30 * Minute), at).EndsWith("소진 예상"),
            "Warnings start at 80% used or an hour before running out; danger at 95% or ten minutes.");
    }

    private static void CheckResetAndDisplay()
    {
        var now = new DateTimeOffset(2026, 12, 7, 3, 0, 0, TimeSpan.Zero);
        var ms = now.ToUnixTimeMilliseconds();
        var provider = new PcProvider("claude", "OK", 20, 60, ms - Minute, ms + 3 * 24 * Hour, ms - 2 * Minute, "connected")
        {
            Limits = [new("5h", 20, ms - Minute, 300), new("7d", 60, ms + 3 * 24 * Hour, 10080), new("7d_opus", 35, ms + 26 * Hour, 10080, "Opus")],
            Source = "api", Today = new("2026-12-07", 123_456, 1.234, 0)
        };
        var current = NativeUsageModel.Current(provider, now)!;
        var windows = NativeUsageModel.Windows(current);
        Check(current is { Short: null, Weekly: 60 } && windows[0] is { Remaining: 20, Expired: true, Eta: null } &&
            windows[0].ResetsAt == ms - Minute && NativeUsageModel.Reset(null, now, expired: true) == "갱신 대기",
            "A passed reset retains its measured share only as history, independently of the weekly window.");
        Check(NativeUsageModel.Reset(ms + 3 * 24 * Hour, now) == "3일 후 초기화" &&
            NativeUsageModel.Reset(ms + 26 * Hour + 5 * Minute, now) == "26시간 5분 후 초기화" &&
            NativeUsageModel.Reset(ms + 9 * Minute, now) == "9분 후 초기화",
            "Resets are relative: whole days from two days, otherwise hours and minutes.");
        Check(NativeUsageModel.Label("claude", windows[1]) == "7일 잔여" && NativeUsageModel.Label("codex", windows[1]) == "7일 잔여" &&
            NativeUsageModel.Label("claude", windows[2]) == "Opus 주간 잔여",
            "Model windows are labelled with their model.");
        Check(NativeUsageModel.Spend(provider.Today) == "오늘 $1.23 · 가중 토큰 123,456 (API 정가 환산)" &&
            NativeUsageModel.Spend(new("2026-12-07", 10, null, 10)).Contains("금액 없음"),
            "Today's cost is labelled as an API list-price estimate.");
        var dim = NativeUsageModel.Current(provider with { MeasuredAt = ms - 25 * Minute }, now)!;
        Check(dim.Status == "OK" && NativeUsageModel.Dimmed(dim, now) && NativeUsageModel.Stamp(dim.MeasuredAt, now) == "25분 전 측정" &&
            !NativeUsageModel.Dimmed(current, now),
            "Readings older than ten minutes stay visible, dimmed, with their age.");
        var old = NativeUsageModel.Current(provider with { MeasuredAt = ms - 7 * Hour }, now)!;
        Check(old is { Status: "STALE", Short: null, Limits: null } && NativeUsageModel.Stamp(old.MeasuredAt, now).StartsWith("이전 측정"),
            "Readings older than six hours are no longer shown as limits.");
        var shared = new PcSnapshot(1, ms, new(ms, null, null, null, null, null, null, [], null), null,
            new(ms, [provider], [], [], null), null).ForSharing(null, PcShareItems.All);
        var json = JsonSerializer.Serialize(shared, PcWidgetSampler.Json);
        Check(shared.Usage!.Providers[0] is { Limits: null, Today: null, Source: null, Weekly: 60 } &&
            !json.Contains("\"limits\"") && !json.Contains("\"today\"") && !json.Contains("cost", StringComparison.OrdinalIgnoreCase),
            "Web sharing keeps its existing fields; per-model windows, tokens and cost stay on this PC.");
    }

    private sealed class FakeAnthropic(Func<int, HttpStatusCode> status, Func<long> clock) : HttpMessageHandler
    {
        internal int Requests;
        internal readonly List<string> Seen = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            var count = Interlocked.Increment(ref Requests);
            Seen.Add($"{request.Method} {request.RequestUri} {request.Headers.Authorization} {string.Join(",", request.Headers.GetValues("anthropic-beta"))}");
            var code = status(count);
            var reset = DateTimeOffset.FromUnixTimeMilliseconds(clock() + Minute).ToString("O");
            return Task.FromResult(new HttpResponseMessage(code)
            {
                Content = new StringContent(code == HttpStatusCode.OK
                    ? $$$"""{"five_hour":{"utilization":25,"resets_at":"{{{reset}}}"},"seven_day":{"utilization":50,"resets_at":null},"seven_day_opus":{"utilization":10}}"""
                    : """{"error":{"type":"rate_limit_error"}}""", Encoding.UTF8, "application/json")
            });
        }
    }

    private static async Task CheckClaudeAccountLimits(string root)
    {
        const string token = "sk-ant-oat01-FIXTURE-NOT-A-REAL-TOKEN";
        var config = Directory.CreateDirectory(Path.Combine(root, "config")).FullName;
        var data = Directory.CreateDirectory(Path.Combine(root, "data")).FullName;
        var clock = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        void Credentials(long expires) => File.WriteAllText(Path.Combine(config, ".credentials.json"),
            JsonSerializer.Serialize(new { claudeAiOauth = new { accessToken = token, refreshToken = "FIXTURE-REFRESH", expiresAt = expires } }));
        Credentials(clock + 10 * Hour);
        var before = File.ReadAllBytes(Path.Combine(config, ".credentials.json"));
        var fake = new FakeAnthropic(n => n <= 3 ? HttpStatusCode.TooManyRequests : HttpStatusCode.OK, () => clock);
        PcAiUsage Usage(FakeAnthropic handler) => new(data, Path.Combine(root, "no-codex.exe"), new PcClaudeUsage(Path.Combine(root, "no-claude")),
            _ => Task.FromResult("connected"), new PcCodexLogs(Path.Combine(root, "no-codex")), new PcClaudeLimits(config, handler), () => clock);

        using (var off = Usage(fake))
        {
            off.Sample();
            await off.Idle();
            // INSTALL on a machine without Claude Code (the CI runner), SETUP where it is installed.
            Check(fake.Requests == 0 && off.Sample().Providers.Single(p => p.Id == "claude").Status is "SETUP" or "INSTALL",
                "Without the one-time consent the token is not read and the widget asks to turn the check on.");
            var line = Path.Combine(data, "claude.json");
            var measured = clock - 7 * Hour;
            File.WriteAllText(line, $$"""{"status":"OK","measuredAt":{{measured}},"short":99,"weekly":100}""");
            var old = NativeUsageModel.Current(off.Sample().Providers.Single(p => p.Id == "claude"), DateTimeOffset.FromUnixTimeMilliseconds(clock));
            Check(fake.Requests == 0 && old is { Status: "SETUP" or "INSTALL", Weekly: null } &&
                (old.Status != "SETUP" || NativeUsageModel.Guidance("claude", old).Contains("자동 확인 켜기")),
                "An old status-line reading without consent points to the automatic check, not to the old value.");
            File.Delete(line);
        }
        Check(PcClaudeLimits.SetConsent(true, data).Contains("켰습니다"), "The consent is stored for this Windows user.");
        using var usage = Usage(fake);
        async Task<int> At(long time)
        {
            clock = time;
            usage.Sample();
            await usage.Idle();
            return fake.Requests;
        }
        var t0 = clock;
        Check(await At(t0) == 1 && usage.Sample().Providers.Single(p => p.Id == "claude").Status == "BUSY", "A 429 is reported as a temporary limit.");
        Check(await At(t0 + 2 * PcAiUsage.ApiEvery - 1000) == 1 && await At(t0 + 2 * PcAiUsage.ApiEvery) == 2,
            "After a 429 the next request waits two check intervals.");
        var t1 = clock;
        Check(await At(t1 + 4 * PcAiUsage.ApiEvery - 1000) == 2 && await At(t1 + 4 * PcAiUsage.ApiEvery) == 3,
            "A second 429 waits four check intervals.");
        var t2 = clock;
        Check(await At(t2 + 4 * PcAiUsage.ApiEvery) == 4, "Four intervals is the longest wait.");
        var claude = usage.Sample().Providers.Single(p => p.Id == "claude");
        Check(claude is { Status: "OK", Short: 75, Weekly: 50, Source: "api" } &&
            claude.Limits!.Any(l => l is { Id: "7d_opus", Remaining: 90, Model: "Opus" }),
            "A successful reply shows remaining shares, including per-model windows.");
        var t3 = clock;
        Check(await At(t3 + PcAiUsage.ApiEvery - 1000) == 4 && await At(t3 + PcAiUsage.ApiEvery) == 5,
            "A successful reply returns to the normal interval.");
        Check(fake.Seen.All(line => line == $"GET {PcClaudeLimits.UsageUrl} Bearer {token} oauth-2025-04-20"),
            "Only the usage endpoint receives the token, with the OAuth beta header.");

        Check(File.ReadAllBytes(Path.Combine(config, ".credentials.json")).AsSpan().SequenceEqual(before),
            "The credentials file is only read, never refreshed or rewritten.");
        clock += 2 * Minute;
        var expired = usage.Sample().Providers.Single(p => p.Id == "claude");
        Check(expired.Limits!.Single(l => l.Id == "5h") is { Expired: true, Remaining: 75 } && expired.Short == null,
            "Without a new API sample a reset cannot imply a full allowance.");

        Credentials(clock - Minute);
        var requests = fake.Requests;
        clock += PcAiUsage.ApiEvery;
        usage.Sample();
        await usage.Idle();
        var kept = usage.Sample().Providers.Single(p => p.Id == "claude");
        Check(fake.Requests == requests && kept is { Status: "OK", Source: "api-expired" } &&
            NativeUsageModel.Guidance("claude", kept).Contains("한 번 실행하면"),
            "An expired token is never sent or refreshed; the last value stays with the renewal hint.");
        clock += PcAiUsage.MaxAgeMs;
        var stale = usage.Sample().Providers.Single(p => p.Id == "claude");
        await usage.Idle();
        Check(stale.Status == "STALE" && NativeUsageModel.Guidance("claude", stale).Contains("한 번 실행하면"),
            "After six hours the value is stale and the widget explains how to renew it.");
        usage.Dispose();
        await Task.Delay(300);
        foreach (var file in Directory.GetFiles(data))
            Check(!File.ReadAllText(file).Contains("FIXTURE"), "The token never reaches a file the app writes.");
        Check(!JsonSerializer.Serialize(kept, PcWidgetSampler.Json).Contains("FIXTURE"), "The token never reaches a snapshot.");
    }

    private static void Check(bool condition, string reason)
    {
        if (!condition) throw new InvalidOperationException(reason);
    }
}
