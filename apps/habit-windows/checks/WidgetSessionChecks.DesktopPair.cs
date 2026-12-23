using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Wpf;
using ProPig.Habits;

internal static partial class WidgetSessionChecks
{
    private static readonly string[] PairIds = ["geuttun-xl", "quick-launcher"];
    private static readonly string[] OtherIds = WidgetEntry.All.Select(e => e.Id)
        .Concat(["calendar", "memo", "memo-note", "memo/old", "todo", "bucket", "habit", "habit-manage", "habit-manual",
            "habit-stats", "mirabox-n4", "geuttun-n4", "dock", "dock/ai-panel", "geuttun-xl/page/99"])
        .Except(PairIds).ToArray();

    private static void SeedDesktopPair(string root)
    {
        var installed = DesktopWidgetCatalog.Windows;
        Check(WidgetEntry.Listed.Select(x => x.Id).SequenceEqual(PairIds), "Only the deck and launcher are installed.");
        foreach (var id in OtherIds)
        foreach (var target in new[] { id, "settings/" + id })
        {
            string[] args = ["propig-widgets:" + target];
            Check(!installed.Accepts(target) && PcWidgetWindows.IsRetiredActivation(args) &&
                PcWidgetWindows.FromCommandLine(args) == null && PcWidgetWindows.LaunchTarget(args, false) == null,
                $"Retired activation {target} must not fall through to the main window.");
        }
        foreach (var id in PairIds.Concat(["settings/geuttun-xl","settings/quick-launcher","geuttun-xl/page/next","mirabox"]))
            Check(PcWidgetWindows.FromCommandLine(["propig-widgets:" + id]) == id, $"Preserve {id}.");

        var rect = new WidgetPresetPlacement(10, 10, 420, 300, null);
        var old = new WidgetLayoutPreset("기존 조합", new() { ["clock"] = rect, ["todo-planner"] = rect });
        Check(!installed.Supports(old), "A retired-only preset cannot close the active desktop.");
        old.Windows.Add("quick-launcher", rect);
        Check(installed.Supports(old) && old.CanApply(null, installed), "Mixed presets retain installed windows.");

        var layout = new WidgetLayoutStore(root, null);
        layout.ReadOrUpdate(value =>
        {
            value.GuestWidgets.UnionWith(OtherIds.Concat(PairIds));
            value.OpenWidgets["member"] = OtherIds.Concat(PairIds).ToHashSet();
            value.ChangeMemo(null, "detached-guest", MemoWindowChange.OpenExisting);
            value.ChangeMemo("member", "detached-account", MemoWindowChange.OpenExisting);
            value.Placement("system").Left = 123;
        });
        foreach (var owner in new string?[] { null, "member" })
            Check(WidgetEntry.ToRestore(layout.ReadOrUpdate(), owner).Select(e => e.Id).SequenceEqual(PairIds),
                "The guest and signed-in restore sets are limited to the installed pair.");

        var fresh = new GeuttunDeckStore(root, null, GeuttunDeckKind.XL);
        Check(fresh.Read().Pages.SelectMany(p => p.Keys.Values).Where(k => k.Action == "widget")
            .Select(k => k.Target).SequenceEqual(["quick-launcher"]) &&
            GeuttunDeckStore.WidgetTargets.Keys.SequenceEqual(["quick-launcher"]), "New keys can target only the launcher.");
        var legacy = new GeuttunDeckStore(root, null, GeuttunDeckKind.XL, widgetCatalog: LegacyWidgetFixtures.Catalog);
        var retained = new GeuttunDeckKey("첫 화면", "next-page", "", "#23445B", "arrow");
        legacy.SetKey("home", 8, retained);
        var store = legacy.SetKey("home", 10, retained with { Hold = new("widget", "clock") });
        legacy.SetKey("home", 11, retained with { Action = "sequence", Steps = new([new("next-page", ""), new("widget", "system")]) });
        var before = File.ReadAllBytes(fresh.FilePath);
        var home = fresh.Read().Pages.Single(p => p.Id == "home");
        Check(!home.Keys.ContainsKey(0) && home.Keys[8] == retained && home.Keys[10].Hold == null &&
            home.Keys[11].Action == "none" && before.SequenceEqual(File.ReadAllBytes(fresh.FilePath)),
            "Old keys, secondary gestures and mixed sequences must not dispatch or change the file on read.");
        var calls = 0;
        var stale = store.Pages.Single(p => p.Id == "home").Keys[0];
        Check(fresh.Run("home", 0, () => true, _ => calls++, stale).Length != 0 && calls == 0,
            "A stale binding cannot reopen the clock.");
        foreach (var key in new[] { stale, retained with { Double = new("widget", "clock") } })
        {
            try
            {
                fresh.SetKey("home", 12, key);
                throw new InvalidOperationException("A new binding must not target a retired window.");
            }
            catch (ArgumentException) { }
        }
        Check(before.SequenceEqual(File.ReadAllBytes(fresh.FilePath)), "Rejected edits leave the original layout untouched.");
        fresh.SetKey("home", 12, retained);
        var original = legacy.Read().Pages.Single(p => p.Id == "home");
        Check(original.Keys[0] == stale && original.Keys[10].Hold != null && original.Keys[11].Steps?.Count == 2,
            "Unrelated edits keep the previous build's data.");
        var profile = fresh.ActiveProfile(fresh.Read());
        fresh.DuplicateProfile(profile, "작업");
        fresh.SelectProfile(profile);
        Check(legacy.Read().Pages.Single(p => p.Id == "home").Keys[0] == stale,
            "A round trip through another profile preserves the original slots.");
        var second = fresh.AddPage("복사 확인").ActivePageId;
        var pasted = fresh.ApplySlotChanges(profile, second, [new(10, null, retained)], kind: GeuttunDeckBatchKind.Paste);
        void CheckHiddenBindings(GeuttunDeckState visible, bool hasPaste)
        {
            var saved = legacy.Read().Pages.Single(p => p.Id == "home");
            var shown = visible.Pages.Single(p => p.Id == "home");
            Check(saved.Keys.GetValueOrDefault(0) == stale && saved.Keys[10] == original.Keys[10] && saved.Keys[11] == original.Keys[11] &&
                !shown.Keys.ContainsKey(0) && shown.Keys[10].Hold == null && shown.Keys[11].Action == "none" &&
                visible.Pages.Single(p => p.Id == second).Keys.ContainsKey(10) == hasPaste,
                "Paste history on another page must keep hidden widgets, secondary gestures and sequences on disk only.");
        }
        CheckHiddenBindings(pasted, true);
        var undone = fresh.ApplyHistory(false, pasted)!.Value.State;
        CheckHiddenBindings(undone, false);
        var redone = fresh.ApplyHistory(true, undone)!.Value.State;
        CheckHiddenBindings(redone, true);
        CheckHiddenBindings(fresh.ApplyHistory(false, redone)!.Value.State, false);
        fresh.SelectPage("home");
        var filled = fresh.SetKey("home", 0, retained, null);
        Check(fresh.Read().Pages[0].Keys[0] == retained && legacy.Read().Pages[0].Keys[0] == retained,
            "A released slot can be filled in place.");
        var vacant = fresh.ApplyHistory(false, filled)!.Value.State;
        CheckHiddenBindings(vacant, false);
        Check(fresh.ApplyHistory(true, vacant)!.Value.State.Pages[0].Keys[0] == retained &&
            legacy.Read().Pages[0].Keys[0] == retained, "Redo keeps the user's explicit replacement ahead of a retired binding.");
        Console.WriteLine("PASS deck history: hidden bindings survive cross-page paste, undo, redo and explicit slot replacement.");
        Console.WriteLine("PASS Windows pair catalog, guest/member restore, presets, legacy protocols, bindings and preserved data.");
    }

    private static async Task ExerciseDesktopPair(Application app, HabitApp controller, string root, ProPigWindow xl)
    {
        static async Task Idle() => await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, button));
        var main = app.MainWindow;
        foreach (var id in OtherIds)
        {
            controller.ActivatePanel(id);
            controller.ActivatePanel("settings/" + id);
        }
        controller.OpenMemoWindow(new("detached-guest", false));
        await Idle();
        Check(!main.IsVisible && app.Windows.OfType<Window>().Count(w => w.IsVisible) == 2 &&
            !app.Windows.OfType<Window>().SelectMany(w => Visuals<WebView2>(w)).Any(),
            "No retired surface, sign-in prompt, individual memo, settings window or browser may appear.");
        string?[] TrayItems() => WidgetTrayMenu(controller).Items.OfType<System.Windows.Forms.ToolStripMenuItem>()
            .Select(item => item.Text).ToArray();
        var first = TrayItems();
        Check(first.Take(2).SequenceEqual(WidgetEntry.Listed.Select(entry => entry.OpenActionLabel(true, false))) && first.SequenceEqual(TrayItems()) &&
            !first.Contains("위젯") && !first.Contains("대시보드"),
            "The tray lists both programs directly exactly once, even on repeated openings.");
        controller.ActivatePanel("main");
        await Idle();
        var manager = Visuals<WidgetManager>(main).Single();
        string[] Rows() => Visuals<ListBoxItem>(manager).Where(row => row.IsVisible)
            .Select(row => row.Tag).OfType<WidgetEntry>().Select(entry => entry.Id).ToArray();
        Check(Rows().SequenceEqual(PairIds) && !Visuals<TextBox>(manager).Any(t => t.IsVisible) &&
            !Visuals<Button>(manager).Any(b => b.IsVisible && b.Content?.ToString() == "+ 위젯 추가"),
            "The two rows are accessible directly without a search or add screen.");
        GeuttunDeckEditorFlowChecks.Capture((FrameworkElement)main, "deck-launcher-manager.png");
        Button Row(string id) => Visuals<Button>(manager).Single(b => AutomationProperties.GetAutomationId(b) == id);
        Click(Row("WidgetManagerClose-quick-launcher"));
        await Idle();
        Check(Rows().SequenceEqual(PairIds), "Closing the launcher must not hide its row.");
        Click(Row("WidgetManagerOpen-quick-launcher"));
        await Idle();
        Check(app.Windows.OfType<ProPigWindow>().Count(w => w.SurfaceName == WidgetEntry.QuickLauncher.Label && w.IsVisible) == 1,
            "Reopen the same launcher without duplicates.");
        Click(Row("WidgetManagerClose-quick-launcher"));
        await Idle();
        WidgetTrayMenu(controller).Items.OfType<System.Windows.Forms.ToolStripMenuItem>().Single(i =>
            i.Text == WidgetEntry.QuickLauncher.OpenActionLabel(false, false)).PerformClick();
        await Idle();
        Check(app.Windows.OfType<ProPigWindow>().Count(w => w.SurfaceName == WidgetEntry.QuickLauncher.Label && w.IsVisible) == 1,
            "The tray reopens the closed launcher directly.");
        main.Close();
        var deck = xl.CurrentDeck!;
        Click((Button)deck.FindName("Edit"));
        await Idle();
        Click((Button)deck.FindName("WidgetMode"));
        await Idle();
        var cards = (Panel)deck.FindName("WidgetCards");
        Check(!((Button)deck.FindName("AddWidget")).IsVisible &&
            cards.Children.OfType<Button>().Select(b => b.Tag).OfType<WidgetEntry>().Select(e => e.Id).SequenceEqual(PairIds),
            "The embedded settings offer only the two installed programs.");
        GeuttunDeckEditorFlowChecks.Capture(xl, "deck-launcher-settings.png");
        Click((Button)deck.FindName("Edit"));
        await Idle();
        var saved = new WidgetLayoutStore(root, null).ReadOrUpdate();
        Check(saved.MemosToRestore(null).Any(n => n.Id == "detached-guest") &&
            saved.MemosToRestore("member").Any(n => n.Id == "detached-account") && saved.Placement("system").Left == 123,
            "Dormant records and positions survive user edits.");
        Console.WriteLine("PASS Windows pair cold launch, blocked former panels, two manager rows, tray, reopen, embedded settings and no WebView.");
    }
}
