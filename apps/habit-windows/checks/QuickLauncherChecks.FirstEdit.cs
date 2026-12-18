using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ProPig.Habits;

internal static partial class QuickLauncherChecks
{
    private static void CheckFirstEdit(string root)
    {
        var store = new QuickLauncherStore(root, "first-edit");
        var seed = store.Add(0, null, "자료실", [Web(FirstUrl), Web(SecondUrl)]);
        var group = seed.Groups.Single();
        var host = new Window { Width = 440, Height = 460, ShowInTaskbar = false };
        using var dock = new QuickLauncherView(store, () => host.IsVisible,
            _ => throw new InvalidOperationException("No external launch."), _ => throw new InvalidOperationException(),
            readClipboard: () => null, writeClipboard: _ => throw new InvalidOperationException("No clipboard."));
        dock.ConfigureDock(dock.SetDockFolded, () => { }, () => { }, () => { }, () => { }, _ => { });
        host.Content = dock;
        var keyId = "QuickLauncherRun-" + group.Id;
        var nameId = "QuickLauncherGroupName-" + group.Id;
        Window Open()
        {
            Check(GeuttunDeckInspectorChecks.SendKey(Find<Button>(dock, keyId), Key.F2), "Show shortcut details.");
            return Manager(dock, nameId);
        }
        byte[] External(string title)
        {
            var path = store.FilePath;
            var data = JsonNode.Parse(File.ReadAllBytes(path))!;
            data["Profiles"]![0]!["Groups"]![0]!["Name"] = title;
            var timestamp = File.GetLastWriteTimeUtc(path);
            File.WriteAllText(path + ".replacement", data.ToJsonString());
            File.SetLastWriteTimeUtc(path + ".replacement", timestamp);
            File.Move(path + ".replacement", path, true);
            return File.ReadAllBytes(path);
        }
        try
        {
            host.Show();
            Pump();
            var sheet = Open();
            var field = Find<TextBox>(sheet, nameId);
            field.Text = "새 이름";
            Pump();
            var save = Find<Button>(sheet, "QuickLauncherGroupNameSave-" + group.Id);
            var length = new FileInfo(store.FilePath).Length;
            var other = External("문서함");
            Check(length == other.Length, "Same length replacement fixture.");
            try
            {
                store.SelectProfile(seed.Revision, seed.ActiveProfileId, expected: seed.SourceProof);
                throw new Exception("A stale profile target should be rejected.");
            }
            catch (QuickLauncherStore.HistoryConflict) { }
            Click(save);
            Pump();
            Check(File.ReadAllBytes(store.FilePath).SequenceEqual(other) &&
                !dock.HandleTransferKey(Key.Z, dock), "A first edit must not overwrite a same-revision replacement.");
            Click(save);
            Pump();
            Check(File.ReadAllBytes(store.FilePath).SequenceEqual(other), "Detached form can no longer save.");
            CloseManager(dock);
            Console.WriteLine("PASS first edit rejects a same-revision external replacement and its stale save button.");

            sheet = Open();
            Check(Find<TextBox>(sheet, nameId).Text == "문서함", "The refreshed name is visible.");
            string row = "QuickLauncherItemEdit-" + group.Id + "-1";
            Click(Find<Button>(sheet, row));
            Pump();
            var item = Web("https://example.org/papers") with { Title = "연구 자료" };
            Find<TextBox>(sheet, "QuickLauncherItemName").Text = item.Title;
            Find<TextBox>(sheet, "QuickLauncherItemTarget").Text = item.Target;
            Click(Find<Button>(sheet, "QuickLauncherSubmit"));
            LauncherItem Current() => store.Read().Groups.Single().Items[1];
            Until(() => Current() == item);
            Button History(bool redo)
            {
                var id = redo ? "QuickLauncherSheetRedo" : "QuickLauncherSheetUndo";
                var action = Find<Button>(Manager(dock, id), id);
                Pump();
                var center = action.TranslatePoint(new Point(action.ActualWidth / 2, action.ActualHeight / 2), sheet);
                Check(action.ActualHeight >= 44 && action.ActualWidth >= 44 && sheet.InputHitTest(center) is DependencyObject hit &&
                    (hit == action || action.IsAncestorOf(hit)), "Inline history is reachable on a touch display.");
                return action;
            }
            var undo = History(false);
            GeuttunDeckEditorFlowChecks.Capture(sheet, "launcher-member-history.png");
            Click(undo);
            Pump();
            Check(Current() == group.Items[1], "Undo the name and address without leaving the editor.");
            var redo = History(true);
            Click(undo);
            Check(Current() == group.Items[1], "Late presses from the previous footer do nothing.");
            var draft = Find<TextBox>(sheet, nameId);
            draft.Text = "저장 전";
            Pump();
            Click(redo);
            Check(Drag(Find<Button>(sheet, row), Browser(), DragDrop.DragOverEvent) == DragDropEffects.None &&
                Drag(Find<Button>(sheet, row), Browser(), DragDrop.DropEvent) == DragDropEffects.None &&
                !dock.HandleTransferKey(Key.V, sheet), "A pending group rename blocks drops and paste into other buttons.");
            Check(!redo.IsVisible && !dock.HandleTransferKey(Key.Y, sheet) &&
                Current() == group.Items[1] && draft.Text == "저장 전", "A pending rename owns its draft.");
            Check(GeuttunDeckInspectorChecks.SendKey(draft, Key.Escape) && sheet.IsVisible && draft.Text == "문서함",
                "Escape cancels the pending rename before closing its parent.");
            Pump();
            draft.Text = "한 번 더";
            Pump();
            var cancel = Find<Button>(sheet, "QuickLauncherGroupNameCancel-" + group.Id);
            Click(cancel);
            Pump();
            Check(!cancel.IsVisible && draft.Text == "문서함" && sheet.IsVisible, "Touch cancels a pending rename.");
            Click(History(true));
            Check(Current() == item, "Redo in place.");
            CloseManager(dock);
            Check(dock.HandleTransferKey(Key.Z, dock) && Current() == group.Items[1], "Undo a member title and address.");
            Check(dock.HandleTransferKey(Key.Y, dock) && Current() == item, "Redo a member title and address.");
            Check(store.Read().Revision == seed.Revision + 5, "One revision for each user edit, undo and redo.");
            Console.WriteLine("PASS member name and target share one undo and redo step, with 44 DIP buttons and draft protection.");

            dock.OpenConfiguration();
            var settings = Manager(dock, "QuickLauncherProfileUndo");
            settings.SizeToContent = SizeToContent.Manual;
            settings.Height = 272;
            var list = Find<ScrollViewer>(settings, "QuickLauncherScroll");
            list.ScrollToBottom();
            Pump();
            var settingsUndo = Find<Button>(settings, "QuickLauncherProfileUndo");
            var settingsPoint = settingsUndo.TranslatePoint(new Point(settingsUndo.ActualWidth / 2, settingsUndo.ActualHeight / 2), settings);
            Check(list.VerticalOffset > 0 && settingsPoint.Y < list.TranslatePoint(new Point(), settings).Y &&
                settings.InputHitTest(settingsPoint) is DependencyObject historyHit &&
                (historyHit == settingsUndo || settingsUndo.IsAncestorOf(historyHit)), "Settings keep history reachable after scrolling.");
            Click(settingsUndo);
            Pump();
            Check(Current() == group.Items[1], "Pinned settings undo remains wired.");
            Click(Find<Button>(Manager(dock, "QuickLauncherProfileRedo"), "QuickLauncherProfileRedo"));
            Pump();
            Check(Current() == item, "Pinned settings redo remains wired.");
            CloseManager(dock);
            Console.WriteLine("PASS the settings header stays interactive on a 272-DIP display.");

            dock.FitDockToScreen(new Size(1850, 510), touch: true);
            Pump();
            sheet = Open();
            var targets = new[] { "QuickLauncherSheetClose", "QuickLauncherMenu-" + group.Id, nameId, "QuickLauncherCopyButton",
                "QuickLauncherMoveButton", "QuickLauncherGroupWorkspace-" + group.Id, "QuickLauncherGroupConnect-" + group.Id,
                row, "QuickLauncherMemberRemove-" + group.Id + "-1",
                "QuickLauncherMemberRun-" + group.Id + "-1", keyId, "QuickLauncherGroupAppend-" + group.Id, "QuickLauncherSplit-" + group.Id };
            void TouchTargets()
            {
                foreach (var id in targets)
                {
                    var control = Find<FrameworkElement>(sheet, id);
                    var bounds = control.TransformToAncestor(sheet).TransformBounds(new Rect(control.RenderSize));
                    var center = new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2);
                    Check(bounds.Width >= 44 && bounds.Height >= 44 && sheet.InputHitTest(center) is DependencyObject node &&
                        (node == control || control.IsAncestorOf(node)), $"Touch editor {id} measured {bounds.Size}.");
                }
            }
            Pump();
            TouchTargets();
            GeuttunDeckEditorFlowChecks.Capture(sheet, "launcher-member-touch.png");
            dock.FitDockToScreen(new Size(1850, 510), touch: false);
            Pump();
            Check(sheet.ActualWidth < 340, "Restore compact dimensions while open.");
            dock.FitDockToScreen(new Size(1850, 510), touch: true);
            Pump();
            TouchTargets();
            sheet.SizeToContent = SizeToContent.Manual;
            sheet.Height = 272;
            var bottom = Find<Button>(sheet, "QuickLauncherSplit-" + group.Id);
            bottom.BringIntoView();
            Pump();
            var point = bottom.TranslatePoint(new Point(bottom.ActualWidth / 2, bottom.ActualHeight / 2), sheet);
            Check(sheet.InputHitTest(point) is DependencyObject last && (last == bottom || bottom.IsAncestorOf(last)),
                "A short display can pan to the final command.");
            var pinnedName = Find<TextBox>(sheet, nameId);
            var editPoint = pinnedName.TranslatePoint(new Point(pinnedName.ActualWidth / 2, pinnedName.ActualHeight / 2), sheet);
            var scroller = Find<ScrollViewer>(sheet, "QuickLauncherScroll");
            var close = Find<Button>(sheet, "QuickLauncherSheetClose");
            var top = scroller.TranslatePoint(new Point(), sheet).Y;
            var closeBottom = close.TranslatePoint(new Point(0, close.ActualHeight), sheet).Y;
            Check(scroller.VerticalOffset > 0 && closeBottom <= top && editPoint.Y >= 0 && editPoint.Y < top &&
                sheet.InputHitTest(editPoint) is DependencyObject nameHit && (nameHit == pinnedName || pinnedName.IsAncestorOf(nameHit)),
                "Pinned title and close action must not overlap scrolled controls.");
            scroller.ScrollToBottom();
            Pump();
            GeuttunDeckEditorFlowChecks.Capture(sheet, "launcher-member-short.png");
            sheet.SizeToContent = SizeToContent.Height;
            Find<ScrollViewer>(sheet, "QuickLauncherScroll").ScrollToTop();
            Pump();
            Console.WriteLine("PASS thirteen touch targets, resize while open, and the last action on a 272-DIP sheet.");
            Find<TextBox>(sheet, nameId).Text = "다시 편집";
            var time = File.GetLastWriteTimeUtc(store.FilePath);
            var data = JsonNode.Parse(File.ReadAllBytes(store.FilePath))!;
            data["Profiles"]![0]!["Groups"]![0]!["Name"] = "보관함";
            var inplace = data.ToJsonString();
            File.WriteAllText(store.FilePath, inplace);
            File.SetLastWriteTimeUtc(store.FilePath, time);
            Click(Find<Button>(sheet, "QuickLauncherGroupNameSave-" + group.Id));
            Pump();
            Check(File.ReadAllText(store.FilePath) == inplace && store.Read().Groups.Single().Name == "보관함",
                "In-place change keeps the same timestamp and file ID but still blocks a stale rename.");
            CloseManager(dock);
            Console.WriteLine("PASS same-file, same-revision, same-timestamp change blocks stale input.");

            var latest = store.Read();
            var members = latest.Groups.Single().Items;
            store.SaveWorkspace(latest.Revision, group.Id, null, "집중 모드", [.. members],
                new(LauncherWorkspace.Here, "★", [null, null], 0, null, false));
            dock.RefreshWorkspaceProfile();
            Pump();
            sheet = Open();
            var menu = Find<Button>(sheet, "QuickLauncherMenu-" + group.Id).ContextMenu!;
            Check(Locate<Button>(sheet, "QuickLauncherSplit-" + group.Id) == null &&
                !menu.Items.OfType<MenuItem>().Any(i => i.Header?.ToString()?.Contains("창 배치") == true ||
                    i.Header?.ToString()?.Contains("작업 환경") == true), "No unusable split or duplicate workspace action.");
            Console.WriteLine("PASS linked workspaces hide split and have one layout editor.");
        }
        finally { host.Close(); }
    }
}
