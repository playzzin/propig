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
            var horizontal = QuickLauncherArrangement.Desired("horizontal", 7, "geuttun-wave", false);
            var handle = QuickLauncherArrangement.Desired("horizontal", 7, "geuttun-wave", true);
            win.SetLauncherExtent(horizontal, handle);
            Pump();
            Check(Near(Actual(), horizontal) && win.ActualWidth > win.ActualHeight,
                "The host supports a wide horizontal layout without clipping the last button.");
            win.SetWidgetCollapsed(true);
            Pump();
            Check(face.IsVisible && win.IsWidgetCollapsed && Near(Actual(), handle), "The folded character remains available at its natural size.");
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
}
