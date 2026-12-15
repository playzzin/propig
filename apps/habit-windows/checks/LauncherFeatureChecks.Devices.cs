using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using ProPig.Habits;

internal static partial class LauncherFeatureChecks
{
    // Opt in on a real Windows desktop topology. Only test-owned windows move on an isolated desktop.
    private static void Devices()
    {
        if (!DesktopLayerChecks.OnFixtureDesktop()) throw new InvalidOperationException();
        HabitApp.EnablePerMonitorDpi();
        var folder = Directory.CreateTempSubdirectory("geuttun-screens-");
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        try
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            app.Resources.MergedDictionaries.Add(new ResourceDictionary
                { Source = new Uri("pack://application:,,,/ProPig.Habits;component/HabitTheme.xaml") });
            _ = new WidgetThemeResources(app);
            var models = LauncherDeviceCheck.Families([@"USB\VID_5548&PID_1028\a", @"usb\vid_5548&pid_1028\b",
                @"USB\VID_5548&PID_1021&MI_00\c", @"USB\VID_5548&PID_10211\d", @"HID\VID_5548&PID_1021\e"]);
            Pass(models.SequenceEqual(["XL"]), "only known USB parents count, interfaces and duplicates ignored");
            var probe = LauncherDeviceCheck.Read();
            var screens = probe.Screens;
            Console.WriteLine($"INFO USB={string.Join(",", probe.Usb ?? ["unknown"])} KoreanGrammar={probe.Korean} RoomModule={probe.RoomModule}");
            Pass(screens.Length > 0 && screens.Select(d => d.Id).Distinct().Count() == screens.Length,
                $"Windows returned {screens.Length} addressable displays");
            var dialog = LauncherDeviceCheck.Dialog(null, () => "꺼짐");
            dialog.Show();
            var panel = (DockPanel)dialog.Content;
            var bar = (WrapPanel)panel.Children[0];
            var refresh = (Button)bar.Children[1];
            var body = (StackPanel)((ScrollViewer)panel.Children[1]).Content;
            for (int i = 0; i < 2; ++i)
            {
                if (i != 0) refresh.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var limit = Stopwatch.StartNew();
                do
                {
                    Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                    Thread.Sleep(10);
                } while (!refresh.IsEnabled && limit.ElapsedMilliseconds < 6000);
                Pass(refresh.IsEnabled && ((StackPanel)body.Children[1]).Children.OfType<Border>().Count() == 3,
                    "status cards loaded once per request without microphone, network or HID access");
            }
            GeuttunDeckEditorFlowChecks.Capture(panel, "launcher-devices.png");
            dialog.Close();

            var store = new GeuttunDeckStore(folder.FullName, "displays", GeuttunDeckKind.XL);
            var page = store.AddPage("개발").ActivePageId;
            for (int i = 0; i < 5; ++i) store.SetKey(page, i, GeuttunDeckMedia.All[i].ToKey());
            var before = File.ReadAllBytes(store.FilePath);
            var deck = new GeuttunDeckView(store, () => true, _ => throw new InvalidOperationException());
            var window = new ProPigWindow("그뚠xl", 990, 620, "그뚠뎃") { ShowInTaskbar = false, Content = deck };
            window.Show();
            var handle = new WindowInteropHelper(window).Handle;
            void Layout()
            {
                Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                window.UpdateLayout();
            }
            Layout();
            var original = WindowsLaunchMonitor.Frame(handle, screens) ?? throw new InvalidOperationException();
            foreach (var d in screens.OrderByDescending(d => d.Primary))
            {
                var goal = new WorkspaceFrame(d.Id, .01, .01, .98, .98, 1);
                var desired = goal.Fit(d);
                if (!WindowsLaunchMonitor.ApplyFrame(handle, d, goal)) throw new InvalidOperationException();
                Layout();
                var live = WindowsLaunchMonitor.Frame(handle, screens);
                var actual = live?.Fit(d);
                var keys = ((UniformGrid)deck.FindName("Keys")).Children.OfType<Button>().Where(b => b.IsVisible).ToArray();
                string label = $"{d.Bounds.Width}x{d.Bounds.Height} DPI={VisualTreeHelper.GetDpi(window).PixelsPerInchX:F0}";
                Console.WriteLine($"INFO {label} requested={desired} live={actual} keys={keys.Length}");
                if (d.Bounds.Width == 2560 && d.Bounds.Height == 720)
                    GeuttunDeckEditorFlowChecks.Capture(deck, "deck-edge-live.png");
                Pass(live?.Display == d.Id && actual.HasValue && WorkspaceFrame.Near(actual.Value, desired),
                    label + " matched monitor, size and position within 3px");
                Pass(keys.Length >= 32 && keys.All(b => b.ActualHeight >= 44 && b.ActualWidth >= 44),
                    $"{label} {keys.Length} keys min {keys.Min(b => b.ActualWidth):F1}x{keys.Min(b => b.ActualHeight):F1} DIP");
            }
            var home = screens.Single(s => s.Id == original.Display);
            if (!WindowsLaunchMonitor.ApplyFrame(handle, home, original)) throw new InvalidOperationException();
            Layout();
            var restored = WindowsLaunchMonitor.Frame(handle, screens);
            Pass(restored?.Display == original.Display && WorkspaceFrame.Near(restored.Fit(home), original.Fit(home)),
                "returned to original monitor, position and size");
            window.Close();
            Pass(before.SequenceEqual(File.ReadAllBytes(store.FilePath)), "monitor changes preserved the test deck");
        }
        finally { app.Shutdown(); folder.Delete(true); }
    }
}
