using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using ProPig.Habits;

internal static partial class GeuttunDeckEditorFlowChecks
{
    private static void CheckDeckFullscreen(ProPigWindow host, GeuttunDeckView view, GeuttunDeckStore store)
    {
        var before = host.WidgetBounds;
        var anchor = host.CaptureMonitorAnchor(before);
        var layout = File.ReadAllBytes(store.FilePath);
        var title = host.Title;
        var hwnd = new WindowInteropHelper(host).Handle;
        var screens = WindowsLaunchMonitor.ReadDisplays();
        var home = WorkspaceDeckPlacement.Capture(host, screens);
        var displays = ProPigWindow.WidgetMonitors();
        var monitor = displays.Single(m => m.Handle == ProPigWindow.GetMonitor(host));
        var toggle = (Button)host.Template.FindName("DeckFullscreenButton", host);
        void ClickToggle()
        {
            var peer = UIElementAutomationPeer.CreatePeerForElement(toggle)!;
            ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)!).Invoke();
            Pump();
        }
        void Restored()
        {
            var now = host.RestoreBounds;
            Check(!host.IsDeckFullscreen && host.WindowState == WindowState.Normal &&
                (now.TopLeft - before.TopLeft).Length < 1.6 && (now.BottomRight - before.BottomRight).Length < 1.6 &&
                host.Title == title && File.ReadAllBytes(store.FilePath).SequenceEqual(layout),
                $"Fullscreen exit restores the window and preserves the original profile. Expected {before}, got {now}.");
        }
        Check(toggle.IsVisible && toggle.IsEnabled && toggle.TranslatePoint(new Point(), host).X > host.ActualWidth - 130 &&
            AutomationProperties.GetName(toggle) == "전체 화면", "The deck has a named fullscreen action at top right.");
        ClickToggle();
        var pixels = monitor.Pixels;
        var dpi = VisualTreeHelper.GetDpi(host);
        var origin = host.PointToScreen(new Point());
        Check(host.IsDeckFullscreen && toggle.IsVisible && AutomationProperties.GetName(toggle) == "전체 화면 종료" &&
            (origin - pixels.TopLeft).Length < 1.6 && Math.Abs(host.ActualWidth * dpi.DpiScaleX - pixels.Width) < 1.6 &&
            Math.Abs(host.ActualHeight * dpi.DpiScaleY - pixels.Height) < 1.6 && new WindowInteropHelper(host).Handle == hwnd,
            $"The same HWND fills its own screen. Expected {pixels}, got {origin}, {host.ActualWidth}×{host.ActualHeight} at {dpi.DpiScaleX}.");
        Check(host.WidgetBounds == before && !host.WidgetWasMaximized && host.CaptureMonitorAnchor(host.WidgetBounds) == anchor &&
            WorkspaceDeckPlacement.Capture(host, screens) == home, "Fullscreen does not leak into autosave or workspace capture.");
        Capture(host, "xl-fullscreen.png");
        Check(GeuttunDeckInspectorChecks.SendKey(view, Key.Escape), "Unconsumed Escape returns to the deck.");
        Pump(); Restored();
        Check(GeuttunDeckInspectorChecks.SendKey(view, Key.F11), "F11 enters from the deck.");
        Pump();
        Check(host.IsDeckFullscreen, "F11 and the title button enter the same mode.");
        ClickToggle(); Restored();
        ClickToggle();
        Check(GeuttunDeckInspectorChecks.SendKey(view, Key.F11), "F11 returns from fullscreen.");
        Pump(); Restored();
        ClickToggle();
        host.SetWidgetCollapsed(true); Pump();
        Check(!toggle.IsVisible && host.IsWidgetCollapsed && !host.IsDeckFullscreen, "Folding leaves fullscreen and hides its control.");
        host.SetWidgetCollapsed(false); Pump(); Restored();
        host.IsEditingLayout = true; Pump();
        Check(!ProPigWindow.ToggleDeckFullscreenCommand.CanExecute(null, host), "Layout editing keeps control of window geometry.");
        host.IsEditingLayout = false;
        host.ApplyPresentation(new DesktopWidgetPlacement { Window = new(LockPosition: true) }); Pump();
        Check(!ProPigWindow.ToggleDeckFullscreenCommand.CanExecute(null, host), "The movement lock is respected.");
        host.ApplyPresentation(new DesktopWidgetPlacement()); Pump();
        Check(toggle.IsEnabled, "Unlocking immediately restores the fullscreen button without another mouse move.");
        Restored();
        host.WindowState = WindowState.Maximized; Pump();
        ClickToggle();
        Check(host.IsDeckFullscreen && host.WidgetWasMaximized, "Fullscreen remembers an already maximized deck.");
        ClickToggle();
        Check(host.WindowState == WindowState.Maximized, "Exit restores the prior maximized state.");
        host.WindowState = WindowState.Normal; Pump();
        Restored();
        if (home != null)
        {
            var placement = new WorkspaceDeckPlacement(home, false);
            ClickToggle();
            host.RevealWidget(); Pump();
            Check(host.IsDeckFullscreen, "Finding an already visible fullscreen deck keeps its mode.");
            Check(placement.Place(host, screens, home with { X = .08, Y = .08 }) && !host.IsDeckFullscreen,
                "An explicit workspace restore leaves fullscreen before applying the new frame.");
            Pump(); ClickToggle();
            Check(host.IsDeckFullscreen && placement.Undo(host, screens) && !host.IsDeckFullscreen,
                "Undo compares windowed bounds even when fullscreen was entered after restore.");
            Pump(); Restored();
            Console.WriteLine("PASS deck fullscreen during workspace restore and undo.");
        }
        else Console.WriteLine("SKIP workspace placement on a desktop without stable monitor identifiers.");
        foreach (var display in displays.Where(m => m.Handle != monitor.Handle))
        {
            var work = display.Work;
            host.MoveToWidgetMonitor(display, WidgetMonitor.Fit(work, new Rect(work.Left + 14, work.Top + 12,
                Math.Min(720, work.Width), Math.Min(400, work.Height))));
            Pump();
            var prior = ProPigWindow.WidgetScreenBounds(host);
            Check(ProPigWindow.GetMonitor(host) == display.Handle, "Fixture moved to a secondary display.");
            var windowDpi = WindowsLaunchMonitor.GetDpiForWindow(hwnd);
            var visualDpi = VisualTreeHelper.GetDpi(host);
            Check(windowDpi == Math.Round(display.Scale * 96) &&
                Math.Abs(visualDpi.DpiScaleX - display.Scale) < .001 && Math.Abs(visualDpi.DpiScaleY - display.Scale) < .001,
                $"Fullscreen starts in physical monitor coordinates. Display {display.Scale:P0}, HWND {windowDpi}, WPF {visualDpi.DpiScaleX:P0}.");
            ClickToggle();
            Check(host.IsDeckFullscreen && ProPigWindow.WidgetScreenBounds(host) == display.Pixels,
                $"Fullscreen follows the current monitor at {display.Scale:P0}: {display.Pixels} / {ProPigWindow.WidgetScreenBounds(host)}.");
            ClickToggle();
            var actual = ProPigWindow.WidgetScreenBounds(host);
            Check(!host.IsDeckFullscreen && (actual.TopLeft - prior.TopLeft).Length < 2 &&
                (actual.BottomRight - prior.BottomRight).Length < 2, $"Window restored at {display.Scale:P0}: {prior} / {actual}.");
        }
        host.RestoreWidgetGeometry(before, anchor, monitor.Work, false); Pump();
        Restored();
        Console.WriteLine($"PASS deck fullscreen round trip on {displays.Count} display(s), " +
            $"{displays.Select(m => m.Scale).Distinct().Count()} DPI scale(s), {displays.Count(m => m.Pixels.Left < 0 || m.Pixels.Top < 0)} negative origin(s).");
        Console.WriteLine("PASS deck fullscreen, physical monitor, F11/Escape, fold, lock, saved bounds, workspace and profile preservation.");
    }
}
