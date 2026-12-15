using System.Windows;
using System.Windows.Controls;

namespace ProPig.Habits;

internal enum WidgetCardState { Closed, Open, Hidden }

internal sealed record WidgetSettingsCard(WidgetEntry Entry, WidgetCardState Status, DesktopWidgetPlacement Placement, Size Size, Rect ScreenBounds)
{
    internal bool Open => Status != WidgetCardState.Closed;
    internal bool Hidden => Status == WidgetCardState.Hidden;
    internal string StateText => Status switch { WidgetCardState.Open => "● 열림", WidgetCardState.Hidden => "◐ 숨김", _ => "○ 닫힘" };
}

internal sealed record WidgetSettingsCards(WidgetSettingsCard[] Widgets, WidgetMonitor[] Monitors, string[] Layouts);

internal sealed record WidgetOptionEdit(string Message, Func<bool> Undo, Func<bool> Redo);

internal sealed record GeuttunDeckWidgetSettings(
    Func<WidgetSettingsCards> Read,
    Func<WidgetEntry, Style, Action<WidgetOptionEdit>, Action, WidgetSettingsPanel> MakePanel,
    Func<Style, Action<WidgetOptionEdit>, Action, FrameworkElement> GlobalPanel,
    Action<WidgetEntry, Action<WidgetOptionEdit>> Show,
    Func<Action<WidgetOptionEdit>, string?> SaveLayout,
    Action<string, Action<WidgetOptionEdit>> ApplyLayout,
    Func<string, string, Action<WidgetOptionEdit>, bool> RenameLayout);
