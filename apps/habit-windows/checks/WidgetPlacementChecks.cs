using System.Runtime.ExceptionServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using ProPig.Habits;

internal static class WidgetPlacementChecks
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    internal static void Run()
    {
        var primary = new WidgetMonitor(1, "primary", new Rect(0, 0, 1920, 1080), new Rect(0, 48, 1920, 1032), 1, true);
        var left = new WidgetMonitor(2, "left", new Rect(-2560, -200, 2560, 1440), new Rect(-2560, -200, 2400, 1440), 1.5, false);
        var right = new WidgetMonitor(3, "right", new Rect(1920, 0, 2560, 1440), new Rect(1920, 0, 2560, 1400), 1.5, false);
        var legacy = JsonSerializer.Deserialize<DesktopWidgetPlacement>("""{"Left":-1500,"Top":-100,"Width":480,"Height":360}""")!;
        foreach (var screen in new[] { left, left with { Scale = 1 } })
        {
            var restored = WidgetMonitor.Restore(legacy, [primary, screen]);
            Check(restored == (screen, new Point(-1500, -100)), "Legacy mixed/equal-DPI layouts must restore on the negative monitor.");
        }

        var ambiguous = new DesktopWidgetPlacement { Left = 1350, Top = 100 };
        Check(WidgetMonitor.Restore(ambiguous, [right, primary])?.Monitor == primary,
            "Ambiguous legacy coordinates must resolve consistently with primary priority.");
        ambiguous.MonitorAnchor = new(right.Device, 70, 100);
        Check(WidgetMonitor.Restore(ambiguous, [primary, right]) == (right, new Point(1350, 100)),
            "The saved monitor must win when legacy DIPs overlap across screens.");
        var moved = right with { Pixels = left.Pixels, WorkPixels = left.WorkPixels, Scale = 1.25 };
        Check(WidgetMonitor.Restore(ambiguous, [primary, moved]) == (moved, new Point(-1978, -60)),
            "A saved offset must follow the display when its DPI and position change.");
        Check(WidgetMonitor.Restore(ambiguous, [primary]) == null && WidgetMonitor.Restore(legacy, [primary]) == null,
            "A disconnected monitor must return to normal on-screen placement, even with overlapping legacy coordinates.");

        var partial = JsonSerializer.Deserialize<DesktopWidgetPlacement>("""{"Left":-1500,"Width":480,"MonitorAnchor":{"Device":"left","X":10}}""")!;
        Check(WidgetMonitor.Restore(partial, [primary, left]) == null && partial.Width == 480,
            "Partial position data must use default placement while keeping a saved size.");
        partial.Top = -100;
        Check(WidgetMonitor.Restore(partial, [primary, left])?.Monitor == left,
            "A partial monitor anchor can still use complete legacy coordinates.");
        var work = left.Work;
        var fit = WidgetMonitor.Fit(work, new Rect(work.Right - 10, work.Bottom - 10, 480, 360));
        Check(fit.TopLeft == new Point(work.Right - 480, work.Bottom - 360) && work.Contains(fit),
            "Fit the whole restored widget to the target work area, including an occupied taskbar edge.");
        Check(WidgetMonitor.Fit(primary.Work, new Rect(20, 12, 300, 250)).Top == 48,
            "A legacy origin under the taskbar must clamp to the work area.");
        Console.WriteLine("PASS same-DPI and mixed-DPI placement, negative monitors, disconnect, legacy and partial layout data.");
    }

    internal static void RunWindows()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                app.Resources.MergedDictionaries.Add(new ResourceDictionary
                {
                    Source = new Uri("pack://application:,,,/ProPig.Habits;component/HabitTheme.xaml")
                });
                var monitors = ProPigWindow.WidgetMonitors();
                Check(monitors.Count > 0, "No displays available for a native placement check.");
                foreach (var monitor in monitors)
                {
                    var work = monitor.Work;
                    var bounds = WidgetMonitor.Fit(work, new Rect(work.Right - 12, work.Bottom - 12, 320, 320));
                    var position = OpenCheckWindow(monitor, bounds);
                    var placement = new DesktopWidgetPlacement { MonitorAnchor = position };
                    var restored = WidgetMonitor.Restore(placement, monitors);
                    Check(restored?.Monitor == monitor && (restored.Value.Position - bounds.TopLeft).Length <= 1 / monitor.Scale,
                        "The saved monitor anchor must reconstruct the same physical position.");
                    OpenCheckWindow(monitor, new Rect(restored!.Value.Position, bounds.Size));
                    Console.WriteLine($"PASS open and reopen fixture HWND at {monitor.Scale:P0} DPI in physical work area {monitor.WorkPixels}.");
                }
                app.Shutdown();
            }
            catch (Exception error) { failure = error; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private static WidgetMonitorAnchor OpenCheckWindow(WidgetMonitor monitor, Rect bounds)
    {
        var window = new ProPigWindow("ProPig placement fixture", bounds.Width, bounds.Height) { ShowActivated = false, ShowInTaskbar = false };
        try
        {
            window.UseWidgetFrame();
            window.PlaceOnWidgetMonitor(monitor, bounds);
            ProPigWindow.WithPhysicalDpi(() => new WindowInteropHelper(window).EnsureHandle());
            window.Show();
            var pixels = ProPigWindow.WidgetScreenBounds(window);
            var dpi = VisualTreeHelper.GetDpi(window);
            Check(Math.Abs(dpi.DpiScaleX - monitor.Scale) < 0.01 && Math.Abs(dpi.DpiScaleY - monitor.Scale) < 0.01,
                $"The HWND rendered at {dpi.DpiScaleX:P0} instead of its target monitor's {monitor.Scale:P0}.");
            Check(monitor.WorkPixels.Contains(pixels) && Math.Abs(pixels.Left - bounds.Left * monitor.Scale) <= 1 &&
                Math.Abs(pixels.Top - bounds.Top * monitor.Scale) <= 1, "The actual HWND must open inside the target working area.");
            return window.CaptureMonitorAnchor(window.WidgetBounds) ?? throw new InvalidOperationException("No monitor anchor saved.");
        }
        finally { window.Close(); }
    }
}
