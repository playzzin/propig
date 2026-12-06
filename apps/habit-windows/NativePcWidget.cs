using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace ProPig.Habits;

// A resident widget owns only its WPF controls and the readers it actually needs.
internal sealed class NativePcWidget : IDisposable
{
    private readonly ProPigWindow owner;
    private readonly FirebaseHabits firebase;
    private readonly string? account;
    private readonly PcWidgetHub pcWidgets;
    private readonly DesktopSurface surface;
    private readonly PcMiraBoxDevice.Reader? localMiraBox;
    private readonly PcMiraBoxPreferenceStore? miraPreferences;
    private readonly PcMiraBoxMonitor? miraMonitors;
    private readonly PcMiraBoxHotkeyTarget? miraHotkeys;
    private readonly Func<bool>? sessionReady;
    private bool disposed;
    internal LocalPcWidgetView View { get; }

    internal NativePcWidget(ProPigWindow owner, FirebaseHabits firebase, string? account, DesktopSurface surface,
        PcWidgetHub pcWidgets, Func<PcMiraBoxPreferenceStore, PcMiraBoxDevice.Reader>? createMiraReader = null,
        PcMiraBoxMonitor? miraMonitor = null, Func<bool>? sessionReady = null)
    {
        this.owner = owner;
        this.sessionReady = sessionReady;
        this.firebase = firebase;
        this.account = account;
        this.surface = surface;
        this.pcWidgets = pcWidgets;
        if (PcMiraBoxModel.IsDeck(surface) && account != null)
        {
            var family = PcMiraBoxModel.ForSurface(surface);
            miraPreferences = new(firebase.DataDirectory, account, family);
            miraHotkeys = new(owner);
            localMiraBox = createMiraReader?.Invoke(miraPreferences) ?? PcMiraBoxDevice.CreateLocalReader(miraPreferences, family, miraHotkeys.Run);
            miraMonitors = miraMonitor ?? new();
        }
        View = new LocalPcWidgetView(surface, Execute, CanRun,
            localMiraBox == null ? null : ReadMira, localMiraBox,
            surface == DesktopSurface.Dock && account != null ? () => pcWidgets.Dock(account) : null,
            firebase.DataDirectory, account, surface == DesktopSurface.Clock && account != null && sessionReady != null ? firebase : null);
        if (account != null) View.AddConnectionSettings(pcWidgets.ConnectionSettings(account, CanRun));
    }

    private bool CanRun() => !disposed && sessionReady?.Invoke() != false && account != null && firebase.Uid == account && owner.IsVisible && !owner.IsWidgetCollapsed;

    private bool Current()
    {
        if (owner.Dispatcher.CheckAccess()) return CanRun();
        try { return owner.Dispatcher.Invoke(CanRun, DispatcherPriority.Normal, CancellationToken.None, TimeSpan.FromMilliseconds(500)); }
        catch (Exception e) when (e is InvalidOperationException or OperationCanceledException or TimeoutException) { return false; }
    }

    private PcLocalMiraBox ReadMira()
    {
        var state = localMiraBox!.ReadLocal(includeArt: true, allowSpecial: account != null && firebase.Uid == account);
        var preferences = miraPreferences!.Read();
        return state with { Settings = miraMonitors!.Settings(preferences.SyncDevice, preferences.MonitorId, ProPigWindow.GetMonitor(owner)) };
    }

    private async Task<string> Execute(string target)
    {
        if (!CanRun()) return "계정 또는 창이 변경되었습니다.";
        if (surface == DesktopSurface.Dock)
        {
            if (target == "dock-edit") return pcWidgets.EditDock(account!, owner, Current);
            if (target.Split('/') is ["dock-item", var id]) return await pcWidgets.ExecuteDock(id, owner, account!, Current, localOnly: false);
            if (PcWidgetActions.IsLocalDockAction(target)) return await pcWidgets.Execute(target, owner, account!, Current);
        }
        if (PcMiraBoxModel.IsDeck(surface))
        {
            if (target == "mira-controls") return PcMiraBoxDevice.OpenControls();
            return await RunMiraAction(target, Current) ?? "지원하지 않는 동작입니다.";
        }
        return "지원하지 않는 동작입니다.";
    }

    private async Task<string?> RunMiraAction(string? target, Func<bool> current)
    {
        if (localMiraBox == null || miraPreferences == null || miraMonitors == null) return null;
        if (target == "mira-follow") return localMiraBox.FollowLocalPage();
        if (target?.Split('/') is ["mira-view", var profile, var page])
            return localMiraBox.BrowseLocalPage(profile, page);
        if (target is "mira-sync-on" or "mira-sync-off")
        {
            var enabled = target == "mira-sync-on";
            miraPreferences.SetSync(enabled);
            localMiraBox.ClearSyncOffer();
            return enabled ? "기기 동기화를 켰습니다. 다음 프로필 또는 페이지 선택부터 적용됩니다."
                : "기기 동기화를 껐습니다. 위젯에서 프로필과 페이지를 둘러볼 수 있습니다.";
        }
        if (target?.Split('/') is ["mira-sync", var offer, var syncProfile, var syncPage])
            return await localMiraBox.SyncLocalPage(offer, syncProfile, syncPage, () => current() && miraPreferences.Read().SyncDevice);
        if (target?.Split('/') is ["mira-monitor", var monitor])
        {
            if (monitor != "default" && !miraMonitors.HasDisplay(monitor)) return "선택한 모니터를 찾지 못했습니다. 목록에서 다시 선택해 주세요.";
            miraPreferences.SetMonitor(monitor == "default" ? null : monitor);
            return "실행 모니터 설정을 저장했습니다.";
        }
        if (target?.Split('/') is ["mira-volume", var volumeVersion, var volumeSlot, var operation] &&
            PcWidgetWindows.ValidKey(volumeVersion, volumeSlot, out var volumeLayout, out var volumeIndex))
            return await localMiraBox.PressLocalVolume(volumeLayout, volumeIndex, operation, current);
        if (target?.Split('/') is ["mira-key", var version, var slot] && PcWidgetWindows.ValidKey(version, slot, out var layout, out var index))
            return await pcWidgets.PressLocalMiraKey(localMiraBox, owner, layout, index,
                current, miraMonitors, miraPreferences.Read().MonitorId);
        return null;
    }

    public void Dispose()
    {
        disposed = true;
        miraHotkeys?.Dispose();
        View.Dispose();
    }
}
