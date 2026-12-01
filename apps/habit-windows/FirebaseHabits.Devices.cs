using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;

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
        for (var attempt = 0; ; attempt++)
        {
            if (Uid != job.Account) throw new InvalidOperationException("Account changed.");
            var revision = sessionRevision;
            var bearer = await TokenAsync(cancel);
            if (Uid != job.Account || revision != sessionRevision) throw new InvalidOperationException("Account changed.");
            var device = $"https://firestore.googleapis.com/v1/{DatabasePath}/documents/users/{Uri.EscapeDataString(job.Account)}/devices/{job.DeviceId}";
            var exists = await DeviceDocumentExists(device, bearer, cancel);
            var remote = job.Widgets == null ? null : await RemoteWidgets(device + "/widgets?pageSize=100", bearer, cancel);
            var body = DeviceCommit.Build(DatabasePath, job, exists, remote);
            using var request = new HttpRequestMessage(HttpMethod.Post, $"https://firestore.googleapis.com/v1/{DatabasePath}/documents:commit");
            request.Headers.Authorization = new("Bearer", bearer);
            request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
            using var response = await Http.SendAsync(request, cancel);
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

    private static async Task<bool> DeviceDocumentExists(string url, string bearer, CancellationToken cancel)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url + "?mask.fieldPaths=kind");
        request.Headers.Authorization = new("Bearer", bearer);
        using var response = await Http.SendAsync(request, cancel);
        if (response.StatusCode == HttpStatusCode.NotFound) return false;
        response.EnsureSuccessStatusCode();
        return true;
    }

    private static async Task<Dictionary<string, DeviceCommit.RemoteWidget>> RemoteWidgets(string url, string bearer, CancellationToken cancel)
    {
        var result = new Dictionary<string, DeviceCommit.RemoteWidget>(StringComparer.Ordinal);
        string? page = null;
        do
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, page == null ? url : url + "&pageToken=" + Uri.EscapeDataString(page));
            request.Headers.Authorization = new("Bearer", bearer);
            using var response = await Http.SendAsync(request, cancel);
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
