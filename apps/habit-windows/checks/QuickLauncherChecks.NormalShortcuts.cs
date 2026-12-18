using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using ProPig.Habits;

internal static partial class QuickLauncherChecks
{
    // Only the isolated WPF desktop's thread sees these modifiers. No system clipboard or
    // machine shortcuts are touched, and no external target is opened.
    private static void SelectSlot(Button button)
    {
        GeuttunDeckInspectorChecks.WithModifiers(ModifierKeys.Control, () =>
        {
            var down = new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
                { RoutedEvent = UIElement.PreviewMouseLeftButtonDownEvent };
            button.RaiseEvent(down);
            Check(!down.Handled, "Keep mouse capture available for Ctrl+drag.");
            return true;
        });
        var up = new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
            { RoutedEvent = UIElement.PreviewMouseLeftButtonUpEvent };
        button.RaiseEvent(up);
        Check(up.Handled, "A selection cannot turn into a launch when Ctrl is released first.");
        Pump();
        Check(button.IsKeyboardFocused && AutomationProperties.GetHelpText(button).Contains("Ctrl+클릭"),
            "Ctrl+click focuses a named slot with shortcut help.");
    }

    private static void SlotKey(Button button, Key key, bool ctrl = true, bool ime = false)
    {
        Check(button.IsKeyboardFocused && GeuttunDeckInspectorChecks.SendKey(button, key,
            ctrl ? ModifierKeys.Control : ModifierKeys.None, ime), $"Focused slot handles {key} (IME={ime}).");
        Pump();
    }

    private static void CheckNormalShortcuts(string root)
    {
        var deck = new GeuttunDeckStore(root, "normal-deck", GeuttunDeckKind.XL);
        var first = deck.AddPage("원본").ActivePageId;
        var other = deck.AddPage("두 번째").ActivePageId;
        var source = new GeuttunDeckKey("테스트", "web", FirstUrl, "#25413D", "globe",
            Hold: new("audio", "mic"), Double: new("audio", "speaker"));
        deck.SetKey(first, 0, source);
        deck.SelectPage(first);
        IDataObject? data = null;
        int launches = 0;
        var view = new GeuttunDeckView(deck, () => true, _ => launches++, new GeuttunDeckLauncher(start: _ => launches++),
            readClipboard: () => data, writeClipboard: value => data = value) { ClickFeedback = () => launches++ };
        var host = new Window { Content = view, ShowInTaskbar = false, Width = 990, Height = 650 };
        Button Slot(int index) => (Button)((Panel)view.FindName("Keys")).Children[index];
        GeuttunDeckKey? Saved(string page, int slot) => deck.Read().Pages.Single(p => p.Id == page).Keys.GetValueOrDefault(slot);
        try
        {
            host.Show(); host.Activate(); Pump();
            SelectSlot(Slot(0));
            Check(((Border)Slot(0).Template.FindName("FocusRing", Slot(0))).IsVisible, "Deck focus is visible.");
            SlotKey(Slot(0), Key.C, ime: true);
            SlotKey(Slot(0), Key.Right, ctrl: false);
            SlotKey(Slot(1), Key.V);
            Check(Saved(first, 1) == source && Saved(first, 0) == source, "Copy keeps hold and double press actions.");
            SlotKey(Slot(1), Key.Delete, ctrl: false);
            Check(Saved(first, 1) == null && Saved(first, 0) == source, "Delete clears only the focused key.");
            SlotKey(Slot(1), Key.Z);
            Check(Saved(first, 1) == source, "Undo restores the cleared key.");
            SlotKey(Slot(1), Key.X, ime: true);
            Check(GeuttunDeckView.GetKeyDragSource(Slot(1)) && Saved(first, 1) == source, "Cut marks, but does not remove.");
            SelectSlot(Slot(0));
            SlotKey(Slot(0), Key.V);
            Check(Saved(first, 0) == source && Saved(first, 1) == source, "Occupied key refuses the move.");
            SelectSlot(Slot(3));
            Check(((TextBlock)view.FindName("Feedback")).Text.Contains("4번 키"), "The hint follows the selected destination.");
            GeuttunDeckEditorFlowChecks.Capture(host, "normal-deck-target.png");
            SlotKey(Slot(3), Key.V, ime: true);
            Check(Saved(first, 1) == null && Saved(first, 3) == source && !GeuttunDeckView.GetKeyDragSource(Slot(1)),
                "Move commits to the exact empty slot.");
            SelectSlot(Slot(2));
            SlotKey(Slot(2), Key.V);
            Check(Saved(first, 2) == null, "A move ticket is consumed once.");
            SlotKey(Slot(2), Key.Z);
            Check(Saved(first, 1) == source && Saved(first, 3) == null, "Undo restores both ends at once.");
            SelectSlot(Slot(1));
            SlotKey(Slot(1), Key.X);
            SlotKey(Slot(1), Key.Escape, ctrl: false);
            SelectSlot(Slot(2));
            SlotKey(Slot(2), Key.V);
            Check(Saved(first, 1) == source && Saved(first, 2) == null, "Escape cancels a pending move.");
            SelectSlot(Slot(1));
            SlotKey(Slot(1), Key.X);
            deck.SelectPage(other); view.ReloadProfiles(); Pump();
            SelectSlot(Slot(5));
            SlotKey(Slot(5), Key.V);
            Check(Saved(first, 1) == null && Saved(other, 5) == source, "Paste can target another page.");
            SlotKey(Slot(5), Key.X);
            var changed = source with { Title = "외부 변경" };
            deck.SetKey(other, 5, changed);
            SelectSlot(Slot(4));
            SlotKey(Slot(4), Key.V);
            Check(Saved(other, 5) == changed && Saved(other, 4) == null, "Reject an externally changed source.");
            deck.SetKey(other, 0, source);
            view.ReloadProfiles();
            view.ApplyPresentation(new() { Window = new() { Deck = new(Gather: true) } });
            Pump();
            SelectSlot(Slot(0));
            SlotKey(Slot(0), Key.Right, ctrl: false);
            Check(Slot(5).IsKeyboardFocused, "Packed arrows skip collapsed gaps.");
            var menu = Slot(5).ContextMenu!;
            menu.PlacementTarget = Slot(5);
            menu.IsOpen = true; Pump();
            Check(GeuttunDeckInspectorChecks.SendKey(menu, Key.X, ModifierKeys.Control) && !menu.IsOpen &&
                GeuttunDeckView.GetKeyDragSource(Slot(5)), "Ctrl+X from a context menu targets its owner.");
            SelectSlot(Slot(0));
            SlotKey(Slot(0), Key.Escape, ctrl: false);
            SlotKey(Slot(0), Key.Delete, ctrl: false);
            Check(!Slot(0).IsVisible && Saved(other, 0) == null, "The packed layout collapses the freed slot.");
            SlotKey(Slot(6), Key.Z);
            Check(Saved(other, 0) == source && Saved(other, 5) == changed, "Undo works after the focused slot disappears.");
            Check(!view.IsEditing && launches == 0, "Deck stays in normal mode with no launch or click sound.");
            Console.WriteLine("PASS normal deck: Ctrl+click, arrows, IME copy/cut/paste, Delete, undo, Escape, exact page and conflict guards.");
        }
        finally { host.Close(); }

        var store = new QuickLauncherStore(root, "normal-dock");
        var state = store.SetLayout(0, "square");
        state = store.AddAt(state.Revision, 0, "도구", [Web(FirstUrl), Web(SecondUrl)]);
        var original = state.Groups.Single();
        data = null;
        using var dock = new QuickLauncherView(store, () => true, _ => launches++,
            readClipboard: () => data, writeClipboard: value => data = value);
        var window = new Window { Content = dock, ShowInTaskbar = false, WindowStyle = WindowStyle.None, Width = 620, Height = 680 };
        Button Run(string id) => Find<Button>(dock, "QuickLauncherRun-" + id);
        Button Empty(int number) => Find<Button>(dock, "QuickLauncherEmpty-" + number);
        try
        {
            window.Show(); window.Activate(); Pump();
            SelectSlot(Run(original.Id));
            SlotKey(Run(original.Id), Key.C);
            SelectSlot(Empty(3));
            SlotKey(Empty(3), Key.V, ime: true);
            var copied = store.Read().Groups.Single(g => g.Slot == 2);
            Check(copied.Id != original.Id && copied.Items.SequenceEqual(original.Items), "Dock copy preserves the whole group.");
            SelectSlot(Run(copied.Id));
            SlotKey(Run(copied.Id), Key.X, ime: true);
            Check(Find<Border>(dock, "QuickLauncherCutSource").IsVisible, "The dock marks the move source.");
            SelectSlot(Empty(4));
            SlotKey(Empty(4), Key.Escape, ctrl: false);
            Check(Locate<Border>(dock, "QuickLauncherCutSource") == null, "Escape clears the move marker.");
            SlotKey(Empty(4), Key.V);
            Check(store.Read().Groups.Single(g => g.Id == copied.Id).Slot == 2, "Escape leaves the original dock slot in place.");
            SelectSlot(Run(copied.Id));
            SlotKey(Run(copied.Id), Key.X);
            SelectSlot(Empty(4));
            GeuttunDeckEditorFlowChecks.Capture(dock, "normal-dock-target.png");
            SlotKey(Empty(4), Key.V);
            Check(store.Read().Groups.Single(g => g.Id == copied.Id).Slot == 3 && dock.ManagerWindow == null,
                "Move keeps identity without opening the launcher editor.");
            SelectSlot(Run(copied.Id));
            SlotKey(Run(copied.Id), Key.Delete, ctrl: false);
            var sheet = Manager(dock, "QuickLauncherConfirm");
            Check(store.Read().Groups.Count == 2, "Delete waits for confirmation.");
            window.Activate();
            Run(copied.Id).Focus();
            Click(Run(copied.Id));
            Pump();
            Check(launches == 0 && store.Read().Groups.Count == 2 && sheet.IsVisible &&
                Find<Button>(sheet, "QuickLauncherCancel").IsKeyboardFocused,
                "Activating the dock behind a removal confirmation returns to Cancel without launching.");
            GeuttunDeckEditorFlowChecks.Capture(sheet, "normal-dock-confirm.png");
            Click(Find<Button>(sheet, "QuickLauncherConfirm"));
            Until(() => store.Read().Groups.Count == 1);
            Check(store.Read().Groups.Single().Id == original.Id && launches == 0, "Only the selected copy is removed.");
            Click(Run(original.Id));
            Until(() => launches == 2);
            Console.WriteLine("PASS normal dock: select without launching, copy, move, IME, delete confirmation and original group preserved.");
        }
        finally { window.Close(); }
    }
}
