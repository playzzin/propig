using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ProPig.Habits;

internal sealed record NativeMarketItem(string Code, string Name, string Kind);
internal sealed record NativeMarketQuote(string Code, [property: JsonRequired] double Close, double? Change, string Date, long QuotedAt);

internal sealed class NativeMarketSnapshot
{
    internal static readonly NativeMarketItem[] Indices = [new("KOSPI", "코스피", "index"), new("KOSDAQ", "코스닥", "index")];
    internal static readonly TimeSpan StaleAfter = TimeSpan.FromHours(12);
    private static readonly long LatestReceipt = DateTimeOffset.MaxValue.AddHours(-9).ToUnixTimeMilliseconds();
    public NativeMarketItem[] Watchlist { get; set; } = [];
    public NativeMarketQuote[] Quotes { get; set; } = [];
    public long ListRevision { get; set; } = -1;
    public string Status { get; set; } = "empty";

    internal bool IsValid()
    {
        if (Watchlist is not { Length: <= 3 } || Quotes is not { Length: <= 3 } || ListRevision is < -1 or > 9_007_199_254_740_991 ||
            Status is not ("ready" or "partial" or "empty" or "unconnected" or "offline" or "failed") ||
            (Status is "ready" or "partial") != (Quotes.Length != 0)) return false;
        if (Watchlist.Any(item => item == null || !ValidItem(item)) ||
            Watchlist.Select(item => item.Code).Distinct(StringComparer.Ordinal).Count() != Watchlist.Length) return false;
        return Quotes.All(quote => quote != null && Watchlist.Any(item => item.Code == quote.Code) &&
            double.IsFinite(quote.Close) && quote.Close >= 0 && (quote.Change is not double change || Math.Abs(change) <= 100) &&
            DateOnly.TryParseExact(quote.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _) &&
            quote.QuotedAt >= 946_684_800_000 && quote.QuotedAt <= LatestReceipt) &&
            Quotes.Select(quote => quote.Code).Distinct(StringComparer.Ordinal).Count() == Quotes.Length;
    }

    private static bool ValidItem(NativeMarketItem item) => item.Kind switch
    {
        "index" => Indices.Contains(item),
        "stock" => item.Code is { Length: 6 } && item.Code.All(c => char.IsAsciiDigit(c) || char.IsAsciiLetterUpper(c)) &&
            item.Name is { Length: >= 1 and <= 40 } && item.Name == item.Name.Trim() &&
            !item.Name.Any(c => char.IsControl(c) || c is '\u2028' or '\u2029'),
        _ => false
    };

    internal void Merge(NativeMarketSnapshot update, bool guest, DateTimeOffset now)
    {
        // Legacy clients can merge a new instrument without incrementing the document revision.
        // The current browser publishes -1 until the account list is confirmed by the server.
        if (update.Watchlist.Length != 0 &&
            (Watchlist.Length == 0 || guest || update.ListRevision >= 0 && update.ListRevision >= ListRevision))
        {
            Watchlist = update.Watchlist;
            ListRevision = update.ListRevision;
        }
        var limit = now.ToUnixTimeMilliseconds();
        Quotes = Watchlist.Select(item => update.Quotes.Where(quote => quote.Code == item.Code && quote.QuotedAt <= limit + 300_000)
            .Select(quote => quote with { QuotedAt = Math.Min(quote.QuotedAt, limit) })
            .Concat(Quotes.Where(quote => quote.Code == item.Code))
            .OrderByDescending(quote => quote.Date, StringComparer.Ordinal)
            .ThenByDescending(quote => quote.QuotedAt)
            .FirstOrDefault()).OfType<NativeMarketQuote>().ToArray();
        Status = Quotes.Length == 0 ? "empty" : "ready";
    }

    internal static WidgetSettingsFile<NativeMarketSnapshot> Cache(string directory, string? uid) =>
        new(Path.Combine(directory, "market-native-v1", PublicWidgetView.AccountProfileName(uid) + ".json"));

    internal static void VerifyCache(NativeMarketSnapshot snapshot)
    {
        if (!snapshot.IsValid()) throw new JsonException("Invalid market snapshot.");
    }
}
