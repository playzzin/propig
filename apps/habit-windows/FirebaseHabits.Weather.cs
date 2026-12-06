using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ProPig.Habits;

internal sealed partial class FirebaseHabits
{
    internal async Task<string?> SyncWeatherPreferenceAsync(string account, NativeWeatherForecast.Preference local,
        Func<bool> current, Func<bool> stillSelected, CancellationToken cancel)
    {
        var revision = sessionRevision;
        void CheckSession()
        {
            cancel.ThrowIfCancellationRequested();
            if (Uid != account || revision != sessionRevision || !current())
                throw new OperationCanceledException("The weather account changed.", cancel);
        }

        CheckSession();
        var bearer = await TokenAsync(cancel);
        CheckSession();
        var path = $"{services.Database}/documents/users/{account}/pcWidgetSettings/weather";
        var url = $"{services.Firestore}/v1/{services.Database}/documents/users/{Uri.EscapeDataString(account)}/pcWidgetSettings/weather";
        var rest = ForAccount(account, bearer, CheckSession, cancel, local.Pending ? local.ResetGeneration : ResetGeneration(account));
        await rest.CheckReset();
        return await ExchangeWeatherStationAsync(Http, url, bearer, local, CheckSession, stillSelected, cancel,
            (fields, updateTime, mask) => rest.Commit([new JsonObject
            {
                ["update"] = new JsonObject { ["name"] = path, ["fields"] = fields },
                ["updateMask"] = new JsonObject { ["fieldPaths"] = WindowsControlRest.Strings(mask) },
                ["currentDocument"] = updateTime == null ? new JsonObject { ["exists"] = false } :
                    new JsonObject { ["updateTime"] = updateTime },
            }]));
    }

    internal static async Task<string?> ExchangeWeatherStationAsync(HttpClient http, string url, string bearer,
        NativeWeatherForecast.Preference local, Action checkSession, Func<bool> stillSelected, CancellationToken cancel,
        Func<JsonObject, string?, string[], Task>? commit = null)
    {
        string? member = null, nonce = null;
        if (local.Pending)
        {
            if (local.Client is not { } client || local.Revision is not { } revision || NativeWeatherForecast.KnownCity(local.Station) == null)
                throw new InvalidDataException("Invalid pending weather selection.");
            member = "d" + client.ToString("N");
            nonce = revision.ToString("N");
        }
        var receiptPath = "windowsSelections." + member;
        var readUrl = url + "?mask.fieldPaths=station" + (member == null ? "" : "&mask.fieldPaths=" + receiptPath);
        using var read = new HttpRequestMessage(HttpMethod.Get, readUrl);
        read.Headers.Authorization = new("Bearer", bearer);
        checkSession();
        using var response = await http.SendAsync(read, cancel);
        checkSession();
        string? station = null, receipt = null, updateTime = null;
        if (response.StatusCode != HttpStatusCode.NotFound)
        {
            response.EnsureSuccessStatusCode();
            var document = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: cancel);
            checkSession();
            if (!document.TryGetProperty("updateTime", out var updated) || updated.ValueKind != JsonValueKind.String ||
                string.IsNullOrEmpty(updateTime = updated.GetString())) throw new InvalidDataException("Missing weather document version.");
            if (document.TryGetProperty("fields", out var fields) && fields.ValueKind == JsonValueKind.Object)
            {
                station = StringField(fields, "station");
                if (member != null && TryMapField(fields, "windowsSelections", out var receipts))
                    receipt = StringField(receipts, member);
            }
        }
        // Each installation keeps its own receipt. Web setDoc({station}, {merge:true})
        // and writes by other PCs preserve it, including across a lost HTTP reply.
        if (member == null || receipt == nonce || station == local.Station) return station;
        if (!await Task.Run(stillSelected, cancel)) return station;
        checkSession();
        var ownReceipt = new Dictionary<string, object> { [member] = new { stringValue = nonce } };
        var fieldsToWrite = new { station = new { stringValue = local.Station }, windowsSelections = Map(ownReceipt) };
        if (commit != null)
        {
            await commit(JsonSerializer.SerializeToNode(fieldsToWrite)!.AsObject(), updateTime, ["station", receiptPath]);
            return local.Station;
        }
        var condition = updateTime == null ? "currentDocument.exists=false" : "currentDocument.updateTime=" + Uri.EscapeDataString(updateTime);
        using var write = new HttpRequestMessage(HttpMethod.Patch,
            url + "?updateMask.fieldPaths=station&updateMask.fieldPaths=" + receiptPath + "&mask.fieldPaths=station&" + condition);
        write.Headers.Authorization = new("Bearer", bearer);
        write.Content = JsonContent.Create(new { fields = fieldsToWrite });
        using var committed = await http.SendAsync(write, cancel);
        checkSession();
        committed.EnsureSuccessStatusCode();
        return local.Station;
    }
}
