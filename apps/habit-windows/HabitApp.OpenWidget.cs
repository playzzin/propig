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
    private GuestMemoStore? guestMemoStore;
    private AccountMemoSync? accountMemoSync;
    private AccountTodoSync? accountTodoSync;
    private readonly Func<string, Action, MemoFirestore> openMemoFirestore;
    private readonly Func<string, Action, TodoFirestore> openTodoFirestore;
    private readonly Action<string>? copyMemoText;
    private bool memoTransition;

    private AccountMemoSync AccountMemos(string uid)
    {
        if (accountMemoSync is { } current && current.Store.Uid == uid) return current;
        _ = StopAccountMemos();
        return accountMemoSync = new(new(firebase.DataDirectory, uid, () => firebase.ResetGeneration(uid)),
            firebase.MemoSessionGuard(uid), openMemoFirestore);
    }

    private Task StopAccountMemos()
    {
        var account = accountMemoSync;
        accountMemoSync = null;
        return account?.StopAsync() ?? Task.CompletedTask;
    }

    private AccountTodoSync AccountTodos(string uid)
    {
        if (accountTodoSync is { } current && current.Store.Uid == uid) return current;
        _ = StopAccountTodos();
        return accountTodoSync = new(firebase.DataDirectory, uid, firebase.MemoSessionGuard(uid), openTodoFirestore,
            () => firebase.ResetGeneration(uid));
    }

    private Task StopAccountTodos()
    {
        var account = accountTodoSync;
        accountTodoSync = null;
        return account?.StopAsync() ?? Task.CompletedTask;
    }

    private IEnumerable<NativeMemo> MemoViews() => desktopWidgets.Values.Concat(memoWindows.Values)
        .Select(window => (window.Content as ContentControl)?.Content).OfType<NativeMemo>();

    internal bool SaveMemoViews(bool reveal = true)
    {
        NativeMemo? blocked = null;
        foreach (var view in MemoViews())
        {
            if (!view.SaveBeforeTransition()) blocked ??= view;
        }
        if (blocked == null)
        {
            if (desktopWidgets.GetValueOrDefault(DesktopSurface.TodoPlanner) is ProPigWindow todoWindow &&
                todoWindow.Content is ContentControl { Content: NativeTodo todo } && !todo.SaveBeforeClose())
            {
                if (reveal) todoWindow.RevealWidget();
                return false;
            }
            return true;
        }
        if (reveal)
        {
            if (!blocked.InputInProgress && Window.GetWindow(blocked) is ProPigWindow window) window.RevealWidget();
            blocked.OpenMemoRecovery();
        }
        return false;
    }

    private void SetMemoTransition(bool active)
    {
        memoTransition = active;
        foreach (var view in MemoViews()) view.IsEnabled = !active;
        if (desktopWidgets.GetValueOrDefault(DesktopSurface.TodoPlanner)?.Content is ContentControl { Content: NativeTodo todo })
            todo.IsEnabled = !active;
    }

    private void OpenDesktopWidget(DesktopSurface surface, string surfaceName, bool activate = true, bool restore = false,
        MemoWindowTarget? memo = null)
    {
        var market = surface == DesktopSurface.Market;
        var uid = firebase.Uid;
        var entry = memo == null ? WidgetEntry.ForSurface(surface) : WidgetEntry.DetachedMemo;
        if (lifetime.IsCancellationRequested || ActiveCleanupPending() || !catalog.CanOpen(entry, uid)) return;
        var existing = memo == null ? desktopWidgets.GetValueOrDefault(surface) : memoWindows.GetValueOrDefault(memo.Id);
        if (existing != null)
        {
            if (!activate) return;
            if (!existing.IsVisible) existing.Show();
            if (existing.WindowState == WindowState.Minimized) existing.WindowState = WindowState.Normal;
            if (surface == DesktopSurface.QuickLauncher && existing is ProPigWindow launcherWindow)
                launcherWindow.SetWidgetCollapsed(false);
            existing.Activate();
            return;
        }

        var notePlacement = memo?.PlacementId(uid);
        var placement = savedLayout.Placement(notePlacement ?? entry.Id);
        // Small saved workspaces open directly into the existing account-local editor.
        // An explicit choice survives resizing; the full calendar and memo workspace remain available.
        var localRecords = entry.OpensCompactRecords(placement, uid);
        const int minWidth = 240, minHeight = 230;
        var initialSize = WidgetPresentation.DefaultSize(entry);
        var windowName = entry.WindowName == entry.Label ? surfaceName : entry.WindowName;
        var window = new ProPigWindow($"그뚠뎃 {windowName} 위젯", initialSize.Width, initialSize.Height, surfaceName);
        var memoLabel = memo == null ? null : $"메모 {++nextMemoNumber}";
        void NameMemo(string title)
        {
            var label = title.Length == 0 ? memoLabel : $"{memoLabel} · {title}";
            if (window.SurfaceName == label) return;
            window.SurfaceName = label;
            window.Title = $"{label} · 그뚠뎃 메모 위젯";
        }
        if (memo != null) NameMemo("");
        if (surface == DesktopSurface.QuickLauncher) window.Title = "그뚠 런처 · 그뚠뎃";
        window.MinWidth = minWidth;
        window.MinHeight = minHeight;
        QuickLauncherStore? currentLauncher = null;
        if (surface == DesktopSurface.QuickLauncher)
        {
            currentLauncher = new QuickLauncherStore(firebase.DataDirectory, uid);
            var pet = QuickLauncherSkins.DefaultMascot;
            LauncherState? profile = null;
            try { pet = currentLauncher.ReadAppearance().Mascot; profile = currentLauncher.Read(); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or JsonException) { }
            window.UseLauncherDock(profile?.ProfileMascot ?? pet, profile?.Layout ?? "vertical", profile?.ButtonCount ?? 4,
                profile != null && profile.Profiles.Count > 1, profile != null && QuickLauncherArrangement.HasOverflow(profile));
            // The original profile's placement file can predate its first v2 group edit.
            window.RestoreLauncherZoom(placement.Width, placement.ScalePercent, profile?.ActiveProfileId == QuickLauncherStore.DefaultProfileId,
                placement.Height, profile?.Groups.Count ?? 0);
        }
        window.ShowActivated = activate;
        RestoreWidgetPosition(window, entry, placement, memo != null);

        if (!market && memo == null && catalog.HasRecords) window.AddWidgetAction("앱 열기", ShowDashboard, "\uE80F");
        else if (surface == DesktopSurface.QuickLauncher)
            window.AddWidgetAction("그뚠뎃 열기", () => ActivatePanel("geuttun-xl"), "\uE80F");
        var body = new ContentControl
        {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch
        };
        window.Content = body;

        IDisposable? renderer = null;
        if (market) window.AddWidgetAction("현재 시세 새로고침", () => (renderer as MarketWidget)?.Refresh());
        if (GeuttunDeckRoutes.IsDeck(surface))
        {
            window.AddWidgetAction("키 편집", () => (body.Content as GeuttunDeckView)?.OpenEditor(), "\uE70F");
            window.AddWidgetAction("그뚠 런처 열기", () => OpenMenuWidget(WidgetEntry.QuickLauncher), "\uE8FD");
        }
        else if (uid != null && !market && PcWidgetWindows.PanelId(surface) != null)
            window.AddDeviceSettings("이 PC 연결 설정", () =>
            {
                if (renderer is NativePcWidget native) native.View.OpenSettings();
                else if (renderer is NativeUsage usage) usage.OpenSettings();
                else if (renderer is DesktopWorkspace workspace) workspace.OpenPcSettings();
            });
        var closingMemo = false;
        var hasAccountCopy = memo is { Creation: false };
        bool IsCurrentMemoWindow() => memo != null && !exiting && !suspendingWidgets && firebase.Uid == uid &&
            memoWindows.GetValueOrDefault(memo.Id) == window;
        bool IsCurrentMemo(IMemoWindowEditor view) => ReferenceEquals(renderer, view) && IsCurrentMemoWindow();
        void FinishMemoClose(IMemoWindowEditor view)
        {
            if (!IsCurrentMemo(view)) return;
            window.Closing -= CloseMemo;
            window.RequestClose();
        }
        async void CloseMemo(object? sender, CancelEventArgs args)
        {
            if (exiting || suspendingWidgets) return;
            args.Cancel = true;
            if (closingMemo || renderer is not IMemoWindowEditor view || !IsCurrentMemo(view)) return;
            closingMemo = true;
            try
            {
                await Task.Yield();
                if (IsCurrentMemo(view) && await view.FlushMemoAsync()) FinishMemoClose(view);
            }
            finally { closingMemo = false; }
        }
        void TrackMemo(IMemoWindowEditor view)
        {
            if (memo == null) return;
            view.CloseMemoWithoutSaving += () => FinishMemoClose(view);
            view.MemoStateChanged += () =>
            {
                if (!IsCurrentMemo(view)) return;
                NameMemo(view.MemoState.Title);
                if (!hasAccountCopy && view.MemoState.HasAccountCopy)
                {
                    hasAccountCopy = true;
                    var key = (uid, memo.Id);
                    changedMemos[key] = changedMemos.GetValueOrDefault(key, MemoWindowChange.ConfirmAccountCopy) == MemoWindowChange.OpenNew
                        ? MemoWindowChange.OpenExisting : MemoWindowChange.ConfirmAccountCopy;
                    FlushPlacement();
                }
                manager.Refresh();
            };
        }
        void ResumeInitialDeck()
        {
            if (!exiting && !ActiveCleanupPending() && firebase.Uid == uid && desktopWidgets.GetValueOrDefault(surface) == window)
                AttachRenderer();
        }
        void ChangeRecordView(bool compact, bool remember)
        {
            if (localRecords == compact || memoTransition || exiting || uid != firebase.Uid ||
                desktopWidgets.GetValueOrDefault(surface) != window) return;
            if (renderer is NativeMemo list && !list.SaveBeforeTransition() ||
                renderer is NativeTodo todo && !todo.SaveBeforeClose()) return;
            localRecords = compact;
            if (remember && uid != null) SetWindowOptions(new(entry), options => options with { CompactRecords = compact });
            AttachRenderer();
        }
        void ShowLocalRecords() => ChangeRecordView(true, false);
        void ShowConnectedRecords() => ChangeRecordView(false, true);

        if (entry.HasOfflineRecords && uid != null)
            window.RecordViewSwitch = (() => localRecords, () => ChangeRecordView(!localRecords, true));

        void AttachRenderer()
        {
            renderer?.Dispose();
            window.ApplyNativePresentation = null;
            if (GeuttunDeckRoutes.IsDeck(surface))
            {
                if (!SessionRestored)
                {
                    var status = Text("계정을 확인하고 있습니다. 확인이 끝나면 그뚠뎃 키가 표시됩니다.", 15);
                    status.HorizontalAlignment = HorizontalAlignment.Center;
                    status.VerticalAlignment = VerticalAlignment.Center;
                    status.Margin = new Thickness(18);
                    AutomationProperties.SetAutomationId(status, "GeuttunXLStartupStatus");
                    AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
                    body.Content = status;
                    initialDeckSessionReady -= ResumeInitialDeck;
                    initialDeckSessionReady += ResumeInitialDeck;
                    return;
                }
                const GeuttunDeckKind kind = GeuttunDeckKind.XL;
                bool Current() => !exiting && !suspendingWidgets && SessionRestored && !ActiveCleanupPending() &&
                    firebase.Uid == uid && window.IsVisible && !window.IsWidgetCollapsed && desktopWidgets.GetValueOrDefault(surface) == window;
                var deck = CreateIndependentDeck(window, firebase.DataDirectory, uid, kind, Current);
                ConnectDeckEdge(window, deck, uid);
                // Flush the active field before the user closes the XL.
                window.Closing += (_, e) =>
                {
                    if (!e.Cancel && window.UnloadRequested && !deck.FlushInspectorEdit()) e.Cancel = true;
                };
                body.Content = deck;
                window.ApplyNativePresentation = deck.ApplyPresentation;
            }
            else if (surface == DesktopSurface.QuickLauncher)
            {
                bool SameWindow() => !exiting && !suspendingWidgets && SessionRestored && !ActiveCleanupPending() &&
                    firebase.Uid == uid && window.IsVisible &&
                    desktopWidgets.GetValueOrDefault(surface) == window;
                bool Current() => SameWindow() && !window.IsWidgetCollapsed;
                var launcherStore = currentLauncher!;
                var native = new QuickLauncherView(launcherStore, Current);
                searchLauncher=native;
                window.Closed+=(_,_)=> { if(searchLauncher==native) searchLauncher=null; };
                renderer = native;
                body.Content = native;
                native.ConfigureDock(folded => { if (SameWindow()) window.SetWidgetCollapsed(folded); },
                    () => { if (SameWindow()) window.DragWidgetFromHandle(); },
                    () => { if (Current()) ProPigWindow.WidgetSettingsCommand.Execute(WidgetSettingsTab.Behavior, window); },
                    () => { if (SameWindow()) window.RequestClose(); },
                    () => { if (SameWindow()) window.CenterLauncher(); }, _ => { }, extent: window.SetLauncherExtent);
                void FoldStateChanged()
                {
                    native.SetDockFolded(window.IsWidgetCollapsed);
                    if (!SameWindow()) return;
                    try { launcherStore.SaveFolded(window.IsWidgetCollapsed); }
                    catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
                    { AutomationProperties.SetItemStatus(window, "접힘 상태를 이 PC에 저장하지 못했습니다."); }
                }
                window.WidgetCollapseChanged += FoldStateChanged;
                if (restore)
                {
                    window.Loaded += (_, _) =>
                    {
                        if (!SameWindow()) return;
                        try
                        {
                            var saved = launcherStore.ReadAppearance();
                            native.SetDockAppearance(saved);
                            if (saved.Folded) window.SetWidgetCollapsed(true);
                        }
                        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
                        { AutomationProperties.SetItemStatus(window, "저장한 접힘 상태를 읽지 못해 펼쳐서 열었습니다."); }
                    };
                }
                window.ApplyNativePresentation = current =>
                {
                    native.ApplyPresentation(current);
                    window.SetLauncherScale(current.ScalePercent);
                };
            }
            else if (LocalPcWidgetView.Supports(surface))
            {
                var native = new NativePcWidget(window, firebase, uid, surface, pcWidgets, sessionReady: () => SessionRestored);
                renderer = native;
                body.Content = native.View;
                if (native.View.Weather is { } forecast)
                {
                    forecast.ForecastCityChanged += ScheduleWidgetTabRefresh;
                    native.View.SaveCalendarExpanded = expanded =>
                    {
                        if (firebase.Uid != uid || !ReferenceEquals(renderer, native) || WidgetWindow(entry) != window) return false;
                        var target = new WidgetSettingsTarget(entry);
                        var preset = WidgetPresentation.ClockDisclosureSize(new Size(window.ActualWidth, window.ActualHeight), expanded);
                        try
                        {
                            if (!ChangeWidgetPlacement(target, item => item.CalendarExpanded = expanded)) return false;
                        }
                        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
                        {
                            AutomationProperties.SetItemStatus(window, "달력 표시 상태를 이 PC에 저장하지 못했습니다.");
                            return false;
                        }
                        if (preset is { } size && !editingLayout) ResizeWidget(target, size);
                        return true;
                    };
                }
                window.ApplyNativePresentation = native.View.ApplyPresentation;
            }
            else if (surface == DesktopSurface.Usage && uid != null)
            {
                var native = new NativeUsage(window, pcWidgets, uid, firebase.MemoSessionGuard(uid), () => SessionRestored);
                renderer = native;
                body.Content = native;
                window.ApplyNativePresentation = native.ApplyPresentation;
            }
            else if (surface == DesktopSurface.TodoPlanner && localRecords)
            {
                var account = uid == null ? null : AccountTodos(uid);
                var store = account?.Store ?? new TodoStore(firebase.DataDirectory, null);
                var native = new NativeTodo(window, firebase.DataDirectory, store, account,
                    account == null ? null : ShowConnectedRecords,
                    account == null ? null : ReconnectWorkspace) { IsEnabled = !memoTransition };
                renderer = native;
                body.Content = native;
                window.ApplyNativePresentation = native.ApplyPresentation;
            }
            else if (memo != null || surface == DesktopSurface.MemoWorkspace && localRecords)
            {
                var account = uid == null ? null : AccountMemos(uid);
                var store = (LocalMemoStore?)account?.Store ?? (guestMemoStore ??= new GuestMemoStore(firebase.DataDirectory));
                var native = new NativeMemo(window, firebase.DataDirectory, store, memo, OpenMemoWindow,
                    () => OpenMenuWidget(WidgetEntry.ForSurface(DesktopSurface.MemoWorkspace)), copyMemoText, account,
                    memo == null && account != null ? ShowConnectedRecords : null,
                    account == null ? null : ReconnectWorkspace) { IsEnabled = !memoTransition };
                renderer = native;
                TrackMemo(native);
                body.Content = native;
                window.ApplyNativePresentation = native.ApplyPresentation;
            }
            else if (surface == DesktopSurface.Calculator)
            {
                var calculator = new CalculatorWidget(
                    () => !exiting && !suspendingWidgets && !ActiveCleanupPending() && firebase.Uid == uid,
                    uid == null ? null : retry => new DesktopWorkspace(firebase, uid, surface, retry, ReconnectWorkspace,
                        openWidget: OpenMenuWidget, createWorkspaceSession: createWidgetSession));
                renderer = calculator;
                body.Content = calculator;
                window.ApplyNativePresentation = calculator.ApplyPresentation;
            }
            else if (market)
            {
                var native = new MarketWidget(firebase.DataDirectory,
                    () => new NativeMarket(window, firebase, uid, createWidgetSession, ReconnectWorkspace));
                renderer = native;
                body.Content = native;
                window.ApplyNativePresentation = native.ApplyPresentation;
            }
            else
            {
                var view = new DesktopWorkspace(firebase, uid, surface, AttachRenderer, ReconnectWorkspace,
                    recordsChanged: NotifyHabitWrite, openWidget: OpenMenuWidget, pcWidgets: pcWidgets,
                    openMemo: OpenMemoWindow, memo: memo, createWorkspaceSession: createWidgetSession,
                    showOfflineRecords: entry.HasOfflineRecords ? ShowLocalRecords : null);
                renderer = view;
                TrackMemo(view);
                body.Content = view;
            }
            window.ApplyNativePresentation?.Invoke(savedLayout.Placement(notePlacement ?? entry.Id));
        }

        if (memo != null) window.Closing += CloseMemo;
        if (surface == DesktopSurface.TodoPlanner) window.Closing += (_, args) =>
        {
            if (!exiting && !suspendingWidgets && renderer is NativeTodo todo && !todo.SaveBeforeClose()) args.Cancel = true;
        };
        window.Closed += (_, _) =>
        {
            if (GeuttunDeckRoutes.IsDeck(surface))
            {
                initialDeckSessionReady -= ResumeInitialDeck;
                if (!SessionRestored && window.UnloadRequested && ReferenceEquals(earlyStartWindow, window))
                {
                    pendingStartScreen = false;
                    earlyStartWindow = null;
                    earlyOpenedNew = false;
                }
            }
            if (memo != null && window.UnloadRequested && IsCurrentMemoWindow())
            {
                var reopen = hasAccountCopy ? memo with { Creation = false } : memo;
                var warning = (renderer as IMemoWindowEditor)?.MemoState.Warning;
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
        ShowWidget(window, entry, restore, memo, memo == null ? null : () => renderer as IMemoWindowEditor);
    }

    internal void OpenMemoWindow(MemoWindowTarget memo) => OpenDesktopWidget(DesktopSurface.Memo, "메모", memo: memo);
}
