using System.Globalization;
using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Buffers.Text;

namespace ProPig.Habits;

internal sealed record FirebaseEndpoints(string Firestore, string Database, string Auth, string SecureToken, string? Key = null,
    string? Functions = null);

internal sealed class GeuttunResetException(DateTimeOffset resetAt)
    : HttpRequestException("Account data has been reset.")
{
    internal DateTimeOffset ResetAt { get; } = resetAt;
}

internal sealed partial class FirebaseHabits
{
    private readonly FirebaseEndpoints services = endpoints ?? new(
        "https://firestore.googleapis.com", DatabasePath,
        "https://identitytoolkit.googleapis.com", "https://securetoken.googleapis.com", Functions: FunctionOrigin);

    internal AccountDeletionState Deletion { get; } = new(dataDirectory);
    internal event Action? DeletionChanged;
    internal event Action? AccountUnavailable;
    private readonly ConcurrentDictionary<string, byte> deletionLocks = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, byte> pendingDeletionChecks = new(StringComparer.Ordinal);

    internal bool DeletionInProgress(string uid) => deletionLocks.ContainsKey(uid);
    internal void CheckAfterDeniedWrite(string uid) => pendingDeletionChecks.TryAdd(uid, 0);
    internal bool CanRegister(string uid)
    {
        var local = Deletion.Read(uid);
        return !local.RegistrationPaused && !local.ResetPending && local.Cleanup.Count == 0 &&
            local.DeletedAt == null && !DeletionInProgress(uid);
    }

    internal DateTimeOffset? ResetGeneration(string? uid) => uid == null ? null : Deletion.Read(uid).Applied;

    internal string? AccountLabel(string uid)
    {
        if (session is not { LastIdToken: { } token } current || current.Uid != uid) return null;
        try
        {
            var fields = token.Split('.');
            if (fields.Length != 3) return null;
            using var document = JsonDocument.Parse(Base64Url.DecodeFromChars(fields[1]));
            if (!document.RootElement.TryGetProperty("email", out var email) || email.ValueKind != JsonValueKind.String)
                return null;
            var label = email.GetString();
            return label is { Length: > 0 and <= 254 } && !label.Any(char.IsControl) ? label : null;
        }
        catch (Exception error) when (error is JsonException or FormatException or InvalidOperationException) { return null; }
    }

    internal string AccountBrowserProfile(string? uid, string profile) =>
        uid != null && Deletion.Read(uid).RetainedReset is { } reset
            ? profile + "-reset-" + reset.ToUnixTimeMilliseconds().ToString("x", CultureInfo.InvariantCulture)
            : profile;

    internal Action<DateTimeOffset?> ResetWriteGuard(string uid) => expected =>
    {
        var status = Deletion.Read(uid);
        if (status.DeletedAt != null || status.ResetPending || status.Cleanup.Count != 0 || DeletionInProgress(uid))
            throw new HttpRequestException("Account data is awaiting local handling.");
        if (status.Applied is { } applied && (expected == null || expected < applied))
            throw new GeuttunResetException(applied);
    };

    internal void ObserveReset(string uid, DateTimeOffset? observed)
    {
        if (observed is not { } reset || !Deletion.ObserveReset(uid, reset)) return;
        if (Uid == uid) sessionRevision++;
        DeletionChanged?.Invoke();
    }

    internal async Task CheckDeletionAsync(string uid, CancellationToken cancel, bool forceAuth = false,
        bool checkStatus = false)
    {
        var guard = MemoSessionGuard(uid);
        guard();
        var bearer = await WidgetTokenAsync(forceAuth || DeletionInProgress(uid) ? idToken : null, guard, cancel);
        Exception? unavailable = null;
        var writeWasDenied = pendingDeletionChecks.TryRemove(uid, out _);
        if (services.Functions != null && (forceAuth || checkStatus || DeletionInProgress(uid) || writeWasDenied))
        {
            try
            {
                guard();
                var response = await Post($"{services.Functions}/accountDeletion",
                    new { data = new { op = "status", expectedUid = uid } }, cancel, bearer);
                guard();
                if (response.ValueKind != JsonValueKind.Object || !response.TryGetProperty("result", out var result) ||
                    result.ValueKind != JsonValueKind.Object || !result.TryGetProperty("job", out var job))
                    throw new InvalidDataException("Missing account deletion status.");
                if (job.ValueKind == JsonValueKind.Object)
                {
                    if (deletionLocks.TryAdd(uid, 0)) DeletionChanged?.Invoke();
                }
                else if (job.ValueKind == JsonValueKind.Null && deletionLocks.TryRemove(uid, out _)) DeletionChanged?.Invoke();
            }
            catch (Exception error) when (error is HttpRequestException or InvalidDataException or JsonException or TaskCanceledException)
            {
                unavailable = error;
                guard();
                if (writeWasDenied) CheckAfterDeniedWrite(uid);
            }
        }
        var rest = new WindowsControlRest(Http, services.Firestore, services.Database, bearer, guard, cancel);
        var marker = await rest.ReadReset(uid);
        guard();
        ObserveReset(uid, marker);
        if (unavailable != null) throw new HttpRequestException("Account deletion status is temporarily unavailable.", unavailable);
    }

    // A watch can see documents disappear during the server's document stage, before the reset marker
    // is published. Confirm the account state before replacing an existing local copy with that snapshot.
    internal async Task CheckCacheRemovalAsync(string uid, CancellationToken cancel)
    {
        var guard = MemoSessionGuard(uid);
        await CheckDeletionAsync(uid, cancel, checkStatus: true);
        guard();
        await WidgetTokenAsync(idToken, guard, cancel);
        ResetWriteGuard(uid)(ResetGeneration(uid));
    }

    private static string AuthError(string raw)
    {
        try
        {
            using var parsed = JsonDocument.Parse(raw);
            var message = parsed.RootElement.GetProperty("error").GetProperty("message").GetString() ?? "";
            return message.Split(':', 2)[0].Trim();
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or KeyNotFoundException) { return ""; }
    }

    private async Task<bool> LookupDeletedAsync(string bearer, Action current, CancellationToken cancel)
    {
        var key = await KeyAsync(cancel);
        current();
        using var result = await Http.PostAsJsonAsync(
            $"{services.Auth}/v1/accounts:lookup?key={Uri.EscapeDataString(key)}", new { idToken = bearer }, cancel);
        var body = await result.Content.ReadAsStringAsync(cancel);
        current();
        return result.StatusCode == HttpStatusCode.BadRequest && AuthError(body) == "USER_NOT_FOUND";
    }

    internal static DateTimeOffset? ParseReset(ControlDocument? marker)
    {
        if (marker == null) return null;
        if (!DateTimeOffset.TryParse(marker.Text("resetAt"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal,
                out var resetAt))
            throw new InvalidDataException("The account reset marker is incomplete.");
        return resetAt;
    }
}
