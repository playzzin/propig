using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using ProPig.Habits;

internal static partial class QuickLauncherChecks
{
    private static void CheckPlacementSheet(string root)
    {
        var store = new QuickLauncherStore(root, "placement-sheet");
        var data = store.Read();
        void Fill(int n)
        {
            for (int i = 0; i < n; i++)
                data = store.Add(data.Revision, null, $"도구 {i+1}", [Web($"https://example.org/tools/{i}")]);
        }
        Fill(24);
        var full = data.ActiveProfileId;
        var items = data.Groups.ToArray();
        data = store.AddProfile(data.Revision, "한 칸 남음");
        var one = data.ActiveProfileId;
        Fill(23);
        data = store.AddProfile(data.Revision, "비어 있음");
        var empty = data.ActiveProfileId;
        store.SelectProfile(data.Revision, full);
        var before = File.ReadAllBytes(store.FilePath);
        var host = new Window { Width = 374, Height = 370, ShowInTaskbar = false };
        // In the branch with deck transfer support, choosing Copy also
        // publishes a clipboard ticket before showing the destination grid.
        IDataObject? clipboard = null;
        bool locked = false;
        using var dock = new QuickLauncherView(store, () => host.IsVisible, _ => throw new InvalidOperationException(),
            _ => throw new InvalidOperationException(), readClipboard: () => clipboard,
            writeClipboard: value => clipboard = locked ? throw new IOException("Busy test clipboard.") : value);
        dock.ConfigureDock(dock.SetDockFolded, () => { }, () => { }, () => { }, () => { }, _ => { });
        host.Content = dock;
        Button ButtonFor(string id) => Find<Button>(dock.ManagerWindow!, id);
        void Press(string id)
        {
            var action = ButtonFor(id);
            Check(action.IsEnabled, "Unavailable: " + id);
            Click(action);
            Pump();
        }
        void Hit(string id)
        {
            var target = ButtonFor(id);
            var sheet = dock.ManagerWindow!;
            var box = target.TransformToAncestor(sheet).TransformBounds(new Rect(target.RenderSize));
            var element = sheet.InputHitTest(new Point(box.X + box.Width / 2, box.Y + box.Height / 2)) as DependencyObject;
            Check(box.Width >= 44 && box.Height >= 44 && element != null && (element == target || target.IsAncestorOf(element)),
                $"Touch placement {id} at {box} in {sheet.RenderSize}.");
        }
        void VerifySlots(string prefix)
        {
            for (int i = 0; i < 24; i++)
            {
                var id = prefix + i;
                var button = ButtonFor(id);
                Check(button.ActualHeight >= 44 && button.ActualWidth >= 44, $"Slot {id} is only {button.RenderSize}.");
                if (button.IsEnabled)
                {
                    button.BringIntoView();
                    Pump();
                    Hit(id);
                }
            }
        }
        try
        {
            host.Show();
            Pump();
            ChooseDockMenu(dock, "QuickLauncherManage");
            var sheet = Manager(dock, "QuickLauncherSelectBatch");
            Press("QuickLauncherSelectBatch");
            sheet.SizeToContent = SizeToContent.Manual;
            sheet.Height = 334;
            Pump();
            var list = Find<ScrollViewer>(sheet, "QuickLauncherScroll");
            Check(list.ScrollableHeight > 0, "Exercise the last row on a short display.");
            Press("LauncherBatchPick-" + items[0].Id);
            list.ScrollToEnd();
            Pump();
            GeuttunDeckEditorFlowChecks.Capture((FrameworkElement)sheet.Content, "launcher-batch-last.png");
            Hit("LauncherBatchPick-" + items[23].Id);
            Press("LauncherBatchPick-" + items[23].Id);
            Hit("LauncherBatchCopy");
            Hit("LauncherBatchMove");
            Hit("LauncherBatchAll");
            Press("LauncherBatchCopy");
            string Hint() => Find<TextBlock>(sheet, "LauncherBatchPreview").Text;
            Check(Hint().Contains("다른 프로필") && !ButtonFor("LauncherBatchApply").IsEnabled,
                "A full profile needs a different destination, not fewer items.");
            GeuttunDeckEditorFlowChecks.Capture((FrameworkElement)sheet.Content, "launcher-batch-full.png");
            Press("LauncherBatchProfile-" + one);
            Check(Hint().Contains("1개") && !ButtonFor("LauncherBatchApply").IsEnabled,
                "Show remaining space before committing the batch.");
            Press("LauncherBatchProfile-" + empty);
            VerifySlots("LauncherBatchStart-");
            Press("LauncherBatchStart-22");
            Check(Hint().Contains("23, 24"), "Last batch target preview.");
            Hit("LauncherBatchApply");
            Hit("LauncherBatchBack");
            Press("LauncherBatchBack");
            Check(Find<TextBlock>(sheet, "LauncherBatchCount").Text.Contains("2개 선택"), "Lost the selection when going back.");
            CloseManager(dock);
            Button CurrentKey() => Find<Button>(dock, "QuickLauncherRun-" + items[0].Id);
            Check(GeuttunDeckInspectorChecks.SendKey(CurrentKey(), Key.F2), "Open a single shortcut.");
            sheet = Manager(dock, "QuickLauncherCopyButton");
            Press("QuickLauncherCopyButton");
            Press("QuickLauncherDestination-" + empty);
            Check(!Find<TextBlock>(sheet, "QuickLauncherStatus").IsVisible, "Don't repeat a copy hint in the placement picker.");
            VerifySlots("QuickLauncherPlace-");
            Hit("QuickLauncherCancel");
            GeuttunDeckEditorFlowChecks.Capture((FrameworkElement)sheet.Content, "launcher-place.png");
            CloseManager(dock);
            if (clipboard != null)
            {
                locked = true;
                Check(GeuttunDeckInspectorChecks.SendKey(CurrentKey(), Key.F2), "Reopen the same shortcut.");
                sheet = Manager(dock, "QuickLauncherCopyButton");
                Press("QuickLauncherCopyButton");
                Press("QuickLauncherDestination-" + empty);
                var warning = Find<TextBlock>(sheet, "QuickLauncherStatus");
                Check(warning.IsVisible && warning.Text.Contains("클립보드") && ButtonFor("QuickLauncherPlace-0").IsEnabled,
                    "Keep a real clipboard error and manual placement available.");
                CloseManager(dock);
                Console.WriteLine("PASS blocked in-memory clipboard preserves warning and manual target selection.");
            }
            Check(before.SequenceEqual(File.ReadAllBytes(store.FilePath)), "Browsing destinations changed stored shortcuts.");
            Console.WriteLine("PASS launcher batch tools stay available at the last item, full/one/empty profile guidance and 2 x 24 touch targets.");
        }
        finally { host.Close(); }
    }

    private static void TouchSheet(QuickLauncherView dock, Window sheet)
    {
        var area = Find<ScrollViewer>(sheet, "QuickLauncherScroll");
        Check(area.PanningMode == PanningMode.VerticalOnly, "The launcher sheet is touch scrollable.");
        foreach (var scale in new[] { 25, 100, 130, 400, 100 })
        {
            dock.ApplyPresentation(new() { ScalePercent = scale });
            Pump();
            var more = Find<Button>(sheet, "QuickLauncherSlotsMore");
            Rect hit = more.TransformToAncestor(sheet).TransformBounds(new Rect(more.RenderSize));
            Check(hit.Height >= (scale == 130 ? 44 : 34) && hit.Right <= sheet.ActualWidth &&
                sheet.ActualWidth <= sheet.MaxWidth + 1 && sheet.ActualHeight <= sheet.MaxHeight + 1,
                $"Settings at {scale}%, target {hit}, sheet {sheet.RenderSize}.");
            if (scale == 130)
            {
                area.ScrollToEnd();
                Pump();
                GeuttunDeckEditorFlowChecks.Capture((FrameworkElement)sheet.Content, "launcher-touch-settings.png");
                ToggleButton SectionHeader(string id)
                {
                    var section = Find<Expander>(sheet, id);
                    var header = (ToggleButton)section.Template.FindName("HeaderSite", section);
                    var rect = header.TransformToAncestor(sheet).TransformBounds(new Rect(header.RenderSize));
                    Check(rect.Height >= 44 && rect.Width >= 180 && AutomationProperties.GetName(header) == (string)section.Header,
                        $"Settings header {id} must have a readable label and a full-width touch target, got {rect}.");
                    return header;
                }
                SwitchTab(sheet, "Connections");
                area.ScrollToEnd();
                Pump();
                var dial = SectionHeader("QuickLauncherKnob");
                var center = dial.TransformToAncestor(sheet).Transform(new Point(dial.ActualWidth / 2, dial.ActualHeight / 2));
                Check(sheet.InputHitTest(center) is DependencyObject part && (part == dial || dial.IsAncestorOf(part)) &&
                    dial.Focus() && PressDock(dial, Key.Enter), "The whole knob header must accept input.");
                var open = SectionHeader("QuickLauncherKnob");
                Check(open.IsChecked == true && open.IsKeyboardFocused && PressDock(open, Key.Enter),
                    "Enter opens the section and returns focus to the new header.");
                var closed = SectionHeader("QuickLauncherKnob");
                Check(closed.IsChecked == false && closed.IsKeyboardFocused,
                    "Closing the section must retain keyboard focus.");
                SwitchTab(sheet, "Profiles");
                area.ScrollToEnd();
                Pump();
                GeuttunDeckEditorFlowChecks.Capture((FrameworkElement)sheet.Content, "launcher-touch-profiles.png");
                foreach (string id in new[] { "QuickLauncherProfileEarlier", "QuickLauncherProfileLater", "QuickLauncherProfileEdit" })
                {
                    var button = Find<Button>(sheet, id);
                    var rect = button.TransformToAncestor(sheet).TransformBounds(new Rect(button.RenderSize));
                    Check(rect.Width >= 44 && rect.Height >= 44 && rect.Right <= sheet.ActualWidth,
                        $"Touch profile controls must be large enough for a finger, got {id} at {rect}.");
                }
                foreach (string id in new[] { "QuickLauncherProfileLinks", "QuickLauncherConfigManagement" })
                {
                    var section = SectionHeader(id);
                    section.BringIntoView();
                    Pump();
                    var toggle = UIElementAutomationPeer.CreatePeerForElement(section) as IToggleProvider;
                    Check(toggle != null && section.IsChecked == false, "Expose collapsed profile settings to assistive controls.");
                    toggle!.Toggle();
                    Pump();
                    var current = SectionHeader(id);
                    Check(current.IsChecked == true && current.IsKeyboardFocused && PressDock(current, Key.Enter) &&
                        SectionHeader(id).IsChecked == false, "Profile sections must toggle using automation and keyboard.");
                }
                SwitchTab(sheet, "Buttons");
                area.ScrollToHome();
                Pump();
                Console.WriteLine("PASS three touch section headers, 44 DIP minimum, full label, keyboard focus, activation and collapse.");
            }
            if (scale == 400)
            {
                area.ScrollToEnd();
                Pump();
                Check(area.ViewportHeight > 100 && Math.Abs(area.ScrollableHeight - area.VerticalOffset) < 1.1,
                    "Touch settings can reach the final group at maximum zoom.");
                area.ScrollToHome();
            }
        }
        Console.WriteLine("PASS launcher touch settings, readable at 25%, 44 DIP at 130%, bounded and scrollable at 400%.");
    }

    private static void CheckTouchLauncher(string root)
    {
        CheckMonitorRestore(root);
        CheckTouchNavigation(root);
        CheckFullProfileTouch(root);
        const double zoom = 1.3;
        var store = new QuickLauncherStore(root, "launcher-touch");
        var saved = store.SetButtonCount(0, 12);
        saved = store.AddProfile(saved.Revision, "터치 화면");
        saved = store.SetButtonCount(saved.Revision, 12);
        string[] labels = ["자료실", "업무", "오늘 할 일", "읽을거리", "아이디어", "아주 긴 프로젝트 바로가기",
            "검색", "메모", "이번 주", "메일", "팀 문서", "음악"];
        for (int i = 0; i < labels.Length; i++)
            saved = store.AddAt(saved.Revision, i, labels[i], [Web($"https://example.org/touch/{i}") with
                { Icon = new[] { "folder", "note", "star", "globe" }[i % 4] }]);
        store.SaveAppearance(new LauncherAppearance(ShowNames: true));
        foreach (string layout in DockLayouts)
        {
            saved = store.SetLayout(saved.Revision, layout);
            byte[] original = File.ReadAllBytes(store.FilePath);
            using var dock = new QuickLauncherView(store, () => true, _ => throw new InvalidOperationException("No dispatch."));
            var box = new Viewbox { Child = dock, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
            var window = new Window { Content = box, WindowStyle = WindowStyle.None, Width = 820, Height = 740,
                ShowInTaskbar = false, UseLayoutRounding = false };
            Size extent = Size.Empty;
            dock.ConfigureDock(dock.SetDockFolded, () => { }, () => { }, () => { }, () => { }, _ => { }, extent: (open, _) => extent = open);
            try
            {
                window.Show();
                Pump();
                double smallest = double.MaxValue;
                foreach (double dpi in new[] { 1, 1.25, 1.5, 1.75, 2, 1 })
                {
                    var room = new Size(2560 / dpi, 720 / dpi - 48);
                    var natural = new Size(room.Width / zoom, room.Height / zoom);
                    dock.FitDockToScreen(natural, touch: true);
                    int expected = QuickLauncherArrangement.VisibleCount(saved, natural, touch: true);
                    if (dpi == 2 && layout == "vertical") Check(expected < 12, "Page instead of shrinking twelve touch keys.");
                    if (dpi == 1) Check(expected == 12, "Restore twelve on a larger monitor.");
                    var fit = ProPigWindow.FitLauncherRectangle(new(extent.Width * zoom, extent.Height * zoom), room);
                    box.Width = fit.Width;
                    box.Height = fit.Height;
                    window.UpdateLayout();
                    Pump();
                    Check(fit.Width <= room.Width + .1 && fit.Height <= room.Height + .1, "Launcher exceeds the work area.");
                    if (dpi == 2) GeuttunDeckEditorFlowChecks.Capture(box, "launcher-touch-" + layout + ".png");
                    var badge = Find<Border>(dock, "LauncherSettingsBadge");
                    var strip = QuickLauncherArrangement.IsStrip(layout);
                    foreach (var id in new[] { "QuickLauncherProfileName", "QuickLauncherProfilePrevious", "QuickLauncherProfileNext",
                        "QuickLauncherPagePrevious", "QuickLauncherPageNext" })
                    {
                        if (Locate<Button>(dock, id) is not { IsVisible: true } action) continue;
                        var rect = action.TransformToAncestor(box).TransformBounds(new Rect(action.RenderSize));
                        var point = new Point(rect.X + rect.Width / 2, rect.Y + rect.Height / 2);
                        var threshold = strip ? 43.5 : 34;
                        Check(rect.Width >= threshold && rect.Height >= threshold &&
                            (!action.IsEnabled || box.InputHitTest(point) is DependencyObject target &&
                            (target == action || action.IsAncestorOf(target))), $"{layout} {dpi:P0} {id} navigation target {rect}.");
                    }
                    var character = Find<Button>(dock, QuickLauncherArrangement.IsStrip(layout) ? "QuickLauncherProfileName" : "QuickLauncherMascot");
                    Point settings = badge.TranslatePoint(new Point(badge.ActualWidth/2, badge.ActualHeight/2), box);
                    Check(badge.IsVisible && badge.ActualWidth >= 11 && !badge.IsHitTestVisible &&
                        box.InputHitTest(settings) is DependencyObject element && (element == character || character.IsAncestorOf(element)),
                        layout + " settings indicator must stay visible inside the character's click target.");
                    var all = new HashSet<string>(StringComparer.Ordinal);
                    var pages = QuickLauncherArrangement.PagesFor(saved, expected);
                    for (int page = 0; page < pages; page++)
                    {
                        Button? anchor = null;
                        var centers = new List<Point>();
                        foreach (var group in saved.Groups)
                        {
                            if (Locate<Button>(dock, "QuickLauncherRun-" + group.Id) is not { IsVisible: true } run) continue;
                            anchor ??= run;
                            Check(all.Add(group.Id), "A button cannot appear twice after paging.");
                            var tile = run.TransformToAncestor(box).TransformBounds(new Rect(run.RenderSize));
                            var center = new Point(tile.Left + tile.Width / 2, tile.Top + tile.Height / 2);
                            smallest = Math.Min(smallest, Math.Min(tile.Width, tile.Height));
                            var name = Find<TextBlock>(run, "QuickLauncherName-" + group.Id);
                            var text = name.TransformToAncestor(box).TransformBounds(new Rect(name.RenderSize));
                            if (group.Name.Length <= 6)
                            {
                                var probe = new TextBlock { Text = name.Text, FontSize = name.FontSize,
                                    FontFamily = name.FontFamily, FontWeight = name.FontWeight };
                                probe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                                Check(text.Height >= 9.8 && name.ActualWidth >= probe.DesiredSize.Width - .8,
                                    $"{layout} {dpi:P0}, quick label {group.Name} was truncated at {name.ActualWidth} of {probe.DesiredSize.Width}, displayed height {text.Height}.");
                            }
                            var bounds = tile;
                            bounds.Inflate(.8, .8);
                            Check(name.Text == group.Name && name.IsVisible && text.Height > 0 && bounds.Contains(text) &&
                                AutomationProperties.GetName(run).Contains(group.Name), $"{layout} name outside button {tile}, text {text}.");
                            Check(!centers.Any(c => (c - center).Length < 40) && new Rect(box.RenderSize).Contains(center) &&
                                  box.InputHitTest(center) is DependencyObject hit && (hit == run || run.IsAncestorOf(hit)) &&
                                  tile.Width >= 43.5 && tile.Height >= 43.5, $"{layout} at {dpi:P0}, wrong target or size {tile}.");
                            centers.Add(center);
                        }
                        if (page + 1 < pages)
                        {
                            Check(anchor != null && GeuttunDeckInspectorChecks.SendKey(anchor, Key.PageDown), "Next touch page.");
                            Pump();
                        }
                    }
                    Check(all.Count == saved.Groups.Count, $"{layout} shows all 12 shortcuts over {pages} pages.");
                    dock.RevealDockGroup(saved.Groups[0].Id);
                    Pump();
                }
                Check(original.SequenceEqual(File.ReadAllBytes(store.FilePath)), "No profile write during adaptive pagination.");
                dock.OpenConfiguration();
                var sheet = Manager(dock, "QuickLauncherShowNames");
                if (layout == "vertical") TouchSheet(dock, sheet);
                var names = Find<ToggleButton>(sheet, "QuickLauncherShowNames");
                names.IsChecked = false;
                Pump();
                Check(!new QuickLauncherStore(root, "launcher-touch").ReadAppearance().ShowNames &&
                    Locate<TextBlock>(dock, "QuickLauncherName-" + saved.Groups[0].Id) == null, "Opt-out restores icon-only buttons.");
                Find<ToggleButton>(sheet, "QuickLauncherShowNames").IsChecked = true;
                Pump();
                Check(new QuickLauncherStore(root, "launcher-touch").ReadAppearance().ShowNames &&
                    original.SequenceEqual(File.ReadAllBytes(store.FilePath)), "Show names without editing any shortcuts.");
                CloseManager(dock);
                if (layout == "vertical")
                {
                    var shortScreen = new Size(980, 240);
                    int per = QuickLauncherArrangement.VisibleCount(saved, shortScreen);
                    Check(per >= 2 && per < 6, "Fixture requires at least three pages.");
                    dock.FitDockToScreen(shortScreen);
                    var row = saved.Groups[per];
                    string id = "QuickLauncherRun-" + row.Id;
                    dock.RevealDockGroup(row.Id);
                    Pump();
                    Check(GeuttunDeckInspectorChecks.SendKey(Find<Button>(dock, id), Key.Down, ModifierKeys.Control),
                        "Move one button on the second adaptive page.");
                    Pump();
                    Check(store.Read().Groups[per + 1].Id == row.Id && dock.HandleTransferKey(Key.Z, dock),
                        "Undo an actual adaptive-page edit.");
                    Pump();
                    saved = store.Read();
                    Check(saved.Groups[per].Id == row.Id && Locate<Button>(dock, id)?.IsVisible == true,
                        "Undo must return to the second visible page, not the final page.");
                    Console.WriteLine("PASS launcher undo keeps the original shortcut on the second adaptive page.");
                }
                Console.WriteLine($"PASS launcher touch {layout}, 12/12 names and targets at 100/125/150/175/200% simulated work areas, min={smallest:F1} DIP, no profile rewrite.");
            }
            finally { window.Close(); }
        }
    }

    private static void CheckFullProfileTouch(string root)
    {
        const double zoom = 1.3;
        foreach (var layout in DockLayouts)
        {
            var store = new QuickLauncherStore(root, "full-touch-" + layout);
            var profile = store.AddProfile(0, "두 번째 프로필");
            profile = store.SetLayout(profile.Revision, layout);
            profile = store.SetButtonCount(profile.Revision, 12);
            for (int i = 0; i < QuickLauncherStore.MaxGroups; i++)
                profile = store.AddAt(profile.Revision, i, $"항목 {i + 1}", [Web($"https://example.invalid/command/{i}")]);
            byte[] before = File.ReadAllBytes(store.FilePath);
            using var dock = new QuickLauncherView(store, () => true, _ => throw new InvalidOperationException("No dispatch."));
            var box = new Viewbox { Child = dock, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
            var host = new Window { Content = box, WindowStyle = WindowStyle.None, Width = 820, Height = 740,
                ShowInTaskbar = false, UseLayoutRounding = false };
            Size extent = Size.Empty;
            dock.ConfigureDock(dock.SetDockFolded, () => { }, () => { }, () => { }, () => { }, _ => { }, extent: (open, _) => extent = open);
            string Id(int slot) => "QuickLauncherRun-" + profile.Groups.Single(g => g.Slot == slot).Id;
            void Fit(int height)
            {
                var room = new Size(1280, height);
                dock.FitDockToScreen(new Size(room.Width / zoom, room.Height / zoom), touch: true);
                var fit = ProPigWindow.FitLauncherRectangle(new(extent.Width * zoom, extent.Height * zoom), room);
                box.Width = fit.Width;
                box.Height = fit.Height;
                host.UpdateLayout();
                Pump();
            }
            void CheckTarget(Button control)
            {
                var rect = control.TransformToAncestor(box).TransformBounds(new Rect(control.RenderSize));
                var center = new Point(rect.X + rect.Width / 2, rect.Y + rect.Height / 2);
                Check(rect.Width >= 43.5 && rect.Height >= 43.5 && new Rect(box.RenderSize).Contains(center) &&
                    (!control.IsEnabled || box.InputHitTest(center) is DependencyObject hit &&
                        (control == hit || control.IsAncestorOf(hit))), $"{layout} touch target {AutomationProperties.GetName(control)} at {rect}.");
            }
            try
            {
                host.Show();
                Pump();
                Fit(900);
                Check(GeuttunDeckInspectorChecks.SendKey(Find<Button>(dock, Id(0)), Key.PageDown), "Open the second page.");
                Pump();
                // Repeatedly rounding the anchor down to a whole page can navigate back to the first page.
                foreach (var height in new[] { 528, 432, 336, 312, 274, 256, 312, 432, 900 })
                {
                    Fit(height);
                    Check(Locate<Button>(dock, Id(12))?.IsVisible == true, $"{layout} lost shortcut 13 at {height}.");
                }
                foreach (var height in new[] { 312, 256 })
                {
                    Fit(height);
                    dock.RevealDockGroup(profile.Groups.Single(g => g.Slot == 0).Id);
                    Pump();
                    var strip = QuickLauncherArrangement.IsStrip(layout);
                    int seen = 0;
                    int page = 1;
                    while (true)
                    {
                        var caption = Find<TextBlock>(dock, strip ? "QuickLauncherStripPage" : "QuickLauncherPageLabel");
                        Check(caption.IsVisible && caption.Text.Replace(" ", "").StartsWith($"{page}/", StringComparison.Ordinal),
                            $"{layout} current page number {page} is missing.");
                        foreach (var id in new[] { "QuickLauncherProfileName", "QuickLauncherProfilePrevious", "QuickLauncherProfileNext",
                            "QuickLauncherPagePrevious", "QuickLauncherPageNext", "QuickLauncherMascot" })
                            if (Locate<Button>(dock, id) is { IsVisible: true } control) CheckTarget(control);
                        int first = seen;
                        foreach (var group in profile.Groups.OrderBy(g => g.Slot))
                            if (Locate<Button>(dock, "QuickLauncherRun-" + group.Id) is { IsVisible: true } key)
                            {
                                Check(group.Slot == seen, $"{layout} missing or duplicate slot {seen}.");
                                CheckTarget(key);
                                seen++;
                            }
                        Check(first < seen, "Empty page before the last shortcut.");
                        var next = Find<Button>(dock, "QuickLauncherPageNext");
                        if (!next.IsEnabled)
                        {
                            Check(seen == QuickLauncherStore.MaxGroups && caption.Text.Replace(" ", "").Split('\n')[0] == $"{page}/{page}",
                                $"{layout} lost shortcuts or displayed an incorrect page total.");
                            break;
                        }
                        Check(page < QuickLauncherStore.MaxGroups, "Too many pages.");
                        Click(next);
                        Pump();
                        page++;
                    }
                }
                Check(before.SequenceEqual(File.ReadAllBytes(store.FilePath)), "A work-area change rewrote the user's profile.");
                Console.WriteLine($"PASS full touch {layout}, 24 ordered shortcuts at two heights, visible page count and stable anchor.");
            }
            finally { host.Close(); }
        }
    }

    private static void CheckMonitorRestore(string root)
    {
        // Real monitor origins matter. A queued callback can be running in the
        // system-aware dispatcher's coordinate space, even when the HWND is PMv2.
        var monitors = ProPigWindow.WidgetMonitors();
        Check(monitors.Count > 0, "No monitor for the launcher placement fixture.");
        var store = new QuickLauncherStore(root, "dock-round-trip");
        var state = store.AddProfile(0, "추가 페이지");
        state = store.SetLayout(state.Revision, "square");
        state = store.SetButtonCount(state.Revision, 4);
        for (int i = 0; i < 6; i++)
            state = store.AddAt(state.Revision, i, $"바로가기 {i+1}", [Web(FirstUrl)]);
        var bytes = File.ReadAllBytes(store.FilePath);
        foreach (var screen in monitors)
        {
            using var dock = new QuickLauncherView(store, () => true, _ => throw new InvalidOperationException("Unexpected launch."));
            var win = new ProPigWindow("Launcher monitor placement", 260, 420)
                { ShowInTaskbar = false, ShowActivated = false };
            win.UseLauncherDock(layout: "square", buttonCount: 4, multipleProfiles: true, overflow: true);
            win.UseWidgetFrame();
            dock.ConfigureDock(dock.SetDockFolded, () => { }, () => { }, () => { }, () => { }, _ => { }, extent: win.SetLauncherExtent);
            win.Content = dock;
            var preset = win.LauncherPreset(ProPigWindow.LauncherBaseSize(1.3));
            win.RestoreLauncherZoom(preset.Width, 100, savedHeight: preset.Height);
            var work = screen.Work;
            var position = new Point(work.Left + 80, work.Top + 42);
            var first = WidgetMonitor.Fit(work, new Rect(position, win.LauncherExpandedFor(work.Size)));
            win.PlaceOnWidgetMonitor(screen, first);
            try
            {
                win.Show();
                Pump();
                var expected = WidgetMonitor.Fit(work, new Rect(first.TopLeft, win.LauncherExpandedFor(work.Size)));
                string label = $"{screen.Pixels.Width}x{screen.Pixels.Height} at {screen.Scale:P0}";
                void Verify(string stage)
                {
                    var real = ProPigWindow.WidgetScreenBounds(win);
                    var bounds = win.WidgetBounds;
                    var anchor = win.CaptureMonitorAnchor(bounds);
                    Check(ProPigWindow.GetMonitor(win) == screen.Handle && anchor?.Device == screen.Device &&
                        Math.Abs(VisualTreeHelper.GetDpi(win).DpiScaleX - screen.Scale) < .01 &&
                        Math.Abs(real.X - expected.X * screen.Scale) <= 1.5 &&
                        Math.Abs(real.Y - expected.Y * screen.Scale) <= 1.5 &&
                        Math.Abs(bounds.Width - expected.Width) <= 1.5 && Math.Abs(bounds.Height - expected.Height) <= 1.5 &&
                        Math.Abs(anchor.X!.Value - expected.X + work.X) <= 1.5 &&
                        Math.Abs(anchor.Y!.Value - expected.Y + work.Y) <= 1.5,
                        $"{label} {stage} expected {expected}, measured {bounds} with {real} px.");
                }
                Verify("visible");
                var queued = win.Dispatcher.InvokeAsync(() => Verify("queued save"),
                    System.Windows.Threading.DispatcherPriority.ContextIdle);
                Pump();
                queued.Task.GetAwaiter().GetResult();
                Console.WriteLine($"PASS launcher {label}, overflow restored and queued save retains monitor, scale, size and position.");
            }
            finally { win.Close(); }
        }
        Check(bytes.SequenceEqual(File.ReadAllBytes(store.FilePath)), "A display correction rewrote a shortcut.");
    }

    private static void CheckTouchNavigation(string root)
    {
        foreach (var layout in DockLayouts)
        {
            var store = new QuickLauncherStore(root, "touch-nav-" + layout);
            var state = store.AddProfile(0, "연습");
            state = store.SetLayout(state.Revision, layout);
            state = store.SetButtonCount(state.Revision, 4);
            for (int i = 0; i < 6; i++)
                state = store.AddAt(state.Revision, i, $"테스트 {i + 1}", [Web($"https://example.org/navigation/{i}")]);
            var before = File.ReadAllBytes(store.FilePath);
            using var dock = new QuickLauncherView(store, () => true, _ => throw new InvalidOperationException("No dispatch."));
            var win = new ProPigWindow("Touch navigation", 310, 400, "그뚠 런처") { ShowInTaskbar = false };
            win.UseLauncherDock(layout: layout, buttonCount: 4, multipleProfiles: true, overflow: true);
            win.UseWidgetFrame();
            dock.ConfigureDock(dock.SetDockFolded, () => { }, () => { }, () => { }, () => { }, _ => { }, extent: win.SetLauncherExtent);
            win.Content = dock;
            bool Visible(string id) => Locate<Button>(dock, id)?.IsVisible == true;
            string Shortcut(int i) => "QuickLauncherRun-" + state.Groups[i].Id;
            void Preset(double factor)
            {
                win.SetWidgetSize(win.LauncherPreset(ProPigWindow.LauncherBaseSize(factor)), win.MonitorWorkArea());
                Pump();
            }
            Button Hit(string id)
            {
                var action = Find<Button>(dock, id);
                var rect = action.TransformToAncestor(win).TransformBounds(new Rect(action.RenderSize));
                Check(action.IsVisible && action.IsEnabled && rect.Width >= 43 && rect.Height >= 43 &&
                    win.InputHitTest(new Point(rect.X + rect.Width / 2, rect.Y + rect.Height / 2)) is DependencyObject target &&
                    (action == target || action.IsAncestorOf(target)), $"{layout} {id} needs an unobstructed touch target, got {rect}.");
                return action;
            }
            try
            {
                win.Show();
                Until(() => Visible(Shortcut(0)));
                Preset(1.3);
                Until(() => Visible("QuickLauncherPageNext"));
                Click(Hit("QuickLauncherPageNext"));
                Until(() => Visible(Shortcut(4)) && !Visible(Shortcut(0)));
                GeuttunDeckEditorFlowChecks.Capture(dock, "launcher-nav-" + layout + ".png");
                Click(Hit("QuickLauncherPagePrevious"));
                Until(() => Visible(Shortcut(0)) && !Visible(Shortcut(4)));
                Preset(1);
                Until(() => Visible("QuickLauncherProfilePrevious"));
                Preset(1.3);
                Check(before.SequenceEqual(File.ReadAllBytes(store.FilePath)), "Navigation must not rewrite profiles.");
                if (layout is "honeycomb" or "radial")
                {
                    Click(Hit("QuickLauncherProfileName"));
                    Manager(dock, "QuickLauncherTab-Profiles");
                    CloseManager(dock);
                }
                else
                {
                    Click(Hit("QuickLauncherProfileNext"));
                    Until(() => store.Read().ActiveProfileId == QuickLauncherStore.DefaultProfileId);
                    Click(Hit("QuickLauncherProfileNext"));
                    Until(() => store.Read().ActiveProfileId == state.ActiveProfileId && Visible(Shortcut(0)));
                }
            }
            finally { dock.ManagerWindow?.Close(); win.Close(); }
        }
        Console.WriteLine("PASS five native launcher windows, default/wide/default/wide changes, full-size page targets and profile selectors.");
    }
}
