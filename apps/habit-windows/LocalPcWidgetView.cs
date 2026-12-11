using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace ProPig.Habits;

internal sealed partial class LocalPcWidgetView : ScrollViewer, IDisposable
{
    internal static bool Supports(DesktopSurface? surface) =>
        surface is DesktopSurface.Clock or DesktopSurface.System;

    private static readonly CultureInfo Korean = CultureInfo.GetCultureInfo("ko-KR");
    private readonly DesktopSurface surface;
    private readonly Func<string, Task<string>>? execute;
    private readonly Func<bool>? canRun;
    private readonly Func<PcLocalMiraBox>? readMira;
    private readonly StackPanel content = new() { Margin = new Thickness(12, 9, 12, 10) };
    private readonly Dictionary<string, FrameworkElement> parts = new();
    private readonly TextBlock connection = Notice(), result = Notice(), measured = Notice();
    private readonly DispatcherTimer timer;
    private readonly List<Button> commands = [];
    private readonly Dictionary<int, Button> miraKeyButtons = new();
    private readonly TextBlock? clock, seconds, date;
    private readonly NativeWeatherPanel? weatherPanel;
    private readonly Border? calendarCard;
    private readonly Button? calendarToggle;
    internal Func<bool, bool>? SaveCalendarExpanded { get; set; }
    private NativeCalendar? calendar;
    private readonly MiraBoxSkin? skin;
    private readonly StackPanel? miraCommands;
    private readonly Expander? settings;
    private readonly TextBlock? localWarning;
    private ProPigWindow? owner;
    private LocalPcSystem? system;
    private readonly LocalSystemMonitor? systemMonitor;
    private readonly PcMiraBoxDevice.Reader? miraReader;
    private readonly DispatcherTimer? miraChangeTimer;
    private readonly DispatcherTimer? miraAnimationTimer;
    private readonly DispatcherTimer? miraFeedbackTimer;
    private readonly Dictionary<string, BitmapSource[]> miraFrames = new();
    private readonly List<(Image Image, BitmapSource[] Frames)> miraAnimations = [];
    private int miraFrame;
    private FileSystemWatcher? miraWatcher;
    private PcLocalMiraBox? deck;
    private string? miraShape;
    private const int MiraTabsPerPage = 5;
    private int profileOffset, monitorOffset;
    private string? effectiveMonitor;
    private (long Layout, int Index)? keyFeedback;
    private (string? Profile, bool Following) miraSelection;
    private bool disposed;

    internal bool IsRunning { get; private set; }

    internal LocalPcWidgetView(DesktopSurface surface, Func<string, Task<string>>? execute = null,
        Func<bool>? canRun = null, Func<PcLocalMiraBox>? readMira = null, PcMiraBoxDevice.Reader? miraReader = null,
        string? dataDirectory = null, string? account = null, FirebaseHabits? weatherAccount = null)
    {
        this.surface = surface;
        this.execute = execute;
        this.canRun = canRun;
        this.readMira = readMira;
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        Content = content;
        AutomationProperties.SetName(this, "이 PC의 위젯 화면");
        if (PcMiraBoxModel.IsDeck(surface)) localWarning = Notice();
        if (surface == DesktopSurface.Clock)
        {
            Style = (Style)FindResource("HabitScrollViewer");
            HorizontalContentAlignment = HorizontalAlignment.Stretch;
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            clock = Label();
            clock.FontSize = 38;
            clock.FontWeight = FontWeights.SemiBold;
            clock.Margin = new Thickness(0);
            clock.TextWrapping = TextWrapping.NoWrap;
            AutomationProperties.SetName(clock, "한국 표준시");
            date = Label();
            date.FontSize = 12;
            date.Margin = new Thickness(1, 3, 0, 0);
            date.SetResourceReference(TextBlock.ForegroundProperty, "HabitMuted");
            parts.Add("date", date);
            var clockZone = Label("KST");
            clockZone.FontSize = 11;
            clockZone.Margin = new Thickness(0);
            clockZone.SetResourceReference(TextBlock.ForegroundProperty, "HabitMuted");
            seconds = Label();
            seconds.FontSize = 12;
            seconds.Margin = new Thickness(0);
            seconds.SetResourceReference(TextBlock.ForegroundProperty, "HabitMuted");
            AutomationProperties.SetName(seconds, "초");
            var clockDetail = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0),
                Children = { seconds, clockZone } };
            var timeLine = new Viewbox { StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left,
                Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { clock, clockDetail } } };
            var clockHeader = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { timeLine, date } };
            weatherPanel = new NativeWeatherPanel(dataDirectory ?? FirebaseHabits.AppDirectory, account, weatherAccount, canRun, clockHeader);
            content.Children.Add(weatherPanel);
            calendarToggle = new Button { Padding = new Thickness(8, 2, 8, 2), MinHeight = 25, FontSize = 11,
                VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(4, 2, 0, 0) };
            calendarToggle.SetResourceReference(StyleProperty, "HabitButton");
            AutomationProperties.SetAutomationId(calendarToggle, "ClockCalendarToggle");
            weatherPanel.AttachCalendarButton(calendarToggle);
            calendarToggle.Click += (_, _) =>
            {
                bool next = calendarCard?.Visibility != Visibility.Visible;
                if (SaveCalendarExpanded?.Invoke(next) != false) ShowCalendar(next);
            };
            calendarCard = new Border { CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Margin = new Thickness(0, 9, 0, 0) };
            calendarCard.SetResourceReference(Border.BackgroundProperty, "HabitWidgetSurface");
            calendarCard.SetResourceReference(Border.BorderBrushProperty, "HabitLine");
            content.Children.Add(calendarCard);
            ShowCalendar(false);
            settings = Settings("이 PC 연결 설정", connection);
        }
        else if (surface == DesktopSurface.System)
        {
            Style = (Style)FindResource("HabitScrollViewer");
            measured.FontSize = 11;
            content.Children.Add(measured);
            systemMonitor = new LocalSystemMonitor();
            content.Children.Add(systemMonitor);
            var controls = new StackPanel { Children = { connection } };
            settings = Settings("이 PC 연결 설정", controls);
            settings.Header = new TextBlock { Text = "이 PC 연결 설정", Foreground = (Brush)FindResource("HabitText") };
        }
        else if (PcMiraBoxModel.IsDeck(surface))
        {
            this.miraReader = miraReader ?? throw new ArgumentException("A legacy fixture must provide its reader.", nameof(miraReader));
            miraFeedbackTimer = new DispatcherTimer(DispatcherPriority.Background);
            miraFeedbackTimer.Tick += (_, _) => { ClearMiraFeedback(); UpdateCommands(); };
            miraAnimationTimer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(60) };
            miraAnimationTimer.Tick += (_, _) =>
            {
                if (!Expanded || !SystemParameters.ClientAreaAnimation)
                {
                    UpdateMiraAnimation();
                    return;
                }
                miraFrame = (miraFrame + 1) % 48;
                foreach (var (image, frames) in miraAnimations) image.Source = frames[miraFrame % frames.Length];
            };
            miraChangeTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(140) };
            miraChangeTimer.Tick += (_, _) =>
            {
                miraChangeTimer.Stop();
                if (disposed) return;
                if (Expanded) Refresh();
            };
            skin = new MiraBoxSkin();
            skin.UseFamily(PcMiraBoxModel.ForSurface(surface));
            var panel = new Grid { Children = { skin } };
            Content = panel;
            HorizontalContentAlignment = HorizontalAlignment.Stretch;
            VerticalContentAlignment = VerticalAlignment.Stretch;
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            var controls = new StackPanel { Margin = new Thickness(6) };
            foreach (var item in new UIElement[] { connection, localWarning!, measured }) controls.Children.Add(item);
            var automatic = Button("실행 모니터 자동 선택", () => Run("mira-monitor/default"));
            var streamDock = Button("Stream Dock 제어판", () => Run("mira-controls"));
            miraCommands = new StackPanel { Children = { automatic, streamDock } };
            controls.Children.Add(miraCommands);
            settings = new Expander { Header = "MiraBox 로컬 설정", Content = controls, Padding = new Thickness(8),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(12), MaxWidth = 330, Visibility = Visibility.Collapsed };
            settings.SetResourceReference(BackgroundProperty, "HabitWidgetSurface");
            settings.Collapsed += (_, _) => settings.Visibility = Visibility.Collapsed;
            panel.Children.Add(settings);
            WireMiraSkin();
        }
        timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(surface switch
            { DesktopSurface.Clock or DesktopSurface.System => 1, DesktopSurface.MiraBox or DesktopSurface.MiraBoxN4 => 5, _ => 4 }) };
        timer.Tick += (_, _) => Refresh();
        Loaded += (_, _) =>
        {
            owner = Window.GetWindow(this) as ProPigWindow;
            if (calendarCard != null && calendar == null && owner != null)
            {
                calendar = new NativeCalendar(owner, integrated: true);
                calendarCard.Child = calendar;
                if (placement != null) calendar.ApplyPresentation(placement);
            }
            if (skin != null && owner?.HasMiraSkinFrame == true)
                skin.DeckTitle.Visibility = skin.Gear.Visibility = skin.Dismiss.Visibility = Visibility.Collapsed;
            if (owner != null) owner.WidgetCollapseChanged += UpdatePolling;
            StartMiraWatch();
            UpdatePolling();
        };
        IsVisibleChanged += (_, _) => UpdatePolling();
        connection.Text = account == null ? "이 PC에서 사용 중 · 게스트" : "이 PC에서 사용 중";
    }

    internal void AddConnectionSettings(FrameworkElement controls)
    {
        if (settings == null) return;
        var previous = settings.Content as UIElement;
        settings.Content = null;
        var panel = new StackPanel();
        if (previous != null) panel.Children.Add(previous);
        panel.Children.Add(controls);
        settings.Content = panel;
    }

    internal NativeWeatherPanel? Weather => weatherPanel;

    internal void OpenSettings()
    {
        if (settings == null) return;
        settings.Visibility = Visibility.Visible;
        settings.IsExpanded = true;
        settings.BringIntoView();
        settings.Focus();
    }

    private void ShowCalendar(bool expanded)
    {
        if (calendarCard == null || calendarToggle == null) return;
        calendarCard.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
        var month = NativeWeatherForecast.InKorea(DateTimeOffset.UtcNow).Month;
        string label = expanded ? "달력 접기" : $"{month}월 달력 열기";
        if (!Equals(calendarToggle.Content, label))
        {
            calendarToggle.Content = label;
            AutomationProperties.SetName(calendarToggle, label);
            AutomationProperties.SetItemStatus(calendarToggle, expanded ? "펼침" : "접힘");
        }
    }

    private DesktopWidgetPlacement? placement;
    internal void ApplyPresentation(DesktopWidgetPlacement value)
    {
        placement = value;
        var scale = WidgetPresentation.ValidScale(value.ScalePercent) / 100d;
        content.LayoutTransform = new ScaleTransform(scale, scale);
        foreach (var (key, control) in parts)
            control.Visibility = value.IsVisible(key) ? Visibility.Visible : Visibility.Collapsed;
        if (skin != null) { skin.ScaleContent(WidgetPresentation.ValidScale(value.ScalePercent)); UpdateMiraHeader(); }
        if (clock != null) PaintClock(NativeWeatherForecast.InKorea(DateTimeOffset.UtcNow));
        weatherPanel?.ApplyPresentation(value);
        calendar?.ApplyPresentation(value);
        ShowCalendar(value.CalendarExpanded);
        systemMonitor?.ApplyPresentation(value);
    }

    private bool Expanded => !disposed && IsLoaded && IsVisible && owner?.IsWidgetCollapsed != true;
    private void UpdatePolling()
    {
        if (!Expanded)
        {
            timer.Stop();
            UpdateMiraAnimation();
            weatherPanel?.Pause();
            system?.Pause();
            systemMonitor?.Pause();
            return;
        }
        if (timer.IsEnabled) return;
        Refresh();
        timer.Start();
    }

    internal void Refresh()
    {
        if (!Expanded) return;
        switch (surface)
        {
            case DesktopSurface.Clock:
                var now = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(9));
                PaintClock(now);
                ShowCalendar(calendarCard?.Visibility == Visibility.Visible);
                date!.Text = now.ToString("M월 d일 dddd", Korean);
                weatherPanel!.Refresh(now);
                break;
            case DesktopSurface.System: RefreshSystemDetails(); break;
            case DesktopSurface.MiraBox:
            case DesktopSurface.MiraBoxN4: RefreshMira(); break;
        }
        UpdateCommands();
    }

    private void PaintClock(DateTimeOffset now)
    {
        var options = placement?.ClockOptions ?? new WidgetClockOptions();
        clock!.Text = options.Format(now, Korean);
        seconds!.Text = now.ToString("ss", Korean);
        seconds.Visibility = options.HideSeconds ? Visibility.Collapsed : Visibility.Visible;
    }

    private static string Stamp(DateTimeOffset time) => time.ToLocalTime().ToString("M월 d일 HH:mm:ss", Korean);

    private void RefreshSystemDetails()
    {
        if (!Expanded || surface != DesktopSurface.System) return;
        system ??= new();
        var (pc, sensor) = system.Read();
        systemMonitor!.Update(pc, sensor, system.HardwareReady);
        measured.Text = $"이 PC 측정 · {DateTimeOffset.FromUnixTimeMilliseconds(pc.UpdatedAt).ToLocalTime():HH:mm:ss}";
    }

    private void StartMiraWatch()
    {
        if (miraWatcher != null || miraReader == null || disposed) return;
        miraWatcher = miraReader.WatchFiles(() =>
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
            {
                if (disposed) return;
                miraChangeTimer!.Stop();
                miraChangeTimer.Start();
            }));
        });
    }

    private void RefreshMira()
    {
        StartMiraWatch();
        var previousPage = deck?.Selected;
        deck = readMira?.Invoke() ?? miraReader!.ReadLocal();
        if (previousPage != deck.Selected && miraFeedbackTimer?.IsEnabled == true) ClearMiraFeedback();
        var deviceStatus = deck.Online == true ? "기기 연결됨" : deck.HasPage ? "가상 모드"
            : deck.Online == false ? "기기 연결 끊김" : "기기 연결 미확인";
        measured.Text = deviceStatus + " · " + Stamp(DateTimeOffset.FromUnixTimeMilliseconds(deck.UpdatedAt));
        measured.ToolTip = measured.Text;
        // Timestamps and refreshed one-use switch offers do not move keyboard focus.
        var selection = (deck.Selected?.ProfileId, deck.Following);
        var selectedIndex = Array.FindIndex(deck.Profiles, profile => profile.Id == selection.Item1);
        if (miraSelection != selection)
        {
            miraSelection = selection;
            profileOffset = RevealOffset(profileOffset, selectedIndex, deck.Profiles.Length);
        }
        UpdateMiraHeader();
        var shape = JsonSerializer.Serialize(new { deck.Online, deck.LayoutId, deck.HasPage, deck.UnavailableReason, deck.Selected, deck.DeviceActive,
            deck.Following, deck.Profiles, deck.Slots, deck.Settings, deck.Status, CanSync = deck.SyncRevision != null });
        if (miraShape == shape) { UpdateMiraAnimation(); return; }
        miraShape = shape;
        RenderMira();
    }

    private async Task ChoosePage(string profile, string page)
    {
        if (deck?.Settings?.SyncDevice != true || deck.Online != true) { await Run($"mira-view/{profile}/{page}"); return; }
        if (deck.SyncRevision is not { } token || IsRunning) return;
        pendingProfile = profile;
        RenderMira();
        try { await Run($"mira-sync/{token}/{profile}/{page}"); }
        finally { pendingProfile = null; if (!disposed) RenderMira(); }
    }

    private Expander Settings(string heading, FrameworkElement contents)
    {
        var section = new Expander { Header = heading, Content = contents, Margin = new Thickness(0, 8, 0, 0) };
        content.Children.Add(section);
        return section;
    }

    private static TextBlock Label(string text = "") => new()
    { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 5) };
    private static TextBlock Notice()
    {
        var label = Label();
        // An empty notice takes no room, so widgets do not open with a blank gap above their content.
        var empty = new Trigger { Property = TextBlock.TextProperty, Value = "" };
        empty.Setters.Add(new Setter(VisibilityProperty, Visibility.Collapsed));
        label.Style = new Style(typeof(TextBlock)) { Triggers = { empty } };
        label.SetResourceReference(TextBlock.ForegroundProperty, "HabitMuted");
        AutomationProperties.SetLiveSetting(label, AutomationLiveSetting.Polite);
        return label;
    }

    private Button Button(string label, Func<Task> action, bool command = false)
    {
        var button = new Button { Content = Label(label), Margin = new Thickness(0, 2, 5, 3),
            HorizontalAlignment = HorizontalAlignment.Left, Style = (Style)Application.Current.FindResource("HabitButton") };
        AutomationProperties.SetName(button, label);
        button.Click += async (_, _) => await action();
        if (command) commands.Add(button);
        return button;
    }

    internal void UpdateCommands()
    {
        if (disposed) return;
        var permitted = canRun?.Invoke() == true;
        if (miraCommands != null) miraCommands.IsEnabled = permitted && !IsRunning;
        foreach (var button in commands) button.IsEnabled = permitted && !IsRunning;
        foreach (var (index, button) in miraKeyButtons)
        {
            button.IsEnabled = permitted;
            var highlighted = keyFeedback is { } key && key.Layout == deck?.LayoutId && key.Index == index;
            if (highlighted)
            {
                button.SetResourceReference(BorderBrushProperty, "HabitMint");
                button.SetResourceReference(BackgroundProperty, IsRunning ? "HabitWidgetSurface" : "HabitLine");
                button.Cursor = IsRunning ? Cursors.Wait : Cursors.Hand;
            }
            else
            {
                button.ClearValue(BorderBrushProperty);
                button.ClearValue(BackgroundProperty);
                button.ClearValue(CursorProperty);
            }
            AutomationProperties.SetHelpText(button, highlighted ? result.Text : button.ToolTip as string ?? "");
        }
        if (skin != null) UpdateMiraHeader();
        result.ToolTip = result.Text;
        if (localWarning != null)
            localWarning.Text = permitted ? "" : "Windows 동작을 사용하려면 기존 계정으로 연결해 주세요.";
    }

    private async Task Run(string target, string? keyName = null, (long Layout, int Index)? key = null, bool plugin = false)
    {
        if (IsRunning || !Expanded || canRun?.Invoke() != true || execute == null) return;
        IsRunning = true;
        miraFeedbackTimer?.Stop();
        keyFeedback = key;
        string Format(string message) => keyName == null ? message : $"{keyName} · {message}";
        result.Text = Format(key == null ? "Windows에 요청하는 중…" : plugin ? "플러그인 키 요청을 처리하는 중…" : "실행을 요청하고 창 위치를 확인하는 중…");
        UpdateCommands();
        try { result.Text = Format(await execute(target)); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException or JsonException)
        { result.Text = Format("Windows 요청의 결과를 확인하지 못했습니다."); }
        finally
        {
            IsRunning = false;
            if (!disposed)
            {
                Refresh();
                if (miraFeedbackTimer != null)
                {
                    miraFeedbackTimer.Interval = TimeSpan.FromSeconds(target.StartsWith("mira-sync/", StringComparison.Ordinal) ? 7 : 5);
                    miraFeedbackTimer.Start();
                }
                UpdateCommands();
            }
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        timer.Stop();
        miraAnimationTimer?.Stop();
        miraFeedbackTimer?.Stop();
        miraChangeTimer?.Stop();
        miraWatcher?.Dispose();
        if (owner != null) owner.WidgetCollapseChanged -= UpdatePolling;
        weatherPanel?.Dispose();
        calendar?.Dispose();
        systemMonitor?.Pause();
        system?.Dispose();
    }
}
