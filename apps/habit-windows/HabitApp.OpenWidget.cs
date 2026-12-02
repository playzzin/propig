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
    private readonly Func<string, Action, BucketFirestore> openBucketFirestore;
    private readonly Action<string>? copyMemoText;
    private bool memoTransition;

    private AccountMemoSync AccountMemos(string uid)
    {
        if (accountMemoSync is { } current && current.Store.Uid == uid) return current;
        _ = StopAccountMemos();
        return accountMemoSync = new(new(firebase.DataDirectory, uid), firebase.MemoSessionGuard(uid), openMemoFirestore);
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
        return accountTodoSync = new(firebase.DataDirectory, uid, firebase.MemoSessionGuard(uid), openTodoFirestore);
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
            if (desktopWidgets.GetValueOrDefault(DesktopSurface.Todo) is ProPigWindow todoWindow &&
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
        if (desktopWidgets.GetValueOrDefault(DesktopSurface.Todo)?.Content is ContentControl { Content: NativeTodo todo })
            todo.IsEnabled = !active;
    }

    private void OpenDesktopWidget(DesktopSurface surface, string surfaceName, bool activate = true, bool restore = false,
        MemoWindowTarget? memo = null)
    {
        var market = surface == DesktopSurface.Market;
        var uid = firebase.Uid;
        var entry = memo == null ? WidgetEntry.ForSurface(surface) : WidgetEntry.DetachedMemo;
        if (lifetime.IsCancellationRequested || !entry.CanOpen(uid)) return;
        var existing = memo == null ? desktopWidgets.GetValueOrDefault(surface) : memoWindows.GetValueOrDefault(memo.Id);
        if (existing != null)
        {
            if (!activate) return;
            if (!existing.IsVisible) existing.Show();
            if (existing.WindowState == WindowState.Minimized) existing.WindowState = WindowState.Normal;
            existing.Activate();
            return;
        }

        var notePlacement = memo?.PlacementId(uid);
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
        if (uid != null && !market && surface != DesktopSurface.Calendar && PcWidgetWindows.PanelId(surface) != null)
            window.AddDeviceSettings(PcMiraBoxModel.IsDeck(surface) ? "MiraBox 로컬 설정" : "이 PC 연결 설정", () =>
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
        void AttachRenderer()
        {
            renderer?.Dispose();
            window.ApplyNativePresentation = null;
            if (LocalPcWidgetView.Supports(surface))
            {
                var native = new NativePcWidget(window, firebase, uid, surface, pcWidgets, sessionReady: () => SessionRestored);
                renderer = native;
                body.Content = native.View;
                window.ApplyNativePresentation = native.View.ApplyPresentation;
            }
            else if (surface == DesktopSurface.Usage && uid != null)
            {
                var native = new NativeUsage(window, pcWidgets, uid, firebase.MemoSessionGuard(uid), () => SessionRestored);
                renderer = native;
                body.Content = native;
                window.ApplyNativePresentation = native.ApplyPresentation;
            }
            else if (surface == DesktopSurface.Bucket && uid != null)
            {
                var checkSession = firebase.MemoSessionGuard(uid);
                var native = new NativeBucket(new(firebase.DataDirectory, uid), openBucketFirestore(uid, checkSession), checkSession,
                    () => OpenBucketEditor(window, uid, checkSession), ReconnectWorkspace, initialWidgetSession.Task);
                renderer = native;
                body.Content = native;
                window.ApplyNativePresentation = native.ApplyPresentation;
            }
            else if (surface == DesktopSurface.Todo)
            {
                var account = uid == null ? null : AccountTodos(uid);
                var store = account?.Store ?? new TodoStore(firebase.DataDirectory, null);
                var native = new NativeTodo(window, firebase.DataDirectory, store, account,
                    account == null ? null : () => OpenMenuWidget(WidgetEntry.ForSurface(DesktopSurface.TodoPlanner)),
                    account == null ? null : ReconnectWorkspace) { IsEnabled = !memoTransition };
                renderer = native;
                body.Content = native;
                window.ApplyNativePresentation = native.ApplyPresentation;
            }
            else if (surface == DesktopSurface.Memo)
            {
                var account = uid == null ? null : AccountMemos(uid);
                var store = (LocalMemoStore?)account?.Store ?? (guestMemoStore ??= new GuestMemoStore(firebase.DataDirectory));
                var native = new NativeMemo(window, firebase.DataDirectory, store, memo, OpenMemoWindow,
                    () => OpenMenuWidget(WidgetEntry.ForSurface(DesktopSurface.Memo)), copyMemoText, account,
                    account == null ? null : () => OpenMenuWidget(WidgetEntry.ForSurface(DesktopSurface.MemoWorkspace)),
                    account == null ? null : ReconnectWorkspace) { IsEnabled = !memoTransition };
                renderer = native;
                TrackMemo(native);
                body.Content = native;
                window.ApplyNativePresentation = native.ApplyPresentation;
            }
            else if (surface == DesktopSurface.Calendar)
            {
                var native = new NativeCalendar(window);
                renderer = native;
                body.Content = native;
                window.ApplyNativePresentation = native.ApplyPresentation;
            }
            else if (market)
            {
                var native = new NativeMarket(window, firebase, uid, createWidgetSession, ReconnectWorkspace);
                renderer = native;
                body.Content = native;
                window.ApplyNativePresentation = native.ApplyPresentation;
            }
            else
            {
                var view = new DesktopWorkspace(firebase, uid, surface, AttachRenderer, ReconnectWorkspace,
                    recordsChanged: NotifyHabitWrite, openWidget: OpenMenuWidget, pcWidgets: pcWidgets,
                    openMemo: OpenMemoWindow, memo: memo, createWorkspaceSession: createWidgetSession);
                renderer = view;
                TrackMemo(view);
                body.Content = view;
            }
            window.ApplyNativePresentation?.Invoke(savedLayout.Placement(notePlacement ?? entry.Id));
        }

        if (memo != null) window.Closing += CloseMemo;
        if (surface == DesktopSurface.Todo) window.Closing += (_, args) =>
        {
            if (!exiting && !suspendingWidgets && renderer is NativeTodo todo && !todo.SaveBeforeClose()) args.Cancel = true;
        };
        window.Closed += (_, _) =>
        {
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

    private void OpenBucketEditor(ProPigWindow widgetWindow, string uid, Action checkSession)
    {
        if (!SessionRestored || exiting || suspendingWidgets || !widgetWindow.IsLoaded) return;
        try { checkSession(); }
        catch (OperationCanceledException) { return; }
        if (widgetWindow.OwnedWindows.OfType<ProPigWindow>().FirstOrDefault(window => window.Content is DesktopWorkspace) is { } existing)
        {
            existing.Activate();
            return;
        }

        var editor = new ProPigWindow("버킷리스트 전체 편집 · 그뚠뎃", 900, 680, "버킷리스트 전체 편집")
        {
            Owner = widgetWindow,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        DesktopWorkspace? workspace = null;
        void OpenEditorBody()
        {
            try { checkSession(); }
            catch (OperationCanceledException) { return; }
            workspace?.Dispose();
            workspace = new DesktopWorkspace(firebase, uid, DesktopSurface.Bucket, OpenEditorBody, ReconnectWorkspace,
                openWidget: OpenMenuWidget, createWorkspaceSession: async (account, cancel) =>
                {
                    checkSession();
                    var token = await createWidgetSession(account, cancel);
                    checkSession();
                    return token;
                });
            editor.Content = workspace;
        }
        editor.Closed += (_, _) => workspace?.Dispose();
        OpenEditorBody();
        editor.Show();
    }
}
