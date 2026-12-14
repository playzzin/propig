using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;

namespace ProPig.Habits;

internal sealed partial class HabitApp
{
    private bool pendingStartScreen;
    private string? startScreenError;
    private string? localStartOwner;
    private ProPigWindow? earlyStartWindow;
    private bool earlyOpenedNew;
    private event Action? initialDeckSessionReady;

    private void PresentEarlyStartScreen()
    {
        if (!pendingStartScreen || localStartOwner == null || localStartOwner != firebase.Uid) return;
        if (choices.StartInManager || ActiveCleanupPending()) { ShowManager(); return; }
        var entry = WidgetEntry.ForSurface(DesktopSurface.GeuttunXL);
        if (WidgetWindow(entry) is not ProPigWindow xl)
        {
            // The owner is known locally. Show only a status until refresh resolves and defer the open flag.
            OpenDesktopWidget(DesktopSurface.GeuttunXL, entry.Label, activate: true, restore: true);
            if (WidgetWindow(entry) is not ProPigWindow opened) return;
            earlyStartWindow = opened;
            earlyOpenedNew = true;
        }
        else { earlyStartWindow = xl; RevealStartWindow(xl); }
    }

    private void CompleteEarlyStartScreen()
    {
        var entry = WidgetEntry.ForSurface(DesktopSurface.GeuttunXL);
        if (earlyStartWindow != null && localStartOwner == firebase.Uid && !ActiveCleanupPending() &&
            ReferenceEquals(earlyStartWindow, WidgetWindow(entry)))
        {
            if (earlyOpenedNew) { changedActive[(entry, localStartOwner)] = true; FlushPlacement(); }
            // The request was already shown. Do not raise the window a second time after the user moved on.
            pendingStartScreen = false;
        }
        earlyStartWindow = null;
        localStartOwner = null;
        earlyOpenedNew = false;
        var ready = initialDeckSessionReady;
        initialDeckSessionReady = null;
        ready?.Invoke();
    }

    private void ShowStartScreen()
    {
        if (exiting) return;
        if (!SessionRestored)
        {
            QueueStartupPanel(PcWidgetWindows.StartScreen);
            if (pendingStartScreen && choices.StartInManager) ShowManager();
            else PresentEarlyStartScreen();
            return;
        }
        pendingStartScreen = false;
        if (choices.StartInManager || ActiveCleanupPending()) { ShowManager(); return; }
        SettleXLSummon(keepOpen: true);
        var entry = WidgetEntry.ForSurface(DesktopSurface.GeuttunXL);
        if (WidgetWindow(entry) is ProPigWindow xl) RevealStartWindow(xl);
        else OpenManagedWidget(entry, activate: true);
    }

    private static void RevealStartWindow(ProPigWindow xl)
    {
        xl.RevealWidget();
        Window front = xl;
        while (front.OwnedWindows.OfType<Window>().LastOrDefault(w => w.IsVisible) is { } child) front = child;
        if (front != xl) front.Activate();
        // Windows can decline a foreground request. Still select the correct window on our
        // own UI thread so returning to the app restores the XL or its current modal editor.
        var handle = new WindowInteropHelper(front).Handle;
        if (front.IsEnabled && handle != 0 && GetActiveWindow() != handle) SetActiveWindow(handle);
    }

    [DllImport("user32.dll")] private static extern nint GetActiveWindow();
    [DllImport("user32.dll")] private static extern nint SetActiveWindow(nint handle);

    private FrameworkElement StartScreenSelector()
    {
        var label = new Label { Content = "앱 시작 화면", VerticalAlignment = VerticalAlignment.Center, Padding = new Thickness(0, 0, 8, 0) };
        var selector = new ComboBox { MinWidth = 108, VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "그뚠뎃을 직접 실행할 때 열 화면입니다. Windows 로그인 시 저장된 위젯 복원에는 영향을 주지 않습니다." };
        label.SetResourceReference(Control.ForegroundProperty, "HabitMuted");
        selector.SetResourceReference(FrameworkElement.StyleProperty, "WidgetWeatherCities");
        selector.Items.Add("그뚠뎃");
        selector.Items.Add(catalog.Compact ? "내 프로그램" : "위젯 관리");
        selector.SelectedIndex = choices.StartInManager ? 1 : 0;
        label.Target = selector;
        AutomationProperties.SetName(selector, "앱 시작 화면");
        AutomationProperties.SetHelpText(selector, (string)selector.ToolTip);
        var error = new TextBlock { Text = startScreenError ?? "", TextWrapping = TextWrapping.Wrap, FontSize = 12,
            Visibility = startScreenError == null ? Visibility.Collapsed : Visibility.Visible };
        error.SetResourceReference(TextBlock.ForegroundProperty, "GeuttunBrushStatusAttention");
        AutomationProperties.SetLiveSetting(error, AutomationLiveSetting.Polite);
        bool updating = false;
        selector.SelectionChanged += (_, _) =>
        {
            if (updating || selector.SelectedIndex < 0) return;
            bool managerFirst = selector.SelectedIndex == 1;
            if (managerFirst == choices.StartInManager) return;
            try { SaveChoices(settings => settings.StartInManager = managerFirst); startScreenError = null; }
            catch (Exception e) when (e is IOException or InvalidDataException or JsonException or UnauthorizedAccessException)
            {
                startScreenError = "시작 화면을 저장하지 못했습니다. 기존 선택을 유지합니다. 잠시 후 다시 시도해 주세요.";
                updating = true;
                try { selector.SelectedIndex = choices.StartInManager ? 1 : 0; }
                finally { updating = false; }
            }
            error.Text = startScreenError ?? "";
            error.Visibility = startScreenError == null ? Visibility.Collapsed : Visibility.Visible;
            if (startScreenError != null)
                System.Windows.Automation.Peers.UIElementAutomationPeer.FromElement(error)?.RaiseAutomationEvent(
                    System.Windows.Automation.Peers.AutomationEvents.LiveRegionChanged);
        };
        var summon = new TextBlock { Text = XLSummonDescription, TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 3, 0, 0) };
        summon.SetResourceReference(TextBlock.ForegroundProperty,
            xlSummonHotkey?.RegistrationError == null ? "HabitMuted" : "GeuttunBrushStatusAttention");
        AutomationProperties.SetName(summon, "그뚠뎃 호출 단축키: " + XLSummonDescription);
        return new StackPanel { Margin = new Thickness(0, 2, 0, 3), Children =
        {
            new WrapPanel { Children = { label, selector } }, error, summon
        }};
    }
}
