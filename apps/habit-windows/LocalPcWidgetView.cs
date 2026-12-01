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
        surface is DesktopSurface.Clock or DesktopSurface.System or DesktopSurface.Dock || PcMiraBoxModel.IsDeck(surface);

    private static readonly CultureInfo Korean = CultureInfo.GetCultureInfo("ko-KR");
    private readonly DesktopSurface surface;
    private readonly Func<string, Task<string>>? execute;
    private readonly Func<bool>? canRun;
    private readonly Func<PcLocalMiraBox>? readMira;
    private readonly Func<PcDockItem[]>? readDock;
    private readonly WrapPanel? dockArea;
    private PcDockItem[]? dockItems;
    private readonly List<Button> dockCommands = [];
    private readonly StackPanel content = new() { Margin = new Thickness(12, 9, 12, 10) };
    private readonly Dictionary<string, FrameworkElement> parts = new();
    private readonly TextBlock connection = Notice(), result = Notice(), measured = Notice();
    private readonly Button retry;
    private readonly DispatcherTimer timer;
    private readonly List<Button> commands = [];
    private readonly Dictionary<int, Button> miraKeyButtons = new();
    private readonly TextBlock? clock, date;
    private readonly UniformGrid? forecastDays;
    private DateOnly? forecastStart;
    private readonly MiraBoxSkin? skin;
    private readonly StackPanel? miraCommands;
    private readonly Expander? settings;
    private readonly TextBlock? localWarning;
    private Func<Task>? recover;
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
    internal event Action? MiraFilesChanged;
    private PcLocalMiraBox? deck;
    private string? miraShape;
    private const int MiraTabsPerPage = 5;
    private int profileOffset, monitorOffset;
    private string? effectiveMonitor;
    private (long Layout, int Index)? keyFeedback;
    private (string? Profile, bool Following) miraSelection;
    private bool disposed;

    internal bool IsRunning { get; private set; }
    internal event Action? ActionFinished;

    internal LocalPcWidgetView(DesktopSurface surface, Func<string, Task<string>>? execute = null,
        Func<bool>? canRun = null, Func<PcLocalMiraBox>? readMira = null, PcMiraBoxDevice.Reader? miraReader = null, Func<PcDockItem[]>? readDock = null)
    {
        this.surface = surface;
        this.execute = execute;
        this.canRun = canRun;
        this.readMira = readMira;
        this.readDock = readDock;
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        Content = content;
        AutomationProperties.SetName(this, "이 PC의 위젯 화면");
        retry = Button("온라인 화면 다시 확인", async () => { if (!IsRunning && recover is { } next) await next(); });
        if (surface == DesktopSurface.Dock)
        {
            content.Children.Add(connection);
            content.Children.Add(retry);
        }
        retry.Visibility = Visibility.Collapsed;
        if (surface == DesktopSurface.Dock || PcMiraBoxModel.IsDeck(surface))
        {
            localWarning = Notice();
            if (surface == DesktopSurface.Dock) content.Children.Add(localWarning);
            if (surface == DesktopSurface.Dock) content.Children.Add(result);
        }
        if (surface == DesktopSurface.Clock)
        {
            HorizontalContentAlignment = HorizontalAlignment.Stretch;
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            clock = Label();
            clock.FontSize = 35;
            clock.FontWeight = FontWeights.SemiBold;
            content.Children.Add(clock);
            date = AddPart("date", Label());
            var weather = Label("현재 날씨를 확인할 수 없습니다.");
            weather.VerticalAlignment = VerticalAlignment.Center;
            weather.Margin = new Thickness(5, 0, 0, 0);
            var unavailableWeather = new DockPanel();
            unavailableWeather.Children.Add(UnavailableWeatherImage(28));
            unavailableWeather.Children.Add(weather);
            AddPart("weather", unavailableWeather);
            forecastDays = new UniformGrid { Rows = 1, Columns = 7, Margin = new Thickness(0, 2, 0, 6) };
            AutomationProperties.SetName(forecastDays, "7일 예보");
            AddPart("forecast", new StackPanel { Children = { Label("7일 예보"), forecastDays } });
            content.Children.Add(connection);
            content.Children.Add(retry);
            settings = Settings("이 PC 연결 설정", Label("웹 공유 상태와 변경은 온라인 화면에서 확인할 수 있습니다."));
        }
        else if (surface == DesktopSurface.System)
        {
            Style = (Style)FindResource("HabitScrollViewer");
            measured.FontSize = 11;
            content.Children.Add(measured);
            systemMonitor = new LocalSystemMonitor();
            content.Children.Add(systemMonitor);
            var controls = new StackPanel { Children = { connection, retry } };
            settings = Settings("온라인 화면 연결", controls);
            settings.Header = new TextBlock { Text = "온라인 화면 연결", Foreground = (Brush)FindResource("HabitText") };
        }
        else if (surface == DesktopSurface.Dock)
        {
            content.Children.Add(Button("바로가기 편집", () => Run("dock-edit"), command: true));
            dockArea = new WrapPanel();
            content.Children.Add(dockArea);
            settings = Settings("이 PC 연결 설정", Button("작업 폴더 선택", () => Run("choose-workspace"), command: true));
        }
        else if (PcMiraBoxModel.IsDeck(surface))
        {
            this.miraReader = miraReader ?? PcMiraBoxDevice.CreateLocalReader(family: PcMiraBoxModel.ForSurface(surface));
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
                MiraFilesChanged?.Invoke();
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
            foreach (var item in new UIElement[] { connection, localWarning!, measured, retry }) controls.Children.Add(item);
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
            if (skin != null && owner?.HasMiraSkinFrame == true)
                skin.DeckTitle.Visibility = skin.Gear.Visibility = skin.Dismiss.Visibility = Visibility.Collapsed;
            if (owner != null) owner.WidgetCollapseChanged += UpdatePolling;
            StartMiraWatch();
            UpdatePolling();
        };
        IsVisibleChanged += (_, _) => UpdatePolling();
        SetConnectionStatus("온라인 화면을 확인하는 중입니다.");
    }

    internal void SetConnectionStatus(string message, Func<Task>? retryOnline = null, bool checkedOnline = false,
        string retryLabel = "온라인 화면 다시 확인")
    {
        if (disposed) return;
        var time = checkedOnline ? "\n온라인 화면 확인 · " + Stamp(DateTimeOffset.UtcNow) : "";
        connection.Text = message + time;
        recover = retryOnline;
        ((TextBlock)retry.Content).Text = retryLabel;
        AutomationProperties.SetName(retry, retryLabel);
        retry.Visibility = retryOnline == null ? Visibility.Collapsed : Visibility.Visible;
        if (skin != null)
        {
            skin.Recover.Content = MiraBoxSkin.Caption(retryLabel);
            skin.Recover.Visibility = retry.Visibility;
            AutomationProperties.SetName(skin.Recover, retryLabel);
        }
        UpdateCommands();
    }

    internal void OpenSettings()
    {
        if (settings == null) return;
        settings.Visibility = Visibility.Visible;
        settings.IsExpanded = true;
        settings.BringIntoView();
        settings.Focus();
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
        systemMonitor?.ApplyPresentation(value);
        if (dockArea != null) RefreshDock();
    }

    private bool Expanded => !disposed && IsLoaded && IsVisible && owner?.IsWidgetCollapsed != true;
    private void UpdatePolling()
    {
        if (!Expanded)
        {
            timer.Stop();
            UpdateMiraAnimation();
            system?.Pause();
            systemMonitor?.Pause();
            return;
        }
        if (timer.IsEnabled) return;
        Refresh();
        if (surface != DesktopSurface.Dock) timer.Start();
    }

    internal void Refresh()
    {
        if (!Expanded) return;
        switch (surface)
        {
            case DesktopSurface.Clock:
                var now = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(9));
                clock!.Text = now.ToString("HH:mm:ss", Korean) + " KST";
                date!.Text = now.ToString("M월 d일 dddd", Korean);
                RefreshForecastDates(DateOnly.FromDateTime(now.DateTime));
                break;
            case DesktopSurface.System: RefreshSystemDetails(); break;
            case DesktopSurface.Dock: RefreshDock(); break;
            case DesktopSurface.MiraBox:
            case DesktopSurface.MiraBoxN4: RefreshMira(); break;
        }
        UpdateCommands();
    }

    private static string Stamp(DateTimeOffset time) => time.ToLocalTime().ToString("M월 d일 HH:mm:ss", Korean);

    private static readonly Lazy<ImageBrush> UnavailableWeather = new(() =>
    {
        var source = new Uri("pack://application:,,,/ProPig.Habits;component/Assets/Weather/not-available.png");
        var brush = new ImageBrush(BitmapFrame.Create(source)) { Stretch = Stretch.Uniform };
        brush.Freeze();
        return brush;
    });

    private static Border UnavailableWeatherImage(double size) => new()
        { Background = UnavailableWeather.Value, Width = size, Height = size, IsHitTestVisible = false };

    private void RefreshForecastDates(DateOnly today)
    {
        if (forecastDays == null || forecastStart == today) return;
        forecastStart = today;
        forecastDays.Children.Clear();
        for (var offset = 0; offset < forecastDays.Columns; offset++)
        {
            var day = today.AddDays(offset);
            var weekday = offset == 0 ? "오늘" : day.ToString("ddd", Korean);
            var name = new TextBlock { Text = weekday, TextAlignment = TextAlignment.Center, FontWeight = FontWeights.SemiBold };
            var dateLabel = new TextBlock { Text = day.ToString("M/d", Korean), TextAlignment = TextAlignment.Center, FontSize = 10 };
            var unavailable = new TextBlock { Text = "—", TextAlignment = TextAlignment.Center };
            name.SetResourceReference(TextBlock.ForegroundProperty, offset == 0 ? "HabitMint" : "HabitText");
            dateLabel.SetResourceReference(TextBlock.ForegroundProperty, "HabitMuted");
            unavailable.SetResourceReference(TextBlock.ForegroundProperty, "HabitMuted");
            var cell = new Border { Child = new StackPanel { Children = { name, dateLabel, UnavailableWeatherImage(21), unavailable } },
                BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 4, 0, 2) };
            cell.SetResourceReference(Border.BorderBrushProperty, offset == 0 ? "HabitMint" : "HabitLine");
            AutomationProperties.SetName(cell, day.ToString("M월 d일 dddd", Korean) + " · 예보 없음");
            forecastDays.Children.Add(cell);
        }
    }

    private void RefreshSystemDetails()
    {
        if (!Expanded || surface != DesktopSurface.System) return;
        system ??= new();
        var (pc, sensor) = system.Read();
        systemMonitor!.Update(pc, sensor);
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
        var deviceStatus = deck.Online switch { true => "기기 연결됨", false => "기기 연결 끊김", _ => "기기 연결 미확인" };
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
        if (deck?.Settings?.SyncDevice != true) { await Run($"mira-view/{profile}/{page}"); return; }
        if (deck.SyncRevision is not { } token || IsRunning) return;
        pendingProfile = profile;
        RenderMira();
        try { await Run($"mira-sync/{token}/{profile}/{page}"); }
        finally { pendingProfile = null; if (!disposed) RenderMira(); }
    }

    private void RefreshDock()
    {
        var next = (readDock?.Invoke() ?? PcDockLayout.Read(null).Select(row => row.Item).ToArray())
            .Where(item => placement?.IsVisible(item.Part) != false).ToArray();
        if (dockItems?.SequenceEqual(next) == true) return;
        dockItems = next;
        foreach (var button in dockCommands) commands.Remove(button);
        dockCommands.Clear();
        dockArea!.Children.Clear();
        foreach (var item in next)
        {
            var button = Button(item.Label, () => Run("dock-item/" + item.Id), command: item.Offline);
            button.IsEnabled = item.Offline && canRun?.Invoke() == true && !IsRunning;
            if (item.Offline) dockCommands.Add(button);
            else
            {
                const string hint = "온라인 화면에서 열 수 있습니다.";
                button.ToolTip = hint;
                ToolTipService.SetShowOnDisabled(button, true);
                AutomationProperties.SetHelpText(button, hint);
            }
            dockArea.Children.Add(button);
        }
    }

    private T AddPart<T>(string name, T item) where T : FrameworkElement
    {
        parts.Add(name, item);
        content.Children.Add(item);
        return item;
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
        retry.IsEnabled = !IsRunning;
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
                ActionFinished?.Invoke();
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
        system?.Dispose();
    }
}
