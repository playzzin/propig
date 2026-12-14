using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using ProPig.Habits;

internal static class GeuttunDeckProfileChecks
{
    internal static void Run()
    {
        var root = Directory.CreateTempSubdirectory("propig-xl-profiles-check-");
        try
        {
            var xl = new GeuttunDeckStore(root.FullName, null, GeuttunDeckKind.XL, widgetCatalog: LegacyWidgetFixtures.Catalog);
            var retired = Path.Combine(Path.GetDirectoryName(xl.FilePath)!, "n4.json");
            Directory.CreateDirectory(Path.GetDirectoryName(retired)!);
            File.WriteAllText(retired, "archived personal keys");
            var other = new GeuttunDeckStore(root.FullName, "fixture-owner", GeuttunDeckKind.XL, widgetCatalog: LegacyWidgetFixtures.Catalog);
            var n4Bytes = File.ReadAllBytes(retired);
            var guest = xl.Read();
            string home = guest.ActivePageId, original = xl.ActiveProfile(guest);
            Equal(!File.Exists(xl.FilePath) && xl.Profiles(guest).Single() == (original, "기본 프로필"), "Listing v1 profiles must not create a file.");
            xl.SelectProfile(original);
            Reject<InvalidOperationException>(() => xl.RemoveProfile(original));
            Reject<InvalidOperationException>(() => xl.SelectProfile("missing"));
            Equal(!File.Exists(xl.FilePath), "No-op and rejected requests must not write v1 defaults.");
            var owned = xl.AddPage("개인 페이지");
            var page = owned.ActivePageId;
            var binding = new GeuttunDeckKey("내 파일", "widget", "system", "#224466", "folder");
            xl.SetKey(page, 17, binding, null);
            var old = File.ReadAllBytes(xl.FilePath);
            Equal(JsonNode.Parse(old)!["Version"]!.GetValue<int>() == 1 && !JsonNode.Parse(old)!.AsObject().ContainsKey("Profiles"),
                "Regular editing of v1 retains its original schema.");
            xl.Read(); xl.SelectProfile(original);
            Equal(old.AsSpan().SequenceEqual(File.ReadAllBytes(xl.FilePath)), "Reading and reselecting v1 preserves every byte.");
            xl.SetKey(page, 18, binding with {Title = "처음으로", Action = "page", Target = home}, null);
            var copy = xl.DuplicateProfile(original, "복사본");
            var copyId = xl.ActiveProfile(copy);
            Equal(copy.Version == 2 && copyId != original && copy.ActivePageId != page &&
                copy.Pages.Single(p => p.Id == copy.ActivePageId).Keys[17] == binding, "Clone keeps every binding in a new profile and restores the source active page.");
            Equal(copy.Pages.SelectMany(p => p.Keys).Count() == owned.Pages.SelectMany(p => p.Keys).Count() + 2,
                "All source page contents are retained.");
            Equal(copy.Pages.Single(p => p.Id == copy.ActivePageId).Keys[18].Target == copy.Pages[0].Id,
                "A copied page key points into its own profile.");
            string copyPage = copy.ActivePageId;
            xl.SetKey(copyPage, 17, binding with {Title = "복사 전용"}, binding);
            Reject<InvalidOperationException>(() => xl.SetKey(page, 17, null, binding));
            bool launched = false;
            xl.Run(page, 17, () => true, _ => launched = true, binding);
            Equal(!launched, "A stale click cannot run a key from another profile.");
            var reopen = new GeuttunDeckStore(root.FullName, null, GeuttunDeckKind.XL, widgetCatalog: LegacyWidgetFixtures.Catalog);
            Equal(reopen.ActiveProfile(reopen.Read()) == copyId, "The selected profile survives restart.");
            var source = reopen.SelectProfile(original);
            Equal(source.ActivePageId == page && source.Pages.Single(p => p.Id == page).Keys[17] == binding, "Editing a cloned page never changes its source.");
            reopen.SelectPage(home);
            var blank = reopen.AddProfile("회의");
            var blankId = reopen.ActiveProfile(blank);
            Equal(blank.Pages is [{Keys.Count: 0}], "Adding a profile starts with one editable, empty page.");
            var clonedInactive = reopen.DuplicateProfile(copyId, "발표");
            Equal(clonedInactive.Pages.Single(p => p.Id == clonedInactive.ActivePageId).Keys[17].Title == "복사 전용", "Cloning an inactive profile uses its saved data.");
            string clonedId = reopen.ActiveProfile(clonedInactive);
            var renamed = reopen.RenameProfile(copyId, "편집");
            Equal(reopen.ActiveProfile(renamed) == clonedId && reopen.Profiles(renamed).Contains((copyId, "편집")), "Renaming another profile keeps the active one selected.");
            reopen.RemoveProfile(copyId);
            Equal(reopen.ActiveProfile(reopen.Read()) == clonedId, "Removing an inactive profile keeps the current one.");
            Equal(reopen.ActiveProfile(reopen.RemoveProfile(clonedId)) == blankId, "Removing the active final row selects its neighbor.");
            Equal(reopen.SelectProfile(original).ActivePageId == home, "Each profile remembers its own last active page.");
            reopen.RemoveProfile(blankId);
            var last = File.ReadAllBytes(xl.FilePath);
            Reject<InvalidOperationException>(() => reopen.RemoveProfile(original));
            Reject<ArgumentException>(() => reopen.RenameProfile(original, " "));
            Equal(last.AsSpan().SequenceEqual(File.ReadAllBytes(xl.FilePath)), "A rejected mutation must be atomic.");
            var imported = reopen.AddImportedProfile("가져온 덱", [
                new("old-home", "제목", new() {[2] = binding with {Action = "page", Target = "old-next"}}),
                new("old-next", "다음", new() {[4] = binding})], "old-home");
            Equal(imported.ActivePageId != "old-home" && imported.ActivePageId == imported.Pages[0].Id &&
                imported.Pages[0].Keys[2].Target == imported.Pages[1].Id && imported.Pages[1].Keys[4] == binding,
                "An imported profile receives new IDs but retains its page links and bindings.");
            var beforeBadImport = File.ReadAllBytes(xl.FilePath);
            Reject<InvalidDataException>(() => reopen.AddImportedProfile("끊긴 대상", [new("a", "A", new() {
                [0] = binding with {Action = "page", Target = home}})], "a"));
            Equal(beforeBadImport.AsSpan().SequenceEqual(File.ReadAllBytes(xl.FilePath)), "A foreign page in an import cannot affect the original catalog.");
            reopen.RemoveProfile(reopen.ActiveProfile(imported));
            for (int i = 1; i < GeuttunDeckStore.MaxProfiles; ++i) reopen.AddProfile("프로필 " + i);
            Reject<InvalidOperationException>(() => reopen.AddProfile("초과"));
            Equal(reopen.Profiles(reopen.Read()).Count == GeuttunDeckStore.MaxProfiles, "The cap is enforced without removing an existing profile.");

            CheckDamaged(reopen);
            Equal(n4Bytes.AsSpan().SequenceEqual(File.ReadAllBytes(retired)),
                "An XL profile operation never writes or upgrades N4.");
            Equal(!File.Exists(other.FilePath) && other.Profiles(other.Read()).Count == 1, "Profile catalogs are isolated per account.");
        }
        finally { root.Delete(recursive: true); }
        Console.WriteLine("PASS independent XL profile creation, deep copies, last page, stale actions, version guards and N4/account isolation.");
    }

    private static void CheckDamaged(GeuttunDeckStore store)
    {
        var good = File.ReadAllBytes(store.FilePath);
        foreach (Action<JsonObject> damage in new Action<JsonObject>[] {
            json => json["Version"] = 99,
            json => json["Version"] = 1,
            json => json["ActiveProfileId"] = "missing",
            json => json["Profiles"]![0]!["Pages"]![0]!["Id"] = json["Pages"]![0]!["Id"]!.GetValue<string>(),
            json => json["Profiles"]![0]!["ActivePageId"] = "missing",
            json => json["Profiles"]!.AsArray().Last()!["Pages"] = new JsonArray(),
            json => json["Profiles"]![1]!["Id"] = json["Profiles"]![0]!["Id"]!.GetValue<string>()
        })
        {
            var json = JsonNode.Parse(good)!.AsObject();
            damage(json);
            File.WriteAllText(store.FilePath, json.ToJsonString());
            var before = File.ReadAllBytes(store.FilePath);
            Reject<InvalidDataException>(() => store.Read());
            Reject<InvalidDataException>(() => store.AddProfile("덮어쓰기 방지"));
            Reject<InvalidDataException>(() => store.AddPage("기존 편집기도 차단"));
            Equal(before.AsSpan().SequenceEqual(File.ReadAllBytes(store.FilePath)), "Preserve an unknown or invalid file byte for byte.");
        }
        File.WriteAllBytes(store.FilePath, good);
    }

    private static void Equal(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    private static void Reject<T>(Action act) where T : Exception
    {
        try { act(); } catch (T) { return; }
        throw new InvalidOperationException($"Expected {typeof(T).Name}.");
    }
}
