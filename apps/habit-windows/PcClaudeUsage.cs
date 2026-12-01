using System.Buffers;
using System.Globalization;
using System.IO;
using System.Security;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ProPig.Habits;

// Only observed message usage in local Claude Code transcripts contributes to these daily totals.
// Subscription limit windows come separately from the CLI status line.
internal sealed class PcClaudeUsage(string? configDirectory = null)
{
    private const long SafeInteger = 9_007_199_254_740_991;
    private const int ScanBytes = 128 * 1024 * 1024, MaxLine = 4 * 1024 * 1024;
    private const int MaxEntries = 32_768, MaxFiles = 2048, MaxMessages = 131_072;
    private static readonly EnumerationOptions LocalEntries = new() { AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false };
    private readonly Dictionary<string, CachedFile> cache = new(StringComparer.Ordinal);
    private sealed record CachedFile(long Length, DateTime Modified, DateTime Created, Dictionary<string, Usage> Messages);

    private readonly record struct Usage(long Timestamp, long Input, long Output, long Created, long Read)
    {
        // Parallel tool blocks share a response ID. Later snapshots can complete a partial usage record.
        internal Usage Merge(Usage later) => new(Math.Min(Timestamp, later.Timestamp), Math.Max(Input, later.Input),
            Math.Max(Output, later.Output), Math.Max(Created, later.Created), Math.Max(Read, later.Read));
    }

    internal PcDay[]? Read(DateTimeOffset now, CancellationToken cancel = default)
    {
        lock (cache)
        {
            cancel.ThrowIfCancellationRequested();
            try
            {
                var directory = configDirectory ?? Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR");
                if (string.IsNullOrWhiteSpace(directory))
                    directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude");
                if (!Path.IsPathFullyQualified(directory) || directory.StartsWith(@"\\", StringComparison.Ordinal)) return null;
                var projects = new DirectoryInfo(Path.Combine(directory, "projects"));
                if (!projects.Exists) { cache.Clear(); return null; }
                for (var parent = projects; parent != null; parent = parent.Parent)
                    if ((parent.Attributes & FileAttributes.ReparsePoint) != 0) return null;

                var today = DateOnly.FromDateTime(now.LocalDateTime);
                var oldest = today.AddDays(-6);
                var files = FindSessions(projects, oldest, cancel);
                foreach (var key in cache.Keys.Where(key => !files.ContainsKey(key)).ToArray()) cache.Remove(key);
                var messages = new Dictionary<string, Usage>(StringComparer.Ordinal);
                int remaining = ScanBytes, cachedMessages = 0;
                foreach (var (key, file) in files)
                {
                    cancel.ThrowIfCancellationRequested();
                    if (!cache.TryGetValue(key, out var saved) || saved.Length != file.Length ||
                        saved.Modified != file.LastWriteTimeUtc || saved.Created != file.CreationTimeUtc)
                    {
                        // Keep completed scans so a busy installation can make progress on the next sample.
                        if (file.Length > remaining) return null;
                        remaining -= (int)file.Length;
                        var rows = ReadFile(file, cancel);
                        cache[key] = saved = new(file.Length, file.LastWriteTimeUtc, file.CreationTimeUtc, rows);
                    }
                    cachedMessages += saved.Messages.Count;
                    if (cachedMessages > MaxMessages) { cache.Clear(); return null; }
                    foreach (var (id, usage) in saved.Messages) Merge(messages, id, usage);
                }

                var days = new SortedDictionary<DateOnly, long>();
                foreach (var usage in messages.Values)
                {
                    var stamp = DateTimeOffset.FromUnixTimeMilliseconds(usage.Timestamp);
                    var day = DateOnly.FromDateTime(stamp.LocalDateTime);
                    if (stamp > now || day < oldest || day > today || usage.Input < 0 || usage.Output < 0) continue;
                    var used = usage.Input + usage.Output + Math.Max(0, usage.Created) + Math.Max(0, usage.Read);
                    if (used == 0) continue;
                    var total = days.GetValueOrDefault(day);
                    if (used > SafeInteger - total) return null;
                    days[day] = total + used;
                }
                return days.Count == 0 ? null : days.Select(pair => new PcDay(pair.Key.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), pair.Value)).ToArray();
            }
            catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or SecurityException or ArgumentException or NotSupportedException)
            {
                // Never include local paths, IDs or transcript text in a diagnostic or snapshot.
                return null;
            }
        }
    }

    private static Dictionary<string, FileInfo> FindSessions(DirectoryInfo projects, DateOnly oldest, CancellationToken cancel)
    {
        var files = new Dictionary<string, FileInfo>(StringComparer.Ordinal);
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
            if (DateOnly.FromDateTime(file.LastWriteTime) < oldest) return;
            if (files.Count >= MaxFiles) throw new InvalidDataException("Claude history exceeds the file limit.");
            // File paths are needed transiently for enumeration. Cache only an opaque in-memory key.
            var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(file.FullName)));
            files[key] = file;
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

    private static Dictionary<string, Usage> ReadFile(FileInfo file, CancellationToken cancel)
    {
        var messages = new Dictionary<string, Usage>(StringComparer.Ordinal);
        using var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var chunk = ArrayPool<byte>.Shared.Rent(64 * 1024);
        var line = ArrayPool<byte>.Shared.Rent(16 * 1024);
        try
        {
            var left = file.Length;
            var filled = 0;
            while (left > 0)
            {
                cancel.ThrowIfCancellationRequested();
                var count = stream.Read(chunk, 0, (int)Math.Min(left, chunk.Length));
                if (count == 0) throw new EndOfStreamException();
                left -= count;
                var start = 0;
                while (start < count)
                {
                    var end = Array.IndexOf(chunk, (byte)'\n', start, count - start);
                    var take = (end < 0 ? count : end) - start;
                    if (take > MaxLine - filled) throw new InvalidDataException("Claude history record exceeds the read limit.");
                    if (filled + take > line.Length)
                    {
                        var larger = ArrayPool<byte>.Shared.Rent(Math.Min(MaxLine, Math.Max(filled + take, line.Length * 2)));
                        line.AsSpan(0, filled).CopyTo(larger);
                        ArrayPool<byte>.Shared.Return(line, clearArray: true);
                        line = larger;
                    }
                    chunk.AsSpan(start, take).CopyTo(line.AsSpan(filled));
                    filled += take;
                    if (end < 0) break;
                    ReadRecord(line.AsMemory(0, filled), messages);
                    filled = 0;
                    start = end + 1;
                }
            }
            if (filled > 0) ReadRecord(line.AsMemory(0, filled), messages);
            return messages;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(chunk, clearArray: true);
            ArrayPool<byte>.Shared.Return(line, clearArray: true);
        }
    }

    private static JsonElement Field(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) ? value : default;

    private static bool Counter(JsonElement obj, string name, out long value)
    {
        value = -1;
        var number = Field(obj, name);
        return number.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null ||
            number.ValueKind == JsonValueKind.Number && number.TryGetInt64(out value) && value is >= 0 and <= SafeInteger;
    }

    private static void ReadRecord(ReadOnlyMemory<byte> row, Dictionary<string, Usage> messages)
    {
        if (row.IsEmpty) return;
        if (row.Span.StartsWith("\uFEFF"u8)) row = row[3..];
        try
        {
            // JsonDocument indexes UTF-8 in place. Never materialize message contents, tool results, paths or prompts.
            using var document = JsonDocument.Parse(row);
            var root = document.RootElement;
            if (Field(root, "type") is not { ValueKind: JsonValueKind.String } type || !type.ValueEquals("assistant") ||
                Field(root, "isApiErrorMessage").ValueKind == JsonValueKind.True ||
                Field(root, "timestamp") is not { ValueKind: JsonValueKind.String } timestamp ||
                !timestamp.TryGetDateTimeOffset(out var time)) return;
            var message = Field(root, "message");
            if (Field(message, "role") is { ValueKind: JsonValueKind.String } role && !role.ValueEquals("assistant") ||
                Field(message, "model") is { ValueKind: JsonValueKind.String } model && model.ValueEquals("<synthetic>") ||
                Field(message, "id") is not { ValueKind: JsonValueKind.String } identity ||
                Field(message, "usage") is not { ValueKind: JsonValueKind.Object } usage) return;
            var id = identity.GetString();
            if (id is not { Length: > 4 and <= 128 } || !id.StartsWith("msg_", StringComparison.Ordinal) ||
                id.AsSpan(4).ContainsAnyExcept("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789_-".AsSpan())) return;
            if (!Counter(usage, "input_tokens", out var input) || !Counter(usage, "output_tokens", out var output) ||
                !Counter(usage, "cache_read_input_tokens", out var read) || !Counter(usage, "cache_creation_input_tokens", out var created)) return;
            if (created < 0 && Field(usage, "cache_creation") is { ValueKind: JsonValueKind.Object } split)
            {
                if (!Counter(split, "ephemeral_5m_input_tokens", out var shortCache) || !Counter(split, "ephemeral_1h_input_tokens", out var longCache)) return;
                created = Math.Max(0, shortCache) + Math.Max(0, longCache);
            }
            if (input < 0 && output < 0 && read < 0 && created < 0) return;
            Merge(messages, id, new(time.ToUnixTimeMilliseconds(), input, output, created, read));
            if (messages.Count > MaxMessages) throw new InvalidDataException("Claude history exceeds the message limit.");
        }
        catch (JsonException) { /* A partial final line can be completed on the next append. */ }
    }

    private static void Merge(Dictionary<string, Usage> messages, string id, Usage usage) =>
        messages[id] = messages.TryGetValue(id, out var previous) ? previous.Merge(usage) : usage;
}
