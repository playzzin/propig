using System.IO;
using System.Runtime.ExceptionServices;
using System.Windows;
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
            var legacy = Directory.CreateDirectory(Path.Combine(root.FullName, "legacy"));
            var old = Path.Combine(legacy.FullName, "widget.json");
            const string legacyJson = """{"GuestWidgets":["clock"],"DesktopWidgets":{"Clock":{"Width":425,"Height":310}}}""";
            File.WriteAllText(old, legacyJson);
            var skipped = Directory.CreateDirectory(Path.Combine(root.FullName, "skip"));
            var sample = Directory.CreateDirectory(Path.Combine(root.FullName, "sample"));
            void Run(string phase, DirectoryInfo profile, string options = "") => DesktopLayerChecks.RunOnFixtureDesktop(
                $"--widget-session-live layout-{phase} \"{profile.FullName}\"{options}");
            Run("legacy", legacy);
            Check(File.ReadAllText(old) == legacyJson, "Starter detection must leave the imported settings file intact.");
            Run("skip", skipped);
            Run("skipped-restart", skipped);
            Run("sample-switch", sample);
            Run("offline-restart", sample);
            Run("account", sample, " --account");
        }
        finally { root.Delete(recursive: true); }
    }

    private static async Task CheckLayoutPhase(Application app, HabitApp controller, string phase, string directory)
    {
        Check(DesktopLayerChecks.OnFixtureDesktop(), "Layout UI checks must run on the unswitched desktop.");
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        var main = app.MainWindow;
        var store = new WidgetLayoutStore(directory, null);
        Button MainButton(string label)
        {
            main.UpdateLayout();
            return Visuals<Button>(main).Single(button => Equals(button.Content, label));
        }
        bool StarterVisible() => Visuals<TextBlock>(main).Any(text => text.IsVisible && text.Text == "예시 배치로 시작하기");
        IEnumerable<ProPigWindow> Widgets() => app.Windows.OfType<ProPigWindow>().Where(window => window.IsDesktopWidget);
        ProPigWindow? Find(string id) => Widgets().SingleOrDefault(window => window.Title == $"그뚠뎃 {WidgetEntry.ById(id)!.Label} 위젯");
        ProPigWindow Open(string id)
        {
            controller.ActivatePanel(id);
            return Find(id) ?? throw new InvalidOperationException("Expected open fixture widget " + id);
        }
        void Edit(Action<Window, ListBox> use)
        {
            var launcher = MainButton("저장한 배치…");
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
            ClickButton(launcher);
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
                Console.WriteLine("PASS isolated legacy startup preserves its clock and does not offer a sample.");
                return;
            case "layout-skip":
                Check(StarterVisible() && !Widgets().Any(), "A fresh profile must offer an opt-in sample without opening any widget.");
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
                Check(!StarterVisible() && active.GuestWidgets.SetEquals(["clock", "habit", "system"]) && Widgets().Count() == 3,
                    "Cold offline restart must restore the last active set, including the preserved locked widget.");
                var clock = Find("clock")!;
                Check(Find("system") is { IsLayoutLocked: true } && clock.MonitorWorkArea().Contains(clock.WidgetBounds) &&
                    active.Placement("clock").MonitorAnchor is { IsValid: true } current && current.Device != MissingDisplay &&
                    WidgetLayoutPreset.Read(active, null).Single(item => item.Name == DailyLayout).Windows["clock"].MonitorAnchor?.Device == MissingDisplay,
                    "Cold start must use live geometry and retain the saved disconnected target.");
                Console.WriteLine("PASS isolated cold offline relaunch restored active windows, locked geometry and the original preset anchor.");
                return;
            case "layout-account":
                Check(Visuals<Button>(main).Any(button => Equals(button.Content, "로그아웃")), "The offline fixture account must be restored.");
                Edit((_, list) => Check(list.Items.Count == 0, "Signed-in account must not see saved guest layouts."));
                Open("clock");
                Save("계정 전용 배치");
                ClickButton(MainButton("로그아웃"));
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Edit((_, list) => Check(Pick(list, DailyLayout) != null &&
                    !list.Items.Cast<WidgetLayoutPreset>().Any(item => item.Name == "계정 전용 배치"),
                    "Signed-out layout manager must show only the guest layouts."));
                Check(WidgetLayoutPreset.Read(store.ReadOrUpdate(), FixtureUid).Single().Name == "계정 전용 배치" &&
                    WidgetLayoutPreset.Read(store.ReadOrUpdate(), "different-fixture-account").Count == 0,
                    "Signing out must retain the signed-in layouts privately.");
                Console.WriteLine("PASS isolated offline account restore, preset save and sign-out keep profiles separate.");
                return;
        }

        Check(phase == "layout-sample-switch" && StarterVisible() && !Widgets().Any(), "The sample run starts clean with an opt-in card.");
        ClickButton(MainButton("모니터링 모드 · 시스템, 시계, 독"));
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        var existingClock = Find("clock")!;
        Check(!StarterVisible() && Widgets().Count() == 3 && Find("system") != null && Find("dock") != null &&
            !Widgets().SelectMany(Visuals<WebView2>).Any(), "Monitoring sample must open exactly the three native widgets.");
        foreach (var widget in Widgets()) Check(widget.MonitorWorkArea().Contains(widget.WidgetBounds), "Sample widget is outside its work area.");
        foreach (var monitor in ProPigWindow.WidgetMonitors())
            Console.WriteLine($"Layout fixture display {monitor.Device}: {monitor.WorkPixels.Width}x{monitor.WorkPixels.Height} work pixels, {monitor.Scale:P0} DPI.");
        var original = existingClock.WidgetBounds;
        Save(MonitorLayout);
        Find("system")!.RequestClose();
        Find("dock")!.RequestClose();
        Open("habit");
        var work = existingClock.MonitorWorkArea();
        var moved = new Rect(work.Left + 22, work.Top + 60, 370, 263);
        existingClock.RestoreWidgetGeometry(moved, null, work, false);
        controller.ActivatePanel("settings/clock");
        var settings = app.Windows.Cast<Window>().Single(window => window.Title == "시계·날씨 · 위젯 설정");
        settings.UpdateLayout();
        var tabs = Visuals<TabControl>(settings).Single();
        tabs.SelectedItem = tabs.Items.OfType<TabItem>().Single(tab => Equals(tab.Header, "모양"));
        settings.UpdateLayout();
        var scale = Visuals<RadioButton>(settings).Single(option => Equals(option.Content, "115%"));
        scale.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, scale));
        settings.Close();
        Save(DailyLayout);
        Check(WidgetLayoutPreset.Read(store.ReadOrUpdate(), null).Single(item => item.Name == DailyLayout).Windows["clock"].ScalePercent == 115,
            "Saving real geometry must retain the setting's widget display scale.");
        var movedActual = existingClock.WidgetBounds;
        Edit((dialog, list) =>
        {
            list.SelectedItem = Pick(list, MonitorLayout);
            using var denied = File.Open(Path.Combine(directory, "widget-state.json"), FileMode.Open, FileAccess.Read, FileShare.None);
            Press(dialog, "선택한 배치 적용");
            Check(dialog.IsVisible && Find("habit") != null && existingClock.WidgetBounds == movedActual &&
                Visuals<TextBlock>(dialog).Any(text => text.Text.Contains("저장하지 못했습니다", StringComparison.Ordinal)),
                "A failed settings write must leave live windows in their old geometry.");
        });
        Apply(MonitorLayout);
        Check(ReferenceEquals(existingClock, Find("clock")) && existingClock.WidgetBounds == original && Find("habit") == null &&
            Find("system") != null && Find("dock") != null && store.ReadOrUpdate().Placement("clock").ScalePercent == 100,
            "Applying the first layout must restore the existing clock and change the membership and scale.");
        Apply(WidgetLayoutPreset.PreviousName);
        Check(Find("habit") != null && Find("dock") == null && existingClock.WidgetBounds == movedActual,
            "The automatic pre-switch layout must restore the prior live windows and geometry.");
        Apply(MonitorLayout);
        var locked = Find("system")!;
        var lockedBounds = locked.WidgetBounds;
        ProPigWindow.ToggleLayoutLockCommand.Execute(null, locked);
        store.ReadOrUpdate(layout =>
        {
            var presets = WidgetLayoutPreset.Read(layout, null);
            var daily = presets.Single(item => item.Name == DailyLayout);
            daily.Windows["clock"] = daily.Windows["clock"] with { Left = -90000, MonitorAnchor = new(MissingDisplay, 5, 5) };
            presets.Add(new("손상된 배치", new() { ["clock"] = daily.Windows["clock"] with { Width = -20 } }));
            WidgetLayoutPreset.Write(layout, null, presets);
        });
        Apply("손상된 배치", "위치 정보를 읽을 수 없습니다");
        Check(Widgets().Count() == 3 && existingClock.WidgetBounds == original, "An invalid saved size must not change any live window.");
        Edit((dialog, list) =>
        {
            list.SelectedItem = Pick(list, "손상된 배치");
            Press(dialog, "선택한 배치 삭제");
            Check(!list.Items.Cast<WidgetLayoutPreset>().Any(item => item.Name == "손상된 배치") && Widgets().Count() == 3,
                "Deleting a preset must not close actual windows.");
        });
        Apply(DailyLayout);
        Check(Find("system") == locked && locked.IsLayoutLocked && locked.WidgetBounds == lockedBounds && Find("dock") == null &&
            Find("habit") != null && existingClock.MonitorWorkArea().Contains(existingClock.WidgetBounds),
            "Disconnected preset targets must land in a current work area without moving or closing a locked window.");
        Console.WriteLine("PASS isolated monitoring sample, save/apply/return/delete, scale, corrupt preset, denied write, locked window and detached-display fallback.");
    }
}
