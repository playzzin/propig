using System.Windows;

namespace ProPig.Habits;

internal sealed partial class HabitApp
{
    private readonly GeuttunDeckAudio deckAudio = new() { MicEnabled = GeuttunVoiceLink.OnUnmute };

    private GeuttunDeckView CreateIndependentDeck(ProPigWindow owner, string directory, string? uid,
        GeuttunDeckKind kind, Func<bool> current)
    {
        void Open(string id)
        {
            if (current() && WidgetEntry.ById(id) is {} entry && catalog.CanOpen(entry, uid)) OpenMenuWidget(entry);
        }
        GeuttunDeckHotkeyTarget? shortcuts = null;
        GeuttunDeckView? deck = null;
        var store = new GeuttunDeckStore(directory, uid, kind, widgetCatalog: catalog)
        {
            OpenWidgetOnMonitor = (id, selected, host) =>
            {
                if (!current() || WidgetEntry.ById(id) is not {} entry || !catalog.CanOpen(entry, uid)) return "! 위젯을 열 수 없습니다.";
                OpenMenuWidget(entry);
                if (WidgetWindow(entry) is not ProPigWindow target || !target.IsVisible) return "! 위젯 창을 찾을 수 없습니다.";
                return PlaceDeckWidget(target, selected, host);
            },
            SendHotkey = (key, valid) => shortcuts?.Run(key, valid) ?? "! 그뚠뎃을 다시 열어 주세요.",
            SkydiveEscape = () => shortcuts?.SkydiveEscape() == true,
            OpenSavedLayouts = () => { if (current()) deck?.ShowSavedWidgetLayouts(); },
            ToggleAudio = deckAudio.Toggle,
            ControlMedia = GeuttunDeckMedia.Run,
            LiveData = DeckLiveData(directory, uid, current)
        };
        var view = deck = new GeuttunDeckView(store, current, Open) { WebLogos = new(store.LinkedLauncher.FilePath) };
        view.PasteShelfItem = valid => shortcuts?.PastePrevious(valid) == true;
        view.PasteDestination = () => shortcuts?.PasteTargetName();
        view.FindLauncher = () => searchLauncher;
        view.SetWidgetSettingsSource(MakeXLWidgetSettings(owner, uid, current, () => view.ExecutionScreenId));
        view.Loaded += (_, _) => shortcuts ??= new GeuttunDeckHotkeyTarget(owner);
        view.Unloaded += (_, _) => { shortcuts?.Dispose(); shortcuts = null; };
        GeuttunDeckTransfer.Attach(owner, view, store, current);
        return view;
    }

    private void ForgetDeckEdits(string uid)
    {
        var path = GeuttunDeckStore.PathFor(firebase.DataDirectory, uid, GeuttunDeckKind.XL);
        GeuttunDeckHistory.Forget(path);
        GeuttunDeckSnapshots.Forget(path);
    }

    // Live keys read what the matching widgets already show, without starting sync or remote calls.
    private GeuttunDeckLiveSources DeckLiveData(string directory, string? uid, Func<bool> current)
    {
        bool Owner() => current() && firebase.Uid == uid;
        GeuttunDeckLiveFace.Reading? Habits()
        {
            if (!Owner() || !loaded || recordsOwner != (true, uid) || date != FirebaseHabits.Today) return null;
            var today = HabitsOn(FirebaseHabits.Today);
            return GeuttunDeckLiveFace.Habits(today.Count(habit => habit.Checked), today.Count);
        }
        // Checked on the UI thread; the returned read runs in the background.
        Func<GeuttunDeckLiveFace.Reading?>? Todos()
        {
            if (!Owner()) return null;
            // The account store is read only while its sync is running; the deck never starts or stops sync.
            var sync = uid == null ? null : accountTodoSync is { } running && running.Store.Uid == uid ? running : null;
            var store = uid == null ? new TodoStore(directory, null) : sync?.Store;
            if (store is not { Exists: true } || sync?.Denied == true) return null;
            var key = DateTime.Today.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
            return () =>
            {
                var journal = store.Read();
                if (journal.Revoked || sync?.Denied == true) return null;
                // Like the to-do widget: changes waiting to sync count, and the key counts today's schedule.
                var remaining = journal.WithPending().Tasks.Count(task => task.Occurs(key) && !task.CompletedDates.Contains(key));
                return GeuttunDeckLiveFace.Todos(remaining);
            };
        }
        GeuttunDeckLiveFace.Reading? Usage()
        {
            if (uid == null || !Owner() || pcWidgets.LastNativeUsage(uid) is not { } usage) return null;
            var now = DateTimeOffset.UtcNow;
            // Every 5-hour window the AI usage widget shows, including per-model and manually entered ones.
            var tightest = NativeUsageModel.Providers
                .Select(item => (item.Name, Provider: NativeUsageModel.Current(usage.Providers.FirstOrDefault(p => p.Id == item.Id), now)))
                .Where(item => item.Provider is { Status: "OK" or "MANUAL" })
                .SelectMany(item => NativeUsageModel.Windows(item.Provider!)
                    .Where(limit => limit.Id != "7d" && (limit.Id == "5h" || limit.Minutes is > 0 and <= 300))
                    .Select(limit => (item.Name, limit.Remaining)))
                .OrderBy(item => item.Remaining).FirstOrDefault();
            if (tightest.Name == null) return null;
            // Keys are small: use a short provider name on the face; the screen reader hears the same name.
            var name = tightest.Name switch { "Claude Code" => "Claude", "Antigravity" => "Gemini", var other => other };
            return GeuttunDeckLiveFace.AiUsage(name, tightest.Remaining);
        }
        return new(Habits, Todos, Usage, deckAudio.ReadAsync, GeuttunVoiceLink.Ready);
    }

    internal static string PlaceDeckWidget(ProPigWindow target, string? selected, nint host, bool useHostWhenAutomatic = false)
    {
        if (selected == null && !useHostWhenAutomatic) return "✓ 위젯의 기존 배치에서 열었습니다.";
        var all = ProPigWindow.WidgetMonitors(identifyDisplays: true);
        var monitor = selected == null ? null : all.FirstOrDefault(m => string.Equals(m.StableId, selected, StringComparison.OrdinalIgnoreCase));
        var missing = selected != null && monitor == null;
        monitor ??= all.FirstOrDefault(m => m.Handle == host) ?? all.FirstOrDefault(m => m.Primary);
        if (monitor == null) return "! 모니터를 찾지 못해 위젯의 기존 위치를 유지했습니다.";
        var status = missing ? "! 선택한 모니터가 분리되어 이번에만 자동 화면을 사용했습니다." : "✓ 선택한 모니터에서 위젯을 열었습니다.";
        if (ProPigWindow.GetMonitor(target) == monitor.Handle) return status;
        if (target.IsLayoutLocked) return "! 이동·크기 잠금 중이라 위젯의 기존 위치를 유지했습니다.";
        if (WidgetGeometry.Read(target) is not {} geometry) return "! 위젯의 위치를 확인하지 못했습니다.";
        var work = monitor.Work;
        var anchor = geometry.Monitor;
        var size = new Size(Math.Min(geometry.Bounds.Width, work.Width), Math.Min(geometry.Bounds.Height, work.Height));
        var bounds = WidgetMonitor.Fit(work, new Rect(new Point(work.Left + (anchor?.X ?? 16), work.Top + (anchor?.Y ?? 16)), size));
        target.RestoreWidgetGeometry(bounds, new(monitor.Device, bounds.Left - work.Left, bounds.Top - work.Top), work, target.WidgetWasMaximized);
        return ProPigWindow.GetMonitor(target) == monitor.Handle ? status : "! Windows에서 대상 모니터 배치를 확인하지 못했습니다.";
    }
}
