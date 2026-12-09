using System.IO;
using System.Text.Json;
using ProPig.Habits;

internal static class GeuttunXLStarterChecks
{
    internal static void Run()
    {
        var profile = Directory.CreateTempSubdirectory("propig-xl-starter-");
        try
        {
            var xl = new GeuttunDeckStore(profile.FullName, null, GeuttunDeckKind.XL);
            var n4 = new GeuttunDeckStore(profile.FullName, null, GeuttunDeckKind.N4);
            var originalId = xl.ActiveProfile(xl.Read());
            var mine = xl.AddPage("내가 만든 페이지");
            var myKey = new GeuttunDeckKey("내 키", "widget", "calculator", "#125A6C", "star");
            mine = xl.SetKey(mine.ActivePageId, 6, myKey);
            var originalPages = JsonSerializer.Serialize(mine.Pages);
            var first = GeuttunXLStarter.Add(xl);
            var firstId = xl.ActiveProfile(first);
            Check(firstId != originalId && xl.Profiles(first).Count == 2 && xl.Profiles(first).Single(p => p.Id == firstId).Name == GeuttunXLStarter.Name &&
                first.Pages.Select(p => p.Name).SequenceEqual(["Windows", "브라우저", "OBS"]) && first.Pages[0].Id == first.ActivePageId,
                "One addition must create exactly one independent three-page profile and select Windows.");
            foreach (var (page, index) in first.Pages.Select((page, i) => (page, i)))
            {
                Check(page.Keys[31] is { Action: "layouts", Target: "" } && !page.Keys.ContainsKey(24 + index) &&
                    first.Pages.Select((p, i) => i == index || page.Keys[24 + i] is { Action: "page" } link && link.Target == p.Id).All(b => b),
                    "Use the same bottom navigation slots on every page with targets remapped by the store.");
                Check(page.Keys.Keys.All(slot => slot is >= 0 and < 32) && page.Keys.Count < 30 &&
                    page.Keys.Values.All(key => GeuttunDeckStore.IconIds.Contains(key.Icon) && key.Image == null &&
                        key.Action is "hotkey" or "app" or "page" or "layouts" or "widget"), "Leave usable blank cells and use only built-in assets and local actions.");
            }
            var keys = first.Pages.SelectMany(p => p.Keys.Values).Where(k => k.Action == "hotkey").ToList();
            Check(keys.Count == 26 && keys.Select(k => k.Target).ToHashSet().SetEquals(GeuttunDeckHotkey.Names) &&
                keys.Single(k => k.Title == "PC 잠금") is { Target: "PC 잠금 (Win+L)" } &&
                GeuttunDeckHotkey.Named("PC 잠금 (Win+L)")?.NeedsConfirmation == true, "Only supported chords, including the confirmed lock action, should be included.");
            for (int n = 1; n <= 8; n++)
                Check(first.Pages[2].Keys.Values.Any(k => k.Title == $"OBS F{n}" && k.Target == $"Ctrl+Alt+Shift+F{n}"),
                    "OBS labels must not assume that a key starts a stream or recording.");
            var windows = first.Pages[0];
            foreach (var (slot, exe) in new[] { (16, "notepad.exe"), (17, "calc.exe"), (18, "mspaint.exe") })
            {
                var expected = Path.Combine(Environment.SystemDirectory, exe);
                Check(windows.Keys.TryGetValue(slot, out var k) == GeuttunDeckLauncher.CanUseTarget("app", expected) &&
                    (k == null || k.Action == "app" && k.Target == expected), "Only verified built-in Windows applications may occupy shortcut slots.");
            }
            var reopened = new GeuttunDeckStore(profile.FullName, null, GeuttunDeckKind.XL);
            Check(reopened.ActiveProfile(reopened.Read()) == firstId, "The added profile must reopen after restart.");
            var previous = reopened.SelectProfile(originalId);
            Check(previous.ActivePageId == mine.ActivePageId && JsonSerializer.Serialize(previous.Pages) == originalPages,
                "Existing pages, customized keys and the previously selected page must survive unchanged.");
            var second = GeuttunXLStarter.Add(reopened);
            Check(reopened.Profiles(second).Count == 3 && reopened.ActiveProfile(second) != firstId &&
                !second.Pages.Select(p => p.Id).Intersect(first.Pages.Select(p => p.Id)).Any(), "Repeating the action must allocate a separate copy.");
            try { GeuttunXLStarter.Add(n4); throw new Exception("N4 must not accept the XL starter."); } catch (InvalidOperationException) { }
            Check(!File.Exists(n4.FilePath) && !File.Exists(GeuttunDeckStore.PathFor(profile.FullName, "fixture-account", GeuttunDeckKind.XL)),
                "Other models and accounts must remain untouched.");
            for (int i = reopened.Profiles(second).Count; i < GeuttunDeckStore.MaxProfiles; i++) reopened.AddProfile("자료 " + i);
            var full = File.ReadAllBytes(reopened.FilePath);
            try { GeuttunXLStarter.Add(reopened); throw new Exception("A full store cannot accept another profile."); } catch (InvalidOperationException) { }
            Check(full.AsSpan().SequenceEqual(File.ReadAllBytes(reopened.FilePath)), "A failed addition must preserve the entire file.");
            Console.WriteLine("PASS XL quick actions starter: 3 linked pages, 26 allowed chords, local app discovery, original profile/keys and N4 isolation.");
        }
        finally { profile.Delete(recursive: true); }
    }

    private static void Check(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
}
