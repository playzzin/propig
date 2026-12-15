using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ProPig.Habits;

internal sealed partial class NativeWeatherPanel : StackPanel, IDisposable
{
    private static readonly CultureInfo Korean = CultureInfo.GetCultureInfo("ko-KR");
    private static readonly Dictionary<string, ImageSource> Artwork = new(StringComparer.Ordinal);
    private readonly NativeWeatherForecast source;
    private readonly string? account;
    private readonly FirebaseHabits? weatherAccount;
    private readonly Func<bool>? accountReady;
    private readonly ComboBox cities;
    private readonly Button retry;
    private readonly Border currentIcon = IconPlate(32);
    private readonly TextBlock currentDegrees = Label(size: 23), currentSummary = Label(size: 11, resource: "HabitMuted"),
        heading = Label("7일 예보", 13), status = Label(size: 11, resource: "HabitMuted");
    private readonly StackPanel current, forecastSection;
    private readonly DockPanel conditions, update;
    private readonly Expander info;
    private readonly bool hasClock;
    private readonly UniformGrid week = new() { Rows = 1, Columns = 7, Margin = new Thickness(0, 2, 0, 4) };
    private NativeWeatherForecast.City city;
    private NativeWeatherForecast.Reading? reading, paintedReading;
    private NativeWeatherForecast.Hour? paintedHour;
    private DateOnly? paintedDay;
    private DateTimeOffset retryAt;
    private string message = "", preferenceNotice = "";
    private CancellationTokenSource? request;
    private CancellationTokenSource? preferenceRequest;
    private DateTimeOffset preferenceDue, preferenceAllowed;
    private int preferenceRetrySeconds = 20;
    private bool unsavedSelection;
    private bool paused = true, disposed, enabled = true, failed, loading;

    internal NativeWeatherPanel(string dataDirectory, string? account, FirebaseHabits? weatherAccount = null,
        Func<bool>? accountReady = null, FrameworkElement? clockHeader = null)
    {
        source = new(dataDirectory);
        this.account = account;
        this.weatherAccount = weatherAccount;
        this.accountReady = accountReady;
        hasClock = clockHeader != null;
        city = source.ReadCity(account, out var pending);
        if (pending) preferenceNotice = "이 PC에 저장됨 · 지역 동기화 대기";
        cities = new ComboBox
        {
            ItemsSource = NativeWeatherForecast.Cities,
            SelectedItem = city,
            MinWidth = 78, MinHeight = 26, VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 3)
        };
        cities.SetResourceReference(StyleProperty, "WidgetWeatherCities");
        AutomationProperties.SetName(cities, "예보 지역");
        cities.SelectionChanged += SelectCity;

        currentDegrees.FontWeight = FontWeights.SemiBold;
        var readingText = new StackPanel { Margin = new Thickness(6, 0, 0, 0), Children = { currentDegrees, currentSummary } };
        current = new StackPanel { Orientation = Orientation.Horizontal, Children = { currentIcon, readingText } };
        heading.FontWeight = FontWeights.SemiBold;
        AutomationProperties.SetHeadingLevel(heading, AutomationHeadingLevel.Level2);
        var units = Label("최고 / 최저 (°C)", 11, "HabitMuted");
        DockPanel.SetDock(units, Dock.Right);
        var legend = new DockPanel { Children = { units, heading } };
        forecastSection = new StackPanel { Margin = new Thickness(0, 7, 0, 0), Children = { legend, week, DayDetails() } };
        AutomationProperties.SetAutomationId(status, "WeatherLastReceipt");

        retry = new Button { MinHeight = 25, Padding = new Thickness(7, 2, 7, 2), FontSize = 11,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) };
        retry.SetResourceReference(StyleProperty, "HabitButton");
        retry.Click += RetryClicked;
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        DockPanel.SetDock(retry, Dock.Right);
        update = new DockPanel { Margin = new Thickness(0, 4, 0, 0), Children = { retry, status } };

        info = new Expander
        {
            Header = Label("예보 정보", 11, "HabitMuted"),
            Margin = new Thickness(0, 2, 0, 0),
            Content = Label("정오에 가장 가까운 예보와 시간별 최고·최저 기온, 최대 강수확률입니다.\n독일 기상청(DWD) · Bright Sky · CC BY 4.0 (creativecommons.org/licenses/by/4.0/)", 11, "HabitMuted")
        };
        conditions = new DockPanel();
        if (clockHeader != null)
        {
            var overview = new Grid();
            overview.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
            overview.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            var summary = new StackPanel { Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            cities.Margin = new Thickness(0, 0, 0, 2);
            cities.HorizontalAlignment = HorizontalAlignment.Right;
            summary.Children.Add(cities);
            summary.Children.Add(current);
            conditions.Children.Add(summary);
            Grid.SetColumn(conditions, 1);
            overview.Children.Add(clockHeader);
            overview.Children.Add(conditions);
            var hero = new Border { Child = overview, Padding = new Thickness(10, 8, 10, 8),
                CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1) };
            hero.SetResourceReference(Border.BackgroundProperty, "HabitWidgetSurface");
            hero.SetResourceReference(Border.BorderBrushProperty, "HabitLine");
            Children.Add(hero);
        }
        else
        {
            DockPanel.SetDock(cities, Dock.Right);
            conditions.Children.Add(cities);
            conditions.Children.Add(current);
            Children.Add(conditions);
        }
        Children.Add(forecastSection);
        Children.Add(update);
        Children.Add(footer);
        footer.Children.Add(info);
        Paint(DateTimeOffset.UtcNow);
        PaintStatus();
    }

    private readonly DockPanel footer = new();
    internal void AttachCalendarButton(Button button)
    {
        DockPanel.SetDock(button, Dock.Right);
        footer.Children.Insert(0, button);
    }

    private bool Ready => !disposed && !paused && enabled;

    internal void ApplyPresentation(DesktopWidgetPlacement value)
    {
        var showCurrent = value.IsVisible("weather");
        var showForecast = value.IsVisible("forecast");
        current.Visibility = showCurrent ? Visibility.Visible : Visibility.Collapsed;
        forecastSection.Visibility = showForecast ? Visibility.Visible : Visibility.Collapsed;
        enabled = showCurrent || showForecast;
        conditions.Visibility = update.Visibility = info.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
        Visibility = enabled || hasClock ? Visibility.Visible : Visibility.Collapsed;
        if (!enabled)
        {
            CancelRequest();
            CancelPreference();
        }
        else if (Ready) Refresh(DateTimeOffset.UtcNow);
    }

    internal void Refresh(DateTimeOffset now)
    {
        if (disposed) return;
        paused = false;
        if (!enabled) return;
        RefreshPreference(now);
        Paint(now);
        if (request == null && now >= retryAt && (failed || reading == null || !NativeWeatherForecast.IsFresh(reading, now)))
            _ = LoadAsync(now, manual: false);
    }

    internal void Pause()
    {
        paused = true;
        CancelRequest();
        CancelPreference();
    }

    private void CancelRequest()
    {
        var active = request;
        request = null;
        active?.Cancel();
        if (!loading) return;
        loading = false;
        message = failed ? errorMessage : "";
        PaintStatus();
    }

    private string errorMessage = "";

    private void SelectCity(object sender, SelectionChangedEventArgs args)
    {
        if (cities.SelectedItem is NativeWeatherForecast.City next) SelectForecastCity(next);
    }

    internal NativeWeatherForecast.City CurrentCity => city;
    internal event Action? ForecastCityChanged;

    internal bool SelectForecastCity(NativeWeatherForecast.City next, bool requireSave = false)
    {
        if (disposed) return false;
        if (next == city) return true;
        CancelPreference();
        SaveSelection(next);
        if (requireSave && unsavedSelection)
        {
            unsavedSelection = false;
            return false;
        }
        ShowCity(next);
        return true;
    }

    private void SaveSelection(NativeWeatherForecast.City next)
    {
        unsavedSelection = !source.SaveCity(account, next, weatherAccount?.ResetGeneration(account));
        preferenceNotice = unsavedSelection ? "이 위젯에서만 지역을 변경했습니다." :
            weatherAccount == null ? "" : "이 PC에 저장됨 · 지역 동기화 대기";
        preferenceDue = DateTimeOffset.UtcNow.AddSeconds(1);
        preferenceRetrySeconds = 20;
    }

    private void ShowCity(NativeWeatherForecast.City next)
    {
        CancelRequest();
        city = next;
        selectedDate = null;
        cities.SelectedItem = next; // The selection event sees the updated city and does not enqueue a write.
        reading = null;
        retryAt = default;
        errorMessage = message = "";
        failed = false;
        var now = DateTimeOffset.UtcNow;
        Paint(now);
        PaintStatus();
        if (Ready) _ = LoadAsync(now, manual: false);
        ForecastCityChanged?.Invoke();
    }

    private void RetryClicked(object sender, RoutedEventArgs args)
    {
        if (Ready && unsavedSelection) SaveSelection(city);
        if (Ready && preferenceNotice.Length != 0)
        {
            preferenceDue = default;
            RefreshPreference(DateTimeOffset.UtcNow);
            PaintStatus();
        }
        if (Ready && request == null) _ = LoadAsync(DateTimeOffset.UtcNow, manual: true);
    }

    private bool CanSyncPreference => Ready && !unsavedSelection && account != null && weatherAccount?.Uid == account && accountReady?.Invoke() == true;

    private void CancelPreference()
    {
        var previous = preferenceRequest;
        preferenceRequest = null;
        previous?.Cancel();
    }

    private void RefreshPreference(DateTimeOffset now)
    {
        if (!CanSyncPreference) { CancelPreference(); return; }
        if (preferenceRequest != null || now < preferenceDue || now < preferenceAllowed) return;
        preferenceAllowed = now.AddSeconds(8);
        _ = SyncPreference();
    }

    private async Task SyncPreference()
    {
        using var operation = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        preferenceRequest = operation;
        bool Current() => preferenceRequest == operation && !operation.IsCancellationRequested && CanSyncPreference;
        try
        {
            var local = await Task.Run(() => source.ReadPreference(account), operation.Token);
            if (!Current()) return;
            var station = await weatherAccount!.SyncWeatherPreferenceAsync(account!, local, Current,
                () => source.ReadPreference(account).Matches(local), operation.Token);
            if (!Current()) return;
            var saved = await Task.Run(() => source.AcceptAccountStation(account!, local, station, operation.Token), operation.Token);
            if (!Current()) return;
            preferenceDue = saved.Pending ? DateTimeOffset.UtcNow : DateTimeOffset.UtcNow.AddMinutes(5);
            preferenceRetrySeconds = 20;
            preferenceNotice = saved.Pending ? "이 PC에 저장됨 · 지역 동기화 대기" : "";
            if (NativeWeatherForecast.KnownCity(saved.Station) is { } chosen && chosen != city) ShowCity(chosen);
        }
        catch (OperationCanceledException) when (preferenceRequest != operation || !CanSyncPreference) { }
        catch (Exception error) when (error is HttpRequestException or IOException or UnauthorizedAccessException or JsonException or
            InvalidOperationException or OperationCanceledException or System.Security.Cryptography.CryptographicException)
        {
            if (preferenceRequest != operation || !CanSyncPreference) return;
            preferenceDue = DateTimeOffset.UtcNow.AddSeconds(preferenceRetrySeconds);
            preferenceRetrySeconds = Math.Min(preferenceRetrySeconds * 2, 300);
            preferenceNotice = "계정의 예보 지역을 동기화하지 못했습니다. 이 PC의 지역을 사용합니다.";
        }
        finally
        {
            if (preferenceRequest == operation) preferenceRequest = null;
            if (!disposed) PaintStatus();
        }
    }

    private async Task LoadAsync(DateTimeOffset now, bool manual)
    {
        if (!Ready || request != null) return;
        var requested = city;
        using var pending = new CancellationTokenSource();
        request = pending;
        loading = true;
        message = reading == null ? "예보를 불러오는 중입니다." : "예보를 갱신하는 중입니다.";
        PaintStatus();
        try
        {
            var cached = await Task.Run(() => source.ReadCache(requested, now), pending.Token);
            if (request != pending) return;
            if (cached != null) AcceptReading(cached);
            if (reading != null && !manual && !failed && NativeWeatherForecast.IsFresh(reading, now))
            {
                message = "";
                return;
            }
            message = reading == null ? "예보를 불러오는 중입니다." : "예보를 갱신하는 중입니다.";
            Paint(now);
            PaintStatus();
            var result = await source.FetchAsync(requested, now, pending.Token);
            if (request != pending) return;
            AcceptReading(result);
            retryAt = default;
            failed = false;
            message = errorMessage = "";
        }
        catch (OperationCanceledException) when (pending.IsCancellationRequested) { }
        catch (Exception error) when (error is HttpRequestException or IOException or JsonException or OperationCanceledException)
        {
            if (request != pending) return;
            failed = true;
            retryAt = DateTimeOffset.UtcNow.AddMinutes(15);
            var offline = !NetworkInterface.GetIsNetworkAvailable();
            errorMessage = message = (offline, reading != null) switch
            {
                (true, true) => "오프라인 · 저장된 예보",
                (true, false) => "오프라인입니다. 저장된 예보가 없습니다.",
                (false, true) => "갱신 실패 · 저장된 예보",
                _ => "예보를 불러오지 못했습니다. 저장된 예보가 없습니다."
            };
        }
        finally
        {
            if (request == pending)
            {
                request = null;
                loading = false;
                Paint(DateTimeOffset.UtcNow);
                PaintStatus();
            }
        }
    }

    // A delayed refresh may not supersede a newer receipt or a different city's selection.
    internal bool AcceptReading(NativeWeatherForecast.Reading next)
    {
        if (disposed || next.Station != city.Station || reading != null && next.FetchedAt <= reading.FetchedAt) return false;
        reading = next;
        Paint(DateTimeOffset.UtcNow);
        PaintStatus();
        return true;
    }

    private void PaintStatus()
    {
        var updated = reading == null ? "" : "마지막 갱신 " + NativeWeatherForecast.InKorea(reading.FetchedAt).ToString("yyyy.M.d HH:mm", Korean) + " KST";
        var text = string.Join("\n", new[] { message, updated, preferenceNotice }.Where(line => line.Length != 0));
        if (status.Text != text)
        {
            status.Text = text;
            UIElementAutomationPeer.FromElement(status)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }
        var label = failed && !loading ? "예보 다시 시도" : "날씨 새로고침";
        retry.Content = failed && !loading ? "다시 시도" : "새로고침";
        retry.ToolTip = label;
        retry.IsEnabled = !loading;
        AutomationProperties.SetName(retry, label);
    }

    private void Paint(DateTimeOffset now)
    {
        var today = NativeWeatherForecast.KoreanDay(now);
        // Most ticks only update the clock. The forecast content changes when a reading is replaced, the date rolls, or an hour advances.
        var nextHour = reading?.Hours.LastOrDefault(hour => hour.Time <= now) ?? reading?.Hours.FirstOrDefault();
        var currentLabel = nextHour == null ? "현재 날씨" : nextHour.Time > now ? "다음 예보" :
            now - nextHour.Time >= NativeWeatherForecast.HourLength ? "마지막 예보" : "현재 시각 예보";
        var summary = currentLabel + " · " + NativeWeatherForecast.Symbol(nextHour?.Icon).Label;
        if (currentSummary.Text != summary) currentSummary.Text = summary;
        if (!ReferenceEquals(nextHour, paintedHour) || ((Image)currentIcon.Child).Source == null)
        {
            paintedHour = nextHour;
            var symbol = NativeWeatherForecast.Symbol(nextHour?.Icon);
            PaintIcon(currentIcon, symbol);
            currentDegrees.Text = Value(nextHour?.Temperature, "°");
            AutomationProperties.SetName(currentDegrees, "예보 기온 " + Description(nextHour?.Temperature, "°"));
        }
        if (paintedDay == today && ReferenceEquals(reading, paintedReading)) return;
        paintedDay = today;
        paintedReading = reading;
        var outlook = NativeWeatherForecast.Describe(reading, now);
        heading.Text = outlook.Archived ? "저장된 7일 예보" : "7일 예보";
        AutomationProperties.SetName(week, heading.Text);
        RenderDays(outlook.Days, today);
    }

    private static Border IconPlate(double size) => new()
    {
        Child = new Image { Width = size, Height = size, Stretch = Stretch.Uniform },
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        CornerRadius = new CornerRadius(4)
    };

    private static void PaintIcon(Border plate, (string Label, string Artwork) symbol)
    {
        var icon = (Image)plate.Child;
        icon.Source = FindArtwork(symbol.Artwork);
        AutomationProperties.SetName(icon, symbol.Label);
        // The no-data artwork has dark lettering. The forecast artwork has pale shapes.
        if (symbol.Artwork == "not-available") plate.ClearValue(Border.BackgroundProperty);
        else plate.SetResourceReference(Border.BackgroundProperty, "WidgetWeatherIconBackground");
    }

    private static string Value(double? value, string unit) =>
        value is { } amount ? Math.Floor(amount + .5).ToString("0", Korean) + unit : "—";
    private static string Description(double? value, string unit) => value == null ? "자료 없음" : Value(value, unit);

    private static TextBlock Label(string text = "", double size = 12, string resource = "HabitText")
    {
        var label = new TextBlock { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap };
        label.SetResourceReference(TextBlock.ForegroundProperty, resource);
        return label;
    }

    private static TextBlock CenterLabel(string text, double size, string resource = "HabitText")
    {
        var label = Label(text, size, resource);
        label.TextAlignment = TextAlignment.Center;
        label.TextWrapping = TextWrapping.NoWrap;
        return label;
    }

    private static ImageSource? FindArtwork(string artwork)
    {
        lock (Artwork)
        {
            if (Artwork.TryGetValue(artwork, out var saved)) return saved;
            try
            {
                var image = new BitmapImage();
                image.BeginInit();
                image.UriSource = new Uri("pack://application:,,,/ProPig.Habits;component/Assets/Weather/" + artwork + ".png");
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.EndInit();
                image.Freeze();
                Artwork.Add(artwork, image);
                return image;
            }
            catch (Exception error) when (error is IOException or InvalidOperationException or NotSupportedException) { return null; }
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        cities.SelectionChanged -= SelectCity;
        retry.Click -= RetryClicked;
        Pause();
    }
}
