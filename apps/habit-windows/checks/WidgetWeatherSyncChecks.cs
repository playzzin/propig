using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ProPig.Habits;

internal static class WidgetWeatherSyncChecks
{
    static int checks;
    static void Must(bool value, string name)
    {
        if (!value) throw new Exception(name);
        checks++;
    }

    sealed class Server : HttpMessageHandler
    {
        internal string? Station;
        internal int Version, Gets, Patches;
        internal bool LoseAck, Conflict;
        internal Action? AfterGet;
        readonly Dictionary<string, object> receipts = [];
        string Stamp => new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero).AddSeconds(Version).ToString("O");
        static object Field(string text) => new { stringValue = text };

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            cancel.ThrowIfCancellationRequested();
            Must(request.RequestUri!.GetLeftPart(UriPartial.Path) == "https://weather.invalid/users/acct/pcWidgetSettings/weather", "real document path");
            Must(request.Headers.Authorization?.ToString() == "Bearer fixture", "scoped bearer");
            var query = Uri.UnescapeDataString(request.RequestUri.Query);
            if (request.Method == HttpMethod.Get)
            {
                Gets++;
                Must(query.Contains("mask.fieldPaths=station"), "masked document read");
                var response = Station == null ? new HttpResponseMessage(HttpStatusCode.NotFound) :
                    new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new {
                        fields = new { station = Field(Station), windowsSelections = new { mapValue = new { fields = receipts } } },
                        updateTime = Stamp }) };
                AfterGet?.Invoke();
                return response;
            }
            Must(request.Method == HttpMethod.Patch, "merge only");
            if (Conflict) { Conflict = false; Set("47108"); }
            if (!query.Contains(Station == null ? "currentDocument.exists=false" : "currentDocument.updateTime=" + Stamp))
                return new HttpResponseMessage(HttpStatusCode.Conflict);
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancel));
            var fields = body.RootElement.GetProperty("fields");
            var member = fields.GetProperty("windowsSelections").GetProperty("mapValue").GetProperty("fields").EnumerateObject().Single();
            Must(query.Contains("updateMask.fieldPaths=station&updateMask.fieldPaths=windowsSelections." + member.Name + "&"), "preserve other document fields and receipts");
            Must(member.Name.Length == 33 && member.Name[0] == 'd', "bounded stable client ID");
            Must(Guid.TryParseExact(member.Value.GetProperty("stringValue").GetString(), "N", out _), "operation nonce");
            receipts[member.Name] = member.Value.Clone();
            Set(fields.GetProperty("station").GetProperty("stringValue").GetString()!);
            Patches++;
            if (LoseAck) { LoseAck = false; throw new HttpRequestException("committed, reply lost"); }
            return new(HttpStatusCode.OK);
        }
        internal void Set(string value) { Station = value; Version++; }
    }

    internal static async Task Run(string directory)
    {
        checks = 0;
        var source = new NativeWeatherForecast(directory);
        using var server = new Server();
        using var client = new HttpClient(server);
        const string uid = "acct", url = "https://weather.invalid/users/acct/pcWidgetSettings/weather";
        Task<string?> Send(NativeWeatherForecast.Preference local, Func<bool>? selected = null, Action? active = null) =>
            FirebaseHabits.ExchangeWeatherStationAsync(client, url, "fixture", local, active ?? (() => {}), selected ?? (() => true), default);
        NativeWeatherForecast.City City(string station) => NativeWeatherForecast.KnownCity(station)!;
        var original = source.ReadPreference(uid);
        var remote = await Send(original);
        var accepted = source.AcceptAccountStation(uid, original, remote);
        Must(accepted.Station == null && server.Patches == 0 && !Directory.Exists(directory), "no default write for a new account");
        Must(source.ReadCity(uid).Station == "47108", "original default preserved");
        var legacyDirectory = Path.Combine(directory, "weather-native-v1");
        Directory.CreateDirectory(legacyDirectory);
        var legacyFile = Path.Combine(legacyDirectory, "city-account-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(uid))) + ".json");
        File.WriteAllText(legacyFile, """{"Station":"47153"}""");
        Must(!source.ReadPreference(uid).Pending && source.ReadCity(uid).Station == "47153", "old local file is not an upload");
        server.Set("47143");
        var legacy = source.ReadPreference(uid);
        source.AcceptAccountStation(uid, legacy, await Send(legacy));
        Must(server.Patches == 0 && source.ReadCity(uid).Station == "47143", "import the existing web account station");
        Must(source.SaveCity(null, City("47182")) && !source.ReadPreference(null).Pending && source.ReadPreference(null).Client == null, "guest selection remains local");
        Must(source.ReadCity(uid).Station == "47143" && source.ReadCity("acct-B").Station == "47108", "owner isolation");

        var oldPull = source.ReadPreference(uid);
        var oldStation = await Send(oldPull);
        source.SaveCity(uid, City("47152"));
        var pending = new NativeWeatherForecast(directory).ReadPreference(uid);
        Must(pending.Pending && pending.Revision != null && pending.Client != null, "durable offline intent");
        source.AcceptAccountStation(uid, oldPull, oldStation);
        Must(source.ReadPreference(uid).Matches(pending), "late pull cannot replace a local choice");
        server.LoseAck = true;
        try { await Send(pending); throw new Exception("expected lost reply"); } catch (HttpRequestException) { }
        Must(server.Station == "47152" && source.ReadPreference(uid).Pending, "lost ack preserves pending intent");
        var other = new NativeWeatherForecast(directory + "-other");
        other.SaveCity(uid, City("47105"));
        var otherLocal = other.ReadPreference(uid);
        other.AcceptAccountStation(uid, otherLocal, await Send(otherLocal));
        Must(server.Patches == 2 && server.Station == "47105", "second PC can merge its preference");
        server.Set("47146");
        var final = source.AcceptAccountStation(uid, pending, await Send(pending));
        Must(!final.Pending && final.Station == "47146" && server.Patches == 2, "lost ack never reverts newer desktop or web changes");

        source.SaveCity(uid, City("47153"));
        var older = source.ReadPreference(uid);
        var response = await Send(older);
        source.SaveCity(uid, City("47133"));
        var newer = source.ReadPreference(uid);
        final = source.AcceptAccountStation(uid, older, response);
        Must(final.Matches(newer) && newer.Pending && older.Revision != newer.Revision, "late write acknowledgement cannot clear next nonce");
        var count = server.Patches;
        await Send(older, () => source.ReadPreference(uid).Matches(older));
        Must(server.Patches == count, "obsolete local reads never write");
        server.Conflict = true;
        try { await Send(newer); throw new Exception("expected conditional conflict"); } catch (HttpRequestException e) when (e.StatusCode == HttpStatusCode.Conflict) { }
        Must(source.ReadPreference(uid).Matches(newer) && server.Station == "47108", "failed version precondition preserves local pending");
        final = source.AcceptAccountStation(uid, newer, await Send(newer));
        Must(!final.Pending && server.Station == "47133", "explicit pending is retried from fresh remote version");

        var blank = new NativeWeatherForecast(directory + "-new");
        blank.SaveCity(uid, City("47156"));
        var pendingNew = blank.ReadPreference(uid);
        server.Station = null;
        blank.AcceptAccountStation(uid, pendingNew, await Send(pendingNew));
        Must(server.Station == "47156", "first owner selection creates absent document");
        var gets = server.Gets;
        try { await new FirebaseHabits(directory).SyncWeatherPreferenceAsync(uid, pendingNew, () => true, () => true, default);
            throw new Exception("expected identity gate"); } catch (OperationCanceledException) { }
        Must(server.Gets == gets, "unavailable identity rejected before obtaining token");
        bool current = true;
        server.AfterGet = () => current = false;
        var patches = server.Patches;
        try { await Send(newer, active: () => { if (!current) throw new OperationCanceledException(); }); throw new Exception("expected session change"); }
        catch (OperationCanceledException) { }
        Must(server.Patches == patches, "identity loss after network read cancels write");
        try { source.AcceptAccountStation(uid, newer, "47108", new CancellationToken(true)); throw new Exception("expected cancelled import"); }
        catch (OperationCanceledException) { }
        Must(source.ReadCity(uid).Station == "47133", "cancelled import preserves last active account choice");
        Console.WriteLine($"PASS {checks} local/HTTP fixture checks with the native app assembly");
    }
}
