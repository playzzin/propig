using System.Windows.Input;
using System.Windows.Threading;

namespace ProPig.Habits;

internal sealed partial class QuickLauncherView
{
    private readonly IGeuttunDeckForegroundSource profileSource;
    private IDisposable? appWatch;
    private DispatcherTimer? appDelay;
    private string? foregroundExe, manualExe;
    private GeuttunDeckState? routing;
    private string? pendingPartner;
    private bool automaticPartner;

    private void LoadRouting()
    {
        GeuttunDeckStore.RoutingChanged -= OnRoutingChanged;
        GeuttunDeckStore.RoutingChanged += OnRoutingChanged;
        try { routing = GeuttunDeckStore.RoutingOnly(store.LinkedDeck.Read()); }
        catch (Exception error) when (Expected(error))
        {
            routing = null;
            Say("그뚠뎃 설정을 읽을 수 없어 자동 전환을 멈췄습니다.", true);
        }
    }

    private void OnRoutingChanged(string path, GeuttunDeckState next, bool switched, bool automatic)
    {
        if (Dispatcher.HasShutdownStarted || !string.Equals(path, store.LinkedDeck.FilePath, StringComparison.OrdinalIgnoreCase)) return;
        bool restoringWorkspace=LauncherWorkspaceSession.Busy;
        Dispatcher.InvokeAsync(() =>
        {
            if (!Live || !IsVisible || state == null) return;
            routing = next;
            RefreshAppSwitch();
            if (restoringWorkspace || LauncherWorkspaceSession.Busy || next.SwitchingBlocked || dockFolded) return;
            if (switched)
            {
                pendingPartner = next.Profiles?.FirstOrDefault(p => p.Id == next.ActiveProfileId)?.LauncherProfileId;
                automaticPartner = automatic;
                if (pendingPartner != null) ScheduleSwitch();
            }
            else if (appWatch != null) ObserveApp(profileSource.ReadForeground());
        });
    }

    private void ScheduleSwitch()
    {
        if (appDelay == null)
        {
            appDelay = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromMilliseconds(320) };
            appDelay.Tick += SwitchForApp;
        }
        appDelay.Stop();
        appDelay.Start();
    }

    private void RefreshAppSwitch()
    {
        if (!compact || !Live || dockFolded || state == null || routing == null || routing.SwitchingBlocked ||
            !state.Profiles.Any(p => p.Apps.Count != 0) && routing.Profiles?.Any(p => p.LauncherProfileId != null && p.Apps != null) != true)
        {
            StopAppSwitch();
            return;
        }
        if (appWatch != null) return;
        appWatch = profileSource.Watch(ObserveApp);
        if (appWatch == null) { Say("앱 전환을 감지하지 못했습니다. 프로필을 직접 선택해 주세요.", true); return; }
        ObserveApp(profileSource.ReadForeground());
    }

    private void ObserveApp(GeuttunDeckForegroundWindow window)
    {
        if (LauncherWorkspaceSession.Busy || appWatch == null || window.App() is not { } app) return;
        if (foregroundExe != app.Exe) pendingPartner = null;
        foregroundExe = app.Exe;
        if (manualExe == foregroundExe) return;
        manualExe = null;
        ScheduleSwitch();
    }

    private void HoldManualProfile()
    {
        pendingPartner = null;
        appDelay?.Stop();
        manualExe = foregroundExe;
    }

    private void SwitchForApp(object? sender, EventArgs args)
    {
        appDelay?.Stop();
        if (LauncherWorkspaceSession.Busy || state == null || !Live || !IsVisible || routing == null || routing.SwitchingBlocked) return;
        if (pendingPartner == null && (foregroundExe == null || foregroundExe == manualExe)) return;
        var match = store.LinkedDeck.ProfileForApp(routing, foregroundExe);
        var linked = routing.Profiles?.FirstOrDefault(p => p.Id == match)?.LauncherProfileId;
        // Preserve old standalone associations for apps not already routed by XL.
        var target = pendingPartner ?? linked ?? (match == null
            ? state.Profiles.FirstOrDefault(p => p.Apps.Contains(foregroundExe!, StringComparer.OrdinalIgnoreCase))?.Id : null)
            ?? state.ManualProfileId;
        var automatic = pendingPartner == null || automaticPartner;
        if (target == null || !state.Profiles.Any(p => p.Id == target) ||
            target == state.ActiveProfileId && (automatic || state.ManualProfileId == null))
        { pendingPartner = null; return; }
        // Never replace an editor, an in-flight drop, or the target under a pressed pointer.
        if (busy || knobGroup != null || editingLayout || dockFolded || ManagerWindow != null || menu?.IsOpen == true ||
            ProgramFinder?.IsOpen == true || drag != null || highlighted != null || importing != null ||
            Mouse.LeftButton == MouseButtonState.Pressed || IsMouseCaptureWithin)
        {
            if (!dockFolded) appDelay?.Start();
            return;
        }
        if (Position() is not { } at) return;
        var name = state.Profiles.First(p => p.Id == target).Name;
        pendingPartner = null;
        ChangeConfiguration(at, () => store.SelectProfile(at.Revision, target, automatic, at.SourceProof),
            $"‘{name}’ 프로필로 전환했습니다.", false, automatic: automatic);
    }

    private void StopAppSwitch()
    {
        if (appDelay != null) { appDelay.Stop(); appDelay.Tick -= SwitchForApp; }
        appDelay = null;
        appWatch?.Dispose();
        appWatch = null;
        pendingPartner = manualExe = foregroundExe = null;
    }
}
