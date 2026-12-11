using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ProPig.Habits;

internal sealed class NativeWeatherForecast(string dataDirectory)
{
    internal sealed record City(string Station, string Name) { public override string ToString() => Name; }
    internal sealed record Hour(DateTimeOffset Time, double? Temperature, string? Icon, double? Rain);
    internal sealed record Reading(string Station, DateTimeOffset FetchedAt, Hour[] Hours);
    internal sealed record Day(DateOnly Date, string? Icon, double? High, double? Low, double? Rain)
    {
        internal Hour[] Hours { get; init; } = [];
    }
    internal sealed record Outlook(Hour? Current, bool Archived, Day[] Days);
    public sealed class Preference
    {
        public string? Station { get; set; }
        public Guid? Client { get; set; }
        public Guid? Revision { get; set; }
        public bool Pending { get; set; }
        public DateTimeOffset? ResetGeneration { get; set; }

        internal bool Matches(Preference other) => Station == other.Station && Client == other.Client &&
            Revision == other.Revision && Pending == other.Pending && ResetGeneration == other.ResetGeneration;
    }

    internal static readonly City[] Cities =
    [
        new("47108", "서울"), new("47153", "부산"), new("47143", "대구"),
        new("47133", "대전"), new("47156", "광주"), new("47152", "울산"),
        new("47105", "강릉"), new("47146", "전주"), new("47182", "제주")
    ];
    private static readonly Dictionary<string, (string Label, string Artwork)> Symbols = new(StringComparer.Ordinal)
    {
        ["clear-day"] = ("맑음", "clear-day"), ["clear-night"] = ("맑음", "clear-night"),
        ["partly-cloudy-day"] = ("구름 조금", "partly-cloudy-day"), ["partly-cloudy-night"] = ("구름 조금", "partly-cloudy-night"),
        ["cloudy"] = ("흐림", "overcast"), ["fog"] = ("안개", "fog"), ["wind"] = ("바람", "wind"),
        ["rain"] = ("비", "rain"), ["sleet"] = ("진눈깨비", "sleet"), ["snow"] = ("눈", "snow"),
        ["hail"] = ("우박", "hail"), ["thunderstorm"] = ("뇌우", "thunderstorms-rain")
    };
    private static readonly HttpClient Http = new(new HttpClientHandler
    {
        UseCookies = false, AllowAutoRedirect = false, AutomaticDecompression = DecompressionMethods.All
    });
    private static readonly object CacheGate = new();
    private static readonly Regex ExplicitOffset = new(@"(?:Z|[+-]\d{2}:\d{2})$", RegexOptions.CultureInvariant);
    private static readonly TimeSpan Korea = TimeSpan.FromHours(9);
    private static readonly DateTimeOffset FirstTime = new(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset LastTime = new(2200, 1, 1, 0, 0, 0, TimeSpan.Zero);
    internal static readonly TimeSpan HourLength = TimeSpan.FromHours(1);
    private const int HoursLimit = 192, CacheLimit = 50_000, ResponseLimit = 1_048_576;
    private readonly string directory = Path.Combine(dataDirectory, "weather-native-v1");

    internal static (string Label, string Artwork) Symbol(string? icon) =>
        icon != null && Symbols.TryGetValue(icon, out var symbol) ? symbol : ("예보 없음", "not-available");
    internal static DateTimeOffset InKorea(DateTimeOffset time) => time.ToOffset(Korea);
    internal static DateOnly KoreanDay(DateTimeOffset time) => DateOnly.FromDateTime(InKorea(time).DateTime);
    private static DateTimeOffset StartOfDay(DateOnly day) => new(day.ToDateTime(TimeOnly.MinValue), Korea);
    internal static bool IsFresh(Reading reading, DateTimeOffset now) => reading.FetchedAt <= now &&
        now - reading.FetchedAt < HourLength && KoreanDay(now) == KoreanDay(reading.FetchedAt);

    internal string SettingsPath(string? account)
    {
        var owner = string.IsNullOrEmpty(account) ? "guest" :
            "account-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(account)));
        return Path.Combine(directory, "city-" + owner + ".json");
    }

    private WidgetSettingsFile<Preference> Settings(string? account) => new(SettingsPath(account));

    internal City ReadCity(string? account) => ReadCity(account, out _);

    internal City ReadCity(string? account, out bool pending)
    {
        pending = false;
        try
        {
            var local = ReadPreference(account);
            pending = local.Pending;
            return KnownCity(local.Station) ?? Cities[0];
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { return Cities[0]; }
    }

    internal static City? KnownCity(string? station) => Cities.FirstOrDefault(city => city.Station == station);
    internal Preference ReadPreference(string? account) => Settings(account).ReadOrUpdate(() => new());

    internal bool SaveCity(string? account, City city, DateTimeOffset? resetGeneration = null)
    {
        try
        {
            Settings(account).ReadOrUpdate(() => new(), model =>
            {
                model.Station = city.Station;
                if (string.IsNullOrEmpty(account)) return;
                model.Client ??= Guid.NewGuid();
                model.Revision = Guid.NewGuid();
                model.Pending = true;
                model.ResetGeneration = resetGeneration;
            }, replaceInvalid: true);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { return false; }
    }

    internal void RetireBefore(string account, DateTimeOffset reset)
    {
        var file = Settings(account);
        if (!file.Exists) return;
        file.ReadOrUpdate(() => new(), model =>
        {
            if (model.Pending && (model.ResetGeneration == null || model.ResetGeneration < reset)) model.Pending = false;
        });
    }

    // Compare and acknowledge under the same cross-process mutex as a local selection.
    // Existing station-only files are clean local preferences until the user makes a selection.
    internal Preference AcceptAccountStation(string account, Preference observed, string? station, CancellationToken cancel = default)
    {
        cancel.ThrowIfCancellationRequested();
        var known = KnownCity(station);
        if (!observed.Pending && (known == null || known.Station == observed.Station)) return ReadPreference(account);
        return Settings(account).ReadOrUpdate(() => new(), model =>
        {
            cancel.ThrowIfCancellationRequested();
            if (!model.Matches(observed)) return;
            if (known != null) model.Station = known.Station;
            model.Pending = false;
            model.Revision = Guid.NewGuid();
        });
    }

    private string FileFor(City city) => Path.Combine(directory, "weather-" + city.Station + ".json");

    internal Reading? ReadCache(City city, DateTimeOffset now)
    {
        try
        {
            using var file = new FileStream(FileFor(city), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (file.Length is < 2 or > CacheLimit) return null;
            var cached = JsonSerializer.Deserialize<Reading>(file);
            if (cached == null || cached.Station != city.Station || cached.FetchedAt < FirstTime ||
                cached.FetchedAt > now.AddMinutes(1) || cached.Hours is not { Length: > 0 and <= HoursLimit }) return null;
            var hours = cached.Hours.Where(hour => hour != null)
                .Select(hour => Validate(hour.Time, hour.Temperature, hour.Icon, hour.Rain)).OfType<Hour>().OrderBy(hour => hour.Time).ToArray();
            return hours.Length == 0 ? null : cached with { Hours = hours };
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    private void SaveCache(City city, Reading reading, CancellationToken token)
    {
        lock (CacheGate)
        {
            token.ThrowIfCancellationRequested();
            if (ReadCache(city, reading.FetchedAt)?.FetchedAt >= reading.FetchedAt) return;
            var path = FileFor(city);
            var stage = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                Directory.CreateDirectory(directory);
                using (var file = new FileStream(stage, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    JsonSerializer.Serialize(file, reading);
                    file.Flush(flushToDisk: true);
                }
                token.ThrowIfCancellationRequested();
                File.Move(stage, path, overwrite: true);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { /* The open widget can still use the reading. */ }
            finally
            {
                try { File.Delete(stage); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            }
        }
    }

    internal static Uri RequestUri(City city, DateTimeOffset now)
    {
        var day = KoreanDay(now);
        return new("https://api.brightsky.dev/weather?wmo_station_id=" + Uri.EscapeDataString(city.Station) +
            "&date=" + day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "&last_date=" +
            Uri.EscapeDataString(day.AddDays(6).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "T23:00:00+09:00") +
            "&tz=Asia%2FSeoul&units=dwd");
    }

    internal async Task<Reading> FetchAsync(City city, DateTimeOffset now, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        using var response = await Http.GetAsync(RequestUri(city, now), HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength is > ResponseLimit) throw new JsonException("Forecast response exceeded its limit.");
        await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
        using var body = new MemoryStream();
        var buffer = new byte[16_384];
        for (int size; (size = await stream.ReadAsync(buffer, timeout.Token).ConfigureAwait(false)) > 0;)
        {
            if (body.Length + size > ResponseLimit) throw new JsonException("Forecast response exceeded its limit.");
            body.Write(buffer, 0, size);
        }
        body.Position = 0;
        using var document = JsonDocument.Parse(body);
        var reading = Parse(document.RootElement, city, DateTimeOffset.UtcNow);
        SaveCache(city, reading, timeout.Token);
        return reading;
    }

    internal static Reading Parse(JsonElement response, City city, DateTimeOffset fetched)
    {
        var sources = Property(response, "sources");
        var rows = Property(response, "weather");
        if (sources.ValueKind != JsonValueKind.Array || rows.ValueKind != JsonValueKind.Array) throw new JsonException("Invalid forecast response.");
        var ids = new HashSet<long>();
        foreach (var source in sources.EnumerateArray())
        {
            var id = Property(source, "id");
            if (String(source, "wmo_station_id") == city.Station && String(source, "observation_type") == "forecast" &&
                id.ValueKind == JsonValueKind.Number && id.TryGetInt64(out var valid)) ids.Add(valid);
        }
        var hours = new List<Hour>();
        foreach (var row in rows.EnumerateArray().Take(HoursLimit))
        {
            var source = Property(row, "source_id");
            var timestamp = String(row, "timestamp");
            if (source.ValueKind != JsonValueKind.Number || !source.TryGetInt64(out var id) || !ids.Contains(id) ||
                timestamp == null || !ExplicitOffset.IsMatch(timestamp) ||
                !DateTimeOffset.TryParse(timestamp, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)) continue;
            var rain = Largest(Within(Number(row, "precipitation_probability"), 0, 100), Within(Number(row, "precipitation_probability_6h"), 0, 100));
            if (Validate(time, Number(row, "temperature"), String(row, "icon"), rain) is { } hour) hours.Add(hour);
        }
        var ordered = hours.OrderBy(hour => hour.Time).ToArray();
        if (ordered.Length == 0 || ordered[^1].Time < fetched - HourLength) throw new JsonException("해당 지역의 예보가 없습니다.");
        return new(city.Station, fetched, ordered);
    }

    internal static Outlook Describe(Reading? reading, DateTimeOffset now)
    {
        var hours = reading?.Hours ?? [];
        var current = hours.LastOrDefault(hour => hour.Time <= now) ?? hours.FirstOrDefault();
        var today = KoreanDay(now);
        var archived = hours.Length > 0 && hours[^1].Time < StartOfDay(today);
        var start = archived ? KoreanDay(hours[0].Time) : today;
        var days = Enumerable.Range(0, 7).Select(offset =>
        {
            var date = start.AddDays(offset);
            var midnight = StartOfDay(date);
            var noon = midnight.AddHours(12);
            var values = hours.Where(hour => hour.Time >= midnight && hour.Time < midnight.AddDays(1)).ToArray();
            var representative = values.Where(hour => hour.Icon != null).MinBy(hour => (hour.Time - noon).Duration());
            return new Day(date, representative?.Icon, values.Select(hour => hour.Temperature).Max(),
                values.Select(hour => hour.Temperature).Min(), values.Select(hour => hour.Rain).Max()) { Hours = values };
        }).ToArray();
        return new(current, archived, days);
    }

    private static JsonElement Property(JsonElement value, string name) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(name, out var field) ? field : default;
    private static string? String(JsonElement value, string name) => Property(value, name) is { ValueKind: JsonValueKind.String } field ? field.GetString() : null;
    private static double? Number(JsonElement value, string name) => Property(value, name) is { ValueKind: JsonValueKind.Number } field && field.TryGetDouble(out var number) ? number : null;
    private static double? Within(double? value, double min, double max) => value is { } number && double.IsFinite(number) && number >= min && number <= max ? number : null;
    private static double? Largest(double? a, double? b) => a == null ? b : b == null ? a : Math.Max(a.Value, b.Value);
    private static Hour? Validate(DateTimeOffset time, double? temperature, string? icon, double? rain)
    {
        if (time < FirstTime || time > LastTime) return null;
        temperature = Within(temperature, -100, 100);
        rain = Within(rain, 0, 100);
        if (icon != null && !Symbols.ContainsKey(icon)) icon = null;
        return temperature == null && icon == null && rain == null ? null : new(time, temperature, icon, rain);
    }
}
