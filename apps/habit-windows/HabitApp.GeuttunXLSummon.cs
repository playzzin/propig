using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

namespace ProPig.Habits;

// A summoned XL is a temporary visit: it appears beside the pointer and then returns to what the
// user had before. The pre-visit window state is kept apart from the placement tracker, so no
// layout transaction ever records the temporary spot.
internal sealed partial class HabitApp
{
    private GeuttunXLSummonHotkey? xlSummonHotkey;
    private XLSummon? xlSummon;
    // A visit to a closed XL that had to stay open for an editor while the app rearranged windows.
    // It is not part of the saved arrangement until the user opens the XL directly.
    private ProPigWindow? lingeringVisit;

    private sealed class XLSummon(ProPigWindow window, bool opened)
    {
        internal ProPigWindow Window { get; } = window;
        internal bool Opened { get; } = opened;
        internal GeuttunDeckView? Deck;
        internal WidgetGeometry? Home;
        internal bool WasVisible, WasMinimized, WasMaximized, WasCollapsed, WasGroupHidden, WasFolded;
        internal Rect Placed;
        internal string? Account;
        internal bool Moving, Ending, KeepPosition;
        internal bool VisitingShelf, InPlace;
        internal bool? PreviousShelf;
    }

    private void StartXLSummonHotkey() => xlSummonHotkey ??= new GeuttunXLSummonHotkey(ToggleXLSummon,
        images => ToggleXLSummon(null, images), SummonSearch);

    private void SummonSearch()
    {
        if (exiting || suspendingWidgets || applyingSavedLayout || !SessionRestored || editingLayout || ActiveCleanupPending()) return;
        if (xlSummon == null) ToggleXLSummon();
        if (WidgetWindow(WidgetEntry.ForSurface(DesktopSurface.GeuttunXL)) is not ProPigWindow window ||
            OwnsModalInput(window) || DeckView(window) is not { IsEditing:false, ShelfBusy:false } deck) return;
        var visit = xlSummon;
        RevealStartWindow(window);
        window.Dispatcher.InvokeAsync(() =>
        {
            if (!window.IsVisible || visit != xlSummon || OwnsModalInput(window)) return;
            deck.QuickSearch(() =>
            {
                if (visit != null && visit == xlSummon && !deck.ShelfBusy) EndXLSummon(restore:true);
            });
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    internal string XLSummonDescription => xlSummonHotkey?.Describe() ?? $"{GeuttunXLSummonHotkey.Shortcut} · 커서 옆에 그뚠뎃 부르기";

    private bool IsSummoned(ProPigWindow window) => xlSummon is { Ending: false } summon && summon.Window == window;

    // The temporary spot beside the pointer is never recorded as the XL's saved placement.
    private bool HoldsSummonPlacement(ProPigWindow window) => xlSummon is { KeepPosition: false } summon && summon.Window == window;

    // Presets describe where the user keeps windows, so a visit contributes its pre-visit home.
    // skip: the XL was closed or hidden before the visit and is not part of the arrangement.
    private bool SummonHome(ProPigWindow window, out WidgetGeometry? home, out bool skip)
    {
        home = null;
        skip = false;
        if (xlSummon is not { Ending: false } summon || summon.Window != window) return false;
        skip = summon.Opened || !summon.WasVisible;
        home = summon.Home;
        return true;
    }

    internal void ToggleXLSummon() => ToggleXLSummon(null);

    // Checks pass a physical pointer position because only the input desktop owns the real cursor.
    internal void ToggleXLSummon((int X, int Y)? pointer, bool? images = null)
    {
        if (exiting || suspendingWidgets || applyingSavedLayout || !SessionRestored || editingLayout || ActiveCleanupPending()) return;
        if (xlSummon is { } active)
        {
            if (OwnsModalInput(active.Window) || active.Deck is { IsEditing: true } or { IsSequenceRunning: true } or { ShelfBusy: true } ||
                images != null && active.Deck is { CanVisitShelf: false })
            {
                RevealStartWindow(active.Window);
                return;
            }
            var wasFront = active.Window.IsVisible && active.Window.IsActive;
            if (images is bool other && (!active.VisitingShelf || active.Deck?.VisibleShelf != other))
            {
                RevealStartWindow(active.Window);
                ShowSummonedShelf(active, other);
                return;
            }
            EndXLSummon(restore: true);
            if (wasFront) return;
        }
        var entry = WidgetEntry.ForSurface(DesktopSurface.GeuttunXL);
        if (WidgetWindow(entry) is ProPigWindow existing && (OwnsModalInput(existing) ||
            DeckView(existing) is { IsEditing: true } or { ShelfBusy: true } || (existing.IsLayoutLocked && images == null) ||
            images != null && DeckView(existing) is { CanVisitShelf: false }))
        {
            // Never move a window in key editing or with a locked position. Bring it forward instead.
            RevealStartWindow(existing);
            return;
        }
        var window = WidgetWindow(entry) as ProPigWindow;
        var opened = window == null;
        if (window == null)
        {
            // restore: true keeps the saved open-widget list unchanged; a plain Close later leaves it alone too.
            OpenDesktopWidget(DesktopSurface.GeuttunXL, entry.Label, activate: true, restore: true);
            if (WidgetWindow(entry) is not ProPigWindow created) return;
            window = created;
        }
        var summon = new XLSummon(window, opened)
        {
            Home = WidgetGeometry.Read(window), WasVisible = !opened && window.IsVisible,
            WasMinimized = window.WindowState == WindowState.Minimized, WasMaximized = window.WidgetWasMaximized,
            WasCollapsed = window.IsWidgetCollapsed, WasGroupHidden = groupHiddenWidgets.Contains(window),
            WasFolded = foldedTogether.Contains(window), Moving = true, Account = firebase.Uid,
            InPlace = window.IsLayoutLocked
        };
        // A window minimized from maximized reports Minimized; Windows still remembers to restore it maximized.
        if (summon.WasMinimized && RestoresMaximized(window)) summon.WasMaximized = true;
        xlSummon = summon;
        try
        {
            if (!window.IsVisible) window.Show();
            window.SetWidgetCollapsed(false);
            // A locked shelf still owns a visit for Esc and tab restoration, without moving the XL.
            if (!summon.InPlace)
            {
                if (window.WindowState != WindowState.Normal) window.WindowState = WindowState.Normal;
                MoveBesidePointer(window, pointer);
                window.SummonTopmost = true;
            }
            summon.Placed = ProPigWindow.WidgetScreenBounds(window);
        }
        finally { summon.Moving = false; }
        summon.Deck = DeckView(window);
        if (summon.Deck is { } deck)
        {
            deck.SequenceFinished += SummonSequenceFinished;
            deck.SkydiveFinished += SummonSkydiveFinished;
        }
        window.Deactivated += SummonDeactivated;
        window.KeyDown += SummonKeyDown;
        window.Closed += SummonClosed;
        window.SizeMoveStarted += SummonSizeMoveStarted;
        RevealStartWindow(window);
        if (images is bool page) ShowSummonedShelf(summon, page);
    }

    private void ShowSummonedShelf(XLSummon visit, bool images)
    {
        if (xlSummon != visit || visit.Ending || visit.Deck is not { CanVisitShelf: true } deck) return;
        if (!visit.VisitingShelf) visit.PreviousShelf = deck.VisibleShelf;
        visit.VisitingShelf = true;
        deck.DismissShelfVisit = () =>
        {
            if (xlSummon == visit && !deck.ShelfBusy) EndXLSummon(restore: true);
        };
        deck.VisitShelf(images);
        // A newly created window may not have received Loaded (and constructed its shelf) yet.
        if (deck.VisibleShelf != images)
            visit.Window.Dispatcher.BeginInvoke(() =>
            {
                if (xlSummon == visit && !visit.Ending && visit.VisitingShelf && deck.VisibleShelf == null)
                    deck.VisitShelf(images);
            }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private static bool OwnsModalInput(ProPigWindow window) =>
        window.OwnedWindows.OfType<Window>().Any(owned => owned.IsVisible) || ComponentDispatcher.IsThreadModal ||
        new WindowInteropHelper(window).Handle is var handle && handle != 0 && !IsWindowEnabled(handle);

    private static GeuttunDeckView? DeckView(DependencyObject root)
    {
        if (root is GeuttunDeckView view) return view;
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
            if (DeckView(child) is { } found) return found;
        return null;
    }

    private static void MoveBesidePointer(ProPigWindow window, (int X, int Y)? requested)
    {
        NativePoint pointer;
        if (requested is { } given) pointer = new NativePoint { X = given.X, Y = given.Y };
        else if (!GetCursorPos(out pointer)) return;
        var monitors = ProPigWindow.WidgetMonitors();
        var handle = MonitorFromPoint(pointer, 2); // MONITOR_DEFAULTTONEAREST
        if (monitors.FirstOrDefault(m => m.Handle == handle) is not { } monitor) return;
        var work = monitor.Work;
        double width = double.IsFinite(window.Width) ? window.Width : window.ActualWidth;
        double height = double.IsFinite(window.Height) ? window.Height : window.ActualHeight;
        var size = new Size(Math.Min(width, work.Width), Math.Min(height, work.Height));
        // Centre the deck on the pointer so the nearest keys are one short move away.
        var bounds = WidgetMonitor.Fit(work, new Rect(new Point(pointer.X / monitor.Scale - size.Width / 2,
            pointer.Y / monitor.Scale - size.Height / 2), size));
        window.MoveToWidgetMonitor(monitor, bounds);
    }

    // Windows starts a user move or resize. Compare against this, so a size picked from the widget
    // menu during the visit and a later caption click are not mistaken for a drag.
    private void SummonSizeMoveStarted(ProPigWindow window)
    {
        if (IsSummoned(window)) xlSummon!.Placed = ProPigWindow.WidgetScreenBounds(window);
    }

    // Called when Windows ends a user move or resize of a widget window. Bounds are physical pixels.
    private void SummonMovedOrResized(ProPigWindow window)
    {
        if (!IsSummoned(window) || xlSummon!.Moving) return;
        if (ProPigWindow.WidgetScreenBounds(window) == xlSummon.Placed) return;
        EndXLSummon(restore: false);
    }

    private static bool RestoresMaximized(ProPigWindow window)
    {
        var placement = new WindowPlacement { Length = Marshal.SizeOf<WindowPlacement>() };
        var handle = new WindowInteropHelper(window).Handle;
        return handle != 0 && GetWindowPlacement(handle, ref placement) && (placement.Flags & 2) != 0; // WPF_RESTORETOMAXIMIZED
    }

    // Show All during a visit makes the XL part of the shown desktop again.
    private void ShowingHiddenWidgets()
    {
        if (xlSummon is { Ending: false, WasGroupHidden: true } summon) { summon.WasGroupHidden = false; summon.WasVisible = true; }
    }

    private bool IsLingeringVisit(ProPigWindow window) => lingeringVisit == window;

    private void PromoteLingeringVisit()
    {
        if (lingeringVisit is not { } window) return;
        lingeringVisit = null;
        if (window.IsLoaded && WidgetWindow(WidgetEntry.ForSurface(DesktopSurface.GeuttunXL)) == window)
        {
            changedActive[(WidgetEntry.ForSurface(DesktopSurface.GeuttunXL), firebase.Uid)] = true;
            FlushPlacement();
        }
    }

    private void SummonDeactivated(object? sender, EventArgs e)
    {
        if (xlSummon is { } summon && sender == summon.Window) DismissSummonWhenReady(summon, sequenceFinished: false);
    }

    private void SummonSequenceFinished(object? sender, EventArgs e)
    {
        if (xlSummon is { } summon && sender == summon.Deck) DismissSummonWhenReady(summon, sequenceFinished: true);
    }

    // Milliseconds. Checks shorten it.
    internal int SummonResultPause { get; set; } = 4000;

    private async void SummonSkydiveFinished(bool worked)
    {
        if (xlSummon is not { } summon) return;
        // The deck may have lost the focus meanwhile. Leave the reason of a failure readable for a moment.
        if (!worked) await Task.Delay(SummonResultPause);
        DismissSummonWhenReady(summon, sequenceFinished: false);
    }

    private void DismissSummonWhenReady(XLSummon summon, bool sequenceFinished)
    {
        var window = summon.Window;
        window.Dispatcher.BeginInvoke(() =>
        {
            // A sequence may activate another app. Keep the visit until its last step has finished, and a
            // Skydive press until its result is there: hiding the deck would cancel it.
            if (xlSummon != summon || summon.Ending || !sequenceFinished && window.IsActive ||
                summon.Deck is { IsEditing: true } or { IsSequenceRunning: true } or { IsSkydivePending: true } or { ShelfBusy: true } ||
                OwnsModalInput(window)) return;
            EndXLSummon(restore: true);
        }, System.Windows.Threading.DispatcherPriority.Input);
    }

    private void SummonKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Handled || e.Key != Key.Escape || sender is not ProPigWindow window || !IsSummoned(window) || OwnsModalInput(window) ||
            xlSummon?.Deck is { IsEditing: true } or { ShelfBusy: true } ||
            xlSummon is { VisitingShelf: false, Deck.IsXLDropDownOpen: true }) return;
        e.Handled = true;
        EndXLSummon(restore: true);
    }

    private void SummonClosed(object? sender, EventArgs e)
    {
        if (sender is ProPigWindow window && xlSummon?.Window == window) Detach(xlSummon);
    }

    private void Detach(XLSummon summon)
    {
        if (summon.Deck is { } deck)
        {
            deck.SequenceFinished -= SummonSequenceFinished;
            deck.SkydiveFinished -= SummonSkydiveFinished;
            if (summon.VisitingShelf) deck.DismissShelfVisit = null;
        }
        summon.Window.Deactivated -= SummonDeactivated;
        summon.Window.KeyDown -= SummonKeyDown;
        summon.Window.Closed -= SummonClosed;
        summon.Window.SizeMoveStarted -= SummonSizeMoveStarted;
        if (xlSummon == summon) xlSummon = null;
    }

    // Before the app rearranges, opens or retires windows, put a visiting XL back where it lives and
    // leave it visible. keepOpen: an explicit request turns a visit to a closed XL into a normal open.
    private void SettleXLSummon(bool keepOpen)
    {
        if (keepOpen) PromoteLingeringVisit();
        if (xlSummon is not { Ending: false } summon) return;
        // A visit from another account (revoked or switched meanwhile) is never promoted to this one.
        if (summon.Account != firebase.Uid) { EndXLSummon(restore: true); return; }
        summon.Ending = true;
        var window = summon.Window;
        try
        {
            summon.Moving = true;
            window.SummonTopmost = false;
            var home = summon.Opened ? trackedPlacements.GetValueOrDefault(window)?.Observed : summon.Home;
            if (!summon.InPlace && home is { } saved)
            {
                ReturnHome(window, saved, !summon.Opened && summon.WasMaximized);
                summon.Deck?.RefreshInspectorPlacement();
            }
            if (summon.Opened && keepOpen) changedActive[(WidgetEntry.ForSurface(DesktopSurface.GeuttunXL), firebase.Uid)] = true;
            else if (summon.Opened)
            {
                lingeringVisit = window;
                window.Closed += (_, _) => { if (lingeringVisit == window) lingeringVisit = null; };
            }
        }
        finally
        {
            summon.Moving = false;
            Detach(summon);
        }
        if (summon.Opened && keepOpen) FlushPlacement();
    }

    // The app is about to rearrange or retire windows. End the visit, but never discard an open editor.
    private void RetireXLSummon()
    {
        if (xlSummon is not { Ending: false } summon) return;
        if (summon.Deck is { IsEditing: true } or { ShelfBusy: true } || OwnsModalInput(summon.Window)) SettleXLSummon(keepOpen: false);
        else EndXLSummon(restore: true);
    }

    private void ReturnHome(ProPigWindow window, WidgetGeometry home, bool maximized)
    {
        var monitors = ProPigWindow.WidgetMonitors();
        var saved = WidgetMonitor.Restore(new DesktopWidgetPlacement { Left = home.Bounds.Left, Top = home.Bounds.Top,
            MonitorAnchor = home.Monitor }, monitors);
        window.RestoreWidgetGeometry(home.Bounds, home.Monitor, saved?.Monitor.Work ?? Rect.Empty, maximized);
        if (trackedPlacements.TryGetValue(window, out var track)) track.Observed = home;
    }

    private void EndXLSummon(bool restore)
    {
        if (xlSummon is not { Ending: false } summon) return;
        summon.Ending = true;
        var window = summon.Window;
        try
        {
            window.SummonTopmost = false;
            if (!restore)
            {
                // Keep the user's chosen spot. The placement tracker saves it like any other move.
                summon.KeepPosition = true;
                Detach(summon);
                if (RememberBounds(window)) SchedulePlacementSave(TimeSpan.FromMilliseconds(450));
                return;
            }
            if (summon.Opened)
            {
                // Close while the visit still holds the placement, so Closing cannot record the temporary spot.
                window.Close();
                return;
            }
            summon.Moving = true;
            if (summon.VisitingShelf && summon.Account == firebase.Uid) summon.Deck?.VisitShelf(summon.PreviousShelf);
            if (!summon.InPlace && summon.Home is { } home) ReturnHome(window, home, summon.WasMaximized);
            if (summon.WasCollapsed)
            {
                window.SetWidgetCollapsed(true);
                if (summon.WasFolded) foldedTogether.Add(window);
            }
            if (summon.WasMinimized) window.WindowState = WindowState.Minimized;
            if (!summon.WasVisible)
            {
                window.Hide();
                // Showing the XL took it out of the group hidden by Ctrl+Alt+Shift+F11. Put it back.
                if (summon.WasGroupHidden && groupHiddenWidgets.Add(window)) RefreshWidgetVisibility();
            }
        }
        finally
        {
            summon.Moving = false;
            Detach(summon);
        }
    }

    [StructLayout(LayoutKind.Sequential)] private struct NativePoint { public int X, Y; }
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out NativePoint point);
    [DllImport("user32.dll")] private static extern bool IsWindowEnabled(nint window);
    [StructLayout(LayoutKind.Sequential)] private struct WindowPlacement
    {
        public int Length, Flags, ShowCommand;
        public NativePoint MinPosition, MaxPosition;
        public int Left, Top, Right, Bottom;
    }
    [DllImport("user32.dll")] private static extern bool GetWindowPlacement(nint window, ref WindowPlacement placement);
    [DllImport("user32.dll")] private static extern nint MonitorFromPoint(NativePoint point, uint flags);
}
