using System.IO;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ProPig.Habits;

internal static class GeuttunDeckLegacyProfileChecks
{
    internal static void Run()
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            var test = Directory.CreateTempSubdirectory("propig-xl-legacy-fixture-");
            try { Check(test.FullName); CheckLegacyPictures(test.FullName); }
            catch (Exception ex) { error = ex; }
            finally { test.Delete(recursive: true); }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join();
        if (error != null) throw new InvalidOperationException("XL legacy fixture failed.", error);
        Console.WriteLine("PASS selected offline XL profile import, editable inactive plugins, shortcuts, thumbnails, validation and source preservation.");
    }

    private static void CheckLegacyPictures(string test)
    {
        var root = Directory.CreateDirectory(Path.Combine(test, "art.sdProfile")).FullName;
        var images = Directory.CreateDirectory(Path.Combine(root, "Images")).FullName;
        var actions = new Dictionary<string, object>();
        void Add(int slot, string name, string site = "example.invalid") => actions[$"{slot},0"] = new
        {
            UUID = "com.hotspot.streamdock.system.website", Settings = new { path = "https://" + site + "/", openInBrowser = true },
            States = new[] { new {Title = "이미지", Image = name} }
        };
        int index = 0;
        foreach (var (brand, host) in new[] { ("google", "www.google.com"), ("youtube", "www.youtube.com"), ("propig", "propig-63524.web.app") })
        {
            using var original = typeof(GeuttunDeckLegacyProfileChecks).Assembly.GetManifestResourceStream("DeckFixture." + brand + ".gif")!;
            using (var target = File.Create(Path.Combine(images, brand + ".gif"))) original.CopyTo(target);
            Add(index++, brand + ".gif", host);
        }
        var gif = new GifBitmapEncoder();
        BitmapFrame Face(byte r, byte g) => BitmapFrame.Create(BitmapSource.Create(1, 1, 96, 96, PixelFormats.Rgb24, null, new byte[] {r,g,0}, 3));
        gif.Frames.Add(Face(255, 0)); gif.Frames.Add(Face(0, 255));
        using (var target = File.Create(Path.Combine(images, "my.gif"))) gif.Save(target);
        var bmp = new BmpBitmapEncoder(); bmp.Frames.Add(Face(255, 0));
        using (var target = File.Create(Path.Combine(images, "my.bmp"))) bmp.Save(target);
        using (var target = File.Create(Path.Combine(images, "my.ico"))) System.Drawing.SystemIcons.Application.Save(target);
        Add(3, "my.gif", "google.com"); Add(4, "my.bmp"); Add(5, "my.ico"); Add(6, "google.gif");
        Write(Path.Combine(root, "manifest.json"), new {DeviceUUID = "XL", Actions = actions});
        var keys = GeuttunDeckLegacyProfile.Read(root).Pages[0].Keys;
        Require(Enumerable.Range(0, 3).All(i => keys[i].Image == null && GeuttunDeckBrandFace.Brand(keys[i]) != null),
            "The distributed GIFs map to native animations only on the matching web hosts.");
        Require(Enumerable.Range(3, 4).All(i => GeuttunDeckArtwork.IsThumbnail(keys[i].Image)), "GIF, BMP and ICO survive import; own artwork takes priority.");
        var first = new FormatConvertedBitmap(GeuttunDeckArtwork.Preview(keys[3].Image), PixelFormats.Rgb24, null, 0);
        var rgb = new byte[3]; first.CopyPixels(rgb, 3, 0);
        Require(rgb[0] > 220 && rgb[1] < 30, "The original red frame is available as the static poster.");
        // WPF encodes both images without graphic-control extensions. GDI+ reports one frame here.
        var animation = GeuttunDeckArtwork.LoadKeyImage(keys[3].Image)?.Animation;
        Require(animation?.KeyFrames.Count == 2, "Both full-frame images survive a legacy GIF without timing extensions.");
        var second = new FormatConvertedBitmap((BitmapSource)animation!.KeyFrames[1].Value, PixelFormats.Rgb24, null, 0);
        second.CopyPixels(rgb, 3, 0);
        Require(rgb[1] > 220 && rgb[0] < 30, "The second local palette supplies the original green frame.");
        var later = new GeuttunDeckStore(test, "picture-copy", GeuttunDeckKind.XL);
        var data = GeuttunDeckLegacyProfile.Read(root);
        later.AddImportedProfile(data.Name, data.Pages, data.ActivePageId);
        var saved = later.Read(); Require(saved.Pages[0].Keys[5].Image == keys[5].Image, "Copied ICO remains embedded.");
        using var invalid = new MemoryStream(new byte[] {0,0,1,0,200,0,0,0});
        try { GeuttunDeckArtwork.Import(invalid, legacyFormats: true); throw new Exception("Truncated ICO accepted."); } catch (InvalidDataException) { }
    }

    private static void Check(string test)
    {
        var root = Directory.CreateDirectory(Path.Combine(test, "demo.sdProfile")).FullName;
        var child = Directory.CreateDirectory(Path.Combine(root, "profiles", "two.sdProfile")).FullName;
        var images = Directory.CreateDirectory(Path.Combine(root, "Images")).FullName;
        var manifest = Path.Combine(root, "manifest.json");
        var second = Path.Combine(child, "manifest.json");
        var pixels = Enumerable.Repeat((byte)146, 18 * 18 * 3).ToArray();
        var frame = BitmapSource.Create(18, 18, 96, 96, PixelFormats.Rgb24, null, pixels, 18 * 3);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(frame));
        using (var art = File.Create(Path.Combine(images, "owned.png"))) png.Save(art);
        const string type = "com.hotspot.streamdock.";
        static object Key(string uuid, object settings, string? title = null, string? image = null) =>
            new {UUID = uuid, Controller = "Keypad", Settings = settings, States = new[] {new {Title = title, Image = image, BackgroundColor = "#abc123"}}};
        var main = new Dictionary<string, object>
        {
            ["0,0"] = Key(type + "system.website", new {path = "https://example.test/review", openInBrowser = true}),
            ["1,0"] = Key(type + "system.open", new {path = @"C:\Fixture Never Opened\Paint.exe"}),
            ["2,0"] = Key(type + "system.open", new {path = @"C:\Fixture Never Opened\Reports"}),
            ["3,0"] = Key(type + "system.open", new {path = @"C:\Fixture Never Opened\Notes.lnk"}),
            ["4,0"] = Key(type + "system.hotkey", new {Coalesce = true, hotkeyRadioButtonIndex = 0,
                Hotkeys = new[] {new {VKeyCode = 69, VKeyCodes = new[] {69}, KeyCmd = true}}}),
            ["5,0"] = Key(type + "system.open", new {path = @"C:\Windows\System32\cmd.exe", arguments = "/c test"}),
            ["6,0"] = Key(type + "system.website", new {path = "propig-widgets:quick-launcher", openInBrowser = true}),
            ["7,0"] = Key(type + "profile.switchpage", new {ProfileUUID = "demo.sdProfile", PageUUID = "two"}),
            ["0,1"] = Key(type + "profile.nextpage", new {DeviceUUID = "XL"}),
            ["1,1"] = Key(type + "profile.previouspage", new {}),
            ["2,1"] = Key(type + "profile.page", new {ProfileUUID = "foreign", PageUUID = "two"}),
            ["3,1"] = Key("com.local.mirabox.codex.desktop.test", new {}, "테스트 · 미지정", "owned.png"),
            ["4,1"] = Key("com.local.mirabox.github.review", new {}),
            ["5,1"] = Key("third.party.plugin", new {command = "not executed"}, "외부 플러그인", "../external.png"),
            ["6,1"] = new {UUID = type + "system.website", Controller = "Keypad", Settings = new {path = "https://example.test/"},
                Actions = new[] {new {UUID = type + "system.open"}}},
            ["7,1"] = Key(type + "system.website", new {path = "https://user:secret@example.test", openInBrowser = true}),
        };
        Write(manifest, new {DeviceUUID = "XL", Name = "회의용", Pages = new {Current = "two", Pages = new[] {"demo", "two.sdProfile"}}, Actions = main});
        Write(second, new {Name = "두 번째", Actions = new Dictionary<string, object>
            {["7,3"] = Key("plugin", new {}, "마지막 키", "owned.png")}});
        var source = File.ReadAllBytes(manifest);
        var result = GeuttunDeckLegacyProfile.Read(root);
        var reopened = GeuttunDeckLegacyProfile.Read(manifest);
        Require(result.Name == "회의용" && result.Pages.Count == 2 && result.ActivePageId == result.Pages[1].Id &&
            reopened.Pages[0].Keys.Count == 16 && result.Pages[1].Name == "두 번째", "Keep names, page order, current page and 8×4 coordinates.");
        var keys = result.Pages[0].Keys;
        Require(keys[0] is {Action: "web", Title: "example.test"} && keys[1] is {Action: "app", Title: "Paint"} &&
            keys[2].Action == "folder" && keys[3] is {Action: "app", Title: "Notes"} && keys[3].Target.EndsWith(".lnk") &&
            keys[4] is {Action: "hotkey", Target: "Win+E"} && keys[6] is {Action: "widget", Target: "quick-launcher"}, "Plain app, folder, shortcut, web, widget and supported hotkey bindings.");
        Require(keys[7].Action == "page" && keys[7].Target == result.Pages[1].Id && keys[8].Action == "next-page" &&
            keys[9].Action == "previous-page", "Page navigation remains within the chosen profile.");
        Require(new[] {5, 10, 11, 12, 13, 14, 15}.All(i => keys[i] is {Action: "none", Target: ""}) && result.Unassigned == 8,
            "Unsupported controls, compounds, shell targets, credentials and cross-profile routes remain editable without executing.");
        Require(keys[11] is {Title: "테스트 · 미지정", Color: "#ABC123"} && GeuttunDeckArtwork.IsThumbnail(keys[11].Image) &&
            keys[12].Title == "GitHub · review" && keys[13].Image == null && result.Pages[1].Keys[31].Image == keys[11].Image,
            "Preserve caption and colors, thumbnail own artwork including root fallback, never follow image traversal.");
        var codexFolder = Directory.CreateDirectory(Path.Combine(test, "codex.sdProfile")).FullName;
        using var installed = typeof(GeuttunDeckArtwork).Assembly.GetManifestResourceStream("MiraBox.Codex.desktop-design.json")!;
        using var designs = JsonDocument.Parse(installed);
        var catalog = designs.RootElement.EnumerateObject().ToArray();
        Require(catalog.Length == 32, "The shipped reference includes 32 Codex faces.");
        Write(Path.Combine(codexFolder, "manifest.json"), new {DeviceUUID = "XL", Actions = catalog.Select((design, i) =>
            new {Slot = $"{i % 8},{i / 8}", Value = new {UUID = "com.local.mirabox.codex.desktop." + design.Name}}).ToDictionary(x => x.Slot, x => x.Value)});
        var known = GeuttunDeckLegacyProfile.Read(codexFolder);
        for (int n = 0; n < catalog.Length; n++)
        {
            var key = known.Pages[0].Keys[n];
            Require(key is {Action: "none", Target: ""} && key.Title == catalog[n].Value.GetProperty("caption").GetString() &&
                key.Color == catalog[n].Value.GetProperty("accent").GetString()!.ToUpperInvariant() && GeuttunDeckArtwork.IsThumbnail(key.Image),
                "Each known Codex UUID gets its matching embedded caption, accent and thumbnail with no provider action.");
        }
        Require(keys[11].Image == GeuttunDeckArtwork.Import(Path.Combine(images, "owned.png")) &&
            keys[11].Image != known.Pages[0].Keys[Array.FindIndex(catalog, c => c.Name == "test")].Image,
            "A user's own icon takes precedence over the bundled Codex face.");
        Require(File.ReadAllBytes(manifest).AsSpan().SequenceEqual(source), "The selected original is not altered.");
        void Bad(object value) { Write(manifest, value); Reject(() => GeuttunDeckLegacyProfile.Read(root)); }
        Bad(new {DeviceUUID = "N4", Actions = main});
        Bad(new {Version = 99, DeviceUUID = "XL", Actions = main});
        Bad(new {DeviceUUID = "XL", Pages = new {Current = "demo", Pages = new[] {"demo", "DEMO.SDPROFILE"}}, Actions = main});
        Bad(new {DeviceUUID = "XL", Pages = new {Current = "demo", Pages = new[] {"demo", "../escape"}}, Actions = main});
        Bad(new {DeviceUUID = "XL", Pages = new {Current = "absent", Pages = new[] {"demo"}}, Actions = main});
        Bad(new {DeviceUUID = "XL", Pages = new {Current = "demo", Pages = Enumerable.Range(0, 17).Select(i => i.ToString())}, Actions = main});
        Bad(new {DeviceUUID = "XL", Actions = new Dictionary<string, object> {["8,0"] = new {}}});
        File.WriteAllText(manifest, """{"DeviceUUID":"XL","Actions":{"0,0":{},"0,0":{}}}""");
        Reject(() => GeuttunDeckLegacyProfile.Read(root));
        File.WriteAllText(manifest, new string(' ', 1024 * 1024 + 1));
        Reject(() => GeuttunDeckLegacyProfile.Read(root));
        File.WriteAllBytes(manifest, source);
        Write(second, new {DeviceUUID = "N4", Actions = new {}});
        Reject(() => GeuttunDeckLegacyProfile.Read(root));
        Reject(() => GeuttunDeckLegacyProfile.Read(Path.Combine(root, "..", "demo.sdProfile")));
        Reject(() => GeuttunDeckLegacyProfile.Read(@"\\server.invalid\share\demo.sdProfile"));
        Reject(() => GeuttunDeckLegacyProfile.Read(Path.Combine(test, "other.json")));
        // Some Windows CI accounts lack symlink rights. Do not enable developer mode to run a test.
        var foreign = Directory.CreateDirectory(Path.Combine(test, "ordinary")).FullName;
        Write(Path.Combine(foreign, "manifest.json"), new {DeviceUUID = "XL", Actions = new {}});
        var link = Path.Combine(test, "alias.sdProfile");
        try
        {
            Directory.CreateSymbolicLink(link, foreign);
            Reject(() => GeuttunDeckLegacyProfile.Read(link));
        }
        catch (UnauthorizedAccessException) { Console.WriteLine("SKIP symbolic link fixture: Windows account has no symlink privilege."); }
        catch (IOException ex) when ((ex.HResult & 0xffff) == 1314) { Console.WriteLine("SKIP symbolic link fixture: Windows account has no symlink privilege."); }
        finally { if (Directory.Exists(link)) Directory.Delete(link); }
    }
    private static void Write(string path, object value) => File.WriteAllText(path, JsonSerializer.Serialize(value));
    private static void Require(bool ok, string text) { if (!ok) throw new InvalidOperationException(text); }
    private static void Reject(Action action)
    {
        try { action(); }
        catch (Exception ex) when (ex is InvalidDataException or FileNotFoundException or DirectoryNotFoundException or JsonException) { return; }
        throw new InvalidOperationException("Invalid legacy input was accepted.");
    }
}
