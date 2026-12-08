using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using ProPig.Habits;

internal static class ClaudeStatusRelayChecks
{
    private sealed record Result(int Exit, byte[] Output, byte[] Error);

    internal static async Task Run()
    {
        var root = Directory.CreateTempSubdirectory("propig-claude-status-");
        try { await Check(root.FullName); }
        finally { root.Delete(recursive: true); }
        Console.WriteLine("PASS Claude status-line coexistence, original byte streams/arguments/exit, receipt freshness and reversible configuration.");
    }

    private static void Expect(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }

    private static async Task<Result> Invoke(string command, byte[] bytes, string cwd, string? bash = null)
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo(bash ?? Path.Combine(Environment.SystemDirectory, "cmd.exe"))
            {
                WorkingDirectory = cwd, UseShellExecute = false,
                CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
            }
        };
        if (bash == null) process.StartInfo.Arguments = "/d /v:off /s /c \"" + command + "\"";
        else
        {
            process.StartInfo.Environment.Remove("BASH_ENV");
            foreach (var argument in new[] { "--noprofile", "--norc", "-c", command }) process.StartInfo.ArgumentList.Add(argument);
        }
        process.Start();
        using var stdout = new MemoryStream();
        using var stderr = new MemoryStream();
        var readOut = process.StandardOutput.BaseStream.CopyToAsync(stdout);
        var readErr = process.StandardError.BaseStream.CopyToAsync(stderr);
        await process.StandardInput.BaseStream.WriteAsync(bytes);
        process.StandardInput.BaseStream.Close();
        await Task.WhenAll(readOut, readErr, process.WaitForExitAsync()).WaitAsync(TimeSpan.FromSeconds(25));
        return new(process.ExitCode, stdout.ToArray(), stderr.ToArray());
    }

    private static async Task Check(string root)
    {
        var hooks = Directory.CreateDirectory(Path.Combine(root, "한글고정")).FullName;
        var data = Path.Combine(root, "usage");
        var settings = Path.Combine(root, "settings.json");
        var asset = Path.Combine(AppContext.BaseDirectory, PcAiStatusLine.ScriptName);
        var cmd = Path.Combine(hooks, "claude-statusline.cmd");
        // The original program returns a hash of the input and byte-exact UTF-8/ANSI output without a trailing newline.
        File.WriteAllText(cmd, """
            @echo off
            "%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoLogo -NoProfile -NonInteractive -ExecutionPolicy RemoteSigned -File "%~dp0original.ps1" %*
            exit /b 37
            """, Encoding.ASCII);
        File.WriteAllText(Path.Combine(hooks, "original.ps1"), """
            $sha = [Security.Cryptography.SHA256]::Create()
            $hash = [BitConverter]::ToString($sha.ComputeHash([Console]::OpenStandardInput()))
            $result = [Text.Encoding]::UTF8.GetBytes(([char]27 + '[32m원래 상태줄.' + $hash + '.' + ($args -join '|') + [char]27 + '[0m'))
            [Console]::OpenStandardOutput().Write($result, 0, $result.Length)
            [Console]::OpenStandardError().Write([byte[]](65,0,66,10),0,4)
            """, new UTF8Encoding(true));
        var original = "\"" + cmd.Replace('\\','/') + "\" --label \"두 단어\" \"a b\"";
        var raw = JsonSerializer.Serialize(original);
        var config = "{\r\n  // 사용자 서식\r\n  \"statusLine\": {\"padding\": 2, \"type\": \"command\", \"command\": " + raw +
                     ", \"refreshInterval\": 7},\r\n  \"language\": \"ko\",\r\n}\r\n";
        var encoding = new UTF8Encoding(true);
        void Save(string value) => File.WriteAllText(settings, value, encoding);
        string Setup(bool remove, string provider = "claude") => PcAiStatusLine.Configure(provider, remove, settings, data, asset);
        string GetCommand()
        {
            using var cfg = JsonDocument.Parse(File.ReadAllText(settings), new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            return cfg.RootElement.GetProperty("statusLine").GetProperty("command").GetString()!;
        }
        var warningProbe = "private-prompt-for-relay-fixture & \"$(fixture)\" %fixture%";
        var end = DateTimeOffset.UtcNow.AddHours(4).ToUnixTimeSeconds();
        byte[] Payload(double used, long reset) => JsonSerializer.SerializeToUtf8Bytes(new { session_id = warningProbe, rate_limits = new
        {
            five_hour = new { used_percentage = used, resets_at = reset }, seven_day = new { used_percentage = 100, resets_at = reset }
        }});
        var receipt = Path.Combine(data, "claude.json");
        Save(config);
        var before = File.ReadAllBytes(settings);
        Setup(false);
        var wrapped = GetCommand();
        Expect(wrapped != original && wrapped.Contains(" -Relay ", StringComparison.Ordinal), "Expected a transparent relay for an absolute cmd and fixed arguments.");
        var once = File.ReadAllBytes(settings);
        Setup(false);
        Expect(once.SequenceEqual(File.ReadAllBytes(settings)), "Connecting twice must leave settings unchanged.");
        var payload = Payload(75, end);
        var missing = JsonSerializer.SerializeToUtf8Bytes(new { session_id = "새 세션", other = warningProbe });
        var waiting = File.ReadAllText(receipt);
        await Invoke(wrapped, missing, root);
        Expect(File.ReadAllText(receipt) == waiting, "A launch without an API response must keep the initial waiting state.");
        var direct = await Invoke(original, payload, root);
        var relayed = await Invoke(wrapped, payload, root);
        Expect(direct.Exit == 37 && Encoding.UTF8.GetString(direct.Output).Contains("두 단어|a b"),
            $"The fixture itself must preserve literal arguments (exit {direct.Exit}, stdout {Encoding.UTF8.GetString(direct.Output)}, stderr {Encoding.UTF8.GetString(direct.Error)}).");
        Expect(relayed.Exit == direct.Exit && relayed.Output.SequenceEqual(direct.Output) && relayed.Error.SequenceEqual(direct.Error),
            "The collector must preserve original stdout/stderr, bytes, quoted arguments and exit code.");
        var bash = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Git", "bin", "bash.exe");
        if (File.Exists(bash))
        {
            var bashDirect = await Invoke(original, payload, root, bash);
            var bashRelay = await Invoke(wrapped, payload, root, bash);
            Expect(bashDirect.Exit == 37 && bashRelay.Exit == 37 && bashRelay.Output.SequenceEqual(bashDirect.Output) &&
                   bashRelay.Error.SequenceEqual(bashDirect.Error), $"Git Bash original={bashDirect.Exit},{Encoding.UTF8.GetString(bashDirect.Output)},{Encoding.UTF8.GetString(bashDirect.Error)}; relayed={bashRelay.Exit},{Encoding.UTF8.GetString(bashRelay.Output)},{Encoding.UTF8.GetString(bashRelay.Error)}.");
        }
        var measured = File.ReadAllText(receipt);
        using (var parsed = JsonDocument.Parse(measured))
            Expect(parsed.RootElement.GetProperty("short").GetDouble() == 25 && parsed.RootElement.GetProperty("weekly").GetDouble() == 0,
                "The latest five-hour and weekly quota must preserve a real zero.");
        await Invoke(wrapped, missing, root);
        await Invoke(wrapped, Payload(10, end - 86400), root);
        Expect(File.ReadAllText(receipt) == measured, "Before-response or already-expired snapshots must preserve the prior reading and timestamp.");
        var large = Encoding.UTF8.GetBytes(new string('한', 24000));
        var originalLarge = await Invoke(original, large, root);
        var forwardedLarge = await Invoke(wrapped, large, root);
        Expect(originalLarge.Output.SequenceEqual(forwardedLarge.Output) && File.ReadAllText(receipt) == measured,
            "Oversized input is forwarded in full; only collection is size-limited.");
        await Task.WhenAll(Invoke(wrapped, missing, root), Invoke(wrapped, Payload(0, end + 120), root));
        using (var known = JsonDocument.Parse(File.ReadAllText(receipt)))
        {
            Expect(known.RootElement.GetProperty("short").GetDouble() == 100, "Concurrent no-limit sessions must not displace a real update.");
            Expect(known.RootElement.EnumerateObject().Select(p => p.Name).ToHashSet()
                .SetEquals(["short", "weekly", "shortReset", "weeklyReset", "measuredAt", "status", "planTier"]) &&
                known.RootElement.GetProperty("planTier").ValueKind == JsonValueKind.Null,
                "The Claude receipt is limited to quota fields and never includes a plan from the status line.");
        }
        Expect(Directory.GetFiles(data).Select(Path.GetFileName).Order().SequenceEqual(new[] { "claude.json", PcAiStatusLine.ScriptName }.Order()) &&
            !File.ReadAllText(receipt).Contains(warningProbe, StringComparison.Ordinal), "Only the sanitized provider receipt and receiver may persist.");
        Setup(true);
        Expect(before.SequenceEqual(File.ReadAllBytes(settings)) && !File.Exists(receipt), "Undo must restore the original JSON token, BOM, metadata and comments byte-for-byte.");
        Setup(false);
        File.WriteAllText(settings, File.ReadAllText(settings).Replace("\"padding\": 2", "\"padding\": 4").Replace("\"ko\"", "\"en\""), encoding);
        Setup(true);
        Expect(File.ReadAllText(settings) == config.Replace("\"padding\": 2", "\"padding\": 4").Replace("\"ko\"", "\"en\""),
            "Undo must also preserve unrelated edits made after installation.");
        Save(config);
        Setup(false);
        var alternative = config.Replace(raw, "\"a-new-user-command\"");
        Save(alternative);
        Setup(true);
        Expect(File.ReadAllText(settings) == alternative, "A replacement user command must survive disconnect.");
        var trickyPath = Path.Combine(root, "한글 & (고정).cmd");
        File.Copy(cmd, trickyPath);
        foreach (var dynamic in new[] { "\"" + trickyPath.Replace('\\','/') + "\"", original + " \"a&b\"", original + " && echo not-run", original + " \"%PATH%\"", original + " \"$(echo unsafe)\"",
            original + " \"!dynamic!\"", original + " > output", "node my-custom-hook.js" })
        {
            var external = config.Replace(raw, JsonSerializer.Serialize(dynamic));
            Save(external);
            Setup(false);
            Expect(File.ReadAllText(settings) == external, "A shell expression is retained for manual integration.");
        }
        var plain = Path.Combine(root, "claude-statusline.cmd");
        File.Copy(cmd, plain);
        if (!plain.Contains(' '))
        {
            var command = plain.Replace('\\','/');
            Save(config.Replace(raw, JsonSerializer.Serialize(command)));
            Setup(false);
            Expect(GetCommand().Contains(" -Relay "), "An unquoted Orca-style absolute cmd path must connect.");
            Setup(true);
            Expect(GetCommand() == command, "Disconnect restores the exact Orca-style command.");
        }
        Save(config);
        Setup(false, "antigravity");
        Expect(File.ReadAllText(settings) == config, "Keep custom Antigravity commands under their existing protocol.");
        Save("{}");
        Setup(false, "antigravity");
        using var gemini = JsonDocument.Parse(File.ReadAllText(settings));
        Expect(gemini.RootElement.GetProperty("statusLine").GetProperty("stack_with_default").GetBoolean(),
            "The existing Antigravity status-line schema remains supported.");
        var shell = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
        var receiver = Path.Combine(data, PcAiStatusLine.ScriptName);
        var geminiPayload = JsonSerializer.SerializeToUtf8Bytes(new
        {
            plan_tier = "Antigravity Starter Quota",
            quota = new Dictionary<string, object>
            {
                ["gemini-weekly"] = new { remaining_fraction = 0.8, reset_time = DateTimeOffset.UtcNow.AddDays(4).ToString("O") }
            }
        });
        var geminiResult = await Invoke($"\"{shell}\" -NoLogo -NoProfile -NonInteractive -ExecutionPolicy RemoteSigned -File \"{receiver}\" -Provider antigravity",
            geminiPayload, root);
        Expect(geminiResult.Exit == 0, "The Antigravity receiver runs from the installed status-line script.");
        using var geminiReceipt = JsonDocument.Parse(File.ReadAllText(Path.Combine(data, "antigravity.json")));
        Expect(PcUsagePlans.Gemini(geminiReceipt.RootElement.GetProperty("planTier").GetString()) == "Antigravity Starter Quota" &&
            geminiReceipt.RootElement.GetProperty("weekly").GetDouble() == 80 &&
            geminiReceipt.RootElement.GetProperty("short").ValueKind == JsonValueKind.Null,
            "Antigravity Starter Quota keeps its actual plan label and weekly quota.");
        Setup(true, "antigravity");
    }
}
