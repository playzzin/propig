using System.Windows;
using System.Windows.Input;

namespace ProPig.Habits;

internal enum WidgetSettingsTab { Display, Behavior, Appearance }

internal sealed record WidgetSettingsActions(Action<Size> Resize, Action<int> Scale, Action<string, bool> SetPart,
    Action<string>? SelectSystemView, Action ResetDisplay, Action<Func<WidgetWindowOptions, WidgetWindowOptions>> SetWindow,
    Action Show)
{
    internal Action<bool>? SetSystemHardwareExpanded { get; init; }
    internal Action<WidgetDisplayMode>? SetDisplayMode { get; init; }
    internal WidgetAppearanceTransfer? AppearanceTransfer { get; init; }
}

internal sealed class WidgetSettings
{
    internal ProPigWindow Window { get; }
    private readonly WidgetSettingsPanel panel;

    internal WidgetSettings(WidgetEntry entry, WidgetSettingsActions actions)
    {
        Window = new ProPigWindow(entry.WindowName + " · 위젯 설정", 400, 550, "위젯 설정")
            { MinWidth = 305, MinHeight = 275 };
        panel = new WidgetSettingsPanel(entry, actions, close: Window.Close);
        Window.Content = panel;
        Window.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            Window.Close();
        };
    }

    internal void SelectTab(WidgetSettingsTab tab) => panel.SelectTab(tab);

    internal void Refresh(DesktopWidgetPlacement placement, Size size, bool isOpen, bool editingLayout, bool hidden) =>
        panel.Refresh(placement, size, isOpen, editingLayout, hidden);
}
