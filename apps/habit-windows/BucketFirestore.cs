using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using Google.Cloud.Firestore.V1;
using Grpc.Core;

namespace ProPig.Habits;

internal sealed partial class FirebaseHabits
{
    internal BucketFirestore OpenBucketFirestore(string uid, Action checkAccount) =>
        new("https://firestore.googleapis.com", DatabasePath, uid,
            (rejected, cancel) => WidgetTokenAsync(rejected, checkAccount, cancel), checkAccount);
}

internal sealed record BucketItem(string Id, string Title, string Note, string Category, string Status,
    string Priority, string TargetDate, DateTimeOffset Created, DateTimeOffset? Completed);
internal sealed record BucketCategory(string Id, string Label, string Color, DateTimeOffset Created);
internal sealed record BucketSnapshot(DateTimeOffset ReadAt, BucketItem[] Items, BucketCategory[] Categories);

internal sealed class BucketFirestore(string origin, string database, string uid,
    Func<string?, CancellationToken, Task<string>> token, Action checkAccount, Func<HttpMessageHandler>? listenHandler = null)
{
    internal const string Items = "bucketListItems", Categories = "bucketListCategories";
    private readonly FirestoreCollectionWatch.Cursor cursor = new(new(Items, 1, Descending: true), new(Categories, 2, Descending: false));

    internal void Reset() => cursor.Reset();

    internal async Task WatchAsync(Func<BucketSnapshot, bool> receive, Action heartbeat, CancellationToken cancel)
    {
        Check(cancel);
        var bearer = await token(null, cancel);
        Check(cancel);
        try { await Listen(bearer); }
        catch (RpcException error) when (error.StatusCode is StatusCode.Unauthenticated or StatusCode.PermissionDenied)
        {
            Check(cancel);
            bearer = await token(bearer, cancel);
            Check(cancel);
            await Listen(bearer);
        }

        Task Listen(string authorization) => FirestoreCollectionWatch.ListenAsync(origin, database, $"{database}/documents/users/{uid}",
            authorization, listenHandler, cursor, Check, (collections, at) =>
            {
                var items = collections[1].Select(pair => ReadItem(pair.Key, pair.Value, at)).OfType<BucketItem>()
                    .OrderBy(item => item.Status switch { "progress" => 0, "planned" => 1, _ => 2 })
                    .ThenByDescending(item => item.Created).ThenByDescending(item => item.Id, StringComparer.Ordinal).ToArray();
                var categories = collections[2].Select(pair => ReadCategory(pair.Key, pair.Value, at)).OfType<BucketCategory>()
                    .OrderBy(category => category.Created).ThenBy(category => category.Id, StringComparer.Ordinal).ToArray();
                return receive(new(at, items, categories));
            }, heartbeat, cancel);
    }

    private void Check(CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        checkAccount();
    }

    internal static BucketItem? ReadItem(string id, Document document, DateTimeOffset at)
    {
        if (Text(document, "title")?.Trim() is not { Length: > 0 } title ||
            !OptionalText(document, "note", out var note) || !OptionalText(document, "category", out var category) ||
            !OptionalText(document, "status", out var status) || !OptionalText(document, "priority", out var priority) ||
            !OptionalText(document, "targetDate", out var target) || status is not (null or "planned" or "progress" or "done") ||
            priority is not (null or "low" or "medium" or "high")) return null;
        return new(id, title, note?.Trim() ?? "", category?.Trim() ?? "", status ?? "planned", priority ?? "medium", target ?? "",
            Date(document, "createdAt") ?? at, Date(document, "completedAt"));
    }

    internal static BucketCategory? ReadCategory(string id, Document document, DateTimeOffset at)
    {
        if (Text(document, "label")?.Trim() is not { Length: > 0 } label || !OptionalText(document, "color", out var color)) return null;
        return new(id, label, ValidColor(color) ? color! : "#22c55e", Date(document, "createdAt") ?? at);
    }

    internal static bool ValidColor(string? color) => color is { Length: 7 } && color[0] == '#' && color.AsSpan(1).ToString().All(Uri.IsHexDigit);

    internal static string DefaultCategoryLabel(string id) => id switch
    {
        "travel" => "여행", "growth" => "성장", "career" => "커리어", "relationship" => "관계",
        "wealth" => "자산", "health" => "건강", "creative" => "창작", _ => "분류 없음"
    };

    private static string? Text(Document document, string field) =>
        document.Fields.TryGetValue(field, out var value) && value.ValueTypeCase == Value.ValueTypeOneofCase.StringValue ? value.StringValue : null;

    private static bool OptionalText(Document document, string field, out string? text)
    {
        text = Text(document, field);
        return text != null || !document.Fields.ContainsKey(field);
    }

    private static DateTimeOffset? Date(Document document, string field)
    {
        if (!document.Fields.TryGetValue(field, out var value)) return null;
        return value.ValueTypeCase switch
        {
            Value.ValueTypeOneofCase.TimestampValue => value.TimestampValue.ToDateTimeOffset(),
            Value.ValueTypeOneofCase.StringValue when DateTimeOffset.TryParse(value.StringValue, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal, out var parsed) => parsed,
            _ => null
        };
    }
}

internal sealed class BucketCache(string directory, string uid)
{
    internal sealed class State
    {
        public string Owner { get; set; } = "";
        public BucketSnapshot? Snapshot { get; set; }
    }

    private readonly WidgetSettingsFile<State> file = new(Path.Combine(directory, "bucket-native-v1", PublicWidgetView.AccountProfileName(uid) + ".json"));

    internal BucketSnapshot? Read() => file.ReadOrUpdate(Create, inspect: Check).Snapshot;

    internal void Write(BucketSnapshot? snapshot, Action checkSession)
    {
        checkSession();
        var write = false;
        file.ReadOrUpdate(Create, state =>
        {
            if (snapshot != null && state.Owner == uid && state.Snapshot?.ReadAt > snapshot.ReadAt) return;
            state.Owner = uid;
            state.Snapshot = snapshot;
            write = true;
        }, replaceInvalid: true, shouldWrite: () => { checkSession(); return write; });
    }

    private State Create() => new() { Owner = uid };

    private void Check(State state)
    {
        if (state.Owner != uid || state.Snapshot is { } snapshot && (snapshot.ReadAt == default ||
            snapshot.Items is null || snapshot.Categories is null ||
            snapshot.Items.Any(item => item is null || !TodoFirestore.ValidId(item.Id) || string.IsNullOrWhiteSpace(item.Title) ||
                item.Note == null || item.Category == null || item.TargetDate == null ||
                item.Status is not ("planned" or "progress" or "done") || item.Priority is not ("low" or "medium" or "high")) ||
            snapshot.Categories.Any(category => category is null || !TodoFirestore.ValidId(category.Id) ||
                string.IsNullOrWhiteSpace(category.Label) || !BucketFirestore.ValidColor(category.Color))))
            throw new InvalidDataException("Invalid bucket-list cache.");
    }
}
