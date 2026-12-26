using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ProPig.Habits;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Shapes = System.Windows.Shapes;

internal static partial class WidgetSessionChecks
{
    private const string FixtureUid = "layout-test-account";
    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern nint SendMessage(nint hwnd, uint message, nint wParam, nint lParam);
    [StructLayout(LayoutKind.Sequential)]
    private struct NativeBounds { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(nint hwnd, out NativeBounds bounds);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(nint hwnd, int index);
    [DllImport("user32.dll")]
    private static extern nint SetActiveWindow(nint hwnd);

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    [DllImport("user32.dll")]
    private static extern bool GetLayeredWindowAttributes(nint window, out uint key, out byte alpha, out uint flags);

    internal static void CheckPreferences()
    {
        var legacy = JsonSerializer.Deserialize<DesktopLayout>("{\"Placements\":{}}")!;
        Check(!legacy.MemosToRestore(FixtureUid).Any(), "A pre-memo layout must not infer open notes from old placements.");
        legacy.ChangeMemo(FixtureUid, "new-note", MemoWindowChange.OpenNew);
        legacy.ChangeMemo("other", "new-note", MemoWindowChange.OpenNew);
        legacy.ChangeMemo(FixtureUid, "new-note", MemoWindowChange.ConfirmAccountCopy);
        legacy.ChangeMemo(FixtureUid, "new-note", MemoWindowChange.OpenNew);
        Check(legacy.MemosToRestore(FixtureUid).Single() == new MemoWindowTarget("new-note", false), "Confirmed saved notes keep the existing-note route.");
        legacy.ChangeMemo(FixtureUid, "new-note", MemoWindowChange.Close);
        legacy.ChangeMemo(FixtureUid, "new-note", MemoWindowChange.ConfirmAccountCopy);
        legacy.ChangeMemo(FixtureUid, "../invalid", MemoWindowChange.OpenNew);
        Check(!legacy.MemosToRestore(FixtureUid).Any() && !legacy.MemosToRestore(null).Any() &&
            legacy.MemosToRestore("other").Single() == new MemoWindowTarget("new-note", true),
            "A late sync cannot reopen a closed note or affect the same ID under another account.");
        var system = JsonSerializer.Deserialize<DesktopWidgetPlacement>("""
            {"HiddenParts":["memory-details","toolbar","future-part"],"ScalePercent":115,"Width":410}
            """)!;
        Check(WidgetPresentation.SelectedSystemView(system) == WidgetPresentation.CustomSystemView,
            "A previously hand-picked system layout must be recognized as custom.");
        WidgetPresentation.ApplySystemView(system, "하드웨어 요약");
        Check(system.IsVisible("motherboard") && system.IsVisible("memory-details") && system.IsVisible("thermal-cards") &&
            !system.IsVisible("gpu") && !system.IsVisible("toolbar") && !system.IsVisible("future-part") &&
            system.ScalePercent == 115 && system.Width == 410,
            "Hardware Summary must show the core specs and preserve unrelated preferences.");
        system = JsonSerializer.Deserialize<DesktopWidgetPlacement>(JsonSerializer.Serialize(system))!;
        WidgetPresentation.ApplySystemView(system, WidgetPresentation.CustomSystemView);
        Check(!system.IsVisible("memory-details") && system.IsVisible("network"),
            "My Settings must restore hand-picked items after restarting while a preset is active.");
        WidgetPresentation.SetCustomSystemPart(system, "network", false);
        WidgetPresentation.ApplySystemView(system, WidgetPresentation.FullSystemView);
        WidgetPresentation.ApplySystemView(system, WidgetPresentation.CustomSystemView);
        Check(!system.IsVisible("memory-details") && !system.IsVisible("network") && !system.IsVisible("toolbar"),
            "Further edits must update My Settings, and resetting the display must preserve it and the window toolbar.");

        var choices = JsonSerializer.Deserialize<Choices>("""{"Width":348,"DesktopWidgets":{"Memo":{"Left":32}}}""")!;
        Check(!LegacyWidgetFixtures.Catalog.ToRestore(choices, "first").Any(), "Existing settings must migrate with no active widgets.");
        var clock = WidgetEntry.ForSurface(DesktopSurface.Clock);
        var memo = WidgetEntry.ForSurface(DesktopSurface.Memo);
        clock.SetOpen(choices, null, true);
        memo.SetOpen(choices, null, true);
        memo.SetOpen(choices, "first", true);
        memo.SetOpen(choices, "first", true);
        choices.GuestWidgets.Add("press/device/1/1");
        choices.GuestWidgets.Add("memo");
        choices = JsonSerializer.Deserialize<Choices>(JsonSerializer.Serialize(choices))!;
        Check(LegacyWidgetFixtures.Catalog.ToRestore(choices, null).ToHashSet().SetEquals([memo, clock]), "A guest may restore quick memo and clock, but not an unregistered action.");
        Check(LegacyWidgetFixtures.Catalog.ToRestore(choices, "first").SequenceEqual([memo]) && !LegacyWidgetFixtures.Catalog.ToRestore(choices, "second").Any(),
            "Remember each account independently without duplicate windows.");
        var legacyLayout = DesktopLayout.FromLegacy(choices);
        var oldNote = new MemoWindowTarget("old-note", false);
        legacyLayout.Placement(oldNote.PlacementId("first")).Left = 90;
        Check(!legacyLayout.MemosToRestore("first").Any(), "Past placements alone must never reopen a closed note.");
        legacyLayout.SetOpen(oldNote.RestoreKey, "first", true);
        legacyLayout.SetOpen("memo-note/invalid/path", "first", true);
        Check(legacyLayout.MemosToRestore("first").SequenceEqual([oldNote]) &&
            !legacyLayout.MemosToRestore("second").Any() && LegacyWidgetFixtures.Catalog.ToRestore(legacyLayout, "first").SequenceEqual([memo]),
            "Only valid note keys for the current account may restore as detached windows.");
        legacyLayout.SetOpen((oldNote with { Creation = true }).RestoreKey, "first", true);
        legacyLayout.OpenMemos[PublicWidgetView.AccountProfileName("first")] = new() { [oldNote.Id] = true };
        Check(legacyLayout.MemosToRestore("first").SequenceEqual([oldNote]), "Mixed layout versions restore an ID once using its confirmed route.");
        legacyLayout.ChangeMemo("first", oldNote.Id, MemoWindowChange.Close);
        legacyLayout.ChangeMemo("first", oldNote.Id, MemoWindowChange.ConfirmAccountCopy);
        Check(!legacyLayout.MemosToRestore("first").Any(), "Closing a mixed-format note must retire every former restore key.");
        memo.SetOpen(choices, "first", false);
        legacyLayout.GuestWidgets.Add(new MemoWindowTarget("legacy-guest-key", false).RestoreKey);
        var guestDraft = new MemoWindowTarget("guest-draft", true);
        legacyLayout.ChangeMemo(null, guestDraft.Id, MemoWindowChange.OpenNew);
        Check(legacyLayout.MemosToRestore(null).SequenceEqual([guestDraft]) && !legacyLayout.MemosToRestore("first").Any(),
            "Only committed guest note selection may reopen, without interpreting old raw guest keys or leaking to an account.");
        Check(!LegacyWidgetFixtures.Catalog.ToRestore(choices, "first").Any() && choices.DesktopWidgets[DesktopSurface.Memo].Left == 32 &&
            choices.Width == 348 && LegacyWidgetFixtures.Catalog.ToRestore(choices, null).ToHashSet().SetEquals([memo, clock]), "Closing one widget must keep other sessions and placements.");

        var directory = Directory.CreateTempSubdirectory("propig-layout-");
        try
        {
            CheckLayoutMigration(choices, directory.FullName);
            var preferencePath = Path.Combine(directory.FullName, "shared-choices.json");
            var first = new WidgetSettingsFile<Choices>(preferencePath);
            var second = new WidgetSettingsFile<Choices>(preferencePath);
            Parallel.Invoke(
                () => first.ReadOrUpdate(() => new(), current => current.Habits["first"] = ["habit-id"]),
                () => second.ReadOrUpdate(() => new(), current => current.PcDevices["second"] = new() { Share = true }));
            var joined = first.ReadOrUpdate(() => new());
            Check(joined.Habits["first"].SequenceEqual(["habit-id"]) && joined.PcDevices["second"].Share,
                "Separate preferences writers must merge changes without losing the other change.");
        }
        finally { directory.Delete(recursive: true); }
        var work = new Rect(0, 0, 1200, 800);
        var position = HabitApp.InitialWidgetPosition(work, new Size(320, 410), [new Rect(868, 12, 320, 410)]);
        Check(position == new Point(12, 12), "A new widget must pick a different corner when the first one is occupied.");
    }

    // 기록·통계·관리·설명서 share one habit tracker window. Older IDs, paths and saved layouts still reach it.
    private static void CheckHabitTrackerWindow()
    {
        var habit = WidgetEntry.HabitTracker;
        Check(WidgetEntry.All.Count(entry => entry.Surface is DesktopSurface.HabitDaily or DesktopSurface.HabitStats or
                DesktopSurface.HabitManage or DesktopSurface.HabitManual) == 1 && WidgetEntry.All.Contains(habit) &&
            WidgetEntry.All.All(entry => !WidgetEntry.IsLegacyHabitId(entry.Id)),
            "The habit tracker has one window and one layout key.");
        foreach (var (id, view, path) in WidgetEntry.HabitViews)
        {
            var byId = WidgetEntry.ById(id);
            Check(byId?.Canonical == habit && byId.HabitView == view && byId.Id == habit.Id && WidgetEntry.IsHabitView(view) && !byId.CanOpen(null) &&
                WidgetEntry.ForMenu(path) == byId && WidgetEntry.FromDashboardUrl(FirebaseHabits.WebOrigin + path + "/") == byId &&
                PcWidgetWindows.ParseTarget(["propig-widgets:" + id]) == id,
                "A former habit window ID or path opens the habit tracker on its view: " + id);
        }
        Check(WidgetEntry.ById("habit") is { HabitView: "daily" } today && today.Canonical == habit && today.CanOpen(null) &&
            PcWidgetWindows.ParseTarget(["propig-widgets:habit"]) == "habit",
            "An old Today Habit link still opens the tracker.");
        Check(WidgetEntry.ById(habit.Id) == habit && habit.HabitView == null && WidgetEntry.IsHabitView("daily") &&
            !WidgetEntry.IsHabitView("habit-stats") && !WidgetEntry.IsHabitView(null), "Only the four habit views are accepted.");
        var oldAccountViewInGuestLayout = new WidgetSelection { GuestWidgets = ["habit-stats"] };
        oldAccountViewInGuestLayout.MergeLegacyHabitWindows();
        Check(!LegacyWidgetFixtures.Catalog.ToRestore(oldAccountViewInGuestLayout, null).Any(),
            "An old account-only view cannot reopen as a guest window.");

        var legacy = new DesktopLayout
        {
            GuestWidgets = ["habit"],
            OpenWidgets = { [FixtureUid] = ["habit", "habit-stats", "habit-manual", "memo"] },
            Placements =
            {
                ["habit"] = new() { Left = 10, Top = 20, Width = 700, Height = 500, ScalePercent = 85,
                    Window = new(AlwaysOnTop: true, LockPosition: true), HiddenParts = ["habit-completed"] },
                ["habit-manage"] = new() { Width = 900, Height = 600 },
                ["habit-daily"] = new(),
            },
        };
        legacy.MergeLegacyHabitLayout();
        var merged = legacy.Placement(habit.Id);
        Check(legacy.OpenWidgets[FixtureUid].SetEquals(["habit-daily", "memo"]) && legacy.GuestWidgets.SetEquals(["habit-daily"]) &&
            LegacyWidgetFixtures.Catalog.ToRestore(legacy, FixtureUid).Count(entry => entry == habit) == 1 &&
            merged is { Left: 10, Top: 20, Width: 700, Height: 500, ScalePercent: 85,
                Window: { AlwaysOnTop: true, LockPosition: true } } && !merged.IsVisible("habit-completed") &&
            !ReferenceEquals(merged, legacy.Placements["habit"]) && legacy.Placements.ContainsKey("habit-manage"),
            "Separate habit windows from an older layout restore once as the habit tracker at their saved position.");
        var own = new DesktopLayout
        {
            OpenWidgets = { [FixtureUid] = ["habit-daily", "habit"] },
            Placements = { ["habit-daily"] = new() { Window = new(OpacityPercent: 85) }, ["habit"] = new() { Width = 900, Height = 600 } },
        };
        own.MergeLegacyHabitLayout();
        Check(own.OpenWidgets[FixtureUid].SetEquals(["habit-daily"]) &&
            own.Placements["habit-daily"] is { Width: 900, Height: 600, Window.OpacityPercent: 85 },
            "The habit tracker keeps its own options and fills missing size from the old Today Habit window.");

        own.SetRemotePlacement(FixtureUid, "habit", new() { Width = 800, Height = 600, Window = new(AlwaysOnTop: true) });
        own.MergeLegacyHabitLayout();
        Check(own.FindPlacement(FixtureUid, "habit-daily") == own.Placements["habit-daily"],
            "A scoped legacy copy must not replace the existing tracker settings.");
        legacy.SetRemotePlacement(FixtureUid, "habit-daily", new() { Width = 500, Height = 600, ScalePercent = 115 });
        legacy.SetRemotePlacement(FixtureUid, "habit-stats", new() { Left = 30, Top = 40, Width = 850, Height = 650, ScalePercent = 140 });
        legacy.MergeLegacyHabitLayout();
        Check(legacy.FindPlacement(FixtureUid, "habit-daily") is { Left: 30, Top: 40, Width: 500, Height: 600, ScalePercent: 115 } &&
            legacy.FindPlacement("other", "habit-daily")?.Width == 700,
            "An existing account tracker fills its missing position while preserving its size and scale without changing the shared placement.");

        // Options move without a size: a former window saved only at 135% opens the habit tracker at 135%.
        var scaleOnly = new DesktopLayout { Placements = { ["habit-stats"] = new() { ScalePercent = 135, Window = new(OpacityPercent: 80) } } };
        scaleOnly.MergeLegacyHabitLayout();
        Check(scaleOnly.Placements["habit-daily"] is { ScalePercent: 135, Width: null, Height: null, Window.OpacityPercent: 80 },
            "Habit layout migration: a former window's scale and window options move even without a saved size.");
        // The habit tracker's own options win; only the missing position and size come from the former window.
        var ownScale = new DesktopLayout
        {
            Placements = { ["habit-daily"] = new() { ScalePercent = 125 },
                ["habit-stats"] = new() { Left = 30, Top = 40, Width = 700, Height = 500, ScalePercent = 90, Window = new(AlwaysOnTop: true) } },
        };
        ownScale.MergeLegacyHabitLayout();
        Check(ownScale.Placements["habit-daily"] is { ScalePercent: 125, Left: 30, Top: 40, Width: 700, Height: 500, Window.AlwaysOnTop: false } &&
            ownScale.Placements["habit-stats"].ScalePercent == 90,
            "Habit layout migration: the habit tracker keeps its own scale and options and takes only the former position and size.");
        var ownPosition = new DesktopLayout
        {
            Placements =
            {
                ["habit-daily"] = new() { Left = 10, Top = 20, Width = 650, MonitorAnchor = new("saved-display", 10, 20) },
                ["habit"] = new() { ScalePercent = 90 },
                ["habit-manage"] = new() { Left = 30, Top = 40, Width = 700, Height = 500 },
            },
        };
        ownPosition.MergeLegacyHabitLayout();
        Check(ownPosition.Placements["habit-daily"] is
            { Left: 10, Top: 20, MonitorAnchor.Device: "saved-display", Width: 650, Height: 500, ScalePercent: 100 },
            "An existing position, monitor anchor and width survive when only the height is inherited.");
        var remote = new DesktopLayout();
        remote.SetRemotePlacement(FixtureUid, "habit", new() { ScalePercent = 110 });
        remote.MergeLegacyHabitLayout();
        remote.MergeLegacyHabitLayout(); // runs on every read; a second pass changes nothing
        Check(remote.FindPlacement(FixtureUid, "habit-daily") is { ScalePercent: 110, Width: null } &&
            !WidgetEntry.MergeLegacyHabitPlacements(scaleOnly.Placements) && !WidgetEntry.MergeLegacyHabitPlacements(ownScale.Placements),
            "A scale-only Today Habit layout stays in its account scope and repeating migration changes nothing.");

        // Each saved axis of the habit window is kept; only missing axes come from a former window. Both the shared
        // placements and an account's placements.
        static DesktopWidgetPlacement Partial() => new() { Left = 110, Top = 120, Width = 615 };
        static DesktopWidgetPlacement FormerFull() => new()
            { Left = 305, Top = 410, Width = 650, Height = 365, MonitorAnchor = new(@"\\.\DISPLAY2", 15, 25) };
        static DesktopWidgetPlacement FormerPositionHeight() => new() { Left = 50, Top = 60, Height = 410 };
        foreach (var account in new[] { false, true })
        {
            DesktopWidgetPlacement? Merged(params (string Id, DesktopWidgetPlacement Placement)[] rows)
            {
                var layout = new DesktopLayout();
                foreach (var (id, placement) in rows)
                    if (account) layout.SetRemotePlacement(FixtureUid, id, placement); else layout.Placements[id] = placement;
                layout.MergeLegacyHabitLayout();
                return account ? layout.FindPlacement(FixtureUid, "habit-daily") : layout.Placements.GetValueOrDefault("habit-daily");
            }
            var scope = account ? "account" : "shared";
            Check(Merged(("habit-daily", Partial()), ("habit-stats", FormerFull())) is
                { Left: 110, Top: 120, Width: 615, Height: 365, MonitorAnchor: null, ControlAbsolute: null },
                "Habit layout axes (" + scope + "): the habit window keeps its position and width and takes only the missing height.");
            Check(Merged(("habit-stats", FormerPositionHeight())) is { Left: 50, Top: 60, Height: 410, Width: null },
                "Habit layout axes (" + scope + "): a former window's position and height move without a width.");
            // A former window with the whole rectangle wins over an earlier partial one, so the axes come from one rectangle.
            var absolute = new ControlAbsolute(305, 410, 650, 365);
            foreach (var partialId in new[] { "habit", "habit-stats" })
            {
                Check(Merged((partialId, new() { Left = 5, Top = 5, Width = 300 }),
                        ("habit-manage", new() { Left = 305, Top = 410, Width = 650, Height = 365, ControlAbsolute = absolute })) is
                    { Left: 305, Top: 410, Width: 650, Height: 365 } whole && whole.ControlAbsolute == absolute,
                    $"Habit layout axes ({scope}, {partialId}): a former window with a whole rectangle is preferred, with its control rectangle.");
            }
        }

        // An explicit menu link to /habit-tracker selects 기록 in an open habit window; the tray and widget list keep the view.
        Check(WidgetEntry.ForMenuLink("/habit-tracker") is { HabitView: "daily" } link && link.Canonical == habit &&
            WidgetEntry.ForMenuLink("/habit-tracker/")?.HabitView == "daily" &&
            WidgetEntry.ForMenuLink("/habit-tracker/manual")?.HabitView == "manual" &&
            WidgetEntry.ForMenuLink("/todo-list") == WidgetEntry.ForMenu("/todo-list") &&
            WidgetEntry.ById("habit-daily")?.HabitView == null && WidgetEntry.ForMenu("/habit-tracker") == habit,
            "Habit tab switch: a /habit-tracker menu link asks for the 기록 view; finding the window keeps its current view.");

        var presets = JsonSerializer.SerializeToElement(new Dictionary<string, WidgetLayoutPreset[]>
        {
            ["profile"] =
            [
                new("습관 작업", new() { ["habit"] = new(1, 2, 640, 480, null, 115), ["habit-stats"] = new(20, 30, 800, 500, null) }),
                new("트래커 우선", new()
                {
                    ["habit"] = new(20, 30, 800, 500, null, 90),
                    ["habit-stats"] = new(30, 40, 800, 500, null, 110),
                    ["habit-daily"] = new(1, 2, 640, 480, null, 125),
                }),
            ],
        });
        var migratedPresets = WidgetLayoutPreset.Read(presets, "profile");
        var preset = migratedPresets[0];
        Check(preset.Windows.GetValueOrDefault("habit-daily") == preset.Windows["habit"] && preset.CanApply(FixtureUid) &&
            migratedPresets[1].Windows["habit-daily"] is { Left: 1, Top: 2, Width: 640, Height: 480, ScalePercent: 125 } &&
            migratedPresets[1].CanApply(FixtureUid),
            "A preset saved with a former habit window places the habit tracker.");
    }

    internal static void CheckMenuWidgets()
    {
        var entryUri = new Uri(FirebaseHabits.WebOrigin + DesktopWorkspace.EntryPath(DesktopSurface.System));
        Check(WidgetWebHost.IsEntry(entryUri, FirebaseHabits.WebOrigin + "/propig/desktop/pc-widgets/?panel=system") &&
            !WidgetWebHost.IsEntry(entryUri, FirebaseHabits.WebOrigin + "/propig/desktop/pc-widgets?panel=usage") &&
            !WidgetWebHost.IsEntry(entryUri, FirebaseHabits.WebOrigin + "/propig/desktop/pc-widgets?panel=system&extra=1"),
            "Allow a canonical desktop entry reload without granting another query the renderer bridge.");
        Check(PcWidgetWindows.PanelId(DesktopSurface.Market) is null && WidgetEntry.ById("market") is null &&
            WidgetEntry.ForMenu("/propig/market") is null && WidgetEntry.ForMenu("/propig/pc-widgets", "market") is null &&
            PcWidgetWindows.ParseTarget(["propig-widgets:market"]) is null &&
            PcWidgetWindows.ParseTarget(["propig-widgets:market/other"]) is null &&
            PcWidgetWindows.ParseTarget(["propig-widgets:settings/market"]) is null &&
            !GeuttunDeckStore.ValidAction("widget", "market"),
            "The retired market widget has no launch or settings route.");
        var previousLayout = new WidgetLayoutPreset("기존 배치", new()
        {
            ["clock"] = new(1, 2, 410, 320, null),
            ["market"] = new(3, 4, 560, 560, null),
        });
        Check(previousLayout.CanApply(null), "A retired market entry must not prevent restoring the clock.");
        var all = WidgetEntry.All;
        Check(all.DistinctBy(entry => entry.Id).Count() == all.Length &&
            all.DistinctBy(entry => entry.Surface).Count() == all.Length, "Every widget needs its own window and layout key.");
        var signedIn = new WidgetSelection();
        foreach (var entry in all)
        {
            var parts = WidgetPresentation.Parts(entry.Id);
            Check(parts.Length > 0 && parts.DistinctBy(part => part.Key).Count() == parts.Length,
                "A widget needs its own unambiguous display options: " + entry.Id);
            Check(PcWidgetWindows.ParseTarget(["propig-widgets:" + entry.Id]) == entry.Id, "Protocol rejected " + entry.Id);
            entry.SetOpen(signedIn, FixtureUid, true);
            entry.SetOpen(signedIn, null, true);
            if (entry.MenuPath != null)
                Check(WidgetEntry.FromDashboardUrl(FirebaseHabits.WebOrigin + entry.MenuPath + "/") == entry,
                    "Dashboard menu cannot open " + entry.Id);
            if (entry.UsesMenuPage)
                Check(DesktopWorkspace.EntryPath(entry.Surface!.Value) == "/propig/desktop/menu?widget=" + entry.Id,
                    "Wrong authenticated document for " + entry.Id);
        }
        Check(LegacyWidgetFixtures.Catalog.ToRestore(signedIn, FixtureUid).SequenceEqual(LegacyWidgetFixtures.Catalog.Listed) && !LegacyWidgetFixtures.Catalog.ToRestore(signedIn, "other").Any(),
            "New menu windows must restore only for the same account.");
        Check(WidgetEntry.MainWindowScreenIds.All(id => WidgetEntry.ById(id) is { OpensInMainWindow: true }) &&
            !LegacyWidgetFixtures.Catalog.ToRestore(signedIn, FixtureUid).Any(entry => entry.OpensInMainWindow),
            "Saved layouts that name 대시보드·상점·안내 still read, and those screens reopen in the main window, not as widgets.");
        Check(LegacyWidgetFixtures.Catalog.ToRestore(signedIn, null).Select(entry => entry.Id).ToHashSet()
            .SetEquals(["clock", "system", "geuttun-xl", "quick-launcher", "memo-workspace", "todo-planner", "habit-daily", "calculator"]),
            "Guests restore the offline calculator while private web pages including bookmarks and sticky notes stay out.");
        Check(WidgetEntry.ById("calendar")?.Id == "clock" && WidgetEntry.ById("dock") == null &&
            PcWidgetWindows.ParseTarget(["propig-widgets:settings/calendar"]) == "settings/calendar" &&
            PcWidgetWindows.ParseTarget(["propig-widgets:dock"]) == null &&
            PcWidgetWindows.ParseTarget(["propig-widgets:dock/dock-controls"]) == null &&
            PcWidgetWindows.ParseTarget(["propig-widgets:dock/chrome"]) == null &&
            PcWidgetWindows.ParseTarget(["propig-widgets:dock/mira-controls"]) == null &&
            PcWidgetWindows.ParseTarget(["propig-widgets:dock/ai-panel"]) == "dock/ai-panel" &&
            WidgetEntry.FromDashboardUrl(FirebaseHabits.WebOrigin + "/propig/pc-widgets?panel=dock") == null,
            "Calendar links must reach the single combined widget and shortcut dock links must be retired.");
        foreach (var panel in PcWidgetWindows.Panels)
        {
            Check(WidgetEntry.FromDashboardUrl(FirebaseHabits.WebOrigin + "/propig/pc-widgets?panel=" + panel.Id)?.Surface == panel.Surface,
                "Current PC tab should open its own window: " + panel.Id);
            var target = "settings/" + panel.Id;
            Check(PcWidgetWindows.ParseTarget(["propig-widgets:" + target]) == target &&
                PcWidgetWindows.SettingsEntry(target)?.Surface == panel.Surface, "PC tab should resolve its own settings: " + panel.Id);
        }
        Check(WidgetEntry.FromDashboardUrl(FirebaseHabits.WebOrigin + "/propig?windows=dashboard")?.Id == "dashboard" &&
            WidgetEntry.ForMenu("/propig/memos")?.Id == "memo-workspace" && WidgetEntry.ForMenu("/todo-list")?.Id == "todo-planner" &&
            WidgetEntry.ForMenu("/habit-tracker")?.Id == "habit-daily", "Open each full workspace from its menu path.");
        Check(WidgetEntry.ById("todo")?.Id == "todo-planner" && WidgetEntry.ById("memo")?.Id == "memo-workspace" &&
            !WidgetEntry.All.Any(entry => WidgetEntry.IsRemovedWidgetId(entry.Id)),
            "Old entry points reuse the full windows and the quick widgets are not listed.");
        CheckHabitTrackerWindow();
        Check(WidgetEntry.ById("bucket") == null && WidgetEntry.ForMenu("/bucket-list") == null &&
            PcWidgetWindows.ParseTarget(["propig-widgets:bucket"]) == null,
            "The retired PC bucket widget has no catalog, protocol or detach target.");
        Check(WidgetEntry.ForMenu("/propig/pc-widgets", "dock/restart")?.Id == "system" &&
            WidgetEntry.FromDashboardUrl("https://example.com/todo-list") == null &&
            WidgetEntry.FromDashboardUrl(FirebaseHabits.WebOrigin + "/admin") == null &&
            WidgetEntry.ForMenu("//example.com/propig") == null &&
            PcWidgetWindows.ParseTarget(["propig-widgets:calculator/anything"]) == null &&
            PcWidgetWindows.ParseTarget(["propig-widgets:settings/memo"]) == null &&
            PcWidgetWindows.ParseTarget(["propig-widgets:settings/clock/extra"]) == null,
            "Only registered menus on this dashboard can be detached.");
        var memoStorage = DesktopWorkspace.StorageFor(DesktopSurface.MemoWorkspace, FixtureUid);
        Check(memoStorage.Profile != null && memoStorage != DesktopWorkspace.StorageFor(DesktopSurface.MemoWorkspace, "other") &&
            memoStorage == DesktopWorkspace.StorageFor(DesktopSurface.TodoPlanner, FixtureUid) &&
            DesktopWorkspace.StorageFor(DesktopSurface.Dashboard, FixtureUid).Profile == null,
            "Local drawings and preferences must survive reopen without sharing another account profile.");
        var quickMemoStorage = DesktopWorkspace.StorageFor(DesktopSurface.Memo, FixtureUid);
        var quickTodoStorage = DesktopWorkspace.StorageFor(DesktopSurface.Todo, FixtureUid);
        Check(quickTodoStorage.Profile != null && quickTodoStorage != quickMemoStorage && quickTodoStorage != memoStorage &&
            quickTodoStorage != DesktopWorkspace.StorageFor(DesktopSurface.Todo, "other"),
            "Quick Todo snapshots must use a separate persistent Windows account profile.");
        var wide = new Dictionary<string, Size>
        {
            ["clock"] = new(560, 320), ["system"] = new(520, 510), ["geuttun-xl"] = new(1019, 657),
            ["todo-planner"] = new(900, 680)
        };
        foreach (var (id, size) in wide)
            Check(WidgetPresentation.Sizes(WidgetEntry.ById(id)!).Single(choice => choice.Label == "넓게").Size == size,
                "The wide preset must fit the surface: " + id);
        var clockSizes = WidgetPresentation.Sizes(WidgetEntry.ForSurface(DesktopSurface.Clock)).Select(preset => preset.Size).ToArray();
        Check(clockSizes.All(size => size.Height <= 320 && WidgetPresentation.ClockDisclosureSize(size,true) is { } large &&
            large.Height > size.Height && WidgetPresentation.ClockDisclosureSize(large,false) == size) &&
            WidgetPresentation.ClockDisclosureSize(new Size(388,333),true) == null, "Calendar height toggles only on known presets.");
        Check(DesktopWorkspace.EntryPath(DesktopSurface.Memo) == "/propig/desktop/memo?launcher=1" &&
            quickMemoStorage.Profile != null && quickMemoStorage != memoStorage &&
            quickMemoStorage != DesktopWorkspace.StorageFor(DesktopSurface.Memo, "other"),
            "Quick memo drafts need their own persistent, account-scoped WebView profile.");
        Check(MemoWindowTarget.Parse("memo-note/note-1")?.Query == "?note=note-1" &&
            MemoWindowTarget.Parse("memo-note/note_2/new")?.Query == "?note=note_2&new=1" &&
            MemoWindowTarget.Parse("memo-note/new")?.Query == "?note=new" &&
            new[] { "memo-note//new", "memo-note/../new", "memo-note/1&new=1", "memo-note/a%2Fb", "memo-note/" + new string('1', 129) }
                .All(target => MemoWindowTarget.Parse(target) == null && PcWidgetWindows.ParseTarget(["propig-widgets:" + target]) == null),
            "Only canonical memo identifiers from a trusted memo workspace can become a native note URL.");
    }

    private static void CheckLayoutMigration(Choices choices, string directory)
    {
        var legacy = Path.Combine(directory, "widget.json");
        var clock = WidgetEntry.ForSurface(DesktopSurface.Clock);
        var system = WidgetEntry.ForSurface(DesktopSurface.System);
        system.SetOpen(choices, "first", true);
        clock.SetOpen(choices, "first", true);
        choices.DesktopWidgets[DesktopSurface.Calendar] = new() { Left = 123, Width = 350 };
        File.WriteAllText(legacy, JsonSerializer.Serialize(choices));
        var memo = WidgetEntry.ForSurface(DesktopSurface.Memo);
        var store = new WidgetLayoutStore(directory, "test-family!Habits");
        var saved = store.ReadOrUpdate();
        Check(LegacyWidgetFixtures.Catalog.ToRestore(saved, "first").ToHashSet().SetEquals([system, clock]) &&
            !LegacyWidgetFixtures.Catalog.ToRestore(saved, "second").Any() && saved.Placement("calendar").Left == 123 &&
            saved.Placement("clock").Left == 123 && saved.Placement("habit-daily").Width == 348,
            "Migrate active widgets and use the calendar geometry when the clock has none.");

        var upgrade = new DesktopLayout();
        upgrade.SetOpen("dock", null, true);
        upgrade.SetOpen("dock", "first", true);
        upgrade.SetOpen("calendar", null, true);
        upgrade.Placements["clock"] = new() { Width = 560, Height = 292 };
        upgrade.Placements["calendar"] = new() { HiddenParts = ["weekends"] };
        upgrade.Placements["dock"] = new() { Width = 300 };
        upgrade.SetRemotePlacement("first", "dock", new() { Width = 400 });
        upgrade.MergeLegacyClockLayout();
        Check(upgrade.RemoveRetiredWindows() && !upgrade.RemoveRetiredWindows() &&
            !upgrade.OpenWidgets["first"].Contains("dock") && upgrade.FindPlacement("first", "dock") == null,
            "Retiring the shortcut dock removes saved windows and placements from local and account layouts.");
        Check(upgrade.GuestWidgets.SetEquals(["clock"]) &&
            upgrade.Placement("clock") is { Width: 560, Height: 623, CalendarExpanded: true } combined && !combined.IsVisible("weekends"),
            "An old clock preset gains room for the calendar and keeps the saved calendar options.");

        File.WriteAllText(legacy, "{}"); // An older running build saves its own preferences.
        using (var state = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, "widget-state.json"))))
        {
            var root = state.RootElement;
            Check(root.GetProperty("Version").GetInt32() == 1 && root.GetProperty("Preferences").GetProperty("Width").GetDouble() == 348 &&
                root.GetProperty("Layouts").TryGetProperty("test-family!Habits", out _),
                "Migration must preserve preferences and the application-specific layout in the versioned document.");
        }
        var otherWriter = new WidgetLayoutStore(directory, "test-family!Habits");
        // The application retains pending edits and retries when another writer holds the layout.
        static void Save(WidgetLayoutStore writer, Action<DesktopLayout> change)
        {
            for (var attempt = 1; ; attempt++)
            {
                try { writer.ReadOrUpdate(change); return; }
                catch (IOException) when (attempt < 3) { Thread.Sleep(100); }
            }
        }
        Parallel.Invoke(
            () => Save(store, layout => layout.Placement("system").Left = 222),
            () => Save(otherWriter, layout => layout.Placement("clock").Width = 444),
            () => Save(otherWriter, layout => layout.SetOpen("calendar", "second", true)));
        new WidgetLayoutStore(directory, null).ReadOrUpdate(layout => clock.SetOpen(layout, null, false));
        saved = store.ReadOrUpdate();
        Check(LegacyWidgetFixtures.Catalog.ToRestore(saved, "first").ToHashSet().SetEquals([system, clock]) &&
            LegacyWidgetFixtures.Catalog.ToRestore(saved, "second").SequenceEqual([clock]) &&
            LegacyWidgetFixtures.Catalog.ToRestore(saved, null).ToHashSet().SetEquals([memo, clock]) && saved.Placement("system").Left == 222 &&
            saved.Placement("clock").Width == 444, "Concurrent moves, older settings and an unpackaged build must preserve the Store layout.");

        foreach (var invalid in new[] { "{", "null", """{"OpenWidgets":null,"DesktopWidgets":null}""" })
        {
            var cold = Directory.CreateDirectory(Path.Combine(directory, "recovery-" + Guid.NewGuid().ToString("N"))).FullName;
            var old = Path.Combine(cold, "widget.json");
            File.WriteAllText(old, invalid);
            new WidgetLayoutStore(cold, null).ReadOrUpdate(layout => system.SetOpen(layout, "first", true));
            Check(LegacyWidgetFixtures.Catalog.ToRestore(new WidgetLayoutStore(cold, null).ReadOrUpdate(), "first").SequenceEqual([system]) &&
                File.ReadAllText(old) == invalid, "An unreadable legacy layout must allow new choices and preserve the original file.");
        }
    }

    // Run each phase in a fresh process against the same temporary directory.
    internal static void RunWindowsPhase(string phase, string directory, bool account)
    {
        // Keep manager keyboard actions, memo caption, and restart scenarios away from the input desktop.
        if (phase is "presets" or "memo-close" or "memo-prepare" or "memo-restore" && !DesktopLayerChecks.OnFixtureDesktop())
        {
            var profile = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
            var arguments = $"--widget-session-live {phase} \"{profile}\"" + (account ? " --account" : "");
            DesktopLayerChecks.RunOnFixtureDesktop(arguments);
            return;
        }

        var recoveryListFixture = phase is "native-memo-orphans-seed" or "native-memo-orphans-defer" or "native-memo-orphans-list";
        var nativeMemoFixture = recoveryListFixture ||
            phase is "native-memo-prepare" or "native-memo-restore" or "native-memo-compose" or "native-memo-compose-restore";
        var layoutFixture = phase.StartsWith("layout-", StringComparison.Ordinal);
        var calendarFixture = phase is "calendar-open" or "calendar-restore" or "calendar-revoked";
        if (calendarFixture) PrepareCalendarFixture(phase, directory, account);
        if (phase == "habit-undo")
            Check(!account && DesktopLayerChecks.OnFixtureDesktop() && !File.Exists(Path.Combine(directory, "session.bin")) &&
                new DirectoryInfo(directory).Name.StartsWith("propig-widget-productivity-", StringComparison.Ordinal),
                "The habit undo check requires the disposable guest desktop.");
        var usageFixture = phase is "usage-guest" or "usage-open" or "usage-restore" or "usage-signout" or "usage-return";
        if (usageFixture) PrepareUsageFixture(phase, directory);
        var interactiveMemoFixture = phase == "layout-memos" && DesktopLayerChecks.CanUseInteractiveWebViewFixture;
        if (layoutFixture && !interactiveMemoFixture)
            Check(DesktopLayerChecks.OnFixtureDesktop(), "Layout UI checks must run on the unswitched desktop.");
        if (nativeMemoFixture)
            Check(!account && DesktopLayerChecks.OnFixtureDesktop() && !File.Exists(Path.Combine(directory, "session.bin")),
                "The native guest memo check requires an unswitched desktop and a disposable guest profile.");
        // Reserve a non-listening loopback port: neither the HTTP client nor WebView2 can reach a real account.
        using var offline = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { ExclusiveAddressUse = true };
        offline.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        var proxy = "http://" + offline.LocalEndPoint;
        HttpClient.DefaultProxy = new WebProxy(proxy);
        Environment.SetEnvironmentVariable("WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS", "--disable-background-networking --proxy-server=" + proxy);
        if (account && phase is "manage" or "offline-manage" or "memo-close" or "memo-prepare" or "layout-account" or "layout-memos" or
            "calendar-open" or "calendar-revoked" or "usage-open" or "usage-return")
        {
            var fixture = JsonSerializer.SerializeToUtf8Bytes(new Session(FixtureUid, "unused-fixture"));
            using var session = new FileStream(Path.Combine(directory, "session.bin"), FileMode.CreateNew);
            session.Write(ProtectedData.Protect(fixture, null, DataProtectionScope.CurrentUser));
        }
        if (phase == "manage")
        {
            new WidgetLayoutStore(directory, null).ReadOrUpdate(layout =>
            {
                // The third widget (not the clock or the second widget) starts off-screen.
                var offscreen = layout.Placement(account ? "usage" : "system");
                offscreen.Left = SystemParameters.VirtualScreenLeft - 500;
                offscreen.Top = SystemParameters.VirtualScreenTop - 500;
                offscreen.Width = 300;
                offscreen.Height = 360;
            });
        }
        if (phase == "offline-restore")
        {
            var city = NativeWeatherForecast.Cities[0];
            var now = DateTimeOffset.UtcNow;
            var date = NativeWeatherForecast.KoreanDay(now);
            var hours = Enumerable.Range(0, 7).Select(offset => new NativeWeatherForecast.Hour(
                new DateTimeOffset(date.AddDays(offset).ToDateTime(new TimeOnly(12, 0)), TimeSpan.FromHours(9)), 18 + offset, "rain", 70)).ToArray();
            var weatherDirectory = Directory.CreateDirectory(Path.Combine(directory, "weather-native-v1")).FullName;
            File.WriteAllText(Path.Combine(weatherDirectory, "weather-" + city.Station + ".json"),
                JsonSerializer.Serialize(new NativeWeatherForecast.Reading(city.Station, now.AddHours(-2), hours)));
        }
        if (phase == "layout-account")
        {
            var guestMemo = LocalMemo.New("guest-account-boundary");
            var guestStore = new GuestMemoStore(directory);
            guestStore.Initialize([]);
            guestStore.Save(guestMemo, guestMemo with { Content = "게스트에 남긴 메모" }, creating: true);
            new WidgetLayoutStore(directory, null).ReadOrUpdate(layout =>
                layout.ChangeMemo(null, guestMemo.Id, MemoWindowChange.OpenExisting));
        }
        if (account && phase is "manage" or "memo-close" or "memo-prepare" or "layout-memos")
        {
            var accountStore = new AccountMemoStore(directory, FixtureUid);
            accountStore.Initialize([], () => { });
            var ids = new[] { "first", "shopping", "peer", "save-recovery", "lost-editor", "preset-fixture-note", "layout-list-note" }
                .Concat(RestartNotes.Where(target => !target.Creation).Select(target => target.Id)).Distinct(StringComparer.Ordinal);
            accountStore.CacheRemote(ids.ToDictionary(id => id, id => (LocalMemo?)(LocalMemo.New(id) with { Content = "Fixture " + id })),
                () => { });
        }
        if (phase == "teardown")
        {
            var layoutPath = Path.Combine(directory, "widget-state.json");
            var saved = JsonNode.Parse(File.ReadAllText(layoutPath))!;
            saved["Layouts"]!["unpackaged"]!["Placements"]!["clock"]!["Topmost"] = true; // A layout written by an older Store build.
            File.WriteAllText(layoutPath, saved.ToJsonString());
        }
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                HabitApp.EnablePerMonitorDpi();
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                app.Resources.MergedDictionaries.Add(new ResourceDictionary
                {
                    Source = new Uri("pack://application:,,,/ProPig.Habits;component/HabitTheme.xaml")
                });
                if (phase == "mira-b")
                {
                    ServeWidgetFixture(account: true);
                    app.Startup += async (_, _) =>
                    {
                        try { await CheckMiraSession(directory); }
                        catch (Exception error) { failure = error; }
                        finally { app.Shutdown(); }
                    };
                    app.Run();
                    return;
                }
                var memoRestart = phase is "memo-prepare" or "memo-restore";
                var memoFixture = account && (memoRestart || phase is "manage" or "memo-close" or "teardown" or "restore" or "empty" or "layout-memos");
                if (memoFixture || phase is "manage" or "presets") ServeWidgetFixture(account, layoutMemoList: phase == "layout-memos");
                string? copiedMemoText = null;
                var controller = new HabitApp(directory, memoFixture ? (_, _) => Task.FromResult("fixture-session") : null,
                    copyMemoText: recoveryListFixture ? text => copiedMemoText = text : null, widgetCatalog: LegacyWidgetFixtures.Catalog);
                var usageData = usageFixture ? new UsageFixture(controller) : null;
                var calendarRevocation = phase == "calendar-revoked" ? HoldCalendarRefresh(controller) : null;
                controller.Attach(app, startup: phase is not ("manage" or "offline-manage") && !layoutFixture);
                app.Startup += (_, _) => app.Dispatcher.InvokeAsync(async () =>
                {
                    try
                    {
                        if (calendarRevocation != null)
                        {
                            await CheckCalendarRevocation(app, controller, directory, calendarRevocation);
                            app.Shutdown();
                            return;
                        }
                        async Task WaitForSession()
                        {
                            while (!controller.SessionRestored) await Task.Delay(20);
                        }
                        await WaitForSession().WaitAsync(TimeSpan.FromSeconds(20));
                        if (phase == "habit-undo")
                        {
                            await CheckHabitUndo(app, controller, directory);
                            app.Shutdown();
                        }
                        else if (usageData != null)
                        {
                            await CheckUsagePhase(app, controller, phase, directory, usageData);
                            app.Shutdown();
                        }
                        else if (calendarFixture)
                        {
                            await CheckCalendarPhase(app, controller, phase, directory, account);
                            app.Shutdown();
                        }
                        else if (layoutFixture)
                        {
                            await CheckLayoutPhase(app, controller, phase, directory);
                            app.Shutdown();
                        }
                        else if (nativeMemoFixture)
                        {
                            if (recoveryListFixture) await CheckGuestMemoRecoveryRows(app, controller, phase, directory, () => copiedMemoText);
                            else if (phase.StartsWith("native-memo-compose", StringComparison.Ordinal))
                                await CheckGuestMemoComposition(app, controller, phase, directory);
                            else await CheckNativeGuestMemos(app, controller, phase, directory);
                            app.Shutdown();
                        }
                        else if (memoRestart) await CheckMemoRestart(app, controller, phase, directory);
                        else if (phase is "decks-live" or "mira-n4-live")
                        {
                            await CheckDeckWindows(app, controller);
                            app.Shutdown();
                        }
                        else if (phase == "presets")
                        {
                            await CheckManagerPresets(app, controller, directory);
                            app.Shutdown();
                        }
                        else if (phase == "memo-close")
                        {
                            await CheckCaptionClose(app, controller, directory);
                            app.Shutdown();
                        }
                        else if (phase is "offline-manage" or "offline-restore")
                            await CheckOfflineFirstLaunch(app, controller, phase, directory, account);
                        else await Exercise(app, controller, phase, directory, account);
                    }
                    catch (Exception error) { failure = error; app.Shutdown(); }
                }, DispatcherPriority.ApplicationIdle);
                app.Run();
            }
            catch (Exception error) { failure = error; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private static IEnumerable<T> Visuals<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T control) yield return control;
            foreach (var descendant in Visuals<T>(child)) yield return descendant;
        }
    }

    private static async Task WaitFor(Func<bool> condition, string message, int seconds = 20)
    {
        var timer = System.Diagnostics.Stopwatch.StartNew();
        while (!condition())
        {
            if (timer.Elapsed > TimeSpan.FromSeconds(seconds)) throw new InvalidOperationException(message);
            await Task.Delay(45);
        }
    }

    private static Button NamedButton(DependencyObject root, string name) =>
        Visuals<Button>(root).Single(button => AutomationProperties.GetName(button) == name);

    private static NativeMemo MemoView(Window window) => Visuals<NativeMemo>(window).Single();
    private static TextBox MemoText(Window window) => Visuals<TextBox>(MemoView(window)).Single();

    private static async Task CheckDeckWindows(Application app, HabitApp controller)
    {
        const string oldId = "mirabox", id = "geuttun-xl";
        const int slots = 32;
        foreach (var retired in new[] {"mirabox-n4", "geuttun-n4", "settings/mirabox-n4", "settings/geuttun-n4"})
        {
            var before = app.Windows.OfType<Window>().Where(w => w.IsVisible).ToArray();
            controller.ActivatePanel(retired);
            Check(before.SequenceEqual(app.Windows.OfType<Window>().Where(w => w.IsVisible)), "A retired route cannot open or show another window.");
        }
        var entry = WidgetEntry.ById(oldId)!;
        Check(entry.Id == id, "The old shortcut opens its matching local deck.");
        controller.ActivatePanel(oldId);
        var window = app.Windows.OfType<ProPigWindow>().Single(w => w.Title == entry.WidgetTitle);
        var small = WidgetPresentation.Sizes(entry).Single(p => p.Label == "작게").Size;
        window.Width = small.Width;
        window.Height = small.Height;
        await WaitFor(() => Visuals<GeuttunDeckView>(window).Any(v => v.IsVisible), "Expected local deck " + id);
        window.UpdateLayout();
        var keys = Visuals<Button>(window).Where(b => AutomationProperties.GetAutomationId(b)
            .StartsWith("GeuttunDeckSlot", StringComparison.Ordinal)).ToArray();
        Check(keys.Length == slots && keys.All(b => b.IsVisible && b.ActualHeight > 12 && b.ActualWidth > 12)
            && !Visuals<WebView2>(window).Any() && !Visuals<MiraBoxSkin>(window).Any(), "Local keys must fit without a device or browser: " + id);
        controller.ActivatePanel(id);
        Check(app.Windows.OfType<ProPigWindow>().Count(w => w.Title == window.Title) == 1, "The new and older routes find the same window.");
        Check(app.Windows.OfType<ProPigWindow>().Count(w => w.IsVisible && Visuals<GeuttunDeckView>(w).Any()) == 1,
            "Only XL has a registered local deck window.");
        Console.WriteLine("PASS XL opens through both generations of links and retired N4 routes open nothing.");
    }

    private static async Task CheckManagerPresets(Application app, HabitApp controller, string directory)
    {
        ProPigWindow WindowFor(string id) => app.Windows.OfType<ProPigWindow>().Single(window =>
            window.Title == WidgetEntry.ById(id)!.WidgetTitle);
        controller.ActivatePanel("clock");
        var clock = WindowFor("clock");
        clock.SetWidgetSize(WidgetPresentation.Sizes(WidgetEntry.ById("clock")!).First().Size, clock.MonitorWorkArea());
        clock.UpdateLayout();
        var local = Visuals<LocalPcWidgetView>(clock).Single();
        var week = Visuals<UniformGrid>(local).Single(grid => grid.Columns == 7);
        var strip = week.TransformToAncestor(local).TransformBounds(new Rect(week.RenderSize));
        Check(week.Children.Count == 7 && strip.Top >= 0 && strip.Bottom <= local.ActualHeight + 1,
            $"The small native clock must show all seven forecast cards without scrolling ({strip}, viewport {local.ActualHeight}).");
        ProPigWindow.ToggleLayoutLockCommand.Execute(null, clock);
        Check(clock.IsLayoutLocked, "The clock must be locked before applying a group preset.");
        var locked = clock.WidgetBounds;
        var main = app.MainWindow;
        var trayMenu = WidgetTrayMenu(controller);
        Check(trayMenu.Items[0].Text == "위젯 관리", "The first tray command must open the shared manager.");
        trayMenu.Items[0].PerformClick();
        main.UpdateLayout();
        var manager = Visuals<WidgetManager>(main).Single();
        Button ManagerButton(string text) => Visuals<Button>(manager).Single(button =>
            (button.Content as string)?.StartsWith(text, StringComparison.Ordinal) == true && button.IsVisible);
        Check(main.IsVisible && manager.IsVisible, "The tray must open the manager in the existing main window.");
        var actions = ManagerButton("더 보기");
        ClickButton(actions);
        var actionsMenu = actions.ContextMenu!;
        Check(actionsMenu.IsOpen && actionsMenu.Items.OfType<MenuItem>().Any(item => Equals(item.Header, "저장한 배치…") && item.IsEnabled),
            "The manager offers saved layouts under More.");
        actionsMenu.IsOpen = false;
        string status = "열림 0개 · 숨김 1개";
        var clockLabel = WidgetEntry.ById("clock")!.Label;
        var hideAll = ManagerButton("모두 숨기기");
        Check(hideAll.ToolTip is string help && help.Contains(WidgetVisibilityHotkey.Shortcut),
            "The registered shortcut is discoverable in help without lengthening the button label.");
        ClickButton(hideAll);
        Check(!clock.IsVisible && Visuals<TextBlock>(manager).Any(text => text.Text == status && text.IsVisible) &&
            NamedButton(manager, clockLabel + " 다시 표시").IsVisible,
            "Group hiding must update the manager while preserving the open window.");
        var trayWidgets = WidgetTrayMenu(controller).Items.OfType<System.Windows.Forms.ToolStripMenuItem>().Single(item => item.Text == "위젯");
        Check(trayWidgets.DropDownItems.OfType<System.Windows.Forms.ToolStripMenuItem>().Any(item =>
            item.Text == clockLabel + " · 숨김 · 다시 표시"), "The tray reflects the actual hidden window.");
        ClickButton(NamedButton(manager, clockLabel + " 다시 표시"));
        Check(clock.IsVisible && !Visuals<TextBlock>(manager).Any(text => text.Text == status && text.IsVisible),
            "Showing one hidden widget restores the same HWND and clears the group indicator when it was the last hidden one.");
        var originalWidth = main.Width;
        var originalHeight = main.Height;
        main.Width = main.MinWidth;
        main.Height = main.MinHeight;
        main.UpdateLayout();
        var close = NamedButton(manager, clockLabel + " 닫기");
        var find = NamedButton(manager, clockLabel + " 창 찾기");
        Check(close.IsVisible && close.IsEnabled && close.Focusable && close.IsTabStop && close.ActualWidth > 0 &&
            close.TransformToAncestor(main).TransformBounds(new Rect(close.RenderSize)).Right <= main.ActualWidth,
            "The direct close action stays visible, named and in the tab order at the minimum manager width.");
        SetActiveWindow(new WindowInteropHelper(main).Handle);
        Keyboard.Focus(find);
        var list = Visuals<ListBox>(manager).Single();
        var viewport = Visuals<ScrollContentPresenter>(list).First();
        CheckInViewport(find);
        Check(find.IsKeyboardFocused && find.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)) && close.IsKeyboardFocused,
            "Tab moves directly from Find Window to Close in the narrow manager.");
        CheckInViewport(close);
        void CheckInViewport(Button button)
        {
            main.UpdateLayout();
            var bounds = button.TransformToAncestor(viewport).TransformBounds(new Rect(button.RenderSize));
            Check(viewport.ActualHeight > 0 && bounds.Top >= -1 && bounds.Bottom <= viewport.ActualHeight + 1,
                $"The focused row action must be fully inside the list viewport ({bounds}, height {viewport.ActualHeight}).");
        }
        var title = Visuals<TextBlock>(manager).Single(text => text.IsVisible && AutomationProperties.GetHeadingLevel(text) == AutomationHeadingLevel.Level1);
        Check(title.Text == "내 위젯" && title.ActualHeight >= title.FontSize && VisualTreeHelper.GetClip(title) == null,
            "My Widgets stays visible alongside Add Widget at the minimum size.");
        var more = NamedButton(manager, clockLabel + " 더 보기");
        ClickButton(more);
        var moreMenu = more.ContextMenu!;
        var moreActions = moreMenu.Items.OfType<MenuItem>().ToArray();
        Check(moreMenu.IsOpen && moreActions.Length == 2 &&
            moreActions.All(item => item.IsEnabled && item.Visibility == Visibility.Visible) &&
            Equals(moreActions[0].Header, "설정") &&
            (moreActions[1].Header as string)?.StartsWith("항상 위", StringComparison.Ordinal) == true,
            "An open widget's More menu must offer Settings and Always on top without repeating Close.");
        moreMenu.IsOpen = false;
        main.Width = originalWidth;
        main.Height = originalHeight;
        var edit = ManagerButton("배치 편집");
        ClickButton(edit);
        Check(clock.IsEditingLayout, "The manager enters placement editing.");
        var cancel = ManagerButton("취소");
        cancel.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(cancel)!, 0, Key.Escape)
            { RoutedEvent = Keyboard.PreviewKeyDownEvent });
        Check(!clock.IsEditingLayout && clock.WidgetBounds == locked, "Escape cancels the existing placement session.");
        var group = actionsMenu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "위젯 조합"));
        void Apply(string label)
        {
            var item = group.Items.OfType<MenuItem>().Single(choice => ((string)choice.Header).StartsWith(label));
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, item));
        }
        Apply("모니터링 모드");
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        var system = WindowFor("system");
        Check(clock.WidgetBounds == locked && system.IsVisible &&
            system.MonitorWorkArea().Contains(system.WidgetBounds),
            "Monitoring opens native widgets on screen and preserves the locked clock.");
        Check(!new[] { clock, system }.SelectMany(Visuals<WebView2>).Any(),
            "The monitoring combination must not construct a WebView2.");
        var existing = system.WidgetBounds;
        Apply("코딩 모드");
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Check(WindowFor("memo-workspace").IsVisible && WindowFor("todo-planner").IsVisible && clock.WidgetBounds == locked &&
            existing == system.WidgetBounds, "Coding leaves the other group's windows and the locked clock in place.");
        var layout = new WidgetLayoutStore(directory, null).ReadOrUpdate();
        Check(new[] { "clock", "memo-workspace", "todo-planner", "system" }.All(id => layout.GuestWidgets.Contains(id) &&
            layout.Placement(id).MonitorAnchor is { IsValid: true }), "Both combinations save their windows and monitor anchors.");
        main.Width = main.MinWidth;
        main.Height = main.MinHeight;
        main.UpdateLayout();
        var lastRow = list.Items.Cast<ListBoxItem>().Last(item => item.IsVisible && item.Tag is WidgetEntry);
        list.ScrollIntoView(lastRow);
        main.UpdateLayout();
        var lastFind = Visuals<Button>(lastRow).Single(button => Equals(button.Content, "창 찾기"));
        SetActiveWindow(new WindowInteropHelper(main).Handle);
        Keyboard.Focus(lastFind);
        Check(lastFind.IsKeyboardFocused && Visuals<ScrollViewer>(list).First().VerticalOffset > 0,
            "A short window must scroll the list to a focused action below the first rows.");
        CheckInViewport(lastFind);
        main.Width = originalWidth;
        main.Height = originalHeight;
        var clockRow = list.Items.Cast<ListBoxItem>().Single(item => item.Tag is WidgetEntry { Id: "clock" });
        list.ScrollIntoView(clockRow);
        main.UpdateLayout();
        var directClose = NamedButton(manager, clockLabel + " 닫기");
        directClose.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(directClose)!, 0, Key.Enter)
        {
            RoutedEvent = Keyboard.KeyDownEvent,
        });
        Check(!clock.IsVisible && !new WidgetLayoutStore(directory, null).ReadOrUpdate().GuestWidgets.Contains("clock"),
            "Enter on the direct close action removes the saved open window without affecting its layout options.");
        Console.WriteLine("PASS tray manager, visible/hidden state, keyboard close, More menu, presets, locked and unrelated HWNDs, native-only monitoring and saved anchors.");
    }

    private static void ClickButton(Button button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, button));

    private static void OpenLocalRecords(ProPigWindow window)
    {
        if (window.Content is not ContentControl { Content: DesktopWorkspace }) return;
        var choice = window.ContextMenu.Items.OfType<MenuItem>().Single(item => AutomationProperties.GetAutomationId(item) == "WidgetSwitchRecordView");
        choice.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, choice));
        window.UpdateLayout();
    }

    private static MenuItem WidgetActions(Window window)
    {
        var menu = Visuals<Menu>(window).SingleOrDefault(control => control.IsVisible);
        if (menu != null) return (MenuItem)menu.Items[0];
        var more = Visuals<Button>(window).Single(button => button.IsVisible && Equals(button.Content, "더 보기 ▾"));
        return more.ContextMenu!.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "위젯 및 앱 동작"));
    }

    private static async Task InvokeRowAction(ListBoxItem row, string action)
    {
        var managerWindow = Window.GetWindow(row) ?? throw new InvalidOperationException("The widget manager row is detached.");
        managerWindow.Activate();
        row.BringIntoView();
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        var more = Visuals<Button>(row).Single(button => Equals(button.Content, "⋯"));
        MenuItem? item = null;
        try
        {
            ClickButton(more);
            var menu = ContextMenuService.GetContextMenu(more) ??
                PresentationSource.CurrentSources.OfType<HwndSource>().Select(source => source.RootVisual).OfType<DependencyObject>()
                    .SelectMany(Visuals<ContextMenu>).FirstOrDefault(candidate => candidate.PlacementTarget == more);
            Check(menu != null && menu.IsOpen, $"More must open the {action} menu (row={row.IsVisible}, button={more.IsVisible}, owner={managerWindow.IsActive}).");
            item = menu!.Items.OfType<MenuItem>().Single(candidate => Equals(candidate.Header, action));
            Check(item.IsEnabled && item.Visibility == Visibility.Visible, "The requested row action must be available.");
            menu.IsOpen = false;
        }
        finally
        {
            if (item != null) item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, item));
        }
    }

    private static async Task CheckOfflineFirstLaunch(Application app, HabitApp controller, string phase, string directory, bool account)
    {
        var entries = WidgetEntry.All.Where(entry => LocalPcWidgetView.Supports(entry.Surface) || GeuttunDeckRoutes.IsDeck(entry.Surface)).ToArray();
        var store = new WidgetLayoutStore(directory, null);
        if (phase == "offline-manage")
        {
            Check(!Directory.Exists(Path.Combine(directory, "WorkspaceWebView")) &&
                !Directory.Exists(Path.Combine(directory, "PublicWidgetsWebView")) &&
                !Directory.Exists(Path.Combine(directory, "WidgetBrowser")), "The first launch has no remote asset cache.");
            if (account) store.ReadOrUpdate(layout => WidgetEntry.ById("clock")!.SetOpen(layout, null, true));
            foreach (var entry in entries) controller.ActivatePanel(entry.Id);
        }
        ProPigWindow Find(WidgetEntry entry) => app.Windows.OfType<ProPigWindow>()
            .Single(window => window.Title == entry.WidgetTitle);
        LocalPcWidgetView Local(string id) => Visuals<LocalPcWidgetView>(Find(WidgetEntry.ById(id)!)).Single();
        Check(entries.Select(entry => entry.Id).ToHashSet().SetEquals(["clock", "system", "geuttun-xl"]),
            "Exactly three resident windows use a native renderer.");
        await WaitFor(() => entries.All(entry => GeuttunDeckRoutes.IsDeck(entry.Surface) ? Visuals<GeuttunDeckView>(Find(entry)).Any(v => v.IsVisible) : Visuals<LocalPcWidgetView>(Find(entry)).Any(v => v.IsVisible)),
            "All PC information windows must show their local renderer when the proxy blocks the network.");
        foreach (var entry in entries)
        {
            Check(!Visuals<WebView2>(Find(entry)).Any() && !Visuals<Button>(Find(entry)).Any(button =>
                AutomationProperties.GetName(button) == "온라인 화면 다시 확인"),
                "Native panel embedded a web renderer or online retry: " + entry.Id);
        }
        Check(!Directory.Exists(Path.Combine(directory, "WidgetBrowser")), "Native windows must not initialize a browser environment.");
        string Text(string id, string fragment) => Visuals<TextBlock>(Local(id))
            .Single(block => block.Text.Contains(fragment, StringComparison.Ordinal)).Text;
        var ramReading = Visuals<TextBlock>(Local("system")).Single(block => AutomationProperties.GetName(block) == "메모리 사용률");
        await WaitFor(() => ramReading.Text.EndsWith('%'), "RAM must receive a local measurement without an account server.");
        var meters = Local("system");
        Check(new[] { "CPU", "GPU", "메모리", "커밋 메모리" }.All(name =>
            Visuals<TextBlock>(meters).Any(value => AutomationProperties.GetName(value) == name + " 사용률" &&
                DockPanel.GetDock(value) == Dock.Right)),
            "Each system meter must display its percentage on the right.");
        Check(Visuals<SystemMeterBar>(meters).Count() >= 4 &&
            !WidgetPresentation.Parts("system").Any(part => part.Key == "usage-history"),
            "The four straight meters must replace the usage history graphs.");
        Check(entries.Where(e => GeuttunDeckRoutes.IsDeck(e.Surface)).All(e =>
            !Visuals<MiraBoxSkin>(Find(e)).Any()), "Guests and signed-in users have the same independent deck editor offline.");
        var clock = Find(WidgetEntry.ById("clock")!);
        var system = Find(WidgetEntry.ById("system")!);
        string ClockTime() => string.Join(":", Visuals<TextBlock>(Local("clock")).Where(block =>
            AutomationProperties.GetName(block) is "한국 표준시" or "초").Select(block => block.Text));
        var forecastRow = Visuals<UniformGrid>(Local("clock")).Single(grid => AutomationProperties.GetName(grid) == "7일 예보");
        var cells = forecastRow.Children.Cast<Border>().ToArray();
        var today = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(9)).Date;
        var korean = System.Globalization.CultureInfo.GetCultureInfo("ko-KR");
        var nativeWeather = Visuals<NativeWeatherPanel>(Local("clock")).Single();
        string[] ForecastStatuses() => Visuals<TextBlock>(nativeWeather).Select(label => label.Text).ToArray();
        var cachedForecast = phase == "offline-restore";
        var expectedDays = Enumerable.Range(0, 7).Select(offset => today.AddDays(offset).ToString("M월 d일 dddd", korean)).ToArray();
        await WaitFor(() => ForecastStatuses().Any(text => text.Contains(cachedForecast ? "저장된 예보\n" : "저장된 예보가 없습니다.")),
            "The visibly offline widget must distinguish a retained forecast from never-fetched data.");
        cells = forecastRow.Children.Cast<Border>().ToArray();
        Check(forecastRow.Rows == 1 && forecastRow.Columns == 7 && cells.Length == 7 &&
            cells.Select(AutomationProperties.GetName).SequenceEqual(expectedDays) &&
            cells.All(cell => AutomationProperties.GetHelpText(cell).Contains(cachedForecast ? "최대 강수확률 70%" : "예보 없음")),
            "The native clock shows one ordered KST week with the correct available or unavailable data.");
        var weatherImages = Visuals<Image>(Local("clock")).Select(image => image.Source).Where(image => image != null).ToArray();
        Check(weatherImages.Length == 8 && weatherImages[0] is System.Windows.Media.Imaging.BitmapSource { PixelWidth: 192, PixelHeight: 192 } &&
            weatherImages.All(image => image == weatherImages[0]), "The current weather and seven daily cards use the packaged Meteocons artwork.");
        Check(ForecastStatuses().Any(text => text.Contains("마지막 갱신")) == cachedForecast, "Only a successfully stored forecast has an update time.");
        Check(NamedButton(nativeWeather, "예보 다시 시도").IsEnabled, "The weather retry remains available after a failed retrieval.");
        clock.SetWidgetCollapsed(true);
        system.SetWidgetCollapsed(true);
        var initialTime = ClockTime();
        var initialSample = Text("system", "이 PC 측정");
        await Task.Delay(4250);
        Check(ClockTime() == initialTime && Text("system", "이 PC 측정") == initialSample,
            "Collapsing must stop local clock and system sampling timers.");
        clock.SetWidgetCollapsed(false);
        system.SetWidgetCollapsed(false);
        Check(ClockTime() != initialTime && Text("system", "이 PC 측정") != initialSample,
            "Expanding must refresh the clock and system information immediately.");
        var prefs = new GeuttunDeckStore(directory, FixtureUid, GeuttunDeckKind.XL);
        if (account)
        {
            Check(prefs.Read().ActivePageId == (phase == "offline-restore" ? "tools" : "home"), "Deck pages persist across offline processes.");
            if (phase == "offline-manage")
            {
                var xl = Find(WidgetEntry.ById("geuttun-xl")!);
                ClickButton(Visuals<Button>(xl).Single(button => AutomationProperties.GetAutomationId(button) == "GeuttunDeckSlot32"));
                await WaitFor(() => prefs.Read().ActivePageId == "tools", "The offline XL page key must work without a device.");
            }
            else
            {
                controller.ActivatePanel("main");
                var main = app.MainWindow;
                await WaitFor(() => Visuals<Button>(main).Any(button => button.IsVisible && Equals(button.Content, "로그아웃") && button.IsEnabled),
                    "The last local account must be able to sign out without network.");
                ClickButton(Visuals<Button>(main).Single(button => button.IsVisible && Equals(button.Content, "로그아웃")));
                await WaitFor(() => !File.Exists(Path.Combine(directory, "session.bin")) && app.Windows.OfType<ProPigWindow>()
                    .Count(window => window.IsDesktopWidget) == 1, "Logout must close account windows and restore the separate guest clock.");
                Check(Find(WidgetEntry.ById("clock")!).Content != clock.Content &&
                    LegacyWidgetFixtures.Catalog.ToRestore(store.ReadOrUpdate(), FixtureUid).ToHashSet().SetEquals(entries) &&
                    LegacyWidgetFixtures.Catalog.ToRestore(store.ReadOrUpdate(), "replacement-account").Count() == 0 &&
                    prefs.Read().ActivePageId == "tools" && new GeuttunDeckStore(directory, "replacement-account", GeuttunDeckKind.XL).Read().ActivePageId == "home",
                    "Guest and replacement accounts cannot inherit the last account's open windows or device preferences.");
            }
        }
        else
        {
            var guestDeck = Find(WidgetEntry.ById("geuttun-xl")!);
            Check(NamedButton(guestDeck, "키 편집").IsEnabled, "A guest can customize its local deck without an account.");
        }
        Console.WriteLine($"PASS packaged native renderers under blocked proxy: {(account ? "last account" : "guest")} {phase}");
        app.Shutdown();
    }

    private const string GuestMemoTitle = "그뚠뎃 메모장 전체 보기 위젯";
    private const string GuestTodoTitle = "그뚠뎃 할 일 일정표 전체 보기 위젯";
    private const string PcVisibilityTitle = "ProPig PC visibility fixture";
    private const string MiraSessionTitle = "ProPig MiraBox session fixture";
    private const string OfflineTodoTitle = "ProPig offline Todo fixture";
    private static readonly MemoWindowTarget[] RestartNotes = [new("restart-saved", false), new("restart-draft", true)];

    private static async Task CloseNote(ProPigWindow note)
    {
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        note.Closed += (_, _) => closed.TrySetResult();
        note.RequestClose();
        await closed.Task.WaitAsync(TimeSpan.FromSeconds(8));
    }

    private const string PcVisibilityHtml = """
        <!doctype html><script>
        const requestId = crypto.randomUUID();
        const bridge = chrome.webview;
        const receive = [];
        let captionOpenCount = 0;
        window.addEventListener('geuttun-pc-connection-settings', () => captionOpenCount++);
        const post = (type, fields) => bridge.postMessage({ type, version: 1, requestId, ...fields });
        bridge.addEventListener('message', ({data}) => {
            if (data.requestId !== requestId) return;
            if (data.type === 'workspace-session') window.sessionReady = data.customToken === 'fixture-session';
            else receive.push(data);
        });
        post('workspace-ready', {offlineTodo: window.__geuttunTodoCache === true, miraPresentation: true, miraSkinSurface: true, miraFluidLayout: true});
        </script>
        """;

    private const string GuestJournalHtml = """
        <!doctype html><main><textarea aria-label="로컬 기록"></textarea></main>
        <script>
        const bridge = chrome.webview, requestId = crypto.randomUUID();
        bridge.addEventListener('message', ({data}) => {
            if (data.requestId !== requestId) return;
            if (data.type === 'workspace-local') window.fixtureLocal = data.uid === null;
            if (data.type === 'workspace-session') window.fixtureSession = true;
        });
        const editor = document.querySelector('textarea');
        editor.value = localStorage.getItem('fixtureDraft') ?? '';
        editor.addEventListener('input', () => localStorage.setItem('fixtureDraft', editor.value));
        bridge.postMessage({type:'workspace-ready', version:1, requestId, localWorkspace:true});
        </script>
        """;

    private const string MemoHtml = """
        <!doctype html><html><head><title>Fixture</title></head><body><textarea data-memo-editor></textarea>
        <p data-widget-part="memo-editor-status">Status</p><script>
        const requestId = crypto.randomUUID(), bridge = chrome.webview, editor = document.querySelector('textarea');
        const noteId = new URLSearchParams(location.search).get('note'), key = 'saved:' + noteId;
        editor.value = localStorage.getItem(key) || '';
        window.flushStatus = 'saved';
        let modern = false;
        function post(type, fields) { bridge.postMessage({type, version: 1, requestId, ...fields}); }
        function report(status, title, hasAccountCopy, fields = {}) {
            modern = true;
            post('workspace-memo-state', {noteId, title, status, hasAccountCopy, ...fields});
        }
        bridge.addEventListener('message', ({data}) => {
            if (data.requestId !== requestId) return;
            if (data.type === 'workspace-session' && data.customToken === 'fixture-session') {
                window.sessionReady = true;
                post(noteId === 'signin-failure' ? 'workspace-sign-in-failed' : 'workspace-connected');
                if (noteId === 'retain-on-signout') {
                    window.flushStatus = 'draft';
                    report('local', '로컬 메모', false);
                }
            } else if (data.type === 'workspace-memo-show-recovery' && (data.noteId === undefined || data.noteId === noteId)) {
                window.recoveryOpened = true;
                if (modern) report('local', '복구 화면 확인', noteId !== 'retain-on-signout');
            } else if (data.type === 'workspace-memo-flush' && window.flushStatus) {
                if (!window.blockSave) localStorage.setItem(key, editor.value);
                post('workspace-memo-flushed', {attemptId: data.attemptId, status: window.blockSave ? 'blocked' : window.flushStatus});
            }
        });
        post('workspace-ready');
        </script></body></html>
        """;

    // Attach before the first navigation. Hosted runners can show an offline error page or keep retrying a blocked proxy.
    private static void ServeWidgetFixture(bool account, bool layoutMemoList = false)
    {
        EventManager.RegisterClassHandler(typeof(WebView2), FrameworkElement.LoadedEvent, new RoutedEventHandler((sender, _) =>
        {
            var view = (WebView2)sender;
            var title = Window.GetWindow(view)?.Title;
            var journalFixture = (!account && title is GuestMemoTitle or GuestTodoTitle) ||
                (layoutMemoList && title == GuestMemoTitle);
            if (title != OfflineTodoTitle && !journalFixture && !(account &&
                title?.EndsWith(" · 그뚠뎃 메모 위젯", StringComparison.Ordinal) == true)) return;
            var host = view.Parent as WidgetWebHost;
            var age = Stopwatch.StartNew();
            long? unloaded = null;
            view.Unloaded += (_, _) => unloaded = age.ElapsedMilliseconds;
            view.CoreWebView2InitializationCompleted += (_, ready) =>
            {
                if (!ready.IsSuccess)
                {
                    if (layoutMemoList && journalFixture && unloaded != null && !view.IsLoaded &&
                        host?.CanceledByDisposal(ready.InitializationException) == true)
                        Console.WriteLine($"INFO memo switched to local records, unloaded={unloaded}ms, disposed WebView2 canceled at {age.ElapsedMilliseconds}ms");
                    else Console.Error.WriteLine($"WebView2 initialization failed: {ready.InitializationException}");
                    return;
                }
                var core = view.CoreWebView2;
                core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.Document);
                core.WebResourceRequested += (_, request) =>
                {
                    var uri = request.Request.Uri;
                    var match = title switch
                    {
                        OfflineTodoTitle or GuestTodoTitle => uri == FirebaseHabits.WebOrigin + DesktopWorkspace.EntryPath(DesktopSurface.Todo),
                        GuestMemoTitle => uri == FirebaseHabits.WebOrigin + DesktopWorkspace.EntryPath(DesktopSurface.Memo),
                        _ => uri.StartsWith(FirebaseHabits.WebOrigin + "/propig/desktop/memo?note=", StringComparison.Ordinal),
                    };
                    if (!match) return;
                    var html = title == OfflineTodoTitle ? PcVisibilityHtml : journalFixture ? GuestJournalHtml : MemoHtml;
                    request.Response = core.Environment.CreateWebResourceResponse(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(html)), 200, "OK",
                        "Content-Type: text/html; charset=utf-8\r\nCache-Control: no-store");
                };
            };
        }));
    }

    private static async Task CheckCaptionClose(Application app, HabitApp controller, string directory)
    {
        void CheckHit(Button button)
        {
            Check(button.IsVisible && button.IsEnabled, "The widget action must be reachable.");
            var window = Window.GetWindow(button);
            window.UpdateLayout();
            var center = button.TranslatePoint(new Point(button.ActualWidth / 2, button.ActualHeight / 2), window);
            var hit = window.InputHitTest(center) as DependencyObject;
            Check(hit == button || hit != null && button.IsAncestorOf(hit),
                $"Button {AutomationProperties.GetName(button)} at {center} is obscured by {hit?.GetType().Name} in {window.ActualWidth} × {window.ActualHeight}.");
        }
        void Invoke(Button button)
        {
            CheckHit(button);
            ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)).Invoke();
        }
        void CloseCaption(ProPigWindow window) => Invoke(NamedButton(window, "닫기"));
        ProPigWindow OpenNote(string id)
        {
            var existing = app.Windows.OfType<ProPigWindow>().ToHashSet();
            controller.OpenMemoWindow(new(id, false));
            return app.Windows.OfType<ProPigWindow>().Single(window => !existing.Contains(window));
        }
        Button? Action(ProPigWindow window, string label) =>
            Visuals<Button>(window).SingleOrDefault(button => button.IsVisible && Equals(button.Content, label));

        var peer = OpenNote("peer");
        var failed = OpenNote("signin-failure");
        controller.ActivatePanel("main");
        var main = app.MainWindow;
        main.UpdateLayout();
        var manager = Visuals<WidgetManager>(main).Single(view => view.IsVisible);
        var search = Visuals<TextBox>(manager).Single();
        var openOnly = Visuals<CheckBox>(manager).Single(box => Equals(box.Content, "열린 위젯만"));
        openOnly.IsChecked = true;
        manager.Refresh();
        bool MemoCount(int value) => Visuals<TextBlock>(manager).Any(block => block.IsVisible && block.Text == $"개별 메모 {value}개");
        await WaitFor(() => MemoCount(2), "Both detached windows must be listed even when the memo launcher is closed.");
        var hide = NamedButton(main, "트레이로 숨기기");
        Check(Equals(hide.ToolTip, "트레이로 숨기기") && Equals(NamedButton(peer, "닫기").ToolTip, "닫기"), "Only the main caption should advertise hiding to tray.");
        Invoke(hide);
        await WaitFor(() => !main.IsVisible && peer.IsVisible && failed.IsVisible, "The main caption should hide only the catalog.");
        controller.ActivatePanel("main");
        main.UpdateLayout();
        await WaitFor(() => MemoView(failed).IsReady, "A missing local memo must reach the native fallback.");
        Check(!Visuals<TextBox>(MemoView(failed)).Any() && !Visuals<WebView2>(failed).Any(),
            "A missing memo must offer navigation without an editable body.");
        CloseCaption(failed);
        await WaitFor(() => !failed.IsVisible, "Caption close must dismiss a note that never became editable.", 6);
        var note = OpenNote("save-recovery");
        await WaitFor(() => MemoView(note).IsReady, "The native account editor should be ready.");
        var editor = MemoText(note);
        editor.Text = "회의 준비";
        await WaitFor(() => note.SurfaceName!.Contains("회의 준비"), "An edited title must reach the window caption.");
        controller.ActivatePanel("main");
        search.Text = "회의준비";
        await WaitFor(() => MemoCount(1), "Title search should isolate the matching note.");
        var find = NamedButton(manager, note.SurfaceName + " 창 찾기");
        note.SetWidgetCollapsed(true);
        note.WindowState = WindowState.Minimized;
        Invoke(find);
        await WaitFor(() => note.WindowState == WindowState.Normal && !note.IsWidgetCollapsed && note.IsActive,
            "Find should restore and activate the selected editor.");
        Check(!peer.IsWidgetCollapsed && peer.IsVisible && note.SurfaceName!.Contains("회의 준비"), "Find must reuse this window and retain its verified title.");
        search.Clear();
        note.Width = note.MinWidth;
        note.Height = note.MinHeight;
        note.SetWidgetCollapsed(true);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        var accountPath = new AccountMemoStore(directory, FixtureUid).FilePath;
        using (File.Open(accountPath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            editor.Text = "unsaved";
            CloseCaption(note);
            await WaitFor(() => Action(note, "저장 확인 없이 닫기…") != null, "A folded memo with a blocked write must reveal recovery.");
            Check(!note.IsWidgetCollapsed && peer.IsVisible && editor.Text == "unsaved",
                "Only the blocked editor should unfold with its text intact.");
        }
        CloseCaption(note);
        await WaitFor(() => !note.IsVisible, "A second caption close must save the preserved edit.");

        note = OpenNote("lost-editor");
        await WaitFor(() => MemoView(note).IsReady && MemoView(peer).IsReady, "Both account editors should be ready.");
        MemoText(note).Text = "장보기";
        MemoText(peer).Text = "장보기";
        await WaitFor(() => note.SurfaceName!.Contains("장보기") && peer.SurfaceName!.Contains("장보기"), "Both live titles should update.");
        Check(note.SurfaceName != peer.SurfaceName && MemoCount(2), "Notes with the same first line should keep distinct labels.");
        controller.ActivatePanel("main");
        var noteRow = Visuals<ListBoxItem>(manager).Single(row => row.Tag is WidgetEntry { IsMemoInstance: true } &&
            AutomationProperties.GetName(row).StartsWith(note.SurfaceName + " ·", StringComparison.Ordinal));
        var previousClose = NamedButton(noteRow, note.SurfaceName + " 닫기");
        ClickButton(previousClose);
        await WaitFor(() => !note.IsVisible, "The manager must save and close its targeted note.");
        Check(peer.IsVisible && MemoCount(1), "Only the closed note's manager row should disappear.");
        var replacement = OpenNote("lost-editor");
        ClickButton(previousClose);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Check(replacement.IsVisible && peer.IsVisible, "A stale manager action must never close a reopened window.");
        CloseCaption(replacement);
        await WaitFor(() => !replacement.IsVisible, "The replacement should close from its own caption.");
        CloseCaption(peer);
        await WaitFor(() => !peer.IsVisible, "The remaining editor must preserve and close from its own caption.");
        Check(!MemoCount(1) && !MemoCount(0), "The empty memo group should disappear.");
        Console.WriteLine("PASS native account memo catalog, title search, find, caption write failure and retry, and stale close isolation.");
        var layout = new WidgetLayoutStore(directory, null);
        foreach (var id in new[] { "memo-workspace", "todo-planner", "habit", "system", "clock" })
        {
            var entry = WidgetEntry.ById(id)!.Canonical;
            controller.ActivatePanel(id);
            var window = app.Windows.OfType<ProPigWindow>().Single(candidate => candidate.Title == entry.WidgetTitle);
            Check(LegacyWidgetFixtures.Catalog.ToRestore(layout.ReadOrUpdate(), FixtureUid).Contains(entry), "The open widget must be marked for restore: " + id);
            window.Width = window.MinWidth;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            CheckHit(NamedButton(window, "닫기"));
            window.SetWidgetCollapsed(true);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            CloseCaption(window);
            await WaitFor(() => !window.IsVisible, "Caption close must dismiss " + id);
            Check(!LegacyWidgetFixtures.Catalog.ToRestore(layout.ReadOrUpdate(), FixtureUid).Contains(entry), "A user-closed widget must not be restored: " + id);
        }
        Console.WriteLine("PASS caption close and removal from restart layout for memo list, to-do, habit, system and clock.");
    }

    private static async Task CheckMiraSession(string directory)
    {
        directory = Directory.CreateDirectory(Path.Combine(directory, "mira-session-fixture")).FullName;
        var fixture = JsonSerializer.SerializeToUtf8Bytes(new Session(FixtureUid, "unused-fixture"));
        File.WriteAllBytes(Path.Combine(directory, "session.bin"), ProtectedData.Protect(fixture, null, DataProtectionScope.CurrentUser));
        var firebase = new FirebaseHabits(directory);
        try { await firebase.RestoreAsync(); }
        catch (HttpRequestException) { }
        Check(firebase.Uid == FixtureUid, "MiraBox needs an isolated linked account.");
        var plugins = new MiraBoxSpecialChecks.Fixture(Path.Combine(directory, "special-keys"));
        using var codexPipe = plugins.Bridge();
        plugins.PublishCodex("submitted", "completed");
        var config = Directory.CreateDirectory(Path.Combine(directory, "config"));
        var ini = Path.Combine(config.FullName, "StreamDockConfig.ini");
        const string device = "[StreamDockCurrentDevice]\nDevice=XL\nXL\\SerialNumber=FIXTURE\n[XLFIXTUREDeviceConfig]\nsdProfileName=scene-01\n";
        File.WriteAllText(ini, device);
        var target = Directory.CreateDirectory(Path.Combine(directory, "launch-fixture")).FullName;
        for (var number = 18; number >= 1; number--)
        {
            var profile = Directory.CreateDirectory(Path.Combine(directory, "profiles", $"scene-{number:D2}.sdProfile"));
            var actions = new Dictionary<string, object>();
            if (number == 18)
            {
                actions["0,0"] = new { UUID = "com.hotspot.streamdock.system.open", Settings = new { path = target } };
                actions["1,0"] = new { UUID = "com.hotspot.streamdock.system.website",
                    Settings = new { path = "https://example.invalid/fixture", openInBrowser = true } };
                actions["2,0"] = actions["0,0"];
                actions["3,0"] = new { UUID = "com.hotspot.streamdock.system.open", Settings = new { path = Path.Combine(target, "gone.exe") } };
                actions["4,0"] = new { UUID = "com.hotspot.streamdock.system.hotkey" };
                actions["5,0"] = MiraBoxSpecialChecks.Fixture.Key(MiraBoxSpecialChecks.Notifications);
                actions["6,0"] = MiraBoxSpecialChecks.Fixture.Key(MiraBoxSpecialChecks.Compose);
            }
            var manifest = Path.Combine(profile.FullName, "manifest.json");
            if (number == 1)
            {
                const string activePage = "scene-01-second-page";
                var pageDirectory = Directory.CreateDirectory(Path.Combine(profile.FullName, "profiles", activePage + ".sdProfile"));
                File.WriteAllText(Path.Combine(pageDirectory.FullName, "manifest.json"), """{"Actions":{}}""");
                File.WriteAllText(manifest, JsonSerializer.Serialize(new
                {
                    DeviceUUID = "XL", DeviceSerialNumber = "FIXTURE", Name = "Scene 01", Actions = actions,
                    Pages = new { Current = activePage, Pages = new[] { "scene-01", activePage } }
                }));
            }
            else File.WriteAllText(manifest, JsonSerializer.Serialize(new
            {
                DeviceUUID = "XL", DeviceSerialNumber = "FIXTURE", Name = $"Scene {number:D2}", Actions = actions
            }));
        }
        var launches = new List<ProcessStartInfo>();
        var displays = Enumerable.Range(1, 7).Select(index =>
            new PcMiraBoxMonitor.Display(index.ToString("x32"), $"DISPLAY{index}", $"{index} · {(index == 1 ? "기본" : "왼쪽")}",
                index, Primary: index == 1)).ToArray();
        var placed = new TaskCompletionSource<bool>();
        var monitor = new PcMiraBoxMonitor(() => displays, _ => @"C:\fixture\msedge.exe", (request, screen, _) =>
        {
            launches.Add(request);
            Check(screen == displays[6], "Both renderers route to the persisted monitor.");
            return launches.Count == 1 ? placed.Task : Task.FromResult(true);
        });
        var approvals = new List<(int Index, string Label)>();
        using var hub = new PcWidgetHub(() => firebase.Uid, (_, _, _, _) => throw new InvalidOperationException("Fixture cannot write remotely."),
            () => [], (_, _) => throw new InvalidOperationException("Fixture cannot edit PC sharing."), _ => { }, CancellationToken.None,
            confirmMiraKey: (_, index, label) => { approvals.Add((index, label)); return true; });
        bool? deviceOnline = true;
        PcMiraBoxDevice.Reader? fixtureReader = null;
        var window = new ProPigWindow(MiraSessionTitle, 800, 520)
            { MinWidth = 240, MinHeight = 230, ShowActivated = false, ShowInTaskbar = false };
        using var native = new NativePcWidget(window, firebase, FixtureUid, DesktopSurface.MiraBox, hub,
            createMiraReader: preferences => fixtureReader = new(directory, _ => throw new InvalidOperationException("Unexpected shell dispatch."),
                local: true, presence: () => deviceOnline, preferences: preferences, special: plugins.Special), miraMonitor: monitor);
        window.Content = native.View;
        window.ApplyNativePresentation = native.View.ApplyPresentation;
        try
        {
            window.UseWidgetFrame();
            window.AddWidgetMenu(new WidgetEntry("legacy-xl-fixture", "MiraBox XL", DesktopSurface.MiraBox), () => { }, _ => { }, () => { }, () => { }, _ => { }, () => [], () => { });
            window.ApplyPresentation(new DesktopWidgetPlacement());
            window.Show();
            var local = Visuals<LocalPcWidgetView>(window).Single();
            await WaitFor(() => local.IsVisible && Visuals<Button>(local).Any(button => button.IsEnabled &&
                AutomationProperties.GetName(button) == "다음 프로필 목록"), "MiraBox fallback scene pager did not open.");
            Check(!Visuals<WebView2>(window).Any(), "The native MiraBox fixture must never create a web renderer.");
            var deviceSkin = Visuals<MiraBoxSkin>(local).Single();
            deviceOnline = false;
            local.Refresh();
            Check(deviceSkin.DevicePanel.IsVisible && deviceSkin.DevicePanel.IsEnabled && deviceSkin.StatusText.Text == "가상 모드",
                "A saved deck keeps its virtual controls and offers to open Stream Dock while disconnected.");
            deviceOnline = null;
            local.Refresh();
            Check(!deviceSkin.DevicePanel.IsVisible && deviceSkin.StatusText.Text == "가상 모드",
                "A saved deck remains usable when hardware presence is unknown.");
            deviceOnline = true;
            local.Refresh();
            window.UpdateLayout();
            bool ShowsLocation(string location) => Visuals<TextBlock>(local).Any(label => label.IsVisible &&
                (label.Text == location || label.ToolTip is string details && details.Split('\n').Contains(location)));
            async Task WaitForDeck(Func<bool> predicate, string message)
            {
                try { await WaitFor(predicate, message); }
                catch (InvalidOperationException error)
                {
                    var skin = Visuals<MiraBoxSkin>(window).Single();
                    var page = Visuals<TextBlock>(skin.Pages).Select(text => text.ToolTip as string).FirstOrDefault(s => s != null);
                    throw new InvalidOperationException($"{message} Local={local.IsVisible}, running={local.IsRunning}, page={page}, footer={skin.Footer.Text}.", error);
                }
            }
            bool HasIndicator<T>(string name) where T : Shapes.Shape =>
                Visuals<T>(NamedButton(local, name)).Any(shape => shape.IsVisible && shape.Fill != null && shape.ActualWidth > 0 && shape.ActualHeight > 0);
            const string activeLabel = "기기 활성 · Scene 01 · 2페이지";
            Check(ShowsLocation("위젯 표시 · Scene 01 · 2 / 2 페이지") && ShowsLocation(activeLabel) &&
                HasIndicator<Shapes.Rectangle>("Scene 01 · 선택됨 · 기기 활성") && HasIndicator<Shapes.Ellipse>("Scene 01 · 선택됨 · 기기 활성"),
                "While following the XL, its tab shows the selected underline and the device-active dot together.");
            ClickButton(NamedButton(local, "이전 페이지"));
            await WaitForDeck(() => ShowsLocation("위젯 표시 · Scene 01 · 1 / 2 페이지"), "Local browsing did not select the first page.");
            ClickButton(NamedButton(local, "Scene 02"));
            await WaitFor(() => ShowsLocation("위젯 표시 · Scene 02 · 1 / 1 페이지"), "Local browsing did not change profiles.");
            ClickButton(NamedButton(local, "Scene 01 · 기기 활성"));
            await WaitFor(() => ShowsLocation("위젯 표시 · Scene 01 · 1 / 2 페이지") && ShowsLocation(activeLabel),
                "Returning to a profile restores its locally browsed page while the hardware stays on its own page.");
            ClickButton(NamedButton(local, "기기 활성 페이지로 돌아가기"));
            await WaitFor(() => ShowsLocation("위젯 표시 · Scene 01 · 2 / 2 페이지"), "Follow must clear the local choice on the device profile.");
            ClickButton(NamedButton(local, "Scene 02"));
            await WaitFor(() => ShowsLocation("위젯 표시 · Scene 02 · 1 / 1 페이지") && ShowsLocation(activeLabel) &&
                HasIndicator<Shapes.Rectangle>("Scene 02 · 선택됨") && HasIndicator<Shapes.Ellipse>("Scene 01 · 기기 활성"),
                "The fallback shows the pinned scene and page and the different active scene and page with their indicators.");
            Check(!HasIndicator<Shapes.Ellipse>("Scene 02 · 선택됨") && !HasIndicator<Shapes.Rectangle>("Scene 01 · 기기 활성"),
                "The underline only marks the pinned profile and the dot only marks the active device profile.");
            ClickButton(NamedButton(local, "다음 프로필 목록"));
            Check(NamedButton(local, "Scene 02 · 선택됨").IsVisible && NamedButton(local, "Scene 06").IsVisible,
                "One step reveals profiles 2–6 without selecting or switching the hardware.");
            for (var step = 1; step < 13; step++) ClickButton(NamedButton(local, "다음 프로필 목록"));
            await WaitFor(() => !local.IsRunning && NamedButton(local, "Scene 18").IsEnabled, "Scene 18 must be ready for input.");
            ClickButton(NamedButton(local, "Scene 18"));
            await WaitForDeck(() =>
            {
                window.UpdateLayout();
                return ShowsLocation("위젯 표시 · Scene 18 · 1 / 1 페이지") && ShowsLocation(activeLabel) &&
                    HasIndicator<Shapes.Rectangle>("Scene 18 · 선택됨");
            }, "The WPF pager keeps both locations visible when the active tab is off-screen.");
            var webKey = NamedButton(local, "2 · example.invalid");
            var missingKey = NamedButton(local, "4 · 앱");
            var hardwareKey = NamedButton(local, "5 · 단축키");
            Check(webKey.IsEnabled &&
                !missingKey.IsEnabled && ToolTipService.GetShowOnDisabled(missingKey) &&
                AutomationProperties.GetHelpText(missingKey) == PcMiraBoxDevice.Reader.LocalTargetUnavailable &&
                !hardwareKey.IsEnabled && ToolTipService.GetShowOnDisabled(hardwareKey) &&
                AutomationProperties.GetHelpText(hardwareKey) == "실물 MiraBox에서 실행할 수 있습니다.",
                "The fallback keeps individual key reasons available without adding extra lines to the keypad.");
            var grid = Visuals<System.Windows.Controls.Primitives.UniformGrid>(local).Single(item => item.Children.Count == 32);
            Check(grid.Columns == 8 && grid.Rows == 4 && grid.Children[31] is Border { Child: TextBlock { Text: "·" } } &&
                AutomationProperties.GetAutomationId((Button)grid.Children[1]) == "mira-key-1",
                "The fallback preserves the positions of all 32 slots, including empty slots.");
            await CheckMiraLayout(window, Visuals<MiraBoxSkin>(local).Single());
            Check(ShowsLocation("실행 화면 · 1 · 기본 (자동)") &&
                !Visuals<Button>(local).Any(button => AutomationProperties.GetName(button) == "7 · 왼쪽"),
                "The WPF monitor selector shows the automatic target and five options per page.");
            var firstMonitor = NamedButton(local, "2 · 왼쪽");
            firstMonitor.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,
                PresentationSource.FromVisual(firstMonitor)!, Environment.TickCount, System.Windows.Input.Key.PageDown)
                { RoutedEvent = System.Windows.Input.Keyboard.PreviewKeyDownEvent });
            Check(Visuals<Button>(local).Any(button => AutomationProperties.GetName(button) == "7 · 왼쪽"),
                "Page Down reveals the next monitor page with keyboard navigation.");
            ClickButton(NamedButton(local, "이전 모니터 목록"));
            ClickButton(NamedButton(local, "다음 모니터 목록"));
            ClickButton(NamedButton(local, "7 · 왼쪽"));
            await WaitFor(() => ShowsLocation("실행 화면 · 7 · 왼쪽 (선택됨)"), "The WPF monitor selection was not applied.");
            ClickButton(NamedButton(local, "1 · launch-fixture"));
            await WaitFor(() => launches.Count == 1, "The WPF fallback did not dispatch the pinned folder.");
            var pressedKey = NamedButton(local, "1 · launch-fixture");
            var otherKey = NamedButton(local, "3 · launch-fixture");
            Check(pressedKey.Cursor == System.Windows.Input.Cursors.Wait && otherKey.IsEnabled &&
                otherKey.Cursor != System.Windows.Input.Cursors.Wait && launches[0].Arguments == $"/n,\"{target}\"",
                "The WPF action tracks the exact folder and only the pressed key is pending.");
            ClickButton(otherKey);
            Check(launches.Count == 1, "A second WPF key cannot launch while the first request is pending.");
            placed.SetResult(true);
            await WaitFor(() => ShowsLocation("1 · launch-fixture · 7 · 왼쪽에서 창을 확인했습니다."), "The WPF fallback did not show the key and result.");
            Check(NamedButton(local, "7 · 작성창 · 완료").IsEnabled, "The signed-in WPF fallback shows the safe Codex completion state.");
            ClickButton(NamedButton(local, "6 · 알림 3"));
            await WaitFor(() => plugins.Launches.Count == 1 && !local.IsRunning, "The WPF fallback did not complete the GitHub launcher fixture.");
            Check(approvals.SequenceEqual([(5, "GitHub · 알림")]) && plugins.Launches[0].Environment["MIRABOX_TARGET_DISPLAY"] == "DISPLAY7",
                "The WPF GitHub key confirms and resolves the persisted monitor.");
            ClickButton(NamedButton(local, "2 · example.invalid"));
            await WaitFor(() => launches.Count == 2 && !local.IsRunning, "The bundled widget did not open the registered web key.");
            Check(launches[1].ArgumentList.SequenceEqual(["--new-window", "https://example.invalid/fixture"]),
                "The bundled renderer opens the validated pinned web key on the selected monitor.");

            var lastLayout = fixtureReader!.ReadLocal(includeArt: true).LayoutId!.Value;
            ClickButton(NamedButton(local, "2 · example.invalid"));
            await WaitFor(() => launches.Count == 3 && !local.IsRunning, "The native widget can repeat a valid action after its previous action finishes.");
            var pipeResult = plugins.Respond(codexPipe, "DISPLAY7", "trust");
            ClickButton(NamedButton(local, "7 · 작성창 · 완료"));
            await pipeResult.WaitAsync(TimeSpan.FromSeconds(8));
            await WaitFor(() => !local.IsRunning && Visuals<TextBlock>(local).Any(block =>
                block.Text.Contains("신뢰") || block.ToolTip is string tip && tip.Contains("신뢰")), "The native Codex key reports trust approval required.");
            Check(approvals.SequenceEqual([(5, "GitHub · 알림"), (6, "Codex · 작성창 포커스")]),
                "Native Codex retains the action confirmation gate.");
            ClickButton(NamedButton(local, "기기 활성 페이지로 돌아가기"));
            await WaitForDeck(() => ShowsLocation("위젯 표시 · Scene 01 · 2 / 2 페이지"), "Following returns to the active hardware page.");
            await hub.PressLocalMiraKey(fixtureReader, window, lastLayout, 0, () => true, monitor, displays[6].Id);
            Check(launches.Count == 3 && File.ReadAllText(ini) == device &&
                new PcMiraBoxPreferenceStore(directory, FixtureUid).Read() is { SyncDevice: false, PinnedScenes.Count: 0 },
                "Follow active clears the pin and rejects its old key without changing hardware state.");
            File.WriteAllText(ini, "[StreamDockCurrentDevice]\nDevice=Mini\n");
            local.Refresh();
            await WaitFor(() => !deviceSkin.Keys.Children.OfType<Button>().Any(button => button.IsEnabled),
                "Unsupported hardware must disable every mapped logical key.");
            Console.WriteLine("PASS native MiraBox monitor routing, confirmations, plugin states, single-key feedback and retired pin rejection.");
        }
        finally { window.Close(); }
    }

    private static async Task CheckOfflineTodo(string directory, bool legacy = false)
    {
        if (!legacy)
        {
            var previous = Directory.CreateDirectory(Path.Combine(directory, "legacy-todo-fixture")).FullName;
            File.Copy(Path.Combine(directory, "session.bin"), Path.Combine(previous, "session.bin"));
            await CheckOfflineTodo(previous, legacy: true);
        }
        var storage = DesktopWorkspace.StorageFor(DesktopSurface.Todo, FixtureUid);
        if (legacy) Directory.CreateDirectory(Path.Combine(directory, storage.Folder, "EBWebView", "WV2Profile_" + storage.Profile));
        var expectedFolder = Path.Combine(directory, legacy ? storage.Folder : "WidgetBrowser");
        var expectedProfile = legacy ? storage.Profile : storage.Folder + "-" + storage.Profile;
        var firebase = new FirebaseHabits(directory);
        try { await firebase.RestoreAsync(); }
        catch (HttpRequestException) { }
        Check(firebase.Uid == FixtureUid, "The offline Todo fixture must have a protected local account.");

        using var workspace = new DesktopWorkspace(firebase, FixtureUid, DesktopSurface.Todo, () => { }, () => Task.CompletedTask,
            createWorkspaceSession: (_, _) => Task.FromException<string>(new HttpRequestException("Fixture transport unavailable.")));
        var window = new ProPigWindow(OfflineTodoTitle, 330, 430) { Content = workspace, ShowActivated = false, ShowInTaskbar = false };
        try
        {
            window.Show();
            var view = Visuals<WebView2>(window).Single();
            var deadline = DateTime.UtcNow.AddSeconds(15);
            while (DateTime.UtcNow < deadline)
            {
                if (view.CoreWebView2 is { } core && await core.ExecuteScriptAsync(
                        "window.__geuttunTodoCache === true && receive.at(-1)?.type === 'workspace-todo-offline'") == "true")
                {
                    Check(view.IsVisible && !core.Profile.IsInPrivateModeEnabled &&
                        core.Profile.ProfileName == expectedProfile && StringComparer.OrdinalIgnoreCase.Equals(core.Environment.UserDataFolder, expectedFolder),
                        "The offline Todo renderer uses the expected shared or preserved legacy account profile.");
                    Check(await core.ExecuteScriptAsync(
                        $"receive.at(-1).uid === '{FixtureUid}' && !window.sessionReady") == "true",
                        "Offline view receives the current native account without a Firebase credential.");
                    Console.WriteLine($"PASS native cold Todo launch with unavailable transport in {(legacy ? "the installed legacy" : "the shared")} profile.");
                    return;
                }
                await Task.Delay(50);
            }
            throw new InvalidOperationException("The exact Todo renderer did not receive the offline response.");
        }
        finally { window.Close(); }
    }

    private static async Task CheckPcVisibility(string directory)
    {
        var firebase = new FirebaseHabits(directory);
        try { await firebase.RestoreAsync(); }
        catch (HttpRequestException) { }
        Check(firebase.Uid == FixtureUid, "The combined clock must use the isolated account.");
        using var hub = new PcWidgetHub(() => FixtureUid, (_, _, _, _) => throw new InvalidOperationException("Fixture cannot write remotely."),
            () => [], (_, _) => throw new InvalidOperationException("Fixture cannot change sharing."), _ => { }, CancellationToken.None);
        var window = new ProPigWindow(PcVisibilityTitle, 360, 340) { ShowActivated = false, ShowInTaskbar = false };
        using var native = new NativePcWidget(window, firebase, FixtureUid, DesktopSurface.Clock, hub);
        window.Content = native.View;
        window.ApplyNativePresentation = native.View.ApplyPresentation;
        try
        {
            window.UseWidgetFrame();
            window.Show();
            var local = native.View;
            await WaitFor(() => local.IsVisible && Visuals<Button>(local).Any(b => AutomationProperties.GetAutomationId(b) == "ClockCalendarToggle"),
                "A new clock opens with its month picker accessible.");
            Check(!Visuals<NativeCalendar>(local).Any(c => c.IsVisible), "Compact mode initially omits the month grid.");
            Visuals<Button>(local).Single(b => AutomationProperties.GetAutomationId(b) == "ClockCalendarToggle")
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitFor(() => local.IsVisible && Visuals<NativeCalendar>(local).SingleOrDefault()?.IsVisible == true,
                "The combined clock must render its native calendar.");
            Check(!Visuals<WebView2>(window).Any(), "A resident clock must never create a browser or message bridge.");
            window.SetWidgetCollapsed(true);
            Check(!local.IsVisible, "The full clock and calendar fold together.");
            window.SetWidgetCollapsed(false);
            native.View.OpenSettings();
            window.UpdateLayout();
            Check(local.IsVisible && Visuals<Expander>(local).Any(expander => expander.IsVisible && expander.IsExpanded),
                "The native connection settings remain reachable after expansion.");
            Console.WriteLine("PASS unified clock visibility, native calendar and connection settings.");
        }
        finally { window.Close(); }
        await CheckPublicCalendarNavigation(directory);
    }

    private const string CalendarPage = FirebaseHabits.WebOrigin + "/propig/desktop/pc-widgets?public=calendar";

    private static async Task CheckPublicCalendarNavigation(string directory)
    {
        const string title = "Public calendar navigation fixture";
        EventManager.RegisterClassHandler(typeof(WebView2), FrameworkElement.LoadedEvent, new RoutedEventHandler((sender, _) =>
        {
            var view = (WebView2)sender;
            if (Window.GetWindow(view)?.Title != title) return;
            view.CoreWebView2InitializationCompleted += (_, ready) =>
            {
                if (!ready.IsSuccess) return;
                var core = view.CoreWebView2;
                core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.Document);
                core.WebResourceRequested += (_, request) =>
                {
                    if (request.Request.Uri == CalendarPage) request.Response = core.Environment.CreateWebResourceResponse(
                        new MemoryStream(System.Text.Encoding.UTF8.GetBytes("<!doctype html><main>Calendar fixture</main>")), 200, "OK",
                        "Content-Type: text/html; charset=utf-8\r\nCache-Control: no-store");
                };
            };
        }));
        using var renderer = new PublicWidgetView(DesktopSurface.Calendar, "달력", directory, () => { });
        var window = new ProPigWindow(title, 350, 390) { Content = renderer, ShowActivated = false, ShowInTaskbar = false };
        try
        {
            window.UseWidgetFrame();
            window.Show();
            var view = Visuals<WebView2>(window).Single();
            await WaitFor(() => view.IsVisible && view.CoreWebView2?.Source == CalendarPage, "The public calendar fixture renders its exact document.");
            var core = view.CoreWebView2;
            Check(!core.Settings.IsWebMessageEnabled && !core.Settings.AreHostObjectsAllowed && core.Profile.IsInPrivateModeEnabled,
                "The public calendar starts in guest isolation and exposes no native command bridge.");
            core.Navigate("https://example.invalid/outside");
            await Task.Delay(200);
            Check(WidgetWebHost.IsEntry(new Uri(CalendarPage), core.Source), "A foreign top-level URL cannot replace the public calendar.");
            Console.WriteLine("PASS compatibility public calendar WebView without native privileges, foreign document rejection.");
        }
        finally { window.Close(); }
    }

    private static async Task CheckMiraLayout(ProPigWindow window, MiraBoxSkin skin)
    {
        Rect Bounds(FrameworkElement element) => element.TransformToAncestor(skin).TransformBounds(new Rect(element.RenderSize));
        var sizes = new[] { new Size(900, 680), new Size(900, 320), new Size(360, 620), new Size(240, 230), new Size(800, 520) };
        foreach (var size in sizes)
        {
            window.Width = size.Width;
            window.Height = size.Height;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            window.UpdateLayout();
            var extent = skin.RenderSize;
            var first = Bounds((FrameworkElement)skin.Keys.Children[0]);
            var last = Bounds((FrameworkElement)skin.Keys.Children[31]);
            var monitors = Bounds(skin.Monitors);
            var footer = Bounds(skin.Footer);
            Check(Math.Abs(window.ActualWidth - extent.Width) < 27 && Math.Abs(window.ActualHeight - extent.Height) < 56,
                $"The dedicated skin must fill the native client at {size}, actual {extent}.");
            Check(first.Left is >= 0 and < 12 && extent.Width - last.Right is >= -1 and < 12 &&
                last.Height > 12 && last.Width > 12 && last.Bottom <= monitors.Top + 1 && monitors.Top - last.Bottom < 14 &&
                footer.Top >= monitors.Bottom - 1 && extent.Height - footer.Bottom is >= -1 and < 12,
                $"The XL keys must reach both sides and meet the monitor row and footer at {size}: {first}; {last}; {monitors}; {footer}.");
            foreach (var button in new[] { skin.Follow, skin.Reload, (Button)skin.Keys.Children[1] })
            {
                var bounds = Bounds(button);
                var hit = skin.InputHitTest(new Point(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2)) as DependencyObject;
                Check(hit != null && (hit == button || button.IsAncestorOf(hit)), $"Unreachable {AutomationProperties.GetName(button)} at {size}.");
            }
            var source = (HwndSource)PresentationSource.FromVisual(window)!;
            Check(source.CompositionTarget.BackgroundColor == Color.FromRgb(20, 33, 49),
                $"The window corners must use the MiraBox surface at {size}, found {source.CompositionTarget.BackgroundColor}.");
        }
    }

    private static void CheckResizeFrame(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        var w = window.ActualWidth;
        var h = window.ActualHeight;
        (double x, double y, int hit)[] points =
        [
            (4, h / 2, 10), (w - 4, h / 2, 11), (w / 2, 4, 12), (w / 2, h - 4, 15),
            (4, 4, 13), (w - 4, 4, 14), (4, h - 4, 16), (w - 4, h - 4, 17),
            (w - 14, h - 10, 17) // The visible grip also works inside the standard resize border.
        ];
        foreach (var (x, y, hit) in points)
        {
            var screen = window.PointToScreen(new Point(x, y));
            var position = ((int)screen.Y << 16) | ((int)screen.X & 0xffff);
            var actual = SendMessage(hwnd, 0x0084, 0, position); // WM_NCHITTEST
            Check(actual == hit, $"Resize point ({x}, {y}) returned {actual} instead of {hit}.");
        }
    }

    private static async Task CheckLayoutEditing(WidgetManager manager, HabitApp controller, ProPigWindow clock,
        ProPigWindow other, string otherId, string thirdId, string thirdLabel, string directory)
    {
        var store = new WidgetLayoutStore(directory, null);
        Button Button(string label) => Visuals<Button>(manager).Single(button => Equals(button.Content, label));
        static Rect Saved(DesktopLayout layout, string id)
        {
            var p = layout.Placement(id);
            return new Rect(p.Left!.Value, p.Top!.Value, p.Width!.Value, p.Height!.Value);
        }
        static bool Same(Rect a, Rect b) => (a.TopLeft - b.TopLeft).Length < 2 &&
            Math.Abs(a.Width - b.Width) < 1 && Math.Abs(a.Height - b.Height) < 1;
        var edit = Button("배치 편집");
        var done = Button("배치 완료");
        var cancel = Button("취소");
        other.Left = other.MonitorWorkArea().Left + 36;
        other.Top = other.MonitorWorkArea().Top + 40;
        var start = clock.WidgetBounds;
        var otherStart = other.WidgetBounds;
        ClickButton(edit);
        Check(clock.IsEditingLayout && other.IsEditingLayout && done.IsVisible, "Edit must reach every live window.");
        clock.SetWidgetCollapsed(true);
        var preset = clock.ContextMenu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "창 크기"))
            .Items.OfType<MenuItem>().Single(item => Equals(item.Header, "넓게"));
        preset.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, preset));
        other.Width += 33;
        clock.Left += clock.Left > clock.MonitorWorkArea().Left + 100 ? -24 : 24;
        SendMessage(new WindowInteropHelper(clock).Handle, 0x0232, 0, 0); // Native drag exit.
        ProPigWindow.ToggleWidgetPinCommand.Execute(null, other);
        await Task.Delay(650);
        var during = store.ReadOrUpdate();
        Check(Same(Saved(during, "clock"), start) && Same(Saved(during, otherId), otherStart) && other.Topmost,
            "Preset, native drag exit, timer and explicit option save must not write draft bounds.");
        ClickButton(cancel);
        Check(clock.IsWidgetCollapsed && !clock.IsEditingLayout && other.Topmost &&
            Same(clock.WidgetBounds, start) && Same(other.WidgetBounds, otherStart),
            "Cancel restores only geometry, including the folded window's expanded dimensions.");
        ProPigWindow.ToggleWidgetPinCommand.Execute(null, other);
        ClickButton(edit);
        preset.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, preset));
        other.Width += 57;
        var changed = clock.WidgetBounds;
        var otherChanged = other.WidgetBounds;
        store.ReadOrUpdate(layout => layout.Placement("guide").ScalePercent = 115);
        ClickButton(done);
        var committed = store.ReadOrUpdate();
        Check(Same(Saved(committed, "clock"), changed) && Same(Saved(committed, otherId), otherChanged) &&
            committed.Placement("clock").MonitorAnchor?.IsValid == true && committed.Placement("guide").ScalePercent == 115,
            "Done merges just the changed anchored rectangles, including expanded height.");
        clock.SetWidgetCollapsed(false);
        ClickButton(edit);
        controller.ActivatePanel(thirdId);
        var third = Application.Current.Windows.OfType<ProPigWindow>().Single(w => w.SurfaceName == thirdLabel);
        Check(third.IsEditingLayout, "A newly opened widget joins an active layout edit.");
        third.Width += 27;
        third.RequestClose();
        other.Width += 45;
        Application.Current.MainWindow.Close();
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Check(!other.IsEditingLayout && Same(other.WidgetBounds, otherChanged) && !third.IsLoaded &&
            !Application.Current.Windows.OfType<ProPigWindow>().Any(w => w.SurfaceName == thirdLabel),
            $"Manager close must cancel the draft: editing={other.IsEditingLayout}, geometry={other.WidgetBounds}, expected={otherChanged}, {thirdId} loaded={third.IsLoaded}.");
        controller.ActivatePanel("main");
        Console.WriteLine("PASS WPF draft isolation across timer/native/setting saves, folded multi-window commit, cancel and manager close.");
    }

    private static async Task CheckNativeClockPresentation(Window window, Action restoreForecast)
    {
        window.UpdateLayout();
        var local = Visuals<LocalPcWidgetView>(window).Single();
        var nativeWeather = Visuals<NativeWeatherPanel>(local).Single();
        Check(!Visuals<WebView2>(window).Any() && nativeWeather.IsVisible, "The clock must use its retained native weather panel.");
        Check(Visuals<StackPanel>(local).Any(panel => panel.LayoutTransform is ScaleTransform { ScaleX: 1.25, ScaleY: 1.25 }),
            "The native content applies the saved 125% scale.");
        var row = Visuals<UniformGrid>(nativeWeather).Single();
        Check(!row.IsVisible && Visuals<Button>(nativeWeather).Any(button => AutomationProperties.GetName(button) is "날씨 새로고침" or "예보 다시 시도"),
            "The rule hides only the forecast, leaving current weather and its update.");
        var city = Visuals<ComboBox>(nativeWeather).Single();
        var selection = city.SelectedItem;
        var previousWidth = window.Width;
        foreach (var width in new[] { 240d, Math.Min(650, SystemParameters.WorkArea.Width), previousWidth })
        {
            window.Width = width;
            window.UpdateLayout();
            CheckResizeFrame(window);
        }
        restoreForecast();
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Check(row.IsVisible && row.Rows == 1 && row.Columns == 7 && row.Children.Count == 7 &&
            ReferenceEquals(city.SelectedItem, selection), "Resizing and display changes retain the city and restore one seven-day row.");
        Console.WriteLine("PASS native clock resize edges and grip, scale, selected city, and live forecast settings.");
    }

    private static async Task CheckHabitUndo(Application app, HabitApp controller, string directory)
    {
        controller.ActivatePanel("habit");
        var window = app.Windows.OfType<ProPigWindow>().Single(w => w.SurfaceName == WidgetEntry.HabitTracker.Label);
        window.Width = window.MinWidth;
        window.Height = window.MinHeight;
        window.Activate();
        window.UpdateLayout();
        var day = FirebaseHabits.Today;
        bool Saved() => HabitLedger.Rows(new HabitLedger(directory, null).Read(), [day])[day].Single().Checked;
        CheckBox? Row() => Visuals<CheckBox>(window).SingleOrDefault(box => AutomationProperties.GetName(box).Contains("물 한 잔"));
        await WaitFor(() => Row() is { IsEnabled: true, IsChecked: false }, "The guest habit must be ready.");
        var row = Row()!;
        row.IsChecked = true;
        row.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, row));
        await WaitFor(() => Visuals<CompletionUndoBar>(window).Any(bar => bar.IsVisible), "Completing a habit must offer undo.");
        var undo = NamedButton(window, "물 한 잔 완료 되돌리기");
        Check(Saved() && Row() == null && undo.IsVisible, "The hidden completed row must remain reversible.");
        undo.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, undo));
        await WaitFor(() => Row() is { IsChecked: false, IsKeyboardFocused: true }, "Undo must focus the restored habit.");
        Check(!Saved() && !undo.IsVisible, "Undo must survive reading the guest journal again.");
        Console.WriteLine("PASS guest habit undo: hidden completion, minimum size, journal round trip and focus.");
    }

    private static async Task CheckGuestPersonalWindows(Application app, HabitApp controller)
    {
        const string habitsTitle = "그뚠뎃 습관 트래커 위젯";
        foreach (var (entry, title) in new[] { ("memo-workspace", GuestMemoTitle), ("todo-planner", GuestTodoTitle), ("habit", habitsTitle) })
        {
            controller.ActivatePanel(entry);
            var window = app.Windows.OfType<ProPigWindow>().Single(candidate => candidate.Title == title);
            try
            {
                window.UpdateLayout();
                Check(window.IsVisible && new WindowInteropHelper(window).Handle != 0, "A guest must be able to open " + entry);
                if (entry == "habit")
                {
                    Check(!Visuals<WebView2>(window).Any() && Visuals<ScrollViewer>(window).Any() &&
                        Visuals<CompletionUndoBar>(window).Count() == 1, "Guest habits remain a local WPF view with undo.");
                    continue;
                }
                if (entry == "memo-workspace")
                {
                    await WaitFor(() => Visuals<NativeMemo>(window).Single().IsReady, "The native guest launcher must start offline.");
                    Check(!Visuals<WebView2>(window).Any(), "The guest memo launcher must not host a WebView.");
                    continue;
                }
                await WaitFor(() => Visuals<NativeTodo>(window).Single().IsReady, "Native guest Todo must start offline.");
                Check(!Visuals<WebView2>(window).Any(), "Quick Todo should render in WPF.");
            }
            finally { window.RequestClose(); }
        }
        Console.WriteLine("PASS offline native guest memo, habits, and Quick Todo.");
    }

    private static async Task Exercise(Application app, HabitApp controller, string phase, string directory, bool account)
    {
        var main = app.MainWindow;
        Window? Find(string title) => app.Windows.Cast<Window>().SingleOrDefault(w => w.Title == title);
        Window? Clock() => Find("그뚠뎃 시계·날씨·달력 위젯");
        Window? Calculator() => Find("그뚠뎃 계산기 위젯");
        var secondLabel = account ? "시스템 정보" : "계산기";
        var secondId = account ? "system" : "calculator";
        Window? SecondWindow() => Find($"그뚠뎃 {secondLabel} 위젯");
        var thirdLabel = account ? "AI 사용량" : "시스템 정보";
        var thirdId = account ? "usage" : "system";
        Window? ThirdWindow() => Find($"그뚠뎃 {thirdLabel} 위젯");
        var rectanglesFile = Path.Combine(directory, "test-rectangles.json");
        static int[] PixelBounds(Window window)
        {
            var origin = window.PointToScreen(new Point(0, 0));
            var end = window.PointToScreen(new Point(window.ActualWidth, window.ActualHeight));
            return [(int)origin.X, (int)origin.Y, (int)(end.X - origin.X), (int)(end.Y - origin.Y)];
        }
        HashSet<string> Active()
        {
            var saved = new WidgetLayoutStore(directory, null).ReadOrUpdate();
            return account ? saved.OpenWidgets[FixtureUid] : saved.GuestWidgets;
        }
        static void Click(MenuItem item) => item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, item));
        static void Press(ButtonBase button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, button));
        static void SettingsTab(Window editor, string name)
        {
            editor.UpdateLayout();
            var tabs = Visuals<TabControl>(editor).Single();
            tabs.SelectedItem = tabs.Items.Cast<TabItem>().Single(tab => Equals(tab.Header, name));
            editor.UpdateLayout();
        }
        static CheckBox DisplayOption(Window editor, string name) =>
            Visuals<CheckBox>(editor).Single(button => AutomationProperties.GetName(button) == name);
        static void Display(Window editor, string name, bool show)
        {
            var option = DisplayOption(editor, name);
            option.IsChecked = show;
            Press(option);
        }
        if (phase == "manage")
        {
            if (account)
            {
                await CheckPcVisibility(directory);
                await CheckOfflineTodo(directory);
            }
            else await CheckGuestPersonalWindows(app, controller);
            main.UpdateLayout();
            var manager = Visuals<WidgetManager>(main).Single(control => control.IsVisible);
            var list = Visuals<ListBox>(manager).Single();
            Check(main.IsVisible && !Visuals<WebView2>(main).Any(), "Normal launch opens My Widgets without creating the web dashboard.");
            if (!account)
            {
                controller.ActivatePanel("settings/usage");
                Check(Find("AI 사용량 · 위젯 설정") == null, "A signed-out launch must not open a private widget's settings.");
            }
            controller.ActivatePanel("settings/system");
            var pcSettings = Find("시스템 정보 · 위젯 설정");
            Check(pcSettings is { IsVisible: true } && pcSettings.Owner == main && Find("그뚠뎃 시스템 정보 위젯") == null,
                "The PC settings link must open the correct editor without opening the widget.");
            if (account)
            {
                pcSettings!.UpdateLayout();
                Check(Visuals<TabControl>(pcSettings).Single().SelectedItem is TabItem { Header: "표시 항목" } &&
                    DisplayOption(pcSettings, "메인보드").IsVisible, "Widget Settings must open directly at the display controls.");
                SettingsTab(pcSettings, "모양");
                var colors = Visuals<RadioButton>(pcSettings).ToArray();
                var mica = colors.Single(button => button.GroupName == "WidgetBackdrop" && Equals(button.Content, "Mica"));
                var solid = colors.Single(button => button.GroupName == "WidgetBackdrop" && Equals(button.Content, "기본"));
                RadioButton Opacity(string label) => colors.Single(button =>
                    button.GroupName == "WidgetOpacity" && Equals(button.Content, label));
                if (mica.IsEnabled)
                {
                    Press(mica);
                    Check(mica.IsChecked == true && Opacity("100%").IsChecked == true, "Mica switches to full opacity.");
                    Check(Visuals<TextBlock>(pcSettings).Any(block => block.Text == "Mica · 불투명도 100%"),
                        "The appearance pane must say which backdrop and opacity are selected.");
                    Press(Opacity("85%"));
                    Check(solid.IsChecked == true && Opacity("85%").IsChecked == true, "85 percent switches to the base background.");
                    Press(solid);
                    Check(Opacity("85%").IsChecked == true, "Selecting the basic background must preserve a working opacity value.");
                    Press(Opacity("100%"));
                    Check(solid.IsChecked == true, "Increasing opacity alone must keep the base background.");
                }
                SettingsTab(pcSettings, "표시 항목");
                var ramDetails = DisplayOption(pcSettings, "RAM 종류·용량·속도");
                Check(ramDetails.Margin.Left > DisplayOption(pcSettings, "메모리").Margin.Left,
                    "RAM details should appear visibly nested below memory.");
                Display(pcSettings, "RAM 종류·용량·속도", false);
                Display(pcSettings, "메모리", false);
                Check(!ramDetails.IsEnabled, "RAM details belong to the memory section.");
                Display(pcSettings, "메모리", true);
                Check(ramDetails.IsEnabled && ramDetails.IsChecked == false, "Keep the RAM details preference after re-enabling memory.");
                Display(pcSettings, "메인보드", false);
                RadioButton View(string name) => Visuals<RadioButton>(pcSettings).Single(option => Equals(option.Content, name));
                Press(View("하드웨어 요약"));
                Check(DisplayOption(pcSettings, "메인보드").IsChecked == true && ramDetails.IsChecked == true &&
                    DisplayOption(pcSettings, "CPU·GPU 온도 카드").IsChecked == true,
                    "The hardware preset must show the board, the installed RAM specs, and CPU temperature.");
                Press(View("내 설정"));
                Check(DisplayOption(pcSettings, "메인보드").IsChecked == false && ramDetails.IsChecked == false,
                    "My Settings restores the display choices made before switching to a preset.");
            }
            pcSettings!.Close();
            if (account)
            {
                var xl = WidgetEntry.ById("mirabox")!;
                controller.ActivatePanel(xl.Id);
                var deck = (ProPigWindow)Find(xl.WidgetTitle)!;
                var work = deck.MonitorWorkArea();
                var expected = WidgetPresentation.FitSize(xl, new Size(818, 528), work.Size);
                Check(deck.WidgetBounds.Size == expected && work.Contains(deck.WidgetBounds),
                    "The local XL deck fits its landscape preset inside the work area.");
                var dpi = VisualTreeHelper.GetDpi(deck);
                var deckPixels = PixelBounds(deck);
                Check(Math.Abs(deckPixels[2] - expected.Width * dpi.DpiScaleX) <= 1 &&
                    Math.Abs(deckPixels[3] - expected.Height * dpi.DpiScaleY) <= 1,
                    "The landscape dimensions map to the monitor's physical pixel scale.");
                deck.UpdateLayout();
                var frame = (FrameworkElement)deck.Template.FindName("TitleBar", deck);
                Check(!deck.HasMiraSkinFrame && frame.IsVisible && NamedButton(deck, "키 편집").IsEnabled &&
                    !deck.ContextMenu.Items.OfType<MenuItem>().Any(item => Equals(item.Header, "키 편집")),
                    "The independent deck exposes one edit action on the toolbar.");
                deck.SetWidgetCollapsed(true);
                deck.UpdateLayout();
                var deckPin = (Button)deck.Template.FindName("PinButton", deck);
                var native = new WindowInteropHelper(deck).Handle;
                bool IsPinned() => (GetWindowLong(native, -20) & 8) != 0;
                Check(deckPin is { IsVisible: true, IsEnabled: true, Focusable: true } && !IsPinned() &&
                    AutomationProperties.GetName(deckPin) == "항상 위 켜기", "MiraBox starts unpinned with an accessible caption control.");
                var toggle = (IInvokeProvider)new ButtonAutomationPeer(deckPin).GetPattern(PatternInterface.Invoke);
                toggle.Invoke();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                main.Activate();
                await Task.Delay(2200); // Allow the desktop layer to rearrange inactive windows.
                Check(deck.Topmost && IsPinned() && AutomationProperties.GetName(deckPin).Contains("켜짐"),
                    $"Pinning MiraBox must survive desktop layering (WPF={deck.Topmost}, HWND={IsPinned()}, caption={AutomationProperties.GetName(deckPin)}).");
                toggle.Invoke();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Check(!deck.Topmost && !IsPinned(), "Toggling again returns MiraBox to ordinary widget layering.");
                deck.SetWidgetCollapsed(false);
                deck.SetWidgetSize(new Size(452, 344), work);
                controller.ActivatePanel("settings/mirabox");
                var deckSettings = Find($"{xl.WindowName} · 위젯 설정")!;
                SettingsTab(deckSettings, "창 동작");
                var defaults = Visuals<RadioButton>(deckSettings).Single(button => button.GroupName == "WidgetSize" && Equals(button.Content, "기본"));
                Press(defaults);
                Check(deck.WidgetBounds.Size == expected, "The settings default restores the same landscape size.");
                deckSettings.Close();
                deck.SetWidgetSize(new Size(452, 344), work);
                var savedDeck = deck.WidgetBounds;
                deck.RequestClose();
                controller.ActivatePanel("mirabox");
                var reopenedDeck = (ProPigWindow)Find(xl.WidgetTitle)!;
                Check(reopenedDeck.WidgetBounds == savedDeck && !reopenedDeck.Topmost,
                    "MiraBox reopens at its saved custom bounds with pinning still off.");
                reopenedDeck.RequestClose();
                Console.WriteLine($"PASS MiraBox default, working area, saved placement and pin toggle at {dpi.DpiScaleX:P0} Windows DPI.");
            }
            MenuItem Item(string label)
            {
                var widgets = WidgetActions(main);
                widgets.RaiseEvent(new RoutedEventArgs(MenuItem.SubmenuOpenedEvent, widgets));
                return widgets.Items.OfType<MenuItem>().Single(i => Equals(i.Header, label) || i.Tag is WidgetEntry entry && entry.Label == label);
            }
            Click(Item("위젯 관리…"));
            main.UpdateLayout();
            Check(manager.IsVisible && Find("그뚠뎃 위젯 관리") == null, "All widget management shortcuts must reuse the main window.");
            var search = Visuals<TextBox>(manager).Single();
            var filters = Visuals<RadioButton>(manager).Where(button => button.GroupName == "WidgetView").ToArray();
            WidgetEntry[] VisibleEntries() => list.Items.Cast<ListBoxItem>().Where(item => item.Visibility == Visibility.Visible)
                .Select(item => item.Tag).OfType<WidgetEntry>().ToArray();
            void Filter(string name) => filters.Single(button => Equals(button.Content, name)).IsChecked = true;
            Check(filters.Length == 3 && filters[0].IsChecked == true &&
                filters.Select(button => (string)button.Content).SequenceEqual(["내 위젯", "바탕화면 위젯", "앱 창"]),
                "My Widgets is the default of the three manager views.");
            Check(VisibleEntries().Select(entry => entry.Id).ToHashSet().SetEquals(account ? ["memo-workspace", "todo-planner"] : ["clock"]),
                "An empty desktop suggests full workspaces or the combined clock.");
            search.Text = "메인보드";
            Check(VisibleEntries().Select(entry => entry.Id).SequenceEqual(["system"]), "My Widgets search finds another installable widget.");
            search.Clear();
            var addWidget = Visuals<Button>(manager).Single(button => Equals(button.Content, "+ 위젯 추가"));
            ClickButton(addWidget);
            Check(filters[1].IsChecked == true && search.IsVisible && !addWidget.IsVisible,
                "The primary Add Widget action opens the search and the desktop catalog.");
            var desktopEntries = VisibleEntries();
            Check(desktopEntries.Length > 0 && desktopEntries.All(entry => !entry.IsFullScreenTool),
                "Desktop catalog only lists desktop widgets.");
            Filter("앱 창");
            var webEntries = VisibleEntries();
            Check(webEntries.Length > 0 && webEntries.All(entry => entry.IsFullScreenTool),
                "Web tools are listed independently.");
            var listed = desktopEntries.Concat(webEntries).ToArray();
            Check(listed.Length == LegacyWidgetFixtures.Catalog.Listed.Count() && listed.ToHashSet().SetEquals(LegacyWidgetFixtures.Catalog.Listed) &&
                listed.All(entry => !entry.OpensInMainWindow),
                "Every widget is in one of the two catalogs; main-window screens (대시보드·상점·안내) are not listed.");
            search.Text = "RAM";
            Check(VisibleEntries().Length == 0, "Search respects the web-tool view.");
            Filter("바탕화면 위젯");
            Check(VisibleEntries().Select(entry => entry.Id).SequenceEqual(["system"]),
                "The desktop catalog includes the system widget search aliases.");
            foreach (var term in new[] { "RAM", "메인보드" })
            {
                search.Text = term;
                var results = list.Items.Cast<ListBoxItem>().Where(item => item.Visibility == Visibility.Visible).ToArray();
                Check(results.Length == 2 && results[0].Tag == null && results[1].Tag is WidgetEntry { Id: "system" },
                    "System aliases must show the system row and only its group heading.");
            }
            if (!account)
            {
                search.Text = "AI 사용량";
                var locked = list.Items.Cast<ListBoxItem>().Single(item => item.Tag is WidgetEntry { Id: "usage" });
                locked.UpdateLayout();
                Press(Visuals<Button>(locked).Single(b => Equals(b.Content, "로그인 후 열기")));
                main.UpdateLayout();
                Check(Find("그뚠뎃 AI 사용량 위젯") == null &&
                    Visuals<TextBlock>(main).Any(block => block.Text == "연결 후 열기 · AI 사용량"),
                    "A guest can queue a private widget without opening it before connecting.");
            }
            search.Clear();
            if (account)
            {
                Filter("앱 창");
                var everyday = listed.Where(entry => entry.HasOfflineRecords).ToArray();
                Check(everyday.Select(entry => entry.Id).SequenceEqual(["todo-planner", "memo-workspace"]),
                    "The Windows catalog lists the two full workspaces in order.");
                foreach (var entry in everyday)
                {
                    var everydayRow = list.Items.Cast<ListBoxItem>().Single(item => Equals(item.Tag, entry));
                    list.ScrollIntoView(everydayRow);
                    list.UpdateLayout();
                    Check(everydayRow.IsVisible, "Account workspaces must be actionable in the app catalog.");
                    await InvokeRowAction(everydayRow, "설정");
                    var everydaySettings = Find(entry.WindowName + " · 위젯 설정");
                    Check(everydaySettings is { IsVisible: true } && everydaySettings.Owner == main,
                        "Closed everyday widgets can be configured from the catalog: " + entry.Id);
                    everydaySettings!.UpdateLayout();
                    var show = Visuals<Button>(everydaySettings).Single(b => Equals(b.Content, "열기"));
                    var toggle = Visuals<Button>(everydayRow).Single(b => Equals(b.Content, "열기"));
                    Press(show);
                    var opened = Find(entry.WidgetTitle);
                    Check(opened is { IsVisible: true } && Equals(toggle.Content, "창 찾기") && Equals(show.Content, "창 찾기"),
                        "Opening from settings must update both controls: " + entry.Id);
                    list.UpdateLayout();
                    Press(toggle);
                    Check(Find(entry.WidgetTitle) == opened, "Bringing an open widget forward must reuse its window.");
                    ClickButton(NamedButton(everydayRow, entry.Label + " 닫기"));
                    Check(Find(entry.WidgetTitle) == null && Equals(toggle.Content, "열기") && Equals(show.Content, "열기"),
                        "Closing an everyday widget must update its row and settings: " + entry.Id);
                    everydaySettings.Close();
                }
                async Task<Button> WaitForDashboardButton()
                {
                    while (true)
                    {
                        main.UpdateLayout();
                        var button = Visuals<Button>(main).SingleOrDefault(control =>
                            control.IsVisible && control.IsEnabled && Equals(control.Content, "대시보드"));
                        if (button != null) return button;
                        await Task.Delay(20);
                    }
                }
                Press(await WaitForDashboardButton().WaitAsync(TimeSpan.FromSeconds(15)));
                main.UpdateLayout();
                Check(!manager.IsVisible && Visuals<WebView2>(main).Any(web => web.IsVisible),
                    "The dashboard must remain available as a secondary view.");
                Press(Visuals<Button>(main).Single(button => button.IsVisible && Equals(button.Content, "위젯 관리")));
                main.UpdateLayout();
                Check(manager.IsVisible, "Returning from the dashboard must show the same widget manager.");
                Filter("내 위젯");

                var firstTarget = MemoWindowTarget.Parse("memo-note/first")!;
                var secondTarget = MemoWindowTarget.Parse("memo-note/second/new")!;
                IEnumerable<ProPigWindow> Notes() => app.Windows.OfType<ProPigWindow>()
                    .Where(window => window.IsVisible && window.Title.EndsWith(" · 그뚠뎃 메모 위젯", StringComparison.Ordinal));
                controller.OpenMemoWindow(firstTarget);
                var firstNote = Notes().Single();
                controller.OpenMemoWindow(firstTarget);
                Check(Notes().Single() == firstNote, "Opening the same memo should reuse its editor.");
                controller.OpenMemoWindow(secondTarget);
                var secondNote = Notes().Single(window => window != firstNote);
                Check(!firstNote.Topmost && !secondNote.Topmost, "Memo editors must be independent ordinary windows.");
                async Task WaitForMemoPresentation(ProPigWindow note, bool configured)
                {
                    await WaitFor(() => MemoView(note).IsReady, "The native memo editor must be ready.");
                    var memo = MemoView(note);
                    var part = Visuals<TextBlock>(memo).Single(text => AutomationProperties.GetAutomationId(text) == "MemoSaveStatus");
                    var scale = configured ? 1.25 : 1;
                    Check(part.Visibility == (configured ? Visibility.Collapsed : Visibility.Visible) &&
                        Visuals<ContentControl>(memo).Any(control => control.LayoutTransform is ScaleTransform transform &&
                            transform.ScaleX == scale && transform.ScaleY == scale) && !Visuals<WebView2>(note).Any(),
                        "The detached WPF memo must apply scale and status visibility.");
                }
                await WaitForMemoPresentation(firstNote, configured: false);
                await WaitForMemoPresentation(secondNote, configured: false);
                var firstSize = firstNote.WidgetBounds.Size;
                var noteText = MemoText(firstNote);
                noteText.Text = "fixture draft";
                var secondSize = secondNote.WidgetBounds.Size;
                firstNote.SetWidgetCollapsed(true);
                Click(Item("열린 위젯 모두 접기"));
                Check(firstNote.IsWidgetCollapsed && secondNote.IsWidgetCollapsed && firstNote.WidgetBounds.Size == firstSize &&
                    secondNote.WidgetBounds.Size == secondSize && main.IsVisible, "Fold all must include detached notes and preserve already folded sizes.");
                var foldedRow = list.Items.Cast<ListBoxItem>().First(item => item.IsVisible && item.Tag is WidgetEntry { IsMemoInstance: true });
                list.ScrollIntoView(foldedRow);
                main.UpdateLayout();
                var foldedActions = Visuals<Button>(foldedRow).Where(button => button.IsVisible &&
                    button.Content is "창 찾기" or "닫기" or "펼치기" or "⋯").ToArray();
                Check(foldedActions.Length == 4 && foldedActions.Select(button => Math.Round(button.TranslatePoint(new Point(), foldedRow).Y))
                    .Distinct().Count() == 1, "A folded note uses one line for its actions when the manager is wide enough.");
                var groupMenu = Visuals<Button>(manager).Single(button => Equals(button.Content, "더 보기 ▾"));
                Press(groupMenu);
                var restoreGroup = groupMenu.ContextMenu!.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "이전 상태로 복원"));
                Check(groupMenu.ContextMenu.IsOpen && restoreGroup.IsEnabled, "The manager offers group restoration under More.");
                groupMenu.ContextMenu.IsOpen = false;
                Click(restoreGroup);
                Check(firstNote.IsWidgetCollapsed && !secondNote.IsWidgetCollapsed && secondNote.WidgetBounds.Size == secondSize,
                    "Restore must unfold only group-folded windows and preserve their sizes.");
                Click(Item("열린 위젯 모두 접기"));
                firstNote.SetWidgetCollapsed(false);
                Check(!firstNote.IsWidgetCollapsed && secondNote.IsWidgetCollapsed,
                    "Unfolding one note must leave the other folded.");
                Click(Item("이전 상태로 복원"));
                ProPigWindow.WidgetSettingsCommand.Execute(null, firstNote);
                var noteSettings = Find("개별 메모 · 위젯 설정")
                    ?? throw new InvalidOperationException("Detached memo settings did not open.");
                Check(noteSettings.Owner == firstNote, "Detached memo settings must open on the originating editor.");
                SettingsTab(noteSettings, "창 동작");
                Press(Visuals<RadioButton>(noteSettings).Single(option => Equals(option.Content, "작게")));
                SettingsTab(noteSettings, "모양");
                Press(Visuals<RadioButton>(noteSettings).Single(option => Equals(option.Content, "125%")));
                Press(Visuals<RadioButton>(noteSettings).Single(option => AutomationProperties.GetName(option) == "창 불투명도 85%"));
                SettingsTab(noteSettings, "창 동작");
                Display(noteSettings, "항상 위", true);
                Display(noteSettings, "이동·크기 잠금", true);
                Display(noteSettings, "위젯 도구 모음", false);
                SettingsTab(noteSettings, "표시 항목");
                Display(noteSettings, "저장 상태", false);
                Check(firstNote.WidgetBounds.Size == new Size(288, 324) && firstNote.Topmost && !secondNote.Topmost &&
                    firstNote.WidgetActionLabel == null && secondNote.WidgetActionLabel != null,
                    "Size, pin and toolbar visibility affect only the selected memo window.");
                var noteHandle = new WindowInteropHelper(firstNote).Handle;
                Check(GetLayeredWindowAttributes(noteHandle, out _, out var noteAlpha, out _) && noteAlpha == 217,
                    "Opacity applies to the individual memo window.");
                await WaitForMemoPresentation(firstNote, configured: true);
                await WaitForMemoPresentation(secondNote, configured: false);
                noteSettings.Close();
                Filter("내 위젯");
                var noteLayout = new WidgetLayoutStore(directory, null).ReadOrUpdate();
                var configuredPlacement = noteLayout.Placement(firstTarget.PlacementId(FixtureUid));
                Check(configuredPlacement.ScalePercent == 125 && configuredPlacement.Window.LockPosition &&
                    !configuredPlacement.IsVisible(WidgetPresentation.Toolbar) && !configuredPlacement.IsVisible("memo-editor-status") &&
                    noteLayout.Placement("memo-workspace").ScalePercent == 100 &&
                    noteLayout.Placement(firstTarget.PlacementId("other")).ScalePercent == 100 &&
                    noteLayout.Placement(secondTarget.PlacementId(FixtureUid)).ScalePercent == 100,
                    "Memo options persist under the existing account and note key only.");
                Check((GetWindowLong(noteHandle, -20) & 0x20) == 0 && noteText.IsEnabled && !noteText.IsReadOnly,
                    "Position locking must retain the editable WPF input.");
                firstNote.ContextMenu!.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent, firstNote.ContextMenu));
                var lockItem = firstNote.ContextMenu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "잠금 풀기"));
                Click(lockItem);
                Check(!new WidgetLayoutStore(directory, null).ReadOrUpdate().Placement(firstTarget.PlacementId(FixtureUid)).Window.LockPosition,
                    "The locked widget's own menu must still unlock it.");
                Click(lockItem);
                firstNote.Left = SystemParameters.WorkArea.Left + 75;
                firstNote.Top = SystemParameters.WorkArea.Top + 60;
                firstNote.Width = 338;
                firstNote.Height = 272;
                list.UpdateLayout();
                var noteRow = list.Items.Cast<ListBoxItem>().Single(item => item.Tag is WidgetEntry note && note.Id == firstTarget.PlacementId(FixtureUid));
                list.ScrollIntoView(noteRow);
                list.UpdateLayout();
                bool ShowsCount(string text) => Visuals<TextBlock>(manager).Any(item => item.Text == text);
                Check(ShowsCount("열림 2개 · 숨김 0개"), "The open-window total includes both detached memo windows.");
                var store = new WidgetLayoutStore(directory, null);
                Check(store.ReadOrUpdate().MemosToRestore(FixtureUid).ToHashSet().SetEquals([firstTarget, secondTarget]) &&
                    !store.ReadOrUpdate().MemosToRestore("other").Any() && !store.ReadOrUpdate().MemosToRestore(null).Any(),
                    "Open note IDs and creation flags belong to a single account.");
                noteText.Text = "회의 준비";
                await WaitFor(() => AutomationProperties.GetName(noteRow).Contains("회의 준비 · 열림 · 이 PC에만 저장됨"),
                    "The local draft badge must follow its document.");
                search.Text = "회의준비";
                Check(ShowsCount("검색 결과 1개") && noteRow.IsVisible, "Search matches the real note title without adding a tool.");
                search.Text = "";
                firstNote.SetWidgetCollapsed(true);
                list.ScrollIntoView(noteRow);
                list.UpdateLayout();
                ClickButton(NamedButton(noteRow, firstNote.SurfaceName + " · 이 PC에만 저장됨 · 복구 열기"));
                Check(!firstNote.IsWidgetCollapsed && Notes().Count() == 2, "Recovery must expand the original window.");
                await WaitFor(() => Visuals<Button>(MemoView(firstNote)).Any(button => button.IsVisible && Equals(button.Content, "내용 복사")),
                    "Manager recovery must reach the same memo editor.");
                using (File.Open(new AccountMemoStore(directory, FixtureUid).FilePath, FileMode.Open, FileAccess.Read, FileShare.None))
                {
                    noteText.Text = "회의 준비\r\nfixture draft";
                    ClickButton(NamedButton(noteRow, firstNote.SurfaceName + " 닫기"));
                    await WaitFor(() => MemoView(firstNote).MemoState.Status == MemoSaveStatus.Attention,
                        "Closing a note via the manager must keep a blocked editor open.");
                    Check(AutomationProperties.GetName(noteRow).Contains("저장 확인 필요") &&
                        store.ReadOrUpdate().MemosToRestore(FixtureUid).Count() == 2,
                        "A blocked close must keep the window selected for restart and surface the native warning.");
                }
                await CloseNote(firstNote);
                Check(Notes().Single() == secondNote, "Closing a note must leave other notes open.");
                Check(store.ReadOrUpdate().MemosToRestore(FixtureUid).SequenceEqual([secondTarget]) &&
                    Visuals<TextBlock>(manager).Any(label => label.IsVisible &&
                        label.Text == $"‘{firstNote.SurfaceName}’ 창을 닫았어요. 이 PC에만 저장됨"),
                    "Only a confirmed close removes the selection and offers the named note in the manager.");
                ClickButton(NamedButton(manager, firstNote.SurfaceName + " 다시 열기"));
                var reopenedNote = Notes().Single(window => window != secondNote);
                Check(Math.Abs(reopenedNote.Left - SystemParameters.WorkArea.Left - 75) < 2 &&
                    Math.Abs(reopenedNote.Top - SystemParameters.WorkArea.Top - 60) < 2 &&
                    Math.Abs(reopenedNote.Width - 338) < 2 && Math.Abs(reopenedNote.Height - 272) < 2 && reopenedNote.Topmost,
                    "Each note must retain its size and placement when reopened.");
                await WaitForMemoPresentation(reopenedNote, configured: true);
                Check(MemoText(reopenedNote).Text == "회의 준비\r\nfixture draft",
                    "Reopen must recover the exact editor value flushed before close.");
                await CloseNote(reopenedNote);
                await CloseNote(secondNote);

                foreach (var entry in listed)
                {
                    var title = entry.Surface == DesktopSurface.QuickLauncher ? "그뚠 런처 · 그뚠뎃" : entry.WidgetTitle;
                    Click(Item(entry.Label));
                    var window = Find(title);
                    Check(window is { IsVisible: true } && new WindowInteropHelper(window).Handle != 0, "No desktop window for " + entry.Id);
                    if (entry.Surface == DesktopSurface.QuickLauncher)
                        Check(window is ProPigWindow { HasLauncherDock: true } && Visuals<QuickLauncherView>(window).Any(),
                            "The launcher must open its dedicated native dock.");
                    if (entry == WidgetEntry.HabitTracker)
                    {
                        controller.ActivatePanel("habit");
                        Check(Find(title) == window, "Old habit links must find the open tracker window.");
                    }
                    Click(Item(entry.Label));
                    Check(Find(title) == window, "The main menu must find the same open window for " + entry.Id);
                    ((ProPigWindow)window!).RequestClose();
                    Check(Find(title) == null, "Unloading left a window open for " + entry.Id);
                }
                controller.ActivatePanel("calculator");
                var calculator = Calculator();
                controller.ActivatePanel("calculator");
                Check(calculator != null && Calculator() == calculator, "Opening a menu twice must reuse its window.");
                calculator!.Left = SystemParameters.WorkArea.Left + 82;
                calculator.Top = SystemParameters.WorkArea.Top + 91;
                calculator.Width = 480;
                calculator.Height = 460;
                controller.ActivatePanel("main");
                Filter("내 위젯");
                Check(VisibleEntries().Select(entry => entry.Id).SequenceEqual(["calculator"]), "Returning to My Widgets shows only open windows.");
                Filter("바탕화면 위젯");
            }
            search.Text = "시계";
            var row = list.Items.Cast<ListBoxItem>().Single(i => i.Tag is WidgetEntry { Id: "clock" });
            Check(list.Items.Cast<ListBoxItem>().Count(item => item.Tag is WidgetEntry && item.Visibility == Visibility.Visible) == 1,
                "Searching by name should leave only the clock in the manager.");
            list.SelectedItem = row;
            list.ScrollIntoView(row);
            list.UpdateLayout();
            var action = Visuals<Button>(row).Single(b => Equals(b.Content, "열기"));
            await InvokeRowAction(row, "설정");
            var settings = Find("시계·날씨·달력 · 위젯 설정")!;
            SettingsTab(settings, "창 동작");
            var compact = Visuals<RadioButton>(settings).Single(option => Equals(option.Content, "작게"));
            Press(compact);
            Display(settings, "위젯 도구 모음", false);
            SettingsTab(settings, "모양");
            var zoom = Visuals<RadioButton>(settings).Single(option => Equals(option.Content, "125%"));
            Press(zoom);
            SettingsTab(settings, "표시 항목");
            Display(settings, "7일 예보", false);
            Press(Visuals<Button>(settings).Single(button => Equals(button.Content, "글자 크기·표시 항목 초기화")));
            Check(DisplayOption(settings, "7일 예보").IsChecked == true && zoom.IsChecked == false &&
                compact.IsChecked == true, "Display reset restores widget contents and scale without resetting window size.");
            SettingsTab(settings, "창 동작");
            Check(DisplayOption(settings, "위젯 도구 모음").IsChecked == false,
                "Display reset must preserve the window toolbar choice.");
            SettingsTab(settings, "모양");
            Press(zoom);
            SettingsTab(settings, "표시 항목");
            Display(settings, "7일 예보", false);
            Check(Clock() == null && compact.IsChecked == true && zoom.IsChecked == true,
                "Editing a closed widget should save first-open size and scale without opening it.");
            settings.Close();
            search.Clear();
            var click = new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
                { RoutedEvent = Control.MouseDoubleClickEvent, Source = row };
            list.RaiseEvent(click);
            var compactSize = WidgetPresentation.Sizes(WidgetEntry.ForSurface(DesktopSurface.Clock))[0].Size;
            Check(Clock() is { } compactClock && compactClock.Width == compactSize.Width && compactClock.Height == compactSize.Height &&
                Equals(action.Content, "창 찾기"),
                "Double-click must use the saved compact size and update the row action.");
            var openedClock = Clock();
            list.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
                { RoutedEvent = Control.MouseDoubleClickEvent, Source = row });
            Check(Clock() == openedClock, "Double-click must bring an open widget forward without closing it.");
            Check(list.Items.Cast<ListBoxItem>().First().Content is TextBlock { Text: "위젯 창" },
                "Opened windows belong in the first group.");
            Filter("바탕화면 위젯");
            var openOnly = Visuals<CheckBox>(manager).Single();
            Check(openOnly.IsVisible, "The desktop catalog offers open-only filtering.");
            openOnly.IsChecked = true;
            Press(openOnly);
            Check(row.Visibility == Visibility.Visible && list.Items.Cast<ListBoxItem>().First(item => item.Tag is WidgetEntry entry && entry.Id == thirdId).Visibility == Visibility.Collapsed,
                "Open-only filtering must use actual live windows.");
            openOnly.IsChecked = false;
            Press(openOnly);
            var clockWindow = (ProPigWindow)Clock()!;
            clockWindow.Width = clockWindow.MinWidth;
            clockWindow.UpdateLayout();
            var caption = (Button)clockWindow.Template.FindName("SettingsButton", clockWindow);
            var titleBar = (Border)clockWindow.Template.FindName("TitleBar", clockWindow);
            var captionAction = (Button)clockWindow.Template.FindName("WidgetActionButton", clockWindow);
            Check(clockWindow.IsDesktopWidget && titleBar.ActualHeight <= 36 && Equals(titleBar.Background, Brushes.Transparent) && !captionAction.IsVisible,
                "The widget needs an integrated glass caption and must honor the optional toolbar setting.");
            Check(caption is WidgetCharacterButton { IsVisible: true, IsEnabled: true } && AutomationProperties.GetName(caption) == "위젯 설정" &&
                caption.ActualWidth >= 26 && caption.TranslatePoint(new Point(), clockWindow).X + caption.ActualWidth < clockWindow.ActualWidth,
                "The compact caption needs an accessible, clickable settings button even at minimum width.");
            var pin = (Button)clockWindow.Template.FindName("PinButton", clockWindow);
            var menu = clockWindow.ContextMenu.Items.OfType<MenuItem>().ToArray();
            MenuItem Command(string label) => menu.Single(item => Equals(item.Header, label));
            var sizeMenu = Command("창 크기");
            var wide = sizeMenu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "넓게"));
            Click(wide);
            var wideSize = clockWindow.WidgetBounds.Size;
            Check(wideSize == WidgetPresentation.Sizes(WidgetEntry.ById("clock")!)[2].Size,
                "The window menu uses the same per-widget presets as settings.");
            Click(Command("이동·크기 잠금"));
            Click(wide);
            Click(sizeMenu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "작게")));
            Click(Command("창 동작 설정"));
            var behaviorEditor = Find("시계·날씨·달력 · 위젯 설정")!;
            behaviorEditor.UpdateLayout();
            Check(Visuals<TabControl>(behaviorEditor).Single().SelectedItem is TabItem { Header: "창 동작" } &&
                !Visuals<RadioButton>(behaviorEditor).Single(option => Equals(option.Content, "작게")).IsEnabled &&
                clockWindow.WidgetBounds.Size == wideSize, "Locked presets must be blocked in the settings and in the widget.");
            ProPigWindow.WidgetSettingsCommand.Execute(null, clockWindow);
            Check(Visuals<TabControl>(behaviorEditor).Single().SelectedItem is TabItem { Header: "표시 항목" },
                "The gear selects display in the existing settings window.");
            behaviorEditor.Close();
            var unlock = (Button)clockWindow.Template.FindName("UnlockButton", clockWindow);
            Check(unlock.IsVisible && unlock.IsEnabled && clockWindow.IsLayoutLocked,
                "The caption exposes unlock even with the toolbar hidden.");
            int Hit(double x, double y)
            {
                var p = clockWindow.PointToScreen(new Point(x, y));
                return (int)SendMessage(new WindowInteropHelper(clockWindow).Handle, 0x0084, 0, ((int)p.Y << 16) | ((int)p.X & 0xffff));
            }
            Check(Hit(4, 100) == 1, "The locked edge must no longer advertise a native resize target.");
            ProPigWindow.ToggleLayoutLockCommand.Execute(null, clockWindow);
            clockWindow.UpdateLayout();
            // The left-hand character owns pointer input. Probe the title and button
            // themselves instead of a fixed X that now falls inside the character.
            int HitCenter(FrameworkElement part)
            {
                var center = part.TranslatePoint(new Point(part.ActualWidth / 2, part.ActualHeight / 2), clockWindow);
                return Hit(center.X, center.Y);
            }
            var draggableTitle = (TextBlock)clockWindow.Template.FindName("SurfaceTitle", clockWindow);
            Check(!clockWindow.IsLayoutLocked && Hit(4, 100) == 10 && HitCenter(draggableTitle) == 2 &&
                HitCenter(caption) == 1, "Unlock restores the native edge and draggable title while keeping settings clickable.");
            Check(pin.IsVisible && AutomationProperties.GetName(pin) == "항상 위 켜기", "The compact caption must expose its pin.");
            var pinAction = (IInvokeProvider)new ButtonAutomationPeer(pin).GetPattern(PatternInterface.Invoke);
            pinAction.Invoke();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Check(clockWindow.Topmost && AutomationProperties.GetName(pin).Contains("켜짐"),
                "Pinning must update both topmost placement and its accessible caption state.");
            pinAction.Invoke();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Check(!clockWindow.Topmost, "Unpinning must restore ordinary window placement.");
            clockWindow.Width = 320;
            ((IInvokeProvider)new ButtonAutomationPeer(caption).GetPattern(PatternInterface.Invoke)).Invoke();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            settings = Find("시계·날씨·달력 · 위젯 설정")!;
            Check(settings.Owner == clockWindow, "The caption should open settings on the originating widget.");
            SettingsTab(settings, "모양");
            RadioButton OpacityOption(int percent) => Visuals<RadioButton>(settings)
                .Single(option => AutomationProperties.GetName(option) == $"창 불투명도 {percent}%");
            var clockHandle = new WindowInteropHelper(clockWindow).Handle;
            Press(OpacityOption(85));
            Check(GetLayeredWindowAttributes(clockHandle, out _, out var opacity, out var flags) && opacity == 217 && flags == 2,
                "The widget's 85% setting must set alpha on the whole native window.");
            SettingsTab(settings, "창 동작");
            Display(settings, "작업 표시줄에서 숨기기", true);
            Check(!clockWindow.ShowInTaskbar && GetLayeredWindowAttributes(clockHandle, out _, out opacity, out _) && opacity == 217,
                "Hiding a widget from the taskbar must preserve its opacity.");
            controller.ActivatePanel("clock");
            Check(Clock() == clockWindow && !clockWindow.ShowInTaskbar, "Find must retain the same taskbar-hidden window.");
            Display(settings, "작업 표시줄에서 숨기기", false);
            SettingsTab(settings, "모양");
            Press(OpacityOption(100));
            SettingsTab(settings, "표시 항목");
            await CheckNativeClockPresentation(Clock()!, () => Display(settings, "7일 예보", true));
            Display(settings, "7일 예보", false);
            settings.Close();
            var fold = (Button)clockWindow.Template.FindName("CollapseButton", clockWindow);
            var content = (FrameworkElement)clockWindow.Template.FindName("WidgetContent", clockWindow);
            var expanded = clockWindow.WidgetBounds;
            var toggleCollapse = (IInvokeProvider)new ButtonAutomationPeer(fold).GetPattern(PatternInterface.Invoke);
            toggleCollapse.Invoke();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Check(clockWindow is { IsWidgetCollapsed: true, ActualHeight: < 60 } && !content.IsVisible &&
                AutomationProperties.GetName(fold) == "창 펼치기" && clockWindow.WidgetBounds.Size == expanded.Size,
                "Folding must keep the header and the saved expanded dimensions while hiding the client area.");
            ClickButton(action);
            Check(Clock() == clockWindow && clockWindow.IsWidgetCollapsed && AutomationProperties.GetName(row).Contains(" · 접힘"),
                "Finding a folded window preserves its state and exposes its separate expand action.");
            ClickButton(NamedButton(row, "시계·날씨·달력 펼치기"));
            Check(!clockWindow.IsWidgetCollapsed, "The manager expands the same window.");
            clockWindow.SetWidgetCollapsed(true);
            toggleCollapse.Invoke();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Check(!clockWindow.IsWidgetCollapsed && content.IsVisible &&
                Math.Abs(clockWindow.ActualHeight - expanded.Height) < 2 && AutomationProperties.GetName(fold) == "창 접기",
                "Unfolding must restore the same content and height.");
            Click(Item(thirdLabel));
            var third = ThirdWindow()!;
            var fixedPlacement = new WidgetLayoutStore(directory, null).ReadOrUpdate().Placement(thirdId);
            var pixels = PixelBounds(third);
            Check(Math.Abs(fixedPlacement.Left.GetValueOrDefault() - third.Left) < 2 &&
                Math.Abs(fixedPlacement.Top.GetValueOrDefault() - third.Top) < 2 &&
                System.Windows.Forms.Screen.AllScreens.Any(display => display.WorkingArea.Contains(pixels[0], pixels[1])),
                "Opening an off-screen widget must immediately store its recovered position.");
            Click(Item(thirdLabel));
            Check(ThirdWindow() == third && Equals(Item(thirdLabel).Header, thirdLabel + " · 창 찾기") && Clock() != null,
                "Repeated menu activation finds the same widget and leaves the clock available.");
            Click(Item("열린 위젯 모두 접기"));
            ((ProPigWindow)third).RequestClose();
            Click(Item(thirdLabel));
            var newThird = (ProPigWindow)ThirdWindow()!;
            newThird.SetWidgetCollapsed(true);
            Click(Item("이전 상태로 복원"));
            Check(!clockWindow.IsWidgetCollapsed && newThird != third && newThird.IsWidgetCollapsed,
                "Restoring a group must ignore a newly opened instance with the same widget ID.");
            newThird.RequestClose();
            Click(Item(secondLabel));
            var second = SecondWindow()!;
            await CheckLayoutEditing(manager, controller, clockWindow, (ProPigWindow)second, secondId, thirdId, thirdLabel, directory);
            second.Left = SystemParameters.WorkArea.Left + 117;
            second.Top = SystemParameters.WorkArea.Top + 83;
            second.Width = 410;
            second.Height = 425;
            var first = Clock()!;
            first.Left = SystemParameters.WorkArea.Left + 45;
            first.Top = SystemParameters.WorkArea.Top + 65;
            first.Width = 377;
            first.Height = 409;
            await Task.Delay(600);
            toggleCollapse.Invoke();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Click(first.ContextMenu!.Items.OfType<MenuItem>().Single(i => Equals(i.Header, "위젯 닫기")));
            Check(Clock() == null && Equals(action.Content, "열기"), "An in-widget unload must immediately update management.");
            // Layout editing returned to My Widgets. A closed clock is no longer actionable there.
            Filter("바탕화면 위젯");
            search.Text = "시계";
            list.UpdateLayout();
            var openClock = NamedButton(manager, "시계·날씨·달력 열기");
            Check(openClock.IsVisible && openClock.IsEnabled, "The catalog must expose the closed clock.");
            Press(openClock);
            var reopened = Clock() ?? throw new InvalidOperationException("Opening the clock from the catalog must restore its window.");
            Check(Math.Abs(reopened.Left - first.Left) < 2 && Math.Abs(reopened.Width - 377) < 2 && Math.Abs(reopened.Height - 409) < 2,
                "Reopening a widget closed while folded must reuse its expanded placement.");
            var exit = Item("그뚠뎃 종료");
            main.Close();
            Check(!main.IsVisible && reopened.IsVisible, "Closing the main window must leave the loaded widget visible.");
            File.WriteAllText(rectanglesFile, JsonSerializer.Serialize(new[] { PixelBounds(reopened), PixelBounds(second) }));
            // Run the additional renderer after the desktop layering and focus assertions.
            if (account)
            {
                await CheckMiraSession(directory);
                var bounds = new List<int[]>();
                foreach (var target in RestartNotes)
                {
                    var previous = app.Windows.OfType<ProPigWindow>().ToHashSet();
                    controller.OpenMemoWindow(target);
                    var note = app.Windows.OfType<ProPigWindow>().Single(w => !previous.Contains(w) && w.Title.EndsWith(" · 그뚠뎃 메모 위젯", StringComparison.Ordinal));
                    note.Left = SystemParameters.WorkArea.Left + 100 + 70 * bounds.Count;
                    note.Top = SystemParameters.WorkArea.Top + 100 + 50 * bounds.Count;
                    note.Width = 340 + 24 * bounds.Count;
                    note.Height = 300 + 30 * bounds.Count;
                    note.UpdateLayout();
                    SendMessage(new WindowInteropHelper(note).Handle, 0x0232, 0, 0);
                    bounds.Add(PixelBounds(note));
                }
                File.WriteAllText(Path.Combine(directory, "test-memo-rectangles.json"), JsonSerializer.Serialize(bounds));
            }
            Click(exit);
        }
        else if (phase is "teardown" or "restore")
        {
            var layout = new WidgetLayoutStore(directory, null).ReadOrUpdate();
            var appearance = layout.Placement("clock");
            Check(appearance.ScalePercent == 125 && !appearance.IsVisible("forecast") && !appearance.IsVisible(WidgetPresentation.Toolbar),
                "A fresh process must restore per-widget detail and scale preferences.");
            if (account)
            {
                var system = layout.Placement("system");
                Check(system.IsVisible("memory") && !system.IsVisible("memory-details") && !system.IsVisible("motherboard") &&
                    system.IsVisible("operating-system"), "A fresh process must keep the individually selected hardware parts.");
            }
            var restored = Clock();
            var second = SecondWindow();
            Check(!main.IsVisible && restored != null && second != null && Find("그뚠뎃 달력 위젯") == null &&
                app.Windows.Cast<Window>().Count(w => w.IsVisible) == (account ? 5 : 2),
                "Startup must restore exactly the loaded widgets without the dashboard or calendar.");
            Check(restored is { Topmost: false }, "A widget pinned by an older build must restore as an ordinary window.");
            void CheckBounds(Window window, double left, double top, double width, double height)
            {
                Check(Math.Abs(window.Left - SystemParameters.WorkArea.Left - left) < 2 &&
                    Math.Abs(window.Top - SystemParameters.WorkArea.Top - top) < 2 &&
                    Math.Abs(window.Width - width) < 2 && Math.Abs(window.Height - height) < 2,
                    $"A fresh process must restore the full rectangle of {window.Title}.");
            }
            CheckBounds(restored!, 45, 65, 377, 409);
            CheckBounds(second!, 117, 83, 410, 425);
            if (account) CheckBounds(Calculator()!, 82, 91, 480, 460);
            if (account)
            {
                Check(layout.MemosToRestore(FixtureUid).ToHashSet().SetEquals(RestartNotes), "Restart must restore precisely the two notes left open.");
                var expected = JsonSerializer.Deserialize<int[][]>(File.ReadAllText(Path.Combine(directory, "test-memo-rectangles.json")))!;
                var notes = app.Windows.OfType<ProPigWindow>().Where(note => note.Title.EndsWith(" · 그뚠뎃 메모 위젯", StringComparison.Ordinal)).ToArray();
                foreach (var (target, index) in RestartNotes.Select((target, index) => (target, index)))
                {
                    bool IsTarget(ProPigWindow window) =>
                        window.Content is ContentControl { Content: NativeMemo { IsReady: true } view } && view.NoteId == target.Id;
                    await WaitFor(() => notes.Any(IsTarget),
                        "The account must restore the right native memo document and creation route.");
                    var note = notes.Single(IsTarget);
                    Check(PixelBounds(note).SequenceEqual(expected[index]), "Both note windows must return to their own original physical bounds.");
                    if (phase == "restore") await CloseNote(note);
                }
            }
            var before = JsonSerializer.Deserialize<int[][]>(File.ReadAllText(rectanglesFile))!;
            var clockPixels = PixelBounds(restored!);
            var secondPixels = PixelBounds(second!);
            Check(clockPixels.SequenceEqual(before[0]) && secondPixels.SequenceEqual(before[1]),
                $"Physical bounds changed. Clock {string.Join(',', before[0])} -> {string.Join(',', clockPixels)}, " +
                $"{secondId} {string.Join(',', before[1])} -> {string.Join(',', secondPixels)}.");
            if (phase == "teardown")
            {
                // Releasing the HWND and shutting down the WPF host are not user unload commands.
                var otherSession = new WidgetLayoutStore(directory, null);
                var previousLeft = otherSession.ReadOrUpdate().Placement("clock").Left!.Value;
                otherSession.ReadOrUpdate(layout => layout.Placement("clock").Left = previousLeft + 9);
                restored!.Close();
                Check(otherSession.ReadOrUpdate().Placement("clock").Left == previousLeft + 9,
                    "Tearing down an unchanged window must keep another session's newer placement.");
                otherSession.ReadOrUpdate(layout => layout.Placement("clock").Left = previousLeft);
                File.WriteAllText(Path.Combine(directory, "widget.json"), "{}");
                app.Shutdown();
            }
            else
            {
                if (account) SystemCommands.CloseWindowCommand.Execute(null, Calculator());
                SystemCommands.CloseWindowCommand.Execute(null, restored);
                Check(Clock() == null && Active().SetEquals([secondId]), "Explicit unload must affect only its widget.");
                var layoutFile = Path.Combine(directory, "widget-state.json");
                var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                second!.Closed += (_, _) => closed.TrySetResult();
                using (File.Open(layoutFile, FileMode.Open, FileAccess.Read, FileShare.None))
                {
                    // Deliver the caption's WM_SYSCOMMAND / SC_CLOSE directly to this fixture's HWND.
                    // A hosted runner can filter posted input before WPF dispatches it.
                    var hwnd = new WindowInteropHelper(second).Handle;
                    Check(hwnd != 0, "The second widget must have a native window.");
                    SendMessage(hwnd, 0x0112, 0xF060, 0);
                    await closed.Task.WaitAsync(TimeSpan.FromSeconds(8));
                }
                Check(SecondWindow() == null, "The native caption must close the last widget.");
                async Task WaitForSave()
                {
                    while (Active().Count != 0) await Task.Delay(100);
                }
                await WaitForSave().WaitAsync(TimeSpan.FromSeconds(12));
                app.Shutdown();
            }
        }
        else if (phase == "empty")
        {
            Check(!app.Windows.Cast<Window>().Any(w => w.IsVisible), "With no loaded widgets, startup should remain in the tray.");
            if (account)
            {
                controller.ActivatePanel("main");
                controller.ActivatePanel("system");
                var system = (ProPigWindow)Find("그뚠뎃 시스템 정보 위젯")!;
                main.UpdateLayout();
                var manager = Visuals<WidgetManager>(main).Single();
                var before = system.WidgetBounds;
                var retained = new MemoWindowTarget("retain-on-signout", true);
                var memoList = Visuals<ListBox>(manager).Single();
                bool RetainedConnected() => memoList.Items.OfType<ListBoxItem>().Any(row => row.Tag is WidgetEntry entry &&
                    entry.Id == retained.PlacementId(FixtureUid) && AutomationProperties.GetName(row).Contains("로컬 메모 · 열림 · 이 PC에만 저장됨"));
                controller.OpenMemoWindow(retained);
                var oldNote = app.Windows.OfType<ProPigWindow>().Single(w => w.Title.EndsWith(" · 그뚠뎃 메모 위젯", StringComparison.Ordinal));
                await WaitFor(() => MemoView(oldNote).IsReady, "The offline fixture memo must open.");
                MemoText(oldNote).Text = "로컬 메모";
                await WaitFor(RetainedConnected, "The fixture must publish its local-only note to the manager.");
                await CloseNote(oldNote);
                main.Activate();
                main.UpdateLayout();
                var undo = NamedButton(manager, oldNote.SurfaceName + " 다시 열기");
                Check(undo.IsVisible && Visuals<TextBlock>(manager).Any(label => label.Text == $"‘{oldNote.SurfaceName}’ 창을 닫았어요. 이 PC에만 저장됨"),
                    "The recent-close action keeps the local-only warning.");
                var notice = Visuals<ContentControl>(manager).Single(control =>
                    control.Content is DockPanel panel && Visuals<Button>(panel).Contains(undo));
                // The notice deliberately pauses when hovered, keyboard-focused or inactive. Keep the hosted
                // runner's stationary pointer off the notice by moving only this fixture window if needed.
                Mouse.Synchronize();
                Console.WriteLine($"Recent-close timer before fixture adjustment: active {main.IsActive}, hover {notice.IsMouseOver}, notice focus {notice.IsKeyboardFocusWithin}.");
                if (notice.IsMouseOver)
                {
                    var work = ((ProPigWindow)main).MonitorWorkArea();
                    main.Height = Math.Max(main.MinHeight, work.Height / 2);
                    main.Top = work.Top;
                    main.UpdateLayout();
                    Mouse.Synchronize();
                    if (notice.IsMouseOver)
                    {
                        main.Top = work.Bottom - main.Height;
                        main.UpdateLayout();
                        Mouse.Synchronize();
                    }
                }
                SetActiveWindow(new WindowInteropHelper(main).Handle);
                Keyboard.Focus(Visuals<TextBox>(manager).Single(input => input.IsVisible));
                Check(main.IsActive && !notice.IsMouseOver && !notice.IsKeyboardFocusWithin,
                    $"The recent-close timer must be unpaused (active {main.IsActive}, hover {notice.IsMouseOver}, notice focus {notice.IsKeyboardFocusWithin}).");
                await WaitFor(() => !undo.IsVisible, "The recent-close action must expire.", seconds: 18);
                controller.OpenMemoWindow(retained);
                await WaitFor(RetainedConnected, "The reopened memo must reconnect before testing account teardown.");
                controller.ActivatePanel("habit");
                ((ProPigWindow)Find("그뚠뎃 습관 트래커 위젯")!).RequestClose();
                await WaitFor(() => Visuals<Button>(manager).Any(button => button.IsVisible &&
                    AutomationProperties.GetName(button) == "습관 트래커 다시 열기"), "The replacement notice must be rendered.");
                undo = NamedButton(manager, "습관 트래커 다시 열기");
                Check(undo.IsVisible, "A new explicit close must replace the expired action.");
                await WaitFor(() => Visuals<Button>(main).Any(button => button.IsVisible && button.IsEnabled && Equals(button.Content, "로그아웃")),
                    "The account must finish refreshing before the user can sign out.");
                ClickButton(Visuals<Button>(manager).Single(button => Equals(button.Content, "배치 편집")));
                system.Width += 65;
                ClickButton(Visuals<Button>(main).Single(button => button.IsVisible && Equals(button.Content, "로그아웃")));
                await WaitFor(() => !system.IsLoaded && !system.IsEditingLayout, "Sign-out must retire this account's draft before closing its widgets.");
                var signedOut = new WidgetLayoutStore(directory, null).ReadOrUpdate();
                Check(!undo.IsVisible && !app.Windows.OfType<ProPigWindow>().Any(w => w.Title.EndsWith(" · 그뚠뎃 메모 위젯", StringComparison.Ordinal)) &&
                    signedOut.MemosToRestore(FixtureUid).SequenceEqual([retained]) && !signedOut.MemosToRestore(null).Any(),
                    "Signing out clears the undo action and hides open notes while preserving the owner's next session.");
                Check(Math.Abs(new WidgetLayoutStore(directory, null).ReadOrUpdate().Placement("system").Width!.Value - before.Width) < 1,
                    "An unconfirmed account rectangle must never reach the next session.");
            }
            app.Shutdown();
        }
        else throw new ArgumentOutOfRangeException(nameof(phase));
        Console.WriteLine($"PASS real WPF widget session: {(account ? "account" : "guest")} {phase}");
    }
}
