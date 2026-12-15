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
    private bool inputSuspended;
    private int refreshQueued;
    private int inputSession = 1;
    private bool resettingInput;
    private bool DockInputBlocked => inputSuspended || resettingInput;

    private void AttachInputMonitor()
    {
        if (!IsVisible || !Live || PresentationSource.FromVisual(this) is not HwndSource host || host == inputHost) return;
        DetachInputMonitor();
        inputHost = host;
        host.AddHook(DockSystemMessage);
    }

    private void DetachInputMonitor()
    {
        if (inputHost is { IsDisposed: false }) inputHost.RemoveHook(DockSystemMessage);
        inputHost = null;
        inputSuspended = resettingInput = false;
        Interlocked.Increment(ref inputSession);
    }

    // Listen on the visible top-level window. Neither device ownership nor raw HID input is needed.
    private nint DockSystemMessage(nint hwnd, int message, nint code, nint data, ref bool handled)
    {
        const int DeviceChange = 0x0219, NodesChanged = 7, Arrival = 0x8000, RemovalComplete = 0x8004;
        const int PowerBroadcast = 0x0218, Suspend = 4, Resume = 7, AutomaticResume = 18;
        const int DisplayChange = 0x007e;
        bool deviceChanged = message == DisplayChange ||
            message == DeviceChange && code is NodesChanged or Arrival or RemovalComplete;
        if (!deviceChanged && !(message == PowerBroadcast && code is Suspend or Resume or AutomaticResume)) return 0;
        if (message == PowerBroadcast) inputSuspended = code == Suspend;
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
        if (busy || !IsVisible || dockFolded || dockStatus == null ||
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
