using System.Windows;

namespace ProPig.Habits;

internal sealed partial class HabitApp
{
    private readonly HashSet<ProPigWindow> groupHiddenWidgets = [];
    private readonly WidgetHoverTracker widgetHover = new();
    private WidgetVisibilityHotkey? widgetVisibilityHotkey;

    internal (string Label, bool Enabled) GroupVisibilityAction()
    {
        var label = groupHiddenWidgets.Count != 0 ? "숨긴 위젯 모두 표시" : "열린 위젯 모두 숨기기";
        if (editingLayout) return ($"{label} (배치 편집 중)", false);
        var shortcut = widgetVisibilityHotkey?.RegistrationError switch
        {
            1409 => $"{WidgetVisibilityHotkey.Shortcut} 사용 중",
            not null => "단축키 등록 실패",
            _ => WidgetVisibilityHotkey.Shortcut
        };
        return ($"{label} ({shortcut})", SessionRestored &&
            (groupHiddenWidgets.Count != 0 || trackedPlacements.Keys.Any(window => window.IsVisible)));
    }

    private (string Label, bool Enabled, string Help) ManagerVisibilityAction()
    {
        var (_, enabled) = GroupVisibilityAction();
        var help = widgetVisibilityHotkey?.RegistrationError switch
        {
            1409 => $"다른 앱이 {WidgetVisibilityHotkey.Shortcut}을 사용 중입니다. 위젯 관리나 트레이에서 숨기고 다시 표시할 수 있습니다.",
            not null => "단축키를 등록하지 못했습니다. 위젯 관리나 트레이에서 숨기고 다시 표시할 수 있습니다.",
            _ => $"{WidgetVisibilityHotkey.Shortcut} · 열린 위젯 숨기기 또는 숨긴 위젯 다시 표시"
        };
        if (editingLayout) help = "배치 편집을 끝내면 숨기기와 다시 표시를 사용할 수 있습니다.\n" + help;
        return (groupHiddenWidgets.Count == 0 ? "모두 숨기기" : "모두 다시 표시", enabled, help);
    }

    internal void ToggleWidgetVisibility()
    {
        if (exiting || !SessionRestored || editingLayout) return;
        if (groupHiddenWidgets.Count != 0) RestoreGroupVisibility();
        else
        {
            foreach (var window in trackedPlacements.Keys.Where(window => window.IsVisible).ToArray())
            {
                groupHiddenWidgets.Add(window);
                window.Hide();
            }
            RefreshWidgetVisibility();
        }
    }

    private void RestoreGroupVisibility()
    {
        if (groupHiddenWidgets.Count == 0) return;
        ShowingHiddenWidgets();
        foreach (var window in groupHiddenWidgets.ToArray())
        {
            groupHiddenWidgets.Remove(window);
            var activate = window.ShowActivated;
            // WPF refuses to show a maximized window without activating it. Show it normal, then maximize.
            var maximized = window.WindowState == WindowState.Maximized;
            if (maximized) window.WindowState = WindowState.Normal;
            window.ShowActivated = false;
            try { window.Show(); }
            finally { window.ShowActivated = activate; }
            if (maximized) window.WindowState = WindowState.Maximized;
        }
        RefreshWidgetVisibility();
    }

    private void RefreshWidgetVisibility()
    {
        ScheduleWidgetTabRefresh();
        manager.Refresh();
        if (settingsTarget is { } target) RefreshSettings(target);
    }

    internal void EditWidgetsFromTray()
    {
        ShowManager();
        BeginLayoutEdit();
    }
}
