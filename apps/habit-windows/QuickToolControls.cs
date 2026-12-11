using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace ProPig.Habits;

internal static class QuickToolControls
{
    internal static Button Button(string text, string name, string id, Action action, bool primary = false)
    {
        var button = new Button { Content=text, MinHeight=21, Padding=new Thickness(4,0,4,0), Margin=new Thickness(1), ToolTip=name };
        button.SetResourceReference(FrameworkElement.StyleProperty, primary ? "HabitPrimaryButton" : "HabitButton");
        AutomationProperties.SetName(button, name);
        AutomationProperties.SetAutomationId(button, id);
        button.Click += (_, _) => action();
        return button;
    }
}
