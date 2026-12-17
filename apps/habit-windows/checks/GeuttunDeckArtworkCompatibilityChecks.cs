using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ProPig.Habits;

internal static class GeuttunDeckArtworkCompatibilityChecks
{
    // The original XL GIF fixture. Red for 70 ms and green for 120 ms.
    private const string TwoFrameGif = "R0lGODlhAQABAIAAAP8AAAD/ACH5BAQHAAAALAAAAAABAAEAAAICRAEAIfkEBAwAAAAsAAAAAAEAAQAAAgJMAQA7";
    private const string LoopingGif = "R0lGODlhAQABAIAAAP8AAAD/ACH/C05FVFNDQVBFMi4wAwEAAAAh+QQEBwAAACwAAAAAAQABAAACAkQBACH5BAQMAAAALAAAAAABAAEAAAICTAEAOw==";
    private const string Profile = "fixture-profile";
    private const string ArtPage = "page-3";

    internal static bool TryRun(string[] args)
    {
        if (args is ["--xl-artwork-compat"]) Run();
        else if (args is ["--xl-artwork-compat-child"]) DesktopLayerChecks.RunSta(RunChild);
        else return false;
        return true;
    }

    internal static void Run() => DesktopLayerChecks.RunOnFixtureDesktop("--xl-artwork-compat-child");

    private static void RunChild()
    {
        Check(DesktopLayerChecks.OnFixtureDesktop(), "The artwork fixture needs its private desktop.");
        var root = Directory.CreateTempSubdirectory("propig-xl-artwork-");
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        try
        {
            app.Resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/ProPig.Habits;component/HabitTheme.xaml")
            });
            _ = new WidgetThemeResources(app);
            CheckImageReuse(root.FullName);
            CheckHistoricalLayout(root.FullName);
            CheckGroupFormats(root.FullName);
            CheckDamagedArt(root.FullName);
            CheckVisibleKeys(root.FullName);
        }
        finally
        {
            app.Shutdown();
            var path = Path.GetFullPath(root.FullName);
            if (!string.Equals(Path.GetDirectoryName(path), Path.TrimEndingDirectorySeparator(Path.GetTempPath()), StringComparison.OrdinalIgnoreCase) ||
                !root.Name.StartsWith("propig-xl-artwork-", StringComparison.Ordinal) || root.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("Unexpected temporary artwork fixture path.");
            root.Delete(recursive: true);
        }
        Console.WriteLine("PASS XL artwork compatibility: previous layouts and profile transfers, damaged optional images, key frames and window lifetime.");
    }

    // Fixed wire fields deliberately use the numbering of the two earlier releases.
    // Four pages with 7, 3, 31 and 17 assigned slots exercise an affected layout's shape.
    private static JsonObject OldLayout()
    {
        var pages = new JsonArray();
        int[] counts = [7, 3, 31, 17];
        for (int page = 1; page <= counts.Length; page++)
        {
            var slots = new JsonObject();
            for (int slot = 0; slot < counts[page - 1]; slot++)
            {
                var key = new JsonObject
                {
                    ["Title"] = $"Example {page}-{slot}", ["Action"] = "web",
                    ["Target"] = $"https://fixture.invalid/{page}/{slot}", ["Color"] = "#234455", ["Icon"] = "star"
                };
                if (page == 3 && slot is 0 or 24 or 29) key["Image"] = TwoFrameGif;
                slots[slot.ToString(System.Globalization.CultureInfo.InvariantCulture)] = key;
            }
            pages.Add(new JsonObject { ["Id"] = $"page-{page}", ["Name"] = $"Page {page}", ["Keys"] = slots });
        }
        return new JsonObject
        {
            ["Version"] = 5, ["ActivePageId"] = ArtPage, ["Pages"] = pages, ["ActiveProfileId"] = Profile,
            ["Profiles"] = new JsonArray(new JsonObject { ["Id"] = Profile, ["Name"] = "Original" })
        };
    }

    private static GeuttunDeckStore Seed(string root, string owner, JsonObject fixture)
    {
        var store = new GeuttunDeckStore(root, owner, GeuttunDeckKind.XL, widgetCatalog: LegacyWidgetFixtures.Catalog);
        Directory.CreateDirectory(Path.GetDirectoryName(store.FilePath)!);
        File.WriteAllText(store.FilePath, fixture.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        return store;
    }

    private static JsonNode Slot(JsonObject layout, int pageIndex, string slot) => layout["Pages"]![pageIndex]!["Keys"]![slot]!;
    private static GeuttunDeckPage Art(GeuttunDeckState state) => state.Pages.Single(p => p.Id == ArtPage);
    private static bool HasGif(GeuttunDeckState state) => state.Pages.SelectMany(p => p.Keys.Values).Any(k => k.Image == TwoFrameGif);
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static WeakReference<string> ReadOldImage(GeuttunDeckStore deck)
    {
        var image = Art(deck.Read()).Keys[7].Image!;
        Check(image.Length > 19_000, "The test needs the previous large image.");
        return new(image);
    }

    private static void CheckImageReuse(string root)
    {
        // Deliberately give two long values the same length and middle bytes.
        // A legacy, unreadable thumbnail must be preserved in its original slot.
        var input = OldLayout();
        string first = "+" + new string('a', 19_000) + "z";
        string second = first[..^1] + "y";
        Slot(input, 2, "7")["Image"] = first;
        var deck = Seed(root, "first-image-owner", input);
        var other = Seed(root, "second-image-owner", input);
        var before = File.ReadAllBytes(deck.FilePath);
        var time = File.GetLastWriteTimeUtc(deck.FilePath);
        var start = Art(deck.Read()).Keys[7];
        var again = Art(deck.Read()).Keys[7];
        Check(start.Image == first && ReferenceEquals(start.Image, again.Image) && !ReferenceEquals(start, again),
            "An unchanged embedded image can reuse its text, never a mutable layout or a key.");
        var separate = Art(other.Read()).Keys[7];
        Check(separate.Image == first && !ReferenceEquals(separate.Image, start.Image) &&
            File.ReadAllBytes(deck.FilePath).SequenceEqual(before), "Each account reads its own file without rewriting it.");

        Slot(input, 2, "7")["Image"] = second;
        Slot(input, 2, "7")["Title"] = "Example 3-X";
        File.WriteAllText(deck.FilePath, input.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        File.SetLastWriteTimeUtc(deck.FilePath, time);
        Check(new FileInfo(deck.FilePath).Length == before.Length, "The fixture should preserve file length.");
        var updated = Art(deck.Read()).Keys[7];
        Check(updated.Title == "Example 3-X" && updated.Image == second && start.Image == first &&
            Art(other.Read()).Keys[7].Image == first, "A same-size replacement must win even when the sample matches.");

        Slot(input, 2, "8")["Image"] = first;
        File.WriteAllText(deck.FilePath, input.ToJsonString());
        var both = Art(deck.Read());
        Check(both.Keys[7].Image == second && both.Keys[8].Image == first,
            "A candidate collision must never change a different key.");
        var repeated = Art(deck.Read());
        Check(ReferenceEquals(both.Keys[7].Image, repeated.Keys[7].Image) &&
            ReferenceEquals(both.Keys[8].Image, repeated.Keys[8].Image),
            "Two different, unchanged pictures with the same sample should not evict each other on every read.");
        File.WriteAllBytes(deck.FilePath, before[..^2]);
        try
        {
            deck.Read();
            throw new InvalidOperationException("A truncated profile unexpectedly succeeded.");
        }
        catch (JsonException) { }
        File.WriteAllBytes(deck.FilePath, before);
        Check(Art(deck.Read()).Keys[7].Image == first, "An earlier read never masks a broken file or a recovery.");
        Slot(input, 2, "8").AsObject().Remove("Image");
        var retired = Seed(root, "replaced-image", input);
        var previous = ReadOldImage(retired);
        File.WriteAllText(retired.FilePath, OldLayout().ToJsonString());
        Check(Art(retired.Read()).Keys[7].Image == null, "A removed image must not return on reload.");
        GC.Collect();
        Check(!previous.TryGetTarget(out _), "An unused image must not be kept alive by its reader.");
        GC.KeepAlive(retired);
        Console.WriteLine("PASS artwork text reuse, same-size collision, changed title, separate accounts, recovery and release.");
    }

    private static void CheckHistoricalLayout(string root)
    {
        // These repository fixtures span 128-144px and 102,042-185,469 bytes.
        var layout = OldLayout();
        var pictures = new Dictionary<int, string>();
        foreach (var (slot, name) in new[] { (0, "google"), (24, "youtube"), (29, "propig") })
        {
            using var input = typeof(GeuttunDeckArtworkCompatibilityChecks).Assembly.GetManifestResourceStream($"DeckFixture.{name}.gif")
                ?? throw new InvalidOperationException($"Missing public fixture {name}.");
            using var bytes = new MemoryStream();
            input.CopyTo(bytes);
            Check(bytes.Length > 48 * 1024, "The legacy fixture must exceed the old static PNG limit.");
            pictures[slot] = Convert.ToBase64String(bytes.ToArray());
            Check(GeuttunDeckArtwork.LoadKeyImage(pictures[slot])?.Animation?.KeyFrames.Count == (name == "propig" ? 32 : 48),
                $"All original frames of the {name} key must be available.");
            Slot(layout, 2, slot.ToString(System.Globalization.CultureInfo.InvariantCulture))["Image"] = pictures[slot];
        }
        var store = Seed(root, "old-gif", layout);
        var before = File.ReadAllBytes(store.FilePath);
        var state = store.Read();
        Check(state.ActiveProfileId == Profile && state.ActivePageId == ArtPage && state.Pages.Count == 4 &&
            state.Pages.Sum(p => p.Keys.Count) == 58 && pictures.All(k => Art(state).Keys[k.Key].Image == k.Value),
            "The three GIFs must not prevent the other 55 keys or any of the four pages from loading.");
        Check(File.ReadAllBytes(store.FilePath).SequenceEqual(before), "Inspecting an older layout must not normalize or rewrite it.");
        var decoded = GeuttunDeckArtwork.LoadKeyImage(TwoFrameGif);
        Check(decoded?.Animation is { KeyFrames.Count: 2 } timeline &&
            timeline.KeyFrames[0].KeyTime.TimeSpan == TimeSpan.Zero &&
            timeline.KeyFrames[1].KeyTime.TimeSpan == TimeSpan.FromMilliseconds(70) &&
            timeline.Duration.TimeSpan == TimeSpan.FromMilliseconds(190), "Both original GIF frame delays must survive decoding.");
        state = store.RenameProfile(Profile, "Renamed");
        Check(state.Version == 5 && pictures.All(k => Art(state).Keys[k.Key].Image == k.Value),
            "GIF-only state keeps its compatible version and original GIF bytes.");
        var copy = RoundTrip(root, "gif-only", store, 4);
        var copiedArt = copy.Pages.Single(p => p.Name == "Page 3");
        Check(copy.Pages.Count == 4 && copy.Pages.Sum(p => p.Keys.Count) == 58 &&
            pictures.All(k => copiedArt.Keys[k.Key].Image == k.Value), "The previous GIF profile can be transferred intact.");
    }

    private static void CheckGroupFormats(string root)
    {
        var onlyGroups = new GeuttunDeckStore(root, "old-group", GeuttunDeckKind.XL, widgetCatalog: LegacyWidgetFixtures.Catalog);
        var original = onlyGroups.Read();
        var groupOnly = onlyGroups.CreateGroup(onlyGroups.ActiveProfile(original), original.ActivePageId,
            new Dictionary<int, GeuttunDeckKey?> { [15] = null });
        Check(groupOnly.Version == 5 && RoundTrip(root, "group-only", onlyGroups, 4).Pages.Count(p => p.IsGroup) == 1,
            "Group-only layouts keep the other existing meaning of version 5.");

        var mixed = Seed(root, "combined", OldLayout());
        var old = mixed.Read();
        var grouped = mixed.CreateGroup(Profile, ArtPage, new Dictionary<int, GeuttunDeckKey?> { [24] = Art(old).Keys[24] });
        var child = grouped.Pages.Single(p => p.IsGroup);
        Check(grouped.Version == 6 && Art(grouped).Keys[24].Target == child.Id && child.Keys[1].Image == TwoFrameGif,
            "Grouping a GIF retains the picture in the child and advances the stored format.");
        var page = RoundTrip(root, "group-and-gif", mixed, 5);
        var copiedChild = page.Pages.Single(p => p.IsGroup);
        Check(copiedChild.Id != child.Id && copiedChild.Keys[1].Image == TwoFrameGif &&
            page.Pages.SelectMany(p => p.Keys.Values).Single(k => k.Action == "group").Target == copiedChild.Id &&
            page.Version == 6, "Portable form remaps the linked group while keeping its animation and both capabilities.");

        var switched = mixed.AddProfile("Another");
        Check(switched.Version == 6 && switched.Profiles!.Single(p => p.Id == Profile).Pages!.Any(p => p.IsGroup),
            "Opening a clean profile must retain format 6 for inactive mixed content.");
        Check(HasGif(mixed.SelectProfile(Profile)), "Switching back restores all linked artwork.");
    }

    private static GeuttunDeckState RoundTrip(string root, string name, GeuttunDeckStore store, int expectedPortableVersion, int expectedOmissions = 0)
    {
        var path = Path.Combine(root, name + ".geuttun-xl.json");
        Check(GeuttunDeckTransfer.Write(path, store, () => true) == expectedOmissions,
            "The export notice must count exactly the unreadable pictures in this copy.");
        Check(JsonNode.Parse(File.ReadAllBytes(path))!["Version"]!.GetValue<int>() == expectedPortableVersion,
            $"Wrong portable version for {name}.");
        var portable = GeuttunDeckTransfer.Read(path);
        var target = new GeuttunDeckStore(root, "target-" + name, GeuttunDeckKind.XL, widgetCatalog: LegacyWidgetFixtures.Catalog);
        target.AddImportedProfile(portable.Name, portable.Pages, portable.ActivePageId);
        return target.Read();
    }

    private static void CheckDamagedArt(string root)
    {
        // A near-complete GIF lacking its end marker, and an unsupported image format.
        var truncated = Convert.ToBase64String(Convert.FromBase64String(TwoFrameGif)[..^1]);
        const string unsupported = "UklGRhQAAABXRUJQVlA4IAMAAAAwMDA=";
        var data = OldLayout();
        Slot(data, 2, "1")["Image"] = truncated;
        Slot(data, 2, "2")["Image"] = unsupported;
        Slot(data, 2, "3")["Image"] = new JsonObject { ["codec"] = "future", ["revision"] = 2 };
        var store = Seed(root, "damaged", data);
        var bytes = File.ReadAllBytes(store.FilePath);
        string RawObject()
        {
            using var json = JsonDocument.Parse(File.ReadAllBytes(store.FilePath));
            return json.RootElement.GetProperty("Pages")[2].GetProperty("Keys").GetProperty("3").GetProperty("Image").GetRawText();
        }
        var rawObject = RawObject();
        var read = store.Read();
        Check(read.Pages.Count == 4 && Art(read).Keys[1].Image == truncated && Art(read).Keys[2].Image == unsupported &&
            File.ReadAllBytes(store.FilePath).SequenceEqual(bytes), "Optional stored art fails independently and reading preserves the file byte for byte.");
        var saved = store.RenameProfile(Profile, "Safe rename");
        var backup = store.ListSnapshots().Single(snapshot => snapshot.IsActive && snapshot.ProfileId == Profile);
        var page = Art(store.Read());
        Check(Art(saved).Keys[1].Target == "https://fixture.invalid/3/1" && page.Keys[1].Image == truncated &&
            page.Keys[2].Image == unsupported && page.Keys[24].Image == TwoFrameGif && RawObject() == rawObject,
            "An unrelated save retains the original strings, optional JSON object and launch action.");
        var beforeReject = File.ReadAllBytes(store.FilePath);
        Reject(() => store.SetKey(ArtPage, 7, page.Keys[7] with { Image = truncated }));
        Reject(() => store.AddImportedProfile("Invalid external image", saved.Pages, ArtPage));
        Check(File.ReadAllBytes(store.FilePath).SequenceEqual(beforeReject), "Failed edits and imports must not perform a partial write.");
        var repaired = RoundTrip(root, "damaged-export", store, 4, expectedOmissions: 3);
        var repairedArt = repaired.Pages.Single(p => p.Name == "Page 3");
        Check(repairedArt.Keys[1] is { Image: null, Action: "web" } && repairedArt.Keys[2].Image == null && repairedArt.Keys[3].Image == null &&
            repairedArt.Keys[0].Image == TwoFrameGif && File.ReadAllBytes(store.FilePath).SequenceEqual(beforeReject),
            "An export replaces just the broken pictures in the copy, preserving the original.");
        var restored = store.RestoreSnapshot(backup);
        var recovered = restored.Pages.Single(p => p.Name == "Page 3");
        Check(recovered.Keys[1].Image == null && recovered.Keys[2].Image == null && recovered.Keys[29].Image == TwoFrameGif &&
            restored.Profiles!.Single(p => p.Id == Profile).Pages!.Single(p => p.Id == ArtPage).Keys[1].Image == truncated,
            "A snapshot recovers the usable keys separately while the original profile keeps its stored image.");

        foreach (var reason in new[] { "future", "target", "missing-target" })
        {
            var invalid = OldLayout();
            if (reason == "future") invalid["Version"] = 9876;
            else if (reason == "missing-target") Slot(invalid, 2, "2").AsObject().Remove("Target");
            else Slot(invalid, 2, "2")["Target"] = "file:///never-open";
            var bad = Seed(root, reason, invalid);
            var original = File.ReadAllBytes(bad.FilePath);
            Reject(() => bad.Read());
            Reject(() => bad.AddPage("New"));
            Check(File.ReadAllBytes(bad.FilePath).SequenceEqual(original), "Unsupported versions and invalid actions still block mutation.");
        }
    }

    private static void Reject(Action action)
    {
        try { action(); }
        catch (Exception e) when (e is InvalidDataException or ArgumentException) { return; }
        throw new InvalidOperationException("Invalid input unexpectedly succeeded.");
    }

    private static void CheckVisibleKeys(string root)
    {
        var data = OldLayout();
        Slot(data, 2, "0")["Image"] = LoopingGif;
        Slot(data, 2, "1")["Image"] = "unreadable";
        var store = Seed(root, "render", data);
        var deck = new GeuttunDeckView(store, () => true, _ => throw new Exception("A fixture key ran during display."));
        var host = new Window { Width = 880, Height = 560, Content = deck, ShowInTaskbar = false };
        var keys = (UniformGrid)deck.FindName("Keys");
        try
        {
            host.Show();
            Pump();
            var face = Visuals<Image>((Button)keys.Children[0]).Single(image => image.Source is BitmapSource { PixelWidth: 1, PixelHeight: 1 });
            var fallback = (Button)keys.Children[1];
            Check(fallback.IsEnabled && Visuals<TextBlock>(fallback).Any(t => t.Text.Contains("Example 3-1", StringComparison.Ordinal)) &&
                !Visuals<Image>(fallback).Any(i => i.Source is BitmapSource { PixelWidth: 1, PixelHeight: 1 }),
                "A damaged icon keeps its fallback key, caption and activation surface beside a playable GIF.");
            var motion = GeuttunDeckBrandFace.MotionAllowed(SystemParameters.HighContrast, SystemParameters.ClientAreaAnimation);
            var colors = new HashSet<int>();
            var clock = Stopwatch.StartNew();
            do
            {
                Pump();
                var rgb = new byte[3];
                new FormatConvertedBitmap((BitmapSource)face.Source, PixelFormats.Rgb24, null, 0).CopyPixels(rgb, 3, 0);
                colors.Add(rgb[0] << 16 | rgb[1] << 8 | rgb[2]);
                if (!motion || colors.Count >= 2) break;
                Thread.Sleep(12);
            } while (clock.Elapsed < TimeSpan.FromSeconds(3));
            Check(colors.Contains(0xff0000) && (!motion || colors.SetEquals([0xff0000, 0x00ff00])),
                "The visible key must show the red and green GIF frames, or its red poster with reduced motion.");
            host.Hide();
            Pump();
            Check(!DependencyPropertyHelper.GetValueSource(face, Image.SourceProperty).IsAnimated, "Hiding the window stops its key frame clock.");
            host.Show();
            Pump();
            var selected = Visuals<Image>((Button)keys.Children[0]).Single(i => i.Source is BitmapSource { PixelWidth: 1, PixelHeight: 1 });
            store.SelectPage("page-2");
            deck.ReloadProfiles();
            Pump();
            Check(!selected.IsLoaded && !DependencyPropertyHelper.GetValueSource(selected, Image.SourceProperty).IsAnimated,
                "Switching pages releases the previous animated face and stops its clock.");
        }
        finally { host.Close(); }
    }

    private static IEnumerable<T> Visuals<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T value) yield return value;
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
            foreach (var child in Visuals<T>(VisualTreeHelper.GetChild(root, index))) yield return child;
    }

    private static void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
}
