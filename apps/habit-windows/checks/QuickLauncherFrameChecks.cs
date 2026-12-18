using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;
using ProPig.Habits;

internal static class QuickLauncherFrameChecks
{
    internal static bool TryRun(string[] args)
    {
        if (args is ["--quick-launcher-frame"]) Run();
        else if (args is ["--quick-launcher-frame-child"]) DesktopLayerChecks.RunSta(CheckFrame);
        else return false;
        return true;
    }

    internal static void Run() => DesktopLayerChecks.RunOnFixtureDesktop("--quick-launcher-frame-child");

    private static void CheckFrame()
    {
        if (!DesktopLayerChecks.OnFixtureDesktop()) throw new InvalidOperationException("Private desktop required.");
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new()
        {
            Source = new Uri("pack://application:,,,/ProPig.Habits;component/HabitTheme.xaml")
        });
        _ = new WidgetThemeResources(app);
        CheckSavedSize();
        var fixture = Directory.CreateTempSubdirectory("propig-launcher-frame-");
        var first = QuickLauncherArrangement.Desired("vertical", 4, "geuttun-basic", false);
        var folded = QuickLauncherArrangement.Desired("vertical", 4, "geuttun-basic", true);
        var win = new ProPigWindow("Dock fixture", first.Width, first.Height, "그뚠 런처");
        void Check(bool pass, string why) { if (!pass) throw new InvalidOperationException(why); }
        void Pump() => win.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        bool Near(Size actual, Size expected) => Math.Abs(actual.Width - expected.Width) < 1.5 && Math.Abs(actual.Height - expected.Height) < 1.5;
        Size Actual() => new(win.ActualWidth, win.ActualHeight);
        try
        {
            var old = WidgetPresentation.FitSize(WidgetEntry.QuickLauncher, new Size(440,510), new(1200,800));
            Check(old.Width > 0 && old.Height > 0 && old.Width < 440, "An old editor-sized frame is fitted to the launcher.");
            var store = new WidgetLayoutStore(fixture.FullName, null);
            var initial = store.ReadOrUpdate().Placement("quick-launcher");
            Check(initial.Window.AlwaysOnTop && initial.Window.HideFromTaskbar, "A fresh dock should stay within reach.");
            win.UseLauncherDock();
            win.UseWidgetFrame();
            win.SetLauncherExtent(first, folded);
            var face = new Border { Background = Brushes.SlateGray };
            win.Content = face;
            win.Show();
            win.ApplyPresentation(initial);
            Pump();
            Check(win.AllowsTransparency && win.IsDesktopWidget && WindowChrome.GetWindowChrome(win) == null &&
                win.Template.FindName("TitleBar",win) == null && face.IsVisible && !win.ShowInTaskbar && win.Topmost &&
                new WindowInteropHelper(win).Handle != 0 && Near(Actual(), first), "The transparent native frame fits the default four slots.");
            win.SetLauncherScale(50);
            win.SetWidgetCollapsed(true);
            Pump();
            Check(Near(Actual(), new Size(folded.Width / 2, folded.Height / 2)) &&
                Near(win.WidgetBounds.Size, new Size(first.Width / 2, first.Height / 2)),
                "The half-sized handle stays square while the saved bounds describe the expanded strip.");
            win.SetWidgetCollapsed(false);
            win.SetLauncherScale(100);
            var horizontal = QuickLauncherArrangement.Desired("horizontal", 7, "geuttun-wave", false);
            var handle = QuickLauncherArrangement.Desired("horizontal", 7, "geuttun-wave", true);
            win.SetLauncherExtent(horizontal, handle);
            Pump();
            Check(Near(Actual(), horizontal) && win.ActualWidth > win.ActualHeight,
                "The host supports a wide horizontal layout without clipping the last button.");
            win.SetWidgetCollapsed(true);
            Pump();
            Check(face.IsVisible && win.IsWidgetCollapsed && Near(Actual(), handle), "The folded character remains available at its natural size.");
            Check(Near(win.WidgetBounds.Size, horizontal), "Saving a folded horizontal window keeps its expanded width and height.");
            var grid = QuickLauncherArrangement.Desired("square", 9, "geuttun-think", false);
            var small = QuickLauncherArrangement.Desired("square", 9, "geuttun-think", true);
            win.SetLauncherExtent(grid, small);
            win.SetWidgetCollapsed(false);
            Pump();
            Check(Near(Actual(), grid), "Unfold uses the layout last selected while folded.");
            var locked = new DesktopWidgetPlacement { Window = new(LockPosition: true, OpacityPercent: 85) };
            win.ApplyPresentation(locked);
            var location = new Point(win.Left,win.Top);
            win.CenterLauncher();
            Check(win.IsLayoutLocked && win.Opacity == .85 && location == new Point(win.Left,win.Top), "Locked position and per-pixel opacity.");
            win.ApplyPresentation(initial);
            win.SetLauncherScale(125);
            Pump();
            Check(Near(Actual(), new Size(grid.Width * 1.25, grid.Height * 1.25)), "Changing the scale resizes the complete layout once.");
            Console.WriteLine("PASS native launcher frame, alternate layout extents, fold, restore, pin, lock, scaling and taskbar behavior.");
        }
        finally
        {
            win.Close();
            app.Shutdown();
            if (Path.GetDirectoryName(fixture.FullName) == Path.TrimEndingDirectorySeparator(Path.GetTempPath()) &&
                fixture.Name.StartsWith("propig-launcher-frame-", StringComparison.Ordinal) && !fixture.Attributes.HasFlag(FileAttributes.ReparsePoint))
                fixture.Delete(true);
        }
    }

    private static void CheckSavedSize()
    {
        const string pet = "geuttun-basic";
        var room = new Size(4000, 4000);
        static void Require(bool ok, string reason) { if (!ok) throw new InvalidOperationException(reason); }
        var compact = QuickLauncherArrangement.Desired("vertical", 4, pet);
        Require(compact.Width is >= 40 and <= 48 && compact.Height > 4 * compact.Width, "The four-button strip stays slim.");

        void CheckCase(string label, string layout, double? w, double? h, double zoom, int scale = 100,
            bool legacy = false, bool multiple = false, bool overflow = false)
        {
            var natural = QuickLauncherArrangement.Desired(layout, 4, pet, false, multiple, overflow);
            var window = new ProPigWindow(label, natural.Width, natural.Height, "그뚠 런처");
            try
            {
                window.UseLauncherDock(pet, layout, 4, multiple, overflow);
                window.RestoreLauncherZoom(w, scale, legacy, h, 4);
                window.SetLauncherScale(scale); // Actual open applies presentation after restoring placement.
                var size = window.LauncherExpandedFor(room);
                Require(Math.Abs(size.Width - natural.Width * zoom) <= 1 && Math.Abs(size.Height - natural.Height * zoom) <= 1,
                    $"{label}: expected {natural.Width * zoom:F1} × {natural.Height * zoom:F1}, got {size.Width:F1} × {size.Height:F1}.");
                var work = new Size(95, 145);
                var fit = window.LauncherExpandedFor(work);
                Require(fit.Width <= work.Width + .01 && fit.Height <= work.Height + .01 &&
                    Math.Abs(fit.Width / fit.Height - natural.Width / natural.Height) < .005, label + " should respect a smaller work area.");
            }
            finally { window.Close(); }
        }

        foreach (string shape in new[] { "square", "honeycomb", "radial", "vertical", "horizontal" })
        {
            var size = QuickLauncherArrangement.Desired(shape, 12, pet, multipleProfiles: true);
            var first = new ProPigWindow("Touch restore", 300, 300, "그뚠 런처");
            var next = new ProPigWindow("Reopen", 300, 300, "그뚠 런처");
            try
            {
                first.UseLauncherDock(pet, shape, 12, true);
                first.RestoreLauncherZoom(size.Width * 1.3, 100, savedHeight: size.Height * 1.3);
                var fitted = first.LauncherExpandedFor(new Size(312, 312));
                var dockPlacement = new DesktopWidgetPlacement
                {
                    Width = fitted.Width, Height = fitted.Height,
                    LauncherSizing = new(fitted.Width, fitted.Height, first.LauncherZoom!.Value)
                };
                var bytes = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(dockPlacement);
                var saved = System.Text.Json.JsonSerializer.Deserialize<DesktopWidgetPlacement>(bytes)!;
                next.UseLauncherDock(pet, shape, 12, true);
                next.RestoreLauncherZoom(saved.Width, 100, savedHeight: saved.Height, sizing: saved.LauncherSizing);
                Require(next.LauncherTouchSize && Math.Abs(next.LauncherExpandedFor(room).Width - size.Width * 1.3) < 1,
                    shape + " lost the wide touch preset after reopening a constrained window.");
                Require(saved.LauncherSizing!.For(fitted.Width + 10, fitted.Height) == null &&
                    (saved.LauncherSizing with { Zoom = 12 }).For(fitted.Width, fitted.Height) == null,
                    "Stale or invalid zoom must not override a replacement placement.");
                for (int change = 0; change < 20; change++)
                {
                    var rect = new Rect(new Point(30, 30), fitted);
                    next.RestoreWidgetGeometry(rect, null, Rect.Empty, false, saved.LauncherSizing.Zoom);
                    Require(next.LauncherTouchSize && Math.Abs(next.LauncherExpandedFor(room).Height - size.Height * 1.3) < 1,
                        shape + " lost touch sizing during a display transition.");
                }
            }
            finally { first.Close(); next.Close(); }
        }
        Console.WriteLine("PASS launcher touch zoom, five saved shapes, stale replacement ignored and 20 monitor restores each.");

        CheckCase("Prior vertical with character", "vertical", 154, 342, 1);
        CheckCase("Prior 130% vertical", "vertical", 200.2, 444.6, 1.3);
        CheckCase("Prior vertical without character", "vertical", 154, 286, 1);
        CheckCase("Prior 125% horizontal", "horizontal", 234 * 1.25, 186 * 1.25, 1.25);
        CheckCase("Previous toolbar vertical", "vertical", 44 * 1.25, 212 * 1.25, 1.25);
        CheckCase("Previous toolbar horizontal", "horizontal", 218 * .85, 44 * .85, .85, multiple: true);
        CheckCase("Previous square footer", "square", 154 * 1.5, 211 * 1.5, 1.5);
        foreach (var layout in new[] { "honeycomb", "radial" })
        foreach (var overflow in new[] { false, true })
        {
            var prior = QuickLauncherArrangement.Desired(layout, 4, pet, overflow: overflow);
            CheckCase("Previous profile header " + layout, layout, prior.Width * 1.25,
                (prior.Height + 35) * 1.25, 1.25, multiple: true, overflow: overflow);
        }
        CheckCase("Prior horizontal without character", "horizontal", 234, 130, 1);
        CheckCase("Original dock with a character", "vertical", 76 * 1.2, 350 * 1.2, 1.2, legacy: true);
        CheckCase("First dock", "vertical", 80 * .85, 347 * .85, .85, legacy: true);
        CheckCase("Current size rounded at 150% DPI", "vertical", Math.Round(compact.Width * .85 * 1.5) / 1.5,
            Math.Round(compact.Height * .85 * 1.5) / 1.5, .85, legacy: true);
        CheckCase("Profile and page controls added", "vertical", compact.Width * 1.3, compact.Height * 1.3,
            1.3, multiple: true, overflow: true);
        CheckCase("Former manager", "vertical", 440, 510, 1.25, 125, true);
        CheckCase("Matching width with wrong height", "horizontal", 234, 510, .85, 85);
        CheckCase("Folded handle", "vertical", 44, 44, 1.25, 125, true);
        CheckCase("Size missing", "vertical", compact.Width * 2, null, 1.15, 115);
        CheckCase("Nonfinite", "vertical", double.PositiveInfinity, 250, .85, 85);
        CheckCase("Old small appearance", "vertical", null, null, .5, 25);
        CheckCase("Old large appearance", "horizontal", null, null, 3, 400);
        Require(Math.Abs(ProPigWindow.LauncherPresetScale(ProPigWindow.LauncherBaseSize(.85)) - .85) < .0001 &&
            ProPigWindow.LauncherPresetScale(new Size(compact.Width * 2, 30)) == 1, "Presets confirm width and height.");

        var monitor = new WidgetMonitor(1, "LEFT", new(-1920, 0, 1920, 1080), new(-1920, 0, 1920, 1020), 1.5, false);
        var placement = new DesktopWidgetPlacement { Width = 154, Height = 342, MonitorAnchor = new("LEFT", 70, 35) };
        var anchor = WidgetMonitor.Restore(placement, [monitor]);
        Require(anchor.HasValue && WidgetMonitor.Fit(monitor.Work, new Rect(anchor.Value.Position, compact)).Location ==
            new Point(-1280 + 70, 35), "Migration preserves the anchored position at negative coordinates and 150% DPI.");
        Require(WidgetMonitor.Restore(placement, []) == null, "A disconnected saved monitor still falls back to normal recovery.");
        var reused = monitor with { StableId = new string('b', 32) };
        var edge = monitor with { StableId = new string('a', 32), Device = "RENAMED", Scale = 1.75 };
        placement.MonitorAnchor = placement.MonitorAnchor with { StableId = edge.StableId };
        Require(WidgetMonitor.Restore(placement, [reused]) == null,
            "Do not attach the saved layout to an unrelated display using the previous device number.");
        Require(WidgetMonitor.Restore(placement, [reused, edge]) is { } moved && moved.Monitor == edge &&
            moved.Position == new Point(edge.Work.Left + 70, edge.Work.Top + 35),
            "Restore the same screen by stable ID at 175 percent, even after display renumbering.");
        Require(WidgetMonitor.Restore(placement, [monitor])?.Monitor == monitor, "Preserve compatibility with unidentified monitors.");
        Console.WriteLine("PASS compact launcher restoration for V1/V2 frames, intentional zoom, partial/invalid bounds, profile chrome, presets and mixed DPI.");
    }

}
