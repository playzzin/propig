using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Path = System.Windows.Shapes.Path;

namespace ProPig.Habits;

internal sealed partial class QuickLauncherView
{
    private QuickLauncherKnobHotkeys? knob;
    private string? knobGroup;
    private Path? knobRing;
    private bool showingKnob;
    private TextBlock? knobProbe;
    private int knobChecks;
    private long knobSelectedAt, wheelAt;
    private int pendingWheel;
    private bool pendingSelection, wheelSelected;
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

    private GeuttunDeckShortcutField? recordingDial;

    private void SyncKnob()
    {
        if (PreviewExternal != null || !appearance.KnobEnabled || !Live || !IsVisible || dockFolded || state == null || recordingDial != null)
        { StopKnob(); return; }
        var keys = appearance.KnobKeys ?? new LauncherKnobKeys();
        if (knob != null && knob.Keys != keys) StopKnob();
        if (knob != null) return;
        knob = new QuickLauncherKnobHotkeys(step => HandleKnob(step), keys);
        updateDialStatus?.Invoke();
    }

    private Action? updateDialStatus;

    private void RetryDial()
    {
        if (knob?.Error == null || DockInputBlocked || recordingDial != null) return;
        knob.RetryMissing();
        updateDialStatus?.Invoke();
    }

    private void StopKnob()
    {
        knob?.Dispose();
        knob = null;
        knobChecks = 0;
        ClearKnobSelection();
    }

    private long dialBlockedUntil;
    internal void ResetPendingDial(TimeSpan settle)
    {
        ClearKnobSelection();
        ProbeKnob(null);
        dialBlockedUntil=Environment.TickCount64+(long)settle.TotalMilliseconds;
    }
    private void ClearKnobSelection(bool continuing = false)
    {
        if (knobGroup == null) { pendingWheel = 0; return; }
        RemoveSelectionRing();
        if (!continuing || dialHint == null) StopNotice();
        else
        {
            // A page change can replace the portrait while retaining the popup.
            restorePose?.Invoke();
            restorePose = null;
        }
    }

    private void RemoveSelectionRing()
    {
        pendingWheel = 0;
        if (knobGroup != null && dockButtons.TryGetValue(knobGroup, out var button))
            AutomationProperties.SetItemStatus(button, "");
        if (knobRing?.Parent is Panel parent) parent.Children.Remove(knobRing);
        knobRing = null;
        knobGroup = null;
    }

    // Direction zero is a click. Turning never activates or focuses the window.
    internal bool HandleKnob(int direction) => HandleDial(direction, wheel: false);

    internal bool PressWheel() => HandleDial(0, wheel: true);

    internal bool HandleDockWheel(int delta, bool overButtons)
    {
        long now = Environment.TickCount64;
        if (delta == 0 || DockInputBlocked || now < dialBlockedUntil || busy || !compact || !IsVisible ||
            dockFolded || !Live || state == null || ManagerWindow != null || menu?.IsOpen == true ||
            ProgramFinder?.IsOpen == true || importing != null || drag != null || IsMouseCaptureWithin)
        {
            pendingWheel = 0;
            return false;
        }

        // High-resolution wheels send several small deltas for one step.
        // Never complete a partial gesture on a different surface or device.
        bool select = overButtons && appearance.UseWheel;
        if (pendingSelection != select || now - wheelAt > 500 || Math.Sign(delta) != Math.Sign(pendingWheel))
            pendingWheel = 0;
        wheelAt = now;
        pendingSelection = select;
        int step = Mouse.MouseWheelDeltaForOneLine;
        pendingWheel += Math.Clamp(delta, -step, step);
        if (Math.Abs(pendingWheel) < step) return true;
        int direction = -Math.Sign(pendingWheel);
        pendingWheel = 0;
        return select ? HandleDial(direction, wheel: true) : ChangePage(direction, false);
    }

    private bool HandleDial(int direction, bool wheel)
    {
        if (wheel ? !appearance.UseWheel : !appearance.KnobEnabled || PreviewExternal != null) return false;
        pendingWheel = 0;
        if (DockInputBlocked || Environment.TickCount64<dialBlockedUntil || !compact || !IsVisible || dockFolded || !Live || state == null ||
            Window.GetWindow(this) is not { IsEnabled:true, WindowState:not WindowState.Minimized } ||
            busy || editingLayout || menu?.IsOpen == true || ProgramFinder?.IsOpen == true ||
            importing != null || drag != null || highlighted != null || IsMouseCaptureWithin ||
            Mouse.LeftButton == MouseButtonState.Pressed || Position() is not {} at) return false;
        if (ManagerWindow != null)
        {
            if (wheel || !showingConfiguration || knobProbe?.IsVisible != true) return false;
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
            if (index < 0) { DockNotice(wheel ? "휠로 열 항목을 먼저 고르세요." : "노브를 돌려 열 항목을 선택하세요.", false); return true; }
            var selected = ordered[index];
            _ = Run(at, selected.Id, null, dialLabel: selected.Name);
            // A rejected duplicate must also consume the selection.
            if (knobGroup != null) ClearKnobSelection();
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
        ClearKnobSelection(continuing: true);
        RevealAbsolute(slot);
        if (!Valid(at) || !dockButtons.TryGetValue(group.Id,out var target) || target.Content is not Grid face)
        {
            if (dialHint != null) StopNotice();
            return false;
        }
        knobGroup = group.Id;
        wheelSelected = wheel;
        knobSelectedAt = Stopwatch.GetTimestamp();
        knobRing = new Path { Data = arrangement.Slots[slot % CountPerPage].Face(2.5),
            Stroke = SystemParameters.HighContrast ? SystemColors.HighlightBrush : Accent, StrokeThickness = 3, IsHitTestVisible = false };
        face.Children.Add(knobRing);
        AutomationProperties.SetItemStatus(target, wheel ? "휠로 선택됨" : "노브 선택됨");
        var hint = wheel ? "휠 또는 Enter로 열기  ·  Esc 취소" : "노브를 눌러 열기  ·  Esc 취소";
        DockNotice($"{index+1}/{ordered.Length}  ·  {group.Name}  ·  {group.Items.Count}개\n{hint}", false, dialTurn: true);
        return true;
    }
}
