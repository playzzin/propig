using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;

namespace ProPig.Habits;

internal sealed partial class HabitApp
{
    private void AddXLWidgetDetails(WidgetSettingsPanel panel, WidgetEntry entry,
        NativeWeatherForecast weather, string? uid, Func<bool> current, Action<WidgetOptionEdit> remember)
    {
        switch (entry.Id)
        {
            case "clock": panel.SetSpecificContent(WeatherPicker()); break;
            case "system":
            case "usage":
                var connect = LayoutButton("이 PC 연결 설정", () => OpenExistingConnection(entry));
                AutomationProperties.SetAutomationId(connect, "XLWidgetConnection");
                panel.SetSpecificContent(connect);
                break;
        }

        NativeWeatherPanel? WeatherView() => WidgetWindow(entry)?.Content is ContentControl { Content: LocalPcWidgetView local }
            ? local.Weather : null;

        NativeWeatherForecast.City City() => WeatherView()?.CurrentCity ?? weather.ReadCity(uid);

        bool SetCity(NativeWeatherForecast.City next)
        {
            if (!current()) return false;
            var saved = WeatherView() is { } live ? live.SelectForecastCity(next, requireSave: true) :
                weather.SaveCity(uid, next, uid == null ? null : firebase.ResetGeneration(uid));
            if (!saved) throw new IOException("예보 지역을 저장하지 못했어요.");
            ScheduleWidgetTabRefresh();
            return true;
        }

        FrameworkElement WeatherPicker()
        {
            var picker = WidgetSettingsPanel.CompactPicker("예보 지역");
            picker.ItemsSource = NativeWeatherForecast.Cities;
            picker.DisplayMemberPath = nameof(NativeWeatherForecast.City.Name);
            bool refreshing = false;
            void Refresh()
            {
                refreshing = true;
                try { picker.SelectedItem = City(); }
                finally { refreshing = false; }
            }
            panel.RefreshDetails = Refresh;
            picker.SelectionChanged += (_, _) =>
            {
                if (refreshing || picker.SelectedItem is not NativeWeatherForecast.City next) return;
                var before = City();
                if (before == next) return;
                void Change()
                {
                    if (SetCity(next)) remember(new("예보 지역을 바꿨어요",
                        () => City() == next && SetCity(before), () => City() == before && SetCity(next)));
                }
                if (panel.RunChange is { } run) run(Change);
                else Change();
            };
            Refresh();
            var label = Text("예보 지역", 12);
            AutomationProperties.SetLabeledBy(picker, label);
            return new StackPanel { Children = { label, picker } };
        }
    }

    private void OpenExistingConnection(WidgetEntry entry)
    {
        OpenManagedWidget(entry, activate: true);
        if (WidgetWindow(entry) is not ProPigWindow window) return;
        window.RevealWidget();
        _ = window.Dispatcher.InvokeAsync(() =>
        {
            if (window.Content is not ContentControl body || !window.IsVisible) return;
            if (body.Content is LocalPcWidgetView local) local.OpenSettings();
            else if (body.Content is NativeUsage usage) usage.OpenSettings();
        }, DispatcherPriority.Loaded);
    }
}
