using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace ProPig.Habits;

internal sealed partial class HabitApp
{
    private readonly DesktopWidgetLayer widgetLayer = new();
    private readonly Func<Action, WidgetVisibilityHotkey> createVisibilityHotkey;
    private readonly WidgetLayoutStore layoutStore;
    private DesktopLayout savedLayout = new();
    private readonly Dictionary<string, WidgetGeometry> changedBounds = new();
    private readonly Dictionary<(WidgetEntry Entry, string? Uid), bool> changedActive = new();
    private readonly Dictionary<(string? Uid, string Id), MemoWindowChange> changedMemos = new();
    private readonly Dictionary<string, (Size Size, double? LauncherZoom)> changedSizes = new();
    private readonly Dictionary<string, int> changedScales = new();
    private readonly Dictionary<(string Id, string Part), bool> changedParts = new();
    private Action<DesktopWidgetPlacement>? changeSystemView;
    private readonly Dictionary<string, WidgetWindowOptions> changedWindowOptions = new();
    private readonly DispatcherTimer savePlacement = new();
    private WidgetSettings? settings;
    private WidgetSettingsTarget? settingsTarget;
    private WidgetTray? tray;
    private bool exiting;
    private bool suspendingWidgets;
    private readonly Dictionary<WidgetEntry, WidgetSettingsTarget> managedNotes = new();
    private readonly HashSet<ProPigWindow> foldedTogether = [];

    private sealed record WidgetSettingsTarget(WidgetEntry Entry, string? Account = null, MemoWindowTarget? Memo = null,
        ProPigWindow? DetachedWindow = null, Func<IMemoWindowEditor?>? MemoEditor = null)
    {
        internal string PlacementId => Memo?.PlacementId(Account) ?? Entry.Id;
    }

    private async Task StartAsync(bool startup)
    {
        ProcessLocalDeletion();
        try
        {
            choices = layoutStore.Preferences();
        }
        catch (InvalidDataException error)
        {
            MessageBox.Show(error.Message + " 더 최신 버전의 그뚠뎃에서 열어 주세요.", "그뚠뎃 · 위젯 설정",
                MessageBoxButton.OK, MessageBoxImage.Information);
            Application.Current.Shutdown();
            return;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { }
        ApplyWidgetTheme();
        try
        {
            savedLayout = layoutStore.ReadOrUpdate();
            layoutStore.MigratePresets(savedLayout);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or JsonException)
        {
            System.Diagnostics.Trace.TraceWarning("Could not read desktop widget layout: {0}", error.Message);
        }
        savePlacement.Tick += (_, _) =>
        {
            FlushPlacement();
            if (manager.IsVisible) manager.Refresh();
        };
        widgetVisibilityHotkey = createVisibilityHotkey(ToggleWidgetVisibility);
        StartXLSummonHotkey();
        tray = new WidgetTray(main.Title, ShowDashboard, ShowManager, () => AvailableWidgets().Concat(managedNotes.Keys),
            IsWidgetOpen, IsWidgetHidden, FindOrOpen,
            GroupFoldAction, ToggleGroupFold, GroupVisibilityAction, ToggleWidgetVisibility, EditWidgetsFromTray, ExitApp,
            compact: catalog.Compact);
        // A direct launcher activation should present the small dock without opening the dashboard.
        if (!startup && !pendingStartScreen && pendingPanel != WidgetEntry.QuickLauncher.Id) ShowMain();
        if (pendingStartScreen && choices.StartInManager) { pendingStartScreen = false; ShowManager(); }
        var createShortcut = CreateDesktopShortcut(showResult: false, preserveMissing: choices.DesktopShortcutCreated);
        await Run(async () =>
        {
            string? restoring = null;
            try
            {
                await firebase.RestoreAsync(() =>
                {
                    if (exiting) return;
                    restoring = firebase.Uid;
                    RestoreWindowsControlScope();
                    foreach (var entry in catalog.ToRestore(savedLayout, restoring)
                        .Where(entry => entry.Surface is DesktopSurface.Market or DesktopSurface.Usage ||
                            LocalPcWidgetView.Supports(entry.Surface) || GeuttunDeckRoutes.IsDeck(entry.Surface)))
                        OpenDesktopWidget(entry.Surface!.Value, entry.Label, activate: false, restore: true);
                    localStartOwner = restoring;
                    if (pendingStartScreen) PresentEarlyStartScreen();
                });
            }
            finally
            {
                SessionRestored = true;
                if (!exiting)
                {
                    if (restoring != null && restoring != firebase.Uid) SuspendAccountWidgets();
                    CompleteEarlyStartScreen();
                    if (!ActiveCleanupPending()) RestoreWidgets();
                    else if (pendingStartScreen) { pendingStartScreen = false; ShowManager(); }
                }
            }
            if (!exiting)
            {
                await PollAccountDeletion();
                await Read();
            }
        }, "연결을 확인하지 못했습니다.");
        if (exiting) return;
        StartWorkspaces(startup);
        refresh.Start();
        if (catalog.Includes(WidgetEntry.ById("system"))) _ = pcWidgets.Refresh();
        await createShortcut;
    }

    private bool externalDockAction;
    internal readonly PcWidgetWindows.OpenRequests WindowRequests = new();
    private readonly List<string> pendingDecks = [];

    internal void QueueStartupPanel(string? id)
    {
        if (id == null || !catalog.Accepts(id) || PcWidgetWindows.IsRetiredTarget(id)) return;
        if (id == PcWidgetWindows.StartScreen)
        {
            if ((pendingPanel == null || pendingPanel == WidgetEntry.QuickLauncher.Id) && pendingDecks.Count == 0)
                pendingStartScreen = true;
            return;
        }
        // The launcher has its own executable. Starting it must not supersede
        // a separate request to open the deck while account restore is pending.
        if (id != WidgetEntry.QuickLauncher.Id) pendingStartScreen = false;
        if (WidgetEntry.ById(id) is { } entry && GeuttunDeckRoutes.IsDeck(entry.Surface))
        {
            if (!pendingDecks.Contains(entry.Id)) pendingDecks.Add(entry.Id);
        }
        else pendingPanel = id;
    }

    internal async void ActivatePanel(string id)
    {
        if (!catalog.Accepts(id)) return;
        if (id == PcWidgetWindows.StartScreen) { ShowStartScreen(); return; }
        if (id == "main")
        {
            pendingStartScreen = false;
            if (pendingPanel == "main") pendingPanel = null;
            ShowManager();
            return;
        }
        if (WidgetEntry.IsRetiredWidgetId(id) && WidgetEntry.CurrentId(id) == id || PcWidgetWindows.IsRetiredTarget(id)) return;
        // Device keys repeat; a press during startup is dropped rather than queued.
        if (id.StartsWith(XLRemotePrefix, StringComparison.Ordinal))
        {
            // A command that started the app runs once, not again on a later widget restore.
            if (pendingPanel == id) pendingPanel = null;
            RunXLRemote(id);
            return;
        }
        if (!SessionRestored)
        {
            QueueStartupPanel(id);
            if (id != WidgetEntry.QuickLauncher.Id) ShowMain();
            return;
        }
        var settingsEntry = PcWidgetWindows.SettingsEntry(id);
        if ((settingsEntry ?? WidgetEntry.ById(id)) is { } entry && entry.CanOpen(firebase.Uid))
        {
            pendingPanel = null;
            if (settingsEntry != null)
                ShowWidgetSettings(entry, main.IsVisible && main.WindowState != WindowState.Minimized ? main : null);
            else OpenMenuWidget(entry);
            return;
        }
        if (firebase.Uid is not string uid)
        {
            pendingPanel = id;
            ShowMain();
            PaintMain();
            return;
        }
        pendingPanel = null;
        var parts = id.Split('/');
        if (parts.Length is 2 or 3 && parts[0] == "dock" && PcWidgetWindows.IsWebAction(parts[^1]) &&
            PcWidgetActions.Names.TryGetValue(parts[^1], out var label))
        {
            if (externalDockAction) return;
            externalDockAction = true;
            try
            {
                var target = parts[^1];
                var deviceId = parts.Length == 3 ? parts[1] : null;
                if (deviceId != null && !pcWidgets.MatchesSharedDevice(uid, deviceId)) return;
                var trusted = pcWidgets.IsTrustedView(uid, deviceId, target);
                if (!trusted) ShowMain();
                if ((trusted || MessageBox.Show(main,$"이 PC에서 ‘{label}’ 동작을 열까요?","그뚠뎃 · 바로가기", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes) &&
                    !exiting && firebase.Uid == uid && (deviceId == null || pcWidgets.MatchesSharedDevice(uid, deviceId)))
                {
                    var result = await pcWidgets.Execute(target, main, uid);
                    if (result != "Windows에 요청했습니다.") MessageBox.Show(main,result,"그뚠뎃 · 바로가기");
                }
            }
            finally { externalDockAction = false; }
            return;
        }
    }

    private void CloseDesktopWidgets()
    {
        EndXLSummon(restore: true);
        suspendingWidgets = true;
        try
        {
            foreach (var window in desktopWidgets.Values.Concat(memoWindows.Values).ToArray()) window.Close();
        }
        finally { suspendingWidgets = false; }
    }

    private static double RestoreDimension(double? saved, double defaultSize, double minimum, double available) =>
        Math.Clamp(saved is double size && double.IsFinite(size) ? size : defaultSize, minimum, Math.Max(minimum, available));

    private IEnumerable<WidgetEntry> AvailableWidgets() =>
        catalog.Listed.Where(entry => SessionRestored && entry.CanOpen(firebase.Uid));

    private Window? WidgetWindow(WidgetEntry entry) =>
        entry.IsMemoInstance ? managedNotes.GetValueOrDefault(entry)?.DetachedWindow :
        entry == WidgetEntry.HabitTracker && widget != null ? widget :
        entry.Surface is DesktopSurface surface ? desktopWidgets.GetValueOrDefault(surface) : null;

    private WidgetSettingsTarget ManagerTarget(WidgetEntry entry) =>
        managedNotes.GetValueOrDefault(entry) ?? new WidgetSettingsTarget(entry);

    private IMemoWindowEditor? ManagedMemoEditor(WidgetEntry entry) =>
        managedNotes.TryGetValue(entry, out var target) && CanConfigure(target) ? target.MemoEditor?.Invoke() : null;

    private void OpenManagedMemoRecovery(WidgetEntry entry)
    {
        if (ManagedMemoEditor(entry) is not { MemoState.Warning: not null } editor) return;
        FindOrOpen(entry);
        editor.OpenMemoRecovery();
    }

    private void FindOrOpen(WidgetEntry entry)
    {
        if (!entry.IsMemoInstance) ActivatePanel(entry.Id);
        else if (managedNotes.TryGetValue(entry, out var note) && CanConfigure(note)) note.DetachedWindow?.RevealWidget();
    }

    private ProPigWindow? WidgetWindow(WidgetSettingsTarget target) =>
        (target.Memo == null ? WidgetWindow(target.Entry) : memoWindows.GetValueOrDefault(target.Memo.Id)) as ProPigWindow;

    private bool CanConfigure(WidgetSettingsTarget target) =>
        !exiting && !target.Entry.IsMemoInstance && catalog.CanOpen(target.Entry, firebase.Uid) &&
        (target.Memo == null || target.Account == firebase.Uid && WidgetWindow(target) == target.DetachedWindow);

    private bool IsWidgetOpen(WidgetEntry entry) => WidgetWindow(entry) != null;

    private bool IsWidgetHidden(WidgetEntry entry) =>
        WidgetWindow(entry) is ProPigWindow window && groupHiddenWidgets.Contains(window);

    private void SetWindowOptions(WidgetSettingsTarget target, Func<WidgetWindowOptions, WidgetWindowOptions> change)
    {
        if (!CanConfigure(target)) return;
        var placement = savedLayout.Placement(target.PlacementId);
        placement.Window = change(placement.Window);
        changedWindowOptions[target.PlacementId] = placement.Window;
        WidgetWindow(target)?.ApplyPresentation(placement);
        FlushPlacement();
        RefreshSettings(target);
        manager.Refresh();
    }

    private void OpenManagedWidget(WidgetEntry entry, bool restore = false, bool activate = false)
    {
        if (exiting || !SessionRestored || !catalog.CanOpen(entry, firebase.Uid)) return;
        // 대시보드·상점·안내는 메인 창 화면이다. 예전 배치와 프리셋은 건너뛰고, 사용자가 직접 열면 메인 창을 보여 준다.
        if (entry.OpensInMainWindow)
        {
            if (activate) ShowDashboard();
            return;
        }
        // Habit stats, manage and manual open (or find) the one habit tracker window and switch it to that view.
        var habitView = entry.HabitView;
        entry = entry.Canonical;
        // A direct request for the XL turns a visit into a normal open at the XL's own place.
        if (activate && GeuttunDeckRoutes.IsDeck(entry.Surface)) SettleXLSummon(keepOpen: true);
        // The sign-in flow reopens public windows; guest-only local selections belong to the guest layout.
        if (!restore && !activate && (entry.Surface is DesktopSurface.System || GeuttunDeckRoutes.IsDeck(entry.Surface))) return;
        if (entry == WidgetEntry.HabitTracker && firebase.Uid == null) OpenGuestHabitTracker(activate, restore);
        else if (entry.Surface is DesktopSurface surface) OpenDesktopWidget(surface, entry.Label, activate, restore);
        if (habitView != null && desktopWidgets.GetValueOrDefault(DesktopSurface.HabitDaily)?.Content is ContentControl { Content: DesktopWorkspace habits })
            habits.ShowHabitView(habitView);
    }

    private void CloseManagedWidget(WidgetEntry entry)
    {
        if (WidgetWindow(entry) is ProPigWindow open) open.RequestClose();
    }

    private void RestoreWidgets()
    {
        var uid = firebase.Uid;
        accountViewsOwner = uid;
        RestoreSearch();
        accountViewsReset = firebase.ResetGeneration(uid);
        if (ActiveCleanupPending()) return;
        RestoreWindowsControlScope();
        if (uid != null && catalog.HasRecords)
        {
            AccountMemos(uid).Start();
            AccountTodos(uid).Start();
        }
        if (catalog.Includes(WidgetEntry.HabitTracker))
        {
            var days = RecordDates(FirebaseHabits.Today).Distinct().ToArray();
            try { PaintLocalHabits(uid, new HabitLedger(firebase.DataDirectory, uid).Read(), days); }
            catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or JsonException)
            {
                PaintLocalHabits(uid, new(), days);
                status = "이 PC의 습관 기록을 확인할 수 없습니다.";
            }
        }
        foreach (var entry in catalog.ToRestore(savedLayout, firebase.Uid).ToArray())
            OpenManagedWidget(entry, restore: true);
        foreach (var open in desktopWidgets.Values)
            if (open.Content is ContentControl { Content: LocalPcWidgetView native }) native.UpdateCommands();
        if (catalog.HasRecords)
            foreach (var memo in savedLayout.MemosToRestore(firebase.Uid).ToArray())
                OpenDesktopWidget(DesktopSurface.Memo, "메모", activate: false, restore: true, memo: memo);
        manager.Refresh();
        if (pendingStartScreen) ShowStartScreen();
        var requested = pendingPanel;
        foreach (var id in pendingDecks.ToArray()) ActivatePanel(id);
        pendingDecks.Clear();
        if (requested != null) ActivatePanel(requested);
    }

    private void SuspendAccountWidgets()
    {
        ReleaseSearch();
        LauncherWorkspaceSession.Reset();
        EndXLSummon(restore: true);
        _ = StopAccountMemos();
        _ = StopAccountTodos();
        foldedTogether.Clear();
        manager.ShowHome();
        ForgetClosedWidget();
        FinishLayoutEdit(false);
        settings?.Window.Close();
        widget?.Close();
        CloseDesktopWidgets();
        activeDeckPlacement = null;
    }

    private void ShowManager()
    {
        pendingStartScreen = false;
        manager.ShowHome();
        NavigateMain(dashboard: false);
    }

    private void ShowDashboard() => NavigateMain(dashboard: true);

    private void NavigateMain(bool dashboard)
    {
        if (exiting) return;
        showDashboard = dashboard && catalog.Includes(WidgetEntry.ById("dashboard")) && firebase.Uid != null;
        if (main.IsVisible) PaintMain();
        ShowMain();
    }

    private void ShowWidgetSettings(WidgetEntry entry) => ShowWidgetSettings(entry, null);

    private void ShowWidgetSettings(WidgetEntry entry, Window? owner)
        => ShowWidgetSettings(new WidgetSettingsTarget(entry), owner);

    private void ShowWidgetSettings(WidgetSettingsTarget target, Window? owner, WidgetSettingsTab tab = WidgetSettingsTab.Display)
    {
        if (!CanConfigure(target)) return;
        var entry = target.Entry;
        if (settingsTarget != target)
        {
            settings?.Window.Close();
            settings = new WidgetSettings(entry, WidgetSettingsActionsFor(target));
            settingsTarget = target;
            settings.Window.Owner = owner
                ?? (WidgetWindow(target) is { IsVisible: true, WindowState: not WindowState.Minimized } parent ? parent : null)
                ?? (main.IsVisible && main.WindowState != WindowState.Minimized ? main : null);
            if (settings.Window.Owner != null) settings.Window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            settings.Window.Closed += (_, _) => { settings = null; settingsTarget = null; };
            RefreshSettings(target);
            settings.Window.Show();
        }
        if (settings == null) return;
        settings.SelectTab(tab);
        if (settings.Window.WindowState == WindowState.Minimized) settings.Window.WindowState = WindowState.Normal;
        settings.Window.Activate();
    }

    private void RefreshSettings(WidgetEntry entry)
        => RefreshSettings(new WidgetSettingsTarget(entry));

    private void RefreshSettings(WidgetSettingsTarget target)
    {
        ScheduleWidgetTabRefresh();
        if (settingsTarget != target || settings == null) return;
        var placement = savedLayout.Placement(target.PlacementId);
        var open = WidgetWindow(target);
        settings.Refresh(placement, WidgetSettingsSize(target.Entry, placement, open), open != null, editingLayout,
            open != null && groupHiddenWidgets.Contains(open));
    }

    private static Size WidgetSettingsSize(WidgetEntry entry, DesktopWidgetPlacement placement, ProPigWindow? open)
    {
        if (open is { IsLoaded: true } && !open.WidgetBounds.IsEmpty) return open.WidgetBounds.Size;
        return placement is { Width: double w, Height: double h } && w > 0 && h > 0 && double.IsFinite(w) && double.IsFinite(h)
            ? new Size(w, h) : WidgetPresentation.DefaultSize(entry);
    }

    private WidgetSettingsActions WidgetSettingsActionsFor(WidgetSettingsTarget target, Action<WidgetOptionEdit>? remember = null)
    {
        var entry = target.Entry;
        var id = target.PlacementId;
        void Edit(string label, Action change)
        {
            if (!CanConfigure(target)) return;
            if (remember == null) change();
            else EditWidgetPlacement(target, label, change, remember);
        }

        void Apply()
        {
            FlushPlacement();
            WidgetWindow(target)?.ApplyPresentation(savedLayout.Placement(id));
            if (entry == WidgetEntry.HabitTracker && widget != null) PaintGuestHabitTracker();
            RefreshSettings(target);
        }

        void SelectSystemView(string label) => Edit("표시 항목을 바꿨어요", () =>
        {
            changeSystemView += placement => WidgetPresentation.ApplySystemView(placement, label);
            Apply();
        });

        return new(size => Edit("창 크기를 바꿨어요", () => ResizeWidget(target, size)),
            percent => Edit("글자와 내용 크기를 바꿨어요", () => { changedScales[id] = percent; Apply(); }),
            (part, visible) => Edit("표시 항목을 바꿨어요", () =>
            {
                if (entry.Id == "system" && part != WidgetPresentation.Toolbar)
                    changeSystemView += placement => WidgetPresentation.SetCustomSystemPart(placement, part, visible);
                else changedParts[(id, part)] = visible;
                Apply();
            }),
            entry.Id == "system" ? SelectSystemView : null,
            () => Edit("표시 항목과 크기를 되돌렸어요", () =>
            {
                changedScales[id] = 100;
                if (entry.Id == "system")
                    changeSystemView += placement =>
                    {
                        WidgetPresentation.ApplySystemView(placement, WidgetPresentation.FullSystemView);
                        placement.SystemHardwareAlwaysExpanded = false;
                    };
                else
                    foreach (var part in WidgetPresentation.Parts(entry.Id)) changedParts[(id, part.Key)] = true;
                Apply();
            }),
            change => Edit("창 설정을 바꿨어요", () => SetWindowOptions(target, change)),
            () =>
            {
                if (!CanConfigure(target)) return;
                if (remember != null) ToggleWidgetFromXL(entry, remember);
                else if (target.Memo == null) OpenManagedWidget(entry, activate: true);
                else OpenDesktopWidget(DesktopSurface.Memo, "메모", activate: true, memo: target.Memo);
            })
        {
            SetDisplayMode = mode => Edit($"{mode.Label}으로 표시 항목을 바꿨어요", () =>
            {
                foreach (var part in mode.Managed(entry.Id)) changedParts[(id,part.Key)] = !mode.Hidden.Contains(part.Key);
                Apply();
            }),
            SetSystemHardwareExpanded = entry.Id == "system" ? expanded => Edit("하드웨어 상세 표시를 바꿨어요", () =>
            {
                changeSystemView += placement => placement.SystemHardwareAlwaysExpanded = expanded;
                Apply();
            }) : null,
            AppearanceTransfer = CreateAppearanceTransfer(target)
        };
    }

    private void ResizeWidget(WidgetSettingsTarget target, Size requested)
    {
        if (!CanConfigure(target)) return;
        var placement = savedLayout.Placement(target.PlacementId);
        if (placement.Window.LockPosition) return;
        if (target.Entry.Surface == DesktopSurface.Clock && placement.CalendarExpanded)
            requested = WidgetPresentation.ClockDisclosureSize(requested, true) ?? requested;
        var window = WidgetWindow(target);
        if (editingLayout && window == null) return;
        var work = window?.MonitorWorkArea() ?? WidgetMonitor.Restore(placement, ProPigWindow.WidgetMonitors())?.Monitor.Work
            ?? SystemParameters.WorkArea;
        var size = WidgetPresentation.FitSize(target.Entry, requested, work.Size);
        if (window != null)
        {
            window.SetWidgetSize(window.HasLauncherDock ? window.LauncherPreset(requested) : size, work);
            RememberBounds(window);
        }
        else
        {
            double? zoom = null;
            if (target.Entry.Surface == DesktopSurface.QuickLauncher)
            {
                var store = new QuickLauncherStore(firebase.DataDirectory,firebase.Uid);
                try
                {
                    var p=store.Read();
                    double factor = ProPigWindow.LauncherPresetScale(requested);
                    zoom = factor;
                    bool touch = factor >= ProPigWindow.LauncherTouchThreshold;
                    var viewport = new Size(work.Width / factor, work.Height / factor);
                    int count = QuickLauncherArrangement.VisibleCount(p, viewport, touch);
                    var natural = QuickLauncherArrangement.Desired(p.Layout, count, p.ProfileMascot ?? store.ReadAppearance().Mascot,
                        false, p.Profiles.Count > 1, QuickLauncherArrangement.PagesFor(p, count) > 1, touch);
                    size=ProPigWindow.FitLauncherRectangle(new(natural.Width*factor,natural.Height*factor),work.Size);
                }
                catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or System.IO.InvalidDataException or System.Text.Json.JsonException)
                { return; }
            }
            changedSizes[target.PlacementId] = (size, zoom);
        }
        FlushPlacement();
        RefreshSettings(target);
    }

    private Menu CreateWidgetsMenu()
    {
        // 메인 창 위쪽의 다른 버튼과 같은 높이·테두리로 보이게 한다(기본 메뉴 머리글은 글자만 떠 보인다).
        var menu = new Menu { Background = Brushes.Transparent, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 0, 6, 6) };
        var widgets = CreateWidgetActions("위젯 ▾", Foreground);
        widgets.Padding = new Thickness(10, 7, 10, 7);
        widgets.MinHeight = 32;
        widgets.FontSize = 12;
        widgets.FontWeight = FontWeights.SemiBold;
        widgets.BorderThickness = new Thickness(1);
        widgets.SetResourceReference(Control.BorderBrushProperty, "HabitControlLine");
        widgets.SetResourceReference(Control.BackgroundProperty, "GeuttunBrushChromeControlFill");
        menu.Items.Add(widgets);
        return menu;
    }

    private MenuItem CreateWidgetActions(string label, Brush? foreground = null)
    {
        var widgets = new MenuItem { Header = label };
        if (foreground == null) widgets.SetResourceReference(Control.ForegroundProperty, SystemColors.MenuTextBrushKey);
        else widgets.Foreground = foreground;
        MenuItem MenuOption(string name)
        {
            var item = new MenuItem { Header = name };
            item.SetResourceReference(Control.ForegroundProperty, SystemColors.MenuTextBrushKey);
            return item;
        }
        void AddAction(string name, Action action)
        {
            var item = MenuOption(name);
            item.Click += (_, _) => action();
            widgets.Items.Add(item);
        }
        if (!catalog.Compact) AddAction("위젯 관리…", ShowManager);
        var collapse = MenuOption("열린 위젯 모두 접기");
        collapse.Click += (_, _) => ToggleGroupFold();
        widgets.Items.Add(collapse);
        widgets.Items.Add(new Separator());
        var entries = new List<(WidgetEntry Entry, MenuItem Item)>();
        foreach (var entry in AvailableWidgets())
        {
            var item = MenuOption(entry.Label);
            item.Tag = entry;
            item.Click += (_, _) => FindOrOpen(entry);
            widgets.Items.Add(item);
            entries.Add((entry, item));
        }
        widgets.Items.Add(new Separator());
        var startup = WidgetStartup.CreateMenuItem(applicationId != null);
        widgets.Items.Add(startup);
        if (applicationId != null) AddAction("바탕화면 바로가기 만들기", () => _ = CreateDesktopShortcut(showResult: true));
        widgets.Items.Add(new Separator());
        AddAction("그뚠뎃 종료", ExitApp);
        void RefreshActions()
        {
            (collapse.Header, collapse.IsEnabled) = GroupFoldAction();
            foreach (var (entry, item) in entries) item.Header = entry.OpenActionLabel(IsWidgetOpen(entry), IsWidgetHidden(entry));
        }
        RefreshActions();
        widgets.SubmenuOpened += async (_, _) =>
        {
            RefreshActions();
            await WidgetStartup.RefreshAsync(startup, applicationId != null);
        };
        return widgets;
    }

    private IEnumerable<Window> WidgetWindows() =>
        desktopWidgets.Values.Concat(memoWindows.Values).Concat(widget is { } habit ? [habit] : []);

    private static (string Label, string Detail)? WidgetLocation(ProPigWindow window)
    {
        var handle = new System.Windows.Interop.WindowInteropHelper(window).Handle;
        if (handle == 0 || window.WidgetBounds is not { IsEmpty: false } bounds) return null;
        var screen = System.Windows.Forms.Screen.FromHandle(handle);
        var label = "주 화면";
        if (!screen.Primary)
        {
            var secondary = System.Windows.Forms.Screen.AllScreens.Where(item => !item.Primary)
                .OrderBy(item => item.Bounds.Left).ThenBy(item => item.Bounds.Top).ThenBy(item => item.DeviceName).ToArray();
            var number = Array.FindIndex(secondary, item => item.DeviceName == screen.DeviceName) + 1;
            label = secondary.Length > 1 && number > 0 ? $"보조 모니터 {number}" : "보조 모니터";
            if (System.Windows.Forms.Screen.PrimaryScreen is { Bounds: var primary })
            {
                var x = screen.Bounds.Left + screen.Bounds.Width / 2d - (primary.Left + primary.Width / 2d);
                var y = screen.Bounds.Top + screen.Bounds.Height / 2d - (primary.Top + primary.Height / 2d);
                if (x != 0 || y != 0)
                    label += " · " + (Math.Abs(x / primary.Width) >= Math.Abs(y / primary.Height)
                        ? x < 0 ? "왼쪽" : "오른쪽" : y < 0 ? "위쪽" : "아래쪽");
            }
        }
        var dpi = VisualTreeHelper.GetDpi(window);
        return (label, $"{label} · 위치 {bounds.Left:0}, {bounds.Top:0} · 크기 {bounds.Width:0} × {bounds.Height:0} · 화면 배율 {dpi.DpiScaleX:P0}");
    }

    private (string Label, bool Enabled) GroupFoldAction() => foldedTogether.Count > 0
        ? ("이전 상태로 복원", true)
        : ("열린 위젯 모두 접기", trackedPlacements.Keys.Any(CanFoldTogether));

    private static bool CanFoldTogether(ProPigWindow window) =>
        window.IsVisible && !window.IsWidgetCollapsed && window.WindowState != WindowState.Minimized;

    private void ToggleGroupFold()
    {
        if (foldedTogether.Count > 0)
        {
            foreach (var window in foldedTogether.ToArray())
            {
                var minimized = window.WindowState == WindowState.Minimized;
                window.SetWidgetCollapsed(false);
                if (minimized) window.WindowState = WindowState.Minimized;
            }
            return;
        }
        foreach (var window in trackedPlacements.Keys.Where(CanFoldTogether).ToArray())
        {
            foldedTogether.Add(window);
            window.SetWidgetCollapsed(true);
        }
    }

    internal static Point InitialWidgetPosition(Rect work, Size size, IReadOnlyList<Rect> occupied)
    {
        const double gap = 12;
        var left = work.Left + gap;
        var top = work.Top + gap;
        var right = Math.Max(left, work.Right - size.Width - gap);
        var bottom = Math.Max(top, work.Bottom - size.Height - gap);
        Point[] corners = [new(right, top), new(left, top), new(right, bottom), new(left, bottom)];
        foreach (var corner in corners)
            if (!occupied.Any(bounds => bounds.IntersectsWith(new Rect(corner, size)))) return corner;

        return new Point(Math.Max(left, right - Math.Min(occupied.Count, 8) * 24),
            Math.Min(bottom, top + Math.Min(occupied.Count, 8) * 24));
    }

    private (WidgetMonitor? Monitor, Rect Work, Rect Bounds) ResolveWidgetPosition(
        ProPigWindow window, WidgetEntry entry, DesktopWidgetPlacement placement, bool detachedMemo = false)
    {
        var monitors = ProPigWindow.WidgetMonitors(identifyDisplays: placement.MonitorAnchor?.StableId != null);
        var saved = WidgetMonitor.Restore(placement, monitors);
        var preferredWindow = detachedMemo ? desktopWidgets.GetValueOrDefault(DesktopSurface.Memo) : main;
        var preferredMonitor = preferredWindow == null ? 0 : ProPigWindow.GetMonitor(preferredWindow);
        var monitor = saved?.Monitor ?? monitors.FirstOrDefault(screen => screen.Handle == preferredMonitor)
            ?? monitors.FirstOrDefault(screen => screen.Primary) ?? monitors.FirstOrDefault();
        var work = monitor?.Work ?? SystemParameters.WorkArea;
        var requested = new Size(RestoreDimension(placement.Width, window.Width, window.MinWidth, double.PositiveInfinity),
            RestoreDimension(placement.Height, window.Height, window.MinHeight, double.PositiveInfinity));
        var size = window.HasLauncherDock ? window.LauncherExpandedFor(work.Size) : WidgetPresentation.FitSize(entry, requested, work.Size);
        Point position;
        if (saved is { } restored) position = restored.Position;
        else if (detachedMemo)
        {
            var offset = (memoWindows.Count % 7) * 24;
            position = new Point(work.Left + (work.Width - size.Width) / 2 + offset, work.Top + (work.Height - size.Height) / 2 + offset);
        }
        else
        {
            var scale = monitor?.Scale ?? VisualTreeHelper.GetDpi(window).DpiScaleX;
            var occupied = WidgetWindows().Where(peer => peer != window && peer.IsVisible && peer.WindowState != WindowState.Minimized)
                .Select(ProPigWindow.WidgetScreenBounds).Where(bounds => !bounds.IsEmpty)
                .Select(bounds => new Rect(bounds.Left / scale, bounds.Top / scale, bounds.Width / scale, bounds.Height / scale)).ToArray();
            position = InitialWidgetPosition(work, size, occupied);
        }
        return (monitor, work, WidgetMonitor.Fit(work, new Rect(position, size)));
    }

    private void RestoreWidgetPosition(ProPigWindow window, WidgetEntry entry, DesktopWidgetPlacement placement, bool detachedMemo = false)
    {
        var (monitor, _, fitted) = ResolveWidgetPosition(window, entry, placement, detachedMemo);
        if (monitor != null) window.PlaceOnWidgetMonitor(monitor, fitted);
        else
        {
            window.Width = fitted.Width;
            window.Height = fitted.Height;
        }
    }

    private void ShowWidget(ProPigWindow window, WidgetEntry entry, bool restore, MemoWindowTarget? memo = null,
        Func<IMemoWindowEditor?>? memoEditor = null)
    {
        window.UseWidgetFrame();
        var uid = firebase.Uid;
        widgetLayer.Track(window);
        widgetHover.Track(window);
        var target = memo == null ? new WidgetSettingsTarget(entry) : new(WidgetEntry.DetachedMemo, uid, memo, window, memoEditor);
        var placementId = target.PlacementId;
        var noteRow = memo == null ? null : entry with { Id = placementId, Label = window.SurfaceName! };
        if (noteRow != null) managedNotes.Add(noteRow, target);
        var initial = savedLayout.Placement(placementId);
        var track = new TrackedPlacement(placementId, entry.Surface is DesktopSurface.GeuttunXL or DesktopSurface.QuickLauncher);
        if (initial.Left is double x && initial.Top is double y && initial.Width is > 0 && initial.Height is > 0 &&
            double.IsFinite(x) && double.IsFinite(y) && double.IsFinite(initial.Width.Value) && double.IsFinite(initial.Height.Value))
            track.Observed = new(new Rect(x, y, initial.Width.Value, initial.Height.Value), initial.MonitorAnchor, window.LauncherZoom);
        var stored = track.Observed;
        trackedPlacements.Add(window, track);
        void RememberOpen(bool open)
        {
            if (memo == null) changedActive[(entry, uid)] = open;
            else
                changedMemos[(uid, memo.Id)] = !open ? MemoWindowChange.Close :
                    memo.Creation ? MemoWindowChange.OpenNew : MemoWindowChange.OpenExisting;
        }
        void PlacementChanged(object? sender, EventArgs e)
        {
            if (!window.IsLoaded || window.WindowState != WindowState.Normal || exiting || !RememberBounds(window)) return;
            SchedulePlacementSave(TimeSpan.FromMilliseconds(450));
        }
        window.AddWidgetMenu(target.Entry, ShowManager, tab => ShowWidgetSettings(target, window, tab),
            () => SetWindowOptions(target, options => options with { AlwaysOnTop = !options.AlwaysOnTop }),
            () => SetWindowOptions(target, options => options with { LockPosition = !options.LockPosition }),
            size => ResizeWidget(target, size),
            () => WidgetWindows().Where(peer => peer != window && peer.IsVisible && peer.WindowState == WindowState.Normal),
            () =>
            {
                activeDeckPlacement?.UserTookOver(window);
                SummonMovedOrResized(window);
                RememberBounds(window, userMove: true);
                FlushPlacement();
            },
            change => SetWindowOptions(target, change));
        window.IsEditingLayout = editingLayout;
        window.ApplyPresentation(initial);
        ApplyWindowControlTheme(window, initial);
        window.IsVisibleChanged += (_, _) =>
        {
            if (window.IsVisible && groupHiddenWidgets.Remove(window)) RefreshWidgetVisibility();
            if (window.IsVisible) ResumeWaitingPlacement(window, track);
        };
        window.LocationChanged += PlacementChanged;
        window.DpiChanged += (_, e) => PlacementChanged(window, e);
        window.SizeChanged += (_, e) => { PlacementChanged(window, e); RefreshSettings(target); };
        window.StateChanged += (_, _) =>
        {
            manager.Refresh();
            if (window.WindowState != WindowState.Minimized) ResumeWaitingPlacement(window, track);
        };
        window.DeckWindowRestored += () => ResumeWaitingPlacement(window, track);
        window.Loaded += PlacementChanged;
        window.WidgetCollapseChanged += () =>
        {
            if (!window.IsWidgetCollapsed)
            {
                foldedTogether.Remove(window);
                activeDeckPlacement?.UserTookOver(window);
                if (RememberBounds(window)) SchedulePlacementSave(TimeSpan.FromMilliseconds(450));
            }
            manager.Refresh();
        };
        window.Closing += (_, _) => RememberBounds(window);
        window.ClosingAccepted += () =>
        {
            if (window.UnloadRequested && !exiting && !suspendingWidgets)
                WindowRequests.Dismiss(entry.Surface, choices.StartInManager);
        };
        window.Closed += (_, _) =>
        {
            trackedPlacements.Remove(window);
            groupHiddenWidgets.Remove(window);
            foldedTogether.Remove(window);
            if (noteRow != null) managedNotes.Remove(noteRow);
            RefreshLayoutControls();
            if (window.UnloadRequested && !exiting && !suspendingWidgets)
            {
                if (GeuttunDeckRoutes.IsDeck(entry.Surface)) pendingDecks.Remove(entry.Id);
                if (entry == WidgetEntry.QuickLauncher && pendingPanel == entry.Id) pendingPanel = null;
                RememberOpen(false);
                if (memo == null)
                    OfferReopen(uid, entry.Id, entry.Label, () => OpenManagedWidget(entry, activate: true));
            }
            FlushPlacement();
            RefreshSettings(target);
        };
        window.Show();
        RememberBounds(window);
        if (editingLayout) EnrollInEdit(window, track);
        RefreshLayoutControls();
        if (!restore) RememberOpen(true);
        if (lastClosedWidget is { } closed && closed.Account == uid && closed.Key == placementId)
            ForgetClosedWidget();
        if (!restore || track.Observed != stored) FlushPlacement();
        RefreshSettings(target);
    }

    private void SchedulePlacementSave(TimeSpan delay)
    {
        savePlacement.Stop();
        savePlacement.Interval = delay;
        savePlacement.Start();
    }

    private bool FlushPlacement()
    {
        savePlacement.Stop();
        if (changedBounds.Count == 0 && changedActive.Count == 0 && changedMemos.Count == 0 &&
            changedSizes.Count == 0 && changedScales.Count == 0 && changedParts.Count == 0 &&
            changedWindowOptions.Count == 0 && changeSystemView == null) return true;
        void Apply(DesktopLayout layout)
        {
            foreach (var (id, (bounds, monitor, zoom)) in changedBounds)
            {
                var placement = layout.Placement(id);
                placement.Left = bounds.Left;
                placement.Top = bounds.Top;
                placement.Width = bounds.Width;
                placement.Height = bounds.Height;
                placement.LauncherSizing = zoom is double z ? new(bounds.Width, bounds.Height, z) : null;
                placement.MonitorAnchor = monitor;
                placement.ControlAbsolute = null;
            }
            foreach (var ((entry, uid), open) in changedActive) entry.SetOpen(layout, uid, open);
            foreach (var ((uid, id), operation) in changedMemos) layout.ChangeMemo(uid, id, operation);
            foreach (var (id, (size, zoom)) in changedSizes)
            {
                var placement = layout.Placement(id);
                placement.Width = size.Width;
                placement.Height = size.Height;
                placement.LauncherSizing = zoom is double z ? new(size.Width, size.Height, z) : null;
                placement.ControlAbsolute = null;
            }
            foreach (var (id, percent) in changedScales) layout.Placement(id).ScalePercent = percent;
            foreach (var ((id, part), visible) in changedParts) layout.Placement(id).SetVisible(part, visible);
            foreach (var (id, options) in changedWindowOptions) layout.Placement(id).Window = options;
            if (changeSystemView is { } change) change(layout.Placement("system"));
        }
        try
        {
            savedLayout = layoutStore.ReadOrUpdate(Apply);
            changedBounds.Clear();
            changedActive.Clear();
            changedMemos.Clear();
            changedSizes.Clear();
            changedScales.Clear();
            changedParts.Clear();
            changedWindowOptions.Clear();
            changeSystemView = null;
            NotifyDeviceLayoutChanged();
            ScheduleWidgetTabRefresh();
            return true;
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or JsonException)
        {
            Apply(savedLayout);
            System.Diagnostics.Trace.TraceWarning("Could not save desktop widget layout: {0}", error.Message);
            if (!exiting && error is IOException) SchedulePlacementSave(TimeSpan.FromSeconds(4));
            return false;
        }
    }

    private Task PrepareToExit()
    {
        SaveAppearance(refreshUi: false);
        ForgetClosedWidget();
        FinishLayoutEdit(false);
        exiting = true;
        var widgetSaves = Task.WhenAll(StopAccountMemos(), StopAccountTodos());
        FlushPlacement();
        return widgetSaves;
    }

    private async void ExitApp()
    {
        if (exiting || !SaveMemoViews()) return;
        SetMemoTransition(true);
        try { await PrepareToExit().WaitAsync(TimeSpan.FromSeconds(3)); }
        catch (TimeoutException) { /* The durable queue resumes on the next launch. */ }
        Application.Current.Shutdown();
    }
}
