using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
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

        CheckPresetPositions(primary, left, right);
        var corrupt = JsonSerializer.Deserialize<JsonElement>(
            """{"guest":[{"Name":"partial","Windows":{"clock":{"Width":480}}},{"Name":"overflow","Windows":{"clock":{"Left":1e999,"Top":0,"Width":480,"Height":360}}}]}""");
        Check(WidgetLayoutPreset.Read(corrupt, "guest").Count == 0,
            "Partial and overflowing presets must be ignored independently from the active layout.");
        Check(WidgetLayoutPreset.Read(JsonSerializer.SerializeToElement("damaged envelope"), "guest").Count == 0,
            "An unreadable preset envelope must not affect the active layout.");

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
        var negative = left.WorkPixels;
        var near = new Rect(negative.Left + 8, negative.Top + 4, 300, 240);
        var snapped = WidgetSnap.Calculate(near, negative, []);
        Check(snapped.Bounds.TopLeft == negative.TopLeft && snapped.GuideX == negative.Left && snapped.GuideY == negative.Top &&
            WidgetSnap.Calculate(snapped.Bounds, negative, []) == snapped, "Both guides must stay on the snapped pixel, including zero offset.");
        var proposed = new Rect(200, 210, 300, 200);
        var peer = WidgetSnap.Calculate(proposed, primary.WorkPixels, [new(508, 260, 200, 180), new(503, 280, 200, 180)]);
        Check(peer.Bounds.Right == 503 && peer.GuideX == 503 && peer.GuideY == null, "Only the closest eligible neighbour gets a guide.");
        Check(WidgetSnap.Calculate(proposed, primary.WorkPixels, [new(502, 590, 200, 80)]) == new WidgetSnap(proposed, null, null),
            "A distant cross axis must not produce a guide.");
        var deckSize = WidgetPresentation.DefaultSize(WidgetEntry.ById("mirabox")!);
        Check(WidgetPresentation.FitSize(WidgetEntry.ById("mirabox")!, deckSize, new Size(2048, deckSize.Height / 2)) ==
            new Size(deckSize.Width / 2, deckSize.Height / 2), "A height-limited MiraBox preset preserves the deck aspect ratio.");
        Console.WriteLine("PASS same-DPI and mixed-DPI placement, negative monitors, disconnect, legacy and partial layout data.");
    }

    private static void CheckPresetPositions(WidgetMonitor primary, WidgetMonitor left, WidgetMonitor right)
    {
        left = left with { StableId = "stable-b" };
        right = right with { StableId = "stable-c" };
        var clone = left with { Handle = 4, Device = "display-z", StableId = "stable-a" };
        var below = left with { Handle = 5, Pixels = new Rect(left.Pixels.Left, 200, 1200, 800), StableId = "stable-0" };
        var order = WidgetPresetDisplay.Order([right, left, below, clone, primary]);
        Check(order.SequenceEqual([primary, clone, left, below, right]),
            "Slots must sort primary, physical x, physical y, then ordinal stable ID.");
        var bounds = new Rect(left.Work.Left + 200, left.Work.Top + 240, 400, 480);
        var anchor = new WidgetMonitorAnchor(left.Device, 200, 240);
        var display = WidgetPresetDisplay.Capture(bounds, anchor, order)!;
        Check(display is { MonitorSlot: 2, Rect: { X: 0.125, Y: 0.25, Width: 0.25, Height: 0.5 }, Scale: 1.5 },
            "Physical work area must determine the ratios even for a negative origin at 150%.");
        var stored = new WidgetLayoutPreset("mixed DPI", new()
        {
            ["clock"] = new(bounds.Left, bounds.Top, bounds.Width, bounds.Height, anchor, 115, display)
        });
        var preset = WidgetLayoutPreset.Read(WidgetLayoutPreset.Write(null, "guest", [stored]), "guest").Single();
        var placement = preset.Windows["clock"];
        var live = new DesktopWidgetPlacement { Window = new(DimOnHover: true), HiddenParts = ["date"] };
        placement.ApplyTo(live, order);
        Check(preset.CanApply(null) && live.ScalePercent == 115 && live.Window.DimOnHover && !live.IsVisible("date") &&
            live.Left == bounds.Left && live.Top == bounds.Top && live.Width == bounds.Width && live.MonitorAnchor == anchor,
            "Unchanged screens must restore exact local bounds and preserve other widget settings.");

        var resized = left with { WorkPixels = new Rect(-1280, -180, 1280, 800), Scale = 1 };
        placement.ApplyTo(live, WidgetPresetDisplay.Order([primary, resized]));
        Check(live.Left == -1120 && live.Top == 20 && live.Width == 320 && live.Height == 400,
            "DPI and work-area changes must use ratios even when the Windows display name is unchanged.");
        var renamed = resized with { Device = "renumbered" };
        placement.ApplyTo(live, WidgetPresetDisplay.Order([primary, renamed]));
        Check(live.MonitorAnchor == new WidgetMonitorAnchor(renamed.Device, 160, 200) && live.Left == -1120,
            "A renumbered Windows display with the same stable ID must use its current work area.");
        var reused = resized with { StableId = "replacement" };
        placement.ApplyTo(live, WidgetPresetDisplay.Order([right, reused, primary]));
        Check(live.MonitorAnchor == new WidgetMonitorAnchor(primary.Device, 240, 258) && live.Width == 480 && live.Height == 516 &&
            placement.MonitorAnchor == anchor, "A disconnected target must fall back to slot zero even when another screen reused its name.");

        var overflow = WidgetPresetDisplay.Capture(new Rect(bounds.X, bounds.Y, 2400, 1400), new(left.Device, -50, 1300), order);
        Check(overflow?.Rect == new WidgetPresetRect(0, 0, 1, 1) && placement.MonitorAnchor == anchor,
            "A window extending outside its source work area must produce a valid fitted portable rectangle.");
    }

    internal static void RunWindows()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                HabitApp.EnablePerMonitorDpi();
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
            window.AddWidgetMenu(WidgetEntry.ById("clock")!, () => { }, _ => { }, () => { }, () => { }, _ => { }, () => [], () => { });
            window.PlaceOnWidgetMonitor(monitor, bounds);
            window.Show();
            var pixels = ProPigWindow.WidgetScreenBounds(window);
            var dpi = VisualTreeHelper.GetDpi(window);
            Check(Math.Abs(dpi.DpiScaleX - monitor.Scale) < 0.01 && Math.Abs(dpi.DpiScaleY - monitor.Scale) < 0.01,
                $"The HWND rendered at {dpi.DpiScaleX:P0} instead of its target monitor's {monitor.Scale:P0}.");
            Check(monitor.WorkPixels.Contains(pixels) && Math.Abs(pixels.Left - bounds.Left * monitor.Scale) <= 1 &&
                Math.Abs(pixels.Top - bounds.Top * monitor.Scale) <= 1, "The actual HWND must open inside the target working area.");
            CheckNativeSnap(window, monitor);
            var anchor = window.CaptureMonitorAnchor(window.WidgetBounds) ?? throw new InvalidOperationException("No monitor anchor saved.");
            var missing = new WidgetMonitorAnchor("disconnected-fixture", 10, 10);
            Check(window.RestoreWidgetGeometry(new Rect(-100000, -100000, 320, 320), missing, Rect.Empty, false) &&
                window.MonitorWorkArea().Contains(window.WidgetBounds), "A disconnected edit anchor must roll back inside the current work area.");
            return anchor;
        }
        finally { window.Close(); }
    }

    private static void CheckNativeSnap(ProPigWindow window, WidgetMonitor monitor)
    {
        var existing = PresentationSource.CurrentSources.OfType<HwndSource>().ToHashSet();
        var hwnd = new WindowInteropHelper(window).Handle;
        var foreground = GetForegroundWindow();
        var work = monitor.WorkPixels;
        int[] moving = [(int)work.Left + 6, (int)work.Top + 7, (int)work.Left + 306, (int)work.Top + 207];
        var data = Marshal.AllocHGlobal(16);
        try
        {
            Marshal.Copy(moving, 0, data, 4);
            SendMessage(hwnd, 0x0216, 0, data);
            Marshal.Copy(data, moving, 0, 4);
            var guides = PresentationSource.CurrentSources.OfType<HwndSource>().Where(source => !existing.Contains(source)).ToArray();
            Check(moving[0] == work.Left && moving[1] == work.Top && guides.Length == 2 &&
                guides.All(line => IsWindowVisible(line.Handle) && (GetWindowLong(line.Handle, -20) & 0x080000a0) == 0x080000a0) &&
                GetForegroundWindow() == foreground, "The two visible snap guides must be input-transparent, nonactivating tool windows.");
            SendMessage(hwnd, 0x001F, 0, 0);
            Check(guides.All(line => !IsWindowVisible(line.Handle)), "Cancelling the drag must hide both guides.");
            SendMessage(hwnd, 0x0216, 0, data);
            SendMessage(hwnd, 0x0232, 0, 0);
            Check(guides.All(line => !IsWindowVisible(line.Handle)), "Releasing an already aligned drag must also clear the guides.");
        }
        finally { Marshal.FreeHGlobal(data); }
    }

    [DllImport("user32.dll")] private static extern nint SendMessage(nint hwnd, uint message, nint wParam, nint lParam);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(nint hwnd, int index);
}
