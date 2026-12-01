using System.ComponentModel;
using System.Diagnostics;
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
    private readonly WidgetLayoutStore layoutStore;
    private DesktopLayout savedLayout = new();
    private readonly Dictionary<string, (Rect Bounds, WidgetMonitorAnchor? Monitor)> changedBounds = new();
    private readonly Dictionary<(WidgetEntry Entry, string? Uid), bool> changedActive = new();
    private readonly Dictionary<(string Uid, string Id), MemoWindowChange> changedMemos = new();
    private readonly Dictionary<string, Size> changedSizes = new();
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
        ProPigWindow? DetachedWindow = null, Func<DesktopWorkspace?>? MemoEditor = null)
    {
        internal string PlacementId => Memo != null && Account != null ? Memo.PlacementId(Account) : Entry.Id;
    }

    private async Task StartAsync(bool startup)
    {
        try
        {
            choices = preferences.ReadOrUpdate(() => new());
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { }
        try { savedLayout = layoutStore.ReadOrUpdate(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            System.Diagnostics.Trace.TraceWarning("Could not read desktop widget layout: {0}", error.Message);
        }
        savePlacement.Tick += (_, _) => FlushPlacement();
        tray = new WidgetTray(ShowDashboard, ShowManager, () => AvailableWidgets().Concat(managedNotes.Keys), IsWidgetOpen, FindOrOpen,
            GroupFoldAction, ToggleGroupFold, ExitApp);
        if (!startup) ShowMain();
        var createShortcut = CreateDesktopShortcut(showResult: false, preserveMissing: choices.DesktopShortcutCreated);
        await Run(async () =>
        {
            try { await firebase.RestoreAsync(); }
            finally
            {
                SessionRestored = true;
                if (!exiting) RestoreWidgets();
            }
            if (!exiting) await Read();
        }, "연결을 확인하지 못했습니다.");
        if (exiting) return;
        refresh.Start();
        _ = pcWidgets.Refresh();
        await createShortcut;
    }

    private bool externalDockAction;

    internal async void ActivatePanel(string id)
    {
        if (id == "main") { ShowManager(); return; }
        if (!SessionRestored) { pendingPanel = id; ShowMain(); return; }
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
        if (id.Split('/') is [var press, var device, var revision, var slot] && press is "press" or "press-n4" && PcWidgetWindows.ValidKey(revision,slot,out var layout,out var key))
        {
            ShowMain();
            var surface = press == "press-n4" ? DesktopSurface.MiraBoxN4 : DesktopSurface.MiraBox;
            OpenDesktopWidget(surface, WidgetEntry.ForSurface(surface).Label);
            var owner = desktopWidgets.GetValueOrDefault(surface) ?? main;
            var message = pcWidgets.PressKey(owner, uid, layout, key, device, () => !exiting && owner.IsLoaded, PcMiraBoxModel.ForSurface(surface));
            MessageBox.Show(owner,message,"그뚠뎃 · MiraBox");
            return;
        }
        if (id.Split('/') is ["dock", var target] && PcWidgetActions.Names.TryGetValue(target,out var label))
        {
            if (externalDockAction) return;
            externalDockAction = true;
            try
            {
                ShowMain();
                if (MessageBox.Show(main,$"이 PC에서 ‘{label}’ 동작을 열까요?","그뚠뎃 · 바로가기", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes &&
                    !exiting && firebase.Uid == uid)
                {
                    var result = await pcWidgets.Execute(target, main, uid);
                    if (result != "Windows에 요청했습니다.") MessageBox.Show(main,result,"그뚠뎃 · 바로가기");
                }
            }
            finally { externalDockAction = false; }
            return;
        }
    }

    private static void OpenWebApp(string path)
    {
        try { Process.Start(new ProcessStartInfo(FirebaseHabits.WebOrigin + path) { UseShellExecute = true }); }
        catch (Win32Exception)
        {
            MessageBox.Show("기본 브라우저를 열지 못했습니다.", "그뚠뎃", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private void OpenDesktopWidget(DesktopSurface surface, string surfaceName, bool activate = true, bool restore = false,
        MemoWindowTarget? memo = null)
    {
        var market = surface == DesktopSurface.Market;
        if (market && !SessionRestored) { pendingPanel = "market"; return; }
        var uid = firebase.Uid;
        var guestClock = uid == null && surface is DesktopSurface.Clock or DesktopSurface.Calendar;
        var guestLocal = uid == null && LocalPcWidgetView.Supports(surface) && !guestClock;
        if (lifetime.IsCancellationRequested || (!market && !guestClock && !guestLocal && uid == null)) return;
        var existing = memo == null ? desktopWidgets.GetValueOrDefault(surface) : memoWindows.GetValueOrDefault(memo.Id);
        if (existing != null)
        {
            if (!activate) return;
            if (existing.WindowState == WindowState.Minimized) existing.WindowState = WindowState.Normal;
            existing.Activate();
            return;
        }

        var entry = memo == null ? WidgetEntry.ForSurface(surface) : WidgetEntry.DetachedMemo;
        var notePlacement = memo != null && uid != null ? memo.PlacementId(uid) : null;
        var placement = savedLayout.Placement(notePlacement ?? entry.Id);
        const int minWidth = 240, minHeight = 230;
        var initialSize = WidgetPresentation.DefaultSize(entry);
        var window = new ProPigWindow($"그뚠뎃 {surfaceName} 위젯", initialSize.Width, initialSize.Height, surfaceName);
        var memoLabel = memo == null ? null : $"메모 {++nextMemoNumber}";
        void NameMemo(string title)
        {
            var label = title.Length == 0 ? memoLabel : $"{memoLabel} · {title}";
            if (window.SurfaceName == label) return;
            window.SurfaceName = label;
            window.Title = $"{label} · 그뚠뎃 메모 위젯";
        }
        if (memo != null) NameMemo("");
        window.MinWidth = minWidth;
        window.MinHeight = minHeight;
        window.ShowActivated = activate;
        RestoreWidgetPosition(window, entry, placement, memo != null);

        if (market) window.AddWidgetAction("웹에서 보기", () => OpenWebApp("/propig/market"));
        else if (memo == null) window.AddWidgetAction("앱 열기", ShowDashboard);
        var body = new ContentControl
        {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch
        };
        window.Content = body;

        IDisposable? renderer = null;
        if (uid != null && !market && PcWidgetWindows.PanelId(surface) != null)
            window.AddDeviceSettings(PcMiraBoxModel.IsDeck(surface) ? "MiraBox 로컬 설정" : "이 PC 연결 설정", () =>
            {
                if (renderer is DesktopWorkspace workspace) workspace.OpenPcSettings();
            });
        var closingMemo = false;
        var hasAccountCopy = memo is { Creation: false };
        bool IsCurrentMemoWindow() => memo != null && !exiting && !suspendingWidgets && firebase.Uid == uid &&
            memoWindows.GetValueOrDefault(memo.Id) == window;
        bool IsCurrentMemo(DesktopWorkspace view) => renderer == view && IsCurrentMemoWindow();
        void FinishMemoClose(DesktopWorkspace view)
        {
            if (!IsCurrentMemo(view)) return;
            window.Closing -= CloseMemo;
            window.RequestClose();
        }
        async void CloseMemo(object? sender, CancelEventArgs args)
        {
            if (exiting || suspendingWidgets) return;
            args.Cancel = true;
            if (closingMemo || renderer is not DesktopWorkspace view || !IsCurrentMemo(view)) return;
            closingMemo = true;
            try
            {
                await Task.Yield();
                if (IsCurrentMemo(view) && await view.FlushMemoAsync()) FinishMemoClose(view);
            }
            finally { closingMemo = false; }
        }
        void AttachRenderer()
        {
            renderer?.Dispose();
            if (guestLocal)
            {
                var view = new LocalPcWidgetView(surface);
                view.SetConnectionStatus("이 PC의 화면입니다. 온라인 화면을 열려면 계정에 연결해 주세요.");
                renderer = view;
                body.Content = view;
                window.ApplyNativePresentation = view.ApplyPresentation;
            }
            else if ((market && uid == null) || guestClock)
            {
                var view = new PublicWidgetView(surface, surfaceName, firebase.DataDirectory, AttachRenderer, uid);
                renderer = view;
                body.Content = view;
                window.ApplyNativePresentation = view.ApplyNativePresentation;
            }
            else
            {
                var view = new DesktopWorkspace(firebase, uid!, surface, AttachRenderer, ReconnectWorkspace,
                    recordsChanged: NotifyHabitWrite, openWidget: OpenMenuWidget, pcWidgets: pcWidgets,
                    openMemo: OpenMemoWindow, memo: memo, createWorkspaceSession: createWidgetSession);
                if (memo != null)
                {
                    view.CloseMemoWithoutSaving += () => FinishMemoClose(view);
                    view.MemoStateChanged += () =>
                    {
                        if (!IsCurrentMemo(view)) return;
                        NameMemo(view.MemoState.Title);
                        if (!hasAccountCopy && view.MemoState.HasAccountCopy)
                        {
                            hasAccountCopy = true;
                            var key = (uid!, memo.Id);
                            changedMemos[key] = changedMemos.GetValueOrDefault(key, MemoWindowChange.ConfirmAccountCopy) == MemoWindowChange.OpenNew
                                ? MemoWindowChange.OpenExisting : MemoWindowChange.ConfirmAccountCopy;
                            FlushPlacement();
                        }
                        manager.Refresh();
                    };
                }
                renderer = view;
                body.Content = view;
                window.ApplyNativePresentation = view.ApplyNativePresentation;
            }
            window.ApplyNativePresentation?.Invoke(savedLayout.Placement(notePlacement ?? entry.Id));
        }

        if (memo != null) window.Closing += CloseMemo;
        window.Closed += (_, _) =>
        {
            if (memo != null && window.UnloadRequested && uid != null && IsCurrentMemoWindow())
            {
                var reopen = hasAccountCopy ? memo with { Creation = false } : memo;
                var warning = (renderer as DesktopWorkspace)?.MemoState.Warning;
                OfferReopen(uid, notePlacement!, window.SurfaceName!, () => OpenMemoWindow(reopen), warning);
            }
            body.Content = null;
            renderer?.Dispose();
            if (memo == null) desktopWidgets.Remove(surface);
            else memoWindows.Remove(memo.Id);
            manager.Refresh();
        };

        if (memo == null) desktopWidgets.Add(surface, window);
        else memoWindows.Add(memo.Id, window);
        AttachRenderer();
        ShowWidget(window, entry, restore, memo, memo == null ? null : () => renderer as DesktopWorkspace);
    }

    internal void OpenMemoWindow(MemoWindowTarget memo) => OpenDesktopWidget(DesktopSurface.Memo, "메모", memo: memo);

    private void CloseDesktopWidgets()
    {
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
        WidgetEntry.All.Where(entry => SessionRestored && entry.CanOpen(firebase.Uid));

    private Window? WidgetWindow(WidgetEntry entry) =>
        entry.IsMemoInstance ? managedNotes.GetValueOrDefault(entry)?.DetachedWindow :
        entry.Surface is DesktopSurface surface ? desktopWidgets.GetValueOrDefault(surface) : widget;

    private WidgetSettingsTarget ManagerTarget(WidgetEntry entry) =>
        managedNotes.GetValueOrDefault(entry) ?? new WidgetSettingsTarget(entry);

    private DesktopWorkspace? ManagedMemoEditor(WidgetEntry entry) =>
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
        !exiting && !target.Entry.IsMemoInstance && target.Entry.CanOpen(firebase.Uid) &&
        (target.Memo == null || target.Account == firebase.Uid && WidgetWindow(target) == target.DetachedWindow);

    private bool IsWidgetOpen(WidgetEntry entry) => WidgetWindow(entry) != null;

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
        if (exiting || !SessionRestored || !entry.CanOpen(firebase.Uid)) return;
        // The sign-in flow reopens public windows; guest-only local selections belong to the guest layout.
        if (!restore && !activate && entry.Surface is DesktopSurface.System or DesktopSurface.Dock or DesktopSurface.MiraBox or DesktopSurface.MiraBoxN4) return;
        if (entry.Surface is DesktopSurface surface) OpenDesktopWidget(surface, entry.Label, activate, restore);
        else OpenHabitWidget(activate, restore);
    }

    private void CloseManagedWidget(WidgetEntry entry)
    {
        if (WidgetWindow(entry) is ProPigWindow open) open.RequestClose();
    }

    private void RestoreWidgets()
    {
        foreach (var entry in WidgetEntry.ToRestore(savedLayout, firebase.Uid).ToArray())
            OpenManagedWidget(entry, restore: true);
        foreach (var memo in savedLayout.MemosToRestore(firebase.Uid).ToArray())
            OpenDesktopWidget(DesktopSurface.Memo, "메모", activate: false, restore: true, memo: memo);
        manager.Refresh();
        if (pendingPanel is string id) ActivatePanel(id);
    }

    private void SuspendAccountWidgets()
    {
        foldedTogether.Clear();
        manager.ShowHome();
        ForgetClosedWidget();
        FinishLayoutEdit(false);
        settings?.Window.Close();
        widget?.Close();
        CloseDesktopWidgets();
    }

    private void ShowManager()
    {
        manager.ShowHome();
        NavigateMain(dashboard: false);
    }

    private void ShowDashboard() => NavigateMain(dashboard: true);

    private void NavigateMain(bool dashboard)
    {
        if (exiting) return;
        configureWidget = false;
        showDashboard = dashboard && firebase.Uid != null;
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
        var placementId = target.PlacementId;
        if (settingsTarget != target)
        {
            settings?.Window.Close();
            void Apply()
            {
                FlushPlacement();
                WidgetWindow(target)?.ApplyPresentation(savedLayout.Placement(placementId));
                if (entry == WidgetEntry.Habit && widget != null) PaintWindow(compact: true);
                RefreshSettings(target);
            }
            void SelectSystemView(string label)
            {
                if (!CanConfigure(target)) return;
                changeSystemView += placement => WidgetPresentation.ApplySystemView(placement, label);
                Apply();
            }
            settings = new WidgetSettings(entry, size => ResizeWidget(target, size),
                percent => { if (CanConfigure(target)) { changedScales[placementId] = percent; Apply(); } },
                (part, visible) =>
                {
                    if (!CanConfigure(target)) return;
                    if (entry.Id == "system" && part != WidgetPresentation.Toolbar)
                        changeSystemView += placement => WidgetPresentation.SetCustomSystemPart(placement, part, visible);
                    else changedParts[(placementId, part)] = visible;
                    Apply();
                },
                entry.Id == "system" ? SelectSystemView : null,
                () =>
                {
                    if (!CanConfigure(target)) return;
                    changedScales[placementId] = 100;
                    if (entry.Id == "system")
                        changeSystemView += placement => WidgetPresentation.ApplySystemView(placement, WidgetPresentation.FullSystemView);
                    else
                        foreach (var part in WidgetPresentation.Parts(entry.Id)) changedParts[(placementId, part.Key)] = true;
                    Apply();
                }, change => SetWindowOptions(target, change), () =>
                {
                    if (!CanConfigure(target)) return;
                    if (target.Memo == null) OpenManagedWidget(entry, activate: true);
                    else OpenDesktopWidget(DesktopSurface.Memo, "메모", activate: true, memo: target.Memo);
                }, entry == WidgetEntry.Habit ? ChooseHabits : null);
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
        if (settingsTarget != target || settings == null) return;
        var placement = savedLayout.Placement(target.PlacementId);
        var size = WidgetPresentation.DefaultSize(target.Entry);
        if (placement is { Width: double w, Height: double h } && w > 0 && h > 0 && double.IsFinite(w) && double.IsFinite(h))
            size = new Size(w, h);
        var open = WidgetWindow(target);
        if (open is { IsLoaded: true } && !open.WidgetBounds.IsEmpty) size = open.WidgetBounds.Size;
        settings.Refresh(placement, size, open != null, editingLayout);
    }

    private void ChooseHabits()
    {
        configureWidget = true;
        ShowMain();
        PaintMain();
    }

    private void ResizeWidget(WidgetSettingsTarget target, Size requested)
    {
        if (!CanConfigure(target)) return;
        var placement = savedLayout.Placement(target.PlacementId);
        if (placement.Window.LockPosition) return;
        var window = WidgetWindow(target);
        if (editingLayout && window == null) return;
        var work = window?.MonitorWorkArea() ?? WidgetMonitor.Restore(placement, ProPigWindow.WidgetMonitors())?.Monitor.Work
            ?? SystemParameters.WorkArea;
        var size = WidgetPresentation.FitSize(target.Entry, requested, work.Size);
        if (window != null)
        {
            window.SetWidgetSize(size, work);
            RememberBounds(window);
        }
        else changedSizes[target.PlacementId] = size;
        FlushPlacement();
        RefreshSettings(target);
    }

    private Menu CreateWidgetsMenu()
    {
        var menu = new Menu { Background = Brushes.Transparent };
        var widgets = new MenuItem { Header = "위젯", Foreground = Brushes.White };
        menu.Items.Add(widgets);
        void AddAction(string name, Action action)
        {
            var item = new MenuItem { Header = name, Foreground = SystemColors.MenuTextBrush };
            item.Click += (_, _) => action();
            widgets.Items.Add(item);
        }
        AddAction("위젯 관리…", ShowManager);
        var collapse = new MenuItem { Foreground = SystemColors.MenuTextBrush };
        collapse.Click += (_, _) => ToggleGroupFold();
        widgets.Items.Add(collapse);
        widgets.Items.Add(new Separator());
        var entries = new List<(WidgetEntry Entry, MenuItem Item)>();
        foreach (var entry in AvailableWidgets())
        {
            var item = new MenuItem { Tag = entry, Foreground = SystemColors.MenuTextBrush };
            item.Click += (_, _) => FindOrOpen(entry);
            widgets.Items.Add(item);
            entries.Add((entry, item));
        }
        widgets.Items.Add(new Separator());
        if (firebase.Uid != null && !configureWidget)
            AddAction("습관 위젯 설정", ChooseHabits);
        var startup = WidgetStartup.CreateMenuItem(applicationId != null);
        widgets.Items.Add(startup);
        if (applicationId != null) AddAction("바탕화면 바로가기 만들기", () => _ = CreateDesktopShortcut(showResult: true));
        widgets.Items.Add(new Separator());
        AddAction("그뚠뎃 종료", ExitApp);
        void RefreshActions()
        {
            (collapse.Header, collapse.IsEnabled) = GroupFoldAction();
            foreach (var (entry, item) in entries) item.Header = entry.OpenActionLabel(IsWidgetOpen(entry));
        }
        RefreshActions();
        widgets.SubmenuOpened += async (_, _) =>
        {
            RefreshActions();
            await WidgetStartup.RefreshAsync(startup, applicationId != null);
        };
        return menu;
    }

    private IEnumerable<Window> WidgetWindows() =>
        desktopWidgets.Values.Concat(memoWindows.Values).Concat(widget is { } habit ? [habit] : []);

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

    private void RestoreWidgetPosition(ProPigWindow window, WidgetEntry entry, DesktopWidgetPlacement placement, bool detachedMemo = false)
    {
        var monitors = ProPigWindow.WidgetMonitors();
        var saved = WidgetMonitor.Restore(placement, monitors);
        var preferredWindow = detachedMemo ? desktopWidgets.GetValueOrDefault(DesktopSurface.Memo) : main;
        var preferredMonitor = preferredWindow == null ? 0 : ProPigWindow.GetMonitor(preferredWindow);
        var monitor = saved?.Monitor ?? monitors.FirstOrDefault(screen => screen.Handle == preferredMonitor)
            ?? monitors.FirstOrDefault(screen => screen.Primary) ?? monitors.FirstOrDefault();
        var work = monitor?.Work ?? SystemParameters.WorkArea;
        var requested = new Size(RestoreDimension(placement.Width, window.Width, window.MinWidth, double.PositiveInfinity),
            RestoreDimension(placement.Height, window.Height, window.MinHeight, double.PositiveInfinity));
        var size = WidgetPresentation.FitSize(entry, requested, work.Size);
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
            var occupied = WidgetWindows().Where(peer => peer.IsVisible && peer.WindowState != WindowState.Minimized)
                .Select(ProPigWindow.WidgetScreenBounds).Where(bounds => !bounds.IsEmpty)
                .Select(bounds => new Rect(bounds.Left / scale, bounds.Top / scale, bounds.Width / scale, bounds.Height / scale)).ToArray();
            position = InitialWidgetPosition(work, size, occupied);
        }
        var fitted = WidgetMonitor.Fit(work, new Rect(position, size));
        if (monitor != null) window.PlaceOnWidgetMonitor(monitor, fitted);
        else
        {
            window.Width = size.Width;
            window.Height = size.Height;
        }
    }

    private void ShowWidget(ProPigWindow window, WidgetEntry entry, bool restore, MemoWindowTarget? memo = null,
        Func<DesktopWorkspace?>? memoEditor = null)
    {
        window.UseWidgetFrame();
        var uid = firebase.Uid;
        widgetLayer.Track(window);
        var target = memo == null ? new WidgetSettingsTarget(entry) : new(WidgetEntry.DetachedMemo, uid, memo, window, memoEditor);
        var placementId = target.PlacementId;
        var noteRow = memo == null ? null : entry with { Id = placementId, Label = window.SurfaceName! };
        if (noteRow != null) managedNotes.Add(noteRow, target);
        var initial = savedLayout.Placement(placementId);
        var track = new TrackedPlacement(placementId);
        if (initial.Left is double x && initial.Top is double y && initial.Width is > 0 && initial.Height is > 0 &&
            double.IsFinite(x) && double.IsFinite(y) && double.IsFinite(initial.Width.Value) && double.IsFinite(initial.Height.Value))
            track.Observed = new(new Rect(x, y, initial.Width.Value, initial.Height.Value), initial.MonitorAnchor);
        var stored = track.Observed;
        trackedPlacements.Add(window, track);
        void RememberOpen(bool open)
        {
            if (memo == null) changedActive[(entry, uid)] = open;
            else if (uid != null)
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
            () => { RememberBounds(window); FlushPlacement(); });
        window.ApplyPresentation(initial);
        window.LocationChanged += PlacementChanged;
        window.DpiChanged += (_, e) => PlacementChanged(window, e);
        window.SizeChanged += (_, e) => { PlacementChanged(window, e); RefreshSettings(target); };
        window.StateChanged += (_, _) => manager.Refresh();
        window.Loaded += PlacementChanged;
        window.WidgetCollapseChanged += () =>
        {
            if (!window.IsWidgetCollapsed) foldedTogether.Remove(window);
            manager.Refresh();
        };
        window.Closing += (_, _) => RememberBounds(window);
        window.Closed += (_, _) =>
        {
            trackedPlacements.Remove(window);
            foldedTogether.Remove(window);
            if (noteRow != null) managedNotes.Remove(noteRow);
            manager.Refresh();
            RefreshLayoutControls();
            if (window.UnloadRequested && !exiting && !suspendingWidgets)
            {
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
        manager.Refresh();
        RefreshSettings(target);
    }

    private void SchedulePlacementSave(TimeSpan delay)
    {
        savePlacement.Stop();
        savePlacement.Interval = delay;
        savePlacement.Start();
    }

    private void FlushPlacement()
    {
        savePlacement.Stop();
        if (changedBounds.Count == 0 && changedActive.Count == 0 && changedMemos.Count == 0 &&
            changedSizes.Count == 0 && changedScales.Count == 0 && changedParts.Count == 0 &&
            changedWindowOptions.Count == 0 && changeSystemView == null) return;
        void Apply(DesktopLayout layout)
        {
            foreach (var (id, (bounds, monitor)) in changedBounds)
            {
                var placement = layout.Placement(id);
                placement.Left = bounds.Left;
                placement.Top = bounds.Top;
                placement.Width = bounds.Width;
                placement.Height = bounds.Height;
                placement.MonitorAnchor = monitor;
            }
            foreach (var ((entry, uid), open) in changedActive) entry.SetOpen(layout, uid, open);
            foreach (var ((uid, id), operation) in changedMemos) layout.ChangeMemo(uid, id, operation);
            foreach (var (id, size) in changedSizes)
            {
                layout.Placement(id).Width = size.Width;
                layout.Placement(id).Height = size.Height;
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
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            Apply(savedLayout);
            System.Diagnostics.Trace.TraceWarning("Could not save desktop widget layout: {0}", error.Message);
            if (!exiting && error is IOException) SchedulePlacementSave(TimeSpan.FromSeconds(4));
        }
    }

    private void PrepareToExit()
    {
        ForgetClosedWidget();
        FinishLayoutEdit(false);
        exiting = true;
        FlushPlacement();
    }

    private void ExitApp()
    {
        PrepareToExit();
        Application.Current.Shutdown();
    }
}
