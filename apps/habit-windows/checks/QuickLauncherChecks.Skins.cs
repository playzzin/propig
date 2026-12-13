using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ProPig.Habits;

internal static partial class QuickLauncherChecks
{
    private static readonly string[] Poses = ["geuttun-basic", "geuttun-wave", "geuttun-think", "geuttun-cheer", "geuttun-rest"];
    private static readonly string[] FormerMascots = ["tabby", "angora", "croc", "croc_lie", "dino", "pig", "star"];

    private static void CheckSkinState(string root)
    {
        var store = new QuickLauncherStore(root, "skins-legacy");
        var other = new QuickLauncherStore(root, "skins-another");
        var path = QuickLauncherStore.AppearancePathFor(root, "skins-legacy");
        var defaults = new LauncherAppearance("system", "geuttun-basic", "neutral");
        Check(store.ReadAppearance() == defaults && !File.Exists(path) && !File.Exists(store.FilePath),
            "Opening a new account offers the original Geuttun mascot without writing settings.");
        var catalog = QuickLauncherSkins.Mascots;
        Check(catalog.All(e => !string.IsNullOrWhiteSpace(e.Text)) &&
            catalog.Select(e => e.Id).ToHashSet(StringComparer.Ordinal).SetEquals(Poses.Append("none")) &&
            catalog.Length == Poses.Length + 1, "Only the five Geuttun poses and no mascot are offered in the menu.");
        var aliases = new[] { ("mint", "green"), ("sky", "blue"), ("rose", "pink"), ("amber", "sand"), ("violet", "violet") };
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        for (int i = 0; i <= FormerMascots.Length; i++)
        {
            var oldMascot = i == FormerMascots.Length ? "none" : FormerMascots[i];
            var (oldTint, visibleTint) = aliases[i % aliases.Length];
            var old = new LauncherAppearance("midnight", oldMascot, oldTint, true);
            var bytes = JsonSerializer.SerializeToUtf8Bytes(new { Version = 1, Value = old }, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllBytes(path, bytes);
            var reopen = new QuickLauncherStore(root, "skins-legacy");
            var expected = old with { Mascot = oldMascot == "none" ? "none" : "geuttun-basic" };
            Check(reopen.ReadAppearance() == expected && File.ReadAllBytes(path).SequenceEqual(bytes) &&
                QuickLauncherSkins.TintId(oldTint) == visibleTint, "A retired selection falls back on read without modifying other saved preferences or the file.");
            reopen.SaveAppearance(expected with { Theme = "light" });
            Check(store.ReadAppearance() == (expected with { Theme = "light" }), "An explicit edit keeps the restored choice, raw tint and fold state.");
        }
        foreach (var id in Poses)
        {
            var value = new LauncherAppearance("light", id, "pink", true);
            store.SaveAppearance(value);
            Check(new QuickLauncherStore(root, "skins-legacy").ReadAppearance() == value, "Each Geuttun pose survives restart.");
        }
        var before = File.ReadAllBytes(path);
        Reject(() => store.SaveAppearance(new("light", "not-a-skin", "pink")));
        Check(File.ReadAllBytes(path).SequenceEqual(before) && other.ReadAppearance() == defaults && !File.Exists(store.FilePath),
            "Invalid artwork settings never modify another account or the groups file.");
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject tree)
    {
        yield return tree;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(tree); i++)
            foreach (var node in Descendants(VisualTreeHelper.GetChild(tree, i))) yield return node;
    }

    private static BitmapSource SkinTile(Color color)
    {
        var bytes = new byte[16 * 16 * 4];
        for (int i = 0; i < bytes.Length; i += 4)
        {
            bytes[i] = color.B; bytes[i + 1] = color.G; bytes[i + 2] = color.R; bytes[i + 3] = 255;
        }
        var source = BitmapSource.Create(16, 16, 96, 96, PixelFormats.Bgra32, null, bytes, 64);
        source.Freeze();
        return source;
    }

    private static byte[] Pixels(FrameworkElement visual)
    {
        visual.UpdateLayout();
        int w = Math.Max(1, (int)Math.Ceiling(visual.ActualWidth)), h = Math.Max(1, (int)Math.Ceiling(visual.ActualHeight));
        var target = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        var bytes = new byte[w * h * 4];
        target.CopyPixels(bytes, w * 4, 0);
        return bytes;
    }

    private static (byte[] Pixels, ImageSource[] Images) PaintCompanion(string id, bool folded, Func<string, string, BitmapSource?>? read = null)
    {
        var surface = new Grid { Width = 152, Height = 150, Background = Brushes.Transparent };
        var window = new Window { Content = surface, Width = 180, Height = 182, WindowStyle = WindowStyle.None, ShowInTaskbar = false };
        using var companion = new QuickLauncherCompanion(id, folded, false, surface, read);
        try
        {
            surface.Children.Add(companion.Back);
            surface.Children.Add(companion.Front);
            window.Show();
            Pump();
            Check(!companion.Back.IsHitTestVisible && !companion.Front.IsHitTestVisible, "Mascot artwork leaves editing and launch buttons reachable.");
            return (Pixels(surface), Descendants(surface).OfType<Image>().Select(image => image.Source).OfType<ImageSource>().ToArray());
        }
        finally { window.Close(); }
    }

    private static void CheckSkinRendering()
    {
        var paints = new HashSet<string>();
        var marker = SkinTile(Color.FromRgb(4, 187, 245));
        var assembly = typeof(QuickLauncherCompanion).Assembly;
        var manifest = assembly.GetManifestResourceNames().Single(n => n.EndsWith(".g.resources", StringComparison.OrdinalIgnoreCase));
        using (var stream = assembly.GetManifestResourceStream(manifest)!)
        using (var reader = new System.Resources.ResourceReader(stream))
        {
            var keys = new List<string>();
            var entries = reader.GetEnumerator();
            while (entries.MoveNext()) if (entries.Key is string key) keys.Add(key.Replace('\\', '/').ToLowerInvariant());
            Check(keys.Where(k => k.StartsWith("assets/launcher/", StringComparison.Ordinal)).ToHashSet().SetEquals(
                    Poses.Select(id => "assets/launcher/" + id + ".png")) && !keys.Contains("themes/quicklauncher.mascot.baml"),
                "The shipping WPF bundle contains exactly the five first-party launcher pictures with no former mascot dictionary.");
        }
        foreach (string id in Poses)
        {
            Check(QuickLauncherCompanion.Supports(id) && QuickLauncherCompanion.Insets(id, false) == new Thickness(0, 56, 0, 0) &&
                QuickLauncherCompanion.Insets(id, true) == new Thickness(0, 34, 0, 0), "The artwork has independent open and folded space for " + id);
            foreach (bool folded in new[] { false, true })
            {
                var picture = PaintCompanion(id, folded);
                Check(picture.Images.OfType<BitmapSource>().Any(b => b.PixelWidth > 16 && b.PixelHeight > 16) &&
                    picture.Pixels.Where((n, i) => i % 4 == 3 && n > 96).Take(32).Count() == 32,
                    "The application bundle supplies visible native Geuttun artwork for " + id);
                if (!folded) paints.Add(Convert.ToHexString(SHA256.HashData(picture.Pixels)));
            }
            var keys = new List<(string Id,string Stem)>();
            var synthetic = PaintCompanion(id, false, (skin, stem) => { keys.Add((skin, stem)); return marker; });
            int shown = 0;
            for (int i = 0; i < synthetic.Pixels.Length; i += 4)
                if (synthetic.Pixels[i] == 245 && synthetic.Pixels[i + 1] == 187 && synthetic.Pixels[i + 2] == 4 &&
                    synthetic.Pixels[i + 3] == 255) shown++;
            Check(keys.Count > 0 && keys.All(k => k == (id, "portrait")) && shown > 8,
                "Only the selected first-party portrait is requested and displayed for " + id);
            // An unavailable optional portrait must still permit an empty, non-intercepting surface.
            PaintCompanion(id, true, (_, _) => null);
        }
        Check(paints.Count == Poses.Length, "All five original poses have visibly different native pixels.");
        var tried = new List<string>();
        var recovered = PaintCompanion("geuttun-wave", true, (id, _) => { tried.Add(id); return id == "geuttun-basic" ? marker : null; });
        Check(tried.SequenceEqual(["geuttun-wave", "geuttun-basic"]) && recovered.Images.OfType<BitmapSource>().Any(),
            "A missing selected portrait falls back to the original basic character.");
        Check(FormerMascots.Append("none").Append("../fixture").All(id => !QuickLauncherCompanion.Supports(id)) &&
            QuickLauncherCompanion.Insets("none", false) == new Thickness(), "Removed or unknown choices cannot select a picture path.");
    }

    private static void SelectSkin(QuickLauncherView view, string category, string id, bool expectSelected = false)
    {
        Click(Find<ButtonBase>(view, "QuickLauncherProfileName"));
        var pickId = (category == "QuickLauncherMascotChoice" ? "QuickLauncherConfigMascot" : category) + "-" + id;
        var sheet = Manager(view, pickId);
        var choice = Find<ButtonBase>(sheet, pickId);
        Check(choice.IsEnabled && choice.IsVisible && !string.IsNullOrWhiteSpace(AutomationProperties.GetName(choice)),
            "Visible and named character choice " + pickId);
        if (expectSelected) Check(AutomationProperties.GetItemStatus(choice) == "선택됨", "The restored choice is checked: " + pickId);
        else
        {
            Click(choice);
            Until(() => AutomationProperties.GetItemStatus(Find<ButtonBase>(sheet, pickId)) == "선택됨", pickId);
        }
        CloseManager(view);
    }

    private static FrameworkElement PaintedDock(QuickLauncherView view) => Find<FrameworkElement>(view, "QuickLauncherDock");
    private static bool StripPortrait(QuickLauncherView view, string id)
    {
        var button = Locate<ButtonBase>(view, "QuickLauncherProfileName");
        var picture = button == null ? null : Locate<Image>(button, "QuickLauncherStripPortrait");
        return picture?.IsVisible == true && picture.Source != null && ReferenceEquals(picture.Source, QuickLauncherCompanion.Portrait(id));
    }
    private static void CheckSkinDock(string root)
    {
        var store = new QuickLauncherStore(root, "skin-window");
        QuickLauncherView NewView() => new(store, () => true, _ => throw new InvalidOperationException("Opening a menu must never launch."),
            _ => throw new InvalidOperationException("Unexpected activation."));
        static Window Show(QuickLauncherView view)
        {
            var window = new Window { Content = view, Width = 400, Height = 520, ShowInTaskbar = false, WindowStyle = WindowStyle.None };
            window.Show();
            Pump();
            return window;
        }
        using (var dock = NewView())
        {
            dock.ConfigureDock(dock.SetDockFolded, () => { }, () => { }, () => { }, () => { }, _ => { });
            var window = Show(dock);
            try
            {
                Until(() => Locate<ButtonBase>(dock, "QuickLauncherEmpty-4")?.IsVisible == true);
                var add = Find<ButtonBase>(dock, "QuickLauncherEmpty-1");
                Check(add.IsVisible && Enumerable.Range(1,4).All(n => Find<ButtonBase>(dock, "QuickLauncherEmpty-" + n).IsVisible) &&
                    Locate<FrameworkElement>(dock, "QuickLauncherSlot-5")?.IsVisible != true && !File.Exists(store.FilePath),
                    "A new strip has four usable empty slots and does not persist a list on opening.");
                Check(StripPortrait(dock, "geuttun-basic") &&
                    Descendants(dock).All(c => !c.GetType().Name.Contains("WebView", StringComparison.OrdinalIgnoreCase)),
                    "The default Geuttun dock and portrait are rendered with native WPF controls.");
                SelectSkin(dock, "QuickLauncherTheme", "system", true);
                SelectSkin(dock, "QuickLauncherTint", "neutral", true);
                SelectSkin(dock, "QuickLauncherMascotChoice", "geuttun-basic", true);
                SelectSkin(dock, "QuickLauncherTheme", "light");
                var light = Pixels(PaintedDock(dock));
                SelectSkin(dock, "QuickLauncherTint", "pink");
                var pink = Pixels(PaintedDock(dock));
                SelectSkin(dock, "QuickLauncherTheme", "midnight");
                var dark = Pixels(PaintedDock(dock));
                Check(SystemParameters.HighContrast || !light.SequenceEqual(pink) && !pink.SequenceEqual(dark),
                    "Choosing a tint and dark theme changes the pixels of the native shell.");
                SelectSkin(dock, "QuickLauncherMascotChoice", "geuttun-wave");
                Until(() => StripPortrait(dock, "geuttun-wave"));
                Check(store.ReadAppearance() == new LauncherAppearance("midnight", "geuttun-wave", "pink"), "The dock menu persists the three explicit choices.");
                Click(Find<ButtonBase>(dock, "QuickLauncherEmpty-1"));
                var manager = Manager(dock, "QuickLauncherInput");
                Check(Find<ButtonBase>(manager, "QuickLauncherSubmit").IsEnabled &&
                    Descendants(manager).OfType<TextBox>().Any(t => t.IsVisible), "The skinned add affordance still opens the native input sheet.");
                CloseManager(dock);
            }
            finally { dock.ManagerWindow?.Close(); window.Close(); }
        }

        var group = store.Add(0, null, "Five fixtures", Enumerable.Range(1, 5).Select(n => Web(DockUrl(n))).ToArray()).Groups.Single();
        using var restored = NewView();
        var next = Show(restored);
        try
        {
            Until(() => Locate<ButtonBase>(restored, "QuickLauncherRun-" + group.Id)?.IsVisible == true);
            SelectSkin(restored, "QuickLauncherTheme", "midnight", true);
            SelectSkin(restored, "QuickLauncherTint", "pink", true);
            SelectSkin(restored, "QuickLauncherMascotChoice", "geuttun-wave", true);
            Check(StripPortrait(restored, "geuttun-wave"), "A new native strip renders the saved character in its profile button.");
            var open = Find<ButtonBase>(restored, "QuickLauncherRun-" + group.Id);
            var mosaic = Descendants(open).OfType<Panel>().Single(panel => panel.Children.Count == 4 &&
                panel.ActualWidth >= 16 && Math.Abs(panel.ActualWidth - panel.ActualHeight) < 1);
            var squares = mosaic.Children.OfType<FrameworkElement>().ToArray();
            var visibleGrid = mosaic.TransformToAncestor(open).TransformBounds(new Rect(mosaic.RenderSize));
            Check(squares.Length == 4 && visibleGrid.Left >= -.1 && visibleGrid.Top >= -.1 &&
                visibleGrid.Right <= open.ActualWidth + .1 && visibleGrid.Bottom <= open.ActualHeight + .1 && visibleGrid.Width >= 16 &&
                squares.Select(i => i.TranslatePoint(new Point(i.ActualWidth / 2, i.ActualHeight / 2), mosaic))
                    .Select(point => (point.X > mosaic.ActualWidth / 2, point.Y > mosaic.ActualHeight / 2)).Distinct().Count() == 4 &&
                store.Read().Groups.Single().Items.Count == 5, "Four distinct quadrants represent a five-item group without losing its fifth member.");
            ChooseDockMenu(restored, "QuickLauncherLayoutEdit");
            Click(Find<ButtonBase>(restored, "QuickLauncherEdit-" + group.Id));
            var manager = Manager(restored, $"QuickLauncherItemEdit-{group.Id}-4");
            Check(Find<ButtonBase>(manager, $"QuickLauncherMemberRun-{group.Id}-4").IsEnabled,
                "The fifth member remains available in the skinned group's native editor.");
            CloseManager(restored);
            SelectSkin(restored, "QuickLauncherMascotChoice", "none");
            Check(!StripPortrait(restored, "geuttun-wave") && Find<ButtonBase>(restored, "QuickLauncherProfileName").IsVisible &&
                Find<ButtonBase>(restored, "QuickLauncherRun-" + group.Id).IsVisible,
                "Choosing no character keeps profile access and the saved group available.");
        }
        finally { restored.ManagerWindow?.Close(); next.Close(); }

        store.SetLayout(store.Read().Revision, "square");
        using var square = NewView();
        var squareHost = Show(square);
        try
        {
            Until(() => Locate<ButtonBase>(square, "QuickLauncherMascot")?.IsVisible == true);
            var gear = Find<ButtonBase>(square, "QuickLauncherMascot");
            Check(gear.IsEnabled && !QuickLauncherCompanion.Supports(store.ReadAppearance().Mascot) &&
                Find<ButtonBase>(square, "QuickLauncherRun-" + group.Id).IsVisible,
                "A square dock without artwork still has a settings target and a launch target.");
            Click(gear);
            var panel = Manager(square, "QuickLauncherCharacterMenu");
            Check(Find<ButtonBase>(panel, "QuickLauncherCharacterAdd").IsEnabled &&
                Find<ButtonBase>(panel, "QuickLauncherConfigMascot-geuttun-wave").IsVisible,
                "The gear restores direct access to add, management and character choices without a footer.");
        }
        finally { square.ManagerWindow?.Close(); squareHost.Close(); }
    }
}
