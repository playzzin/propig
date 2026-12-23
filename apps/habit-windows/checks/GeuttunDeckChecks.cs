using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ProPig.Habits;

internal static class GeuttunDeckChecks
{
    internal static void Run()
    {
        GeuttunDeckProfileChecks.Run();
        GeuttunDeckLegacyProfileChecks.Run();
        GeuttunDeckExperienceChecks.Run();
        GeuttunDeckRegistrationChecks.Run();
        GeuttunDeckDropTargetChecks.Run();
        GeuttunXLStarterChecks.Run();
        var root = Directory.CreateTempSubdirectory("propig-deck-check-");
        try
        {
            CheckModel(root.FullName);
            CheckEarlierLayouts(root.FullName);
            CheckAccountCleanup(root.FullName);
            // WPF image codecs may require an STA even when the default console checks run on a worker.
            Exception? failure = null;
            var worker = new Thread(() =>
            {
                try { CheckArtwork(root.FullName); }
                catch (Exception error) { failure = error; }
            });
            worker.SetApartmentState(ApartmentState.STA);
            worker.Start();
            worker.Join();
            if (failure != null) throw new InvalidOperationException("Deck artwork check failed.", failure);
        }
        finally { root.Delete(recursive: true); }
        Console.WriteLine("PASS independent XL model and account layouts, key editing, local actions, safe stale clicks and embedded artwork.");
    }

    private static void CheckEarlierLayouts(string root)
    {
        var path = Path.Combine(root, "old-window-state");
        Directory.CreateDirectory(path);
        var old = new DesktopLayout
        {
            GuestWidgets = ["mirabox", "geuttun-xl", "mirabox-n4"],
            OpenWidgets = { ["fixture-account"] = ["mirabox-n4"] },
            Placements = { ["mirabox"] = new() { Left = -400, Width = 550 }, ["geuttun-xl"] = new() { Left = 80, Width = 770 } },
        };
        old.SetRemotePlacement("fixture-account", "mirabox-n4", new() { Width = 610, Height = 390, MonitorAnchor = new("DISPLAY2", 10, 20) });
        var legacy = Directory.CreateDirectory(Path.Combine(path, "WidgetLayouts"));
        File.WriteAllText(Path.Combine(legacy.FullName, "unpackaged.json"), System.Text.Json.JsonSerializer.Serialize(old));
        var store = new WidgetLayoutStore(path, null);
        var migrated = store.ReadOrUpdate();
        Require(migrated.GuestWidgets.SetEquals(["geuttun-xl"]) &&
            (!migrated.OpenWidgets.TryGetValue("fixture-account", out var open) || open.Count == 0) &&
            migrated.FindPlacement("geuttun-xl") is { Left: 80, Width: 770 } &&
            WidgetEntry.ById("geuttun-n4") == null && WidgetEntry.ById("mirabox-n4") == null,
            "Upgrade preserves scoped monitor anchors, and an existing independent window placement wins.");
        store.ReadOrUpdate(layout => WidgetEntry.ById("mirabox")!.SetOpen(layout, null, false));
        Require(!new WidgetLayoutStore(path, null).ReadOrUpdate().GuestWidgets.Contains("geuttun-xl"),
            "A previously closed migrated window must stay closed on the next launch.");
        var device = Guid.NewGuid().ToString("N");
        foreach (var target in new[] { $"press/{device}/23/0", $"press-n4/{device}/23/0", "dock/mira-controls" })
            Require(PcWidgetWindows.ParseTarget(["propig-widgets:" + target]) == null, "Retired hardware actions are never activated.");
        var snapshot = new PcMiraBox(1, 1, 1, 1, [], true, 1);
        var previous = new PcSnapshot(1, 1, new(1, null, null, null, null, null, null, [], null), null, null, snapshot) { MiraboxN4 = snapshot };
        Require(previous.ForSharing(null, new(true, true, true)) is { Mirabox: null, MiraboxN4: null, SharedItems.Mirabox: false },
            "Even old opt-ins cannot publish either deck.");
    }

    private static void CheckAccountCleanup(string root)
    {
        var path = Path.Combine(root, "cleanup");
        GeuttunDeckStore Saved(string? id, GeuttunDeckKind model)
        {
            var deck = new GeuttunDeckStore(path, id, model, widgetCatalog: LegacyWidgetFixtures.Catalog);
            deck.AddPage("저장한 페이지");
            return deck;
        }
        var guest = Saved(null, GeuttunDeckKind.XL);
        var other = Saved("another", GeuttunDeckKind.XL);
        var xl = Saved("member", GeuttunDeckKind.XL);
        var retired = Path.Combine(Path.GetDirectoryName(xl.FilePath)!, "n4.json");
        File.WriteAllText(retired, "legacy account copy");
        var cleanup = new WindowsAccountCleanup(path);
        Require(cleanup.HasCopies("member"), "A stored key layout counts as local account data.");
        var legacy = Directory.CreateDirectory(Path.Combine(path, "MemoWebView", "EBWebView", "Default"));
        var result = cleanup.Run(new(Guid.NewGuid(), "member", DateTimeOffset.UtcNow, Keep: false), anotherKnownOwner: false);
        Require(result.Failed.Length == 0 && result.LegacyRetained && Directory.Exists(legacy.FullName) &&
            !File.Exists(xl.FilePath) && !File.Exists(retired) && File.Exists(other.FilePath) && File.Exists(guest.FilePath),
            "Consented local cleanup removes only this account's decks and keeps guest, other owners and unassigned data.");
    }

    private static void Require(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }

    private static void Reject<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new InvalidOperationException($"Expected {typeof(T).Name}.");
    }

    private static void CheckModel(string root)
    {
        var xl = new GeuttunDeckStore(root, null, GeuttunDeckKind.XL, widgetCatalog: LegacyWidgetFixtures.Catalog);
        var user = new GeuttunDeckStore(root, "guest", GeuttunDeckKind.XL, widgetCatalog: LegacyWidgetFixtures.Catalog);
        var user2 = new GeuttunDeckStore(root, "a/b", GeuttunDeckKind.XL, widgetCatalog: LegacyWidgetFixtures.Catalog);
        Require(xl.Capacity == 32 && new[] {xl.FilePath, user.FilePath, user2.FilePath}.Distinct().Count() == 3,
            "Size and storage are model- and owner-specific, including a user named guest.");
        GeuttunDeckPage Active(GeuttunDeckState s) => s.Pages.Single(p => p.Id == s.ActivePageId);
        var home = Active(xl.Read()).Id;
        string? opened = null;
        var key = new GeuttunDeckKey("내 시스템", "widget", "system", "#125a6c", "chart");
        var page = Active(xl.AddPage("작업"));
        Require(page.Id != home && page.Keys.Count == 0, "New pages start empty and active.");
        xl.SetKey(page.Id, 20, key, null);
        var saved = new GeuttunDeckStore(root, null, GeuttunDeckKind.XL, widgetCatalog: LegacyWidgetFixtures.Catalog);
        var binding = Active(saved.Read()).Keys[20];
        Require(binding.Title == key.Title && binding.Color == "#125A6C", "Title and chosen color survive restart.");
        Require(saved.Run(page.Id, 20, () => true, id => opened = id, binding) == "" && opened == "system",
            "A guest can open a local widget from its saved key.");
        opened = null;
        saved.Run(page.Id, 20, () => false, id => opened = id);
        Require(opened == null, "A switched account or closed view cannot dispatch.");
        Require(!user.Read().Pages.Any(p => p.Id == page.Id), "Model and owner stay isolated.");
        Reject<ArgumentOutOfRangeException>(() => xl.SetKey(home, 32, key));
        Reject<ArgumentOutOfRangeException>(() => xl.SetKey(page.Id, 32, key));

        var replacement = key with { Title = "시계", Target = "clock", Icon = "clock" };
        xl.SetKey(page.Id, 20, replacement, binding);
        saved.Run(page.Id, 20, () => true, id => opened = id, binding);
        Require(opened == null, "A changed slot cannot execute either the old or new action on a stale click.");
        Reject<InvalidOperationException>(() => saved.SetKey(page.Id, 20, null, binding));
        Reject<InvalidOperationException>(() => saved.SwapKeys(page.Id, 20, 21, binding, null));
        var moved = Active(xl.SwapKeys(page.Id, 20, 21));
        Require(!moved.Keys.ContainsKey(20) && moved.Keys[21].Target == "clock", "Moving into an empty key clears the source.");
        Parallel.Invoke(() => xl.SetKey(page.Id, 20, key), () => saved.SetKey(page.Id, 22, key));
        var concurrent = Active(saved.Read());
        Require(concurrent.Keys.Count == 3 && concurrent.Keys.ContainsKey(21), "Concurrent edits on separate keys are merged.");
        var renamed = Active(xl.RenamePage(page.Id, "작업 도구"));
        Require(renamed.Name == "작업 도구" && renamed.Id == page.Id, "Renaming keeps page identity and shortcuts.");

        var next = new GeuttunDeckKey("다음", "next-page", "", "#123456", "arrow");
        xl.SetKey(page.Id, 0, next);
        xl.Run(page.Id, 0, () => true, _ => throw new Exception("Navigation must stay inside the deck."), next);
        Require(Active(saved.Read()).Id == home, "Next page wraps and persists.");
        saved.Run(page.Id, 21, () => true, id => opened = id, renamed.Keys[21]);
        Require(opened == null, "The old page cannot launch while a different page is active.");
        xl.SelectPage(page.Id);
        xl.RemovePage(page.Id);
        Reject<InvalidOperationException>(() => saved.SetKey(page.Id, 3, key));
        var last = Active(xl.Read());
        foreach (var other in xl.Read().Pages.Where(p => p.Id != last.Id)) xl.RemovePage(other.Id);
        Reject<InvalidOperationException>(() => xl.RemovePage(last.Id));
        Reject<ArgumentException>(() => xl.SetKey(last.Id, 2, key with { Target = "press/anything" }));
        Reject<ArgumentException>(() => xl.SetKey(last.Id, 2, key with { Action = "web", Target = "file:///c:/local" }));
        Reject<ArgumentException>(() => xl.SetKey(last.Id, 2, key with { Action = "app", Target = @"\\fixture.invalid\share\app.exe" }));
        Reject<ArgumentException>(() => xl.SetKey(last.Id, 2, key with { Action = "app", Target = Path.Combine(root, "a.cmd") }));
        Reject<ArgumentException>(() => xl.SetKey(last.Id, 2, key with { Color = "bad" }));
        var external = key with { Title = "문서", Action = "web", Target = "https://example.invalid/", Icon = "globe" };
        xl.SetKey(last.Id, 2, external);
        xl.SetKey(last.Id, 3, key with { Action = "folder", Target = root, Icon = "folder" });
        Require(Active(saved.Read()).Keys[2].Target == external.Target, "A selected local folder and web address survive reload.");
        xl.SetKey(last.Id, 2, null);
        Require(!Active(saved.Read()).Keys.ContainsKey(2), "Clearing a key persists.");

        Directory.CreateDirectory(Path.GetDirectoryName(user.FilePath)!);
        const string future = """{"Version":2,"ActivePageId":"home","Pages":[]}""";
        File.WriteAllText(user.FilePath, future);
        Reject<InvalidDataException>(() => user.AddPage("새 페이지"));
        Require(File.ReadAllText(user.FilePath) == future, "A newer layout version must not be overwritten.");
    }

    private static void CheckArtwork(string root)
    {
        const int width = 224, height = 112;
        var pixels = new byte[width * height * 3];
        Array.Fill(pixels, (byte)164);
        var source = BitmapSource.Create(width, height, 96, 96, PixelFormats.Rgb24, null, pixels, width * 3);
        foreach (var (ext, encoder) in new (string, BitmapEncoder)[] { (".png", new PngBitmapEncoder()), (".jpg", new JpegBitmapEncoder()) })
        {
            var path = Path.Combine(root, "picture" + ext);
            encoder.Frames.Add(BitmapFrame.Create(source));
            using (var stream = File.Create(path)) encoder.Save(stream);
            var encoded = GeuttunDeckArtwork.Import(path);
            var xl = new GeuttunDeckStore(root, "artwork", GeuttunDeckKind.XL, widgetCatalog: LegacyWidgetFixtures.Catalog);
            var id = xl.Read().ActivePageId;
            xl.SetKey(id, 5, new("그림", "widget", "system", "#123456", "grid", encoded));
            File.Delete(path);
            var persisted = new GeuttunDeckStore(root, "artwork", GeuttunDeckKind.XL, widgetCatalog: LegacyWidgetFixtures.Catalog).Read();
            var rendered = GeuttunDeckArtwork.Preview(persisted.Pages.Single(p => p.Id == id).Keys[5].Image);
            Require(rendered is { PixelWidth: 96, PixelHeight: 48 }, "An embedded scaled thumbnail renders without the selected source.");
        }
        Require(GeuttunDeckArtwork.Preview("unrelated text") == null, "Unrecognized icon data does not render.");
    }
}
