using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace ProPig.Habits;

internal sealed partial class ProPigWindow
{
    internal Popup? XlCharacterPicker { get; private set; }
    private bool IsXlCharacterEnabled => widgetEntry?.Surface == DesktopSurface.GeuttunXL && changeWidgetOptions != null;
    private string XlPose => QuickLauncherCompanion.Supports(presentation?.Window.XlCharacter)
        ? presentation!.Window.XlCharacter! : QuickLauncherSkins.DefaultMascot;

    internal void RefreshXlCharacter(WidgetCharacterButton face)
    {
        if (!IsXlCharacterEnabled) return;
        face.CommandParameter = face;
        face.ToolTip = "그뚠이 변경 · 위젯 설정";
        AutomationProperties.SetName(face, "XL 그뚠이 변경 및 위젯 설정");
        AutomationProperties.SetHelpText(face, "클릭하면 표정을 고르고, 끌면 위젯을 이동합니다.");
        face.ApplyTemplate();
        if (face.Template?.FindName("Character", face) is Image image &&
            QuickLauncherCompanion.Portrait(XlPose) is { } portrait)
            image.Source = portrait;
    }

    private void ShowXlCharacterPicker(WidgetCharacterButton face, Action settings)
    {
        if (XlCharacterPicker is { IsOpen: true } open) { open.IsOpen = false; return; }
        if (!IsLoaded || !face.IsVisible || Window.GetWindow(face) != this) return;
        var body = new StackPanel { Width = 248 };
        var panel = new Border
        {
            Child = body, Padding = new Thickness(10), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12)
        };
        panel.SetResourceReference(Border.BackgroundProperty, "GeuttunBrushSurface");
        panel.SetResourceReference(Border.BorderBrushProperty, "GeuttunBrushBorderStrong");
        var title = new TextBlock { Text = "XL 그뚠이", FontWeight = FontWeights.SemiBold, Margin = new Thickness(4,0,0,7) };
        title.SetResourceReference(TextBlock.ForegroundProperty, "HabitText");
        body.Children.Add(title);
        var choices = new UniformGrid { Columns = 3 };
        body.Children.Add(choices);
        var popup = new Popup
        {
            Placement = PlacementMode.Bottom, PlacementTarget = face, VerticalOffset = 4,
            StaysOpen = false, AllowsTransparency = true, Child = panel
        };
        KeyboardNavigation.SetTabNavigation(panel, KeyboardNavigationMode.Cycle);
        KeyboardNavigation.SetDirectionalNavigation(panel, KeyboardNavigationMode.Cycle);
        Button? focus = null;
        var active = ShowHeaderCharacter ? XlPose : "none";
        foreach (var (id, label) in QuickLauncherSkins.Mascots)
        {
            bool selected = id == active;
            var option = new Button { Margin = new Thickness(2), Padding = new Thickness(2,4,2,5), ToolTip = label };
            option.SetResourceReference(StyleProperty, "HabitButton");
            var stack = new StackPanel();
            if (QuickLauncherCompanion.Portrait(id) is { } portrait)
            {
                var image = new Image { Source = portrait, Width = 52, Height = 43, Stretch = Stretch.Uniform };
                RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
                stack.Children.Add(image);
            }
            else stack.Children.Add(new TextBlock { Text = "\uED1A", Height = 43, FontSize = 19,
                FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), TextAlignment = TextAlignment.Center,
                Padding = new Thickness(0,10,0,0) });
            stack.Children.Add(new TextBlock { Text = (selected ? "✓ " : "") + label,
                FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center });
            option.Content = stack;
            AutomationProperties.SetName(option, id == "none" ? "그뚠이 숨기기" : label + " 표정 선택");
            AutomationProperties.SetAutomationId(option, "XLCharacter-" + id);
            if (selected)
            {
                focus = option;
                option.SetResourceReference(BackgroundProperty, "GeuttunBrushChromeChoiceSelected");
                option.SetResourceReference(BorderBrushProperty, "HabitMint");
                AutomationProperties.SetItemStatus(option, "선택됨");
            }
            option.Click += (_, _) =>
            {
                if (!Current()) return;
                popup.IsOpen = false;
                if (selected) return;
                changeWidgetOptions?.Invoke(old => id == "none"
                    ? old with { HideHeaderCharacter = true }
                    : old with { HideHeaderCharacter = false, XlCharacter = id == QuickLauncherSkins.DefaultMascot ? null : id });
            };
            choices.Children.Add(option);
        }
        var configure = new Button { Content = "위젯 설정", Margin = new Thickness(2,7,2,1) };
        configure.SetResourceReference(StyleProperty, "HabitButton");
        AutomationProperties.SetAutomationId(configure, "XLCharacterSettings");
        configure.Click += (_, _) =>
        {
            if (!Current()) return;
            popup.IsOpen = false;
            settings();
        };
        body.Children.Add(configure);
        bool Current() => XlCharacterPicker == popup && popup.IsOpen && face.IsVisible && IsLoaded;
        void ClosePicker(object? sender, EventArgs e) => popup.IsOpen = false;
        panel.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            popup.IsOpen = false;
            face.Focus();
        };
        popup.Opened += (_, _) => focus?.Focus();
        popup.Closed += (_, _) =>
        {
            LocationChanged -= ClosePicker;
            Closed -= ClosePicker;
            if (XlCharacterPicker != popup) return;
            XlCharacterPicker = null;
            SetWidgetMenuActive(false);
        };
        LocationChanged += ClosePicker;
        Closed += ClosePicker;
        XlCharacterPicker = popup;
        SetWidgetMenuActive(true);
        popup.IsOpen = true;
    }
}
