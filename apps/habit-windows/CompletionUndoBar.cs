using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace ProPig.Habits;

// Show the last successful local completion outside the scroller, including when completed rows are hidden.
internal sealed class CompletionUndoBar : Border
{
    private readonly DispatcherTimer timeout = new() { Interval = TimeSpan.FromSeconds(8) };
    private readonly TextBlock caption = new() { TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button undo = new() { Content = "되돌리기", Padding = new Thickness(8, 4, 8, 4), Margin = new Thickness(6,0,0,0) };
    private Func<Task>? act;

    internal CompletionUndoBar()
    {
        Visibility = Visibility.Collapsed;
        CornerRadius = new(8);
        Padding = new(9,5,5,5);
        SetResourceReference(BackgroundProperty, "GeuttunBrushAccentSoft");
        caption.SetResourceReference(TextBlock.ForegroundProperty, "HabitText");
        undo.SetResourceReference(StyleProperty, "HabitButton");
        AutomationProperties.SetAutomationId(undo, "CompletionUndo");
        AutomationProperties.SetLiveSetting(caption, AutomationLiveSetting.Polite);
        DockPanel.SetDock(undo, Dock.Right);
        Child = new DockPanel { Children = { undo, caption } };
        timeout.Tick += (_, _) => Dismiss();
        MouseEnter += (_, _) => timeout.Stop();
        MouseLeave += (_, _) => Arm();
        IsKeyboardFocusWithinChanged += (_, _) => Arm();
        Unloaded += (_, _) => Dismiss();
        undo.Click += async (_, _) =>
        {
            var action = act;
            if (action == null) return;
            Dismiss();
            await action();
        };
    }

    private void Arm()
    {
        timeout.Stop();
        if (act != null && !IsMouseOver && !IsKeyboardFocusWithin) timeout.Start();
    }

    internal void Offer(string name, Func<Task> action)
    {
        act = action;
        caption.Text = name + " 완료";
        caption.ToolTip = caption.Text;
        AutomationProperties.SetName(undo, name + " 완료 되돌리기");
        Visibility = Visibility.Visible;
        Arm();
        UIElementAutomationPeer.FromElement(caption)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    internal void Dismiss()
    {
        act = null;
        timeout.Stop();
        Visibility = Visibility.Collapsed;
        caption.Text = "";
        caption.ToolTip = null;
        AutomationProperties.SetName(undo, "되돌리기");
    }
}
