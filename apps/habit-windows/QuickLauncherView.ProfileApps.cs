using System.Windows.Input;
using System.Windows.Threading;

namespace ProPig.Habits;

internal sealed partial class QuickLauncherView
{
    private readonly IGeuttunDeckForegroundSource profileSource;
    private IDisposable? appWatch;
    private DispatcherTimer? appDelay;
    private string? foregroundExe, manualExe;

    private void RefreshAppSwitch()
    {
        if (!compact || !Live || dockFolded || state == null || state.AppSwitchPaused || !state.Profiles.Any(p => p.Apps.Count != 0))
        {
            StopAppSwitch();
            return;
        }
        if (appWatch != null) return;
        appWatch = profileSource.Watch(ObserveApp);
        if (appWatch == null) { Say("앱 전환을 감지하지 못했습니다. 프로필을 직접 선택해 주세요.", true); return; }
        appDelay = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromMilliseconds(320) };
        appDelay.Tick += SwitchForApp;
        ObserveApp(profileSource.ReadForeground());
    }

    private void ObserveApp(GeuttunDeckForegroundWindow window)
    {
        if (appDelay == null || window.App() is not { } app) return;
        foregroundExe = app.Exe;
        if (manualExe == foregroundExe) return;
        manualExe = null;
        appDelay.Stop();
        appDelay.Start();
    }

    private void HoldManualProfile()
    {
        appDelay?.Stop();
        manualExe = foregroundExe;
    }

    private void SwitchForApp(object? sender, EventArgs args)
    {
        appDelay?.Stop();
        if (state == null || !Live || !IsVisible || foregroundExe == null || foregroundExe == manualExe) return;
        if (state.ProfileFor(foregroundExe) is not { } target || target == state.ActiveProfileId) return;
        // Never replace an editor, an in-flight drop, or the target under a pressed pointer.
        if (busy || knobGroup != null || editingLayout || dockFolded || ManagerWindow != null || menu?.IsOpen == true ||
            dockMenu?.ContextMenu?.IsOpen == true || drag != null || highlighted != null || importing != null ||
            Mouse.LeftButton == MouseButtonState.Pressed || IsMouseCaptureWithin)
        {
            if (!dockFolded) appDelay?.Start();
            return;
        }
        if (Position() is not { } at) return;
        var name = state.Profiles.First(p => p.Id == target).Name;
        ChangeConfiguration(at, () => store.SelectProfile(at.Revision, target, automatic: true),
            $"‘{name}’ 프로필로 전환했습니다.", false, automatic: true);
    }

    private void StopAppSwitch()
    {
        if (appDelay != null) { appDelay.Stop(); appDelay.Tick -= SwitchForApp; }
        appDelay = null;
        appWatch?.Dispose();
        appWatch = null;
        manualExe = foregroundExe = null;
    }
}
