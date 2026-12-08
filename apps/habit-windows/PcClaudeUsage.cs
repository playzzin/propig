using System.IO;
using System.Security;
using System.Text.Json;

namespace ProPig.Habits;

// Local Claude Code transcripts feed the usage ledger, after AgentMeter's Claude provider (MIT License).
// Only assistant message usage counters, the model name and the time are read. Transcript text,
// tool results, paths and project names are never kept.
internal sealed class PcClaudeUsage(string? configDirectory = null)
{
    private const int MaxEntries = 32_768, MaxFiles = 4096;
    private static readonly byte[][] Markers = ["\"usage\""u8.ToArray()];
    private static readonly EnumerationOptions LocalEntries = new() { AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false };

    // Reads new transcript lines into the ledger. Returns the weighted tokens added, or null when the
    // transcripts could not be read (missing folder, limits exceeded, access denied).
    internal long? Scan(PcUsageLedger ledger, long now, ref long budget, CancellationToken cancel = default)
    {
        cancel.ThrowIfCancellationRequested();
        try
        {
            var directory = configDirectory ?? Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR")?
                .Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault()?.Trim('"');
            if (string.IsNullOrWhiteSpace(directory))
                directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude");
            if (!Path.IsPathFullyQualified(directory) || directory.StartsWith(@"\\", StringComparison.Ordinal)) return null;
            var projects = new DirectoryInfo(Path.Combine(directory, "projects"));
            if (!projects.Exists) return null;
            for (var parent = projects; parent != null; parent = parent.Parent)
                if ((parent.Attributes & FileAttributes.ReparsePoint) != 0) return null;
            long added = 0;
            foreach (var file in FindSessions(projects, now, cancel))
            {
                cancel.ThrowIfCancellationRequested();
                var finished = PcJsonLines.Scan(ledger, file, now, Markers, ref budget, (_, line, _) =>
                {
                    var delta = Record(ledger, line, now);
                    if (delta > 0) added += delta;
                }, cancel);
                if (!finished) break;
            }
            return added;
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or SecurityException or ArgumentException or NotSupportedException)
        {
            // Never include local paths, IDs or transcript text in a diagnostic or snapshot.
            return null;
        }
    }

    private static List<FileInfo> FindSessions(DirectoryInfo projects, long now, CancellationToken cancel)
    {
        var files = new List<FileInfo>();
        var oldest = DateTimeOffset.FromUnixTimeMilliseconds(now - PcUsageLedger.LookbackMs).UtcDateTime;
        int inspected = 0;
        IEnumerable<FileSystemInfo> Entries(DirectoryInfo folder)
        {
            foreach (var item in folder.EnumerateFileSystemInfos("*", LocalEntries))
            {
                cancel.ThrowIfCancellationRequested();
                if (++inspected > MaxEntries) throw new InvalidDataException("Claude history exceeds the scan limit.");
                yield return item;
            }
        }
        void Add(FileInfo file)
        {
            if (file.LastWriteTimeUtc < oldest) return;
            if (files.Count >= MaxFiles) throw new InvalidDataException("Claude history exceeds the file limit.");
            files.Add(file);
        }
        foreach (var project in Entries(projects).OfType<DirectoryInfo>())
        {
            foreach (var entry in Entries(project))
            {
                if (entry is FileInfo file && file.Extension.Equals(".jsonl", StringComparison.OrdinalIgnoreCase) &&
                    Guid.TryParseExact(Path.GetFileNameWithoutExtension(file.Name), "D", out _)) Add(file);
                if (entry is not DirectoryInfo session || !Guid.TryParseExact(session.Name, "D", out _)) continue;
                var agents = new DirectoryInfo(Path.Combine(session.FullName, "subagents"));
                if (!agents.Exists || (agents.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                foreach (var agent in Entries(agents).OfType<FileInfo>())
                    if (agent.Name.StartsWith("agent-", StringComparison.OrdinalIgnoreCase) &&
                        agent.Extension.Equals(".jsonl", StringComparison.OrdinalIgnoreCase)) Add(agent);
            }
        }
        return files;
    }

    private static JsonElement Field(JsonElement element, string name) => PcClaudeLimits.Field(element, name);

    // Missing counters are zero. A counter of the wrong type or a negative one rejects the record.
    private static bool Counter(JsonElement obj, string name, out long value)
    {
        value = 0;
        var number = Field(obj, name);
        return number.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null ||
            number.ValueKind == JsonValueKind.Number && number.TryGetInt64(out value) && value is >= 0 and <= 9_007_199_254_740_991;
    }

    private static long Record(PcUsageLedger ledger, ReadOnlyMemory<byte> row, long now)
    {
        try
        {
            // JsonDocument indexes UTF-8 in place. Never materialize message contents, tool results, paths or prompts.
            using var document = JsonDocument.Parse(row, new JsonDocumentOptions { MaxDepth = 128 });
            var root = document.RootElement;
            if (Field(root, "type") is not { ValueKind: JsonValueKind.String } type || !type.ValueEquals("assistant") ||
                Field(root, "isApiErrorMessage").ValueKind == JsonValueKind.True ||
                Field(root, "timestamp") is not { ValueKind: JsonValueKind.String } timestamp ||
                !timestamp.TryGetDateTimeOffset(out var time)) return 0;
            var message = Field(root, "message");
            if (Field(message, "role") is { ValueKind: JsonValueKind.String } role && !role.ValueEquals("assistant") ||
                Field(message, "model") is { ValueKind: JsonValueKind.String } synthetic && synthetic.ValueEquals("<synthetic>") ||
                Field(message, "usage") is not { ValueKind: JsonValueKind.Object } usage) return 0;
            string? Id(JsonElement value) => value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 and <= 256 } text ? text : null;
            var messageId = Id(Field(message, "id"));
            var request = Id(Field(root, "requestId"));
            var key = messageId != null ? (request != null ? messageId + ":" + request : messageId) : Id(Field(root, "uuid"));
            if (key == null) return 0;
            if (!Counter(usage, "input_tokens", out var input) || !Counter(usage, "output_tokens", out var output) ||
                !Counter(usage, "cache_read_input_tokens", out var read) || !Counter(usage, "cache_creation_input_tokens", out var created)) return 0;
            if (Field(usage, "cache_creation_input_tokens").ValueKind is JsonValueKind.Undefined or JsonValueKind.Null &&
                Field(usage, "cache_creation") is { ValueKind: JsonValueKind.Object } split)
            {
                if (!Counter(split, "ephemeral_5m_input_tokens", out var shortCache) || !Counter(split, "ephemeral_1h_input_tokens", out var longCache)) return 0;
                created = shortCache + longCache;
            }
            var model = Field(message, "model") is { ValueKind: JsonValueKind.String } name && name.GetString() is { Length: <= 80 } m ? m : null;
            return ledger.Record("claude", key, time.ToUnixTimeMilliseconds(), input, output, created, read, model, now);
        }
        catch (JsonException) { return 0; }
    }
}
