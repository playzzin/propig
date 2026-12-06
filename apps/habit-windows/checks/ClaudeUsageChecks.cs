using System.Globalization;
using System.Text;
using System.Text.Json;
using ProPig.Habits;

internal static class ClaudeUsageChecks
{
    internal static void Run(string scratch)
    {
        var config = Path.Combine(scratch, "claude-usage");
        var data = Path.Combine(scratch, "claude-ledger");
        var reader = new PcClaudeUsage(config);
        var now = new DateTimeOffset(DateTime.Today.AddHours(12)).ToUnixTimeMilliseconds();
        long Scan(PcUsageLedger ledger)
        {
            long budget = 64L * 1024 * 1024;
            return reader.Scan(ledger, now, ref budget) ?? -1;
        }
        var empty = new PcUsageLedger(data);
        empty.Load();
        Check(Scan(empty) == -1 && empty.Today("claude", now) == null, "An absent Claude installation has no measured usage.");

        const string privateText = "PRIVATE_TOOL_PAYLOAD", projectLabel = "PRIVATE_PROJECT_LABEL";
        var project = Directory.CreateDirectory(Path.Combine(config, "projects", projectLabel)).FullName;
        var session = Guid.NewGuid().ToString("D");
        var main = Path.Combine(project, session + ".jsonl");
        var agent = Path.Combine(Directory.CreateDirectory(Path.Combine(project, session, "subagents")).FullName, "agent-demo.jsonl");
        var at = DateTimeOffset.FromUnixTimeMilliseconds(now - PcUsageLedger.Hour);
        string Row(string? id, object counters, string? request = "req_1", string type = "assistant", string model = "claude-opus-5-5",
            string? uuid = null, DateTimeOffset? when = null) =>
            JsonSerializer.Serialize(new Dictionary<string, object?>
            {
                ["type"] = type, ["timestamp"] = (when ?? at).ToUniversalTime().ToString("O"), ["cwd"] = projectLabel,
                ["requestId"] = request, ["uuid"] = uuid,
                ["message"] = new Dictionary<string, object?>
                    { ["id"] = id, ["role"] = type, ["model"] = model, ["usage"] = counters, ["content"] = new[] { new { text = privateText } } }
            });
        void Write(string path, IEnumerable<string> lines) => File.WriteAllText(path, string.Join("\n", lines) + "\n", new UTF8Encoding(false));
        var full = new { input_tokens = 100, output_tokens = 50, cache_read_input_tokens = 1000, cache_creation_input_tokens = 200 };
        Write(main, [
            Row("msg_a", full), Row("msg_a", full),                                         // parallel tool blocks repeat a response
            Row("msg_b", new { input_tokens = 10, output_tokens = 1 }, "req_2"),             // streaming partial
            Row("msg_b", new { input_tokens = 10, output_tokens = 40 }, "req_2"),            // final counters
            Row("msg_c", new { input_tokens = 5, output_tokens = 5 }, request: null, model: "claude-sonnet-4-5-20250929"),
            Row(null, new { input_tokens = 1, output_tokens = 1 }, request: null, model: "mystery-model", uuid: "u_1"),
            Row("msg_fake", new { input_tokens = 999 }, "req_3", model: "<synthetic>"),
            Row("msg_user", full, "req_4", type: "user"),
            Row("msg_bad", new { input_tokens = "10", output_tokens = 10 }, "req_5"),
            Row("msg_negative", new { input_tokens = 10, output_tokens = -1 }, "req_6"),
            Row("msg_old", full, "req_7", when: at.AddDays(-9)),
            "{incomplete-json"
        ]);
        Write(agent, [Row("msg_a", full)]);
        Write(Path.Combine(project, "unrelated.jsonl"), [Row("msg_unrelated", full, "req_8")]);
        var ledger = new PcUsageLedger(data);
        ledger.Load();
        Check(Scan(ledger) == 512, "Duplicates across lines and tools count once, and partial counters are completed.");
        var today = ledger.Today("claude", now)!;
        // opus-5-5: (100*4 + 50*20 + 200*5 + 1000*0.2 + 10*4 + 40*20) / 1e6, sonnet-4: (5*3 + 5*15) / 1e6.
        Check(today.Tokens == 512 && today.Unpriced == 2 && Math.Abs(today.Cost!.Value - 0.00353) < 1e-9,
            "Weighted tokens count cache reads at 10%, and the cost uses the most specific model price.");
        Check(ledger.History("claude", 7, now) is [{ Tokens: 1412 }], "Daily history keeps raw totals on the local day.");
        Check(Scan(ledger) == 0 && ledger.Today("claude", now)!.Tokens == 512, "An unchanged transcript never accumulates twice.");

        File.AppendAllText(main, "{\"type\":\"assistant\",\"timestamp\":\"" + at.ToUniversalTime().ToString("O") + "\",\"requestId\":\"req_9\",\"message\":{\"id\":\"msg_d\"");
        Check(Scan(ledger) == 0, "A partly written last line is left for the next read.");
        File.AppendAllText(main, ",\"model\":\"claude-opus-5-5\",\"usage\":{\"input_tokens\":7}}}\n");
        Check(Scan(ledger) == 7, "The completed line is read once it ends.");
        Check(ledger.Save(now, force: true) && !File.Exists(Path.Combine(data, PcUsageLedger.FileName + ".tmp")),
            "The ledger is replaced in one step.");
        var saved = File.ReadAllText(Path.Combine(data, PcUsageLedger.FileName));
        Check(!saved.Contains(privateText) && !saved.Contains(projectLabel) && !saved.Contains("msg_") && !saved.Contains("req_") &&
            !saved.Contains(project.Replace("\\", "\\\\")) && !saved.Contains(session), "Only times, counters and model names reach the ledger file.");

        var restarted = new PcUsageLedger(data);
        restarted.Load();
        Check(Scan(restarted) == 0 && restarted.Today("claude", now)!.Tokens == 519, "A restart continues from the saved cursors without counting twice.");
        Write(main, [Row("msg_a", full), Row("msg_e", new { input_tokens = 3 }, "req_10")]);
        Check(Scan(restarted) == 3 && restarted.Today("claude", now)!.Tokens == 522, "A rewritten file is read again and only new keys add usage.");

        var priorConfig = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR");
        try
        {
            Environment.SetEnvironmentVariable("CLAUDE_CONFIG_DIR", config);
            var fresh = new PcUsageLedger(null);
            long budget = 64L * 1024 * 1024;
            Check(new PcClaudeUsage().Scan(fresh, now, ref budget) == 453 && fresh.Today("claude", now)!.Tokens == 453,
                "An explicit Claude configuration directory is respected.");
        }
        finally { Environment.SetEnvironmentVariable("CLAUDE_CONFIG_DIR", priorConfig); }
        Console.WriteLine("PASS Claude Code local usage: duplicate keys, partial lines, cost, restart cursors, privacy and configuration directory.");
    }

    internal static void Check(bool condition, string reason)
    {
        if (!condition) throw new InvalidOperationException(reason);
    }
}
