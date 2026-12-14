using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using ProPig.Habits;

internal static class WidgetChromePolishChecks
{
    internal static bool TryRun(string[] args)
    {
        if (args is ["--widget-chrome-polish"]) Run();
        else if (args is ["--widget-chrome-polish-child"]) DesktopLayerChecks.RunSta(CheckChrome);
        else return false;
        return true;
    }
    internal static void Run() => DesktopLayerChecks.RunOnFixtureDesktop("--widget-chrome-polish-child");
    private static void CheckChrome()
    {
        if (!DesktopLayerChecks.OnFixtureDesktop()) throw new InvalidOperationException("Private desktop required.");
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new() { Source = new Uri("pack://application:,,,/ProPig.Habits;component/HabitTheme.xaml") });
        _ = new WidgetThemeResources(app);
        var host = new ProPigWindow("Fixture", 280, 320);
        var second = new Window { Width = 60, Height = 60, ShowInTaskbar = false };
        var placement = JsonSerializer.Deserialize<DesktopWidgetPlacement>("""{"Window":{"OpacityPercent":85}}""")!;
        foreach (var entry in WidgetEntry.All.Where(x => x.HasOfflineRecords))
        {
            var saved = new DesktopWidgetPlacement();
            Check(!entry.OpensCompactRecords(saved, "fixture") && entry.OpensCompactRecords(saved, null), "New full workspaces and guests keep their entry paths.");
            saved.Width = 400;
            Check(entry.OpensCompactRecords(saved, "fixture"), "Small signed-in workspaces must open into quick entry.");
            saved.Window = saved.Window with { CompactRecords = false };
            Check(!entry.OpensCompactRecords(saved, "fixture") && entry.OpensCompactRecords(saved, null), "Explicit full view wins on small screens and cannot expose account records to guests.");
            saved.Width = 900;
            saved.Window = saved.Window with { CompactRecords = true };
            Check(entry.OpensCompactRecords(saved, "fixture"), "Explicit compact view survives a larger window.");
        }
        int settingsCalls = 0;
        foreach (var entry in LegacyWidgetFixtures.Catalog.Listed.Append(WidgetEntry.DetachedMemo))
        {
            var options = WidgetDisplayMode.For(entry.Id);
            foreach (var mode in options)
            {
                var sample = new DesktopWidgetPlacement();
                sample.SetVisible("future-part",false);
                sample.SetVisible("memo-editor-status",false);
                foreach (var part in mode.Managed(entry.Id)) sample.SetVisible(part.Key,!mode.Hidden.Contains(part.Key));
                Check(mode.Hidden.All(k=>WidgetPresentation.Parts(entry.Id).Any(p=>p.Key==k)) &&
                    options.Single(x=>x.Matches(entry.Id,sample))==mode && !sample.IsVisible("future-part") &&
                    !sample.IsVisible("memo-editor-status"),"View modes only affect the intended registered parts.");
            }
        }
        try
        {
            host.UseWidgetFrame();
            host.AddWidgetMenu(WidgetEntry.ForSurface(DesktopSurface.Clock), () => {}, _ => settingsCalls++, () => {}, () => {},
                _ => {}, () => [], () => {}, change => { placement.Window = change(placement.Window); host.ApplyPresentation(placement); });
            host.ApplyPresentation(placement);
            host.Show();
            host.UpdateLayout();
            void Pump() => app.Dispatcher.Invoke(() => {}, DispatcherPriority.ApplicationIdle);
            Pump();
            var handle = new WindowInteropHelper(host).Handle;
            var control = (WidgetCharacterButton)host.Template.FindName("SettingsButton", host);
            var image = (Image)control.Template.FindName("Character", control);
            var gear = (FrameworkElement)control.Template.FindName("Gear", control);
            Check(control.IsVisible && control.ActualWidth >= 26 && image.IsVisible && image.Source?.Width > 0 && !gear.IsVisible,
                "The compact title must present a single accessible character button with real artwork.");
            control.Command.Execute(null);
            Check(settingsCalls == 1 && AutomationProperties.GetAutomationId(control) == "WidgetCharacterSettings", "The character must open display settings.");
            placement.Window = placement.Window with { HideHeaderCharacter = true };
            host.ApplyPresentation(placement); Pump();
            Check(!image.IsVisible && gear.IsVisible, "Hiding the character must retain the settings gear at the same position.");
            var menu = host.ContextMenu.Items.OfType<MenuItem>().Single(x => AutomationProperties.GetAutomationId(x) == "WidgetTransparencyMenu");
            var items = menu.Items.OfType<MenuItem>().ToArray();
            foreach (var opacity in ProPigWindow.OpacityStops)
            {
                var item = items.Single(x => AutomationProperties.GetAutomationId(x) == "WidgetTransparency" + (100-opacity));
                item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); Pump();
                Check(item.IsChecked && placement.Window.OpacityPercent == opacity && !host.PassesPointerInput &&
                    Alpha(handle) == (int)Math.Round(255 * opacity / 100d), "Quick transparency must change the actual HWND without changing hit testing.");
            }
            var focus = items.Single(x => AutomationProperties.GetAutomationId(x) == "WidgetOpaqueWhileActive");
            focus.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            second.Show(); second.Activate(); Pump();
            Check(Alpha(handle) == 140 && !host.IsActive, "Unfocused widget must keep its chosen transparency.");
            host.Activate(); Pump();
            Check(host.IsActive && Alpha(handle) == 255 && placement.Window.OpacityPercent == 55, "Focused widget must clear without overwriting the saved transparency.");
            var idle = items.Single(x => AutomationProperties.GetAutomationId(x) == "WidgetDimWhenIdle");
            idle.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); Pump();
            second.Activate(); Pump();
            Check(host.IsWidgetIdle && Alpha(handle) == 61 && placement.Window.OpacityPercent == 55 &&
                ((Button)host.Template.FindName("WidgetActionButton",host)).Opacity==0,"Idle mode only dims the inactive window.");
            host.SetHoverDim(true); Pump();
            Check(!host.IsWidgetIdle && Alpha(handle)==140,"Hovering restores the original opacity.");
            host.SetHoverDim(false); host.SetWidgetMenuActive(true); Pump();
            Check(!host.IsWidgetIdle && Alpha(handle)==255,"A widget menu temporarily restores contrast without activation.");
            host.SetWidgetMenuActive(false); Pump();
            Check(host.IsWidgetIdle && !host.IsActive && Alpha(handle)==61,"The selected opacity returns after closing the menu.");
            Check(!ProPigWindow.WithIdleDim(new(DimOnHover:true),true).DimOnHover,"Opposite hover behaviours cannot both be enabled.");
            var roundTrip = JsonSerializer.Deserialize<DesktopWidgetPlacement>(JsonSerializer.Serialize(placement))!;
            Check(roundTrip.Window == placement.Window, "New options must survive a round trip.");
            second.Activate(); Pump();
            host.ChromeAppearance = host.ChromeAppearance with { HighContrast = true }; Pump();
            Check(Alpha(handle) == 255 && gear.IsVisible, "High contrast takes priority.");
        }
        finally { second.Close(); host.Close(); app.Shutdown(); }
    }

    private static int Alpha(nint hwnd) => GetLayeredWindowAttributes(hwnd, out _, out var alpha, out var flags) && (flags & 2) != 0 ? alpha : 255;
    [DllImport("user32.dll")]
    private static extern bool GetLayeredWindowAttributes(nint hwnd, out uint key, out byte alpha, out uint flags);
    private static void Check(bool result, string message) { if (!result) throw new InvalidDataException(message); }
}
