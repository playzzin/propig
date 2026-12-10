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
        var win = new ProPigWindow("Dock fixture",76,150,"그뚠 런처");
        void Check(bool pass, string why) { if (!pass) throw new InvalidOperationException(why); }
        void Pump() => win.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        try
        {
            var old = WidgetPresentation.FitSize(WidgetEntry.QuickLauncher, new Size(440,510), new(1200,800));
            Check(old.Width == 76 && old.Height == 150, "An old editor size must migrate to the empty default dock silhouette.");
            var store = new WidgetLayoutStore(fixture.FullName, null);
            var initial = store.ReadOrUpdate().Placement("quick-launcher");
            Check(initial.Window.AlwaysOnTop && initial.Window.HideFromTaskbar, "A fresh dock should stay within reach.");
            win.UseLauncherDock();
            win.UseWidgetFrame();
            var face = new Border { Background = Brushes.SlateGray };
            win.Content = face;
            win.Show();
            win.ApplyPresentation(initial);
            Pump();
            Check(win.AllowsTransparency && win.IsDesktopWidget && WindowChrome.GetWindowChrome(win) == null &&
                win.Template.FindName("TitleBar",win) == null && face.IsVisible && !win.ShowInTaskbar &&
                win.Topmost && new WindowInteropHelper(win).Handle != 0, "Native strip should have its own frame and visible content.");
            win.SetLauncherRows(12);
            Pump();
            Check(Math.Abs(win.ActualHeight - 400) < 1.5, "More than five groups should not grow the window past five tiles.");
            win.SetWidgetCollapsed(true);
            Pump();
            Check(face.IsVisible && win.IsWidgetCollapsed && Math.Abs(win.ActualHeight - 84) < 1.5, "The folded tabby and its handle remain available.");
            win.SetLauncherRows(2);
            win.SetWidgetCollapsed(false);
            Pump();
            Check(Math.Abs(win.ActualHeight - 250) < 1.5, "Unfold should use the current number of rows.");
            var locked = new DesktopWidgetPlacement { Window = new(LockPosition: true, OpacityPercent: 85) };
            win.ApplyPresentation(locked);
            var location = new Point(win.Left,win.Top);
            win.CenterLauncher();
            Check(win.IsLayoutLocked && win.Opacity == .85 && location == new Point(win.Left,win.Top), "Locked position and per-pixel opacity.");
            win.ApplyPresentation(initial);
            win.SetLauncherScale(125);
            Pump();
            Check(Math.Abs(win.ActualWidth - 95) < 1.5 && Math.Abs(win.ActualHeight - 312.5) < 1.5, "Dock should scale as a unit.");
            win.SetLauncherRows(0);
            Pump();
            Check(Math.Abs(win.ActualHeight - 187.5) < 1.5, "Removing the last group leaves space only for the add button.");
            Console.WriteLine("PASS compact native launcher HWND, transparent folded handle, 5-row clamp, migration, pin, lock and scaling.");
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
