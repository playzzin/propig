using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Path = System.Windows.Shapes.Path;

namespace ProPig.Habits;

internal sealed partial class QuickLauncherView
{
    private QuickLauncherKnobHotkeys? knob;
    private string? knobGroup;
    private Path? knobRing;
    private DispatcherTimer? knobExpiry;
    private bool showingKnob;
    private TextBlock? knobProbe;
    private HwndSource? knobHost;
    private TextBlock? selectionText;
    private ScaleTransform? selectionScale;
    private int knobChecks;
    private long knobSelectedAt;
    private static readonly TimeSpan SelectionLifetime = TimeSpan.FromSeconds(7);
    private void ProbeKnob(int? direction)
    {
        if (knobProbe == null) return;
        if (direction == null) knobChecks = 0;
        else knobChecks |= direction switch { < 0 => 1, > 0 => 2, _ => 4 };
        string Mark(int bit) => (knobChecks & bit) == 0 ? "○" : "✓";
        var next = (knobChecks & 1) == 0 ? "왼쪽으로 돌려 보세요." :
            (knobChecks & 2) == 0 ? "오른쪽으로 돌려 보세요." :
            (knobChecks & 4) == 0 ? "노브를 눌러 보세요." : "세 입력 모두 확인했어요.";
        knobProbe.Text = $"{Mark(1)} 왼쪽   {Mark(2)} 오른쪽   {Mark(4)} 누름\n{next}";
        AutomationProperties.SetName(knobProbe,knobProbe.Text);
        System.Windows.Automation.Peers.UIElementAutomationPeer.FromElement(knobProbe)?.RaiseAutomationEvent(
            System.Windows.Automation.Peers.AutomationEvents.LiveRegionChanged);
    }

    private void SyncKnob()
    {
        if (!appearance.KnobEnabled || !Live || !IsVisible || dockFolded || state == null) { StopKnob(); return; }
        knob ??= new QuickLauncherKnobHotkeys(step => HandleKnob(step));
        if (knobHost == null && PresentationSource.FromVisual(this) is HwndSource host)
        {
            knobHost = host;
            host.AddHook(WatchKnobDevice);
        }
    }

    // Broadcast messages go to top-level HWNDs, not to the message-only hotkey receiver.
    // A USB reconnect needs no HID ownership or changes to the vendor's mappings.
    private nint WatchKnobDevice(nint hwnd, int message, nint code, nint data, ref bool handled)
    {
        const int WmDeviceChange = 0x0219, DeviceNodesChanged = 7, RemovalComplete = 0x8004;
        const int WmPowerBroadcast = 0x0218, Suspend = 4;
        if ((message == WmDeviceChange && code is DeviceNodesChanged or RemovalComplete) ||
            (message == WmPowerBroadcast && code == Suspend))
        {
            ClearKnobSelection();
            if (knobProbe?.IsVisible == true) ProbeKnob(null);
        }
        return 0;
    }

    private void StopKnob()
    {
        if (knobHost is { IsDisposed: false }) knobHost.RemoveHook(WatchKnobDevice);
        knobHost = null;
        knob?.Dispose();
        knob = null;
        knobChecks = 0;
        ClearKnobSelection();
    }

    private void ClearKnobSelection(bool turning = false)
    {
        knobExpiry?.Stop();
        if (knobGroup != null)
        {
            if (!turning) (Window.GetWindow(this) as ProPigWindow)?.SetKnobActive(false);
            if (dockButtons.TryGetValue(knobGroup, out var button)) AutomationProperties.SetItemStatus(button, "");
            if (!turning) StopNotice();
        }
        if (knobRing?.Parent is Panel parent) parent.Children.Remove(knobRing);
        knobRing = null;
        knobGroup = null;
    }

    // Direction zero is a click. Turning never activates or focuses the window.
    internal bool HandleKnob(int direction)
    {
        if (!compact || !appearance.KnobEnabled || !IsVisible || dockFolded || !Live || state == null ||
            Window.GetWindow(this) is not { IsEnabled:true, WindowState:not WindowState.Minimized } ||
            busy || editingLayout || menu?.IsOpen == true || dockMenu?.ContextMenu?.IsOpen == true ||
            importing != null || drag != null || highlighted != null || IsMouseCaptureWithin ||
            Mouse.LeftButton == MouseButtonState.Pressed || Position() is not {} at) return false;
        if (ManagerWindow != null)
        {
            if (!showingConfiguration || knobProbe?.IsVisible != true) return false;
            ProbeKnob(direction);
            return true;
        }
        var ordered = state.Groups.Where(g=>g.Items.Count > 0 && g.Slot != null).OrderBy(g=>g.Slot).ToArray();
        if (ordered.Length == 0) { DockNotice("먼저 빈칸에 바로가기를 추가하세요.", false); return true; }
        // A queued press must expire even if a busy UI thread delayed the timer callback.
        if (knobGroup != null && Stopwatch.GetElapsedTime(knobSelectedAt) >= SelectionLifetime) ClearKnobSelection();
        int index = Array.FindIndex(ordered,g=>g.Id==knobGroup);
        if (direction == 0)
        {
            if (index < 0) { DockNotice("노브를 돌려 열 항목을 선택하세요.", false); return true; }
            var id = ordered[index].Id;
            ClearKnobSelection();
            _ = Run(at,id,null);
            return true;
        }
        if (index < 0)
        {
            index = direction > 0 ? Array.FindIndex(ordered,g=>g.Slot >= dockPage*CountPerPage)
                : Array.FindLastIndex(ordered,g=>g.Slot < (dockPage+1)*CountPerPage);
            if (index < 0) index = direction > 0 ? 0 : ordered.Length-1;
        }
        else index = (index + Math.Sign(direction) + ordered.Length) % ordered.Length;
        var group = ordered[index];
        int slot = group.Slot!.Value;
        ClearKnobSelection(turning: slot / CountPerPage == dockPage);
        RevealAbsolute(slot);
        if (!Valid(at) || !dockButtons.TryGetValue(group.Id,out var target) || target.Content is not Grid face)
        {
            StopNotice();
            (Window.GetWindow(this) as ProPigWindow)?.SetKnobActive(false);
            return false;
        }
        knobGroup = group.Id;
        (Window.GetWindow(this) as ProPigWindow)?.SetKnobActive(true);
        knobSelectedAt = Stopwatch.GetTimestamp();
        knobRing = new Path { Data = arrangement.Slots[slot % CountPerPage].Face(2.5),
            Stroke = SystemParameters.HighContrast ? SystemColors.HighlightBrush : Accent, StrokeThickness = 3, IsHitTestVisible = false };
        face.Children.Add(knobRing);
        AutomationProperties.SetItemStatus(target,"노브 선택됨");
        DockNotice($"{index+1}/{ordered.Length}  ·  {group.Name}  ·  {group.Items.Count}개\n눌러서 열기",false);
        if (knobExpiry == null)
        {
            knobExpiry = new DispatcherTimer { Interval = SelectionLifetime };
            knobExpiry.Tick += (_,_) => ClearKnobSelection();
        }
        knobExpiry.Start();
        return true;
    }

    private void RestartSelectionProgress()
    {
        if (SystemParameters.ClientAreaAnimation)
            selectionScale?.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1, 0, SelectionLifetime));
    }
}
