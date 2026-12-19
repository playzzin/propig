using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using ProPig.Habits;

internal static partial class QuickLauncherChecks
{
    private static string DockUrl(int n) => $"https://dock-{n}.invalid/work";

    // A groups.json written by the first launcher. Preserve its original whitespace on opening the dock.
    private static LauncherGroup[] SeedDock(QuickLauncherStore store, int count, bool pair = false)
    {
        var groups = Enumerable.Range(0, count).Select(i => new LauncherGroup(Guid.NewGuid().ToString("N"), $"Saved {i}",
            [Web(DockUrl(i)) with { Title = $"Item {i}" }])).ToArray();
        if (pair) groups[0].Items.Add(Web(SecondUrl) with { Title = "Another item" });
        var old = new { Version = 1, Revision = 17, Groups = groups.Select(g => new { g.Id, g.Name, g.Items }) };
        Directory.CreateDirectory(Path.GetDirectoryName(store.FilePath)!);
        File.WriteAllBytes(store.FilePath, JsonSerializer.SerializeToUtf8Bytes(old, new JsonSerializerOptions { WriteIndented = true }));
        return groups;
    }

    private static void Order(LauncherState state, params string[] expected) =>
        Check(state.Groups.Select(g => g.Id).SequenceEqual(expected), "Saved launcher IDs have the expected order.");

    private static void CheckDockStore(string root)
    {
        var store = new QuickLauncherStore(root, "dock-operations");
        var other = new QuickLauncherStore(root, "dock-another-account");
        var old = SeedDock(store, 7, pair: true);
        var ids = old.Select(g => g.Id).ToArray();
        var original = File.ReadAllBytes(store.FilePath);
        var state = store.Read();
        Order(state, ids);
        Check(File.ReadAllBytes(store.FilePath).SequenceEqual(original) && state.Groups.Count == 7,
            "Opening seven older groups leaves the version and original file bytes intact.");
        var appearance = new LauncherAppearance("light", "geuttun-wave", "sky");
        store.SaveAppearance(appearance);
        Check(new QuickLauncherStore(root, "dock-operations").ReadAppearance() == appearance &&
            other.ReadAppearance() == new LauncherAppearance() && !File.Exists(other.FilePath) &&
            File.ReadAllBytes(store.FilePath).SequenceEqual(original),
            "Appearance survives a restart and leaves the legacy groups and other accounts untouched.");
        store.SaveFolded(true);
        var tint = appearance with { Tint = "amber" }; // A color chooser opened before the fold.
        store.SaveAppearance(tint);
        var restarted = new QuickLauncherStore(root, "dock-operations");
        Check(restarted.ReadFolded() && restarted.ReadAppearance() == (tint with { Folded = true }) && !other.ReadFolded(),
            "A stale appearance dialog cannot unfold this or another account's dock.");
        restarted.SaveFolded(false);
        Check(store.ReadAppearance() == tint && File.ReadAllBytes(store.FilePath).SequenceEqual(original),
            "Restoring the dock keeps independently saved colors and leaves the group document untouched.");

        var reordered = store.Reorder(state.Revision, ids[6], ids[1], false);
        Order(reordered, ids[0], ids[6], ids[1], ids[2], ids[3], ids[4], ids[5]);
        Check(reordered.Revision == state.Revision + 1, "Reordering seven legacy groups is one persisted edit.");
        var stale = File.ReadAllBytes(store.FilePath);
        Reject(() => store.Reorder(state.Revision, ids[0], ids[2], true));
        Reject(() => store.Insert(state.Revision, ids[0], true, [Web(FirstUrl)]));
        Reject(() => store.Ungroup(state.Revision, ids[0]));
        Reject(() => store.EditItem(state.Revision, ids[0], 0, Web(FirstUrl)));
        Reject(() => store.EditItem(reordered.Revision, ids[0], 0, old[0].Items[1]));
        Reject(() => store.EditItem(reordered.Revision, ids[0], 0, new("bad", "shell", "x")));
        Check(store.Reorder(reordered.Revision, ids[6], ids[1], false).Revision == reordered.Revision &&
            store.Reorder(reordered.Revision, ids[0], ids[0], true).Revision == reordered.Revision &&
            store.Ungroup(reordered.Revision, ids[5]).Revision == reordered.Revision &&
            store.EditItem(reordered.Revision, ids[0], 0, old[0].Items[0]).Revision == reordered.Revision &&
            File.ReadAllBytes(store.FilePath).SequenceEqual(stale),
            "Stale edits, duplicate members, self/adjacent moves and single-item ungroup never write partial changes.");
        var after = store.Reorder(reordered.Revision, ids[0], ids[3], true);
        Order(after, ids[6], ids[1], ids[2], ids[3], ids[0], ids[4], ids[5]);
        var replacement = Web(FirstUrl) with { Title = "Release notes" };
        var edited = store.EditItem(after.Revision, ids[0], 1, replacement);
        var selected = edited.Groups.Single(g => g.Id == ids[0]);
        Check(selected.Items.SequenceEqual([old[0].Items[0], replacement]), "Member editing changes only the specified member.");
        var split = store.Ungroup(edited.Revision, ids[0]);
        var additions = split.Groups.Where(g => !ids.Contains(g.Id)).ToArray();
        Check(additions.Length == 1, "Ungroup creates one additional group for a pair.");
        Order(split, ids[6], ids[1], ids[2], ids[3], ids[0], additions[0].Id, ids[4], ids[5]);
        Check(split.Groups[4].Items.SequenceEqual([old[0].Items[0]]) && additions[0].Items.SequenceEqual([replacement]) &&
            split.Groups[4].Name == old[0].Items[0].Title && additions[0].Name == replacement.Title,
            "Ungroup preserves both items, names and the original group's identity and position.");
        Order(new QuickLauncherStore(root, "dock-operations").Read(), split.Groups.Select(g => g.Id).ToArray());
        Check(other.Read().Groups.Count == 0, "Reorder, edit and ungroup stay in the active account.");
        var full = new QuickLauncherStore(root, "dock-full");
        var atLimit = SeedDock(full, QuickLauncherStore.MaxGroups, pair: true);
        var beforeSplit = File.ReadAllBytes(full.FilePath);
        Reject(() => full.Ungroup(full.Read().Revision, atLimit[0].Id));
        Reject(() => full.Insert(full.Read().Revision, atLimit[0].Id, false, [Web(FirstUrl)]));
        Reject(() => full.AddSeparately(full.Read().Revision, [Web(FirstUrl), Web(SecondUrl)]));
        Check(File.ReadAllBytes(full.FilePath).SequenceEqual(beforeSplit), "A split or insertion exceeding 24 groups preserves every original byte.");

        Check(QuickLauncherOpenWindows.BrowserAddress(FirstUrl, FirstUrl, true, false, false) == FirstUrl &&
            QuickLauncherOpenWindows.BrowserAddress(FirstUrl, FirstUrl, false, false, false) == null &&
            QuickLauncherOpenWindows.BrowserAddress(FirstUrl, FirstUrl, true, true, false) == null &&
            QuickLauncherOpenWindows.BrowserAddress(FirstUrl, FirstUrl, true, false, true) == null &&
            QuickLauncherOpenWindows.BrowserAddress("https://name:test@fixture.invalid/", null, true, false, false) == null &&
            QuickLauncherOpenWindows.BrowserAddress("https://fixture.invalid/?access_token=fixture", null, true, false, false) == null,
            "Normal browser pages can be selected; private, password, editing or credentialed input is excluded.");
        Check(QuickLauncherOpenWindows.WindowKind(Path.Combine(root, "chrome.exe"), "Chrome_WidgetWin_1", "Project") == "web" &&
            QuickLauncherOpenWindows.WindowKind(Path.Combine(root, "chrome.exe"), "Chrome_WidgetWin_1", "Incognito") == null &&
            QuickLauncherOpenWindows.WindowKind(Path.Combine(root, "fixture.exe"), "FixtureWindow", "Fixture") == "app" &&
            QuickLauncherOpenWindows.WindowKind(Path.Combine(root, "fixture.exe"), "#32770", "Open") == null &&
            QuickLauncherOpenWindows.WindowKind(Path.Combine(root, "ProPig.Launcher.exe"), "Fixture", "Launcher") == null,
            "The open-window picker excludes dialogs, private browsers and itself while preserving ordinary apps.");
        Check(QuickLauncherOpenWindows.SameSelection([Web(FirstUrl)], [Web(SecondUrl), Web(FirstUrl)]) &&
            !QuickLauncherOpenWindows.SameSelection([Web(FirstUrl)], [Web(SecondUrl)]),
            "Closed or changed windows cannot satisfy the saved candidates at confirmation.");
    }

    private static void CheckDockWindow(string root, Files files)
    {
        var store = new QuickLauncherStore(root, "dock-window");
        var old = SeedDock(store, 7);
        var names = old.Select(g => g.Id).ToArray();
        var bytes = File.ReadAllBytes(store.FilePath);
        var sent = new ConcurrentQueue<ProcessStartInfo>();
        var active = true;
        using var dock = new QuickLauncherView(store, () => active, sent.Enqueue,
            _ => throw new InvalidOperationException("Unexpected package activation."));
        dock.ReadOpenWindows = () => throw new InvalidOperationException("Opening or editing the dock should not inspect any windows.");
        var folds = new List<bool>();
        var heights = new List<int>();
        dock.ConfigureDock(folded => { folds.Add(folded); dock.SetDockFolded(folded); }, () => { }, () => { }, () => { }, () => { }, heights.Add);
        var window = new Window { Content = dock, Width = 760, Height = 810, WindowStyle = WindowStyle.None, ShowInTaskbar = false };
        try
        {
            window.Show();
            Until(() => Locate<ButtonBase>(dock, "QuickLauncherRun-" + names[0]) != null);
            var viewport = Find<Canvas>(dock, "QuickLauncherDockSlots");
            var slot = Slot(dock, names[0]);
            var menuButton = CharacterHandle(dock);
            double Span() => slot.TransformToAncestor(window).TransformBounds(new Rect(0, 0, 100, 100)).Width;
            var initialSpan = Span();
            dock.ApplyPresentation(new() { ScalePercent = 85 });
            window.UpdateLayout();
            Check(Math.Abs(Span() - initialSpan) < .01, "The compact slot does not apply a second scale inside its host frame.");
            dock.ApplyPresentation(new());
            Check(Find<FrameworkElement>(dock, "QuickLauncherDock").IsVisible && viewport.IsVisible &&
                names.Take(4).All(n => Locate<FrameworkElement>(viewport, "QuickLauncherGroup-" + n)?.IsVisible == true) &&
                Locate<FrameworkElement>(viewport, "QuickLauncherGroup-" + names[4])?.IsVisible != true,
                "The default layout starts on the first four saved groups.");
            Click(Find<ButtonBase>(dock, "QuickLauncherPageNext"));
            Until(() => Locate<FrameworkElement>(viewport, "QuickLauncherGroup-" + names[6])?.IsVisible == true);
            Check(menuButton.IsVisible && bytes.SequenceEqual(File.ReadAllBytes(store.FilePath)),
                "The seventh saved group is reachable on the next page without changing the old file.");
            Click(Find<ButtonBase>(dock, "QuickLauncherPagePrevious"));
            Until(() => Locate<ButtonBase>(dock, "QuickLauncherRun-" + names[0])?.IsVisible == true);
            ChooseDockMenu(dock, "QuickLauncherMenuFold");
            Until(() => Locate<ButtonBase>(dock, "QuickLauncherCharacter")?.IsVisible == true);
            Check(Locate<FrameworkElement>(dock, "QuickLauncherRun-" + names[0])?.IsVisible != true,
                "Folding replaces the running slots with a single accessible character.");
            Click(Find<ButtonBase>(dock, "QuickLauncherCharacter"));
            Until(() => Locate<ButtonBase>(dock, "QuickLauncherRun-" + names[0])?.IsVisible == true);
            Check(folds.SequenceEqual([true, false]) && File.ReadAllBytes(store.FilePath).SequenceEqual(bytes),
                "Fold and character clicks restore the dock without changing groups.");

            window.Hide();
            var startRevision = store.SetButtonCount(store.Read().Revision, 12).Revision;
            window.Show();
            Until(() => Locate<ButtonBase>(dock, "QuickLauncherRun-" + names[6])?.IsVisible == true);

            // Hover from the real WPF hit target. Canceling, reordering and merging all go through the same drag lifecycle.
            DockDrag(dock, names[6], names[1], 0.10, cancel: true);
            Check(store.Read().Revision == startRevision && sent.IsEmpty, "A canceled top-edge drag leaves the original file and execution queue untouched.");
            DockDrag(dock, names[6], names[1], 0.10);
            Until(() => store.Read().Revision == startRevision + 1);
            Order(store.Read(), names[0], names[6], names[1], names[2], names[3], names[4], names[5]);
            DockDrag(dock, names[0], names[3], 0.90);
            Until(() => store.Read().Revision == startRevision + 2);
            Order(store.Read(), names[6], names[1], names[2], names[3], names[0], names[4], names[5]);
            DockDrag(dock, names[6], names[1], 0.50);
            Until(() => store.Read().Revision == startRevision + 3);
            var grouped = store.Read().Groups.Single(g => g.Id == names[1]);
            Check(grouped.Items.SequenceEqual([old[1].Items[0], old[6].Items[0]]) && store.Read().Groups.Count == 6 && sent.IsEmpty,
                "The middle of a slot merges groups in target/source order and does not execute anything.");

            var neighbor = Slot(dock, names[2]);
            var external = Browser(FirstUrl, SecondUrl);
            Check(Hit(neighbor, external, DragDrop.DragOverEvent, .9, DragDropEffects.Copy | DragDropEffects.Link) != DragDropEffects.None &&
                Guide(dock, names[2], true).IsVisible && store.Read().Revision == startRevision + 3,
                "An external drag-over shows an insertion guide without writing the list.");
            Hit(neighbor, external, DragDrop.DropEvent, .9, DragDropEffects.Copy | DragDropEffects.Link);
            Until(() => store.Read().Revision == startRevision + 4);
            var inserted = store.Read().Groups.Single(g => !names.Contains(g.Id));
            Order(store.Read(), names[1], names[2], inserted.Id, names[3], names[0], names[4], names[5]);
            Check(inserted.Items.Select(i => i.Target).SequenceEqual([FirstUrl, SecondUrl]) && sent.IsEmpty,
                "An external edge drop inserts one group at the pointer without launching its members.");
            Click(Find<ButtonBase>(dock, "QuickLauncherRun-" + names[1]));
            Until(() => sent.Count == 2);
            Check(sent.Select(req => req.FileName).SequenceEqual([DockUrl(1), DockUrl(6)]),
                "Clicking the merged icon dispatches the saved members in order.");
            Until(() => Locate<ButtonBase>(dock, "QuickLauncherRun-" + names[1])?.IsEnabled == true);
            CheckDockEditor(dock, store, names[1], inserted.Id);
            CheckWindowPicker(dock, store, files);
            active = false;
            var current = File.ReadAllBytes(store.FilePath);
            Click(Find<ButtonBase>(dock, "QuickLauncherRun-" + names[1]));
            Drag(Find<UIElement>(dock, "QuickLauncherGroup-" + names[1]), external, DragDrop.DropEvent);
            Pump();
            Check(File.ReadAllBytes(store.FilePath).SequenceEqual(current) && sent.Count == 2,
                "The old account's compact dock cannot register, open or dispatch after switching accounts.");
        }
        finally { dock.ManagerWindow?.Close(); window.Close(); }
    }

    private static FrameworkElement Slot(QuickLauncherView dock, string id) => Find<FrameworkElement>(dock, "QuickLauncherGroup-" + id);
    private static FrameworkElement Guide(QuickLauncherView dock, string id, bool after) =>
        Find<FrameworkElement>(dock, "QuickLauncherGuide" + (after ? "After-" : "Before-") + id);

    // Use the element that WPF actually hit, including slot buttons and overlays, then bubble to the routed handlers.
    private static DragDropEffects Hit(FrameworkElement slot, IDataObject payload, RoutedEvent route, double height, DragDropEffects allowed, double width = .5)
    {
        slot.BringIntoView();
        slot.UpdateLayout();
        Pump();
        var point = new Point(slot.ActualWidth * width, slot.ActualHeight * height);
        var hit = slot.InputHitTest(point) as DependencyObject;
        while (hit != null && hit is not UIElement) hit = VisualTreeHelper.GetParent(hit);
        if (hit is not UIElement surface) throw new InvalidOperationException($"No WPF hit target at {height:P0} of the dock slot.");
        var e = (DragEventArgs)DragArgs.Invoke([payload, DragDropKeyStates.LeftMouseButton, allowed, surface, slot.TranslatePoint(point, surface)]);
        e.RoutedEvent = route;
        surface.RaiseEvent(e);
        return e.Effects;
    }

    private static void DockDrag(QuickLauncherView dock, string source, string target, double y, bool cancel = false)
    {
        bool entered = false;
        dock.DragGroup(source, data =>
        {
            entered = true;
            var slot = Slot(dock, target);
            var effect = Hit(slot, data, DragDrop.DragOverEvent, y, DragDropEffects.Move);
            Check(effect == DragDropEffects.Move && Guide(dock, target, false).IsVisible == (y < 0.25) &&
                Guide(dock, target, true).IsVisible == (y > 0.75),
                $"The visible insertion line at {y:P0} matches the operation the slot will take.");
            return cancel ? DragDropEffects.None : Hit(slot, data, DragDrop.DropEvent, y, DragDropEffects.Move);
        });
        Check(entered && Guide(dock, target, false).Visibility != Visibility.Visible &&
            Guide(dock, target, true).Visibility != Visibility.Visible, "Drop or cancel always removes both insertion lines.");
    }

    private static T? FromPopup<T>(string id) where T : DependencyObject
    {
        foreach (var source in PresentationSource.CurrentSources.OfType<PresentationSource>())
            if (source.RootVisual is { } tree && Locate<T>(tree, id) is { } result) return result;
        return null;
    }

    private static Button CharacterHandle(DependencyObject tree) =>
        Locate<Button>(tree, "QuickLauncherMascot") is { IsVisible: true } face
            ? face : Find<Button>(tree, "QuickLauncherProfileName");

    private static Button OpenCharacterMenu(DependencyObject tree)
    {
        var button = CharacterHandle(tree);
        var right = new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice,
            Environment.TickCount, System.Windows.Input.MouseButton.Right) { RoutedEvent = System.Windows.Input.Mouse.MouseUpEvent };
        button.RaiseEvent(right);
        Until(() => right.Handled && button.ContextMenu is { IsOpen: true });
        Check(LogicalTreeHelper.GetParent(button.ContextMenu!) is Popup { PopupAnimation: PopupAnimation.None } &&
            button.TryFindResource(SystemParameters.MenuPopupAnimationKey) is PopupAnimation.None,
            "The launcher menu must open immediately, using only its own surface resources.");
        return button;
    }

    private static void ChooseDockMenu(DependencyObject tree, string command) =>
        ChooseOpenedMenu(OpenCharacterMenu(tree), command);

    private static void ChooseMenu(DependencyObject tree, string trigger, string command)
    {
        var button = Find<ButtonBase>(tree, trigger);
        Click(button);
        ChooseOpenedMenu(button, command);
    }

    private static void ChooseOpenedMenu(ButtonBase button, string command)
    {
        // Multiple fixtures reuse the same command IDs. Only the menu opened by this button can act on its window.
        MenuItem? Selected()
        {
            if (button.ContextMenu is { IsOpen: true } opened && ReferenceEquals(opened.PlacementTarget, button))
                return opened.Items.OfType<MenuItem>().FirstOrDefault(it => AutomationProperties.GetAutomationId(it) == command);
            if (FromPopup<MenuItem>(command) is {} item && ItemsControl.ItemsControlFromItemContainer(item) is ContextMenu menu &&
                menu.IsOpen && ReferenceEquals(menu.PlacementTarget,button)) return item;
            return null;
        }
        Until(() => Selected()?.IsEnabled == true, "current menu item "+command);
        var item = Selected()!;
        var popup = (ContextMenu)ItemsControl.ItemsControlFromItemContainer(item);
        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, item));
        popup.IsOpen = false;
    }

    private static Window Manager(QuickLauncherView dock, string id)
    {
        Until(() => dock.ManagerWindow is { IsVisible: true } win && Locate<UIElement>(win, id)?.IsVisible == true, "manager control " + id);
        return dock.ManagerWindow!;
    }

    private static void CloseManager(QuickLauncherView dock)
    {
        dock.ManagerWindow?.Close();
        Until(() => dock.ManagerWindow?.IsVisible != true);
    }

    private static void CheckDockEditor(QuickLauncherView dock, QuickLauncherStore store, string target, string removed)
    {
        var initial = store.Read();
        Click(Find<ButtonBase>(dock, "QuickLauncherEmpty-" + (initial.Groups.Count + 1)));
        var manager = Manager(dock, "QuickLauncherInput");
        const string newUrl = "https://added.invalid/manual";
        Find<TextBox>(manager, "QuickLauncherInput").Text = newUrl;
        Click(Find<ButtonBase>(manager, "QuickLauncherSubmit"));
        Until(() => store.Read().Groups.Any(g => g.Items.Any(i => i.Target == newUrl)));
        CloseManager(dock);
        Check(store.Read().Groups.Count == initial.Groups.Count + 1, "The empty slot opens the add editor and saves one new slot.");

        dock.RevealDockGroup(target);
        ChooseDockMenu(dock, "QuickLauncherLayoutEdit");
        Click(Find<ButtonBase>(dock, "QuickLauncherEdit-" + target));
        var member = $"QuickLauncherItemEdit-{target}-1";
        manager = Manager(dock, member);
        Click(Find<ButtonBase>(manager, member));
        var changed = Web("https://edited.invalid/new") with { Title = "Changed member", Icon = "music" };
        Find<Expander>(manager, "XLIconGallery").IsExpanded = true;
        Pump();
        Click(Find<ButtonBase>(manager, "XLIcon-music"));
        Find<TextBox>(manager, "QuickLauncherItemName").Text = changed.Title;
        Find<TextBox>(manager, "QuickLauncherItemTarget").Text = changed.Target;
        Click(Find<ButtonBase>(manager, "QuickLauncherSubmit"));
        Until(() => store.Read().Groups.Single(g => g.Id == target).Items[1] == changed);
        var expanded = store.Read();
        Click(Find<ButtonBase>(manager, "QuickLauncherSplit-" + target));
        Check(store.Read().Revision == expanded.Revision, "Ungroup waits for confirmation before making new slots.");
        Click(Find<ButtonBase>(Manager(dock, "QuickLauncherConfirm"), "QuickLauncherConfirm"));
        Until(() => store.Read().Groups.Count == expanded.Groups.Count + 1);
        var separated = store.Read().Groups;
        var index = separated.FindIndex(g => g.Id == target);
        Check(index >= 0 && separated[index].Items.Count == 1 && separated[index + 1].Items.SequenceEqual([changed]) &&
            separated[index + 1].Name == changed.Title, "Editing then ungrouping in the manager preserves the edited name and target.");
        CloseManager(dock);

        foreach (bool confirm in new[] { false, true })
        {
            var before = store.Read();
            dock.RevealDockGroup(removed);
            Click(Find<ButtonBase>(dock, "QuickLauncherDelete-" + removed));
            manager = Manager(dock, "QuickLauncherConfirm");
            Check(store.Read().Revision == before.Revision, "The dock delete affordance prompts without changing data.");
            Click(Find<ButtonBase>(manager, confirm ? "QuickLauncherConfirm" : "QuickLauncherCancel"));
            if (confirm) Until(() => store.Read().Groups.All(g => g.Id != removed));
            else Check(store.Read().Revision == before.Revision, "Cancel leaves the original slot intact.");
            CloseManager(dock);
        }
    }

    private static void CheckWindowPicker(QuickLauncherView dock, QuickLauncherStore store, Files files)
    {
        var folder = At(files.Folder) with { Title = "1 Fixture folder" };
        var ignored = Web("https://not-selected.invalid/open") with { Title = "2 Not selected" };
        foreach (bool stillOpen in new[] { false, true })
        {
            int reads = 0;
            // Both the initial list and the final freshness check use synthetic candidates, never this PC's real windows.
            dock.ReadOpenWindows = () => Task.FromResult<IReadOnlyList<LauncherItem>>(
                ++reads == 1 || stillOpen ? [folder, ignored] : [ignored]);
            var saved = File.ReadAllBytes(store.FilePath);
            ChooseDockMenu(dock, "QuickLauncherImportWindows");
            var manager = Manager(dock, "QuickLauncherWindowCandidate-0");
            Check(Find<RadioButton>(manager, "QuickLauncherImportGroup").IsChecked == true,
                "The redesigned chooser initially offers one group for the selected windows.");
            Find<ToggleButton>(manager, "QuickLauncherWindowCandidate-0").IsChecked = true;
            Find<ToggleButton>(manager, "QuickLauncherWindowCandidate-1").IsChecked = false;
            var submit = Find<ButtonBase>(manager, "QuickLauncherImportSubmit");
            Until(() => submit.IsEnabled);
            Check(reads == 1 && saved.SequenceEqual(File.ReadAllBytes(store.FilePath)), "Opening and choosing from the picker does not register anything.");
            Click(submit);
            Until(() => reads >= 2);
            if (stillOpen)
            {
                Until(() => store.Read().Groups.Any(g => g.Items.Any(i => i.Target == folder.Target)));
                Check(store.Read().Groups.All(g => g.Items.All(i => i.Target != ignored.Target)), "Only confirmed, still-open candidates are saved.");
            }
            else Check(saved.SequenceEqual(File.ReadAllBytes(store.FilePath)), "An item closed while choosing is not written to the dock.");
            CloseManager(dock);
        }
        var pair = new[] { Web("https://separate-one.invalid/"), Web("https://separate-two.invalid/") };
        dock.ReadOpenWindows = () => Task.FromResult<IReadOnlyList<LauncherItem>>(pair);
        var previous = store.Read();
        ChooseDockMenu(dock, "QuickLauncherImportWindows");
        var picker = Manager(dock, "QuickLauncherWindowCandidate-0");
        Find<RadioButton>(picker, "QuickLauncherImportSeparate").IsChecked = true;
        for (int n = 0; n < pair.Length; n++) Find<ToggleButton>(picker, "QuickLauncherWindowCandidate-" + n).IsChecked = true;
        Click(Find<ButtonBase>(picker, "QuickLauncherImportSubmit"));
        Until(() => store.Read().Revision > previous.Revision);
        var current = store.Read();
        Check(current.Revision == previous.Revision + 1 && current.Groups.Count == previous.Groups.Count + 2 &&
            current.Groups.TakeLast(2).Select(item => item.Items.Single().Target).SequenceEqual(pair.Select(item => item.Target)),
            "Choosing separate slots saves the two selected windows in order in one edit.");
        CloseManager(dock);
    }
}
