using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using ProPig.Habits;

internal static partial class QuickLauncherChecks
{
    private static void CheckClipboard(string root)
    {
        var model = new QuickLauncherStore(root, "transfer-model");
        var a = model.AddAt(0, 18, "자료", [Web(FirstUrl) with { Icon = "arrow" }]);
        var home = a.ActiveProfileId;
        a = model.LinkProfileApp(a.Revision, home, "example.exe", true);
        var snapshot = model.CaptureProfile(a.Revision, home, "geuttun-wave");
        var group = a.Groups.Single();
        var move = new QuickLauncherStore.ButtonCopy(home, group, true);
        var b = model.Rename(a.Revision, group.Id, "새 자료");
        b = snapshot.Paste(b.Revision, home);
        Check(b.Groups.Single() is { Name: "자료", Slot: 18 } cloned && cloned.Id != group.Id &&
            cloned.Items.SequenceEqual(group.Items) && b.ProfileMascot == "geuttun-wave" &&
            b.Profiles.Last().Apps.Count == 0 && b.ProfileFor("example.exe") == home, "Snapshot retains icons and gaps, not app bindings.");
        var second = b.ActiveProfileId;
        Reject(() => model.PlaceButton(b.Revision, move, second, 5));
        Reject(() => model.PlaceButton(b.Revision, move with { Move = false }, second, 18));
        Reject(() => model.PlaceButton(b.Revision, move with { Move = false }, second, 24));
        var deck = model.LinkedDeck;
        deck.SetKey(deck.Read().ActivePageId, 2, new("자료", "launcher-group", home + "/" + group.Id, "#25413D", "arrow"));
        move = move with { Group = model.Destination(b.Revision, home).Groups.Single() };
        Reject(() => model.PlaceButton(b.Revision, move, second, 4));
        Check(model.Read().Revision == b.Revision, "Invalid transfers leave both profiles intact.");
        var oldUndo = model.UndoForNextEdit(b.Revision);
        b = model.PlaceButton(b.Revision, move with { Move = false }, second, 4);
        b = model.PlaceButton(b.Revision, move, home, 8);
        Check(b.Groups.Single().Id == group.Id && b.Groups.Single().Slot == 8, "Moving in place keeps XL identity.");
        Reject(() => oldUndo());
        while (b.Profiles.Count < QuickLauncherStore.MaxProfiles) b = snapshot.Paste(b.Revision, null);
        Reject(() => snapshot.Paste(b.Revision, null));
        Check(b.Profiles.Select(p => p.Name).Distinct().Count() == b.Profiles.Count && model.Read().Revision == b.Revision,
            "Repeated paste chooses unique names and respects the limit.");
        Console.WriteLine("PASS launcher clipboard model: immutable snapshots, stale edit/undo, limits, occupied slot and XL link protection.");

        var store = new QuickLauncherStore(root, "transfer-ui");
        var state = store.SetLayout(0, "square");
        state = store.AddAt(state.Revision, 1, "개발 도구", [Web(FirstUrl), Web(SecondUrl)]);
        string original = state.ActiveProfileId, id = state.Groups.Single().Id;
        state = store.AddProfile(state.Revision, "작업실");
        string work = state.ActiveProfileId;
        state = store.AddAt(state.Revision, 0, "디자인", [Web(DockUrl(9))]);
        state = store.SelectProfile(state.Revision, original);
        IDataObject? data = null;
        bool current = true;
        using var view = new QuickLauncherView(store, () => current, _ => throw new Exception("Unexpected launch."),
            readClipboard: () => data, writeClipboard: value => data = value);
        var window = new Window { Content = view, ShowInTaskbar = false, WindowStyle = WindowStyle.None, Width = 620, Height = 680 };
        ButtonBase Dock(string key) => Find<ButtonBase>(view, "QuickLauncher" + key);
        ButtonBase Control(string key) => Find<ButtonBase>(view.ManagerWindow!, "QuickLauncher" + key);
        void Tap(string key) { Click(Control(key)); Pump(); }
        void Shortcut(Key key, DependencyObject element)
        {
            Check(view.HandleTransferKey(key, element), $"Ctrl+{key} handled");
            Pump();
        }
        try
        {
            window.Show(); Pump();
            Click(CharacterHandle(view));
            var options = Manager(view, "QuickLauncherSwitch-" + original);
            var staleSwitch = Control("Switch-" + work);
            Check(AutomationProperties.GetItemStatus(Control("Switch-" + original)) == "선택됨" &&
                Locate<ButtonBase>(view, "QuickLauncherProfileName")?.IsVisible != true &&
                Locate<ButtonBase>(view, "QuickLauncherProfileNext")?.IsVisible != true, "Only the character sheet shows profile choices.");
            Tap("Switch-" + original);
            Check(store.Read().Revision == state.Revision && options.IsVisible, "Selecting the same profile is a no-op.");
            GeuttunDeckEditorFlowChecks.Capture(options, "launcher-character-profiles.png");
            SwitchTab(options, "Profiles");
            Click(staleSwitch); Pump();
            Check(store.Read().Revision == state.Revision && options.IsVisible, "A switch from a discarded tab cannot save.");

            var sheet = Manager(view, "QuickLauncherProfileCopy");
            Tap("ProfileCopy");
            Check(data != null && !data.GetDataPresent(DataFormats.UnicodeText) && !data.GetDataPresent(DataFormats.FileDrop),
                "Only an opaque view-local ticket goes to the clipboard.");
            Tap("ProfilePaste");
            var added = store.Read();
            string pasted = added.ActiveProfileId;
            Check(added.Profiles.Count == 3 && added.Profiles[1].Name == "기본 (2)" && added.Groups.Single().Slot == 1 &&
                added.Groups.Single().Id != id && added.Layout == "square", "Copy/paste registers a new active independent profile.");
            GeuttunDeckEditorFlowChecks.Capture(sheet, "launcher-clipboard-profiles.png");
            Tap("ProfileDelete");
            Tap("ProfileCancelDelete");
            Check(store.Read().Revision == added.Revision, "Cancel does not delete the copy.");
            Tap("ProfileDelete");
            Tap("ProfileConfirmDelete");
            Check(store.Read().Profiles.Count == 2, "Explicit delete.");
            Tap("ProfileUndo");
            Check(store.Read().ActiveProfileId == pasted && store.Read().Groups.Single().Id == added.Groups.Single().Id,
                "Undo restores original identifiers, contents and selected profile.");
            Shortcut(Key.X, Control("ProfileSelect-" + work));
            Shortcut(Key.V, Control("ProfileSelect-" + original));
            Check(store.Read().Profiles[0].Id == work, "Cut and paste before a chip moves without duplication.");
            Shortcut(Key.Z, Control("ProfileSelect-" + original));
            Shortcut(Key.C, Control("ProfileSelect-" + work));
            Shortcut(Key.V, Control("ProfileSelect-" + original));
            Check(store.Read().Groups.Single().Name == "디자인", "Ctrl+C on an inactive chip captures that profile.");
            Tap("ProfileUndo");
            Tap("ProfileSelect-" + original);
            sheet.Close(); Pump();
            Console.WriteLine("PASS launcher profile UI: copy, paste, name collision, order, cancel, delete and undo.");

            PressDock(Dock("Run-" + id), Key.F2);
            sheet = Manager(view, "QuickLauncherMoveButton");
            var countLabel = Find<TextBlock>(sheet, "QuickLauncherItemCount");
            Check(countLabel.Text == "2개" && countLabel.IsVisible && countLabel.ActualWidth >= 22, "The button count must remain legible beside both actions.");
            GeuttunDeckEditorFlowChecks.Capture(sheet, "launcher-clipboard-button.png");
            Tap("CopyButton");
            Tap("Destination-" + work);
            Tap("Place-4");
            var duplicate = store.Read();
            Check(duplicate.ActiveProfileId == work && duplicate.Groups.Single(g => g.Slot == 4).Id != id &&
                store.Destination(duplicate.Revision, original).Groups.Single().Id == id, "Copy into a different profile keeps its source.");
            Shortcut(Key.Z, Dock("Run-" + duplicate.Groups.Single(g => g.Slot == 4).Id));
            PressDock(Dock("Run-" + id), Key.F2);
            sheet = Manager(view, "QuickLauncherMoveButton");
            Tap("MoveButton");
            var stale = Control("Place-2");
            Tap("Destination-" + work);
            Click(stale); Pump();
            Check(!Control("Place-0").IsEnabled && store.Read().ActiveProfileId == original, "No writes while browsing or clicking a stale slot.");
            GeuttunDeckEditorFlowChecks.Capture(sheet, "launcher-clipboard-target.png");
            Tap("Place-22");
            var moved = store.Read();
            Check(moved.ActiveProfileId == work && moved.Groups.Single(g => g.Id == id).Slot == 22 &&
                store.Destination(moved.Revision, original).Groups.Count == 0 && Dock("Run-" + id).IsVisible, "Move to absolute slot 23.");
            Until(() => FromPopup<ButtonBase>("QuickLauncherUndoEdit")?.IsVisible == true);
            Click(FromPopup<ButtonBase>("QuickLauncherUndoEdit")!); Pump();
            Check(store.Read().ActiveProfileId == original && store.Read().Groups.Single().Slot == 1,
                "One undo restores both profiles after a move.");
            PressDock(Dock("Run-" + id), Key.F2);
            sheet = Manager(view, "QuickLauncherCopyToClipboard");
            var rename = Find<TextBox>(sheet, "QuickLauncherGroupName-" + id);
            Check(!view.HandleTransferKey(Key.X, rename), "Cut in a name field belongs to the text editor.");
            var runButton = Control("Run-" + id);
            Check(runButton.Focus() && GeuttunDeckInspectorChecks.SendKey(runButton, Key.Delete),
                "Delete on a focused group must go through its confirmation.");
            Check(Control("Confirm").IsVisible && store.Read().Groups.Count == 1, "No write before confirmation.");
            Tap("Cancel");
            view.ManagerWindow?.Close(); Pump();
            PressDock(Dock("Run-" + id), Key.F2);
            sheet = Manager(view, "QuickLauncherCopyToClipboard");
            Tap("CopyToClipboard");
            Check(view.ManagerWindow == null && data?.GetDataPresent(ProgramTransfer.LauncherFormat, false) == true,
                "Copy directly from a group sheet.");
            var unchanged = store.Read().Revision;
            Check(view.HandleTransferKey(Key.V, Dock("Empty-4"), repeat: true) && store.Read().Revision == unchanged,
                "Repeated paste cannot add a second button.");
            Shortcut(Key.V, Dock("Run-" + id));
            Check(store.Read().Groups.Count == 1, "Clipboard buttons never merge with occupied slots.");
            Shortcut(Key.V, Dock("Empty-4"));
            string copied = store.Read().Groups.Single(g => g.Slot == 3).Id;
            Check(copied != id && store.Read().Groups.Single(g => g.Id == copied).Items.Count == 2, "Copy duplicates all members.");
            Shortcut(Key.X, Dock("Run-" + copied));
            Click(Dock("Empty-1")); Pump();
            Tap("PasteHere");
            Check(store.Read().Groups.Single(g => g.Id == copied).Slot == 0, "Explicit empty-slot paste completes a cut.");
            Shortcut(Key.V, Dock("Empty-4"));
            Check(store.Read().Groups.Count == 2, "A cut is consumed exactly once.");
            data = new DataObject(DataFormats.UnicodeText, DockUrl(19));
            Shortcut(Key.V, Dock("Empty-3"));
            Until(() => store.Read().Groups.Any(g => g.Slot == 2));
            Shortcut(Key.C, Dock("Run-" + id));
            var realTicket = data;
            data = new DataObject(data!.GetFormats(false).Single(), new System.IO.MemoryStream(new byte[16]));
            Shortcut(Key.V, Dock("Empty-4"));
            Check(store.Read().Groups.Count == 3, "A ticket replaced by a different clipboard owner is rejected.");
            data = realTicket;
            current = false;
            view.RefreshSession();
            current = true;
            view.RefreshSession(); Pump();
            Shortcut(Key.V, Dock("Empty-4"));
            Check(store.Read().Groups.Count == 3, "Leaving the account expires clipboard authority.");
            Console.WriteLine("PASS launcher button UI: exact placement, stale control, undo, cut once, copy, URL paste, session boundary, zero launches.");
        }
        finally { window.Close(); }
        CheckManyCharacterProfiles(root);
    }

    private static void CheckManyCharacterProfiles(string root)
    {
        var store = new QuickLauncherStore(root, "character-profiles");
        var saved = store.Read();
        string first = saved.ActiveProfileId;
        while (saved.Profiles.Count < QuickLauncherStore.MaxProfiles)
            saved = store.AddProfile(saved.Revision, $"화면 공유와 영상 편집을 위한 긴 프로필 {saved.Profiles.Count + 1}");
        saved = store.SetLayout(saved.Revision, "honeycomb");
        saved = store.SetProfileMascot(saved.Revision, "none");
        bool active = true;
        using var dock = new QuickLauncherView(store, () => active, _ => throw new InvalidOperationException("Unexpected launch."));
        var host = new Window { Content = dock, ShowInTaskbar = false, Width = 415, Height = 460 };
        try
        {
            host.Show(); Pump();
            var face = CharacterHandle(dock);
            string title = saved.Profiles.Last().Name;
            Check(face.ToolTip?.ToString()?.Contains(title) == true, "The gear names the active profile in full.");
            Click(face);
            var sheet = Manager(dock, "QuickLauncherSwitch-" + saved.ActiveProfileId);
            var last = Find<ButtonBase>(sheet, "QuickLauncherSwitch-" + saved.ActiveProfileId);
            var top = Find<ButtonBase>(sheet, "QuickLauncherSwitch-" + first);
            var list = (ScrollViewer)((FrameworkElement)last.Parent).Parent;
            Check(list.ScrollableHeight > 0 && list.VerticalOffset > 0 && last.TranslatePoint(new Point(), list).Y >= 0 &&
                last.TranslatePoint(new Point(), list).Y + last.ActualHeight <= list.ActualHeight + 1, "The last active profile is in view.");
            Check(last.ToolTip?.ToString()?.Contains(title) == true && AutomationProperties.GetName(last).Contains(title) &&
                AutomationProperties.GetItemStatus(last) == "선택됨", "A long current profile remains readable and marked.");
            GeuttunDeckEditorFlowChecks.Capture(sheet, "launcher-character-many.png");
            active = false;
            dock.RefreshSession(); Pump();
            Click(top); Pump();
            Check(store.Read().Revision == saved.Revision, "Account changes invalidate detached profile choices.");
            active = true;
            dock.RefreshSession(); Pump();
            SwitchFromCharacter(dock, first);
            Check(store.Read().ActiveProfileId == first && store.Read().Revision == saved.Revision + 1,
                "Selecting from a full list is a single save.");
            Console.WriteLine("PASS launcher character: 12 profiles, long names, hidden pose, account boundary and one save.");
        }
        finally { dock.ManagerWindow?.Close(); host.Close(); }
    }
}
