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
        if (exiting || !SessionRestored) return;
        if (groupHiddenWidgets.Count != 0) RestoreGroupVisibility();
        else
        {
            foreach (var window in trackedPlacements.Keys.Where(window => window.IsVisible).ToArray())
            {
                groupHiddenWidgets.Add(window);
                window.Hide();
            }
        }
    }

    private void RestoreGroupVisibility()
    {
        foreach (var window in groupHiddenWidgets.ToArray())
        {
            groupHiddenWidgets.Remove(window);
            var activate = window.ShowActivated;
            window.ShowActivated = false;
            try { window.Show(); }
            finally { window.ShowActivated = activate; }
        }
    }

    internal void EditWidgetsFromTray()
    {
        ShowManager();
        BeginLayoutEdit();
    }
}
