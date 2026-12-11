using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;

namespace ProPig.Habits;

internal sealed partial class NativeWeatherPanel
{
    private DateOnly? selectedDate;
    private readonly TextBlock selectedTitle = Label(size: 13), selectedText = Label(size: 12);
    private readonly NativeInformationGroup dayDetails = new() { Visibility = Visibility.Collapsed };

    private Border DayDetails()
    {
        selectedTitle.FontWeight = FontWeights.SemiBold;
        selectedTitle.SetResourceReference(TextBlock.ForegroundProperty, "HabitMint");
        selectedText.Margin = new Thickness(0, 3, 0, 0);
        dayDetails.CornerRadius = new(8);
        dayDetails.BorderThickness = new(1);
        dayDetails.Padding = new(9, 6, 9, 7);
        dayDetails.SetResourceReference(Border.BackgroundProperty, "HabitWidgetSurface");
        dayDetails.SetResourceReference(Border.BorderBrushProperty, "HabitLine");
        dayDetails.Child = new StackPanel { Children = { selectedTitle, selectedText } };
        AutomationProperties.SetAutomationId(dayDetails, "WeatherForecastDetail");
        AutomationProperties.SetName(dayDetails, "선택한 날의 예보");
        AutomationProperties.SetAutomationId(selectedText, "WeatherForecastDetailText");
        AutomationProperties.SetLiveSetting(selectedText, AutomationLiveSetting.Polite);
        return dayDetails;
    }

    private void RenderDays(NativeWeatherForecast.Day[] days, DateOnly today)
    {
        if (!days.Any(day => day.Date == selectedDate)) selectedDate = null;
        // Keep the same Button on a new receipt to preserve keyboard focus.
        if (!week.Children.OfType<ForecastCell>().Select(cell => cell.Date).SequenceEqual(days.Select(day => day.Date)))
        {
            week.Children.Clear();
            foreach (var day in days) week.Children.Add(new ForecastCell(day.Date, ToggleDay));
        }
        for (int i = 0; i < days.Length; i++) ((ForecastCell)week.Children[i]).Set(days[i], today, selectedDate);
        ShowDay();
    }

    private void ToggleDay(DateOnly day)
    {
        if (disposed) return;
        selectedDate = selectedDate == day ? null : day;
        foreach (ForecastCell cell in week.Children) cell.Select(selectedDate);
        ShowDay();
    }

    private void ShowDay()
    {
        var selected = week.Children.OfType<ForecastCell>().FirstOrDefault(cell => cell.Date == selectedDate)?.Day;
        dayDetails.Visibility = selected == null ? Visibility.Collapsed : Visibility.Visible;
        selectedTitle.Text = selected == null ? "" : selected.Date.ToString("M월 d일 dddd", Korean) + " 예보";
        if (selected == null) { selectedText.Text = ""; return; }
        string text = selected.Icon == null && selected.High == null && selected.Low == null && selected.Rain == null
            ? "이 날짜의 예보 자료가 없습니다."
            : (selected.Icon == null ? "날씨 상태 미제공" : NativeWeatherForecast.Symbol(selected.Icon).Label) +
                "  ·  최고 " + Description(selected.High, "°") + "  ·  최저 " + Description(selected.Low, "°") +
                "\n최대 강수확률 " + Description(selected.Rain, "%");
        if (selectedText.Text == text) return;
        selectedText.Text = text;
        UIElementAutomationPeer.FromElement(selectedText)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private sealed class ForecastCell : Border
    {
        internal DateOnly Date { get; }
        internal NativeWeatherForecast.Day? Day { get; private set; }
        private readonly TextBlock title = CenterLabel("", 11), date = CenterLabel("", 10, "HabitMuted"),
            high = CenterLabel("", 11, "GeuttunBrushWarning"), low = CenterLabel("", 11, "GeuttunBrushInfo"),
            rain = CenterLabel("", 10, "HabitMuted");
        private readonly Border icon = IconPlate(22);
        private readonly Button button = new() { Margin = new(0), Padding = new(0, 4, 0, 4), MinWidth = 0 };
        private readonly string fullDate;
        private bool isToday;
        internal ForecastCell(DateOnly value, Action<DateOnly> toggle)
        {
            Date = value;
            fullDate = value.ToString("M월 d일 dddd", Korean);
            Margin = new(1, 0, 1, 0);
            title.FontWeight = FontWeights.SemiBold;
            date.Text = value.ToString("M/d", Korean);
            button.SetResourceReference(StyleProperty, "HabitButton");
            button.Content = new StackPanel { Children = { title, date, icon, high, low, rain } };
            button.Click += (_, _) => toggle(Date);
            Child = button;
            AutomationProperties.SetName(this, fullDate);
            AutomationProperties.SetAutomationId(button, "WeatherForecastDay-" + value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        }

        internal void Set(NativeWeatherForecast.Day next, DateOnly today, DateOnly? selected)
        {
            Day = next;
            isToday = Date == today;
            title.Text = isToday ? "오늘" : Date.ToString("ddd", Korean);
            title.SetResourceReference(TextBlock.ForegroundProperty, isToday ? "HabitMint" : "HabitText");
            var symbol = NativeWeatherForecast.Symbol(next.Icon);
            PaintIcon(icon, symbol);
            high.Text = Value(next.High, "°"); low.Text = Value(next.Low, "°"); rain.Text = Value(next.Rain, "%");
            AutomationProperties.SetName(high, "최고 기온 " + Description(next.High, "°"));
            AutomationProperties.SetName(low, "최저 기온 " + Description(next.Low, "°"));
            AutomationProperties.SetName(rain, "최대 강수확률 " + Description(next.Rain, "%"));
            var help = fullDate + " · " + symbol.Label + " · 최고 " + Description(next.High, "°") +
                " · 최저 " + Description(next.Low, "°") + " · 최대 강수확률 " + Description(next.Rain, "%");
            button.ToolTip = help;
            AutomationProperties.SetHelpText(this, help);
            AutomationProperties.SetHelpText(button, help);
            Select(selected);
        }

        internal void Select(DateOnly? selected)
        {
            bool active = Date == selected;
            button.BorderThickness = new(active ? 2 : 1);
            button.SetResourceReference(Button.BorderBrushProperty, active || isToday ? "HabitMint" : "HabitLine");
            button.SetResourceReference(Button.BackgroundProperty, active ? "GeuttunBrushChromeControlFill" : "HabitWidgetSurface");
            AutomationProperties.SetName(button, fullDate + (active ? " 상세 접기" : " 상세 보기"));
        }
    }
}
