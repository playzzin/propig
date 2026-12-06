using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Google.Cloud.Firestore.V1;
using Grpc.Core;

namespace ProPig.Habits;

internal sealed partial class FirebaseHabits
{
    internal TodoFirestore OpenTodoFirestore(string uid, Action checkAccount) =>
        new(Http, services.Firestore, services.Database, uid,
            (rejected, cancel) => WidgetTokenAsync(rejected, checkAccount, cancel), checkAccount,
            writeBoundary: (bearer, cancel, expected) => ForAccount(uid, bearer, checkAccount, cancel, expected),
            checkCacheRemoval: cancel => CheckCacheRemovalAsync(uid, cancel));
}

internal sealed partial class TodoFirestore(HttpClient http, string origin, string database, string uid,
    Func<string?, CancellationToken, Task<string>> token, Action checkAccount, Func<HttpMessageHandler>? listenHandler = null,
    Func<string, CancellationToken, DateTimeOffset?, WindowsControlRest>? writeBoundary = null,
    Func<CancellationToken, Task>? checkCacheRemoval = null)
{
    internal const string Tasks = "todoListTasks";
    internal const string Categories = "todoListCategories";
    private const string Receipts = "todoWidgetSync";
    private string UserName => $"{database}/documents/users/{uid}";
    private string DocumentsUrl => $"{origin}/v1/{database}/documents";

    internal sealed record Outcome(string Result, TodoChange? Applied = null, DateTimeOffset? Time = null);
    internal sealed record Receipt(long Sequence, string? Result);
    internal Task CheckCacheRemovalAsync(CancellationToken cancel) => checkCacheRemoval?.Invoke(cancel) ?? Task.CompletedTask;
    private sealed record Remote(JsonElement Fields, string Version);

    internal static bool ValidId(string? id) => id is { Length: > 0 } && id is not ("." or "..") &&
        !id.Contains('/') && !(id.StartsWith("__", StringComparison.Ordinal) && id.EndsWith("__", StringComparison.Ordinal)) &&
        Encoding.UTF8.GetByteCount(id) <= 1500;

    private void Check(CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        checkAccount();
    }

    private async Task<T> WithTokenAsync<T>(Func<string, Task<T>> operation, CancellationToken cancel)
    {
        Check(cancel);
        var bearer = await token(null, cancel);
        Check(cancel);
        try { return await operation(bearer); }
        catch (Exception error) when (error is not FirebaseRefreshException && (error is HttpRequestException
            { StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden } or
            RpcException { StatusCode: StatusCode.Unauthenticated or StatusCode.PermissionDenied }))
        {
            Check(cancel);
            bearer = await token(bearer, cancel);
            Check(cancel);
            return await operation(bearer);
        }
    }

    internal Task<Outcome> ReplayAsync(string client, TodoOperation operation, CancellationToken cancel) =>
        WithTokenAsync(bearer => ReplayAsync(client, operation, bearer, cancel), cancel);

    internal Task<Receipt> ReadReceiptAsync(string client, CancellationToken cancel)
    {
        if (!ValidId(uid) || !ValidId(client)) throw new InvalidDataException("Invalid to-do receipt address.");
        return WithTokenAsync(async bearer =>
        {
            var remote = await GetAsync(Receipts, client, null, bearer, cancel);
            if (remote == null) return new Receipt(0, null);
            var receipt = ReadReceipt(remote);
            if (receipt.Sequence < 1 || receipt.Result is not ("applied" or "conflict"))
                throw new InvalidDataException("Could not verify the previous to-do receipt.");
            return receipt;
        }, cancel);
    }

    private static Receipt ReadReceipt(Remote? remote)
    {
        if (remote == null) return new(0, null);
        var sequence = Field(remote.Fields, "sequence");
        var number = Field(sequence, "integerValue") is { ValueKind: JsonValueKind.String } integer &&
            long.TryParse(integer.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value :
            Field(sequence, "doubleValue") is { ValueKind: JsonValueKind.Number } real && real.TryGetDouble(out var doubleValue) &&
            doubleValue is >= 0 and <= 9_007_199_254_740_991 && Math.Truncate(doubleValue) == doubleValue ? (long)doubleValue : 0;
        return new(number, Text(remote.Fields, "result"));
    }

    private async Task<Outcome> ReplayAsync(string client, TodoOperation operation, string bearer, CancellationToken cancel)
    {
        var change = operation.Change;
        var id = change.Category?.Id ?? change.Task?.Id;
        if (!ValidId(uid) || !ValidId(client) || !ValidId(id)) throw new InvalidDataException("Invalid to-do document address.");
        var collection = change.Type == "category" ? Categories : Tasks;
        var receipt = $"{UserName}/{Receipts}/{client}";
        var target = $"{UserName}/{collection}/{id}";
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var guarded = writeBoundary?.Invoke(bearer, cancel, operation.ResetGeneration);
            var begin = await CallAsync(DocumentsUrl + ":beginTransaction", new { }, bearer, cancel);
            var transaction = begin.GetProperty("transaction").GetString()!;
            var finished = false;
            try
            {
                if (guarded != null) await guarded.CheckReset(transaction);
                var last = await GetAsync(Receipts, client, transaction, bearer, cancel);
                var previous = ReadReceipt(last);
                if (previous.Sequence >= operation.Sequence)
                    return new(previous.Sequence == operation.Sequence && previous.Result == "conflict" ? "conflict" : "already-applied");

                var saved = await GetAsync(collection, id!, transaction, bearer, cancel);
                var current = change.Type == "completion" && saved != null ? ReadTask(id!, saved.Fields, redactNote: false) : null;
                var result = (change.Type == "completion" ? current?.Occurs(change.DateKey!) != true : saved != null)
                    ? "conflict" : "applied";
                var writes = new List<object>();
                TodoChange? applied = null;
                if (result == "applied" && change.Type != "completion")
                {
                    writes.Add(new
                    {
                        update = new { name = target, fields = CreateFields(change) },
                        currentDocument = new { exists = false }, updateTransforms = ServerTime()
                    });
                    applied = change;
                }
                else if (result == "applied" && current != null)
                {
                    if (current.CompletedDates.Contains(change.DateKey) != change.Completed)
                    {
                        var dates = new { values = new[] { String(change.DateKey!) } };
                        writes.Add(new
                        {
                            update = new { name = target }, updateMask = new { fieldPaths = Array.Empty<string>() },
                            currentDocument = new { updateTime = saved!.Version },
                            updateTransforms = new object[]
                            {
                                change.Completed ? new { fieldPath = "completedDates", appendMissingElements = dates } :
                                    (object)new { fieldPath = "completedDates", removeAllFromArray = dates },
                                ServerTime()[0]
                            }
                        });
                    }
                    applied = TodoChange.Create(current.SetCompleted(change.DateKey!, change.Completed) with { Note = "" });
                }
                writes.Add(new
                {
                    update = new { name = receipt, fields = new { sequence = Integer(operation.Sequence), result = String(result) } },
                    currentDocument = last == null ? (object)new { exists = false } : new { updateTime = last.Version },
                    updateTransforms = ServerTime()
                });
                var body = JsonSerializer.SerializeToNode(new { transaction, writes })!.AsObject();
                guarded?.StampGeuttunWrites(body["writes"]!.AsArray());
                var committed = await CallAsync(DocumentsUrl + ":commit", body, bearer, cancel);
                finished = true;
                var time = DateTimeOffset.Parse(committed.GetProperty("commitTime").GetString()!, CultureInfo.InvariantCulture);
                return new(result, applied, time);
            }
            catch (HttpRequestException denied) when (denied.StatusCode == HttpStatusCode.Forbidden)
            {
                guarded?.WriteDenied();
                throw;
            }
            catch (HttpRequestException error) when (attempt < 2 && error.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.PreconditionFailed) { }
            finally
            {
                if (!finished && guarded != null) await guarded.TryRollback(transaction);
                else if (!finished && !cancel.IsCancellationRequested)
                {
                    try { await CallAsync(DocumentsUrl + ":rollback", new { transaction }, bearer, cancel); }
                    catch (Exception error) when (error is HttpRequestException or OperationCanceledException or JsonException or IOException) { }
                }
            }
        }
        throw new HttpRequestException("The to-do document changed while saving.");
    }

    private async Task<Remote?> GetAsync(string collection, string id, string? transaction, string bearer, CancellationToken cancel)
    {
        var name = $"{UserName}/{collection}/{id}";
        var documents = new[] { name };
        var result = await CallAsync(DocumentsUrl + ":batchGet", transaction == null ? new { documents } : (object)new { documents, transaction }, bearer, cancel);
        var row = result.EnumerateArray().Single();
        if (row.TryGetProperty("missing", out var missing) && missing.GetString() == name) return null;
        if (!row.TryGetProperty("found", out var doc) || doc.GetProperty("name").GetString() != name)
            throw new InvalidDataException("Unexpected to-do document address.");
        return new(doc.TryGetProperty("fields", out var fields) ? fields : default, doc.GetProperty("updateTime").GetString()!);
    }

    private async Task<JsonElement> CallAsync(string url, object body, string bearer, CancellationToken cancel)
    {
        Check(cancel);
        using var request = new HttpRequestMessage(HttpMethod.Post, url);
        request.Headers.Authorization = new("Bearer", bearer);
        request.Content = JsonContent.Create(body);
        using var response = await http.SendAsync(request, cancel);
        Check(cancel);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: cancel);
        Check(cancel);
        return result;
    }

    private static Dictionary<string, object> CreateFields(TodoChange change)
    {
        object createdAt(string stamp) => new { timestampValue = DateTimeOffset.Parse(stamp, CultureInfo.InvariantCulture).UtcDateTime.ToString("O") };
        if (change.Category is { } category)
            return new() { ["label"] = String(category.Label), ["color"] = String(category.Color), ["createdAt"] = createdAt(category.CreatedAt) };
        var task = change.Task!;
        return new()
        {
            ["title"] = String(task.Title), ["note"] = String(task.Note), ["categoryId"] = String(task.CategoryId),
            ["startDate"] = String(task.StartDate), ["time"] = String(task.Time), ["createdAt"] = createdAt(task.CreatedAt),
            ["completedDates"] = ArrayField(task.CompletedDates.Select(String)),
            ["recurrence"] = new { mapValue = new { fields = new
            {
                mode = String(task.Recurrence.Mode), dates = ArrayField(task.Recurrence.Dates.Select(String)),
                weekdays = ArrayField(task.Recurrence.Weekdays.Select(day => Integer(day))),
                monthDays = ArrayField(task.Recurrence.MonthDays.Select(day => Integer(day)))
            } } }
        };
    }

    private static object String(string value) => new { stringValue = value };
    private static object Integer(long value) => new { integerValue = value.ToString(CultureInfo.InvariantCulture) };
    private static object ArrayField(IEnumerable<object> values) => new { arrayValue = new { values } };
    private static object[] ServerTime() => [new { fieldPath = "updatedAt", setToServerValue = "REQUEST_TIME" }];
    private static JsonElement Field(JsonElement fields, string key) => fields.ValueKind == JsonValueKind.Object &&
        fields.TryGetProperty(key, out var value) ? value : default;
    private static string? Text(JsonElement fields, string key) => Field(Field(fields, key), "stringValue") is { ValueKind: JsonValueKind.String } value
        ? value.GetString() : null;
    private static IEnumerable<JsonElement> Elements(JsonElement fields, string key) =>
        Field(Field(Field(fields, key), "arrayValue"), "values") is { ValueKind: JsonValueKind.Array } list ? list.EnumerateArray() : [];

    private static string Stamp(JsonElement fields, string key)
    {
        var stamp = Field(Field(fields, key), "timestampValue");
        if (stamp.ValueKind == JsonValueKind.String) return stamp.GetString()!;
        return DateTimeOffset.TryParse(Text(fields, key), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed)
            ? parsed.ToUniversalTime().ToString("O") : "1970-01-01T00:00:00Z";
    }

    private static QuickTodo? ReadTask(string id, JsonElement fields, bool redactNote = true)
    {
        var title = Text(fields, "title")?.Trim();
        var start = Text(fields, "startDate");
        if (string.IsNullOrEmpty(title) || start == null) return null;
        var recurrence = Field(Field(Field(fields, "recurrence"), "mapValue"), "fields");
        var mode = Text(recurrence, "mode") ?? "once";
        if (mode is not ("unscheduled" or "once" or "daily" or "weekly" or "monthly" or "dates")) return null;
        string[] Dates(JsonElement map, string key, bool allowAnytime = false) => Elements(map, key)
            .Select(item => item.ValueKind == JsonValueKind.Object && item.TryGetProperty("stringValue", out var date) ? date.GetString() : null)
            .OfType<string>().Where(date => allowAnytime && date == QuickTodo.Anytime || date.Length == 10 && date[4] == '-' && date[7] == '-')
            .Distinct().Order(StringComparer.Ordinal).ToArray();
        int[] Numbers(string key, int min, int max) => Elements(recurrence, key)
            .Select(item => Field(item, "integerValue") is { ValueKind: JsonValueKind.String } integer && int.TryParse(integer.GetString(), out var value)
                ? value : Field(item, "doubleValue") is { ValueKind: JsonValueKind.Number } real && real.TryGetInt32(out var number) ? number : -1)
            .Where(number => number >= min && number <= max).Distinct().Order().ToArray();
        return new(id, title, redactNote ? "" : Text(fields, "note") ?? "", Text(fields, "categoryId")?.Trim() ?? "", start,
            Text(fields, "time")?.Trim() ?? "", new(mode, Numbers("weekdays", 0, 6), Numbers("monthDays", 1, 31), Dates(recurrence, "dates")),
            Dates(fields, "completedDates", true), Stamp(fields, "createdAt"), Stamp(fields, "updatedAt"));
    }

    private static QuickTodoCategory? ReadCategory(string id, JsonElement fields)
    {
        var label = Text(fields, "label")?.Trim();
        var color = Text(fields, "color");
        return string.IsNullOrEmpty(label) ? null : new(id, label,
            color is { Length: 7 } && color[0] == '#' && color.Skip(1).All(Uri.IsHexDigit) ? color : "#4ade80",
            Stamp(fields, "createdAt"), Stamp(fields, "updatedAt"));
    }
}
