using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using ProPig.Habits;

// Phase 3 data model: long/double press actions, sequence steps, audio keys and per-app profiles.
internal static class GeuttunDeckKeyLogicChecks
{
    internal static bool Run(string[] args)
    {
        if (!args.Contains("--xl-key-logic-model")) return false;
        var root = Directory.CreateTempSubdirectory("xl-key-logic-");
        try { Model(root.FullName); }
        finally { try { root.Delete(recursive: true); } catch (IOException) { } }
        Console.WriteLine("PASS XL key logic model: hold/double/sequence round trip and equality, validation bounds, version 4 marking, page links in every action, audio targets and per-app profiles.");
        return true;
    }

    // Undoing the key edit that promoted a version 1 file keeps app connections saved after it.
    private static void UndoKeepsProfileSettings(string directory)
    {
        Directory.CreateDirectory(directory);
        var store = new GeuttunDeckStore(directory, null, GeuttunDeckKind.XL, widgetCatalog: LegacyWidgetFixtures.Catalog);
        var page = store.Read().ActivePageId;
        Check(store.Read().Version == 1, "A new XL file starts at version 1.");
        store.SetKey(page, 0, new GeuttunDeckKey("메모", "widget", "memo", "#335577", "note", Hold: new("widget", "calendar")));
        var profile = store.ActiveProfile(store.Read());
        store.SetProfileApps(profile, ["code.exe"]);
        var undone = store.ApplyHistory(redo: false)!.Value.State;
        Check(undone.Pages.First(p => p.Id == page).Keys.GetValueOrDefault(0)?.Hold == null && store.ProfileApps(undone, profile).SequenceEqual(["code.exe"]) &&
            undone.Version == GeuttunDeckStore.ExtendedVersion, "Undo restores the keys and keeps the profile's app connections.");
    }

    private static void Model(string directory)
    {
        UndoKeepsProfileSettings(Path.Combine(directory, "undo"));
        var store = new GeuttunDeckStore(directory, null, GeuttunDeckKind.XL, widgetCatalog: LegacyWidgetFixtures.Catalog);
        int FileVersion() => JsonNode.Parse(File.ReadAllText(store.FilePath))!["Version"]!.GetValue<int>();
        var home = store.Read().ActivePageId;
        var other = store.AddPage("다른 페이지").ActivePageId;
        store.SelectPage(home);
        var plain = new GeuttunDeckKey("메모", "widget", "memo", "#335577", "note");
        store.SetKey(home, 0, plain);
        var before = FileVersion();

        GeuttunDeckSteps Steps(params GeuttunDeckStep[] steps) => new(steps);
        var sequence = plain with
        {
            Title = "작업 시작", Action = "sequence", Target = "",
            Steps = Steps(new("widget", "todo"), new("page", other, 400), new("hotkey", "Ctrl+Shift+K", 100)),
            Hold = new("audio", "mic"), Double = new("page", other)
        };
        var copy = sequence with { Steps = Steps(sequence.Steps!.ToArray()) };
        Check(copy == sequence && copy.GetHashCode() == sequence.GetHashCode(), "Keys with equal steps are equal records.");
        Check(JsonSerializer.Deserialize<GeuttunDeckKey>(JsonSerializer.Serialize(sequence)) == sequence, "A sequence key survives JSON.");
        Check(!JsonSerializer.Serialize(plain).Contains("Steps") && !JsonSerializer.Serialize(plain).Contains("Hold"),
            "Plain keys keep the old JSON shape.");

        store.SetKey(home, 1, sequence);
        Check(FileVersion() == GeuttunDeckStore.ExtendedVersion && before < GeuttunDeckStore.ExtendedVersion,
            "Keys with press variants or steps mark the file version 4, past the background-only version 3.");
        Check(store.Read().Pages.Single(p => p.Id == home).Keys[1] == sequence, "The sequence key reads back unchanged.");

        Reject(() => store.SetKey(home, 2, sequence with { Steps = Steps(new GeuttunDeckStep("sequence", "")) }), "A sequence cannot contain a sequence.");
        Reject(() => store.SetKey(home, 2, sequence with { Steps = Steps(new GeuttunDeckStep("widget", "memo", 10_001)) }), "Step delays stop at 10 seconds.");
        Reject(() => store.SetKey(home, 2, sequence with { Steps = Steps() }), "A sequence needs a step.");
        Reject(() => store.SetKey(home, 2, sequence with { Steps = Steps([.. Enumerable.Repeat(new GeuttunDeckStep("widget", "memo"), 11)]) }),
            "A sequence has at most 10 steps.");
        Reject(() => store.SetKey(home, 2, plain with { Steps = Steps(new GeuttunDeckStep("widget", "memo")) }), "Only sequence keys keep steps.");
        Reject(() => store.SetKey(home, 2, plain with { Hold = new("widget", "memo", 300) }), "Press variants have no delay.");
        Reject(() => store.SetKey(home, 2, plain with { Double = new("none", "") }), "A press variant must do something.");
        Reject(() => store.SetKey(home, 2, plain with { Action = "audio", Target = "volume" }), "Audio keys toggle the speaker or microphone.");
        store.SetKey(home, 2, plain with { Title = "마이크", Action = "audio", Target = "mic" });

        // The auto-saving panel stores unfinished actions as none, so earlier versions still open the whole file.
        Reject(() => store.SetKey(home, 3, plain with { Action = "web", Target = "" }), "The file refuses an action without its target.");
        var unfinished = plain with { Title = "웹", Action = "web", Target = "", Hold = new("folder", ""), Double = new("widget", "memo") };
        var stored = unfinished.ForStorage();
        Check(stored == plain with { Title = "웹", Action = "none", Target = "", Double = new("widget", "memo") },
            "An unfinished main action becomes none and an unfinished long press is dropped; finished parts stay.");
        store.SetKey(home, 3, stored);
        var partial = sequence with { Steps = Steps(new("widget", "todo"), new("web", "", 200), new("none", "")) };
        Check(partial.ForStorage().Steps!.SequenceEqual([new GeuttunDeckStep("widget", "todo")]), "Unfinished sequence steps are left out.");
        Check(sequence.ForStorage() == sequence && plain.ForStorage() == plain, "Finished keys are stored unchanged.");
        Check((sequence with { Steps = Steps(new GeuttunDeckStep("web", "")) }).ForStorage() is { Action: "none", Steps: null },
            "A sequence with no finished step is stored as no action.");
        store.SetKey(home, 3, null);

        // Deleting a page removes every link to it but keeps the rest of the key.
        var removed = store.RemovePage(other).Pages.Single(p => p.Id == home).Keys[1];
        Check(removed.Action == "sequence" && removed.Steps!.Count == 2 && removed.Double == null && removed.Hold == sequence.Hold,
            "Deleting a page drops only the steps and press variants that opened it.");
        store.ApplyHistory(redo: false, store.Read());

        // Duplicating a profile remaps page links in steps and press variants too.
        var state = store.Read();
        var original = store.ActiveProfile(state);
        var duplicated = store.DuplicateProfile(original, "복제");
        var pages = duplicated.Pages.Select(p => p.Id).ToHashSet();
        var mapped = duplicated.Pages.SelectMany(p => p.Keys.Values).Single(k => k.Action == "sequence");
        Check(mapped.PageLinks().Any() && mapped.PageLinks().All(pages.Contains), "Copied profiles link to their own pages.");

        // Per-app profiles.
        var copyId = store.ActiveProfile(duplicated);
        Check(GeuttunDeckStore.AppName(@"C:\Program Files\Microsoft VS Code\Code.exe") == "code.exe" &&
            GeuttunDeckStore.AppName("notes.txt") == null && GeuttunDeckStore.AppName("..exe") == null, "Program names are normalised.");
        var withApps = store.SetProfileApps(copyId, ["Code.exe", @"C:\Tools\code.exe", "chrome.exe"]);
        Check(store.ProfileApps(withApps, copyId).SequenceEqual(["code.exe", "chrome.exe"]) &&
            store.ProfileForApp(withApps, "CODE.EXE") == copyId && store.ProfileForApp(withApps, "notepad.exe") == null,
            "A profile owns the programs it lists.");
        try { store.SetProfileApps(original, ["chrome.exe"]); Check(false, "A program belongs to one profile."); }
        catch (InvalidOperationException) { }
        var paused = store.SetAutoProfilesPaused(true);
        Check(store.ProfileForApp(paused, "code.exe") == null && store.SetAutoProfilesPaused(false).AutoProfilesPaused == null,
            "Pausing stops switching and resuming clears the flag.");

        // Without any extension left the file returns to version 2.
        store.SetProfileApps(copyId, []);
        store.SelectProfile(original);
        store.RemoveProfile(copyId);
        var page = store.Read().Pages.Single(p => p.Id == home);
        store.SetKey(home, 1, null);
        Check(FileVersion() == 2, $"Removing the last extension returns the file to version 2 (saw {FileVersion()}).");
        Check(page.Keys.ContainsKey(2), "Audio keys alone keep version 2: older apps refuse their unknown action without dropping it.");
    }

    private static void Reject(Action action, string message)
    {
        try { action(); }
        catch (ArgumentException) { return; }
        throw new InvalidOperationException(message);
    }

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}
