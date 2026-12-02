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
    private void OpenDesktopWidget(DesktopSurface surface, string surfaceName, bool activate = true, bool restore = false,
        MemoWindowTarget? memo = null)
    {
        var market = surface == DesktopSurface.Market;
        if (market && !SessionRestored) { pendingPanel = "market"; return; }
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
        if (uid != null && !market && PcWidgetWindows.PanelId(surface) != null)
            window.AddDeviceSettings(PcMiraBoxModel.IsDeck(surface) ? "MiraBox 로컬 설정" : "이 PC 연결 설정", () =>
            {
                if (renderer is NativePcWidget native) native.View.OpenSettings();
                else if (renderer is DesktopWorkspace workspace) workspace.OpenPcSettings();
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
            if (LocalPcWidgetView.Supports(surface))
            {
                var native = new NativePcWidget(window, firebase, uid, surface, pcWidgets, sessionReady: () => SessionRestored);
                renderer = native;
                body.Content = native.View;
                window.ApplyNativePresentation = native.View.ApplyPresentation;
            }
            else if (uid == null && (market || surface == DesktopSurface.Calendar))
            {
                var view = new PublicWidgetView(surface, surfaceName, firebase.DataDirectory, AttachRenderer, uid);
                renderer = view;
                body.Content = view;
                window.ApplyNativePresentation = null;
            }
            else
            {
                var view = new DesktopWorkspace(firebase, uid, surface, AttachRenderer, ReconnectWorkspace,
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
                            var key = (uid, memo.Id);
                            changedMemos[key] = changedMemos.GetValueOrDefault(key, MemoWindowChange.ConfirmAccountCopy) == MemoWindowChange.OpenNew
                                ? MemoWindowChange.OpenExisting : MemoWindowChange.ConfirmAccountCopy;
                            FlushPlacement();
                        }
                        manager.Refresh();
                    };
                }
                renderer = view;
                body.Content = view;
                window.ApplyNativePresentation = null;
            }
            window.ApplyNativePresentation?.Invoke(savedLayout.Placement(notePlacement ?? entry.Id));
        }

        if (memo != null) window.Closing += CloseMemo;
        window.Closed += (_, _) =>
        {
            if (memo != null && window.UnloadRequested && IsCurrentMemoWindow())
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
}
