using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using ProPig.Habits;

// Memo categories: name normalization, the per-owner copy on this PC and the users/{uid} read and stamped write.
internal static class MemoCategoryChecks
{
    private static void Check(bool condition, string description)
    {
        if (!condition) throw new InvalidOperationException(description);
    }

    internal static async Task Run(string directory)
    {
        CheckNames();
        await CheckLocalCopy(directory);
        CheckRootStamp();
        await CheckFirestore();
        Console.WriteLine("PASS memo category names: normalization, per-owner PC copy, users/{uid} read and 그뚠-stamped write.");
    }

    private static void CheckNames()
    {
        Check(MemoCategoryNames.Normalize("  업무\t\n 메모\u0001  ") == "업무 메모", "Trim, collapse whitespace and drop control characters.");
        Check(MemoCategoryNames.Normalize(new string('가', 30)).Length == MemoCategoryNames.MaxLength, "Names are at most 20 characters.");
        Check(MemoCategoryNames.Normalize(new string('a', 19) + "😀") == new string('a', 19), "Never split a surrogate pair.");
        var parsed = MemoCategoryNames.Parse(new Dictionary<string, string?>
        {
            ["sun"] = "노랑", ["lime"] = " 업무 ", ["sky"] = "", ["rose"] = null, ["violet"] = "아이디어", ["other"] = "모름",
        });
        Check(parsed.Count == 2 && parsed["lime"] == "업무" && parsed["violet"] == "아이디어",
            "Only known, renamed colours survive; a default or empty value means not renamed.");
    }

    private static async Task CheckLocalCopy(string directory)
    {
        var root = Directory.CreateDirectory(Path.Combine(directory, "memo-categories-fixture")).FullName;
        var guest = MemoCategoryNames.For(root, null);
        var changes = 0;
        guest.Changed += () => changes++;
        Check(guest.NameOf("sky") == "하늘" && !guest.Pending, "An unnamed category shows its colour name.");
        Check(guest.Rename("sky", "  여행 ", account: false) && changes == 1 && guest.NameOf("sky") == "여행" && !guest.Pending,
            "A guest rename applies at once and needs no account confirmation.");
        Check(!guest.Rename("sky", "여행", account: false) && changes == 1, "The same name is not a change.");
        Check(ReferenceEquals(MemoCategoryNames.For(root, null), guest), "Views of one owner share the names.");
        Check(await Task.Run(() => MemoCategoryNames.For(root, null).NameOf("sky")) == "여행", "The guest copy persists on this PC.");
        Check(await Task.Run(() => MemoCategoryNames.For(root, "member").NameOf("sky")) == "하늘", "Accounts and the guest keep separate names.");

        var member = MemoCategoryNames.For(root, "member");
        member.Rename("rose", "가족", account: true);
        Check(member.Pending, "An account rename waits for the account.");
        member.ApplyRemote(new Dictionary<string, string?> { ["rose"] = "분홍" });
        Check(member.NameOf("rose") == "가족", "A read must not overwrite an unconfirmed rename.");
        var sent = member.WireNames();
        Check(sent.Count == 6 && sent["rose"] == "가족" && sent["sun"] == "노랑", "The wire form names all six colours.");
        member.MarkUploaded(sent);
        Check(!member.Pending, "A confirmed write clears the pending mark.");
        member.ApplyRemote(new Dictionary<string, string?> { ["rose"] = "분홍", ["slate"] = "기타" });
        Check(member.NameOf("rose") == "분홍" && member.NameOf("slate") == "기타", "Confirmed names follow the account.");
        Check(File.Exists(MemoCategoryNames.PathFor(root, "member")), "The account copy lives at the path the account cleanup removes.");
    }

    private static void CheckRootStamp()
    {
        const string database = "projects/demo/databases/(default)";
        var boundary = new AccountWriteBoundary("member", DateTimeOffset.FromUnixTimeMilliseconds(1234), _ => { }, _ => { }, () => { });
        using var http = new HttpClient();
        var rest = new WindowsControlRest(http, "http://127.0.0.1:1", database, "fixture", () => { }, CancellationToken.None, boundary);
        JsonObject Write(string name, params string[] mask) => new()
        {
            ["update"] = new JsonObject { ["name"] = name, ["fields"] = new JsonObject() },
            ["updateMask"] = new JsonObject { ["fieldPaths"] = WindowsControlRest.Strings(mask) },
        };
        var user = $"{database}/documents/users/member";
        var writes = new JsonArray(Write(user, MemoCategoryNames.Field), Write(user, "displayName"),
            Write(user + "/stickyNotes/a", "content"), Write($"{database}/documents/users/other", MemoCategoryNames.Field));
        rest.StampGeuttunWrites(writes);
        bool Stamped(int index) => writes[index]!["update"]!["fields"]!["geuttunGen"]?["integerValue"]?.GetValue<string>() == "1234" &&
            writes[index]!["updateMask"]!["fieldPaths"]!.AsArray().Any(field => field?.GetValue<string>() == "geuttunGen") &&
            writes[index]!["updateTransforms"]?.AsArray().Any(row => row?["fieldPath"]?.GetValue<string>() == "geuttunGenAt") == true;
        Check(Stamped(0) && Stamped(2), "A masked 그뚠 field write to users/{uid} and a 그뚠 subcollection write carry the generation.");
        Check(!Stamped(1) && !Stamped(3), "Other profile fields and other accounts' documents are not stamped.");
    }

    private sealed class FixtureFirestore : HttpMessageHandler
    {
        internal readonly List<(HttpMethod Method, string Url, JsonNode? Body)> Requests = [];
        internal string UserDocument = "{}";

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            var text = request.Content == null ? null : await request.Content.ReadAsStringAsync(cancel);
            var url = request.RequestUri!.ToString();
            Requests.Add((request.Method, url, text == null ? null : JsonNode.Parse(text)));
            string reply;
            if (url.EndsWith(":beginTransaction", StringComparison.Ordinal)) reply = """{"transaction":"dHg="}""";
            else if (url.EndsWith(":batchGet", StringComparison.Ordinal))
                reply = new JsonArray(new JsonObject { ["missing"] = JsonNode.Parse(text!)!["documents"]![0]!.DeepClone(),
                    ["readTime"] = "2026-01-01T00:00:00Z" }).ToJsonString();
            else if (url.EndsWith(":commit", StringComparison.Ordinal)) reply = """{"commitTime":"2026-01-01T00:00:00Z"}""";
            else if (request.Method == HttpMethod.Get) reply = UserDocument;
            else return new(HttpStatusCode.NotFound);
            return new(HttpStatusCode.OK) { Content = new StringContent(reply, Encoding.UTF8, "application/json") };
        }
    }

    private static async Task CheckFirestore()
    {
        const string database = "projects/demo/databases/(default)";
        const string origin = "http://127.0.0.1:1";
        var fixture = new FixtureFirestore
        {
            UserDocument = """
                {"name":"projects/demo/databases/(default)/documents/users/member","fields":{"memoCategoryNames":{"mapValue":{"fields":{
                "sun":{"stringValue":"노랑"},"lime":{"stringValue":"업무"},"sky":{"integerValue":"3"}}}}}}
                """,
        };
        using var http = new HttpClient(fixture);
        var boundary = new AccountWriteBoundary("member", null, _ => { }, _ => { }, () => { });
        var remote = new MemoFirestore(http, origin, database, "member", _ => Task.FromResult("fixture"), () => { },
            writeBoundary: (bearer, cancel, _) => new WindowsControlRest(http, origin, database, bearer, () => { }, cancel, boundary));
        var names = MemoCategoryNames.Parse(await remote.ReadCategoryNamesAsync(CancellationToken.None));
        Check(names.Count == 1 && names["lime"] == "업무", "Read the renamed categories from the user document.");
        Check(fixture.Requests[^1].Url.EndsWith("/users/member?mask.fieldPaths=memoCategoryNames", StringComparison.Ordinal),
            "Read only the category field of users/{uid}.");

        fixture.UserDocument = """{"name":"projects/demo/databases/(default)/documents/users/member"}""";
        Check((await remote.ReadCategoryNamesAsync(CancellationToken.None)).Count == 0, "A missing field means no category was renamed.");

        var wire = new Dictionary<string, string> { ["sun"] = "노랑", ["lime"] = "업무", ["sky"] = "하늘", ["rose"] = "분홍", ["violet"] = "보라", ["slate"] = "회색" };
        await remote.WriteCategoryNamesAsync(wire, CancellationToken.None, null);
        var commit = fixture.Requests.Single(request => request.Url.EndsWith(":commit", StringComparison.Ordinal)).Body!;
        var write = commit["writes"]![0]!;
        var mask = write["updateMask"]!["fieldPaths"]!.AsArray().Select(field => field!.GetValue<string>()).ToArray();
        var fields = write["update"]!["fields"]!;
        Check(write["update"]!["name"]!.GetValue<string>() == $"{database}/documents/users/member" &&
            mask.SequenceEqual([MemoCategoryNames.Field, "geuttunGen"]) &&
            fields[MemoCategoryNames.Field]!["mapValue"]!["fields"]!["lime"]!["stringValue"]!.GetValue<string>() == "업무" &&
            fields["geuttunGen"]!["integerValue"]!.GetValue<string>() == "0" &&
            write["updateTransforms"]![0]!["fieldPath"]!.GetValue<string>() == "geuttunGenAt" &&
            commit["transaction"]?.GetValue<string>() == "dHg=" && write["currentDocument"] == null,
            "The rename is a masked users/{uid} update inside the reset-checked transaction with geuttunGen and geuttunGenAt.");
    }
}
