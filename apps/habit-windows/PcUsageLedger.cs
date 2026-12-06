using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ProPig.Habits;

// A limit window as read from a provider: used share (0-100), not the remaining share.
internal sealed record PcLimitReading(string Id, double Used, long? ResetsAt, int? Minutes, string? Model = null);

// De-duplicated local AI usage for this Windows user, after AgentMeter's ledger (MIT License).
// * Per-file cursors so restarts and polls only read new complete lines.
// * Recent events (8 days) by an opaque hash of the provider's message key, so re-reads, resumed
//   sessions and duplicate lines never count twice; a key seen again with new numbers moves the totals
//   by the difference.
// * Daily totals (120 days), the last limit reading per provider and recent (time, used%) samples.
// No transcript text, file paths, project names, account data or tokens are stored.
internal sealed class PcUsageLedger
{
    internal const string FileName = "usage-ledger.json";
    internal const long Minute = 60_000, Hour = 60 * Minute, Day = 24 * Hour;
    internal const long LookbackMs = 8 * Day;
    private const int CurrentVersion = 1, HistoryDays = 120, MaxEvents = 200_000, MaxSamples = 600;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    internal sealed class Cursor
    {
        public long Offset { get; set; }
        public long Size { get; set; }
        public long Modified { get; set; }
        public long Seen { get; set; }
        public string? Model { get; set; }
        public bool Background { get; set; }
    }

    internal sealed class UsageEvent
    {
        public long Ts { get; set; }
        public long In { get; set; }
        public long Out { get; set; }
        public long CacheWrite { get; set; }
        public long CacheRead { get; set; }
        public string? Model { get; set; }
        public double? Cost { get; set; }
    }

    internal sealed class DayTotal
    {
        public long Weighted { get; set; }
        public long In { get; set; }
        public long Out { get; set; }
        public long CacheWrite { get; set; }
        public long CacheRead { get; set; }
        public long Events { get; set; }
        public double Cost { get; set; }
        public long Unpriced { get; set; }
    }

    internal sealed class StoredLimits
    {
        public long At { get; set; }
        public string Source { get; set; } = "";
        public PcLimitReading[] Windows { get; set; } = [];
    }

    private sealed class Data
    {
        public int V { get; set; }
        public Dictionary<string, Cursor> Cursors { get; set; } = new(StringComparer.Ordinal);
        public Dictionary<string, Dictionary<string, UsageEvent>> Events { get; set; } = new(StringComparer.Ordinal);
        public Dictionary<string, SortedDictionary<string, DayTotal>> Daily { get; set; } = new(StringComparer.Ordinal);
        public Dictionary<string, StoredLimits> Limits { get; set; } = new(StringComparer.Ordinal);
        public Dictionary<string, List<double[]>> Samples { get; set; } = new(StringComparer.Ordinal);
    }

    private readonly object gate = new();
    private readonly string? path;
    private Data data = new() { V = CurrentVersion };
    private long savedAt;
    private bool dirty;

    internal PcUsageLedger(string? directory) => path = directory == null ? null : Path.Combine(directory, FileName);

    internal bool Loaded { get; private set; }

    internal void Load()
    {
        lock (gate)
        {
            if (Loaded) return;
            Loaded = true;
            if (path == null || !File.Exists(path)) return;
            try
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                if (stream.Length > 64L * 1024 * 1024) return;
                var loaded = JsonSerializer.Deserialize<Data>(stream, Json);
                if (loaded?.V == CurrentVersion) data = Normalize(loaded);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
            {
                // A damaged or older ledger only loses history: logs are read again from the start.
            }
        }
    }

    private static Data Normalize(Data loaded)
    {
        loaded.Cursors = new(loaded.Cursors ?? [], StringComparer.Ordinal);
        loaded.Events = (loaded.Events ?? []).ToDictionary(pair => pair.Key, pair => new Dictionary<string, UsageEvent>(pair.Value ?? [], StringComparer.Ordinal), StringComparer.Ordinal);
        loaded.Daily = (loaded.Daily ?? []).ToDictionary(pair => pair.Key, pair => new SortedDictionary<string, DayTotal>(pair.Value ?? [], StringComparer.Ordinal), StringComparer.Ordinal);
        loaded.Limits = new(loaded.Limits ?? [], StringComparer.Ordinal);
        loaded.Samples = (loaded.Samples ?? []).ToDictionary(pair => pair.Key,
            pair => (pair.Value ?? []).Where(row => row is { Length: 2 } && double.IsFinite(row[0]) && double.IsFinite(row[1])).ToList(), StringComparer.Ordinal);
        return loaded;
    }

    // Saves at most every 30 seconds (or when forced), replacing the file in one step.
    internal bool Save(long now, bool force = false)
    {
        byte[] bytes;
        lock (gate)
        {
            if (path == null || !dirty || (!force && now - savedAt < 30_000 && now >= savedAt)) return false;
            bytes = JsonSerializer.SerializeToUtf8Bytes(data, Json);
            dirty = false;
            savedAt = now;
        }
        var temp = path + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temp, path, overwrite: true);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            try { File.Delete(temp); }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { }
            lock (gate) dirty = true;
            return false;
        }
    }

    // Cursors are keyed by a hash of the full path: the path itself is never stored.
    internal static string FileKey(string fullPath) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(fullPath.ToUpperInvariant())), 0, 16);

    internal Cursor? GetCursor(string key)
    {
        lock (gate) return data.Cursors.TryGetValue(key, out var cursor) ? Copy(cursor) : null;
    }

    internal void SetCursor(string key, Cursor cursor)
    {
        lock (gate)
        {
            data.Cursors[key] = Copy(cursor);
            dirty = true;
        }
    }

    private static Cursor Copy(Cursor c) => new()
        { Offset = c.Offset, Size = c.Size, Modified = c.Modified, Seen = c.Seen, Model = c.Model, Background = c.Background };

    internal static string DayKey(long ts) =>
        DateTimeOffset.FromUnixTimeMilliseconds(ts).ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    // Returns the weighted tokens added (0 for a duplicate or an event outside the lookback window).
    internal long Record(string provider, string key, long ts, long input, long output, long cacheWrite, long cacheRead,
        string? model, long now)
    {
        if (key.Length == 0 || ts < now - LookbackMs || ts > now + Day) return 0;
        input = Math.Max(0, input);
        output = Math.Max(0, output);
        cacheWrite = Math.Max(0, cacheWrite);
        cacheRead = Math.Max(0, cacheRead);
        if (input + output + cacheWrite + cacheRead <= 0) return 0;
        var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)), 0, 12);
        lock (gate)
        {
            if (!data.Events.TryGetValue(provider, out var events))
                data.Events[provider] = events = new(StringComparer.Ordinal);
            var next = new UsageEvent { Ts = ts, In = input, Out = output, CacheWrite = cacheWrite, CacheRead = cacheRead, Model = model };
            var previous = events.GetValueOrDefault(id);
            if (previous != null)
            {
                // Streaming and parallel tool blocks repeat a message: keep the most complete counters.
                next = new UsageEvent
                {
                    Ts = Math.Min(previous.Ts, ts), In = Math.Max(previous.In, input), Out = Math.Max(previous.Out, output),
                    CacheWrite = Math.Max(previous.CacheWrite, cacheWrite), CacheRead = Math.Max(previous.CacheRead, cacheRead),
                    Model = model ?? previous.Model
                };
                if (next.In == previous.In && next.Out == previous.Out && next.CacheWrite == previous.CacheWrite &&
                    next.CacheRead == previous.CacheRead && next.Model == previous.Model) return 0;
                AddDaily(provider, previous, -1);
            }
            else if (events.Count >= MaxEvents) return 0;
            next.Cost = PcUsagePricing.Cost(provider, next.Model, next.In, next.Out, next.CacheWrite, next.CacheRead);
            AddDaily(provider, next, 1);
            events[id] = next;
            dirty = true;
            return Weighted(next) - (previous == null ? 0 : Weighted(previous));
        }
    }

    private static long Weighted(UsageEvent e) => PcUsagePricing.Weighted(e.In, e.Out, e.CacheWrite, e.CacheRead);

    private void AddDaily(string provider, UsageEvent e, int sign)
    {
        if (!data.Daily.TryGetValue(provider, out var days))
            data.Daily[provider] = days = new(StringComparer.Ordinal);
        var key = DayKey(e.Ts);
        if (!days.TryGetValue(key, out var day)) days[key] = day = new();
        var weighted = Weighted(e);
        day.Weighted += sign * weighted;
        day.In += sign * e.In;
        day.Out += sign * e.Out;
        day.CacheWrite += sign * e.CacheWrite;
        day.CacheRead += sign * e.CacheRead;
        day.Events += sign;
        if (e.Cost is double cost) day.Cost += sign * cost;
        else day.Unpriced += sign * weighted;
        if (day.Events <= 0) days.Remove(key);
    }

    internal void Prune(long now)
    {
        lock (gate)
        {
            var cutoff = now - LookbackMs;
            foreach (var events in data.Events.Values)
                foreach (var key in events.Where(pair => pair.Value.Ts < cutoff).Select(pair => pair.Key).ToArray())
                {
                    events.Remove(key);
                    dirty = true;
                }
            var oldestDay = DayKey(now - HistoryDays * Day);
            foreach (var days in data.Daily.Values)
                foreach (var key in days.Keys.Where(key => string.CompareOrdinal(key, oldestDay) < 0).ToArray())
                {
                    days.Remove(key);
                    dirty = true;
                }
            foreach (var key in data.Cursors.Where(pair => pair.Value.Seen < cutoff - Day).Select(pair => pair.Key).ToArray())
            {
                data.Cursors.Remove(key);
                dirty = true;
            }
            foreach (var samples in data.Samples.Values)
                if (samples.RemoveAll(row => row[0] < now - 8 * Hour) > 0) dirty = true;
        }
    }

    // Today's weighted tokens and estimated cost (local calendar day).
    internal PcSpend? Today(string provider, long now)
    {
        lock (gate)
        {
            var key = DayKey(now);
            if (!data.Daily.TryGetValue(provider, out var days) || !days.TryGetValue(key, out var day) || day.Events <= 0) return null;
            var priced = day.Weighted - day.Unpriced > 0;
            return new(key, day.Weighted, priced ? Math.Max(0, day.Cost) : null, Math.Max(0, day.Unpriced));
        }
    }

    // Daily raw token totals (input + output + cache write + cache read) for the last `count` local days with usage.
    internal PcDay[] History(string provider, int count, long now)
    {
        lock (gate)
        {
            if (!data.Daily.TryGetValue(provider, out var days)) return [];
            var oldest = DayKey(now - (count - 1) * Day);
            var today = DayKey(now);
            return days.Where(pair => string.CompareOrdinal(pair.Key, oldest) >= 0 && string.CompareOrdinal(pair.Key, today) <= 0)
                .Select(pair => new PcDay(pair.Key, pair.Value.In + pair.Value.Out + pair.Value.CacheWrite + pair.Value.CacheRead))
                .Where(day => day.Tokens > 0).ToArray();
        }
    }

    internal StoredLimits? Limits(string provider)
    {
        lock (gate) return data.Limits.TryGetValue(provider, out var stored) ? stored : null;
    }

    internal void SetLimits(string provider, long at, string source, PcLimitReading[] windows)
    {
        lock (gate)
        {
            data.Limits[provider] = new() { At = at, Source = source, Windows = windows };
            foreach (var window in windows) RecordSample(provider + ":" + window.Id, at, window.Used);
            dirty = true;
        }
    }

    // Remembers an observation of a window's usage (kept 8 hours, chronological).
    internal void RecordSample(string id, long ts, double used)
    {
        lock (gate)
        {
            if (!data.Samples.TryGetValue(id, out var rows)) data.Samples[id] = rows = [];
            if (rows.Any(row => (long)row[0] == ts)) return;
            rows.Add([ts, used]);
            rows.Sort((a, b) => a[0].CompareTo(b[0]));
            var newest = rows[^1][0];
            rows.RemoveAll(row => row[0] < newest - 8 * Hour);
            if (rows.Count > MaxSamples) rows.RemoveRange(0, rows.Count - MaxSamples);
            dirty = true;
        }
    }

    internal (long Ts, double Used)[] Samples(string id)
    {
        lock (gate) return data.Samples.TryGetValue(id, out var rows) ? rows.Select(row => ((long)row[0], row[1])).ToArray() : [];
    }
}

// Burn rate and the "runs out before the reset" forecast, after AgentMeter's enrich_window.
internal static class PcUsageForecast
{
    internal readonly record struct Forecast(double? RatePerHour, long? Eta);

    internal static Forecast Estimate(PcLimitReading window, IReadOnlyList<(long Ts, double Used)> samples, long now)
    {
        if (window.Used >= 100) return default;
        long? length = window.Minutes is > 0 ? window.Minutes.Value * PcUsageLedger.Minute : null;
        double? elapsedHours = null;
        if (length is long span && window.ResetsAt is long resetAt)
            elapsedHours = Math.Clamp(now - (resetAt - span), 0, span) / (double)PcUsageLedger.Hour;
        double? rate = null;
        if (samples.Count > 0)
        {
            // Only observations after the most recent drop (a reset) belong to this window.
            var start = 0;
            for (var i = 1; i < samples.Count; i++)
                if (samples[i].Used + 3 < samples[i - 1].Used) start = i;
            var horizon = (length ?? 0) > 2 * PcUsageLedger.Day ? 24 * PcUsageLedger.Hour : 90 * PcUsageLedger.Minute;
            var recent = samples.Skip(start).Where(sample => sample.Ts >= now - horizon).ToArray();
            if (recent.Length >= 2)
            {
                var hours = (recent[^1].Ts - recent[0].Ts) / (double)PcUsageLedger.Hour;
                if (hours >= 10d / 60) rate = Math.Max(0, (recent[^1].Used - recent[0].Used) / hours);
            }
        }
        if (rate == null && elapsedHours is >= 0.25) rate = window.Used / elapsedHours.Value;
        if (rate is not double perHour) return default;
        long? eta = null;
        if (perHour > 0.05)
        {
            var at = now + (long)((100 - window.Used) / perHour * PcUsageLedger.Hour);
            // Only a limit that runs out before its reset is worth a warning.
            if (window.ResetsAt is long reset && at < reset) eta = at;
        }
        return new(Math.Round(perHour, 1), eta);
    }
}
