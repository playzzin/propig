using System.IO;
using System.Text.Json;
using System.Windows;

namespace ProPig.Habits;

internal sealed partial class HabitApp
{
    private DeviceRegistry? deviceRegistry;
    private WindowsControlReport? lastWindowsControlReport;
    private readonly Func<string, Action, Func<WindowsControlRest, Task>, CancellationToken, Task> runWindowsControls;
    private readonly Func<IReadOnlyList<WidgetMonitor>> readControlMonitors;
    private readonly TimeProvider? deviceRegistryClock;

    // Signed-in accounts only. The device ID is the PC share ID kept per account in widget-state.json.
    private DeviceRegistry Devices => deviceRegistry ??= new DeviceRegistry(
        () => SessionRestored && firebase.Uid is { } uid && firebase.CanRegister(uid) ? uid : null,
        uid => (choices.PcDevices.GetValueOrDefault(uid) ?? UpdateDevice(uid, _ => { })).Id.ToString("N"),
        uid => DeviceRegistry.ReadReport(choices.PcDevices.GetValueOrDefault(uid)),
        uid => DeviceRegistry.ReadWidgets(savedLayout, uid, catalog),
        SyncWindowsControls,
        lifetime.Token, clock: deviceRegistryClock,
        post: action => Application.Current?.Dispatcher.BeginInvoke(action), generation: () => firebase.DeviceSessionGeneration);

    private void NotifyDeviceLayoutChanged()
    {
        if (!exiting) Devices.LayoutChanged();
    }

    private void DeviceHeartbeat()
    {
        if (!exiting) _ = Devices.Tick();
    }

    private Task SyncWindowsControls(DeviceUpload job, CancellationToken cancel)
    {
        var guard = firebase.MemoSessionGuard(job.Account);
        DesktopLayout Read()
        {
            guard();
            if (!FlushPlacement()) throw new IOException("The current widget layout could not be saved.");
            return layoutStore.ReadOrUpdate();
        }

        void Save(Action<DesktopLayout> change)
        {
            guard();
            if (!FlushPlacement()) throw new IOException("The current widget layout could not be saved.");
            savedLayout = layoutStore.ReadOrUpdate(layout => { guard(); change(layout); });
        }

        var legacyTheme = choices.Theme is { } theme ? WidgetThemes.Id(theme) : null;
        var legacyAccent = choices.AccentId;
        if (choices.Theme is { } explicitTheme && legacyAccent != null &&
            !WidgetAppearance.CommonAccentIds(explicitTheme).Contains(legacyAccent)) legacyAccent = null;
        var legacy = legacyTheme == null && legacyAccent == null ? null : new ControlTheme(legacyTheme, legacyAccent);
        return runWindowsControls(job.Account, guard, async rest =>
        {
            var controls = new WindowsControls(rest, job, Read, Save,
                () => ControlDisplay.Collect(job.DeviceId, readControlMonitors()),
                () => editingLayout || applyingSavedLayout || suspendingWidgets || memoTransition,
                () => groupHiddenWidgets.Count == 0 && SaveMemoViews(reveal: false),
                ShowWindowsControlResult, legacy, lastWindowsControlReport, catalog);
            var report = await controls.Run();
            rest.CheckSession();
            lastWindowsControlReport = report;
        }, cancel);
    }

    private void RestoreWindowsControlScope()
    {
        if (layoutStore.PlacementOwner == firebase.Uid) return;
        layoutStore.PlacementOwner = firebase.Uid;
        try { savedLayout = layoutStore.ReadOrUpdate(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            savedLayout.PlacementOwner = firebase.Uid;
        }
        ApplyWidgetTheme();
    }

    private void ShowWindowsControlResult(WindowsControlPlan? plan)
    {
        ApplyWidgetTheme();
        if (plan == null) return;
        // Only a plan that places the XL needs it back home first.
        if (plan.LocalBefore.ContainsKey(WidgetEntry.ForSurface(DesktopSurface.GeuttunXL).Id)) RetireXLSummon();
        var wasSuspending = suspendingWidgets;
        var wasApplying = applyingSavedLayout;
        suspendingWidgets = true;
        applyingSavedLayout = true;
        try
        {
            var active = plan.Open?.ToHashSet();
            foreach (var id in plan.LocalBefore.Keys)
            {
                if (WidgetEntry.ById(id) is not { } entry || entry.Id != id || !catalog.Includes(entry)) continue;
                if (active != null && !active.Contains(id))
                {
                    CloseManagedWidget(entry);
                    continue;
                }
                if (WidgetWindow(entry) is not ProPigWindow window)
                {
                    if (active?.Contains(id) == true) OpenManagedWidget(entry, restore: true);
                    continue;
                }
                var placement = savedLayout.Placement(id);
                if (plan.DisplaySignature != null && !window.TryApplyLauncherPlacement(placement))
                {
                    var (_, work, bounds) = ResolveWidgetPosition(window, entry, placement);
                    var minimized = window.WindowState == WindowState.Minimized;
                    window.RestoreWidgetGeometry(bounds, placement.MonitorAnchor, work, false);
                    if (minimized) window.WindowState = WindowState.Minimized;
                }
                window.ApplyPresentation(placement);
                ApplyWindowControlTheme(window, placement);
                if (trackedPlacements.TryGetValue(window, out var track)) track.Observed = WidgetGeometry.Read(window);
                RefreshSettings(entry);
            }
        }
        finally
        {
            applyingSavedLayout = wasApplying;
            suspendingWidgets = wasSuspending;
            manager.Refresh();
            ScheduleWidgetTabRefresh();
        }
    }
}
