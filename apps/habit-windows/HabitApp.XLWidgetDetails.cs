using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;

namespace ProPig.Habits;

internal sealed partial class HabitApp
{
    private void AddXLWidgetDetails(ProPigWindow owner, WidgetSettingsPanel panel, WidgetEntry entry,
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
            case "market": panel.SetSpecificContent(MarketSettings()); break;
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

        FrameworkElement MarketSettings()
        {
            var list = Text("", 12, Muted);
            list.TextWrapping = TextWrapping.Wrap;
            var cache = NativeMarketSnapshot.Cache(firebase.DataDirectory, uid);
            void Refresh()
            {
                try
                {
                    var snapshot = cache.ReadOrUpdate(() => new(), inspect: NativeMarketSnapshot.VerifyCache);
                    list.Text = snapshot.Watchlist.Length == 0 ? "저장된 관심 종목이 없어요." :
                        string.Join(" · ", snapshot.Watchlist.Select(item => item.Name));
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
                {
                    list.Text = "관심 종목을 읽지 못했어요.";
                }
            }
            panel.RefreshDetails = Refresh;
            var destination = new ContentControl();
            void Open(string section)
            {
                if (!current()) return;
                destination.Content = null;
                var host = new ContentControl { Height = 425, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    VerticalContentAlignment = VerticalAlignment.Stretch };
                var native = new NativeMarket(owner, firebase, uid, createWidgetSession, ReconnectWorkspace);
                var detailPane = new StackPanel { Children = { LayoutButton("‹ 설정으로", () =>
                {
                    destination.Content = null;
                    Refresh();
                }), host } };
                destination.Content = detailPane;
                native.OpenInlineSettings(host, section, () => current() && ReferenceEquals(destination.Content, detailPane));
                host.BringIntoView();
            }
            var actions = new WrapPanel { Children =
            {
                LayoutButton("관심 종목 보기", () => Open("search")),
                LayoutButton("시세 연결 설정", () => Open("settings"))
            } };
            return new StackPanel { Children = { Text("관심 종목", 14), list, actions, destination } };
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
