using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ProPig.Habits;

internal sealed partial class FirebaseHabits
{
    private const string DatabasePath = $"projects/{Project}/databases/pppp";

    /// <summary>
    /// Creates or refreshes users/{uid}/devices/{deviceId} and, when given, replaces its widget copies in one commit.
    /// Uses the same signed-in session and REST access as the PC share. Nothing is sent for guests.
    /// </summary>
    internal async Task WriteDeviceAsync(DeviceUpload job, CancellationToken cancel)
    {
        var guard = MemoSessionGuard(job.Account);
        var expected = ResetGeneration(job.Account);
        var bearer = await WidgetTokenAsync(null, guard, cancel);
        var rest = ForAccount(job.Account, bearer, guard, cancel, expected);
        await rest.CheckReset();
        await WriteDeviceAsync(Http, services.Firestore, services.Database, bearer, job,
            () => { guard(); return true; }, cancel, body => rest.CommitBody(body));
    }

    /// <summary>The REST exchange itself. The checks run it against the Firestore emulator.</summary>
    internal static async Task WriteDeviceAsync(HttpClient http, string origin, string databasePath, string bearer, DeviceUpload job,
        Func<bool> current, CancellationToken cancel, Func<JsonObject, Task>? commit = null)
    {
        for (var attempt = 0; ; attempt++)
        {
            if (!current()) throw new InvalidOperationException("Account changed.");
            var device = $"{origin}/v1/{databasePath}/documents/users/{Uri.EscapeDataString(job.Account)}/devices/{job.DeviceId}";
            var exists = await DeviceDocumentExists(http, device, bearer, cancel);
            // A missing device document (first report or removed on the web) always brings the current widgets along.
            var remote = DeviceCommit.SyncsWidgets(job, exists) ? await RemoteWidgets(http, device + "/widgets?pageSize=100", bearer, cancel) : null;
            var body = DeviceCommit.Build(databasePath, job, exists, remote);
            if (!current()) throw new InvalidOperationException("Account changed.");
            if (commit != null)
            {
                try { await commit(body); return; }
                catch (ControlRequestException failure) when (attempt == 0 && failure.IsVersionRace) { continue; }
            }
            using var request = new HttpRequestMessage(HttpMethod.Post, $"{origin}/v1/{databasePath}/documents:commit");
            request.Headers.Authorization = new("Bearer", bearer);
            request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
            using var response = await http.SendAsync(request, cancel);
            // The web may remove the entry between the read and the commit. Read again once.
            if (attempt == 0 && !response.IsSuccessStatusCode)
            {
                var failure = await response.Content.ReadAsStringAsync(cancel);
                if (response.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.NotFound ||
                    failure.Contains("FAILED_PRECONDITION", StringComparison.Ordinal)) continue;
            }
            response.EnsureSuccessStatusCode();
            return;
        }
    }

    private static async Task<bool> DeviceDocumentExists(HttpClient http, string url, string bearer, CancellationToken cancel)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url + "?mask.fieldPaths=kind");
        request.Headers.Authorization = new("Bearer", bearer);
        using var response = await http.SendAsync(request, cancel);
        if (response.StatusCode == HttpStatusCode.NotFound) return false;
        response.EnsureSuccessStatusCode();
        return true;
    }

    private static async Task<Dictionary<string, DeviceCommit.RemoteWidget>> RemoteWidgets(HttpClient http, string url, string bearer, CancellationToken cancel)
    {
        var result = new Dictionary<string, DeviceCommit.RemoteWidget>(StringComparer.Ordinal);
        string? page = null;
        do
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, page == null ? url : url + "&pageToken=" + Uri.EscapeDataString(page));
            request.Headers.Authorization = new("Bearer", bearer);
            using var response = await http.SendAsync(request, cancel);
            if (response.StatusCode == HttpStatusCode.NotFound) return result;
            response.EnsureSuccessStatusCode();
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancel));
            if (json.RootElement.TryGetProperty("documents", out var documents))
            {
                foreach (var document in documents.EnumerateArray())
                    if (DeviceCommit.ReadRemote(document) is { } row) result[row.Id] = row.Widget;
            }
            page = json.RootElement.TryGetProperty("nextPageToken", out var next) ? next.GetString() : null;
        } while (!string.IsNullOrEmpty(page));
        if (result.Count > 450) throw new InvalidDataException("Too many widget copies.");
        return result;
    }
}
