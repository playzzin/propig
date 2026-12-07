using System.IO;
using System.Text;
using System.Text.Json;

namespace ProPig.Habits;

internal static class PcAiStatusLine
{
    internal const string ScriptName = "Submit-ProPigAiStatus.ps1";
    private const string InstallMutex = @"Local\ProPig.StatusLine.Install";
    private sealed record Relay(string Original, string File, string[] Arguments);
    private static readonly JsonDocumentOptions DocumentOptions = new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip, MaxDepth = 64 };
    private static readonly JsonReaderOptions ReaderOptions = new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip, MaxDepth = 64 };

    internal static string Configure(string provider, bool remove)
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var claudeDir = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR");
        var configDir = provider == "claude"
            ? string.IsNullOrWhiteSpace(claudeDir) ? Path.Combine(profile, ".claude") : claudeDir
            : Path.Combine(profile, ".gemini", "antigravity-cli");
        if (!Path.IsPathFullyQualified(configDir)) return "CLI 설정 폴더의 절대 경로를 확인해 주세요.";
        return Configure(provider, remove, Path.Combine(configDir, "settings.json"), PcAiUsage.DataDirectory,
            Path.Combine(AppContext.BaseDirectory, ScriptName));
    }

    internal static string Command(string provider)
    {
        if (provider is not ("claude" or "antigravity")) throw new ArgumentOutOfRangeException(nameof(provider));
        // Fixed inputs work under both cmd and Git Bash, including Windows profiles with spaces or shell metacharacters.
        return Shell() +
            "\"&([IO.Path]::Combine([Environment]::GetFolderPath('UserProfile'),'.propig','pc-widgets','" + ScriptName +
            "')) -Provider " + provider + "\"";
    }

    private static string Shell()
    {
        var shell = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe").Replace('\\', '/');
        if (shell.Contains(' ')) shell = $"\"{shell}\"";
        return shell + " -NoLogo -NoProfile -NonInteractive -ExecutionPolicy RemoteSigned -Command ";
    }

    private static string RelayPrefix(string directory)
    {
        var installed = Path.GetFullPath(Path.Combine(directory, ScriptName));
        var literal = Convert.ToBase64String(Encoding.UTF8.GetBytes(installed));
        return Shell() + "\"&([Text.Encoding]::UTF8.GetString([Convert]::FromBase64String('" + literal + "'))) -Provider claude -Relay ";
    }

    private static bool TryRelay(string rawToken, out Relay? relay)
    {
        relay = null;
        var command = JsonSerializer.Deserialize<string>(rawToken);
        if (command is not { Length: > 0 and <= 1024 }) return false;
        var tokens = new List<string>();
        for (int i = 0; i < command.Length;)
        {
            if (command[i] == ' ') { i++; continue; }
            int start = i;
            bool quoted = command[i] == '"';
            int end = command.IndexOf(quoted ? '"' : ' ', quoted ? i + 1 : i);
            if (quoted && end < 0) return false;
            i = end < 0 ? command.Length : quoted ? end + 1 : end;
            if (i < command.Length && command[i] != ' ') return false;
            var token = command[start..i];
            var value = quoted ? token[1..^1] : token;
            if (tokens.Count > 12 || value.Any(c => !char.IsLetterOrDigit(c) && !"-_.,+=:/\\@".Contains(c)
                && !(quoted && c == ' '))) return false;
            // Git Bash can convert path-looking argument values before invoking a Windows .cmd.
            if (tokens.Count > 0 && value.IndexOfAny(['/', '\\', ':']) >= 0) return false;
            // A backslash is consumed by Bash outside quotes, and also before another backslash or closing quote.
            if (value.Contains('\\') && (!quoted || value.Contains(@"\\", StringComparison.Ordinal) || value.EndsWith('\\'))) return false;
            tokens.Add(token);
        }
        if (tokens.Count == 0) return false;
        var file = tokens[0].Trim('"');
        // MSYS and cmd.exe disagree on launching batch files whose path contains spaces, even when quoted.
        if (file.Length < 4 || file.Contains(' ') || !char.IsAsciiLetter(file[0]) || file[1] != ':' || file[2] is not ('/' or '\\') || file.IndexOf(':', 2) >= 0
            || !Path.GetExtension(file).Equals(".cmd", StringComparison.OrdinalIgnoreCase)) return false;
        relay = new(rawToken, Path.GetFullPath(file), tokens.Skip(1).ToArray());
        return true;
    }

    private static string Encoded(Relay relay) => Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(relay));

    private static Relay? InstalledRelay(string current, string prefix)
    {
        if (!current.StartsWith(prefix, StringComparison.Ordinal) || !current.EndsWith('"') || current.Length > 32767) return null;
        try
        {
            var encoded = current[prefix.Length..^1];
            var relay = JsonSerializer.Deserialize<Relay>(Convert.FromBase64String(encoded));
            return relay?.Original is { Length: > 0 and <= 6146 } raw && TryRelay(raw, out var validated) &&
                Encoded(validated!) == encoded ? validated : null;
        }
        catch (Exception e) when (e is JsonException or ArgumentException or FormatException) { return null; }
    }

    private static JsonElement? SingleField(JsonElement obj, string name)
    {
        var fields = obj.EnumerateObject().Where(p => p.NameEquals(name)).Take(2).ToArray();
        return fields.Length == 1 ? fields[0].Value : null;
    }

    internal static string Configure(string provider, bool remove, string settings, string dataDirectory, string bundledScript)
    {
        if (provider is not ("claude" or "antigravity")) return "지원하지 않는 사용량 공급자입니다.";
        var display = provider == "claude" ? "Claude Code" : "Antigravity CLI";
        var command = Command(provider);
        var manual = $"\n설정 파일: {settings}\n상태줄 명령: {command}";
        using var edit = new Mutex(false, InstallMutex);
        var held = false;
        try
        {
            try { held = edit.WaitOne(TimeSpan.FromSeconds(3)); }
            catch (AbandonedMutexException) { held = true; }
            if (!held) return "다른 설정 변경을 마친 뒤 다시 연결해 주세요.";
            if (!remove)
            {
                if (!IsRegularPath(dataDirectory) || !File.Exists(bundledScript)) return "ProPig 상태줄 도구를 준비할 수 없습니다.";
                Directory.CreateDirectory(dataDirectory);
                var scriptPath = Path.Combine(dataDirectory, ScriptName);
                if (!IsRegularPath(scriptPath)) return "ProPig 상태줄 도구 경로를 확인해 주세요.";
                if (!InstallReceiver(scriptPath, bundledScript, existingOnly: false))
                    return "도구 경로에 다른 파일이 있습니다. 기존 파일을 유지했습니다.\n" + scriptPath;
            }
            if (!IsRegularPath(settings)) return "이 CLI 설정은 연결된 파일입니다. 설정을 직접 관리해 주세요." + manual;
            using var handle = OpenExisting(settings);
            var original = Contents(handle);
            if (original == null && remove) return $"{display}에 등록된 ProPig 상태줄이 없습니다.";
            var source = original ?? "{}"u8.ToArray();
            var bom = source.AsSpan().StartsWith(Encoding.UTF8.Preamble) ? Encoding.UTF8.Preamble.Length : 0;
            using var parsed = JsonDocument.Parse(source.AsMemory(bom), DocumentOptions);
            if (parsed.RootElement.ValueKind != JsonValueKind.Object)
                return "CLI 설정이 객체 형식인지 확인해 주세요." + manual;
            var members = parsed.RootElement.EnumerateObject().Where(p => p.NameEquals("statusLine")).ToArray();
            var entry = provider == "antigravity"
                ? JsonSerializer.SerializeToUtf8Bytes(new { type = "command", command, stack_with_default = true })
                : JsonSerializer.SerializeToUtf8Bytes(new { type = "command", command });
            byte[]? updated = null;
            if (members.Length > 0)
            {
                using var own = JsonDocument.Parse(entry);
                bool dedicated = members.Length == 1 && JsonElement.DeepEquals(members[0].Value, own.RootElement);
                if (!dedicated && provider == "claude" && members is [{ Value.ValueKind: JsonValueKind.Object } member] &&
                    SingleField(member.Value, "type") is { ValueKind: JsonValueKind.String } type && type.GetString() == "command" &&
                    SingleField(member.Value, "command") is { ValueKind: JsonValueKind.String } field)
                {
                    var prefix = RelayPrefix(dataDirectory);
                    var installed = InstalledRelay(field.GetString()!, prefix);
                    if (installed != null)
                    {
                        if (remove) updated = ReplaceCommand(source, bom, Encoding.UTF8.GetBytes(installed.Original));
                        else dedicated = true;
                    }
                    else if (!remove && TryRelay(field.GetRawText(), out var relay) &&
                        IsRegularPath(relay!.File) && File.Exists(relay.File))
                    {
                        var forward = prefix + Encoded(relay) + "\"";
                        if (forward.Length < 7800) updated = ReplaceCommand(source, bom, JsonSerializer.SerializeToUtf8Bytes(forward));
                    }
                }
                if (!dedicated && updated == null)
                    return $"기존 {display} 상태줄을 유지했습니다. 사용 중인 스크립트에서 아래 명령에도 같은 표준 입력을 전달할 수 있습니다." + manual;
                if (dedicated && !remove)
                {
                    MarkWaiting(provider, dataDirectory);
                    return $"{display} 상태줄이 이미 연결되어 있습니다. 다음 CLI 상태줄 갱신 때 사용량을 받습니다.";
                }
            }
            else if (remove) return $"{display}에 등록된 ProPig 상태줄이 없습니다.";

            updated ??= Edit(source, bom, entry, remove);
            using var check = JsonDocument.Parse(updated.AsMemory(bom), DocumentOptions);
            if (original == null) Directory.CreateDirectory(Path.GetDirectoryName(settings)!);
            using var publisher = new Mutex(false, @"Local\ProPig.QuotaStatus." + provider);
            var receiptHeld = false;
            try
            {
                try { receiptHeld = publisher.WaitOne(TimeSpan.FromSeconds(2)); }
                catch (AbandonedMutexException) { receiptHeld = true; }
                if (!receiptHeld) return "사용량 수신을 마친 뒤 다시 시도해 주세요.";
                Commit(settings, original, updated);
                if (remove)
                {
                    // An in-flight relay must not recreate the receipt after disconnection.
                    var receipt = Path.Combine(dataDirectory, provider + ".json");
                    if (IsRegularPath(receipt) && File.Exists(receipt)) File.Delete(receipt);
                    return $"{display}의 ProPig 상태줄 연결을 해제했습니다.";
                }
                MarkWaiting(provider, dataDirectory);
            }
            finally { if (receiptHeld) publisher.ReleaseMutex(); }
            return $"{display} 상태줄을 연결했습니다. CLI를 다시 열면 다음 상태줄 갱신 때 사용량을 받습니다.";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or
                                      ArgumentException or NotSupportedException or System.Security.SecurityException)
        {
            return "CLI 설정을 적용하지 못했습니다. 파일 형식과 쓰기 권한을 확인해 주세요." + manual;
        }
        finally { if (held) edit.ReleaseMutex(); }
    }

    internal static void RefreshInstalledReceiver(string directory)
    {
        var installed = Path.Combine(directory, ScriptName);
        var source = Path.Combine(AppContext.BaseDirectory, ScriptName);
        if (!File.Exists(installed) || !File.Exists(source) || !IsRegularPath(installed)) return;
        using var edit = new Mutex(false, InstallMutex);
        var held = false;
        try
        {
            try { held = edit.WaitOne(TimeSpan.FromSeconds(2)); }
            catch (AbandonedMutexException) { held = true; }
            if (held) InstallReceiver(installed, source, existingOnly: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        finally { if (held) edit.ReleaseMutex(); }
    }

    private static bool InstallReceiver(string path, string source, bool existingOnly)
    {
        var script = File.ReadAllBytes(source);
        using var installed = OpenExisting(path);
        var previous = Contents(installed);
        if (existingOnly && previous == null || script.AsSpan().SequenceEqual(previous)) return true;
        if (previous != null && !Encoding.UTF8.GetString(previous).StartsWith("# ProPig status-line receiver", StringComparison.Ordinal)) return false;
        Commit(path, previous, script);
        return true;
    }

    // Replace just the command's JSON string. Padding, unknown fields, comments and encoding are owned by the CLI.
    private static byte[] ReplaceCommand(byte[] source, int bom, byte[] value)
    {
        var reader = new Utf8JsonReader(source.AsSpan(bom), ReaderOptions);
        while (reader.Read())
        {
            if (reader.TokenType != JsonTokenType.PropertyName || reader.CurrentDepth != 1 || !reader.ValueTextEquals("statusLine"u8)) continue;
            reader.Read();
            while (reader.Read() && reader.CurrentDepth > 1)
            {
                if (reader.TokenType != JsonTokenType.PropertyName || reader.CurrentDepth != 2 || !reader.ValueTextEquals("command"u8)) continue;
                reader.Read();
                using var output = new MemoryStream();
                output.Write(source.AsSpan(0, bom + (int)reader.TokenStartIndex));
                output.Write(value);
                output.Write(source.AsSpan(bom + (int)reader.BytesConsumed));
                return output.ToArray();
            }
        }
        throw new JsonException();
    }

    private static bool IsRegularPath(string path)
    {
        if (path.StartsWith(@"\\", StringComparison.Ordinal)) return false;
        for (var current = Path.GetFullPath(path); current != null; current = Path.GetDirectoryName(current))
        {
            try { if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) return false; }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { }
        }
        return true;
    }

    private static FileStream? OpenExisting(string path)
    {
        try { return new(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete); }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return null; }
    }

    private static byte[]? Contents(FileStream? file)
    {
        if (file == null) return null;
        if (file.Length > 1_048_576) throw new IOException();
        var bytes = new byte[(int)file.Length];
        file.ReadExactly(bytes);
        return bytes;
    }

    private static void MarkWaiting(string provider, string dir)
    {
        try
        {
            using var file = new FileStream(Path.Combine(dir, provider + ".json"), FileMode.CreateNew, FileAccess.Write, FileShare.Read);
            file.Write("""{"status":"WAIT","measuredAt":null}"""u8);
        }
        catch (IOException) { } // A current measurement may already exist.
    }

    private static void Commit(string path, byte[]? expected, byte[] value)
    {
        var stage = Path.Combine(Path.GetDirectoryName(path)!, ".propig-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var temp = new FileStream(stage, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                temp.Write(value);
                temp.Flush(flushToDisk: true);
            }
            if (expected == null) File.Move(stage, path);
            else
            {
                // Retain a read lock during editing, and detect an editor that atomically replaced the observed file.
                using var current = OpenExisting(path);
                var latest = Contents(current);
                if (latest == null || !latest.AsSpan().SequenceEqual(expected)) throw new IOException();
                File.Replace(stage, path, null);
            }
        }
        finally { if (File.Exists(stage)) File.Delete(stage); }
    }

    // Locate UTF-8 token spans so comments, unrelated settings, formatting and BOMs survive the edit.
    private static byte[] Edit(byte[] source, int bom, byte[] value, bool remove)
    {
        var reader = new Utf8JsonReader(source.AsSpan(bom), ReaderOptions);
        reader.Read();
        var open = bom + (int)reader.BytesConsumed;
        var members = new List<(int Start, int End, bool Ours)>();
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            var start = bom + (int)reader.TokenStartIndex;
            var ours = reader.ValueTextEquals("statusLine"u8);
            reader.Read();
            reader.Skip();
            members.Add((start, bom + (int)reader.BytesConsumed, ours));
        }
        using var output = new MemoryStream();
        var newline = source.AsSpan().IndexOf("\r\n"u8) >= 0 ? "\r\n"u8 : "\n"u8;
        using var inserted = new MemoryStream();
        inserted.Write(newline);
        inserted.Write("  \"statusLine\": "u8);
        inserted.Write(value);
        if (members.Count > (remove ? 1 : 0)) inserted.WriteByte((byte)',');
        inserted.Write(newline);
        var block = inserted.ToArray();
        if (!remove || source.AsSpan(open).StartsWith(block))
        {
            output.Write(source.AsSpan(0, open));
            if (!remove) output.Write(block);
            output.Write(source.AsSpan(remove ? open + block.Length : open));
        }
        else
        {
            var index = members.FindIndex(p => p.Ours);
            var field = members[index];
            var next = index + 1 < members.Count ? members[index + 1].Start : bom + (int)reader.TokenStartIndex;
            var comma = SkipToComma(source, field.End, next);
            if (comma < 0 && index > 0) comma = SkipToComma(source, members[index - 1].End, field.Start);
            if (comma >= 0 && comma < field.Start)
            {
                output.Write(source.AsSpan(0, comma));
                output.Write(source.AsSpan(comma + 1, field.Start - comma - 1));
                output.Write(source.AsSpan(field.End));
            }
            else
            {
                output.Write(source.AsSpan(0, field.Start));
                if (comma >= field.End)
                {
                    output.Write(source.AsSpan(field.End, comma - field.End));
                    output.Write(source.AsSpan(comma + 1));
                }
                else output.Write(source.AsSpan(field.End));
            }
        }
        return output.ToArray();
    }

    private static int SkipToComma(byte[] source, int from, int to)
    {
        for (var i = from; i < to; i++)
        {
            if (source[i] == ',') return i;
            if (source[i] != '/' || i + 1 >= to) continue;
            if (source[i + 1] == '/') while (i < to && source[i] != '\n' && source[i] != '\r') i++;
            else if (source[i + 1] == '*')
            {
                i += 2;
                while (i + 1 < to && !(source[i] == '*' && source[i + 1] == '/')) i++;
                i++;
            }
        }
        return -1;
    }
}
