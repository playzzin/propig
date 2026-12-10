using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ProPig.Habits;

internal sealed partial class FirebaseHabits
{
    internal int DeviceSessionGeneration => sessionRevision;

    internal async Task RunWindowsControls(string uid, Action guard, Func<WindowsControlRest, Task> run, CancellationToken cancel)
    {
        guard();
        var expected = ResetGeneration(uid);
        var bearer = await WidgetTokenAsync(null, guard, cancel);
        try
        {
            var rest = ForAccount(uid, bearer, guard, cancel, expected);
            await rest.CheckReset();
            await run(rest);
        }
        catch (HttpRequestException error) when (error.StatusCode == HttpStatusCode.Unauthorized)
        {
            bearer = await WidgetTokenAsync(bearer, guard, cancel);
            var rest = ForAccount(uid, bearer, guard, cancel, expected);
            await rest.CheckReset();
            await run(rest);
        }
    }

    private WindowsControlRest ForAccount(string uid, string bearer, Action guard, CancellationToken cancel,
        DateTimeOffset? expected) => new(Http, services.Firestore, services.Database, bearer, guard, cancel,
            new(uid, expected, ResetWriteGuard(uid), observed => ObserveReset(uid, observed), () => CheckAfterDeniedWrite(uid)));
}

internal sealed record AccountWriteBoundary(string Uid, DateTimeOffset? Expected, Action<DateTimeOffset?> CheckLocal,
    Action<DateTimeOffset?> Observed, Action Denied);

internal sealed record ControlDocument(string Id, string Path, string UpdateTime, JsonObject Fields)
{
    internal string? Text(string key) => WindowsControlRest.GetText(Fields[key]);
    internal long Number(string key) => WindowsControlRest.GetLong(Fields[key]) ?? 0;
}

internal sealed class WindowsControlRest(HttpClient http, string origin, string database, string bearer,
    Action guard, CancellationToken cancel, AccountWriteBoundary? boundary = null)
{
    internal void CheckSession()
    {
        cancel.ThrowIfCancellationRequested();
        guard();
    }

    internal DateTimeOffset ServerNow { get; private set; } = DateTimeOffset.UtcNow;
    private string Documents => database + "/documents";
    internal string User(string uid) => Documents + "/users/" + Uri.EscapeDataString(uid);

    internal async Task<ControlDocument?> Read(string path, string? transaction = null)
    {
        if (transaction != null) return (await ReadMany([path], transaction)).GetValueOrDefault(path);
        var response = await Send(HttpMethod.Get, path, missing: true);
        return response == null ? null : Document(response);
    }

    internal async Task<IReadOnlyDictionary<string, ControlDocument>> ReadMany(string[] paths, string transaction)
    {
        if (paths.Length == 0) return new Dictionary<string, ControlDocument>();
        var result = await Exchange(HttpMethod.Post, Documents + ":batchGet", new JsonObject
        {
            ["documents"] = Strings(paths), ["transaction"] = transaction,
        });
        var rows = result?.AsArray() ?? throw new InvalidDataException("Missing Firestore document results.");
        ObserveReadTime(rows);
        return rows.Select(row => row?["found"]).OfType<JsonObject>().Select(Document).ToDictionary(row => row.Path);
    }

    internal async Task<IReadOnlyList<ControlDocument>> List(string path)
    {
        var result = new List<ControlDocument>();
        string? page = null;
        do
        {
            var url = path + "?pageSize=100" + (page == null ? "" : "&pageToken=" + Uri.EscapeDataString(page));
            var response = await Send(HttpMethod.Get, url);
            if (response?["documents"] is JsonArray docs)
                result.AddRange(docs.Select(row => Document(row!.AsObject())));
            page = (string?)response?["nextPageToken"];
            if (result.Count > 460) throw new InvalidDataException("Too many device documents.");
        } while (!string.IsNullOrEmpty(page));
        return result;
    }

    internal async Task<IReadOnlyList<ControlDocument>> OpenRequests(string device)
    {
        var query = new JsonObject
        {
            ["structuredQuery"] = new JsonObject
            {
                ["from"] = new JsonArray(new JsonObject { ["collectionId"] = "changeRequests" }),
                ["where"] = new JsonObject
                {
                    ["fieldFilter"] = new JsonObject
                    {
                        ["field"] = new JsonObject { ["fieldPath"] = "status" },
                        ["op"] = "IN",
                        ["value"] = Encode(new JsonArray("pending", "applying")),
                    },
                },
                ["limit"] = 100,
            },
        };
        var response = await Exchange(HttpMethod.Post, device + ":runQuery", query);
        var rows = response?.AsArray() ?? throw new InvalidDataException("Missing request query.");
        ObserveReadTime(rows);
        return rows.Select(row => row?["document"]).OfType<JsonObject>().Select(Document).ToArray();
    }

    internal async Task<string> Begin()
    {
        var response = await Send(HttpMethod.Post, Documents + ":beginTransaction", new JsonObject());
        return GetText(response?["transaction"]) ?? throw new InvalidDataException("Missing Firestore transaction.");
    }

    internal async Task Rollback(string transaction)
    {
        // Roll back the captured transaction even after its owner changes. This only releases its server locks.
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{origin}/v1/{Documents}:rollback");
        request.Headers.Authorization = new("Bearer", bearer);
        request.Content = new StringContent(new JsonObject { ["transaction"] = transaction }.ToJsonString(),
            Encoding.UTF8, "application/json");
        using var response = await http.SendAsync(request, limit.Token);
        response.EnsureSuccessStatusCode();
    }

    internal Task Commit(IEnumerable<JsonObject> writes, string? transaction = null) =>
        CommitBody(new JsonObject { ["writes"] = new JsonArray(writes.Cast<JsonNode>().ToArray()) }, transaction);

    internal async Task<DateTimeOffset?> ReadReset(string uid, string? transaction = null)
    {
        var path = $"{Documents}/users/{uid}/accountState/geuttunReset";
        if (transaction == null) return FirebaseHabits.ParseReset(await Read(User(uid) + "/accountState/geuttunReset"));
        var rows = (await Exchange(HttpMethod.Post, Documents + ":batchGet", new JsonObject
        {
            ["documents"] = Strings([path]), ["transaction"] = transaction,
        }))?.AsArray();
        if (rows is not { Count: 1 }) throw new InvalidDataException("Missing account reset result.");
        var row = rows[0];
        if (GetText(row?["missing"]) == path) return null;
        if (row?["found"] is JsonObject doc && GetText(doc["name"]) == path)
            return FirebaseHabits.ParseReset(Document(doc));
        throw new InvalidDataException("Unexpected account reset result.");
    }

    internal async Task CheckReset(string? transaction = null)
    {
        if (boundary == null) return;
        var observed = await ReadReset(boundary.Uid, transaction);
        CheckSession();
        boundary.Observed(observed);
        if (observed is { } reset && (boundary.Expected == null || reset > boundary.Expected))
            throw new GeuttunResetException(reset);
        if (observed == null && boundary.Expected != null)
            throw new InvalidDataException("The previously observed account reset marker is missing.");
        boundary.CheckLocal(boundary.Expected);
    }

    internal async Task<JsonObject?> CommitBody(JsonObject payload, string? transaction = null)
    {
        var ownsTransaction = transaction == null && boundary != null;
        if (ownsTransaction) transaction = await Begin();
        var committed = false;
        try
        {
            if (transaction != null)
            {
                await CheckReset(transaction);
                payload["transaction"] = transaction;
            }
            StampGeuttunWrites(payload["writes"]!.AsArray());
            var result = await Send(HttpMethod.Post, Documents + ":commit", payload);
            committed = true;
            return result;
        }
        finally
        {
            if (ownsTransaction && !committed) await TryRollback(transaction!);
        }
    }

    internal void StampGeuttunWrites(JsonArray writes)
    {
        if (boundary == null) return;
        const string generationField = "geuttunGen";
        var user = $"{Documents}/users/{boundary.Uid}";
        var prefix = user + "/";
        // The marker authorizes the write. The queued edit supplies the generation.
        var generation = boundary.Expected?.ToUnixTimeMilliseconds() ?? 0;
        foreach (var write in writes.OfType<JsonObject>())
        {
            if (write["update"] is not JsonObject update || GetText(update["name"]) is not { } name) continue;
            if (name == user)
            {
                // users/{uid} itself: only a masked write of one of its 그뚠 fields (geuttunUserFields in firestore.rules).
                if (write["updateMask"]?["fieldPaths"] is not JsonArray fieldPaths ||
                    !fieldPaths.Any(field => GetText(field) is "memoCategoryNames" or "stickyNotesTagColors")) continue;
            }
            else
            {
                if (!name.StartsWith(prefix, StringComparison.Ordinal)) continue;
                var path = name[prefix.Length..].Split('/');
                if (path.Length != 2 || path[0] is not ("todoListTasks" or "todoListCategories" or "todoWidgetSync" or
                    "stickyNotes" or "habitTracker" or "pcWidgetDevices" or "pcWidgetSettings")) continue;
            }

            var fields = (update["fields"] ??= new JsonObject()).AsObject();
            fields[generationField] = Encode(JsonValue.Create(generation));
            if (write["updateMask"]?["fieldPaths"] is JsonArray mask) mask.Add(generationField);
            var transforms = (write["updateTransforms"] ??= new JsonArray()).AsArray();
            transforms.Add(new JsonObject { ["fieldPath"] = "geuttunGenAt", ["setToServerValue"] = "REQUEST_TIME" });
        }
    }

    internal void WriteDenied() => boundary?.Denied();

    internal async Task TryRollback(string transaction)
    {
        try { await Rollback(transaction); }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException or IOException or JsonException) { }
    }

    internal static JsonObject Write(string path, JsonObject fields, ControlDocument? previous, string[] clocks,
        string[]? mask = null) => WriteDocument(path, EncodeFields(fields), previous, clocks, mask);

    private static JsonObject WriteDocument(string path, JsonObject fields, ControlDocument? previous, string[] clocks, string[]? mask)
    {
        var write = new JsonObject
        {
            ["update"] = new JsonObject { ["name"] = path, ["fields"] = fields },
            ["currentDocument"] = Condition(previous),
        };
        if (mask != null) write["updateMask"] = new JsonObject { ["fieldPaths"] = Strings(mask) };
        if (clocks.Length != 0)
            write["updateTransforms"] = new JsonArray(clocks.Select(field => (JsonNode)new JsonObject
            {
                ["fieldPath"] = field, ["setToServerValue"] = "REQUEST_TIME",
            }).ToArray());
        return write;
    }

    internal static JsonObject Delete(ControlDocument previous) =>
        new() { ["delete"] = previous.Path, ["currentDocument"] = Condition(previous) };

    internal static JsonArray Strings(IEnumerable<string> values) =>
        new(values.Select(value => (JsonNode?)JsonValue.Create(value)).ToArray());

    private void ObserveReadTime(JsonArray rows)
    {
        foreach (var row in rows)
            if (DateTimeOffset.TryParse(GetText(row?["readTime"]), CultureInfo.InvariantCulture, out var time))
                ServerNow = time;
    }

    private static JsonObject Condition(ControlDocument? previous) => previous == null
        ? new JsonObject { ["exists"] = false } : new JsonObject { ["updateTime"] = previous.UpdateTime };

    private async Task<JsonObject?> Send(HttpMethod method, string path, JsonObject? body = null, bool missing = false) =>
        (await Exchange(method, path, body, missing))?.AsObject();

    private async Task<JsonNode?> Exchange(HttpMethod method, string path, JsonObject? body = null, bool missing = false)
    {
        CheckSession();
        using var request = new HttpRequestMessage(method, $"{origin}/v1/{path}");
        request.Headers.Authorization = new("Bearer", bearer);
        if (body != null) request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        using var response = await http.SendAsync(request, cancel);
        CheckSession();
        if (response.Headers.Date is { } time) ServerNow = time;
        if (missing && response.StatusCode == HttpStatusCode.NotFound) return null;
        var text = await response.Content.ReadAsStringAsync(cancel);
        CheckSession();
        if (!response.IsSuccessStatusCode)
        {
            if (path == Documents + ":commit" && response.StatusCode == HttpStatusCode.Forbidden) WriteDenied();
            var code = JsonNode.Parse(text)?["error"]?["status"]?.GetValue<string>();
            throw new ControlRequestException(response.StatusCode, code);
        }
        return text.Length == 0 ? null : JsonNode.Parse(text);
    }

    private static ControlDocument Document(JsonObject document)
    {
        var name = (string?)document["name"] ?? throw new InvalidDataException("Missing document name.");
        var time = (string?)document["updateTime"] ?? throw new InvalidDataException("Missing document version.");
        return new(name[(name.LastIndexOf('/') + 1)..], name, time,
            DecodeFields(document["fields"] as JsonObject ?? new()));
    }

    internal static string? GetText(JsonNode? value) =>
        value is JsonValue node && node.TryGetValue<string>(out var text) ? text : null;

    internal static long? GetLong(JsonNode? value) =>
        value is JsonValue && long.TryParse(value.ToJsonString(), CultureInfo.InvariantCulture, out var number) ? number : null;

    private static JsonObject EncodeFields(JsonObject data) =>
        new(data.Select(field => KeyValuePair.Create<string, JsonNode?>(field.Key, Encode(field.Value))));

    private static JsonObject DecodeFields(JsonObject data) =>
        new(data.Select(field => KeyValuePair.Create(field.Key, Decode(field.Value!.AsObject()))));

    internal static JsonObject Encode(JsonNode? node) => node?.GetValueKind() switch
    {
        null => new() { ["nullValue"] = null },
        JsonValueKind.Object => new() { ["mapValue"] = new JsonObject { ["fields"] = EncodeFields(node.AsObject()) } },
        JsonValueKind.Array => new() { ["arrayValue"] = new JsonObject { ["values"] = new JsonArray(node.AsArray().Select(value => (JsonNode)Encode(value)).ToArray()) } },
        JsonValueKind.String => new() { ["stringValue"] = node.DeepClone() },
        JsonValueKind.True or JsonValueKind.False => new() { ["booleanValue"] = node.DeepClone() },
        JsonValueKind.Number when GetLong(node) is long number => new() { ["integerValue"] = number.ToString(CultureInfo.InvariantCulture) },
        JsonValueKind.Number => new() { ["doubleValue"] = node.DeepClone() },
        _ => throw new InvalidDataException("Unsupported Firestore value."),
    };

    private static JsonNode? Decode(JsonObject value)
    {
        if (value.ContainsKey("nullValue")) return null;
        if (value["mapValue"] is JsonObject map) return DecodeFields(map["fields"] as JsonObject ?? new());
        if (value["arrayValue"] is JsonObject list)
            return new JsonArray((list["values"] as JsonArray ?? []).Select(row => Decode(row!.AsObject())).ToArray());
        if (value["integerValue"] is JsonValue integer && long.TryParse((string?)integer, CultureInfo.InvariantCulture, out var number))
            return JsonValue.Create(number);
        return (value["stringValue"] ?? value["booleanValue"] ?? value["doubleValue"] ?? value["timestampValue"])?.DeepClone();
    }
}

internal sealed class ControlRequestException(HttpStatusCode status, string? code) : HttpRequestException(code ?? status.ToString(), null, status)
{
    internal bool IsVersionRace => status is HttpStatusCode.Conflict or HttpStatusCode.PreconditionFailed
        || code is "ABORTED" or "FAILED_PRECONDITION";
    internal bool MayBeRace => status is HttpStatusCode.Conflict or HttpStatusCode.Forbidden or HttpStatusCode.NotFound
        || code is "ABORTED" or "FAILED_PRECONDITION";
}
