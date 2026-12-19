using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;

namespace ProPig.Habits;

internal sealed partial class QuickLauncherView
{
    private HwndSource? inputHost;
    private Window? keyHost;
    private ProPigWindow? displayHost;
    private DispatcherOperation? measureDock;
    private bool inputSuspended;
    private int refreshQueued;
    private int inputSession = 1;
    private int launchGeneration;
    private bool resettingInput;
    private bool DockInputBlocked => inputSuspended || resettingInput || DuoPrivacy.Current.Active;

    private void AttachInputMonitor()
    {
        if (!IsVisible || !Live || PresentationSource.FromVisual(this) is not HwndSource host || host == inputHost) return;
        DetachInputMonitor();
        inputHost = host;
        host.AddHook(DockSystemMessage);
        var owner = Window.GetWindow(this);
        if (owner != null && (owner is ProPigWindow { HasLauncherDock: true } || ReferenceEquals(owner.Content, this)))
        {
            keyHost = owner;
            owner.PreviewKeyDown += OnBareDockKey;
        }
        if (owner is ProPigWindow { HasLauncherDock: true } window)
        {
            displayHost = window;
            window.LocationChanged += QueueRoom;
            window.SizeChanged += QueueRoom;
            window.DpiChanged += QueueRoom;
            window.LauncherZoomChanged += QueueRoom;
            QueueRoom(window, EventArgs.Empty);
        }
    }

    // Windows initially focuses the host. Route navigation without stealing focus
    // from another app, a text field, an active manager or a real shortcut button.
    private void OnBareDockKey(object sender, KeyEventArgs e)
    {
        if (e.Handled || !ReferenceEquals(e.OriginalSource, sender) || DockInputBlocked || !IsVisible ||
            !Live || busy || dockFolded || ManagerWindow != null || menu?.IsOpen == true || ProgramFinder?.IsOpen == true) return;
        if (e.Key == Key.F1 || Keyboard.Modifiers == ModifierKeys.Control &&
            e.Key is Key.K or Key.N or Key.Z or Key.Y or Key.PageUp or Key.PageDown or Key.OemComma)
            OnKeyDown(sender, e);
        else if (knobGroup != null || pendingWheel != 0 ||
            e.Key is Key.PageUp or Key.PageDown || e.Key == Key.System && e.SystemKey is Key.Left or Key.Right)
            NavigationKeys(sender, e);
    }

    private void QueueRoom(object? sender, EventArgs args)
    {
        if (measureDock is { Status: DispatcherOperationStatus.Pending } || Dispatcher.HasShutdownStarted) return;
        measureDock = Dispatcher.InvokeAsync(() =>
        {
            measureDock = null;
            if (displayHost is { IsVisible: true } owner && !DockInputBlocked && Live)
            {
                using var coordinates = HabitApp.UseMonitorDpi();
                FitDockToScreen(owner.LauncherViewport, owner.LauncherTouchSize);
            }
        }, DispatcherPriority.Loaded);
    }

    private void DetachInputMonitor()
    {
        if (inputHost is { IsDisposed: false }) inputHost.RemoveHook(DockSystemMessage);
        if (keyHost != null) keyHost.PreviewKeyDown -= OnBareDockKey;
        keyHost = null;
        if (displayHost is { } window)
        {
            window.LocationChanged -= QueueRoom;
            window.SizeChanged -= QueueRoom;
            window.DpiChanged -= QueueRoom;
            window.LauncherZoomChanged -= QueueRoom;
            displayHost = null;
        }
        measureDock?.Abort();
        measureDock = null;
        dockRoom = Size.Empty;
        inputHost = null;
        inputSuspended = resettingInput = false;
        launchGeneration++;
        retryGroup = null;
        Interlocked.Increment(ref inputSession);
    }

    // Listen on the visible top-level window. Neither device ownership nor raw HID input is needed.
    private nint DockSystemMessage(nint hwnd, int message, nint code, nint data, ref bool handled)
    {
        const int PowerBroadcast = 0x0218, Suspend = 4, Resume = 7, AutomaticResume = 18;
        const int DisplayChange = 0x007e;
        bool deviceChanged = message == DisplayChange || WorkspaceReconnect.DeviceChanged(message, code);
        if (!deviceChanged && !(message == PowerBroadcast && code is Suspend or Resume or AutomaticResume)) return 0;
        if (message == PowerBroadcast) inputSuspended = code == Suspend;
        // An already-dispatched item can finish while we sleep. Never continue its queue
        // on a different desktop, even after the layout has finished reconnecting.
        launchGeneration++;
        retryGroup = null;
        if (!IsVisible || !Live || dockFolded) return 0;
        resettingInput = true;
        // A USB-only KVM can switch without raising DisplaySettingsChanged.
        ResetPendingDial(WorkspaceReconnect.Settle);
        drag = null;
        ClearHighlight();
        StopNotice();
        if (IsMouseCaptureWithin) Mouse.Capture(null);
        // Block a queued press until the old targets have been replaced outside the native hook.
        StopInputObservation();
        QueueDockRefresh();
        return 0;
    }

    private void StopInputObservation()
    {
        var manual = manualExe;
        StopAppSwitch();
        manualExe = manual; // A hardware change alone must not override a manually chosen profile.
    }

    // SystemEvents can arrive on a background thread and several times for one preference change.
    private void QueueDockRefresh()
    {
        var session = Volatile.Read(ref inputSession);
        if (Dispatcher.HasShutdownStarted || Interlocked.Exchange(ref refreshQueued, session) == session) return;
        Dispatcher.InvokeAsync(() =>
        {
            Interlocked.CompareExchange(ref refreshQueued, 0, session);
            if (session != inputSession) return;
            bool reconnected = resettingInput && !inputSuspended;
            resettingInput = false;
            if (!Live || !IsVisible) return;
            if (displayHost is { IsVisible: true } owner)
                (dockRoom, touchNavigation) = (owner.LauncherViewport, owner.LauncherTouchSize);
            PaintDock();
            if (!dockFolded) RenderDock();
            if (inputSuspended) StopInputObservation();
            else if (reconnected && !dockFolded) RetryDial();
        }, DispatcherPriority.Loaded);
    }

    private static void AnnounceStatus(TextBlock status, string message)
    {
        status.Text = message;
        AutomationProperties.SetName(status, message);
        UIElementAutomationPeer.FromElement(status)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private bool TryRefreshNotice(string message, bool warning)
    {
        // Only reuse a passive message. Controls with buttons or a countdown own their lifetime.
        if (DuoPrivacy.Current.Active || busy && warning || knobGroup != null || !IsVisible || dockFolded || dockStatus == null ||
            notification is not { IsOpen: true, IsHitTestVisible: false, Child: Border frame } || noticeTimer == null)
            return false;
        var text = frame.Child switch
        {
            TextBlock single => single,
            StackPanel { Children.Count: 1 } stack => stack.Children[0] as TextBlock,
            _ => null
        };
        if (text == null || frame.BorderBrush != (warning ? DockLine : Accent) || frame.Background != Colors.Sheet) return false;
        AnnounceStatus(dockStatus, message);
        text.Text = message;
        text.Foreground = DockInk;
        noticeTimer.Stop();
        noticeTimer.Interval = TimeSpan.FromSeconds(warning ? 4 : 2);
        noticeTimer.Start();
        return true;
    }
}
