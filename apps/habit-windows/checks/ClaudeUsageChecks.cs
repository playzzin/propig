using System.Globalization;
using System.Text;
using System.Text.Json;
using ProPig.Habits;

internal static class ClaudeUsageChecks
{
    internal static void Run(string scratch)
    {
        var config = Path.Combine(scratch, "claude-usage");
        var reader = new PcClaudeUsage(config);
        var now = new DateTimeOffset(DateTime.Today.AddHours(17));
        var today = now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var yesterday = now.AddDays(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var lastDay = now.AddDays(-6).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        Check(reader.Read(now) == null, "An absent Claude installation has no measured dates.");
        const string privateText = "PRIVATE_TOOL_PAYLOAD", projectLabel = "PRIVATE_PROJECT_LABEL";
        var project = Directory.CreateDirectory(Path.Combine(config, "projects", projectLabel)).FullName;
        var session = Guid.NewGuid().ToString("D");
        var main = Path.Combine(project, session + ".JSONL");
        var agent = Path.Combine(Directory.CreateDirectory(Path.Combine(project, session, "subagents")).FullName, "agent-demo.jsonl");
        string Row(string id, object counters, DateTimeOffset? at = null, string type = "assistant", string model = "claude-code") =>
            JsonSerializer.Serialize(new { type, timestamp = (at ?? now).ToUniversalTime().ToString("O"),
                cwd = projectLabel, requestId = "not-a-message-id",
                message = new { id, role = type, model, usage = counters, content = new[] { new { text = privateText } } } });
        var ordinary = new { input_tokens = 11, output_tokens = 4, cache_read_input_tokens = 9,
            cache_creation_input_tokens = 6, cache_creation = new { ephemeral_5m_input_tokens = 4, ephemeral_1h_input_tokens = 2 } };
        string Count(string id, int input, int output, DateTimeOffset? at = null) => Row(id, new { input_tokens = input, output_tokens = output }, at);
        void Write(string path, IEnumerable<string> lines) => File.WriteAllText(path, string.Join("\n", lines) + "\n", new UTF8Encoding(false));
        Write(main, [Row("msg_zero", new { input_tokens = 0, output_tokens = 0 }), Row("msg_bad", new { privateText }),
            Row("msg_hidden", ordinary, type: "user"), Row("msg_fake", ordinary, model: "<synthetic>")]);
        Write(Path.Combine(project, "unrelated.jsonl"), [Row("msg_unrelated", ordinary)]);
        Write(Path.Combine(config, "unrelated.json"), [Row("msg_other", ordinary)]);
        Check(reader.Read(now) == null, "Initialization, unknown schemas, payloads and zero placeholders do not create empty days.");

        var earlier = now.AddDays(-1);
        var dayStart = new DateTimeOffset(DateTime.SpecifyKind(now.LocalDateTime.Date, DateTimeKind.Local));
        File.AppendAllLines(main, [
            Row("msg_parallel", ordinary), Row("msg_parallel", ordinary),
            Row("msg_partial", new { input_tokens = 2, cache_read_input_tokens = 8 }, now.AddMinutes(-3)),
            Row("msg_partial", new { output_tokens = 1 }, now.AddMinutes(-2)),
            Count("msg_before", 2, 2, dayStart.AddSeconds(-1)),
            Count("msg_day", 3, 1, dayStart.AddSeconds(1)),
            Count("msg_range", 2, 3, now.AddDays(-6)), Count("msg_old", 800, 20, now.AddDays(-7)),
            Count("msg_future", 100, 20, now.AddMinutes(1)), Row("msg_bad_number", new { input_tokens = "10", output_tokens = 10 }),
            Row("msg_negative", new { input_tokens = 10, output_tokens = -1 }),
            Row("msg_cache", new { input_tokens = 5, output_tokens = 2, cache_creation = new { ephemeral_5m_input_tokens = 3, ephemeral_1h_input_tokens = 1 } }, earlier),
            "{incomplete-json"
        ]);
        Write(agent, [Row("msg_parallel", ordinary), Row("msg_partial", new { output_tokens = 5 }),
            Count("msg_agent", 3, 2, earlier), Count("msg_before", 2, 2, dayStart.AddSeconds(1))]);
        var days = reader.Read(now)!;
        Check(days is { Length: 3 } && days[0] == new PcDay(lastDay, 5) && days[1] == new PcDay(yesterday, 20) &&
            days[2] == new PcDay(today, 49), "Deduplicate across tools, append updates and agents, count cache tokens once, and bucket by local day.");
        var output = JsonSerializer.Serialize(days);
        Check(!output.Contains(privateText) && !output.Contains(projectLabel) && !output.Contains("msg_"), "Only dates and numbers can leave the reader.");
        Check(reader.Read(now)!.SequenceEqual(days), "An unchanged snapshot never accumulates twice.");
        File.AppendAllText(main, Row("msg_parallel", new { input_tokens = 11, output_tokens = 8 }) + "\n");
        Check(reader.Read(now)![^1] == new PcDay(today, 53), "An appended cumulative snapshot replaces the earlier count.");
        Write(main, [Count("msg_replaced", 1, 2)]);
        File.Delete(agent);
        Check(reader.Read(now) is [{ Tokens: 3 }], "Truncation and removal discard prior per-file counters.");

        Write(main, [Row("msg_overflow", new { input_tokens = 9_007_199_254_740_991L, output_tokens = 1 })]);
        Check(reader.Read(now) == null, "An unrepresentable total does not become a false measured total.");
        Write(main, [Count("msg_valid", 5, 4), new string(' ', 4 * 1024 * 1024 + 1)]);
        Check(reader.Read(now) == null, "An oversized input never publishes a partial total.");
        Write(main, [Count("msg_again", 2, 3)]);
        Check(reader.Read(now) is [{ Tokens: 5 }], "The next usable snapshot recovers after a bounded read failed.");
        var priorConfig = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR");
        try
        {
            Environment.SetEnvironmentVariable("CLAUDE_CONFIG_DIR", config);
            Check(new PcClaudeUsage().Read(now) is [{ Tokens: 5 }], "An explicit Claude configuration directory is respected.");
        }
        finally { Environment.SetEnvironmentVariable("CLAUDE_CONFIG_DIR", priorConfig); }
        try { reader.Read(now, new CancellationToken(true)); throw new InvalidOperationException("Expected cancellation."); }
        catch (OperationCanceledException) { }
        Console.WriteLine("PASS Claude Code local usage: known assistant counters, cache splits, duplicate updates, allowlisted files, privacy, dates and bounded failures.");
    }

    private static void Check(bool condition, string reason)
    {
        if (!condition) throw new InvalidOperationException(reason);
    }
}
