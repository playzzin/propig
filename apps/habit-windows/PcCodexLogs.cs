using System.Buffers;
using System.IO;
using System.Text.Json;

namespace ProPig.Habits;

// Streams complete new lines of a JSONL log from a saved offset. Lines are filtered on raw bytes before
// any JSON parsing, and a partly written last line is left for the next read.
internal static class PcJsonLines
{
    internal const int MaxLine = 32 * 1024 * 1024;

    // Returns the offset after the last complete line read and whether the end of the file was reached.
    internal static (long Offset, bool Finished) Read(string path, long start, byte[][] markers, ref long budget,
        Action<ReadOnlyMemory<byte>, long> onLine, CancellationToken cancel)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan);
        var size = stream.Length;
        start = Math.Clamp(start, 0, size);
        stream.Seek(start, SeekOrigin.Begin);
        var chunk = ArrayPool<byte>.Shared.Rent(256 * 1024);
        var line = ArrayPool<byte>.Shared.Rent(64 * 1024);
        var filled = 0;
        var oversized = false;
        long position = start, committed = start, lineStart = start;
        try
        {
            while (position < size)
            {
                cancel.ThrowIfCancellationRequested();
                if (budget <= 0) return (committed, false);
                var count = stream.Read(chunk, 0, (int)Math.Min(chunk.Length, size - position));
                if (count == 0) break;
                budget -= count;
                var offset = 0;
                while (offset < count)
                {
                    var end = Array.IndexOf(chunk, (byte)'\n', offset, count - offset);
                    var take = (end < 0 ? count : end) - offset;
                    if (!oversized && filled + take > MaxLine) { oversized = true; filled = 0; }
                    if (!oversized)
                    {
                        if (filled + take > line.Length)
                        {
                            var larger = ArrayPool<byte>.Shared.Rent(Math.Min(MaxLine, Math.Max(filled + take, line.Length * 2)));
                            line.AsSpan(0, filled).CopyTo(larger);
                            ArrayPool<byte>.Shared.Return(line, clearArray: true);
                            line = larger;
                        }
                        chunk.AsSpan(offset, take).CopyTo(line.AsSpan(filled));
                        filled += take;
                    }
                    if (end < 0) { position += count - offset; offset = count; break; }
                    position += take + 1;
                    offset = end + 1;
                    var body = line.AsMemory(0, filled);
                    if (lineStart == 0 && body.Span.StartsWith("﻿"u8)) body = body[3..];
                    if (!oversized && body.Length >= 2 && Matches(body.Span, markers)) onLine(body, lineStart);
                    filled = 0;
                    oversized = false;
                    committed = lineStart = position;
                }
            }
            return (committed, true);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(chunk, clearArray: true);
            ArrayPool<byte>.Shared.Return(line, clearArray: true);
        }
    }

    private static bool Matches(ReadOnlySpan<byte> body, byte[][] markers)
    {
        foreach (var marker in markers)
            if (body.IndexOf(marker) >= 0) return true;
        return markers.Length == 0;
    }

    // Reads one file into the ledger from its cursor. Returns false when the budget ran out first.
    internal static bool Scan(PcUsageLedger ledger, FileInfo file, long now, byte[][] markers, ref long budget,
        Action<PcUsageLedger.Cursor, ReadOnlyMemory<byte>, long> onLine, CancellationToken cancel)
    {
        var key = PcUsageLedger.FileKey(file.FullName);
        var modified = new DateTimeOffset(file.LastWriteTimeUtc).ToUnixTimeMilliseconds();
        var cursor = ledger.GetCursor(key);
        if (cursor != null && cursor.Size == file.Length && cursor.Modified == modified)
        {
            if (now - cursor.Seen > PcUsageLedger.Hour) { cursor.Seen = now; ledger.SetCursor(key, cursor); }
            return true;
        }
        // A shorter file was rewritten: read it again; the ledger's keys prevent double counting.
        if (cursor == null || file.Length < cursor.Offset) cursor = new() { Offset = 0 };
        var context = cursor;
        var (offset, finished) = Read(file.FullName, cursor.Offset, markers, ref budget,
            (line, start) => onLine(context, line, start), cancel);
        cursor.Offset = offset;
        // Unfinished files keep an impossible size so the next pass continues where this one stopped.
        cursor.Size = finished ? file.Length : -1;
        cursor.Modified = modified;
        cursor.Seen = now;
        ledger.SetCursor(key, cursor);
        return finished;
    }
}

// OpenAI Codex CLI rollouts, after AgentMeter's Codex provider (MIT License).
// `$CODEX_HOME/{sessions,archived_sessions}/YYYY/MM/DD/*.jsonl` hold `event_msg` records whose
// payload type is `token_count`, with per-turn token counts and a `rate_limits` snapshot. Sessions
// Codex starts by itself (memory consolidation, guardian reviews) count as tokens but not as limits.
internal sealed class PcCodexLogs(string? codexHome = null)
{
    private const long HoldMs = 30 * PcUsageLedger.Minute;
    private static readonly byte[][] Markers = ["\"token_count\""u8.ToArray(), "\"turn_context\""u8.ToArray(), "\"session_meta\""u8.ToArray()];
    private static readonly EnumerationOptions Local = new() { AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = true };
    private readonly Dictionary<string, long> held = new(StringComparer.Ordinal);
    private sealed record Snap(long Ts, PcLimitReading[] Windows);

    internal string Home()
    {
        var configured = codexHome ?? Environment.GetEnvironmentVariable("CODEX_HOME");
        return !string.IsNullOrWhiteSpace(configured) && Path.IsPathFullyQualified(configured.Trim('"'))
            ? configured.Trim('"') : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex");
    }

    // An account-wide reading (app-server) settles any held contradiction.
    internal void ClearHeld()
    {
        lock (held) held.Clear();
    }

    // Returns the weighted tokens of new user (non-background) events.
    internal long Scan(PcUsageLedger ledger, long now, ref long budget, CancellationToken cancel)
    {
        var home = Home();
        if (home.StartsWith(@"\\", StringComparison.Ordinal)) return 0;
        var oldest = DateTimeOffset.FromUnixTimeMilliseconds(now - PcUsageLedger.LookbackMs - PcUsageLedger.Day).ToLocalTime();
        var snaps = new List<Snap>();
        long activity = 0;
        foreach (var folder in new[] { "sessions", "archived_sessions" })
        {
            var root = new DirectoryInfo(Path.Combine(home, folder));
            if (!root.Exists || (root.Attributes & FileAttributes.ReparsePoint) != 0) continue;
            foreach (var file in Files(root, oldest, now))
            {
                cancel.ThrowIfCancellationRequested();
                var path = file.Name;
                var finished = PcJsonLines.Scan(ledger, file, now, Markers, ref budget, (context, line, offset) =>
                {
                    var delta = Record(ledger, context, line, PcUsageLedger.FileKey(path) + "@" + offset, snaps, now);
                    if (delta > 0) activity += delta;
                }, cancel);
                if (!finished) break;
            }
        }
        Apply(ledger, snaps);
        return activity;
    }

    private static IEnumerable<FileInfo> Files(DirectoryInfo root, DateTimeOffset oldest, long now)
    {
        var count = 0;
        IEnumerable<FileInfo> Walk(DirectoryInfo folder, int depth)
        {
            foreach (var entry in folder.EnumerateFileSystemInfos("*", Local))
            {
                if (++count > 50_000) yield break;
                if (entry is FileInfo file)
                {
                    if (file.Extension.Equals(".jsonl", StringComparison.OrdinalIgnoreCase) &&
                        new DateTimeOffset(file.LastWriteTimeUtc).ToUnixTimeMilliseconds() >= now - PcUsageLedger.LookbackMs)
                        yield return file;
                    continue;
                }
                if (entry is not DirectoryInfo child || depth >= 3) continue;
                // Skip date folders clearly older than the lookback window.
                if (depth == 0 && int.TryParse(child.Name, out var year) && child.Name.Length == 4 && year < oldest.Year) continue;
                if (depth == 1 && int.TryParse(child.Name, out var month) && child.Name.Length == 2 &&
                    int.TryParse(folder.Name, out var parentYear) && (parentYear, month).CompareTo((oldest.Year, oldest.Month)) < 0) continue;
                foreach (var nested in Walk(child, depth + 1)) yield return nested;
            }
        }
        return Walk(root, 0).ToArray();
    }

    private static long Record(PcUsageLedger ledger, PcUsageLedger.Cursor context, ReadOnlyMemory<byte> line, string fallbackKey,
        List<Snap> snaps, long now)
    {
        try
        {
            using var document = JsonDocument.Parse(line, new JsonDocumentOptions { MaxDepth = 64 });
            var root = document.RootElement;
            var payload = Field(root, "payload");
            if (payload.ValueKind != JsonValueKind.Object) return 0;
            var kind = Text(Field(root, "type"));
            if (kind is "turn_context" or "session_meta")
            {
                if (Text(Field(payload, "model")) is { Length: <= 80 } model) context.Model = model;
                if (Field(payload, "source").ValueKind != JsonValueKind.Undefined || Field(payload, "thread_source").ValueKind != JsonValueKind.Undefined)
                    context.Background = IsBackground(payload);
                return 0;
            }
            if (kind != "event_msg" || Text(Field(payload, "type")) != "token_count" ||
                PcClaudeLimits.Time(Field(root, "timestamp")) is not long ts) return 0;
            long delta = 0;
            var info = Field(payload, "info");
            var last = Field(info, "last_token_usage");
            if (last.ValueKind == JsonValueKind.Object)
            {
                var cached = Math.Max(Count(last, "cached_input_tokens"), Count(last, "cache_read_input_tokens"));
                var input = Count(last, "input_tokens");
                // The cumulative total identifies a turn: repeated emissions and copied history in resumed sessions share it.
                var key = Integer(Field(Field(info, "total_token_usage"), "total_tokens")) is long total
                    ? $"{total}:{Integer(Field(last, "total_tokens"))?.ToString() ?? ""}:{input}" : fallbackKey;
                delta = ledger.Record("codex", key, ts, Math.Max(0, input - cached), Count(last, "output_tokens"), 0, cached, context.Model, now);
            }
            if (context.Background) return 0;
            var limits = Field(payload, "rate_limits");
            var limitId = Text(Field(limits, "limit_id"));
            if (limits.ValueKind == JsonValueKind.Object && (limitId == null || limitId == "codex"))
            {
                var windows = new List<PcLimitReading>();
                foreach (var slot in new[] { "primary", "secondary" })
                {
                    var window = Field(limits, slot);
                    if (Field(window, "used_percent") is not { ValueKind: JsonValueKind.Number } used || !used.TryGetDouble(out var percent) ||
                        !double.IsFinite(percent)) continue;
                    var minutes = Integer(Field(window, "window_minutes")) is long m and > 0 and < 100_000 ? (int)m : (int?)null;
                    var reset = PcClaudeLimits.Time(Field(window, "resets_at"));
                    if (reset == null && Field(window, "resets_in_seconds") is { ValueKind: JsonValueKind.Number } seconds &&
                        seconds.TryGetDouble(out var wait) && double.IsFinite(wait) && wait > 0) reset = ts + (long)(wait * 1000);
                    var id = minutes switch { 300 => "5h", 10080 => "7d", _ => slot };
                    windows.Add(new(id, Math.Clamp(percent, 0, 100), reset, minutes));
                }
                if (windows.Count > 0) snaps.Add(new(ts, windows.ToArray()));
            }
            return delta;
        }
        catch (JsonException) { return 0; }
    }

    // `session_meta.source` is "cli", "vscode", ... or { "internal": "memory_consolidation" }; newer builds add `thread_source`.
    private static bool IsBackground(JsonElement meta)
    {
        var source = Field(meta, "source");
        var internalSource = source.ValueKind switch
        {
            JsonValueKind.Object => source.EnumerateObject().Any(p => p.Name.Equals("internal", StringComparison.OrdinalIgnoreCase)),
            JsonValueKind.String => source.GetString()!.StartsWith("internal", StringComparison.OrdinalIgnoreCase),
            _ => false
        };
        return internalSource || Text(Field(meta, "thread_source")) is "memory_consolidation" or "guardian_review";
    }

    private void Apply(PcUsageLedger ledger, List<Snap> snaps)
    {
        lock (held)
        {
            foreach (var snap in snaps.OrderBy(snap => snap.Ts))
            {
                var previous = ledger.Limits("codex");
                if (previous != null && snap.Ts < previous.At) continue;
                var windows = snap.Windows.Select(window =>
                {
                    var old = previous?.Windows.FirstOrDefault(o => o.Id == window.Id);
                    if (old == null || !Contradicts(window, old, snap.Ts)) { held.Remove(window.Id); return window; }
                    var since = held.TryGetValue(window.Id, out var first) ? first : held[window.Id] = snap.Ts;
                    if (snap.Ts - since < HoldMs) return old;
                    held.Remove(window.Id);
                    return window;
                }).ToArray();
                ledger.SetLimits("codex", snap.Ts, "log", windows);
            }
        }
    }

    // Usage in a window cannot drop before that window resets. A snapshot saying so (a much lower value with a reset
    // more than 10 minutes later while the known window still runs) usually belongs to another quota: hold it for 30 minutes.
    internal static bool Contradicts(PcLimitReading next, PcLimitReading old, long ts) =>
        old.ResetsAt is long oldReset && ts < oldReset - PcUsageLedger.Minute &&
        next.ResetsAt is long newReset && newReset > oldReset + 10 * PcUsageLedger.Minute &&
        next.Used + 5 < old.Used;

    private static JsonElement Field(JsonElement j, string name) => PcClaudeLimits.Field(j, name);
    private static string? Text(JsonElement value) => value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    private static long? Integer(JsonElement value) =>
        value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var n) ? n : null;
    private static long Count(JsonElement j, string name) =>
        Field(j, name) is { ValueKind: JsonValueKind.Number } v && v.TryGetInt64(out var n) && n is > 0 and <= 9_007_199_254_740_991 ? n : 0;
}
