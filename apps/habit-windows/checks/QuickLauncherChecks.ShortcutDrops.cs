using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using ProPig.Habits;
using Ole = System.Runtime.InteropServices.ComTypes;

internal static partial class QuickLauncherChecks
{
    // Ask Windows for the same native IDataObject as a file-system drag. No clipboard or desktop input.
    [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem
    {
        void BindToHandler(nint context, in Guid handler, in Guid iid, [MarshalAs(UnmanagedType.Interface)] out Ole.IDataObject data);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    private static extern void SHCreateItemFromParsingName(string path, nint context, in Guid iid, out IShellItem item);

    private static void CheckShortcutDrops(string root)
    {
        var exe = Path.Combine(root, "chrome_proxy.exe");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "ProPig.WidgetChecks.exe"), exe);
        var webApp = Path.Combine(root, "Web App.lnk");
        var browser = Path.Combine(root, "Browser.lnk");
        var art = Path.Combine(root, "Desktop.ico");
        const string id = "--app-id=abcdefghijklmnopabcdefghijklmnop";
        const string source = "--source-shortcut-location=desktop";
        using (var stream = File.Create(art)) System.Drawing.SystemIcons.Information.Save(stream);
        SaveLink(webApp, exe, "--profile-directory=\"Profile 1\" " + id, art);
        SaveLink(browser, exe, source);
        var original = File.ReadAllBytes(webApp);
        var app = GeuttunDeckDropTargets.FromPath(webApp);
        var item = QuickLauncherStore.FromEntry(new(true, webApp));
        Check(app.Action == "app" && app.Target == webApp && item.Target == webApp &&
            GeuttunDeckLauncher.CanUseTarget("app", webApp) && GeuttunDeckLauncher.CanUseTarget("app", browser),
            "The two registration paths must retain the shortcut, not flatten web apps into their browser.");
        var target = QuickLauncherRunner.Resolve(item)!;
        Check(target.StartInfo() is { UseShellExecute: false, FileName: var file, ArgumentList: ["--profile-directory=Profile 1", id] } &&
            file == exe && QuickLauncherRunner.Resolve(QuickLauncherStore.FromEntry(new(true, browser)))!.StartInfo().ArgumentList is [source],
            "Dispatch the original approved arguments as individual values to the verified executable.");
        Check(app.Image != null && app.Image == GeuttunDeckArtwork.Import(art, legacyFormats:true) &&
            Complete(QuickLauncherIcons.LoadAsync(item)) is { IsFrozen:true }, "Use the local shortcut artwork on both surfaces.");

        var invalid = Path.Combine(root, "Invalid.lnk");
        foreach (var args in new[] { "--unused", "--profile-directory=../Default " + id, "--profile-directory=Default " + id + " " + id,
            "--app-id=not-valid", id + " --extra", source + " --extra", "--source-shortcut-location=other" })
        {
            SaveLink(invalid, exe, args);
            Reject(() => GeuttunDeckDropTargets.FromPath(invalid));
            Reject(() => QuickLauncherStore.FromEntry(new(true, invalid)));
            Check(WindowsLaunchTarget.Resolve(invalid)?.IsQuickLauncherTarget() != true, "Generic resolution must not grant launcher permission.");
            Check(!GeuttunDeckLauncher.CanUseTarget("app", invalid), "Unsupported arguments must also fail at launch.");
        }
        SaveLink(invalid, Path.Combine(Environment.SystemDirectory, "cmd.exe"), source);
        Reject(() => QuickLauncherStore.FromEntry(new(true, invalid)));
        Reject(() => GeuttunDeckDropTargets.FromPath(invalid));
        SaveLink(invalid, Path.Combine(AppContext.BaseDirectory, "ProPig.WidgetChecks.exe"), id);
        Reject(() => GeuttunDeckDropTargets.FromPath(invalid));
        SaveLink(invalid, exe, source, @"\\unavailable.invalid\never-read\icon.ico");
        Check(WindowsLaunchTarget.ResolveDeckPath(invalid) is { ShortcutIcon: null }, "Ignore remote icon paths.");
        Console.WriteLine("PASS desktop shortcuts: browser profile, web app identity, local ICO, exact launch options and rejected unsafe variants.");

        SHCreateItemFromParsingName(webApp, 0, typeof(IShellItem).GUID, out var shell);
        try
        {
            shell.BindToHandler(0, new Guid("B8C0BD9F-ED24-455C-83E6-D5390C4FE8C4"), typeof(Ole.IDataObject).GUID, out var native);
            try
            {
                var payload = new DataObject(native);
                Check(GeuttunDeckDropData.Capture(payload) is [{ IsPath:true, Value:var path }] && path == webApp,
                    "Windows FileDrop must retain the .lnk path.");
                CheckShortcutXL(root, payload, webApp, browser);
                foreach (var layout in DockLayouts) CheckShortcutLauncher(root, layout, payload, webApp, browser, GeuttunDeckArtwork.Preview(app.Image)!);
            }
            finally { Marshal.ReleaseComObject(native); }
        }
        finally { Marshal.ReleaseComObject(shell); }
        Check(File.ReadAllBytes(webApp).SequenceEqual(original), "The original file must never be moved or edited.");
        var guard = new QuickLauncherStore(root, "shortcut-dispatch");
        var saved = guard.AddAt(0, 7, null, [item]);
        var requests = new List<ProcessStartInfo>();
        LauncherRunResult Run() => Complete(QuickLauncherRunner.RunAsync(guard, saved, saved.Groups.Single().Id,
            null, () => true, requests.Add, _ => throw new InvalidOperationException()));
        Check(Run().Requested == 1 && requests.Single().ArgumentList is ["--profile-directory=Profile 1", id],
            "A registered app keeps its exact profile and app id on launch.");
        SaveLink(webApp, exe, "--unexpected");
        Check(Run().Failed == 1 && requests.Count == 1 && !GeuttunDeckLauncher.CanUseTarget("app", webApp),
            "Recheck the shortcut at dispatch, including after edits to the .lnk file.");
        Console.WriteLine("PASS shortcut source intact, isolated dispatch, no execution on drop and changed-link rejection.");
    }

    private static void CheckShortcutXL(string root, IDataObject payload, string app, string browser)
    {
        var store = new GeuttunDeckStore(root, "desktop-xl", GeuttunDeckKind.XL);
        var page = store.AddPage("Desktop");
        store.SetGrid(store.ActiveProfile(page), new(10,5));
        var neighbor = new GeuttunDeckKey("그뚠 런처", "widget", "quick-launcher", "#244533", "clock");
        store.SetKey(page.ActivePageId, 34, neighbor);
        var view = new GeuttunDeckView(store, () => true, _ => throw new Exception("Unexpected panel."),
            new GeuttunDeckLauncher(start:_ => throw new Exception("Unexpected launch.")));
        var host = new Window { Width=760, Height=460, ShowInTaskbar=false, Content=view };
        Button Slot(int i) => (Button)((UniformGrid)view.FindName("Keys")).Children[i];
        GeuttunDeckKey? Read(int i) => store.Read().Pages.Single(p => p.Id==page.ActivePageId).Keys.GetValueOrDefault(i);
        try
        {
            host.Show();
            Until(() => Slot(49).IsVisible);
            var destination = Slot(42);
            Check(Drag(destination, payload, DragDrop.PreviewDragOverEvent) == DragDropEffects.Link &&
                AutomationProperties.GetItemStatus(destination) == "43번 등록", "XL highlights the actual high-numbered cell.");
            Pump();
            Check(((TextBlock)destination.Template.FindName("DropMark",destination)).Text=="43번 등록", "Visible XL preview matches the key.");
            GeuttunDeckEditorFlowChecks.Capture(view,"xl-shortcut-hover.png");
            Drag(destination, payload, DragDrop.PreviewDragLeaveEvent);
            Check(Read(42)==null && GeuttunDeckView.GetDropCaption(destination)==null, "Leaving a key makes no edit.");
            Check(Slot(34).Focus(), "Focus a different, occupied key before dropping the shortcut.");
            Drag(destination, payload, DragDrop.PreviewDropEvent);
            Until(() => Read(42)?.Target==app);
            Check(Read(41)==null && Read(43)==null, "Single drop lands only on key 43.");
            var registered = Read(42);
            Check(!((TextBlock)view.FindName("Feedback")).Text.Contains("확인 중") && !view.IsEditing &&
                Slot(42).IsKeyboardFocused && GeuttunDeckInspectorChecks.SendKey(Slot(42), Key.Delete),
                "Delete is available on the focused shortcut after a normal-mode drop.");
            var reopened = new GeuttunDeckStore(root, "desktop-xl", GeuttunDeckKind.XL).Read();
            Check(!reopened.Pages.Single(p => p.Id == page.ActivePageId).Keys.ContainsKey(42) &&
                AutomationProperties.GetName(Slot(42)).Contains("빈 자리") && Read(34) == neighbor,
                "Clearing a dropped shortcut removes its face and persists only the intended key.");
            Click((Button)view.FindName("UndoNotice"));
            Check(Read(42) == registered && Read(34) == neighbor, "Undo restores the exact shortcut including its artwork.");
            Console.WriteLine("PASS XL shortcut: focused Delete, saved empty cell, intact neighbour and undo with artwork.");
            Drag(Slot(33), Explorer(browser,app), DragDrop.PreviewDropEvent);
            Until(() => Read(35)?.Target==app);
            Check(Read(33)?.Target==browser && Read(34)==neighbor && Read(42)?.Target==app,
                "Multi-drop starts at key 34 and skips occupied key 35.");
            Pump();
            GeuttunDeckEditorFlowChecks.Capture(view,"xl-shortcut-saved.png");
            var more = Explorer(browser);
            Check(Drag(Slot(42),more,DragDrop.PreviewDragOverEvent)==DragDropEffects.Link &&
                AutomationProperties.GetItemStatus(Slot(42))=="43번 교체", "Show replacement before touching a populated XL slot.");
            Drag(Slot(42),more,DragDrop.PreviewDropEvent);
            Until(()=>Read(42)?.Target==browser);
            Click((Button)view.FindName("UndoNotice"));
            Until(()=>Read(42)?.Target==app);
            Check(Read(34)==neighbor, "Undo is scoped to the single replaced shortcut.");
            Click((Button)view.FindName("Edit"));
            Click(Slot(34));
            Check(GeuttunDeckView.GetInspectorSelected(Slot(34)), "Select a different key in the editor.");
            Drag(Slot(20), payload, DragDrop.PreviewDropEvent);
            Until(() => Read(20)?.Target == app);
            Check(GeuttunDeckView.GetInspectorSelected(Slot(20)) && Slot(20).IsKeyboardFocused,
                "After an editor drop, the selection, keyboard and panel must all follow the registered shortcut.");
            Click((Button)view.FindName("InspectorClear"));
            Check(Read(20) == null && Read(34) == neighbor && Read(42) == registered,
                "The panel clears only the newly dropped shortcut even when another key was previously selected.");
            Console.WriteLine("PASS XL shortcut drop: 10x5, exact slot 43, cancel, batch gaps, replacement and undo.");
        }
        finally { host.Close(); Pump(); }
    }

    private static void CheckShortcutLauncher(string root, string layout, IDataObject payload, string app, string browser, ImageSource expectedIcon)
    {
        var store = new QuickLauncherStore(root, "desktop-" + layout);
        var data = store.SetButtonCount(0, 10);
        data = store.SetLayout(data.Revision, layout);
        data = store.AddAt(data.Revision, 12, "Keep", [Web(FirstUrl)]);
        var keep = data.Groups.Single().Id;
        using var view = new QuickLauncherView(store, () => true, _ => throw new Exception("Unexpected launch."),
            _ => throw new InvalidOperationException("Unexpected activation."));
        var host = new Window { Width=580, Height=640, ShowInTaskbar=false, WindowStyle=WindowStyle.None,
            AllowsTransparency=true, Background=Brushes.Transparent, Content=view };
        ButtonBase Empty(int n) => Find<ButtonBase>(view,"QuickLauncherEmpty-" + n);
        LauncherItem? Read(int slot) => store.Read().Groups.FirstOrDefault(g=>g.Slot==slot)?.Items.FirstOrDefault();
        const DragDropEffects allowed = DragDropEffects.Copy | DragDropEffects.Link | DragDropEffects.Move;
        try
        {
            host.Show(); Pump();
            view.RevealDockGroup(keep);
            Until(()=>Locate<ButtonBase>(view,"QuickLauncherEmpty-16")?.IsVisible==true);
            var empty = Empty(16);
            if (layout == "square")
            {
                Click(empty);
                var manager = Manager(view, "QuickLauncherInput");
                var draft = Find<TextBox>(manager, "QuickLauncherInput");
                draft.Text = "https://fixture.invalid/draft";
                var cancel = Find<ButtonBase>(manager, "QuickLauncherCancel");
                Check(Hit(cancel, payload, DragDrop.DragOverEvent, .5, allowed) == DragDropEffects.None &&
                    Hit(cancel, payload, DragDrop.DropEvent, .5, allowed) == DragDropEffects.None &&
                    draft.Text == "https://fixture.invalid/draft" && view.ManagerWindow != null &&
                    store.Read().Revision == data.Revision, "Dropping on a form never saves in an unrelated slot or clears the draft.");
                Click(cancel);
                Until(() => view.ManagerWindow == null);
                empty = Empty(16);
            }
            Check(Hit(empty,payload,DragDrop.DragOverEvent,.5,allowed)==DragDropEffects.Link &&
                AutomationProperties.GetItemStatus(empty)=="16번 · 등록", "Match the numbered preview to the exact second-page cell.");
            Pump();
            var overlay = Find<Viewbox>(view,"QuickLauncherDropPosition");
            var area = overlay.TransformToAncestor(view).TransformBounds(new Rect(overlay.RenderSize));
            var center = empty.TranslatePoint(new Point(empty.ActualWidth/2, empty.ActualHeight/2),view);
            Check(!overlay.IsHitTestVisible && area.Width>0 && area.Height>0 && new Rect(view.RenderSize).Contains(area) &&
                TargetButton(view,center)==empty, "The whole preview is visible and the slot owns its rendered center.");
            GeuttunDeckEditorFlowChecks.Capture(PaintedDock(view),"launcher-shortcut-"+layout+".png");
            Hit(empty,payload,DragDrop.DragLeaveEvent,.5,allowed);
            Check(Read(15)==null && Locate<Viewbox>(view,"QuickLauncherDropPosition")==null, "Cancel leaves no edit or preview.");
            Hit(empty,payload,DragDrop.DropEvent,.5,allowed);
            Until(()=>Read(15)?.Target==app);
            Until(() => FromPopup<ButtonBase>("QuickLauncherUndoEdit")?.IsVisible == true);
            Check(Read(10)==null && Read(14)==null && Read(16)==null && Read(12)?.Target==FirstUrl,
                "Do not fill an earlier gap or change a neighbour.");
            Hit(Empty(12), Explorer(browser,app),DragDrop.DropEvent,.5,allowed);
            Until(()=>Read(13)?.Target==app);
            var reloaded = new QuickLauncherStore(root,"desktop-"+layout).Read();
            Check(Read(11)?.Target==browser && Read(12)?.Target==FirstUrl &&
                reloaded.Groups.Select(g=>g.Slot).SequenceEqual([11,12,13,15]), "Batch placement skips occupied slots and survives reopen.");
            if (!SystemParameters.HighContrast)
            {
                Until(() => Descendants(Find<FrameworkElement>(view, "QuickLauncherSlot-16"))
                    .OfType<Image>().Any(i => i.IsVisible && i.Source == expectedIcon));
            }
            GeuttunDeckEditorFlowChecks.Capture(PaintedDock(view),"launcher-shortcut-saved-"+layout+".png");
            var target = Find<ButtonBase>(view, "QuickLauncherRun-" + keep);
            Hit(target,payload,DragDrop.DragOverEvent,.5,allowed);
            Check(AutomationProperties.GetItemStatus(Find<FrameworkElement>(view,"QuickLauncherGroup-"+keep))=="13번 · 그룹 추가",
                "An occupied center announces grouping instead of a new cell.");
            Hit(target,payload,DragDrop.DropEvent,.5,allowed);
            Until(()=>store.Read().Groups.Single(g=>g.Id==keep).Items.Count==2);
            var before = File.ReadAllBytes(store.FilePath);
            Reject(()=>store.AddSeparately(store.Read().Revision,[Web(FirstUrl),Web(SecondUrl)],23));
            Check(before.SequenceEqual(File.ReadAllBytes(store.FilePath)), "Overflow never wraps or partially registers.");
            Console.WriteLine($"PASS launcher {layout} native shortcut drop: numbered preview, exact slot 16, batch gaps, group and restart.");
            CheckLauncherClear(root, layout, view, store, keep);
        }
        finally { host.Close(); Pump(); }
    }

    private static void CheckLauncherClear(string root, string layout, QuickLauncherView view, QuickLauncherStore store, string keep)
    {
        var initial = store.Read();
        var shortcut = initial.Groups.Single(g => g.Slot == 15);
        ButtonBase Action(string id)
        {
            var sheet = Manager(view, id);
            var button = Find<ButtonBase>(sheet, id);
            sheet.UpdateLayout();
            var center = button.TranslatePoint(new Point(button.ActualWidth / 2, button.ActualHeight / 2), sheet);
            Check(button.IsEnabled && TargetButton(sheet, center) == button, "Visible and clickable launcher control " + id);
            return button;
        }
        void Edit(string id)
        {
            view.RevealDockGroup(id);
            Check(PressDock(Find<ButtonBase>(view, "QuickLauncherRun-" + id), Key.F2), "F2 opens the group editor.");
        }
        void Member(string id, int index) => Click(Action($"QuickLauncherMemberRemove-{id}-{index}"));

        Edit(shortcut.Id);
        var sheet = Manager(view, "QuickLauncherSlotLabel");
        Check(Find<TextBlock>(sheet, "QuickLauncherSlotLabel").Text == "16번 칸" &&
            Equals(Action("QuickLauncherRun-" + shortcut.Id).Content, "열기"), "The editor distinguishes a single shortcut and its absolute slot.");
        if (layout == "square") GeuttunDeckEditorFlowChecks.Capture(sheet, "launcher-slot-editor.png");
        Member(shortcut.Id, 0);
        var stale = Action("QuickLauncherClearSlot");
        if (layout == "square") GeuttunDeckEditorFlowChecks.Capture(view.ManagerWindow!, "launcher-clear-slot.png");
        Click(Action("QuickLauncherCancel"));
        Click(stale);
        Check(store.Read().Revision == initial.Revision, "Cancel and an obsolete clear button cannot alter the group.");
        Member(shortcut.Id, 0);
        Click(Action("QuickLauncherClearSlot"));
        Until(() => Locate<ButtonBase>(view, "QuickLauncherEmpty-16")?.IsVisible == true);
        var reopened = new QuickLauncherStore(root, "desktop-" + layout).Read();
        Check(reopened.Revision == initial.Revision + 1 && reopened.Groups.Count == initial.Groups.Count - 1 &&
            reopened.Groups.All(g => g.Slot != 15 && initial.Groups.Any(old => old.Id == g.Id && old.Slot == g.Slot &&
                old.Items.SequenceEqual(g.Items))), "Clearing the slot must preserve the exact locations and contents of every neighbour.");

        Until(() => FromPopup<ButtonBase>("QuickLauncherUndoClear")?.IsVisible == true);
        var undo = FromPopup<ButtonBase>("QuickLauncherUndoClear")!;
        if (layout == "square") GeuttunDeckEditorFlowChecks.Capture((FrameworkElement)PresentationSource.FromVisual(undo)!.RootVisual, "launcher-undo.png");
        Click(undo);
        Until(() => store.Read().Groups.Any(g => g.Id == shortcut.Id && g.Slot == 15 && g.Items.SequenceEqual(shortcut.Items)));
        Check(store.GroupChoices().Any(c => c.Target == initial.ActiveProfileId + "/" + shortcut.Id), "Undo reconnects the same XL group.");
        var afterUndo = store.Read();
        Click(undo);
        Check(store.Read().Revision == afterUndo.Revision, "Undo is single-use.");
        Reject(() => store.RestoreCleared(reopened.Revision, initial.ActiveProfileId, shortcut));
        Reject(() => store.RestoreCleared(afterUndo.Revision, initial.ActiveProfileId, shortcut));
        Check(view.HandleTransferKey(Key.Z, view, repeat: true) && store.Read().Revision == afterUndo.Revision,
            "Holding Ctrl+Z cannot consume an earlier change.");
        Check(view.HandleTransferKey(Key.Z, view), "Undo the previous group addition, not the restored shortcut.");
        var beforeAddition = store.Read();
        Check(beforeAddition.Groups.Single(g => g.Id == shortcut.Id) is { Slot: 15 } intact &&
            intact.Items.SequenceEqual(shortcut.Items) && beforeAddition.Groups.Single(g => g.Id == keep).Items.Count == 1,
            "The next undo must keep the restored shortcut and all its original bindings.");
        Check(view.HandleTransferKey(Key.Y, view) && store.Read().Groups.Single(g => g.Id == keep).Items.Count == 2 &&
            store.Read().Groups.Single(g => g.Id == shortcut.Id).Slot == 15, "Ctrl+Y replays only the group addition.");
        Edit(keep);
        if (layout == "square") GeuttunDeckEditorFlowChecks.Capture(Manager(view, "QuickLauncherSlotLabel"), "launcher-group-editor.png");
        Member(keep, 1);
        var remove = Action("QuickLauncherConfirm");
        Check(Locate<ButtonBase>(view.ManagerWindow!, "QuickLauncherClearSlot") == null, "No group deletion when removing one of several members.");
        Click(remove);
        Check(!view.HandleTransferKey(Key.Y, view), "A new edit clears redo history.");
        Check(store.Read().Groups.Single(g => g.Id == keep).Items is [{ Target: FirstUrl }], "Only the requested member is removed.");
        Member(keep, 0);
        Click(Action("QuickLauncherConfirm"));
        Check(store.Read().Groups.Single(g => g.Id == keep) is { Slot: 12, Items.Count: 0 }, "An empty group can explicitly retain its ID and slot.");
        Click(Action("QuickLauncherClearEmpty-" + keep));
        Click(Action("QuickLauncherConfirm"));
        Until(() => Locate<ButtonBase>(view, "QuickLauncherEmpty-13")?.IsVisible == true);
        Check(store.Read().Groups.All(g => g.Id != keep), "An existing empty group can be cleared from its editor.");
        // A different sheet dismisses the timed notification. The same edit must
        // remain reversible until another write supersedes it.
        Click(Find<ButtonBase>(view, "QuickLauncherEmpty-13"));
        Click(Action("QuickLauncherCancel"));
        Until(() => view.ManagerWindow == null);
        Check(FromPopup<ButtonBase>("QuickLauncherUndoClear")?.IsVisible != true, "Clear notice dismissed.");
        var vacancy = Find<ButtonBase>(view, "QuickLauncherEmpty-13");
        Check(vacancy.Focus() && GeuttunDeckInspectorChecks.SendKey(vacancy, Key.Z, ModifierKeys.Control) &&
            store.Read().Groups.Single(g => g.Id == keep) is { Slot: 12, Items.Count: 0 }, "Ctrl+Z restores even an intentionally empty group.");
        if (layout == "square")
        {
            ChooseDockMenu(view, "QuickLauncherManage");
            var manager = Manager(view, "QuickLauncherMenu-" + keep);
            ChooseMenu(manager, "QuickLauncherMenu-" + keep, "QuickLauncherClearGroup-" + keep);
            Click(Action("QuickLauncherConfirm"));
            Until(() => view.ManagerWindow == null && FromPopup<ButtonBase>("QuickLauncherUndoClear")?.IsVisible == true);
            Click(FromPopup<ButtonBase>("QuickLauncherUndoClear")!);
            Check(store.Read().Groups.Single(g => g.Id == keep) is { Slot: 12, Items.Count: 0 },
                "Clearing through the management list offers the same undo as the slot editor.");
        }
        Console.WriteLine($"PASS launcher {layout}: clear shortcut, cancel, stale guard, remove member, retain and clear empty group, undo.");
    }
}
