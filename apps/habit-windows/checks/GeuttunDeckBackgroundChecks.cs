using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ProPig.Habits;

// Page backgrounds: import, storage guards, undo, per-key contrast and drawing behind the 8x4 keys.
internal static class GeuttunDeckBackgroundChecks
{
    internal static bool TryRun(string[] args)
    {
        if (args is ["--xl-page-background"])
        {
            DesktopLayerChecks.RunOnFixtureDesktop("--xl-page-background-child");
            return true;
        }
        if (args is not ["--xl-page-background-child"]) return false;
        DesktopLayerChecks.RunSta(Run);
        return true;
    }

    private static MemoryStream Png(int width, int height, Func<int, int, Color> pixel)
    {
        var pixels = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                var color = pixel(x, y);
                var i = (y * width + x) * 4;
                (pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]) = (color.B, color.G, color.R, color.A);
            }
        var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
        var output = new MemoryStream();
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        encoder.Save(output);
        output.Position = 0;
        return output;
    }

    private static void Run()
    {
        Check(DesktopLayerChecks.OnFixtureDesktop(), "The background check requires a private desktop.");
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/ProPig.Habits;component/HabitTheme.xaml")
        });
        _ = new WidgetThemeResources(app);

        // Left half white, right half black; a wide picture is cropped to the centre 2:1 area.
        using (var wide = Png(3000, 1000, (x, _) => x < 1500 ? Colors.White : Colors.Black))
        {
            var encoded = GeuttunDeckArtwork.ImportBackground(wide);
            var picture = GeuttunDeckArtwork.BackgroundPreview(encoded)!;
            Check(GeuttunDeckArtwork.IsBackground(encoded) && picture.PixelWidth == 1920 && picture.PixelHeight == 960,
                "A wide picture is stored as a centred 1920x960 JPEG.");
            var light = GeuttunDeckArtwork.SlotLuminance(picture, 8, 4, 2);
            Check(light[0] > 0.9 && light[3] > 0.8 && light[4] < 0.1 && light[31] < 0.1,
                "Each key reads the brightness of its own part of the picture.");
        }
        using (var clear = Png(400, 400, (_, _) => Color.FromArgb(0, 255, 255, 255)))
        {
            var picture = GeuttunDeckArtwork.BackgroundPreview(GeuttunDeckArtwork.ImportBackground(clear))!;
            Check(picture.PixelWidth == 400 && picture.PixelHeight == 200 &&
                GeuttunDeckArtwork.SlotLuminance(picture, 8, 4, 2).All(value => value < 0.02),
                "Transparent pictures are flattened onto black and small pictures are not enlarged.");
        }
        Check(!GeuttunDeckArtwork.IsBackground(null) && !GeuttunDeckArtwork.IsBackground("iVBORw0KGgoAAAANSUhEUgAAAAEAAAAB") &&
            !GeuttunDeckArtwork.IsBackground(new string('A', GeuttunDeckArtwork.MaxBackgroundBytes * 2)),
            "Only bounded JPEG data counts as a page background.");
        try
        {
            using var noise = new MemoryStream(new byte[64]);
            GeuttunDeckArtwork.ImportBackground(noise);
            Check(false, "Unreadable data must be refused.");
        }
        catch (InvalidDataException) { }

        Check(GeuttunDeckView.CaptionReadable(Colors.White, 0) && GeuttunDeckView.CaptionReadable(Color.FromRgb(0x1E, 0x2A, 0x44), 0) &&
            !GeuttunDeckView.CaptionReadable(Color.FromRgb(0x1E, 0x2A, 0x44), 1),
            "A dark key over a bright area would lose contrast and must stay solid; the same key over dark stays translucent.");

        var root = Directory.CreateTempSubdirectory("xl-background-");
        try
        {
            var store = new GeuttunDeckStore(root.FullName, null, GeuttunDeckKind.XL);
            var pageId = store.AddPage("배경 검사").ActivePageId;
            var bright = new GeuttunDeckKey("어두운 키", "widget", "memo", "#1E2A44", "note");
            var light = new GeuttunDeckKey("밝은 키", "widget", "clock", "#FFFFFF", "clock");
            store.SetKey(pageId, 0, bright);   // over the white half
            store.SetKey(pageId, 7, bright);   // over the black half
            store.SetKey(pageId, 1, light);
            string image;
            using (var wide = Png(2000, 1000, (x, _) => x < 1000 ? Colors.White : Colors.Black)) image = GeuttunDeckArtwork.ImportBackground(wide);
            var background = new GeuttunDeckBackground(image, 0);
            var page = store.Read().Pages.Single(p => p.Id == pageId);
            Check(GeuttunDeckView.SolidTilesFor(page, background) == 1, "Only the key whose caption would blur over the picture stays solid.");

            var withBackground = store.SetPageBackground(pageId, null, background);
            Check(withBackground.Pages.Single(p => p.Id == pageId).Background == background &&
                store.HistoryLabel(withBackground)?.EndsWith("배경 설정") == true,
                "Setting a background is one labelled, undoable change.");
            try
            {
                store.SetPageBackground(pageId, null, background with { Dim = 0.4 });
                Check(false, "A stale expected background must be refused.");
            }
            catch (InvalidOperationException) { }
            try
            {
                store.SetPageBackground(pageId, background, background with { Dim = 0.95 });
                Check(false, "Too much dimming must be refused.");
            }
            catch (InvalidDataException) { }
            var dimmed = store.SetPageBackground(pageId, background, background with { Dim = 0.4 });
            Check(store.HistoryLabel(dimmed)!.EndsWith("배경 밝기 변경"), "Changing only the dimming is labelled as such.");
            var undone = store.ApplyHistory(redo: false, dimmed)!.Value.State;
            Check(undone.Pages.Single(p => p.Id == pageId).Background == background, "Undo restores the previous dimming.");
            var cleared = store.ApplyHistory(redo: false, undone)!.Value.State;
            Check(cleared.Pages.Single(p => p.Id == pageId).Background == null, "Undo removes a background that was added.");
            store.ApplyHistory(redo: true, cleared);
            var saved = File.ReadAllText(store.FilePath);
            Check(new GeuttunDeckStore(root.FullName, null, GeuttunDeckKind.XL).Read().Pages.Single(p => p.Id == pageId).Background == background,
                "The background survives a reopen.");
            // JSON escapes some base64 characters, so damage the JPEG marker where the string starts.
            Check(saved.Contains("\"/9j/"), "The background is stored inline as JPEG data.");
            File.WriteAllText(store.FilePath, saved.Replace("\"/9j/", "\"AAAA"));
            try
            {
                new GeuttunDeckStore(root.FullName, null, GeuttunDeckKind.XL).Read();
                Check(false, "A damaged background must not be loaded.");
            }
            catch (InvalidDataException) { }
            File.WriteAllText(store.FilePath, saved);

            var view = new GeuttunDeckView(store, () => true, _ => { });
            var host = new Window { Width = 1019, Height = 657, Content = view, ShowInTaskbar = false };
            var keys = (UniformGrid)view.FindName("Keys");
            try
            {
                host.Show();
                Pump();
                Check(view.ShowsPageBackground && view.SolidBackgroundTiles == 1, "The page shows its picture and keeps one hard-to-read key solid.");
                Check(((Button)keys.Children[5]).Background is SolidColorBrush { Color.A: 0 } &&
                    ((Button)keys.Children[7]).Background is SolidColorBrush { Color.A: < 255 } seen && seen.Color.R == 0x1E &&
                    ((Button)keys.Children[0]).Background is SolidColorBrush { Color.A: 255 },
                    "Empty keys show the picture, readable keys are translucent and the rest stay solid.");
            }
            finally { host.Close(); }
        }
        finally
        {
            try { root.Delete(recursive: true); } catch (IOException) { }
        }
        app.Shutdown();
        Console.WriteLine("PASS XL page background: centred 2:1 JPEG import, transparency, bounds, per-key brightness, caption contrast, guarded undoable writes, reopen, damaged data and drawing behind keys.");
    }

    private static void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}
