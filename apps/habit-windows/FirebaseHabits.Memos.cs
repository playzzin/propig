using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;

namespace ProPig.Habits;

internal sealed partial class FirebaseHabits
{
    internal Action MemoSessionGuard(string uid)
    {
        var revision = sessionRevision;
        return () =>
        {
            if (Uid != uid || sessionRevision != revision)
                throw new OperationCanceledException("The memo account session changed.");
        };
    }

    internal MemoFirestore OpenMemoFirestore(string uid, Action checkAccount) =>
        new(Http, "https://firestore.googleapis.com", DatabasePath, uid, TokenAsync, checkAccount);
}

internal sealed class MemoFirestore(HttpClient http, string origin, string database, string uid,
    Func<CancellationToken, Task<string>> token, Action checkAccount)
{
    private string CollectionName => $"{database}/documents/users/{uid}/stickyNotes/";
    private string UserUrl => $"{origin}/v1/{database}/documents/users/{Uri.EscapeDataString(uid)}";
    private string CommitUrl => $"{origin}/v1/{database}/documents:commit";

    internal async Task<IReadOnlyDictionary<string, LocalMemo?>> ListAsync(CancellationToken cancel)
    {
        using var response = await RequestAsync(HttpMethod.Post, UserUrl + ":runQuery",
            new { structuredQuery = new { from = new[] { new { collectionId = "stickyNotes" } } } }, cancel);
        response.EnsureSuccessStatusCode();
        var results = await ReadAsync(response, cancel);
        var notes = new Dictionary<string, LocalMemo?>(StringComparer.Ordinal);
        foreach (var result in results.EnumerateArray())
        {
            if (!result.TryGetProperty("document", out var document)) continue;
            var id = ReadId(document);
            if (MemoWindowTarget.IsValidId(id)) notes.Add(id, ParseNote(document, id));
        }
        return notes;
    }

    internal sealed record Outcome(LocalMemo? Remote, bool Conflict, bool Deleted = false);

    internal async Task<Outcome> TryApplyAsync(LocalMemo desired, MemoFields? basis, CancellationToken cancel)
    {
        if (!MemoWindowTarget.IsValidId(desired.Id)) throw new InvalidDataException("Invalid memo address.");
        for (var retry = 0; retry < 3; retry++)
        {
            var remote = await ReadNoteAsync(desired.Id, cancel);
            var note = remote?.Note;
            var patch = new Dictionary<string, object>();
            var wanted = MemoFields.From(desired);
            if (remote == null)
            {
                if (basis != null || string.IsNullOrWhiteSpace(desired.Content)) return new(null, true, Deleted: true);
                AddCreationFields(patch, desired);
            }
            else
            {
                if (note == null) return new(null, true);
                var observed = MemoFields.From(note);
                if (basis == null) return !note.IsChecklist && observed == wanted ? new(note, false) : new(note, true);
                // Match the previous web journal's field-wise compare, including archive and checklist guards.
                bool Changed<T>(T before, T after, T current) where T : IEquatable<T> =>
                    !before.Equals(after) && !current.Equals(after);
                var content = Changed(basis.Content, wanted.Content, observed.Content);
                var color = Changed(basis.Color, wanted.Color, observed.Color);
                var pinned = Changed(basis.IsPinned, wanted.IsPinned, observed.IsPinned);
                var archived = Changed(basis.IsArchived, wanted.IsArchived, observed.IsArchived);
                if (content && basis.Content != observed.Content || color && basis.Color != observed.Color ||
                    pinned && (basis.IsPinned != observed.IsPinned || note.IsArchived) ||
                    archived && (basis.IsArchived != observed.IsArchived || observed.Content != basis.Content ||
                        note.IsChecklist && wanted.IsArchived) ||
                    (content || color) && (note.IsArchived || note.IsChecklist))
                    return new(note, true);
                if (content) patch.Add("content", new { stringValue = wanted.Content });
                if (color) patch.Add("color", new { stringValue = wanted.Color });
                if (pinned) patch.Add("isPinned", new { booleanValue = wanted.IsPinned });
                if (archived) patch.Add("isArchived", new { booleanValue = wanted.IsArchived });
                if (patch.Count == 0) return new(note, false);
                wanted = new(content ? wanted.Content : observed.Content, color ? wanted.Color : observed.Color,
                    pinned ? wanted.IsPinned : observed.IsPinned, archived ? wanted.IsArchived : observed.IsArchived);
            }

            var transforms = note == null ? new[] { "createdAt", "updatedAt" } : ["updatedAt"];
            var write = new
            {
                update = new { name = CollectionName + desired.Id, fields = patch },
                updateMask = new { fieldPaths = patch.Keys.ToArray() },
                updateTransforms = transforms.Select(fieldPath => new { fieldPath, setToServerValue = "REQUEST_TIME" }),
                currentDocument = remote == null ? (object)new { exists = false } : new { updateTime = remote.Version }
            };
            using var response = await RequestAsync(HttpMethod.Post, CommitUrl, new { writes = new[] { write } }, cancel);
            if (await VersionChangedAsync(response, cancel)) continue;
            response.EnsureSuccessStatusCode();
            var result = await ReadAsync(response, cancel);
            var time = ReadTimestamp(result.GetProperty("commitTime").GetString());
            var committed = wanted.ApplyTo(note ?? desired) with { UpdatedAt = time };
            return new(committed, false);
        }
        throw new HttpRequestException("The memo document changed while saving.");
    }

    private sealed record RemoteNote(LocalMemo? Note, string Version);

    private async Task<RemoteNote?> ReadNoteAsync(string id, CancellationToken cancel)
    {
        using var response = await RequestAsync(HttpMethod.Get, UserUrl + "/stickyNotes/" + Uri.EscapeDataString(id), null, cancel);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        var document = await ReadAsync(response, cancel);
        if (ReadId(document) != id || document.GetProperty("updateTime").GetString() is not { Length: > 0 } version)
            throw new InvalidDataException("Invalid memo document version.");
        return new(ParseNote(document, id), version);
    }

    private string ReadId(JsonElement document)
    {
        var name = document.GetProperty("name").GetString();
        if (name == null || !name.StartsWith(CollectionName, StringComparison.Ordinal))
            throw new InvalidDataException("Invalid memo document path.");
        return name[CollectionName.Length..];
    }

    private async Task<HttpResponseMessage> RequestAsync(HttpMethod method, string url, object? body, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        checkAccount();
        var bearer = await token(cancel);
        cancel.ThrowIfCancellationRequested();
        checkAccount();
        using var request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new("Bearer", bearer);
        if (body != null) request.Content = JsonContent.Create(body);
        var response = await http.SendAsync(request, cancel);
        try
        {
            cancel.ThrowIfCancellationRequested();
            checkAccount();
            return response;
        }
        catch { response.Dispose(); throw; }
    }

    private async Task<JsonElement> ReadAsync(HttpResponseMessage response, CancellationToken cancel)
    {
        var result = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: cancel);
        cancel.ThrowIfCancellationRequested();
        checkAccount();
        return result;
    }

    private async Task<bool> VersionChangedAsync(HttpResponseMessage response, CancellationToken cancel)
    {
        if (response.StatusCode == HttpStatusCode.Conflict || response.StatusCode == HttpStatusCode.NotFound) return true;
        if (response.StatusCode is not (HttpStatusCode.PreconditionFailed or HttpStatusCode.BadRequest)) return false;
        var body = await ReadAsync(response, cancel);
        return body.TryGetProperty("error", out var error) && error.TryGetProperty("status", out var status) &&
            status.GetString() == "FAILED_PRECONDITION";
    }

    private static LocalMemo? ParseNote(JsonElement document, string id)
    {
        var note = LocalMemo.New(id);
        if (!document.TryGetProperty("fields", out var wire)) return note;
        var fields = wire.EnumerateObject().ToDictionary(field => field.Name,
            field => JsonSerializer.SerializeToElement(DecodeValue(field.Value)));
        string? Text(string key) => fields.GetValueOrDefault(key) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;
        bool Flag(string key) => fields.GetValueOrDefault(key).ValueKind == JsonValueKind.True;
        var color = Text("color") ?? "sun";
        if (fields.TryGetValue("id", out var storedId) && (storedId.ValueKind != JsonValueKind.String || storedId.GetString() != id) ||
            fields.ContainsKey("content") && Text("content") == null || !NativeMemo.Colors.ContainsKey(color) ||
            fields.ContainsKey("color") && Text("color") == null ||
            fields.TryGetValue("memoType", out var type) && (type.ValueKind != JsonValueKind.String || type.GetString() is not ("text" or "checklist")) ||
            fields.TryGetValue("isPinned", out var pinned) && pinned.ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
            fields.TryGetValue("isArchived", out var archived) && archived.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) return null;
        var updated = fields.GetValueOrDefault("updatedAt");
        note = note with { Content = Text("content") ?? "", Color = color, IsPinned = Flag("isPinned"), IsArchived = Flag("isArchived"),
            UpdatedAt = updated.ValueKind == JsonValueKind.Number ? updated.GetDouble() : 0 };
        foreach (var key in new[] { "id", "content", "color", "isPinned", "isArchived", "updatedAt" }) fields.Remove(key);
        return note with { OtherFields = fields };
    }

    private static double ReadTimestamp(string? value) => DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture,
        DateTimeStyles.AssumeUniversal, out var parsed) ? parsed.ToUnixTimeMilliseconds() : 0;

    private static object? DecodeValue(JsonElement value)
    {
        var entry = value.EnumerateObject().Single();
        return entry.Name switch
        {
            "nullValue" => null,
            "booleanValue" => entry.Value.GetBoolean(),
            "integerValue" when long.TryParse(entry.Value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) => number,
            "doubleValue" when entry.Value.ValueKind == JsonValueKind.Number => entry.Value.GetDouble(),
            "timestampValue" => ReadTimestamp(entry.Value.GetString()),
            "arrayValue" => entry.Value.TryGetProperty("values", out var array) ? array.EnumerateArray().Select(DecodeValue).ToArray() : [],
            "mapValue" => entry.Value.TryGetProperty("fields", out var map)
                ? map.EnumerateObject().ToDictionary(field => field.Name, field => DecodeValue(field.Value)) : new Dictionary<string, object?>(),
            _ => entry.Value.Clone()
        };
    }

    private static void AddCreationFields(Dictionary<string, object> patch, LocalMemo note)
    {
        patch.Add("content", new { stringValue = note.Content });
        patch.Add("color", new { stringValue = note.Color });
        patch.Add("isPinned", new { booleanValue = note.IsPinned });
        patch.Add("isArchived", new { booleanValue = note.IsArchived });
        foreach (var (field, fallback) in new (string, double)[] { ("x", 120), ("y", 120), ("w", 280), ("h", 240), ("zIndex", 1) })
        {
            var value = note.OtherFields?.GetValueOrDefault(field);
            patch.Add(field, new { doubleValue = value is { ValueKind: JsonValueKind.Number } number ? number.GetDouble() : fallback });
        }
        if (note.OtherFields is not { } extras) return;
        foreach (var field in new[] { "tags", "memoType", "checklistItems", "priority", "reminderAt", "reminderAcknowledgedAt" })
            if (extras.TryGetValue(field, out var value)) patch.Add(field, EncodeField(value));
    }

    private static object EncodeField(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => new { stringValue = value.GetString() },
        JsonValueKind.Number => new { doubleValue = value.GetDouble() },
        JsonValueKind.True or JsonValueKind.False => new { booleanValue = value.GetBoolean() },
        JsonValueKind.Array => new { arrayValue = new { values = value.EnumerateArray().Select(EncodeField) } },
        JsonValueKind.Object => new { mapValue = new { fields = value.EnumerateObject().ToDictionary(field => field.Name, field => EncodeField(field.Value)) } },
        _ => new { nullValue = "NULL_VALUE" }
    };
}
