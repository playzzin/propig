using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace ProPig.Habits;

internal sealed partial class NativeWeatherPanel
{
    private DateOnly? selectedDate;
    private readonly TextBlock selectedTitle = Label(size: 13), selectedText = Label(size: 12);
    private readonly NativeInformationGroup dayDetails = new() { Visibility = Visibility.Collapsed };

    private Border DayDetails()
    {
        week.PreviewKeyDown += (_, e) =>
        {
            if (Keyboard.Modifiers != ModifierKeys.None || Keyboard.FocusedElement is not Button focus) return;
            var cells = week.Children.OfType<ForecastCell>().ToArray();
            var index = Array.FindIndex(cells, c => c.IsAncestorOf(focus));
            if (index < 0) return;
            if (e.Key is Key.Left or Key.Right)
            {
                cells[(index + (e.Key == Key.Right ? 1 : -1) + cells.Length) % cells.Length].FocusDay();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape && selectedDate is { } selected)
            {
                ToggleDay(selected);
                e.Handled = true;
            }
        };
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
        selectedTitle.Text = selected == null ? "" : selected.Date.ToString("M월 d일 dddd", Korean) +
            (selected.Icon == null ? "" : "  ·  " + NativeWeatherForecast.Symbol(selected.Icon).Label);
        if (selected == null) { selectedText.Text = ""; return; }
        string text = HourlySummary(selected);
        if (selectedText.Text == text) return;
        selectedText.Text = text;
        UIElementAutomationPeer.FromElement(selectedText)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private static string HourlySummary(NativeWeatherForecast.Day day)
    {
        if (day.Hours.Length == 0) return "이 날짜의 예보 자료가 없습니다.";
        static string At(NativeWeatherForecast.Hour hour) => NativeWeatherForecast.InKorea(hour.Time).ToString("tt h시", Korean);
        var peak = day.Hours.FirstOrDefault(hour => hour.Rain > 0 && hour.Rain == day.Rain);
        if (peak != null)
            return $"{At(peak)} 강수확률 {Description(peak.Rain,"%")}" +
                (peak.Temperature is { } temperature ? $"  ·  {Value(temperature,"°")}" : "");
        var samples = day.Hours.Where(h => h.Temperature != null).ToArray();
        var periods = new[] { 9, 15 }.Select(target => samples.MinBy(h => Math.Abs(NativeWeatherForecast.InKorea(h.Time).Hour - target)))
            .OfType<NativeWeatherForecast.Hour>().Distinct().Select(h => $"{At(h)} {Value(h.Temperature,"°")}");
        return string.Join("  ·  ", periods.Append("강수확률 " + Description(day.Rain,"%")));
    }

    private sealed class ForecastCell : Border
    {
        internal DateOnly Date { get; }
        internal NativeWeatherForecast.Day? Day { get; private set; }
        private readonly TextBlock title = CenterLabel("", 11),
            high = CenterLabel("", 12, "GeuttunBrushWarning"), low = CenterLabel("", 12, "GeuttunBrushInfo");
        private readonly Border icon = IconPlate(22);
        private readonly Button button = new() { Margin = new(0), Padding = new(0, 4, 0, 4), MinWidth = 0 };
        private readonly string fullDate;
        internal void FocusDay() => button.Focus();
        internal ForecastCell(DateOnly value, Action<DateOnly> toggle)
        {
            Date = value;
            fullDate = value.ToString("M월 d일 dddd", Korean);
            Margin = new(1, 0, 1, 0);
            title.FontWeight = FontWeights.SemiBold;
            button.SetResourceReference(StyleProperty, "HabitButton");
            var degrees = new StackPanel { Orientation = Orientation.Horizontal,
                Children = { high, CenterLabel(" / ", 10, "HabitMuted"), low } };
            var fit = new Viewbox { StretchDirection = StretchDirection.DownOnly, Child = degrees, Margin = new Thickness(1,1,1,0) };
            button.Content = new StackPanel { Children = { title, icon, fit } };
            button.Click += (_, _) => toggle(Date);
            Child = button;
            AutomationProperties.SetName(this, fullDate);
            AutomationProperties.SetAutomationId(button, "WeatherForecastDay-" + value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        }

        internal void Set(NativeWeatherForecast.Day next, DateOnly today, DateOnly? selected)
        {
            Day = next;
            var isToday = Date == today;
            title.Text = isToday ? "• 오늘" : Date.ToString("ddd", Korean);
            title.SetResourceReference(TextBlock.ForegroundProperty, isToday ? "HabitMint" : "HabitText");
            var symbol = NativeWeatherForecast.Symbol(next.Icon);
            PaintIcon(icon, symbol);
            high.Text = Value(next.High, "°"); low.Text = Value(next.Low, "°");
            AutomationProperties.SetName(high, "최고 기온 " + Description(next.High, "°"));
            AutomationProperties.SetName(low, "최저 기온 " + Description(next.Low, "°"));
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
            button.BorderThickness = new(0,0,0,2);
            button.SetResourceReference(Button.BorderBrushProperty, active ? "HabitMint" : "HabitWidgetSurface");
            button.SetResourceReference(Button.BackgroundProperty, active ? "GeuttunBrushAccentSoft" : "HabitWidgetSurface");
            AutomationProperties.SetItemStatus(button,active ? "선택됨" : "");
            AutomationProperties.SetName(button, fullDate + (active ? " 상세 접기" : " 상세 보기"));
        }
    }
}
