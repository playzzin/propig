using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace ProPig.Habits;

internal sealed partial class QuickLauncherView
{
    private static string PresetKey(int index) => index switch { 0 => "small", 1 => "default", _ => "wide" };

    private static bool SelectedSize(ProPigWindow host, Size preset)
    {
        var (width, height) = (host.Width, host.Height);
        if (!double.IsFinite(width) || !double.IsFinite(height) || width <= 0 || height <= 0) return false;
        var intended = ProPigWindow.FitLauncherRectangle(host.LauncherPreset(preset),host.MonitorWorkArea().Size);
        return Math.Abs(width - intended.Width) < 1.6 && Math.Abs(height - intended.Height) < 1.6;
    }

    private void AddLauncherSizePicker(ProPigWindow host, Func<string> draft, Action<string> heading, IDictionary<string,Control> controls)
    {
        heading("창 크기");
        var choices = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3, Margin = new Thickness(-2,0,-2,0) };
        form.Children.Add(choices);
        var options = WidgetPresentation.Sizes(WidgetEntry.QuickLauncher);
        for (int i = 0; i < options.Length; i++)
        {
            var (label, size) = options[i];
            if (i == 2) label += " · 터치";
            var key = "QuickLauncherSize-"+PresetKey(i);
            var action = ProPigWindow.WidgetSizePresetCommand;
            bool on = SelectedSize(host,size);
            var button = Command((on ? "✓ " : "")+label, key, label+" 창 크기", () =>
            {
                if (!showingConfiguration || !form.IsAncestorOf(choices) || Position() == null || !action.CanExecute(size,host)) return;
                action.Execute(size,host);
                if (showingConfiguration) DrawConfiguration(draft(),"창 크기를 ‘"+label+"’로 바꿨습니다.",key);
            }, on);
            button.MinHeight = 35;
            button.Margin = new Thickness(2);
            button.MinWidth = 48;
            button.IsEnabled = action.CanExecute(size,host);
            if (on) AutomationProperties.SetItemStatus(button,"선택됨");
            button.ToolTip = host.IsLayoutLocked ? "이동·크기 잠금 중" : label+" 크기 적용";
            controls[key] = button;
            choices.Children.Add(button);
        }
        if (host.IsLayoutLocked) form.Children.Add(Label("이동·크기 잠금 중",11,"HabitMuted"));
    }
}
