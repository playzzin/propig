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
        foreach (var window in groupHiddenWidgets.ToArray())
        {
            groupHiddenWidgets.Remove(window);
            var activate = window.ShowActivated;
            window.ShowActivated = false;
            try { window.Show(); }
            finally { window.ShowActivated = activate; }
        }
        RefreshWidgetVisibility();
    }

    private void RefreshWidgetVisibility()
    {
        manager.Refresh();
        if (settingsTarget is { } target) RefreshSettings(target);
    }

    internal void EditWidgetsFromTray()
    {
        ShowManager();
        BeginLayoutEdit();
    }
}
