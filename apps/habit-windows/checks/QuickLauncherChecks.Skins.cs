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
    // Numbers are in DIPs. These fixtures contain synthetic colors and no third-party artwork.
    private static readonly (string Id, int Top, int Left, int Right)[] Layers =
        [("tabby", 34, 0, 2), ("angora", 29, 9, 0), ("croc", 48, 4, 19), ("croc_lie", 19, 0, 5), ("dino", 68, 33, 60)];

    private static void CheckSkinState(string root)
    {
        var store = new QuickLauncherStore(root, "skins-legacy");
        var other = new QuickLauncherStore(root, "skins-another");
        var path = QuickLauncherStore.AppearancePathFor(root, "skins-legacy");
        var defaults = new LauncherAppearance("system", "tabby", "neutral");
        Check(store.ReadAppearance() == defaults && !File.Exists(path) && !File.Exists(store.FilePath),
            "Opening a new account offers system colors, neutral tint and tabby without writing a preference.");
        static bool Catalog((string Id, string Text)[] entries, params string[] expected) =>
            entries.All(e => !string.IsNullOrWhiteSpace(e.Text)) &&
            entries.Select(e => e.Id).Distinct(StringComparer.Ordinal).Count() == entries.Length &&
            expected.All(id => entries.Any(e => e.Id == id));
        Check(Catalog(QuickLauncherSkins.Themes, "system", "light", "midnight") &&
            Catalog(QuickLauncherSkins.Mascots, "tabby", "angora", "croc", "croc_lie", "dino", "none", "pig", "star") &&
            Catalog(QuickLauncherSkins.Tints, "neutral", "pink", "blue", "green", "violet", "sand"),
            "Every theme, character and tint has a distinct ID and a readable label.");

        var aliases = new[] { ("mint", "green"), ("sky", "blue"), ("rose", "pink"), ("amber", "sand"), ("violet", "violet") };
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        foreach (var (oldTint, visibleTint) in aliases)
        {
            var old = new LauncherAppearance("midnight", oldTint == "rose" ? "star" : "pig", oldTint, true);
            // Supply the previous version's public JSON shape, with whitespace that would detect an automatic rewrite.
            var bytes = JsonSerializer.SerializeToUtf8Bytes(new { Version = 1, Value = old }, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllBytes(path, bytes);
            var reopen = new QuickLauncherStore(root, "skins-legacy");
            Check(reopen.ReadAppearance() == old && reopen.ReadFolded() && File.ReadAllBytes(path).SequenceEqual(bytes) &&
                QuickLauncherSkins.TintId(oldTint) == visibleTint, "An old character/tint is checked under its current label and preserved on disk.");
            reopen.SaveAppearance(old with { Theme = "light" });
            Check(store.ReadAppearance() == (old with { Theme = "light" }), "Changing the theme preserves the user's raw legacy tint and folded state.");
        }
        foreach (var pick in Layers)
        {
            var value = new LauncherAppearance("light", pick.Id, "pink", true);
            store.SaveAppearance(value);
            Check(new QuickLauncherStore(root, "skins-legacy").ReadAppearance() == value, "Each supported character survives restart.");
        }
        var before = File.ReadAllBytes(path);
        Reject(() => store.SaveAppearance(new("light", "not-a-skin", "pink")));
        Check(File.ReadAllBytes(path).SequenceEqual(before) && other.ReadAppearance() == defaults && !File.Exists(store.FilePath),
            "Invalid skin input does not damage the file or other accounts and never writes the group list.");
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

    private static (byte[] Pixels, ImageSource[] Images) PaintCompanion(string id, bool folded, Func<string, string, BitmapSource?> read)
    {
        var surface = new Grid { Width = 218, Height = 248, Background = Brushes.Transparent };
        var window = new Window { Content = surface, Width = 230, Height = 266, WindowStyle = WindowStyle.None, ShowInTaskbar = false };
        using var companion = new QuickLauncherCompanion(id, folded, false, surface, read);
        try
        {
            surface.Children.Add(companion.Back);
            surface.Children.Add(companion.Front);
            window.Show();
            Pump();
            return (Pixels(surface), Descendants(surface).OfType<Image>().Select(image => image.Source).OfType<ImageSource>().ToArray());
        }
        finally { window.Close(); }
    }

    private static void CheckSkinRendering()
    {
        var silhouettes = new HashSet<string>();
        var marker = SkinTile(Color.FromRgb(4, 187, 245));
        foreach (var (id, top, left, right) in Layers)
        {
            Check(QuickLauncherCompanion.Supports(id) && QuickLauncherCompanion.Insets(id, false) == new Thickness(left, top, right, 0),
                "The expanded frame reserves space for " + id);
            var natural = 74 + left + right;
            var full = ProPigWindow.LauncherDockSize(natural, 5, false, id);
            var foldedInset = QuickLauncherCompanion.Insets(id, true);
            var folded = ProPigWindow.LauncherDockSize(74 + foldedInset.Left + foldedInset.Right, 5, true, id);
            Check(Math.Abs(full.Width - natural) < .01 && Math.Abs(full.Height - (116 + top + 250)) < .01 &&
                Math.Abs(folded.Height - (50 + foldedInset.Top)) < .01,
                "Expanded and folded frame calculations reserve the actual artwork insets for " + id);
            var reads = new List<(string Id, string Filespec)>();
            var native = PaintCompanion(id, false, (skin, file) => { reads.Add((skin, file)); return marker; });
            Check(reads.Count >= 2 && reads.All(r => r.Id == id && r.Filespec == Path.GetFileName(r.Filespec)) &&
                native.Images.OfType<BitmapSource>().Any(bitmap => bitmap.IsFrozen),
                "The native view requests bounded local layers for " + id);
            int sample = 0;
            for (int i = 0; i < native.Pixels.Length; i += 4)
                if (native.Pixels[i] == 245 && native.Pixels[i + 1] == 187 && native.Pixels[i + 2] == 4 && native.Pixels[i + 3] == 255) sample++;
            Check(sample > 8, "The native WPF renderer actually paints the supplied synthetic bitmap for " + id);
            var fallback = PaintCompanion(id, false, (_, _) => null);
            Check(fallback.Images.OfType<DrawingImage>().Any() && fallback.Pixels.Where((value, index) => index % 4 == 3 && value > 32).Take(9).Count() > 8,
                "The bundled drawing remains visible when local layers are missing for " + id);
            silhouettes.Add(Convert.ToHexString(SHA256.HashData(fallback.Pixels)));
            var closed = PaintCompanion(id, true, (_, _) => null);
            bool clippedCharacter = id is "croc" or "dino";
            Check(clippedCharacter ? closed.Images.Length == 0 : closed.Images.Length > 0,
                "Folding uses the character's own compact pose and omits oversized characters: " + id);
        }
        Check(silhouettes.Count == Layers.Length, "The five missing-art fallbacks render distinct visible characters.");
        var incomplete = PaintCompanion("tabby", false, (_, part) => part == "front" ? null : marker);
        Check(incomplete.Images.OfType<DrawingImage>().Any() && !incomplete.Images.OfType<BitmapSource>().Any(),
            "A missing required front layer produces a complete fallback instead of mixing two sets of artwork.");
        Check(!QuickLauncherCompanion.Supports("unexpected") && !QuickLauncherCompanion.Supports("../fixture") &&
            !QuickLauncherCompanion.Supports("none"), "Unregistered names never become local character paths.");
    }

    private static void SelectSkin(QuickLauncherView view, string category, string id, bool expectSelected = false)
    {
        var trigger = Find<ButtonBase>(view, "QuickLauncherDockMenu");
        Click(trigger);
        Until(() => trigger.ContextMenu?.IsOpen == true, "open options for " + category);
        var options = trigger.ContextMenu!;
        var parent = options.Items.OfType<MenuItem>().Single(item => AutomationProperties.GetAutomationId(item) == category);
        parent.Focus();
        parent.IsSubmenuOpen = true;
        var pickId = category + "-" + id;
        var choice = parent.Items.OfType<MenuItem>().Single(item => AutomationProperties.GetAutomationId(item) == pickId);
        Until(() => choice.IsVisible && choice.IsEnabled && PresentationSource.FromVisual(choice) != null, "visible skin choice " + pickId);
        Check(!string.IsNullOrWhiteSpace(AutomationProperties.GetName(choice)), "Skin choices have a readable accessible name.");
        if (expectSelected) Check(choice.IsChecked, "The restored skin choice is checked: " + pickId);
        else choice.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, choice));
        parent.IsSubmenuOpen = false;
        options.IsOpen = false;
        Pump();
    }

    private static Border Shell(QuickLauncherView view) => Descendants(view).OfType<Border>().First(border =>
        border.IsVisible && Math.Abs(border.ActualWidth - 58) < 1 && border.CornerRadius.TopLeft >= 12 && border.ActualHeight > 60);

    private static void CheckSkinDock(string root)
    {
        var store = new QuickLauncherStore(root, "skin-window");
        QuickLauncherView NewView() => new(store, () => true, _ => throw new InvalidOperationException("Opening a menu must never launch."),
            _ => throw new InvalidOperationException("Unexpected activation."), readSkinImage: (_, _) => null);
        static Window Show(QuickLauncherView view)
        {
            var window = new Window { Content = view, Width = 210, Height = 470, ShowInTaskbar = false, WindowStyle = WindowStyle.None };
            window.Show();
            Pump();
            return window;
        }
        using (var dock = NewView())
        {
            var rows = new List<int>();
            dock.ConfigureDock(dock.SetDockFolded, () => { }, () => { }, () => { }, () => { }, rows.Add);
            var window = Show(dock);
            try
            {
                Until(() => rows.LastOrDefault(-1) == 0 && Locate<ButtonBase>(dock, "QuickLauncherDrop")?.IsVisible == true);
                var add = Find<ButtonBase>(dock, "QuickLauncherDrop");
                Check(Locate<ButtonBase>(dock, "QuickLauncherEmpty")?.IsVisible != true &&
                    Descendants(dock).OfType<ButtonBase>().Count(b => b.IsVisible && AutomationProperties.GetAutomationId(b) == "QuickLauncherDrop") == 1 &&
                    Math.Abs(add.ActualWidth - 44) < 1 && Math.Abs(add.ActualHeight - 44) < 1 && !File.Exists(store.FilePath),
                    "The clean native dock only displays one 44-DIP add tile and keeps an empty list unwritten.");
                Check(Find<FrameworkElement>(dock, "QuickLauncherSkinFront-tabby").IsVisible && Shell(dock).IsVisible &&
                    Descendants(dock).All(c => !c.GetType().Name.Contains("WebView", StringComparison.OrdinalIgnoreCase)),
                    "The default dock is a native WPF shell with the tabby's front layer.");
                SelectSkin(dock, "QuickLauncherTheme", "system", true);
                SelectSkin(dock, "QuickLauncherTint", "neutral", true);
                SelectSkin(dock, "QuickLauncherMascotChoice", "tabby", true);
                SelectSkin(dock, "QuickLauncherTheme", "light");
                var light = Pixels(Shell(dock));
                SelectSkin(dock, "QuickLauncherTint", "pink");
                var pink = Pixels(Shell(dock));
                SelectSkin(dock, "QuickLauncherTheme", "midnight");
                var dark = Pixels(Shell(dock));
                Check(SystemParameters.HighContrast || !light.SequenceEqual(pink) && !pink.SequenceEqual(dark),
                    "Choosing a tint and dark theme changes the pixels of the native shell.");
                SelectSkin(dock, "QuickLauncherMascotChoice", "angora");
                Until(() => Locate<FrameworkElement>(dock, "QuickLauncherSkinFront-angora")?.IsVisible == true);
                Check(store.ReadAppearance() == new LauncherAppearance("midnight", "angora", "pink"), "The dock menu persists the three explicit choices.");
                Click(add);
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
            SelectSkin(restored, "QuickLauncherMascotChoice", "angora", true);
            Check(Find<FrameworkElement>(restored, "QuickLauncherSkinFront-angora").IsVisible, "A new native view renders the saved character.");
            var open = Find<ButtonBase>(restored, "QuickLauncherRun-" + group.Id);
            var mosaic = Descendants(open).OfType<Panel>().Single(panel =>
                panel.Children.Count == 4 && panel.ActualWidth is >= 30 and <= 33 && panel.ActualHeight is >= 30 and <= 33);
            var squares = mosaic.Children.OfType<FrameworkElement>().ToArray();
            Check(squares.Length == 4 && mosaic.ActualWidth is >= 30 and <= 33 && mosaic.ActualHeight is >= 30 and <= 33 &&
                squares.Select(i => i.TranslatePoint(new Point(i.ActualWidth / 2, i.ActualHeight / 2), mosaic))
                    .Select(point => (point.X > mosaic.ActualWidth / 2, point.Y > mosaic.ActualHeight / 2)).Distinct().Count() == 4 &&
                store.Read().Groups.Single().Items.Count == 5, "Four distinct quadrants represent a five-item group without losing its fifth member.");
            Click(Find<ButtonBase>(restored, "QuickLauncherEdit-" + group.Id));
            var manager = Manager(restored, $"QuickLauncherItemEdit-{group.Id}-4");
            Check(Find<ButtonBase>(manager, $"QuickLauncherMemberRun-{group.Id}-4").IsEnabled,
                "The fifth member remains available in the skinned group's native editor.");
            CloseManager(restored);
            SelectSkin(restored, "QuickLauncherMascotChoice", "none");
            Check(!Descendants(restored).OfType<Image>().Any(img => img.IsVisible && AutomationProperties.GetAutomationId(img) == "QuickLauncherSkinBody") &&
                Find<ButtonBase>(restored, "QuickLauncherDrop").IsVisible, "Choosing no character leaves the working dock without an animal layer.");
        }
        finally { restored.ManagerWindow?.Close(); next.Close(); }
    }
}
