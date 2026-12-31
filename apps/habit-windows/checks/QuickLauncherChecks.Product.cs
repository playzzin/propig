using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using ProPig.Habits;
using Batch = ProPig.Habits.QuickLauncherStore.BatchAction;

internal static partial class QuickLauncherChecks
{
    internal static bool TryProduct(string[] args)
    {
        if (args is ["--launcher-ux"])
        {
            DesktopLayerChecks.RunOnFixtureDesktop("--launcher-freshness-child", 90_000);
            DesktopLayerChecks.RunOnFixtureDesktop("--launcher-ux-child", 240_000);
        }
        else if (args is ["--launcher-freshness"]) DesktopLayerChecks.RunOnFixtureDesktop("--launcher-freshness-child", 90_000);
        else if (args is ["--launcher-freshness-child"]) Native(CheckFirstEdit);
        else if (args is ["--launcher-ux-child"]) DesktopLayerChecks.RunSta(() => LauncherUx(false));
        else if (args is ["--launcher-touch"]) DesktopLayerChecks.RunOnFixtureDesktop("--launcher-touch-child", 160_000);
        else if (args is ["--launcher-touch-child"]) DesktopLayerChecks.RunSta(() => LauncherUx(true));
        else return false;
        return true;
    }

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern nint NotifyFixture(nint window, int message, nint mode, nint data);

    private static void LauncherUx(bool touchOnly)
    {
        Check(DesktopLayerChecks.OnFixtureDesktop(), "Use the isolated display for all launcher checks.");
        HabitApp.EnablePerMonitorDpi();
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        app.Resources.MergedDictionaries.Add(new ResourceDictionary
            { Source = new Uri("pack://application:,,,/ProPig.Habits;component/HabitTheme.xaml") });
        _ = new WidgetThemeResources(app);
        var temp = Directory.CreateTempSubdirectory("geuttun-launcher-ux-");
        var host = new Window { Width = 448, Height = 508, ShowInTaskbar = false };
        try
        {
            if (touchOnly)
            {
                CheckPlacementSheet(temp.FullName);
                CheckTouchLauncher(temp.FullName);
                return;
            }
            CheckPageReturn(temp.FullName);
            CheckCrossWindowHistory(temp.FullName);
            CheckLinkedRemoval(temp.FullName);
            CheckTransactions(temp.FullName);
            CheckInterruptedGroup(temp.FullName);
            var store = new QuickLauncherStore(temp.FullName, "launcher-choices");
            var doc = store.Read();
            for (int i = 0; i < 8; i++)
                doc = store.Add(doc.Revision, null, $"바로가기 {i + 1}", [Web($"https://example.org/item/{i}")]);
            var original = doc.Groups.ToArray();
            var calls = new ConcurrentQueue<string>();
            using var dock = new QuickLauncherView(store, () => host.IsVisible, item => calls.Enqueue(item.FileName),
                _ => throw new InvalidOperationException("Unexpected OS activation."), readClipboard: () => null,
                writeClipboard: _ => throw new InvalidOperationException("No clipboard."));
            dock.ConfigureDock(dock.SetDockFolded, () => { }, () => { }, () => { }, () => { }, _ => { });
            host.Content = dock;
            host.Show();
            Pump();

            Check(GeuttunDeckInspectorChecks.SendKey(host, Key.PageDown), "Page Down before a first click or Tab.");
            Pump();
            Check(Keyboard.FocusedElement == Find<ButtonBase>(dock, "QuickLauncherRun-" + original[4].Id) &&
                GeuttunDeckInspectorChecks.SendKey((UIElement)Keyboard.FocusedElement, Key.PageUp),
                "Enter the next page and return using the focused shortcut.");
            Pump();
            Check(Locate<ButtonBase>(dock, "QuickLauncherRun-" + original[0].Id) is { IsVisible: true } && calls.IsEmpty,
                "First navigation must not run a shortcut.");
            Console.WriteLine("PASS launcher Page Down on initial window focus, Page Up on the key, no double dispatch.");

            var shortcut = Find<Button>(dock, "QuickLauncherRun-" + original[0].Id);
            Check(GeuttunDeckInspectorChecks.SendKey(shortcut, Key.F1), "F1 on a shortcut should explain the dock.");
            var guide = Manager(dock, "LauncherGuideSettings");
            GeuttunDeckEditorFlowChecks.Capture(guide, "launcher-guide.png");
            Click(Find<ButtonBase>(guide, "LauncherGuideSettings"));
            Check(Manager(dock, "QuickLauncherShowNames") == guide, "Open button settings from the guide in one sheet.");
            CloseManager(dock);
            Check(GeuttunDeckInspectorChecks.SendKey(host, Key.OemComma, ModifierKeys.Control),
                "Ctrl+comma on the launcher window must open settings.");
            _ = Manager(dock, "QuickLauncherShowNames");
            CloseManager(dock);
            Check(store.Read().Revision == doc.Revision && calls.IsEmpty, "Help must not write settings or run a shortcut.");
            Console.WriteLine("PASS launcher F1 and Ctrl+comma work on initial focus and a shortcut without activation.");

            ButtonBase Control(string id) => Find<ButtonBase>(Manager(dock, id), id);
            void Use(string id)
            {
                var action = Control(id);
                Check(action.IsEnabled, "Expected active control " + id);
                Click(action);
                Pump();
            }
            void Capture(string name) => GeuttunDeckEditorFlowChecks.Capture(dock.ManagerWindow!, "launcher-" + name + ".png");
            void OpenBatch()
            {
                ChooseDockMenu(dock, "QuickLauncherManage");
                Use("QuickLauncherSelectBatch");
                Check(!Control("LauncherBatchMove").IsEnabled, "A blank selection cannot be applied.");
                Use("LauncherBatchPick-" + original[1].Id);
                Use("LauncherBatchPick-" + original[3].Id);
            }
            OpenBatch();
            Capture("batch");
            Use("LauncherBatchMove");
            Check(!Control("LauncherBatchApply").IsEnabled && !Control("LauncherBatchStart-2").IsEnabled &&
                  !Control("LauncherBatchStart-23").IsEnabled, "Cannot overwrite, split or commit a missing destination.");
            Use("LauncherBatchStart-9");
            Capture("batch-destination");
            var stale = Control("LauncherBatchApply");
            Use("LauncherBatchApply");
            Until(() => dock.ManagerWindow == null);
            Click(stale);
            var moved = store.Read();
            Check(moved.Revision == doc.Revision + 1 && moved.Groups.Single(g => g.Id == original[1].Id).Slot == 9 &&
                moved.Groups.Single(g => g.Id == original[3].Id).Slot == 10 &&
                moved.Groups.Single(g => g.Id == original[2].Id).Slot == 2, "Stable identities and single-use confirmation.");
            var movedId = "QuickLauncherRun-" + original[1].Id;
            host.Activate();
            Find<ButtonBase>(dock, movedId).Focus();
            Pump();
            void KeyboardHistory(Key key)
            {
                Check(Keyboard.FocusedElement is ButtonBase active && active == Find<ButtonBase>(dock, movedId) &&
                    GeuttunDeckInspectorChecks.SendKey(active, key, ModifierKeys.Control),
                    "Consecutive keyboard undo/redo must follow the same shortcut without pressing Tab.");
                Pump();
            }
            KeyboardHistory(Key.Z);
            Check(store.Read().Groups.Select(g => g.Id).SequenceEqual(original.Select(g => g.Id)), "All original positions on undo.");
            KeyboardHistory(Key.Y);
            Check(store.Read().Groups.Single(g => g.Id == original[1].Id).Slot == 9, "Immediate Ctrl+Y restores the move.");
            KeyboardHistory(Key.Z);
            var redo = FromPopup<ButtonBase>("QuickLauncherRedoEdit");
            Check(redo is { IsVisible: true }, "Redo is discoverable from the notification.");
            Click(redo!);
            Pump();
            Check(store.Read().Groups.Any(g => g.Slot == 10), "Redo on the dock.");
            dock.OpenConfiguration();
            Capture("history");
            Check(Control("QuickLauncherProfileUndo").IsEnabled && !Control("QuickLauncherProfileRedo").IsEnabled, "Shared history controls.");
            Use("QuickLauncherProfileUndo");
            Use("QuickLauncherProfileRedo");
            Use("QuickLauncherProfileUndo");
            Use("QuickLauncherNext");
            Check(Find<TextBlock>(dock.ManagerWindow!, "QuickLauncherPageNumber").Text == "2 / 2", "Settings and dock page follow each other.");
            Use("QuickLauncherPrevious");
            CloseManager(dock);
            OpenBatch();
            Use("LauncherBatchCopy");
            Use("LauncherBatchStart-12");
            Use("LauncherBatchApply");
            Until(() => dock.ManagerWindow == null);
            var copy = store.Read();
            Check(copy.Groups.Count == 10 && copy.Groups.Any(g => g.Slot == 12 && g.Items.SequenceEqual(original[1].Items) &&
                g.Id != original[1].Id) && !dock.HandleTransferKey(Key.Y, dock), "Copy creates new identities and resets redo.");
            OpenBatch();
            Use("LauncherBatchClear");
            Capture("batch-clear");
            Use("LauncherBatchBack");
            Check(store.Read().Revision == copy.Revision, "Going back must not delete anything.");
            Use("LauncherBatchClear");
            using (BackupHistoryChecks.Block(store.FilePath))
            {
                Use("LauncherBatchApply");
                var reason = Find<TextBlock>(dock.ManagerWindow!, "QuickLauncherStatus");
                Check(store.Read().Revision == copy.Revision && reason.IsVisible &&
                    reason.Text == "삭제 직전 백업을 만들지 못해 변경을 중단했어요. 저장 공간과 폴더 권한을 확인하세요.",
                    "A clear without its backup must keep the buttons and say why: " + reason.Text);
                Capture("batch-clear-blocked");
            }
            Use("LauncherBatchApply");
            Until(() => dock.ManagerWindow == null);
            Check(store.Read().Groups.Count == 8 && dock.HandleTransferKey(Key.Z, dock) && store.Read().Groups.Count == 10,
                "Clear is explicit and undo restores every item.");
            Check(dock.HandleTransferKey(Key.Z, dock) && store.Read().Groups.Count == 8, "Undo creates the original profile.");
            Console.WriteLine("PASS launcher batch move, copy, back, clear, stale confirmation, multi-step undo, redo and page selection.");

            dock.OpenConfiguration();
            for (int i = 0; i < 24; i++) Use("QuickLauncherConfigLayout-" + (i % 2 == 0 ? "square" : "vertical"));
            Check(!dock.HandleTransferKey(Key.Z, new TextBox()), "Text editor owns its native undo.");
            CloseManager(dock);
            for (int i = 0; i < 20; i++)
                Check(dock.HandleTransferKey(Key.Z, dock), "Must support twenty independent history steps.");
            Check(!dock.HandleTransferKey(Key.Z, dock), "History must be bounded.");
            for (int i = 0; i < 20; i++)
                Check(dock.HandleTransferKey(Key.Y, dock), "Redo every retained step.");
            Check(!dock.HandleTransferKey(Key.Y, dock), "There are no additional changes.");
            Console.WriteLine("PASS launcher 20-step undo/redo limit, text focus and keyboard repeat protection.");
            var path = store.FilePath;
            var swapped = JsonNode.Parse(File.ReadAllBytes(path))!;
            swapped["Profiles"]![0]!["Name"] = "다른 편집기에서 바꿈";
            File.WriteAllText(path + ".fixture", swapped.ToJsonString());
            File.Move(path + ".fixture", path, true);
            byte[] external = File.ReadAllBytes(path);
            Check(dock.HandleTransferKey(Key.Z, dock) && !dock.HandleTransferKey(Key.Z, dock) &&
                File.ReadAllBytes(path).SequenceEqual(external), "A same-revision replacement invalidates undo without overwriting it.");
            dock.OpenConfiguration();
            Check(Find<TextBlock>(Manager(dock, "QuickLauncherActiveSummary"), "QuickLauncherActiveSummary")
                .Text.Contains("다른 편집기에서 바꿈"), "Reload identity after a same-revision replacement.");
            CloseManager(dock);
            Console.WriteLine("PASS launcher rejects a same-revision external replacement and refreshes the visible profile.");

            var handle = new WindowInteropHelper(host).Handle;
            for (int i = 0; i < 20; i++)
            {
                var target = original[i % 4];
                string id = "QuickLauncherRun-" + target.Id;
                ButtonBase Run() => Find<ButtonBase>(dock, id);
                var before = Run();
                NotifyFixture(handle, 0x0218, 4, 0);
                Click(before);
                Pump();
                Click(Run());
                NotifyFixture(handle, 0x0218, i % 2 == 0 ? 7 : 18, 0);
                NotifyFixture(handle, 0x0219, 7, 0);
                NotifyFixture(handle, 0x007e, 32, (720 << 16) | 2560);
                Click(before);
                Pump();
                var fresh = Run();
                Click(before);
                Pump();
                Check(calls.IsEmpty && !ReferenceEquals(before, fresh), "Discard detached, suspended and stale dock targets.");
                Click(fresh);
                Until(() => !calls.IsEmpty && fresh.IsEnabled);
                Check(calls.TryDequeue(out var address) && address == target.Items.Single().Target && calls.IsEmpty,
                    "Only the newly rendered target may run.");
            }
            Check(File.ReadAllBytes(path).SequenceEqual(external), "Device messages never rewrite the profile.");
            Console.WriteLine("PASS launcher 20 suspend/resume, USB and 2560x720 display cycles, stale inputs blocked, 20 fresh targets acknowledged.");
            CheckLockedDraft(dock, store, original[0].Id);
        }
        finally { host.Close(); app.Shutdown(); temp.Delete(true); }
    }

    private static void CheckPageReturn(string root)
    {
        const string scope = "page-return";
        var store = new QuickLauncherStore(root, scope);
        var doc = store.Read();
        var first = doc.ActiveProfileId;
        LauncherState Fill(LauncherState current)
        {
            for (int i = 0; i < 10; i++)
                current = store.Add(current.Revision, null, $"버튼 {i + 1}", [Web($"https://example.org/page/{i}")]);
            return current;
        }
        doc = Fill(doc);
        var older = doc;
        var profilePath = store.FilePath;
        var appearance = QuickLauncherStore.AppearancePathFor(root, scope);
        store.SaveAppearance(new(ShowNames: true));
        var extra = JsonNode.Parse(File.ReadAllText(appearance))!.AsObject();
        extra["NextTheme"] = 7;
        File.WriteAllText(appearance, extra.ToJsonString());
        void Open(int expected, params Key[] keys)
        {
            var before = File.ReadAllBytes(profilePath);
            var host = new Window { Width = 390, Height = 640, ShowInTaskbar = false };
            var fresh = new QuickLauncherStore(root, scope);
            using var dock = new QuickLauncherView(fresh, () => host.IsVisible,
                _ => throw new InvalidOperationException("Paging invoked a shortcut."),
                _ => throw new InvalidOperationException("Paging activated an app."));
            dock.ConfigureDock(dock.SetDockFolded, () => { }, () => { }, () => { }, () => { }, _ => { });
            try
            {
                host.Content = dock;
                host.Show(); host.Activate(); Pump();
                string wanted = "QuickLauncherRun-" + fresh.Read().Groups[expected].Id;
                Check(Locate<ButtonBase>(dock, wanted) is { IsVisible: true }, $"Expected saved launcher slot {expected + 1}.");
                foreach (var action in keys)
                {
                    Check(GeuttunDeckInspectorChecks.SendKey(host, action), "Manual launcher page switch.");
                    Pump();
                }
            }
            finally { host.Close(); Pump(); }
            Check(File.ReadAllBytes(profilePath).SequenceEqual(before), "Reading and paging do not change profile bytes.");
        }
        Open(0, Key.PageDown);
        Open(4);
        doc = Fill(store.AddProfile(doc.Revision, "프로젝트"));
        var second = doc.ActiveProfileId;
        Open(0, Key.PageDown, Key.PageDown);
        doc = store.SelectProfile(doc.Revision, first);
        Open(4);
        doc = store.SetButtonCount(doc.Revision, 3);
        Open(4, Key.PageUp);
        Open(0);
        doc = store.SelectProfile(doc.Revision, second);
        Open(8);
        Check(store.ReadAppearance().ShowNames && JsonNode.Parse(File.ReadAllText(appearance))!["NextTheme"]!.GetValue<int>() == 7,
            "Appearance and unknown fields survive page changes.");
        var intact = File.ReadAllBytes(appearance);
        using (File.Open(appearance, FileMode.Open, FileAccess.Read, FileShare.Read))
            Open(8, Key.PageUp);
        Check(File.ReadAllBytes(appearance).SequenceEqual(intact), "Locked preferences remain untouched.");
        Open(8);
        store.SavePageStart(older, 4);
        var remembered = new Dictionary<string, int>();
        store.ReadAppearance(remembered);
        Check(remembered.GetValueOrDefault(second) == 8 && remembered.GetValueOrDefault(first) == 4,
            "Paging in an older window must not erase a newer profile's position.");
        var full = JsonNode.Parse(File.ReadAllText(appearance))!.AsObject();
        var positions = new JsonObject { [second] = 8 };
        while (positions.Count < QuickLauncherStore.MaxProfiles) positions[Guid.NewGuid().ToString("N")] = 2;
        full["PageStarts"] = positions;
        File.WriteAllText(appearance, full.ToJsonString());
        doc = store.SelectProfile(doc.Revision, first);
        store.SavePageStart(doc, 6);
        remembered.Clear();
        store.ReadAppearance(remembered);
        Check(remembered.Count == 2 && remembered[second] == 8 && remembered[first] == 6,
            "Reclaim inactive positions only when the preferences are full.");
        Console.WriteLine("PASS launcher remembers a manually selected page by profile across reopen and row changes, preserving locked and unknown settings.");
    }

    private static void CheckLockedDraft(QuickLauncherView dock, QuickLauncherStore store, string id)
    {
        var before = File.ReadAllBytes(store.FilePath);
        var revision = store.Read().Revision;
        const string draft = "회의 문서와 메모";
        Check(GeuttunDeckInspectorChecks.SendKey(Find<Button>(dock, "QuickLauncherRun-" + id), Key.F2),
            "Open group details on F2.");
        string fieldId = "QuickLauncherGroupName-" + id;
        var manager = Manager(dock, fieldId);
        var name = Find<TextBox>(manager, fieldId);
        var save = Find<Button>(manager, "QuickLauncherGroupNameSave-" + id);
        name.Text = draft;
        Pump();
        using (File.Open(store.FilePath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Click(save);
            Pump();
            Check(name.IsVisible && name.Text == draft && Locate<TextBox>(manager, fieldId) == name && save.IsEnabled,
                "A locked profile must keep the typed name and retry button in the same editor.");
            var message = Find<TextBlock>(manager, "QuickLauncherStatus").Text;
            Check(message.Contains("다시 저장") && !message.Contains(store.FilePath),
                "Actionable retry notice without the Windows path.");
            GeuttunDeckEditorFlowChecks.Capture((FrameworkElement)manager.Content, "launcher-draft-retry.png");
        }
        Check(File.ReadAllBytes(store.FilePath).SequenceEqual(before), "Failed save modified a locked profile.");
        Click(save);
        Pump();
        var saved = store.Read();
        Check(saved.Revision == revision + 1 && saved.Groups.Single(g => g.Id == id).Name == draft,
            "Retry the same name exactly once after releasing a locked launcher profile.");
        CloseManager(dock);
        Console.WriteLine("PASS locked launcher profile keeps the draft, original bytes and one-click retry.");
    }

    private static void CheckInterruptedGroup(string root)
    {
        var store = new QuickLauncherStore(root, "interrupt");
        var saved = store.Add(store.Read().Revision, null, "여러 앱", [Web(FirstUrl), Web(SecondUrl)]);
        var id = "QuickLauncherRun-" + saved.Groups.Single().Id;
        var calls = new ConcurrentQueue<string>();
        using var gate = new ManualResetEventSlim();
        var host = new Window { Width = 400, Height = 480, ShowInTaskbar = false };
        using var dock = new QuickLauncherView(store, () => host.IsVisible, request =>
        {
            calls.Enqueue(request.FileName);
            if (calls.Count == 1 && !gate.Wait(TimeSpan.FromSeconds(20)))
                throw new InvalidOperationException("Timed out waiting for the simulated device switch.");
        }, _ => throw new InvalidOperationException("Unexpected package activation."));
        try
        {
            dock.ConfigureDock(dock.SetDockFolded, () => { }, () => { }, () => { }, () => { }, _ => { });
            host.Content = dock;
            host.Show();
            Pump();
            var hwnd = new WindowInteropHelper(host).Handle;
            var key = Find<Button>(dock, id);
            var size = key.RenderSize;
            key.Focus();
            GeuttunDeckInspectorChecks.SendKey(key, Key.Space);
            Pump();
            var art = (Grid)key.Content;
            bool motion = GeuttunDeckBrandFace.MotionAllowed(SystemParameters.HighContrast, SystemParameters.ClientAreaAnimation);
            bool Matches(double target) => motion
                ? art.RenderTransform is ScaleTransform scale &&
                    (double)scale.GetAnimationBaseValue(ScaleTransform.ScaleXProperty) == target &&
                    (double)scale.GetAnimationBaseValue(ScaleTransform.ScaleYProperty) == target
                : art.RenderTransform.Value.IsIdentity;
            Check(key.IsPressed && key.RenderSize == size && key.RenderTransform.Value.IsIdentity && Matches(.96) &&
                key.InputHitTest(new Point(size.Width/2, size.Height/2)) != null && calls.IsEmpty,
                "Pressed artwork must not shrink the target or launch before release.");
            var up = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(key), Environment.TickCount, Key.Space)
                { RoutedEvent = Keyboard.PreviewKeyUpEvent, Source = key };
            key.RaiseEvent(up);
            if (!up.Handled) { up.RoutedEvent = Keyboard.KeyUpEvent; key.RaiseEvent(up); }
            Until(() => calls.Count == 1);
            Check(!key.IsPressed && key.RenderSize == size && Matches(1), "Restore launcher artwork on release.");
            Console.WriteLine("PASS launcher Space press and release keep the button bounds and dispatch exactly once.");
            NotifyFixture(hwnd, 0x0218, 4, 0);
            NotifyFixture(hwnd, 0x0218, 7, 0);
            NotifyFixture(hwnd, 0x0219, 7, 0);
            NotifyFixture(hwnd, 0x007e, 32, (720 << 16) | 2560);
            Pump();
            gate.Set();
            Until(() => Locate<ButtonBase>(dock, id)?.IsEnabled == true);
            Check(calls.SequenceEqual([FirstUrl]), "Never resume an old group launch after a device switch.");
            Console.WriteLine("PASS launcher device switch cancels remaining items in an in-flight group.");
        }
        finally { gate.Set(); host.Close(); }
    }

    private static void CheckCrossWindowHistory(string root)
    {
        var store = new QuickLauncherStore(root, "linked-history");
        var deck = store.LinkedDeck;
        var (newButton, empty) = store.RecordEdit(() => store.Add(0, null, "문서", [Web(FirstUrl)]), null);
        var before = newButton.SourceProof!;
        var id = newButton.Groups.Single().Id;
        var page = deck.LinkPages().First(p => p.Vacant.Length != 0);
        int slot = page.Vacant[0];
        store.LinkToDeck(newButton.Revision, newButton.ActiveProfileId, id, page, slot, false);
        void RejectLinked(Action edit)
        {
            var launcherBytes = File.ReadAllBytes(store.FilePath);
            var deckBytes = File.ReadAllBytes(deck.FilePath);
            try { edit(); throw new Exception("Replaying launcher history orphaned a new deck link."); }
            catch (InvalidOperationException error) when (error.Message.Contains("연결")) { }
            Check(launcherBytes.SequenceEqual(File.ReadAllBytes(store.FilePath)) &&
                deckBytes.SequenceEqual(File.ReadAllBytes(deck.FilePath)), "A rejected history action changed a file.");
        }
        RejectLinked(() => store.ReplayEdit(before, empty!));
        deck.SetKey(page.Page, slot, null);
        var (undone, redo) = store.ReplayEdit(before, empty!);
        Check(undone.Groups.Count == 0, "Undo after intentionally unlinking the key.");
        var (restored, _) = store.ReplayEdit(undone.SourceProof!, redo);
        Check(restored.Groups.Single().Id == id, "Redo restores the same launcher address.");

        var (newProfile, original) = store.RecordEdit(() => store.AddProfile(restored.Revision, "작업실"), null);
        var current = newProfile.SourceProof!;
        var active = deck.ActiveProfile(deck.Read());
        deck.SetLauncherProfile(active, newProfile.ActiveProfileId);
        RejectLinked(() => store.ReplayEdit(current, original!));
        deck.SetLauncherProfile(active, null);
        var single = store.ReplayEdit(current, original!).State;
        Check(single.Profiles.Count == 1, "Undo after unlinking a paired profile.");
        var (without, withButton) = store.RecordEdit(() => store.Remove(single.Revision, id), null);
        var (back, clearAgain) = store.ReplayEdit(without.SourceProof!, withButton!);
        var proof = back.SourceProof!;
        store.LinkToDeck(back.Revision, back.ActiveProfileId, id, page, slot, false);
        RejectLinked(() => store.ReplayEdit(proof, clearAgain));
        deck.SetKey(page.Page, slot, null);
        deck.SetKey(page.Page, slot, new("다른 키", "web", FirstUrl, "#23584F", "grid"));
        Check(store.ReplayEdit(proof, clearAgain).State.Groups.Count == 0, "Unrelated changes must not block redo.");
        Console.WriteLine("PASS launcher undo and redo preserve newly linked deck buttons and paired profiles, unrelated edits stay independent.");
    }

    private static void CheckLinkedRemoval(string root)
    {
        var store = new QuickLauncherStore(root, "linked-removal");
        var deck = store.LinkedDeck;
        var state = store.AddProfile(0, "자료");
        string profile = state.ActiveProfileId;
        state = store.Add(state.Revision, null, "문서", [Web(FirstUrl)]);
        string source = state.Groups.Single().Id;
        state = store.Add(state.Revision, null, "참고", [Web("https://example.org/reference")]);
        string target = state.Groups.Last().Id;
        var page = deck.LinkPages().First(p => p.Vacant.Length != 0);
        int slot = page.Vacant[0];
        string address = profile + "/" + source;
        void RejectChange(Action edit, string location)
        {
            var launcherBytes = File.ReadAllBytes(store.FilePath);
            var deckBytes = File.ReadAllBytes(deck.FilePath);
            try { edit(); throw new Exception("Editing the launcher orphaned a deck link."); }
            catch (InvalidOperationException e) when (e.Message.Contains("연결") && e.Message.Contains(location)) { }
            Check(launcherBytes.SequenceEqual(File.ReadAllBytes(store.FilePath)) &&
                  deckBytes.SequenceEqual(File.ReadAllBytes(deck.FilePath)), "Both saved profiles must be unchanged.");
        }
        store.LinkToDeck(state.Revision, profile, source, page, slot, false);
        string number = $"{slot + 1}번";
        RejectChange(() => store.Merge(state.Revision, source, target), number);
        RejectChange(() => store.RemoveProfile(state.Revision, profile), number);
        Check(store.Merge(state.Revision, source, source).Revision == state.Revision, "Self-merge stays a no-op.");
        deck.SetKey(page.Page, slot, new("연결", "launcher-group", address, "#23584F", "grid",
            Hold: new("web", FirstUrl)));
        deck.AddProfile("다른 프로필");
        var detail = deck.LauncherLinkNotice(removingProfile: profile);
        Check(detail?.Contains(page.Name) == true && detail.Contains(page.ProfileName), "Show the inactive profile and page.");
        RejectChange(() => store.Merge(state.Revision, source, target), number);
        state = store.SelectProfile(state.Revision, QuickLauncherStore.DefaultProfileId);
        RejectChange(() => store.RemoveProfile(state.Revision, profile), number);
        deck.SelectProfile(page.Profile);
        deck.SetKey(page.Page, slot, null);
        deck.SetLauncherProfile(page.Profile, profile);
        RejectChange(() => store.RemoveProfile(state.Revision, profile), "같이 바꿀 런처 프로필");
        deck.SetLauncherProfile(page.Profile, null);
        state = store.SelectProfile(state.Revision, profile);
        state = store.Merge(state.Revision, source, target);
        Check(state.Groups.Single().Id == target && state.Groups.Single().Items.Count == 2, "Explicitly unlinked group can merge.");
        state = store.RemoveProfile(state.Revision, profile);
        Check(state.Profiles.Count == 1 && store.Read().ActiveProfileId == QuickLauncherStore.DefaultProfileId,
            "Only an unlinked, explicitly confirmed profile is removed.");
        Console.WriteLine("PASS merge and profile deletion preserve both files for active and inactive deck keys and paired profiles; unlink then retry.");
    }

    private static void CheckTransactions(string root)
    {
        var store = new QuickLauncherStore(root, "batch-transaction");
        var doc = store.Read();
        for (int i = 0; i < 4; i++) doc = store.Add(doc.Revision, null, "키 " + (i + 1), [Web($"https://example.org/key/{i}")]);
        var ids = doc.Groups.Take(2).Select(g => g.Id).ToHashSet();
        var source = doc.ActiveProfileId;
        string fingerprint = string.Join(",", doc.Groups.Select(g => g.Slot + ":" + g.Id));
        string Key(LauncherState state) => string.Join(",", state.Groups.Select(g => g.Slot + ":" + g.Id));
        var originalBytes = File.ReadAllBytes(store.FilePath);
        Reject(() => store.Batch(doc.Revision, source, ids, Batch.Copy, 23));
        Reject(() => store.Batch(doc.Revision - 1, source, ids, Batch.Move, 4));
        Reject(() => store.Batch(doc.Revision, source, new HashSet<string> { ids.First(), "missing" }, Batch.Clear));
        Check(originalBytes.SequenceEqual(File.ReadAllBytes(store.FilePath)), "No partial write on any failed batch.");
        var key = new GeuttunDeckKey("연결", "launcher-group", source + "/" + ids.First(), "#25413D", "arrow");
        var deck = store.LinkedDeck;
        deck.SetKey(deck.Read().ActivePageId, 15, key);
        Reject(() => store.Batch(doc.Revision, source, ids, Batch.Clear));
        Check(originalBytes.SequenceEqual(File.ReadAllBytes(store.FilePath)), "Block a destructive batch on a linked launcher group.");
        for (int i = 0; i < 100; i++)
        {
            var (next, before) = store.RecordEdit(() => store.Batch(doc.Revision, source, ids, Batch.Move, 6), null);
            Check(next.Groups.Count(g => ids.Contains(g.Id) && g.Slot is 6 or 7) == 2, "Position after move.");
            var (undo, inverse) = store.ReplayEdit(next.SourceProof!, before!);
            Check(Key(undo) == fingerprint, "Undo all moved records.");
            var (redo, revert) = store.ReplayEdit(undo.SourceProof!, inverse);
            Check(Key(redo) == Key(next), "Redo preserves key ids.");
            doc = store.ReplayEdit(redo.SourceProof!, revert).State;
            Check(Key(new QuickLauncherStore(root, "batch-transaction").Read()) == fingerprint, "Reopen after save and restore.");
        }
        var target = store.AddProfile(doc.Revision, "두 번째");
        doc = store.SelectProfile(target.Revision, source);
        var copied = store.Batch(doc.Revision, source, ids, Batch.Copy, 1, target.ActiveProfileId);
        Check(copied.ActiveProfileId == target.ActiveProfileId && copied.Groups.Count == 2 &&
            copied.Groups.All(g => !ids.Contains(g.Id)) && Key(store.Destination(copied.Revision, source)) == fingerprint,
            "Copy to another profile keeps the original linked buttons intact.");
        Console.WriteLine("PASS launcher 100 atomic batch edit/undo/redo/restore/reopen cycles, full destination, stale version and linked-key protection.");
    }
}
