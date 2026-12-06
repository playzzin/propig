using System.Buffers.Text;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ProPig.Habits;

internal sealed record Habit(string Id, string Name, string Category, uint Color, int Position, bool Checked);
internal sealed record Session(string Uid, string RefreshToken, string? LastIdToken = null, DateTimeOffset Expires = default);
internal sealed class FirebaseRefreshException(HttpStatusCode status, bool requiresSignIn, string reason = "")
    : HttpRequestException("Firebase session refresh was rejected.", null, status)
{
    internal bool RequiresSignIn { get; } = requiresSignIn;
    internal string Reason { get; } = reason;
}

internal sealed partial class FirebaseHabits(string dataDirectory,
    Func<string, CancellationToken, Task<HttpResponseMessage>>? refreshResponse = null,
    FirebaseEndpoints? endpoints = null, HttpClient? transport = null)
{
    private const string Project = "propig-63524";
    internal const string WebOrigin = "https://propig-63524.web.app";
    private const string FunctionOrigin = "https://asia-northeast3-propig-63524.cloudfunctions.net";
    private static readonly HttpClient DefaultHttp = new() { Timeout = TimeSpan.FromSeconds(15) };
    private HttpClient Http => transport ?? DefaultHttp;
    internal static readonly string AppDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ProPig", "Habits");
    internal string DataDirectory => dataDirectory;
    private readonly string sessionPath = Path.Combine(dataDirectory, "session.bin");
    private readonly SemaphoreSlim tokenRefresh = new(1, 1);
    private string? apiKey;
    private Session? session;
    private string? idToken;
    private DateTimeOffset expires;
    private int sessionRevision;

    internal string? Uid => session?.Uid;
    internal static DateOnly Today => DateOnly.FromDateTime(DateTime.Now);

    internal async Task ConnectAsync(CancellationToken cancel)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        deadline.CancelAfter(TimeSpan.FromMinutes(4));
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var state = UrlSafe(RandomNumberGenerator.GetBytes(32));
        var verifier = UrlSafe(RandomNumberGenerator.GetBytes(32));
        var challenge = UrlSafe(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        Process.Start(new ProcessStartInfo(
            $"{WebOrigin}/habit-tracker/connect?port={port}&state={state}&challenge={challenge}")
        { UseShellExecute = true });

        var code = await ReceiveCode(listener, port, state, deadline.Token);
        var exchange = await Post($"{FunctionOrigin}/redeemHabitDesktopLogin",
            new { data = new { code, verifier } }, deadline.Token);
        var customToken = exchange.GetProperty("result").GetProperty("customToken").GetString();
        var key = await KeyAsync(deadline.Token);
        var result = await Post($"https://identitytoolkit.googleapis.com/v1/accounts:signInWithCustomToken?key={Uri.EscapeDataString(key)}",
            new { token = customToken, returnSecureToken = true }, deadline.Token);
        Store(result, fromRefresh: false);
    }

    internal async Task<bool> RestoreAsync(Action? localSessionAvailable = null)
    {
        if (!File.Exists(sessionPath)) return false;
        try
        {
            var bytes = ProtectedData.Unprotect(await File.ReadAllBytesAsync(sessionPath), null, DataProtectionScope.CurrentUser);
            session = JsonSerializer.Deserialize<Session>(bytes);
            sessionRevision++;
            idToken = session?.LastIdToken;
            expires = session?.Expires ?? default;
            CryptographicOperations.ZeroMemory(bytes);
        }
        catch (Exception failure) when (failure is CryptographicException or JsonException or IOException)
        {
            SignOut();
            return false;
        }
        if (session is null) return false;
        Deletion.Track(session.Uid);
        if (Deletion.Read(session.Uid).DeletedAt != null)
        {
            SignOut();
            return false;
        }
        localSessionAvailable?.Invoke();
        try
        {
            await WidgetTokenAsync(idToken, null, default);
            return true;
        }
        catch (FirebaseRefreshException failure) when (failure.RequiresSignIn)
        {
            return false;
        }
    }

    internal void SignOut()
    {
        if (session is { } old)
        {
            deletionLocks.TryRemove(old.Uid, out _);
            pendingDeletionChecks.TryRemove(old.Uid, out _);
        }
        sessionRevision++;
        session = null;
        idToken = null;
        expires = default;
        File.Delete(sessionPath);
    }

    internal async Task<string> CreateWorkspaceSessionAsync(string expectedUid, CancellationToken cancel)
    {
        if (Uid != expectedUid) throw new InvalidOperationException("Account changed.");
        var revision = sessionRevision;
        var bearer = await TokenAsync(cancel);
        if (revision != sessionRevision) throw new InvalidOperationException("Account changed.");
        var response = await Post($"{FunctionOrigin}/createHabitDesktopWorkspaceSession",
            new { data = new { } }, cancel, bearer);
        cancel.ThrowIfCancellationRequested();
        if (revision != sessionRevision || Uid != expectedUid) throw new InvalidOperationException("Account changed.");
        if (response.ValueKind != JsonValueKind.Object || !response.TryGetProperty("result", out var result) ||
            result.ValueKind != JsonValueKind.Object || !result.TryGetProperty("customToken", out var value) ||
            value.ValueKind != JsonValueKind.String || value.GetString() is not { Length: > 0 } customToken)
            throw new InvalidDataException("The workspace session is unavailable.");
        return customToken;
    }

    internal async Task<IReadOnlyDictionary<DateOnly, IReadOnlyList<Habit>>> LoadAsync(IEnumerable<DateOnly> dates) =>
        (await LoadSnapshot(dates)).Rows;

    internal async Task<(IReadOnlyDictionary<DateOnly, IReadOnlyList<Habit>> Rows, string? Revision)> LoadSnapshot(IEnumerable<DateOnly> dates)
    {
        var uid = Uid ?? throw new InvalidOperationException("Sign in first.");
        var guard = MemoSessionGuard(uid);
        var token = await WidgetTokenAsync(null, guard, default);
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{services.Firestore}/v1/{WorkspacePath(uid)}");
        request.Headers.Authorization = new("Bearer", token);
        using var response = await Http.SendAsync(request);
        guard();
        if (response.StatusCode == HttpStatusCode.NotFound)
            return (dates.Distinct().ToDictionary(day => day, _ => (IReadOnlyList<Habit>)Array.Empty<Habit>()), null);
        response.EnsureSuccessStatusCode();
        using var data = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        guard();
        var fields = data.RootElement.GetProperty("fields");
        return (dates.Distinct().ToDictionary(day => day, day => ReadHabits(fields, DateKey(day))), data.RootElement.GetProperty("updateTime").GetString());
    }

    internal static IReadOnlyList<Habit> ReadHabits(JsonElement fields, string date)
    {
        const uint defaultColor = 0x42D392;
        var categories = OrderedEntries(fields, "categories")
            .Where(entry => !string.IsNullOrWhiteSpace(StringField(entry, "id")) &&
                !string.IsNullOrWhiteSpace(StringField(entry, "name")))
            .Select((entry, index) =>
            {
                var color = StringField(entry, "color");
                var rgb = color is { Length: 7 } && color[0] == '#' &&
                    uint.TryParse(color.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var parsed)
                    ? parsed : defaultColor;
                return (Id: StringField(entry, "id"), Label: $"{index + 1}. {StringField(entry, "name")}", Color: rgb, Index: index);
            })
            .ToLookup(category => category.Id);
        var groups = OrderedEntries(fields, "habits")
            .Where(entry => !string.IsNullOrWhiteSpace(StringField(entry, "id")) &&
                !string.IsNullOrWhiteSpace(StringField(entry, "name")) && !string.IsNullOrEmpty(StringField(entry, "mode")))
            .GroupBy(entry => StringField(entry, "categoryId"))
            .OrderBy(group => categories.Contains(group.Key) ? categories[group.Key].First().Index : int.MaxValue);
        TryMapField(fields, "records", out var records);
        TryMapField(records, date, out var day);

        var habits = new List<Habit>();
        foreach (var group in groups)
        {
            var category = categories[group.Key].FirstOrDefault();
            var position = 0;
            foreach (var entry in group)
            {
                position++;
                if (StringField(entry, "mode") != "check") continue;
                var id = StringField(entry, "id")!;
                var isChecked = TryMapField(day, id, out var record) && record.TryGetProperty("checked", out var field) &&
                    field.TryGetProperty("booleanValue", out var value) && value.ValueKind == JsonValueKind.True;
                habits.Add(new Habit(id, StringField(entry, "name")!, category.Label ?? "카테고리 없음",
                    category.Label == null ? defaultColor : category.Color, position, isChecked));
            }
        }
        return habits;
    }

    internal async Task SaveCheckAsync(string expectedUid, DateOnly day, Habit item, bool value, string? revision = null,
        DateTimeOffset? resetGeneration = null)
    {
        if (day > Today) throw new InvalidOperationException("Invalid habit day.");
        var guard = MemoSessionGuard(expectedUid);
        var token = await WidgetTokenAsync(null, guard, default);
        var date = DateKey(day);
        var path = $"records.{Field(date)}.{Field(item.Id)}";
        var write = new
        {
            update = new
            {
                name = WorkspacePath(expectedUid),
                fields = new
                {
                    records = Map(new Dictionary<string, object>
                    {
                        [date] = Map(new Dictionary<string, object>
                        {
                            [item.Id] = Map(new Dictionary<string, object>
                            {
                                ["checked"] = new { booleanValue = value },
                                ["updatedAt"] = new { stringValue = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture) }
                            })
                        })
                    })
                }
            },
            updateMask = new { fieldPaths = new[] { path + ".checked", path + ".updatedAt" } },
            currentDocument = revision == null ? (object)new { exists = true } : new { updateTime = revision }
        };
        var rest = ForAccount(expectedUid, token, guard, default, resetGeneration);
        await rest.Commit([JsonSerializer.SerializeToNode(write)!.AsObject()]);
    }

    private static string DateKey(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static object Map(Dictionary<string, object> fields) => new { mapValue = new { fields } };

    internal async Task WritePcSnapshotAsync(string account, Guid device, PcSnapshot? sample, CancellationToken cancel)
    {
        var guard = MemoSessionGuard(account);
        var generation = ResetGeneration(account);
        var bearer = await WidgetTokenAsync(null, guard, cancel);
        var rest = ForAccount(account, bearer, guard, cancel, generation);
        var name = $"{services.Database}/documents/users/{account}/pcWidgetDevices/{device:N}";
        var write = sample == null ? new JsonObject { ["delete"] = name } :
            new JsonObject { ["update"] = new JsonObject { ["name"] = name, ["fields"] = new JsonObject
            {
                ["sampledAt"] = WindowsControlRest.Encode(JsonValue.Create(sample.SampledAt)),
                ["sample"] = WindowsControlRest.Encode(JsonValue.Create(JsonSerializer.Serialize(sample, PcWidgetSampler.Json)))
            } } };
        await rest.Commit([write]);
    }

    private static bool TryMapField(JsonElement fields, string key, out JsonElement result)
    {
        result = default;
        return fields.ValueKind == JsonValueKind.Object && fields.TryGetProperty(key, out var entry) &&
            entry.TryGetProperty("mapValue", out var map) && map.TryGetProperty("fields", out result);
    }

    private static string? StringField(JsonElement fields, string key) =>
        fields.TryGetProperty(key, out var entry) && entry.TryGetProperty("stringValue", out var value)
            ? value.GetString() : null;

    private static IEnumerable<JsonElement> OrderedEntries(JsonElement fields, string key)
    {
        if (!fields.TryGetProperty(key, out var array) || !array.TryGetProperty("arrayValue", out var items) ||
            !items.TryGetProperty("values", out var values)) return Array.Empty<JsonElement>();

        return values.EnumerateArray()
            .Select((item, index) => (Item: item, Index: index))
            .Where(item => item.Item.TryGetProperty("mapValue", out var map) && map.TryGetProperty("fields", out _))
            .Select(item => (Fields: item.Item.GetProperty("mapValue").GetProperty("fields"), item.Index))
            .OrderBy(item => ReadOrder(item.Fields, item.Index + 1))
            .Select(item => item.Fields);
    }

    private static double ReadOrder(JsonElement fields, int fallback)
    {
        if (!fields.TryGetProperty("order", out var field)) return fallback;
        if ((field.TryGetProperty("integerValue", out var value) || field.TryGetProperty("doubleValue", out value) ||
            field.TryGetProperty("stringValue", out value)) &&
            double.TryParse(value.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var order) && double.IsFinite(order))
            return Math.Max(1, Math.Round(order, MidpointRounding.AwayFromZero));
        return fallback;
    }

    private static string Field(string segment) => "`" + segment.Replace("\\", "\\\\").Replace("`", "\\`") + "`";
    private string WorkspacePath(string uid) => $"{services.Database}/documents/users/{uid}/habitTracker/workspace";

    private async Task<string> KeyAsync(CancellationToken cancel = default)
    {
        if (services.Key is { } testKey) return testKey;
        if (apiKey != null) return apiKey;
        var config = await Http.GetFromJsonAsync<JsonElement>($"{WebOrigin}/__/firebase/init.json", cancellationToken: cancel);
        if (config.GetProperty("projectId").GetString() != Project) throw new InvalidDataException("Unexpected project.");
        apiKey = config.GetProperty("apiKey").GetString();
        return apiKey ?? throw new InvalidDataException("Firebase configuration is unavailable.");
    }

    private Task<string> TokenAsync(CancellationToken cancel = default) => WidgetTokenAsync(null, null, cancel);

    internal async Task<string> WidgetTokenAsync(string? rejected, Action? checkAccount, CancellationToken cancel)
    {
        await tokenRefresh.WaitAsync(cancel);
        try
        {
            checkAccount?.Invoke();
            var current = session ?? throw new InvalidOperationException("Sign in first.");
            var revision = sessionRevision;
            void CheckCurrent()
            {
                cancel.ThrowIfCancellationRequested();
                checkAccount?.Invoke();
                if (revision != sessionRevision || !ReferenceEquals(session, current))
                    throw new OperationCanceledException("Account changed.");
            }
            // A write and a watch can reject the same token. Reuse another caller's successful refresh.
            if (idToken != null && idToken != rejected && expires > DateTimeOffset.UtcNow.AddMinutes(1)) return idToken;
            var lastId = expires > DateTimeOffset.UtcNow ? current.LastIdToken : null;
            if (idToken != null && idToken == rejected) idToken = null;
            using var response = await RefreshAsync(current.RefreshToken, CheckCurrent, cancel);
            CheckCurrent();
            var raw = await response.Content.ReadAsStringAsync(cancel);
            CheckCurrent();
            if (!response.IsSuccessStatusCode)
            {
                var reason = response.StatusCode == HttpStatusCode.BadRequest ? AuthError(raw) : "";
                if (reason is "TOKEN_EXPIRED" or "INVALID_REFRESH_TOKEN" && lastId != null &&
                    await LookupDeletedAsync(lastId, CheckCurrent, cancel))
                    reason = "USER_NOT_FOUND";
                CheckCurrent();
                var requiresSignIn = reason is "USER_NOT_FOUND" or "USER_DISABLED" or "TOKEN_EXPIRED" or "INVALID_REFRESH_TOKEN";
                if (requiresSignIn)
                {
                    if (reason == "USER_NOT_FOUND") Deletion.ObserveDeletion(current.Uid, AccountLabel(current.Uid));
                    try { SignOut(); }
                    catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                    {
                        // The deletion marker remains available on restore if Windows held the session file open.
                    }
                    if (reason == "USER_DISABLED") AccountUnavailable?.Invoke();
                    DeletionChanged?.Invoke();
                }
                throw new FirebaseRefreshException(response.StatusCode, requiresSignIn, reason);
            }
            using var json = JsonDocument.Parse(raw);
            if (json.RootElement.GetProperty("user_id").GetString() != current.Uid)
                throw new InvalidDataException("Unexpected Firebase token owner.");
            Store(json.RootElement, fromRefresh: true);
            return idToken ?? throw new InvalidDataException("No ID token.");
        }
        finally
        {
            tokenRefresh.Release();
        }
    }

    private async Task<HttpResponseMessage> RefreshAsync(string refreshToken, Action checkCurrent, CancellationToken cancel)
    {
        if (refreshResponse != null) return await refreshResponse(refreshToken, cancel);
        var key = await KeyAsync(cancel);
        checkCurrent();
        using var body = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "refresh_token", ["refresh_token"] = refreshToken
        });
        return await Http.PostAsync($"{services.SecureToken}/v1/token?key={Uri.EscapeDataString(key)}", body, cancel);
    }

    private void Store(JsonElement data, bool fromRefresh)
    {
        string Required(string field) => data.GetProperty(field).GetString() ?? throw new InvalidDataException(field);
        var nextId = Required(fromRefresh ? "id_token" : "idToken");
        var uid = fromRefresh ? Required("user_id") : FirebaseUserId(nextId);
        var seconds = int.Parse(Required(fromRefresh ? "expires_in" : "expiresIn"), CultureInfo.InvariantCulture);
        var expiry = DateTimeOffset.UtcNow.AddSeconds(seconds);
        var next = new Session(uid, Required(fromRefresh ? "refresh_token" : "refreshToken"), nextId, expiry);
        Directory.CreateDirectory(DataDirectory);
        var plain = JsonSerializer.SerializeToUtf8Bytes(next);
        try
        {
            File.WriteAllBytes(sessionPath + ".tmp", ProtectedData.Protect(plain, null, DataProtectionScope.CurrentUser));
            File.Move(sessionPath + ".tmp", sessionPath, overwrite: true);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
        }
        session = next;
        if (!fromRefresh)
        {
            sessionRevision++;
            Deletion.Track(uid);
        }
        idToken = nextId;
        expires = expiry;
    }

    private static string FirebaseUserId(string idToken)
    {
        // The custom-token exchange returns the user's UID in the ID token's subject claim.
        if (idToken.Split('.') is not [_, var encodedPayload, _])
            throw new InvalidDataException("Invalid Firebase ID token.");

        using var payload = JsonDocument.Parse(Base64Url.DecodeFromChars(encodedPayload));
        var uid = payload.RootElement.GetProperty("sub").GetString();
        return !string.IsNullOrEmpty(uid) ? uid : throw new InvalidDataException("Firebase UID is unavailable.");
    }

    private async Task<JsonElement> Post(string url, object body, CancellationToken cancel, string? bearer = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(body) };
        if (bearer != null) request.Headers.Authorization = new("Bearer", bearer);
        using var response = await Http.SendAsync(request, cancel);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: cancel);
    }

    private static string UrlSafe(byte[] bytes) => Convert.ToBase64String(bytes)
        .TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static async Task<string> ReceiveCode(TcpListener listener, int port, string state, CancellationToken cancel)
    {
        while (true)
        {
            using var client = await listener.AcceptTcpClientAsync(cancel);
            using var connection = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            connection.CancelAfter(TimeSpan.FromSeconds(4));
            var stream = client.GetStream();
            try
            {
                var bytes = new byte[4096];
                var length = 0;
                while (length < bytes.Length)
                {
                    var count = await stream.ReadAsync(bytes.AsMemory(length), connection.Token);
                    if (count == 0) break;
                    length += count;
                    if (Encoding.ASCII.GetString(bytes, 0, length).Contains("\r\n\r\n", StringComparison.Ordinal)) break;
                }

                var raw = Encoding.ASCII.GetString(bytes, 0, length);
                var line = raw.Split("\r\n", 2)[0].Split(' ');
                if (line is not ["GET", var target, _] || !target.StartsWith("/complete?", StringComparison.Ordinal) ||
                    !Uri.TryCreate($"http://127.0.0.1:{port}{target}", UriKind.Absolute, out var callback) ||
                    callback.Host != "127.0.0.1" || callback.Port != port) continue;

                var query = callback.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries);
                var receivedState = query.FirstOrDefault(x => x.StartsWith("state=", StringComparison.Ordinal))?[6..];
                var code = query.FirstOrDefault(x => x.StartsWith("code=", StringComparison.Ordinal))?[5..];
                if (code is not { Length: 43 } || code.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('_' or '-')) ||
                    receivedState != state) continue;

                using var page = typeof(FirebaseHabits).Assembly.GetManifestResourceStream("ProPig.Habits.ConnectComplete.html")
                    ?? throw new InvalidOperationException("The Windows connection page is missing.");
                var header = Encoding.ASCII.GetBytes(
                    $"HTTP/1.1 200 OK\r\nContent-Type: text/html; charset=utf-8\r\nCache-Control: no-store\r\nReferrer-Policy: no-referrer\r\nContent-Length: {page.Length}\r\nConnection: close\r\n\r\n");
                await stream.WriteAsync(header, connection.Token);
                await page.CopyToAsync(stream, connection.Token);
                return code;
            }
            catch (Exception error) when (error is IOException || (error is OperationCanceledException && !cancel.IsCancellationRequested))
            {
                // A local client may disconnect while the browser completes sign-in.
            }
        }
    }
}
