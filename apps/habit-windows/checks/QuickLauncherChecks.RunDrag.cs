using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using ProPig.Habits;

internal static partial class QuickLauncherChecks
{
    private static void CheckRunDrag(string root)
    {
        Check(!LauncherSlotShortcuts.BeyondClick(new(), new(5, -5)) &&
            LauncherSlotShortcuts.BeyondClick(new(), new(0, SystemParameters.MinimumVerticalDragDistance + 6)),
            "Ignore click jitter and honor the system drag threshold.");
        Check(LauncherSlotShortcuts.InsertAfter(.149) == false && LauncherSlotShortcuts.InsertAfter(.15) == null &&
            LauncherSlotShortcuts.InsertAfter(.85) == null && LauncherSlotShortcuts.InsertAfter(.851) == true,
            "Use the outer 15% for ordering and the center 70% for grouping.");

        var store = new GeuttunDeckStore(root, "run-drag", GeuttunDeckKind.XL);
        var page = store.AddPage("놓기 검사").ActivePageId;
        var first = new GeuttunDeckKey("첫 번째", "web", FirstUrl, "#25413D", "globe");
        var second = first with { Title = "두 번째", Target = SecondUrl };
        var third = first with { Title = "세 번째", Target = DockUrl(3) };
        var legacy = new GeuttunDeckStore(root, "run-drag", GeuttunDeckKind.XL, widgetCatalog: LegacyWidgetFixtures.Catalog);
        var withHold = first with { Hold = new("widget", "clock") };
        var withDouble = third with { Double = new("widget", "system") };
        GeuttunDeckKey? Original(string id, int slot) => legacy.Read().Pages.Single(p => p.Id == id).Keys.GetValueOrDefault(slot);
        legacy.SetKey(page, 0, withHold);
        store.SetKey(page, 2, second);
        legacy.SetKey(page, 4, withDouble);
        var launcher = store.LinkedLauncher;
        var layout = launcher.SetLayout(0, "square");
        var group = launcher.AddAt(layout.Revision, 0, "두 개 열기", [Web(FirstUrl), Web(SecondUrl)]).Groups.Single();
        int runs = 0;
        IDataObject? clipboard = null;
        var deck = new GeuttunDeckView(store, () => true, _ => runs++, new GeuttunDeckLauncher(start: _ => runs++),
            () => clipboard, value => clipboard = value) { ClickFeedback = () => { } };
        using var dock = new QuickLauncherView(launcher, () => true, _ => runs++,
            readClipboard: () => clipboard, writeClipboard: value => clipboard = value);
        var a = new Window { Content = deck, Width = 860, Height = 530, ShowInTaskbar = false };
        var b = new Window { Content = dock, Width = 320, Height = 340, ShowInTaskbar = false, WindowStyle = WindowStyle.None };
        Button Key(int slot) => (Button)((Panel)deck.FindName("Keys")).Children[slot];
        Button Empty(int n) => Find<Button>(dock, "QuickLauncherEmpty-" + n);
        GeuttunDeckKey? At(int slot) => store.Read().Pages.Single(p => p.Id == page).Keys.GetValueOrDefault(slot);
        LauncherGroup? Group(int slot) => launcher.Read().Groups.SingleOrDefault(g => g.Slot == slot);
        DragDropEffects Send(FrameworkElement button, IDataObject data, RoutedEvent route, double x = .5, bool ctrl = false)
        {
            var point = new Point(button.ActualWidth * x, button.ActualHeight * .5);
            var keys = DragDropKeyStates.LeftMouseButton | (ctrl ? DragDropKeyStates.ControlKey : 0);
            var e = (DragEventArgs)DragArgs.Invoke([data, keys, DragDropEffects.Copy | DragDropEffects.Move, button, point]);
            e.RoutedEvent = route;
            button.RaiseEvent(e);
            Check(e.Handled, "Target owns the drag event.");
            return e.Effects;
        }
        void Move(int from, int to, string hint, double x = .5, bool ctrl = false, bool cancel = false)
        {
            bool entered = false;
            deck.DragKey(from, data =>
            {
                entered = true;
                var expected = ctrl ? DragDropEffects.Copy : DragDropEffects.Move;
                Check(Send(Key(to), data, DragDrop.PreviewDragOverEvent, x, ctrl) == expected &&
                    AutomationProperties.GetItemStatus(Key(to)).Contains(hint), $"Hover shows {hint}.");
                if (hint == "앞에 삽입") GeuttunDeckEditorFlowChecks.Capture(a, "deck-run-before.png");
                if (hint == "키 폴더 만들기") GeuttunDeckEditorFlowChecks.Capture(a, "deck-run-group.png");
                var effect = Send(Key(to), data, DragDrop.PreviewDropEvent, x, ctrl);
                Check(effect == expected, "The drop matches the preview.");
                return cancel ? DragDropEffects.None : effect;
            });
            Pump();
            Check(entered && !deck.IsEditing && !GeuttunDeckView.GetKeyDragSource(Key(from)) &&
                GeuttunDeckView.GetDropHint(Key(to)) == null, "Finish or cancel removes all drag marks.");
        }
        try
        {
            b.Show(); a.Show(); a.Activate(); Pump();
            SelectSlot(Key(0));
            SlotKey(Key(0), System.Windows.Input.Key.C);
            var prior = clipboard;
            SelectSlot(Key(2));
            SlotKey(Key(2), System.Windows.Input.Key.V);
            Check(At(2) == second, "Normal keyboard paste does not overwrite a populated cell.");
            Move(0, 1, "이동", cancel: true);
            Check(At(0) == first && At(1) == null, "OLE cancellation makes no changes.");
            Move(0, 1, "복사", ctrl: true);
            Check(At(0) == first && At(1) == first, "Ctrl+drag copies to a vacancy without moving the source.");
            Click((Button)deck.FindName("UndoNotice")); Pump();
            Move(0, 1, "이동");
            Check(At(1) == first && At(0) == null, "Move to a vacancy.");
            Move(4, 1, "앞에 삽입", .08);
            Check(At(1) == third && At(2) == first && At(3) == null && At(4) == second, "Insert before keeps gaps.");
            Move(1, 4, "뒤에 삽입", .92);
            Check(At(1) == first && At(2) == second && At(4) == third, "Insert after in the opposite direction.");
            Move(2, 1, "키 폴더 만들기");
            var folder = At(1)!;
            Check(folder.Action == "group" && At(2) == null, "Center drop creates a folder.");
            Move(1, 4, "자리 바꾸기");
            Check(At(4) == folder && At(1) == third && Original(page, 1) == withDouble &&
                Original(folder.Target, 1) == withHold, "A folder swap preserves hidden secondary gestures.");
            Click((Button)deck.FindName("UndoNotice")); Pump();
            Move(4, 1, "폴더에 추가");
            var members = store.Read().Pages.Single(p => p.Id == folder.Target).Keys;
            Check(members.Count == 3 && members[1] == first && members[2] == second && members[3] == third &&
                At(4) == null && !members.ContainsKey(0), "Append without changing the fixed back key.");
            Click((Button)deck.FindName("UndoNotice")); Pump();
            Check(At(4) == third && At(1)?.Target == folder.Target &&
                Original(page, 4) == withDouble && Original(folder.Target, 1) == withHold,
                "Undo folder append in one step, retaining hidden gestures on both keys.");
            deck.DragKey(4, data =>
            {
                Check(Send(Key(4), data, DragDrop.PreviewDropEvent) == DragDropEffects.None &&
                    Send(Key(1), data, DragDrop.PreviewDropEvent, ctrl: true) == DragDropEffects.None,
                    "Self and occupied copy targets refuse the drag.");
                return DragDropEffects.None;
            });
            deck.DragKey(4, data =>
            {
                var effect = Send(Key(3), data, DragDrop.PreviewDropEvent);
                store.SetKey(page, 3, second);
                return effect;
            });
            Pump();
            Check(At(3) == second && At(4) == third, "A concurrent edit wins without removing the source.");
            Console.WriteLine("PASS normal deck drag: threshold, cancel, vacancy, copy, gap-preserving insert, folder create/append, undo and conflict.");

            dock.DragGroup(group.Id, data =>
            {
                var empty = Empty(2);
                Check(Send(empty, data, DragDrop.DragOverEvent) == DragDropEffects.Move &&
                    AutomationProperties.GetItemStatus(empty).Contains("이동"), "Dock move hint.");
                Check(Send(empty, data, DragDrop.DragOverEvent, ctrl: true) == DragDropEffects.Copy &&
                    AutomationProperties.GetItemStatus(empty).Contains("복사"), "Ctrl changes the hint without leaving the cell.");
                Send(empty, data, DragDrop.DropEvent, ctrl: true);
                return DragDropEffects.Move;
            });
            Check(Group(0)?.Id == group.Id && Group(1) == null, "A mismatched OLE effect cannot turn a copy into a move.");
            IDataObject? expired = null;
            deck.DragKey(4, data =>
            {
                expired = data;
                Check(!ProgramDrag<LauncherItem>.Match(data, new QuickLauncherStore(root, "other-account")),
                    "A drag cannot cross accounts.");
                Check(Send(Empty(2), data, DragDrop.DropEvent) == DragDropEffects.Copy, "Deck to dock offers copy only.");
                return DragDropEffects.None;
            });
            Pump();
            Check(Group(1) == null && Send(Empty(2), expired!, DragDrop.DropEvent) == DragDropEffects.None,
                "A canceled drag cannot be replayed.");
            deck.DragKey(4, data => Send(Empty(2), data, DragDrop.DropEvent));
            Until(() => Group(1) != null);
            Check(Group(1)!.Items.Single().Target == third.Target && At(4) == third, "Copy from deck without launching.");
            dock.DragGroup(group.Id, data =>
            {
                Check(Send(Key(4), data, DragDrop.PreviewDropEvent) == DragDropEffects.None, "A cross-window drag never replaces a key.");
                return Send(Key(6), data, DragDrop.PreviewDropEvent);
            });
            Pump();
            Check(At(6) is { Action: "launcher-group" } link && link.Target.EndsWith("/" + group.Id) &&
                Group(0)?.Id == group.Id, "A multi-item launcher button stays linked to its original group.");
            var afterLink = launcher.Read();
            Reject(() => launcher.Merge(afterLink.Revision, group.Id, Group(1)!.Id));
            Check(launcher.Read().Revision == afterLink.Revision && At(6)?.Target == afterLink.ActiveProfileId + "/" + group.Id,
                "Merging away the linked source cannot break a cross-window shortcut.");
            a.Activate(); Pump();
            SelectSlot(Key(5));
            SlotKey(Key(5), System.Windows.Input.Key.V);
            Check(At(5) == first, "The original Ctrl+C remains redeemable after cross-window drag.");
            Check(prior != null && ReferenceEquals(prior, clipboard) && runs == 0 && !deck.IsEditing && dock.ManagerWindow == null,
                "Drags do not change the clipboard, launch a target or open an editor.");
            Console.WriteLine("PASS two-window drag: live Ctrl cue, OLE result guard, expired ticket, both copy directions, original and clipboard preserved.");
        }
        finally { a.Close(); b.Close(); }
    }
}
