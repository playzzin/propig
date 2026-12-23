using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ProPig.Habits;

namespace Geuttun.Verify;

internal sealed partial class Preview
{
    private static Button? FindButton(DependencyObject root, string id)
    {
        if (root is Button match && AutomationProperties.GetAutomationId(match) == id) return match;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            if (FindButton(VisualTreeHelper.GetChild(root, i), id) is { } button) return button;
        return null;
    }

    // Test-only captures contain just the fixture controls, never the desktop.
    private void Capture(Window source, string name)
    {
        if (!test || Environment.GetEnvironmentVariable("GEUTTUN_VERIFY_CAPTURES") is not { Length: > 0 } root) return;
        // The controls use translucent brushes over the frame. Capture the
        // frame below the hidden Window's opacity, not just its content.
        var view = (FrameworkElement)VisualTreeHelper.GetChild(source, 0);
        view.UpdateLayout();
        var frame = new RenderTargetBitmap((int)Math.Ceiling(view.ActualWidth), (int)Math.Ceiling(view.ActualHeight),
            96, 96, PixelFormats.Pbgra32);
        frame.Render(view);
        var image = new PngBitmapEncoder();
        image.Frames.Add(BitmapFrame.Create(frame));
        using var file = new FileStream(Path.Combine(root, name), FileMode.CreateNew, FileAccess.Write);
        image.Save(file);
    }

    internal void Check(bool launcherFirst, bool displays)
    {
        if (!test) throw new InvalidOperationException();
        void Drain() => Window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        void Tap(int slot)
        {
            var keys = (UniformGrid)deck.FindName("Keys");
            if (keys.Children.Count != 32 || keys.Children[slot] is not Button { IsEnabled: true } button)
                throw new InvalidOperationException("Missing key " + slot);
            button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, button));
            Drain();
        }

        if (launcherFirst)
        {
            Open(true);
            Drain();
            if (Window.IsVisible || dock?.IsVisible != true || launcher == null)
                throw new InvalidOperationException("Direct launcher entry must not show the deck.");
            Capture(dock, "verification-direct.png");
            var first = dock;
            Open(true);
            if (dock != first) throw new InvalidOperationException("Duplicate standalone launcher.");
        }
        Open(false);
        Drain();
        Capture(Window, "verification-home.png");
        Tap(8);
        if (!status.Text.Contains("작업실", StringComparison.Ordinal))
            throw new InvalidOperationException("A linked group left the verification host.");
        Tap(0);
        if (dock?.IsVisible != true || launcher == null || store.LinkedLauncher.Read().Groups.Count != 4)
            throw new InvalidOperationException("Launcher didn't open.");
        var firstDock = dock;
        Capture(firstDock, "verification-launcher.png");
        var id = "QuickLauncherRun-" + store.LinkedLauncher.Read().Groups.First().Id;
        if (FindButton(launcher, id) is not { } target || !launcher.HandleTransferKey(Key.C, target) ||
            buttonClipboard?.GetDataPresent(ProgramTransfer.LauncherFormat, false) != true)
            throw new InvalidOperationException("The trial did not copy into its private button clipboard.");
        ShowLauncher();
        if (firstDock != dock) throw new InvalidOperationException("Launcher opened twice.");
        Tap(4);
        if (store.Read().ActivePageId == "home") throw new InvalidOperationException("Page key did not switch.");
        Capture(Window, "verification-web.png");
        Tap(0);
        if (!status.Text.Contains("일정", StringComparison.Ordinal)) throw new InvalidOperationException("Expected intercepted URL.");
        Tap(30);
        Tap(6);
        if (store.ActiveProfile(store.Read()) == "default") throw new InvalidOperationException("Profile did not switch.");
        Tap(2);
        if (store.ActiveProfile(store.Read()) != "default") throw new InvalidOperationException("Profile did not round trip.");
        deck.OpenEditor();
        Drain();
        if (!deck.IsEditing) throw new InvalidOperationException("Could not enter editor.");
        Capture(Window, "verification-editor.png");
        var edit = (Button)deck.FindName("Edit");
        edit.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, edit));
        Drain();
        if (deck.IsEditing) throw new InvalidOperationException("Could not leave editor.");
        static void CheckSize(Size before, Size after)
        {
            if (Math.Abs(before.Width - after.Width) > 1.5 || Math.Abs(before.Height - after.Height) > 1.5)
                throw new InvalidOperationException($"Launcher lost zoom across open: {before} -> {after}.");
        }
        var expanded = firstDock.WidgetBounds.Size;
        firstDock.Close();
        Drain();
        if (dock != null || launcher != null) throw new InvalidOperationException("Dock not closed.");
        ShowLauncher();
        Drain();
        if (dock == null || firstDock == dock) throw new InvalidOperationException("Dock did not reopen.");
        CheckSize(expanded, dock.WidgetBounds.Size);
        var nextProfile = FindButton(dock, "QuickLauncherProfileNext") ?? throw new InvalidOperationException("No next profile.");
        nextProfile.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, nextProfile));
        Drain();
        var overflow = store.LinkedLauncher.Read();
        if (overflow.Groups.Count != 6) throw new InvalidOperationException("No overflow profile.");
        var lastKey = "QuickLauncherRun-" + overflow.Groups[^1].Id;
        var nextPage = FindButton(dock, "QuickLauncherPageNext") ?? throw new InvalidOperationException("No next page.");
        nextPage.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, nextPage));
        Drain();
        if (FindButton(dock, lastKey) == null) throw new InvalidOperationException("The next page did not appear.");
        var another = dock.WidgetBounds.Size;
        dock.Close();
        Drain();
        ShowLauncher();
        Drain();
        if (dock == null || launcher == null) throw new InvalidOperationException("No overflow dock.");
        CheckSize(another, dock.WidgetBounds.Size);
        if (FindButton(dock, lastKey) == null) throw new InvalidOperationException("The last button page did not reopen.");
        Capture(dock, "verification-reopened.png");
        var previous = FindButton(dock, "QuickLauncherProfilePrevious") is { IsVisible: true } back
            ? back : FindButton(dock, "QuickLauncherProfileNext");
        if (previous is not { IsVisible: true, IsEnabled: true })
            throw new InvalidOperationException("No visible profile switch.");
        previous.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, previous));
        Drain();
        CheckSize(expanded, dock.WidgetBounds.Size);
        dock.Close();
        Drain();
        var path = store.LinkedLauncher.FilePath;
        var before = File.ReadAllBytes(path);
        var placement = layout.ReadOrUpdate().Placement(WidgetEntry.QuickLauncher.Id);
        Button retry;
        using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            ShowLauncher();
            Drain();
            if (dock == null || launcher == null || FindButton(launcher, "LauncherRecoverySlot") == null)
                throw new InvalidOperationException("Missing launcher recovery controls.");
            if (FindButton(launcher, "LauncherRetrySlot") == null) throw new InvalidOperationException("Missing launcher retry.");
            Capture(dock, "verification-recovery.png");
            dock.Close();
            Drain();
            var closed = layout.ReadOrUpdate().Placement(WidgetEntry.QuickLauncher.Id);
            if ((placement.Width, placement.Height, placement.Left, placement.Top) != (closed.Width, closed.Height, closed.Left, closed.Top))
                throw new InvalidOperationException("A recovery panel overwrote the last usable placement.");
            ShowLauncher();
            Drain();
            if (dock == null || launcher == null || FindButton(launcher, "LauncherRetrySlot") is not { } again)
                throw new InvalidOperationException("A second locked open lost recovery.");
            retry = again;
        }
        retry.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, retry));
        Drain();
        if (FindButton(launcher, id) == null || !before.SequenceEqual(File.ReadAllBytes(path)))
            throw new InvalidOperationException("Recovery must re-read, never replace, a locked launcher profile.");
        CheckSize(expanded, dock.WidgetBounds.Size);
        if (displays) CheckDisplays(Drain);
        Window.Close();
    }

    private void CheckDisplays(Action drain)
    {
        if (!test || dock == null) throw new InvalidOperationException("A temporary verification session is required.");
        var screens = ProPigWindow.WidgetMonitors();
        if (screens.Count == 0) throw new InvalidOperationException("No monitor available.");
        var next = FindButton(dock, "QuickLauncherProfileNext") ?? throw new InvalidOperationException("Missing second profile.");
        next.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, next));
        drain();
        var shortcuts = store.LinkedLauncher.FilePath;
        var lastKey = "QuickLauncherRun-" + store.LinkedLauncher.Read().Groups[^1].Id;
        var bytes = File.ReadAllBytes(shortcuts);
        foreach (var screen in screens)
        {
            string label = $"{screen.Pixels.Width}x{screen.Pixels.Height} {screen.Scale:P0}";
            var work = screen.Work;
            var point = new Point(work.Left + 80, work.Top + 42);
            var first = WidgetMonitor.Fit(work, new Rect(point, dock.LauncherExpandedFor(work.Size)));
            dock.MoveToWidgetMonitor(screen, first);
            drain();
            var expected = WidgetMonitor.Fit(work, new Rect(first.TopLeft, dock.LauncherExpandedFor(work.Size)));
            dock.Close();
            drain();
            ShowLauncher();
            drain();
            if (dock == null || ProPigWindow.GetMonitor(dock) != screen.Handle || !dock.LauncherTouchSize ||
                FindButton(dock, lastKey) == null ||
                Math.Abs(VisualTreeHelper.GetDpi(dock).DpiScaleX - screen.Scale) > .01)
                throw new InvalidOperationException($"Launcher restored at the wrong scale or display on {label}.");
            var actual = ProPigWindow.WidgetScreenBounds(dock);
            if (Math.Abs(actual.Left - expected.Left * screen.Scale) > 1.5 ||
                Math.Abs(actual.Top - expected.Top * screen.Scale) > 1.5 ||
                Math.Abs(actual.Width - expected.Width * screen.Scale) > 1.5 ||
                Math.Abs(actual.Height - expected.Height * screen.Scale) > 1.5 ||
                !bytes.SequenceEqual(File.ReadAllBytes(shortcuts)))
                throw new InvalidOperationException($"Launcher position, size or shortcuts changed on {label}.");
            Console.WriteLine($"PASS {label} move, save, close and reopen with the same size, location, zoom, profile and last page.");
        }
    }
}
