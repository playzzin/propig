using System.IO;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Wpf;
using ProPig.Habits;

internal static partial class WidgetSessionChecks
{
    private const string MonitorLayout = "PC 모니터링 확인";
    private const string DailyLayout = "오늘 일정";
    private const string MissingDisplay = "layout-fixture-disconnected";

    internal static void CheckSavedLayouts()
    {
        var root = Directory.CreateTempSubdirectory("propig-layout-check-");
        try
        {
            CheckPresetStorage(Directory.CreateDirectory(Path.Combine(root.FullName, "storage")).FullName);
            var legacy = Directory.CreateDirectory(Path.Combine(root.FullName, "legacy"));
            var old = Path.Combine(legacy.FullName, "widget.json");
            const string legacyJson = """{"GuestWidgets":["clock","bucket"],"DesktopWidgets":{"Clock":{"Width":425,"Height":310},"Bucket":{"Width":300,"Height":310}}}""";
            File.WriteAllText(old, legacyJson);
            var cache = Path.Combine(Directory.CreateDirectory(Path.Combine(legacy.FullName, "bucket-native-v1")).FullName, "legacy-cache.json");
            const string retained = """{"Owner":"fixture","Snapshot":null}""";
            File.WriteAllText(cache, retained);
            var skipped = Directory.CreateDirectory(Path.Combine(root.FullName, "skip"));
            var sample = Directory.CreateDirectory(Path.Combine(root.FullName, "sample"));
            var memos = Directory.CreateDirectory(Path.Combine(root.FullName, "memos"));
            void Run(string phase, DirectoryInfo profile, string options = "") => DesktopLayerChecks.RunOnFixtureDesktop(
                $"--widget-session-live layout-{phase} \"{profile.FullName}\"{options}");
            Run("legacy", legacy);
            Check(File.ReadAllText(old) == legacyJson && File.ReadAllText(cache) == retained,
                "The imported settings file and the bucket cache must remain intact.");
            Run("skip", skipped);
            Run("skipped-restart", skipped);
            Run("sample-switch", sample);
            RewriteLayoutWithV1Writer(sample.FullName, layout => layout.Placements["system"].Width += 2);
            Run("offline-restart", sample);
            Run("account", sample, " --account");
            Run("memos", memos, " --account");
        }
        finally
        {
            // WebView2 may release its temporary profile handles shortly after the fixture host exits.
            for (var attempt = 0; ; attempt++)
            {
                try { root.Delete(recursive: true); break; }
                catch (IOException) when (attempt < 50) { Thread.Sleep(100); }
            }
        }
    }

    private static async Task CheckLayoutPhase(Application app, HabitApp controller, string phase, string directory)
    {
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        var main = app.MainWindow;
        var store = new WidgetLayoutStore(directory, null);
        Button MainButton(string label)
        {
            main.UpdateLayout();
            return Visuals<Button>(main).Single(button => Equals(button.Content, label));
        }
        Expander? Starter() => Visuals<Expander>(main).SingleOrDefault(item => item.IsVisible && Equals(item.Header, "예시 배치로 시작하기"));
        bool StarterVisible() => Starter() != null;
        IEnumerable<ProPigWindow> Widgets() => app.Windows.OfType<ProPigWindow>().Where(window => window.IsDesktopWidget);
        ProPigWindow? Find(string id) => Widgets().SingleOrDefault(window => window.Title == $"그뚠뎃 {WidgetEntry.ById(id)!.WindowName} 위젯");
        ProPigWindow Open(string id)
        {
            controller.ActivatePanel(id);
            return Find(id) ?? throw new InvalidOperationException("Expected open fixture widget " + id);
        }
        void Edit(Action<Window, ListBox> use)
        {
            var more = MainButton("더 보기 ▾");
            var launcher = more.ContextMenu!.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "저장한 배치…"));
            Exception? failure = null;
            _ = main.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
            {
                Window? dialog = null;
                try
                {
                    dialog = app.Windows.Cast<Window>().Single(window => window.Title == "저장한 배치");
                    dialog.UpdateLayout();
                    use(dialog, Visuals<ListBox>(dialog).Single());
                }
                catch (Exception error) { failure = error; }
                finally { if (dialog?.IsVisible == true) dialog.Close(); }
            });
            launcher.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, launcher));
            if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
        }
        void Press(Window dialog, string label) => ClickButton(Visuals<Button>(dialog).Single(button => Equals(button.Content, label)));
        static WidgetLayoutPreset Pick(ListBox list, string name) => list.Items.Cast<WidgetLayoutPreset>().Single(item => item.Name == name);
        void Apply(string label, string? errorText = null) => Edit((dialog, list) =>
        {
            list.SelectedItem = Pick(list, label);
            Press(dialog, "선택한 배치 적용");
            Check(errorText == null ? !dialog.IsVisible : dialog.IsVisible &&
                Visuals<TextBlock>(dialog).Any(text => text.Text.Contains(errorText, StringComparison.Ordinal)),
                "Applying a layout must report why it failed or close the dialog on success.");
        });
        void Save(string label) => Edit((dialog, list) =>
        {
            Visuals<TextBox>(dialog).Single().Text = label;
            Press(dialog, "현재 배치 저장");
            Check(ReferenceEquals(list.SelectedItem, Pick(list, label)), "The newly saved layout must be selected.");
        });

        switch (phase)
        {
            case "layout-legacy":
                var legacyClock = Find("clock");
                Check(!StarterVisible() && legacyClock != null && Math.Abs(legacyClock.WidgetBounds.Width - 425) <= 1 &&
                    Math.Abs(legacyClock.WidgetBounds.Height - 310) <= 1,
                    $"Imported windows must reopen without offering first-run placement (starter={StarterVisible()}, bounds={legacyClock?.WidgetBounds}).");
                controller.ActivatePanel("bucket");
                Check(Widgets().Count() == 1 && Find("clock") == legacyClock,
                    "Restoring or activating the retired bucket target must leave the clock as the only open widget.");
                Console.WriteLine("PASS isolated legacy startup preserves its clock and skips the retired bucket widget.");
                return;
            case "layout-skip":
                Check(StarterVisible() && !Widgets().Any(), "A fresh profile must offer an opt-in sample without opening any widget.");
                Starter()!.IsExpanded = true;
                ClickButton(MainButton("건너뛰기"));
                Check(!StarterVisible() && !Widgets().Any() && !store.ReadOrUpdate().OfferStarterLayout, "Skipping must persist without changing the active set.");
                Console.WriteLine("PASS isolated first-run skip persists without opening windows.");
                return;
            case "layout-skipped-restart":
                Check(!StarterVisible() && !Widgets().Any(), "Cold offline startup must honor the skip.");
                Open("clock");
                Check(Widgets().Count() == 1, "After skipping, a user must be able to open a widget manually.");
                Console.WriteLine("PASS offline restart honors skip and allows manual placement.");
                return;
            case "layout-offline-restart":
                var active = store.ReadOrUpdate();
                Check(!StarterVisible() && active.GuestWidgets.SetEquals(["clock", "habit-daily", "system"]) && Widgets().Count() == 3,
                    "Cold offline restart must restore the last active set, including the preserved locked widget.");
                var clock = Find("clock")!;
                Check(Find("system") is { IsLayoutLocked: true } && clock.MonitorWorkArea().Contains(clock.WidgetBounds) &&
                    active.Placement("clock").MonitorAnchor is { IsValid: true } current && current.Device != MissingDisplay &&
                    store.ReadPresets(null).Single(item => item.Name == DailyLayout).Windows["clock"].MonitorAnchor?.Device == MissingDisplay &&
                    store.ReadPresets(null).Any(item => item.Name == WidgetLayoutPreset.PreviousName) && active.PresetSwitchId == null,
                    "Cold start after a v1 rewrite must use live geometry and retain sidecar presets including the previous layout.");
                Apply(WidgetLayoutPreset.PreviousName);
                Check(Find("system") != null && Find("habit-daily") == null, "The previous layout must actually apply after a v1 rewrite and cold start.");
                Console.WriteLine("PASS isolated cold offline relaunch after a pre-preset v1 rewrite, named presets, original anchor and previous layout.");
                return;
            case "layout-account":
                Check(Visuals<Button>(main).Any(button => Equals(button.Content, "로그아웃")), "The offline fixture account must be restored.");
                Check(!Widgets().Any(window => Visuals<NativeMemo>(window).Any()),
                    "A signed-in session must not show the guest's native memo.");
                Edit((_, list) => Check(list.Items.Count == 0, "Signed-in account must not see saved guest layouts."));
                Open("clock");
                Save("계정 전용 배치");
                ClickButton(MainButton("로그아웃"));
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                var restoredMemo = Widgets().SelectMany(window => Visuals<NativeMemo>(window)).Single();
                Check(restoredMemo.NoteId == "guest-account-boundary" && Visuals<TextBox>(restoredMemo).Single().Text == "게스트에 남긴 메모",
                    "The signed-out guest must recover the same isolated local record.");
                Edit((_, list) => Check(Pick(list, DailyLayout) != null &&
                    !list.Items.Cast<WidgetLayoutPreset>().Any(item => item.Name == "계정 전용 배치"),
                    "Signed-out layout manager must show only the guest layouts."));
                Check(store.ReadPresets(FixtureUid).Single().Name == "계정 전용 배치" &&
                    store.ReadPresets("different-fixture-account").Count == 0,
                    "Signing out must retain the signed-in layouts privately.");
                Console.WriteLine("PASS isolated offline account restore, preset save and sign-out keep profiles separate.");
                return;
            case "layout-memos":
                Open("clock");
                Save(MonitorLayout);
                var abort = new System.Runtime.InteropServices.COMException("aborted", unchecked((int)0x80004004));
                using (var temporary = new WidgetWebHost("fixture", new Thickness(0), () => Task.CompletedTask))
                {
                    Check(!temporary.CanceledByDisposal(abort), "A live controller abort must remain an error.");
                    temporary.Dispose();
                    Check(temporary.CanceledByDisposal(abort) &&
                        !temporary.CanceledByDisposal(new System.Runtime.InteropServices.COMException()) &&
                        !temporary.CanceledByDisposal(new OperationCanceledException()),
                        "Only a disposed controller's E_ABORT is expected.");
                }
                var listWindow = Open("memo-workspace");
                OpenLocalRecords(listWindow);
                var existing = Widgets().ToHashSet();
                var note = new MemoWindowTarget("preset-fixture-note", false);
                controller.OpenMemoWindow(note);
                var editorWindow = Widgets().Single(window => !existing.Contains(window));
                var editWork = editorWindow.MonitorWorkArea();
                editorWindow.RestoreWidgetGeometry(new Rect(editWork.Left + 37, editWork.Top + 53, 325, 259),
                    null, editWork, false);
                await WaitFor(() => MemoView(listWindow).IsReady && MemoView(editorWindow).IsReady, "The native memo pair must be ready.");
                var accountStore = new AccountMemoStore(directory, FixtureUid);
                var listNote = accountStore.Read()["layout-list-note"];
                accountStore.Save(listNote, listNote with { Content = "빠른 메모 편집" }, creating: false);
                var editor = MemoText(editorWindow);
                var editorBounds = ProPigWindow.WidgetScreenBounds(editorWindow);
                using (File.Open(accountStore.FilePath, FileMode.Open, FileAccess.Read, FileShare.None))
                {
                    editor.Text = "개별 메모 편집";
                    Apply(MonitorLayout);
                }
                Check(!listWindow.IsVisible && Find("memo-workspace") == null && Widgets().Contains(editorWindow) && editorWindow.IsVisible &&
                    ProPigWindow.WidgetScreenBounds(editorWindow) == editorBounds &&
                    editor.Text == "개별 메모 편집" &&
                    store.ReadOrUpdate().MemosToRestore(FixtureUid).Contains(note),
                    "A layout switch must leave the same detached memo, its unsaved editor and its physical rectangle intact.");
                var reopened = Open("memo-workspace");
                OpenLocalRecords(reopened);
                await WaitFor(() => MemoView(reopened).IsReady, "The native list must reopen.");
                Check(Visuals<Button>(MemoView(reopened)).Any(control => AutomationProperties.GetName(control) == "빠른 메모 편집 열기"),
                    "Reopening the omitted list must display the durable local note.");
                Console.WriteLine("PASS isolated account memo HWND, physical geometry and unsaved text survive a switch; quick memo edit persists on reopen.");
                return;
        }

        Check(phase == "layout-sample-switch" && StarterVisible() && !Widgets().Any(), "The sample run starts clean with an opt-in card.");
        Starter()!.IsExpanded = true;
        ClickButton(MainButton("모니터링 모드 · 시스템, 시계"));
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        var existingClock = Find("clock")!;
        Check(!StarterVisible() && Widgets().Count() == 2 && Find("system") != null &&
            !Widgets().SelectMany(Visuals<WebView2>).Any(), "Monitoring sample must open exactly the two native widgets.");
        foreach (var widget in Widgets()) Check(widget.MonitorWorkArea().Contains(widget.WidgetBounds), "Sample widget is outside its work area.");
        foreach (var monitor in ProPigWindow.WidgetMonitors())
            Console.WriteLine($"Layout fixture display {monitor.Device}: {monitor.WorkPixels.Width}x{monitor.WorkPixels.Height} work pixels, {monitor.Scale:P0} DPI.");
        var original = existingClock.WidgetBounds;
        Save(MonitorLayout);
        Find("system")!.RequestClose();
        Open("habit-daily");
        var work = existingClock.MonitorWorkArea();
        var moved = new Rect(work.Left + 22, work.Top + 60, 370, 263);
        existingClock.RestoreWidgetGeometry(moved, null, work, false);
        controller.ActivatePanel("settings/clock");
        var settings = app.Windows.Cast<Window>().Single(window => window.Title == "시계·날씨·달력 · 위젯 설정");
        settings.UpdateLayout();
        var tabs = Visuals<TabControl>(settings).Single();
        tabs.SelectedItem = tabs.Items.OfType<TabItem>().Single(tab => Equals(tab.Header, "모양"));
        settings.UpdateLayout();
        var scale = Visuals<RadioButton>(settings).Single(option => Equals(option.Content, "115%"));
        scale.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, scale));
        settings.Close();
        Save(DailyLayout);
        Check(store.ReadPresets(null).Single(item => item.Name == DailyLayout).Windows["clock"] is { ScalePercent: 115, Display.IsValid: true },
            "Saving real geometry must retain the widget display scale and valid portable geometry.");
        var movedActual = existingClock.WidgetBounds;
        Edit((dialog, list) =>
        {
            list.SelectedItem = Pick(list, MonitorLayout);
            using var denied = File.Open(Path.Combine(directory, "widget-state.json"), FileMode.Open, FileAccess.Read, FileShare.None);
            Press(dialog, "선택한 배치 적용");
            Check(dialog.IsVisible && Find("habit-daily") != null && existingClock.WidgetBounds == movedActual &&
                Visuals<TextBlock>(dialog).Any(text => text.Text.Contains("저장하지 못했습니다", StringComparison.Ordinal)),
                "A failed settings write must leave live windows in their old geometry.");
        });
        controller.ToggleWidgetVisibility();
        Apply(MonitorLayout, "모두 다시 표시");
        Check(Widgets().All(window => !window.IsVisible) && Find("habit-daily") != null && Find("system") == null &&
            controller.GroupVisibilityAction().Label.Contains("숨긴 위젯 모두 표시"),
            "Applying a preset must keep the complete hidden group and avoid opening new windows.");
        controller.ToggleWidgetVisibility();
        Check(Widgets().All(window => window.IsVisible), "Showing the group must restore the entire previous layout.");
        Apply(MonitorLayout);
        Check(ReferenceEquals(existingClock, Find("clock")) && existingClock.WidgetBounds == original && Find("habit-daily") == null &&
            Find("system") != null && store.ReadOrUpdate().Placement("clock").ScalePercent == 100,
            "Applying the first layout must restore the existing clock and change the membership and scale.");
        Apply(WidgetLayoutPreset.PreviousName);
        Check(Find("habit-daily") != null && Find("system") == null && existingClock.WidgetBounds == movedActual,
            "The automatic pre-switch layout must restore the prior live windows and geometry.");
        Apply(MonitorLayout);
        var locked = Find("system")!;
        var lockedBounds = locked.WidgetBounds;
        ProPigWindow.ToggleLayoutLockCommand.Execute(null, locked);
        store.EditPresets(null, presets =>
        {
            var daily = presets.Single(item => item.Name == DailyLayout);
            daily.Windows["clock"] = daily.Windows["clock"] with
            {
                Left = -90000, MonitorAnchor = new(MissingDisplay, 5, 5),
                Display = daily.Windows["clock"].Display! with { StableId = MissingDisplay }
            };
            presets.Add(new("손상된 배치", new() { ["clock"] = daily.Windows["clock"] with { Width = -20 } }));
        });
        Apply("손상된 배치", "위치 정보를 읽을 수 없습니다");
        Check(Widgets().Count() == 2 && existingClock.WidgetBounds == original, "An invalid saved size must not change any live window.");
        Edit((dialog, list) =>
        {
            list.SelectedItem = Pick(list, "손상된 배치");
            Press(dialog, "선택한 배치 삭제");
            Check(!list.Items.Cast<WidgetLayoutPreset>().Any(item => item.Name == "손상된 배치") && Widgets().Count() == 2,
                "Deleting a preset must not close actual windows.");
        });
        Apply(DailyLayout);
        Check(Find("system") == locked && locked.IsLayoutLocked && locked.WidgetBounds == lockedBounds &&
            Find("habit-daily") != null && existingClock.MonitorWorkArea().Contains(existingClock.WidgetBounds),
            "Disconnected preset targets must land on screen without moving or closing a locked window.");
        var fallback = ProPigWindow.WidgetScreenBounds(existingClock);
        var monitors = WidgetPresetDisplay.Order(ProPigWindow.WidgetMonitors());
        Check(monitors[0].WorkPixels.Contains(fallback), "A disconnected target must land on the physical primary screen.");
        var other = monitors.Last();
        main.Left = other.Work.Left + 14;
        main.Top = other.Work.Top + 13;
        var habit = Find("habit-daily")!;
        habit.Left = existingClock.Left;
        habit.Top = existingClock.Top;
        Apply(DailyLayout);
        Check(ProPigWindow.WidgetScreenBounds(existingClock) == fallback,
            "Primary fallback must be identical after moving the manager and another layout member.");
        Apply(MonitorLayout);
        Apply(DailyLayout);
        Console.WriteLine("PASS isolated monitoring sample, save/apply/return/delete, hidden group, denied write, locked window and deterministic primary fallback.");
    }

    // The released develop model before this PR knew these v1 fields. It uses the
    // same mutex, serializer and atomic writer, and discards future members when it saves.
    private sealed class PrePresetState
    {
        public int Version { get; set; } = 1;
        public Choices Preferences { get; set; } = new();
        public Dictionary<string, PrePresetLayout> Layouts { get; set; } = new();
    }

    private sealed class PrePresetLayout : WidgetSelection
    {
        public Dictionary<string, DesktopWidgetPlacement> Placements { get; set; } = new();
        public Dictionary<string, Dictionary<string, bool>> OpenMemos { get; set; } = new();
    }

    private static void RewriteLayoutWithV1Writer(string directory, Action<PrePresetLayout> change)
    {
        var file = new WidgetSettingsFile<PrePresetState>(Path.Combine(directory, "widget-state.json"));
        file.ReadOrUpdate(() => throw new InvalidOperationException("Missing v1 state fixture."),
            state => change(state.Layouts["unpackaged"]));
    }

    private static void CheckPresetStorage(string directory)
    {
        var store = new WidgetLayoutStore(directory, null);
        var oldPreset = new WidgetLayoutPreset("Candidate layout", new()
        {
            ["clock"] = new(50, 70, 400, 300, new("saved-screen", 50, 70))
        });
        var before = oldPreset with { Name = WidgetLayoutPreset.PreviousName };
        var replace = before with { Windows = new()
        {
            ["habit"] = new(100, 50, 320, 478, null),
            ["bucket"] = new(50, 50, 350, 450, null),
        } };
        foreach (var retiredId in new[] {"geuttun-n4", "mirabox-n4"})
        {
            var only = new WidgetLayoutPreset("이전 N4", new() { [retiredId] = oldPreset.Windows["clock"] });
            var mixed = oldPreset with {Windows = new(oldPreset.Windows) { [retiredId] = oldPreset.Windows["clock"] }};
            Check(!only.CanApply(null) && mixed.CanApply(null) &&
                WidgetLayoutPreset.Read(WidgetLayoutPreset.Write(null, "guest", [mixed]), "guest")
                    .Single().Windows[retiredId] == oldPreset.Windows["clock"],
                "A retired-only preset cannot close the current windows. A mixed preset keeps its other widgets and archived geometry.");
        }
        var onlyBucket = new WidgetLayoutPreset("옛 버킷리스트", new() { ["bucket"] = replace.Windows["bucket"] });
        Check(!onlyBucket.CanApply(null), "A retired-only preset cannot replace the active layout with an empty one.");
        store.ReadOrUpdate(layout =>
        {
            layout.GuestWidgets = ["clock"];
            layout.SavedLayouts = WidgetLayoutPreset.Write(null, "guest", [oldPreset]);
        });
        store.MigratePresets(store.ReadOrUpdate());
        RewriteLayoutWithV1Writer(directory, layout => layout.Placements["clock"] = new() { Width = 410 });
        Check(store.ReadOrUpdate().SavedLayouts == null && store.ReadPresets(null).Single().Windows["clock"] == oldPreset.Windows["clock"],
            "The candidate payload must migrate before a pre-preset v1 build saves.");
        void Switch(WidgetLayoutPreset previous, string id) => store.SwitchPreset(null, oldPreset.Name, previous, (layout, selected) =>
        {
            Check(selected?.Windows.ContainsKey("clock") == true, "The switch must read the sidecar.");
            layout.GuestWidgets = [id];
        });
        Switch(before, "system");
        var confirmed = store.ReadOrUpdate().PresetSwitchId;
        Check(confirmed != null && store.ReadPresets(null).Single(item => item.Name == before.Name).Windows.ContainsKey("clock"),
            "The committed switch must publish its matching previous layout.");

        var activeTemporary = Path.Combine(directory, "widget-state.json.tmp");
        var presetPath = Path.Combine(directory, "WidgetPresets", "unpackaged.json");
        string InterruptActiveReplace()
        {
            using var blocked = File.Open(activeTemporary, FileMode.Create, FileAccess.ReadWrite, FileShare.None);
            try
            {
                Switch(replace, "habit");
                throw new InvalidOperationException("The active write was expected to fail after staging the requested switch.");
            }
            catch (IOException) { }
            using var journal = JsonDocument.Parse(File.ReadAllText(presetPath));
            return journal.RootElement.GetProperty("Pending").GetProperty("Id").GetString()!;
        }
        InterruptActiveReplace();
        var restarted = new WidgetLayoutStore(directory, null);
        Check(restarted.ReadOrUpdate().GuestWidgets.SetEquals(["system"]) &&
            restarted.ReadPresets(null).Single(item => item.Name == before.Name).Windows.ContainsKey("clock"),
            "A failed active write must neither change the active widgets nor publish its staged recovery.");

        var interruptedReceipt = InterruptActiveReplace();
        // Simulate process exit after the atomic active replacement and before journal finalization.
        restarted.ReadOrUpdate(layout =>
        {
            layout.PresetSwitchId = interruptedReceipt;
            layout.GuestWidgets = ["habit"];
        });
        var cold = new WidgetLayoutStore(directory, null);
        cold.MigratePresets(cold.ReadOrUpdate());
        RewriteLayoutWithV1Writer(directory, layout => layout.Placements["habit"] = new() { Width = 325 });
        Check(cold.ReadOrUpdate().PresetSwitchId == null && cold.ReadOrUpdate().GuestWidgets.SetEquals(["habit-daily"]) &&
            cold.ReadPresets(null).Any(item => item.Name == oldPreset.Name) &&
            cold.ReadPresets(null).Single(item => item.Name == replace.Name).Windows.ContainsKey("habit"),
            "Restart must publish the matching staged recovery before the next v1 rewrite strips the receipt.");
        Console.WriteLine("PASS candidate migration, released v1 serialization, active write failure and restart between switch and recovery writes.");
    }
}
