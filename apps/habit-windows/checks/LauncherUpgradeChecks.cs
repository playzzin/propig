using System.IO;
using System.Text.Json;
using System.Windows;
using ProPig.Habits;

// Keep this fixture buildable against the supported previous release as well as this branch.
// All reads, writes and simulated corruption use a disposable fixture account.
internal static class LauncherUpgradeChecks
{
    private static void Pass(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
        Console.WriteLine("PASS " + message);
    }

    internal static void Run()
    {
        if (!DesktopLayerChecks.OnFixtureDesktop()) throw new InvalidOperationException();
        var app = new Application();
        var root = Directory.CreateTempSubdirectory("geuttun-upgrade-");
        try
        {
            Create(root.FullName);
            Verify(root.FullName);
            Recover(root.FullName);
            Verify(root.FullName);
        }
        finally { app.Shutdown(); root.Delete(true); }
    }

    private static QuickLauncherStore Open(string root) => new(root, "fixture-upgrade");

    internal static void Create(string root)
    {
        var store = Open(root);
        if (File.Exists(store.FilePath)) throw new InvalidOperationException();
        var state = store.AddProfile(0, "개발");
        state = store.SetProfileMascot(state.Revision, "geuttun-wave");
        state = store.LinkProfileApp(state.Revision, state.ActiveProfileId, "Code.exe", true);
        using var stream = Application.GetResourceStream(new Uri(
            "pack://application:,,,/ProPig.Habits;component/Assets/Launcher/geuttun-wave.png"))!.Stream;
        var item = new LauncherItem("프로젝트", "app", @"C:\Fixture\Code.exe")
            { DeckImage = GeuttunDeckStoredArtwork.FromText(GeuttunDeckArtwork.Import(stream)) };
        var library = store.LinkedDeck;
        var page = library.LinkPages().First(p => p.Vacant.Length > 0);
        var frame = new WorkspaceFrame(new string('a', 32), .08, .15, .8, .7, 1);
        var seat = new WorkspaceSeat(LauncherWorkspace.Key(item), LauncherWorkspace.Digest("project"), frame, "왼쪽", @"C:\Fixture\Project");
        var plan = new LauncherWorkspace(LauncherWorkspace.Here, "★", [seat], 0,
            new(page.Profile, page.Page, frame, "보조"), true);
        state = store.SaveWorkspace(state.Revision, null, 7, "개발 시작", [item], plan);
        var group = state.Groups.Single();
        store.LinkToDeck(state.Revision, state.ActiveProfileId, group.Id, page, page.Vacant[0], false);
        LauncherPreferences.For(store, p =>
        {
            p.Last = state.ActiveProfileId + "/" + group.Id;
            p.Signature = LauncherWorkspace.Signature(group);
        });
        Pass(!File.ReadAllText(store.FilePath).Contains("ConfirmWindow"), "ordinary workspace keeps the earlier seat schema");
    }

    internal static void Verify(string root)
    {
        var store = Open(root);
        var library = store.LinkedDeck;
        var before = File.ReadAllBytes(store.FilePath);
        var deck = File.ReadAllBytes(library.FilePath);
        var prefs = LauncherPreferences.For(store);
        var ids = prefs.Last!.Split('/');
        var original = store.LinkedProfile(ids[0]);
        var group = original.Groups.Single();
        Pass(group.Id == ids[1] && group.Slot == 7 && group.Items[0].ValidImage != null &&
            original.ProfileMascot == "geuttun-wave" && LauncherWorkspace.Signature(group) == prefs.Signature &&
            library.UsesLauncherGroup(prefs.Last), "original workspace signature, mascot, key link, slot and embedded image survived reopening");
        Pass(before.SequenceEqual(File.ReadAllBytes(store.FilePath)) && deck.SequenceEqual(File.ReadAllBytes(library.FilePath)),
            "opening either profile leaves both files byte-identical");
    }

    internal static void Recover(string root)
    {
        var store = Open(root);
        var state = store.Read();
        var original = state.Groups.Single();
        var spare = store.AddProfile(state.Revision, "복원 전");
        var backup = store.BackupDates().First();
        var copy = store.RestoreBackup(spare.Revision, backup, state.ActiveProfileId);
        var group = copy.Groups.Single();
        Pass(copy.ActiveProfileId != state.ActiveProfileId && group.Id != original.Id && group.Slot == original.Slot &&
            group.Items.SequenceEqual(original.Items) && copy.ProfileMascot == state.ProfileMascot &&
            JsonSerializer.Serialize(group.Workspace) == JsonSerializer.Serialize(original.Workspace),
            "local recovery keeps artwork, project and companion deck placement under fresh IDs");
        Pass(copy.Profiles.Single(p => p.Id == copy.ActiveProfileId).Apps.Count == 0 &&
            !store.LinkedDeck.UsesLauncherGroup(copy.ActiveProfileId + "/" + group.Id) &&
            store.LinkedDeck.UsesLauncherGroup(state.ActiveProfileId + "/" + original.Id),
            "restoring a backup does not take over old app bindings or keys");
        var bytes = File.ReadAllBytes(store.FilePath);
        // Recent copies moved into their own folder; the previous release keeps them beside it.
        var backups = GeuttunDeckSnapshots.FolderFor(store.FilePath);
        var corrupt = Directory.GetFiles(backups, "*.json", SearchOption.AllDirectories)
            .First(path => Path.GetDirectoryName(path) != Path.Combine(backups, "daily"));
        var saved = File.ReadAllBytes(corrupt);
        try
        {
            File.WriteAllText(corrupt, "{");
            try
            {
                var bad = store.BackupDates().Single(t =>
                {
                    try { store.BackupProfiles(t); return false; }
                    catch (JsonException) { return true; }
                });
                store.RestoreBackup(copy.Revision, bad, state.ActiveProfileId);
                throw new Exception("corrupt snapshot accepted");
            }
            catch (JsonException) { }
            Pass(bytes.SequenceEqual(File.ReadAllBytes(store.FilePath)), "damaged backup cannot overwrite live profile");
        }
        finally { File.WriteAllBytes(corrupt, saved); }
        try { store.RestoreBackup(spare.Revision, backup, state.ActiveProfileId); throw new Exception("stale recovery succeeded"); }
        catch (InvalidOperationException) { }
        Pass(bytes.SequenceEqual(File.ReadAllBytes(store.FilePath)), "stale recovery leaves the current file intact");
        var export = Path.Combine(root, "sharing" + QuickLauncherStore.ProfileExtension);
        store.ExportProfile(export, copy.Revision, QuickLauncherSkins.DefaultMascot, () => true);
        var shared = QuickLauncherStore.InspectProfile(export).Groups.Single();
        Pass(shared.Workspace is { Deck: null, SwitchTo: null } w && w.Seats[0]?.Project == null,
            "portable profiles still omit the private project and deck associations");
    }
}
