using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace ProPig.Habits;

internal sealed partial class GeuttunDeckView
{
    private sealed record PressSource(string Profile, string Page, int Slot, GeuttunDeckKey Key, bool Trial,
        SkydiveWindow? SkydiveAtDown = null);
    private sealed record Tap(PressSource Source, long Timestamp, TimeSpan Window);

    private sealed class PressContact(PressSource source, Tap? firstTap, bool consumed)
    {
        internal PressSource Source { get; } = source;
        internal Tap? FirstTap { get; } = firstTap;
        internal bool Consumed { get; set; } = consumed;
        internal bool Released { get; set; }
        internal CancellationTokenSource? HoldTimer { get; set; }
    }

    private readonly Dictionary<int, (Tap Tap, CancellationTokenSource Timer)> pendingTaps = [];
    private PressContact? mousePress, spacePress;
    private readonly record struct CapPress(int Slot, int Revision, int Devices);
    private CapPress? mouseCap, spaceCap, canceledClick;
    private readonly record struct OpenBinding(string Profile, string Page, int Slot, string Action, string Target,
        string? Monitor, int LinkRevision);
    private (OpenBinding Binding, long Started)? lastOpen;
    private int deviceRevision;
    private int? enterPressSlot;
    private PressSource? keyboardHold;
    private (TouchDevice Device, PressContact Contact)? touchPress;

    internal TimeProvider KeyClock { get; init; } = TimeProvider.System;
    internal static TimeSpan HoldThreshold { get; } = TimeSpan.FromMilliseconds(500);
    // Holding the Skydive key only opens the app, without voice. A slow press must not end up there.
    internal static TimeSpan SkydiveHoldThreshold { get; } = TimeSpan.FromMilliseconds(800);
    internal static TimeSpan DoublePressWindow => TimeSpan.FromMilliseconds(Math.Clamp(GetDoubleClickTime(), 1u, 500u));

    [DllImport("user32.dll")]
    private static extern uint GetDoubleClickTime();

    private bool CanLaunchKey => XLVisible && !ShelfOpen && current() && !editorDialogOpen && !RegistrationInProgress;
    private bool CanPressKeys => CanLaunchKey && !editing;

    private PressSource? PressSourceAt(int slot, bool trial = false) => (uint)slot < (uint)buttons.Count && CanLaunchKey && trial == editing &&
        state is { } layout && Page is { } page && page.Keys.TryGetValue(slot, out var key)
            ? new(store.ActiveProfile(layout), page.Id, slot, key, trial, trial ? null : SkydiveAt(slot, key)) : null;

    // The state on the face under the finger, or null for any other key. Without a face the app could not be
    // verified when the key was drawn, for example right after signing in to Windows.
    private SkydiveWindow? SkydiveAt(int slot, GeuttunDeckKey key) =>
        liveFaces.TryGetValue(slot, out var face) && face.Target == GeuttunDeckSkydive.Target
            ? liveSampler?.SkydiveUnderFinger ?? default(SkydiveWindow)
            : store.OfficialSkydive(key) ? default(SkydiveWindow) : null;

    private bool SamePressSource(PressSource source, bool requireActivePage = true) => CanLaunchKey && source.Trial == editing && state != null &&
        (!requireActivePage || state.ActivePageId == source.Page) &&
        store.SourceKeyMatches(state, source.Profile, source.Page, source.Slot, source.Key);

    private bool TrackContact(PressSource source, bool pointer) =>
        source.SkydiveAtDown != null || (pointer && (source.Key.Hold != null || DirectApp(source.Key))) ||
        source.Key.Double != null || sequenceRun?.Source == source;

    private void WirePressLogic(Button button, int slot)
    {
        button.PreviewMouseLeftButtonDown += (_, e) =>
        {
            mouseCap = null;
            FinishContact(ref mousePress, activate: false);
            if (!editing && Keyboard.Modifiers == ModifierKeys.Control) return;
            if (!FlushOtherTaps(slot)) { e.Handled = true; return; }
            if (CanPressKeys) mouseCap = new(slot, revision, deviceRevision);
            if (PressSourceAt(slot) is { } source && TrackContact(source, pointer: true))
                mousePress = BeginContact(source, pointer: true);
        };
        button.PreviewMouseMove += (_, e) =>
        {
            if (mousePress is { } contact && contact.Source.Slot == slot && !Inside(button, e.GetPosition(button)))
                contact.HoldTimer?.Cancel();
        };
        button.PreviewMouseLeftButtonUp += (_, _) => ReleaseForClick(mousePress, slot, isMouse: true);
        button.LostMouseCapture += (_, _) =>
        {
            if (mousePress is { Released: false } contact && contact.Source.Slot == slot)
                FinishContact(ref mousePress, activate: false);
        };

        button.PreviewTouchDown += (_, e) =>
        {
            if (!FlushOtherTaps(slot)) { e.Handled = true; return; }
            if (PressSourceAt(slot) is not { } source || !TrackContact(source, pointer: true)) return;
            e.Handled = true;
            if (touchPress != null || !button.CaptureTouch(e.TouchDevice)) return;
            button.Focus();
            touchPress = (e.TouchDevice, BeginContact(source, pointer: true));
        };
        button.PreviewTouchMove += (_, e) =>
        {
            if (touchPress is not { } press || press.Device != e.TouchDevice) return;
            e.Handled = true;
            if (!Inside(button, e.GetTouchPoint(button).Position)) press.Contact.HoldTimer?.Cancel();
        };
        button.PreviewTouchUp += (_, e) =>
        {
            if (touchPress is not { } press || press.Device != e.TouchDevice) return;
            e.Handled = true;
            touchPress = null;
            button.ReleaseTouchCapture(e.TouchDevice);
            CompleteContact(press.Contact, Inside(button, e.GetTouchPoint(button).Position));
        };
        button.LostTouchCapture += (_, e) =>
        {
            if (touchPress is not { } press || press.Device != e.TouchDevice) return;
            touchPress = null;
            CompleteContact(press.Contact, activate: false);
        };

        button.PreviewKeyDown += (_, e) => e.Handled = HandleSlotPressKey(slot, e.Key, Keyboard.Modifiers, e.IsRepeat);
        button.PreviewKeyUp += (_, e) =>
        {
            if (e.Key == Key.Space) ReleaseForClick(spacePress, slot, isMouse: false);
            if (HandleSlotPressKeyUp(slot, e.Key, Keyboard.Modifiers)) e.Handled = true;
        };
        button.LostKeyboardFocus += (_, _) =>
        {
            if (enterPressSlot == slot) enterPressSlot = null;
            if (keyboardHold?.Slot == slot) keyboardHold = null;
            if (spacePress is { Released: false } contact && contact.Source.Slot == slot)
                FinishContact(ref spacePress, activate: false);
        };
    }

    private static bool Inside(Button button, Point point) =>
        new Rect(0, 0, button.ActualWidth, button.ActualHeight).Contains(point);

    internal bool HandleSlotPressKey(int slot, Key key, ModifierKeys modifiers, bool repeat)
    {
        // An Enter press handled on the source key remains handled if it turns the page under focus.
        if (repeat && key is Key.Enter or Key.Space && (CanPressKeys || enterPressSlot == slot)) return true;
        if (key is not (Key.Enter or Key.Space) || !CanPressKeys) return false;
        if (IsBackSlot(slot) && key == Key.Enter && modifiers == ModifierKeys.None)
        {
            if (!repeat && FlushOtherTaps(slot))
            {
                enterPressSlot = slot;
                LeaveCurrentGroup();
            }
            return true;
        }
        var shiftEnter = key == Key.Enter && modifiers == ModifierKeys.Shift;
        if (!repeat && (modifiers == ModifierKeys.None || shiftEnter) && !FlushOtherTaps(slot))
        {
            if (key == Key.Enter) enterPressSlot = slot;
            return true;
        }
        if (key == Key.Space) spaceCap = new(slot, revision, deviceRevision);
        if (PressSourceAt(slot) is not { } source) return false;
        if (shiftEnter && source.Key.Hold != null)
        {
            if (!repeat)
            {
                enterPressSlot = slot;
                keyboardHold = source;
                RemovePendingTap(slot);
            }
            return true;
        }
        if (modifiers != ModifierKeys.None || source.Key is not { Action: "sequence" } &&
            source.Key.Hold == null && source.Key.Double == null) return false;
        if (repeat) return true;
        if (key == Key.Enter)
        {
            enterPressSlot = slot;
            ActivateTap(source);
            return true;
        }
        if (TrackContact(source, pointer: false))
        {
            FinishContact(ref spacePress, activate: false);
            spacePress = BeginContact(source, pointer: false);
        }
        return false; // WPF presses the cap and raises Click when Space is released.
    }

    internal bool HandleSlotPressKeyUp(int slot, Key key, ModifierKeys modifiers)
    {
        var releasedEnter = key == Key.Enter && enterPressSlot == slot;
        if (releasedEnter) enterPressSlot = null;
        // A shortcut can move focus and rejects held modifiers. Wait for both keys in either release order.
        if (keyboardHold is { } source && source.Slot == slot && enterPressSlot == null &&
            modifiers == ModifierKeys.None && source.Key.Hold is { } hold)
        {
            keyboardHold = null;
            Activate(source, hold, "길게");
        }
        return releasedEnter;
    }

    private bool FlushOtherTaps(int slot)
    {
        if (!CanPressKeys || pendingTaps.Count == 0) return true;
        var generation = revision;
        foreach (var other in pendingTaps.Keys.Where(index => index != slot).ToArray())
            if (RemovePendingTap(other) is { } tap) Activate(tap.Source);
        // The earlier tap can turn the page or open an editor before this press is handled.
        return revision == generation && CanPressKeys;
    }

    private PressContact BeginContact(PressSource source, bool pointer)
    {
        // A press that began during a transition cannot become a new tap on release.
        var canceled = (source.SkydiveAtDown != null && skydivePress != null) || CancelSequenceFrom(source);
        var firstTap = canceled ? null : TakeDoubleTap(source);
        var contact = new PressContact(source, firstTap, canceled || !SamePressSource(source));
        if (!contact.Consumed && pointer && (source.Key.Hold != null || DirectApp(source.Key))) _ = WaitForHold(contact, source.Key.Hold);
        return contact;
    }

    private async Task WaitForHold(PressContact contact, GeuttunDeckStep? step)
    {
        using var timer = new CancellationTokenSource();
        contact.HoldTimer = timer;
        try
        {
            await Task.Delay(contact.Source.SkydiveAtDown != null ? SkydiveHoldThreshold : HoldThreshold, KeyClock, timer.Token);
            if (timer.IsCancellationRequested || contact.Released || contact.Consumed || !SamePressSource(contact.Source)) return;
            contact.Consumed = true;
            RemovePendingTap(contact.Source.Slot);
            if (step != null) Activate(contact.Source, step, "길게");
            else await AppWindowMenu(contact.Source);
        }
        catch (OperationCanceledException) when (timer.IsCancellationRequested) { }
        finally { contact.HoldTimer = null; }
    }

    private void ReleaseForClick(PressContact? contact, int slot, bool isMouse)
    {
        // WPF reuses the same Button for a different key (even an empty or Back slot).
        // Only fence an actual down/up pair. A UI Automation Invoke has neither event.
        // A Skydive contact remembers its key, so a redraw in between does not lose the press.
        ref var cap = ref (isMouse ? ref mouseCap : ref spaceCap);
        bool sameKey = contact is { Source.SkydiveAtDown: not null } && SamePressSource(contact.Source);
        if (cap is { } down && down.Slot == slot &&
            (down.Revision != revision && !sameKey || down.Devices != deviceRevision || !CanPressKeys))
        {
            if (contact != null) contact.Consumed = true;
            canceledClick = down;
            _ = Dispatcher.InvokeAsync(() =>
            {
                if (canceledClick == down) canceledClick = null;
            }, DispatcherPriority.Input);
        }
        cap = null;
        if (contact == null || contact.Source.Slot != slot) return;
        contact.Released = true;
        contact.HoldTimer?.Cancel();
        // WPF raises Click on release only while the cap is pressed. A release outside it just clears the contact.
        _ = Dispatcher.InvokeAsync(() =>
        {
            ref var saved = ref (isMouse ? ref mousePress : ref spacePress);
            if (ReferenceEquals(contact, saved)) FinishContact(ref saved, activate: false);
        }, DispatcherPriority.Background);
    }

    private bool CompleteSlotPress(int slot)
    {
        if (powerSuspended) return true;
        var canceled = canceledClick?.Slot == slot;
        if (canceled) canceledClick = null;
        if (mousePress is { Released: true } mouse && mouse.Source.Slot == slot)
            FinishContact(ref mousePress, activate: !canceled);
        else if (spacePress is { Released: true } space && space.Source.Slot == slot)
            FinishContact(ref spacePress, activate: !canceled);
        else return canceled;
        return true;
    }

    private void FinishContact(ref PressContact? saved, bool activate)
    {
        var contact = saved;
        saved = null;
        if (contact != null) CompleteContact(contact, activate);
    }

    private void CompleteContact(PressContact contact, bool activate)
    {
        contact.HoldTimer?.Cancel();
        var source = contact.Source;
        if (contact.Consumed || !SamePressSource(source)) return;
        if (!activate)
        {
            if (contact.FirstTap is { } first && !pendingTaps.ContainsKey(source.Slot)) _ = WaitForTap(first);
        }
        else if (contact.FirstTap != null && source.Key.Double is { } step) Activate(source, step, "두 번");
        else ActivateTap(source);
    }

    private Tap? RemovePendingTap(int slot)
    {
        if (!pendingTaps.Remove(slot, out var pending)) return null;
        pending.Timer.Cancel();
        return pending.Tap;
    }

    private Tap? TakeDoubleTap(PressSource source)
    {
        if (source.Key.Double == null || RemovePendingTap(source.Slot) is not { } first || first.Source != source) return null;
        if (KeyClock.GetElapsedTime(first.Timestamp) < first.Window) return first;
        Activate(first.Source);
        return null;
    }

    private void ActivateTap(PressSource source)
    {
        if (!SamePressSource(source) || CancelSequenceFrom(source)) return;
        if (source.Key.Double is not { } step) Activate(source);
        else if (TakeDoubleTap(source) != null) Activate(source, step, "두 번");
        else if (SamePressSource(source)) _ = WaitForTap(new(source, KeyClock.GetTimestamp(), DoublePressWindow));
    }

    private async Task WaitForTap(Tap tap)
    {
        using var timer = new CancellationTokenSource();
        var slot = tap.Source.Slot;
        pendingTaps.Add(slot, (tap, timer));
        try
        {
            var remaining = tap.Window - KeyClock.GetElapsedTime(tap.Timestamp);
            if (remaining > TimeSpan.Zero) await Task.Delay(remaining, KeyClock, timer.Token);
            if (timer.IsCancellationRequested) return;
            pendingTaps.Remove(slot);
            Activate(tap.Source);
        }
        catch (OperationCanceledException) when (timer.IsCancellationRequested) { }
    }

    private bool RepeatedOpen(PressSource source, GeuttunDeckStep? step)
    {
        // A shell request can return before the second release of a double click.
        // Do not delay the first tap or combine deliberate controls or configured gestures.
        if (step != null || source.Key.Double != null ||
            source.Key.Action is not ("web" or "app" or "file" or "folder" or "reveal" or GeuttunDeckActions.LauncherGroup))
        {
            lastOpen = null;
            return false;
        }
        // A redraw alone must not rearm the same URL. Keep no reference to the key's
        // artwork. A launcher group can change its members without changing its ID.
        var binding = new OpenBinding(source.Profile, source.Page, source.Slot, source.Key.Action,
            source.Key.Target, state?.SelectedMonitorId, source.Key.Action == GeuttunDeckActions.LauncherGroup ? revision : 0);
        var now = KeyClock.GetTimestamp();
        if (lastOpen is { } last && last.Binding == binding &&
            KeyClock.GetElapsedTime(last.Started, now).TotalMilliseconds < System.Windows.Forms.SystemInformation.DoubleClickTime)
            return true;
        lastOpen = (binding, now);
        return false;
    }

    private void Activate(PressSource source, GeuttunDeckStep? step = null, string? variant = null)
    {
        if (!SamePressSource(source) || CancelSequenceFrom(source)) return;
        if (step == null && (source.Key.Action == "none" || source.Key.MissingTarget() != null)) EditSlot(source.Slot);
        else if (step == null && source.SkydiveAtDown != null)
        {
            // It does not wait for another key, and pressing again while it is under way changes nothing.
            lastOpen = null;
            if (skydivePress == null) _ = RunSkydive(source);
        }
        else if (launching) Say("! 다른 키를 실행하는 중입니다.", warning: true);
        else if (RepeatedOpen(source, step)) return;
        else if (step == null && source.Key.Action == "sequence") _ = RunSequenceXL(source);
        else _ = RunXL(source, step, variant);
    }

    private void TryInspectorKey(int slot)
    {
        if (launching || !IsInspectorSlot(slot) || !FlushInspectorEdit() || PressSourceAt(slot, trial: true) is not { } source ||
            source.Key.Action == "none" || source.Key.MissingTarget() != null) return;
        if (source.Key.Action == "sequence") _ = RunSequenceXL(source);
        else _ = RunXL(source, null, null);
    }

    internal void ResetPendingPress() => ResetDeviceContacts();

    internal void ResetDeviceContacts()
    {
        dragStart = null;
        wheelDelta = 0;
        ClearKeyResult();
        RefreshPressContext(deviceChange: true);
        if (Mouse.Captured is Button key && buttons.Contains(key)) key.ReleaseMouseCapture();
    }

    private void RefreshPressContext(bool unloading = false, bool deviceChange = false)
    {
        var clearContacts = unloading || deviceChange || !XLVisible;
        void Invalidate(PressContact? contact)
        {
            if (contact == null || !clearContacts && SamePressSource(contact.Source)) return;
            contact.Consumed = true;
            contact.HoldTimer?.Cancel();
        }

        Invalidate(mousePress);
        Invalidate(spacePress);
        Invalidate(touchPress?.Contact);
        if (keyboardHold is { } hold && (clearContacts || !SamePressSource(hold))) keyboardHold = null;
        if (clearContacts)
        {
            lastOpen = null;
            deviceRevision++;
            // Consume a trailing WPF Click on release, even if the USB switch kept focus.
            if (!deviceChange) mousePress = spacePress = null;
            enterPressSlot = null;
            if (touchPress is { } press)
            {
                touchPress = null;
                buttons[press.Contact.Source.Slot].ReleaseTouchCapture(press.Device);
            }
        }
        foreach (var (slot, pending) in pendingTaps.ToArray())
            if (clearContacts || !SamePressSource(pending.Tap.Source)) RemovePendingTap(slot);
        if (sequenceRun is { } run && (clearContacts || !SamePressSource(run.Source, requireActivePage: false)))
            CancelSequence();
    }
}
