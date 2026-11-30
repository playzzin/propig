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

internal sealed class LocalPcWidgetView : ScrollViewer, IDisposable
{
    internal static bool Supports(DesktopSurface? surface) =>
        surface is DesktopSurface.Clock or DesktopSurface.System or DesktopSurface.Dock or DesktopSurface.MiraBox;

    private static readonly CultureInfo Korean = CultureInfo.GetCultureInfo("ko-KR");
    private readonly DesktopSurface surface;
    private readonly Func<string, Task<string>>? execute;
    private readonly Func<bool>? canRun;
    private readonly Func<PcLocalMiraBox>? readMira;
    private readonly StackPanel content = new() { Margin = new Thickness(12, 9, 12, 10) };
    private readonly Dictionary<string, FrameworkElement> parts = new();
    private readonly TextBlock connection = Notice(), result = Notice(), measured = Notice();
    private readonly Button retry;
    private readonly DispatcherTimer timer;
    private readonly List<Button> commands = [];
    private readonly Dictionary<int, Button> miraKeyButtons = new();
    private readonly TextBlock? clock, date;
    private readonly StackPanel? miraRows, miraOptions;
    private readonly Expander? settings;
    private readonly TextBlock? localWarning;
    private Func<Task>? recover;
    private ProPigWindow? owner;
    private LocalPcSystem? system;
    private readonly PcMiraBoxDevice.Reader? miraReader;
    private readonly DispatcherTimer? miraChangeTimer;
    private readonly DispatcherTimer? miraAnimationTimer;
    private readonly Dictionary<string, BitmapFrame[]> miraFrames = new();
    private readonly List<(Image Image, BitmapFrame[] Frames)> miraAnimations = [];
    private int miraFrame;
    private FileSystemWatcher? miraWatcher;
    private UniformGrid? miraGrid;
    internal event Action? MiraFilesChanged;
    private PcLocalMiraBox? deck;
    private string? miraShape;
    private const int MiraTabsPerPage = 5;
    private int miraTabPage, selectedMiraTabPage = -1;
    private int miraMonitorPage;
    private string? effectiveMonitor;
    private (long Layout, int Index)? keyFeedback;
    private (string? Profile, bool Following) miraSelection;
    private bool disposed;
    internal bool WebKeysAvailable { get; set; }

    internal bool IsRunning { get; private set; }
    internal event Action? ActionFinished;

    internal LocalPcWidgetView(DesktopSurface surface, Func<string, Task<string>>? execute = null,
        Func<bool>? canRun = null, Func<PcLocalMiraBox>? readMira = null, PcMiraBoxDevice.Reader? miraReader = null)
    {
        this.surface = surface;
        this.execute = execute;
        this.canRun = canRun;
        this.readMira = readMira;
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        Content = content;
        AutomationProperties.SetName(this, "이 PC의 위젯 화면");
        content.Children.Add(connection);
        retry = Button("온라인 화면 다시 확인", async () => { if (!IsRunning && recover is { } next) await next(); });
        content.Children.Add(retry);
        retry.Visibility = Visibility.Collapsed;
        if (surface is DesktopSurface.Dock or DesktopSurface.MiraBox)
        {
            localWarning = Notice();
            content.Children.Add(localWarning);
            if (surface == DesktopSurface.Dock) content.Children.Add(result);
        }
        if (surface == DesktopSurface.System) content.Children.Add(measured);
        if (surface == DesktopSurface.Clock)
        {
            clock = Label();
            clock.FontSize = 35;
            clock.FontWeight = FontWeights.SemiBold;
            content.Children.Add(clock);
            date = AddPart("date", Label());
            AddPart("weather", Label("현재 날씨를 확인할 수 없습니다."));
            AddPart("forecast", Label("예보 확인 시각 없음"));
            settings = Settings("이 PC 연결 설정", Label("웹 공유 상태와 변경은 온라인 화면에서 확인할 수 있습니다."));
        }
        else if (surface == DesktopSurface.System)
        {
            foreach (var part in WidgetPresentation.Parts("system").Where(part => part.Key != "memory-details"))
                AddPart(part.Key, Label(part.Label));
            parts["speed-test"].SetValue(TextBlock.TextProperty, "인터넷 속도 측정 · 온라인 화면에서 사용");
            settings = Settings("이 PC 연결 설정", Label("웹 공유 상태와 변경은 온라인 화면에서 확인할 수 있습니다."));
        }
        else if (surface == DesktopSurface.Dock)
        {
            AddPart("web-shortcuts", Label("웹 서비스 · 인터넷 연결 후 온라인 화면에서 열 수 있습니다."));
            AddDockGroup("app-shortcuts", "Windows 앱", PcWidgetActions.LocalApps);
            AddDockGroup("tool-shortcuts", "폴더와 도구", PcWidgetActions.LocalTools);
            settings = Settings("이 PC 연결 설정", Button("작업 폴더 선택", () => Run("choose-workspace"), command: true));
        }
        else if (surface == DesktopSurface.MiraBox)
        {
            this.miraReader = miraReader ?? PcMiraBoxDevice.CreateLocalReader();
            miraAnimationTimer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(60) };
            miraAnimationTimer.Tick += (_, _) =>
            {
                if (!Expanded || !SystemParameters.ClientAreaAnimation)
                {
                    miraAnimationTimer.Stop();
                    return;
                }
                miraFrame = (miraFrame + 1) % 1_000_000;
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
            SizeChanged += (_, _) => ResizeMiraGrid();
            measured.TextWrapping = TextWrapping.NoWrap;
            measured.TextTrimming = TextTrimming.CharacterEllipsis;
            AddPart("connection", measured);
            miraRows = new StackPanel();
            content.Children.Add(miraRows);
            result.TextWrapping = TextWrapping.NoWrap;
            result.TextTrimming = TextTrimming.CharacterEllipsis;
            content.Children.Add(result);
            miraOptions = new StackPanel();
            settings = Settings("MiraBox 로컬 설정", miraOptions);
        }
        timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(surface == DesktopSurface.Clock ? 1 : 4) };
        timer.Tick += (_, _) => Refresh();
        Loaded += (_, _) =>
        {
            owner = Window.GetWindow(this) as ProPigWindow;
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
        UpdateCommands();
    }

    internal void OpenSettings()
    {
        if (settings == null) return;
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
        ResizeMiraGrid();
        if (IsVisible) RefreshSystemDetails();
    }

    private bool Expanded => !disposed && IsLoaded && IsVisible && owner?.IsWidgetCollapsed != true;
    private void UpdatePolling()
    {
        if (!Expanded)
        {
            timer.Stop();
            miraAnimationTimer?.Stop();
            system?.Pause();
            return;
        }
        if (timer.IsEnabled) return;
        Refresh();
        if (surface != DesktopSurface.Dock) timer.Start();
    }

    private void Refresh()
    {
        if (!Expanded) return;
        switch (surface)
        {
            case DesktopSurface.Clock:
                var now = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(9));
                clock!.Text = now.ToString("HH:mm:ss", Korean) + " KST";
                date!.Text = now.ToString("M월 d일 dddd", Korean);
                break;
            case DesktopSurface.System: RefreshSystemDetails(); break;
            case DesktopSurface.MiraBox: RefreshMira(); break;
        }
        UpdateCommands();
    }

    private static string Stamp(DateTimeOffset time) => time.ToLocalTime().ToString("M월 d일 HH:mm:ss", Korean);
    private static string Percent(double? value) => value.HasValue ? $"{value:0.#}%" : "확인 중";
    private static string Temp(double? value) => value.HasValue ? $" · {value:0.#} °C" : "";
    private static string GiB(double bytes) => $"{bytes / (1L << 30):0.#} GB";
    private static string Rate(double bytes) => $"{bytes / 1024:0.#} KB/s";

    private void RefreshSystemDetails()
    {
        if (!Expanded || surface != DesktopSurface.System) return;
        system ??= new();
        var (pc, sensor) = system.Read();
        var hw = pc.Hardware!;
        void Set(string key, string text) => ((TextBlock)parts[key]).Text = text;
        Set("cpu", $"CPU · {Percent(pc.Cpu)}{Temp(sensor?.CpuTemp)}\n{pc.CpuName}");
        Set("gpu", $"GPU · {Percent(sensor?.Gpu)}{Temp(sensor?.GpuTemp)}\n{pc.GpuName}");
        var memory = "메모리 · " + Percent(pc.Ram);
        if (placement?.IsVisible("memory-details") != false && hw.MemoryUsableBytes is ulong usable && hw.MemoryUsedBytes is ulong used)
        {
            memory += $"\n{GiB(used)} / {GiB(usable)}";
            if (hw.MemoryTypes.Length > 0) memory += " · " + string.Join(", ", hw.MemoryTypes);
            if (hw.MemorySpeeds.Length > 0) memory += " · " + string.Join(", ", hw.MemorySpeeds) + " MT/s";
        }
        Set("memory", memory);
        Set("motherboard", "메인보드 · " + (hw.BoardModel == null ? "미확인" : $"{hw.BoardManufacturer} {hw.BoardModel}".Trim()));
        Set("operating-system", $"Windows · {hw.OsArchitecture} · 빌드 {hw.OsBuild}");
        Set("disks", pc.Drives.Length == 0 ? "드라이브 용량 · 확인 중" : "드라이브 여유 용량\n" +
            string.Join("\n", pc.Drives.Select(drive => $"{drive.Letter}  {GiB(drive.FreeBytes)} / {GiB(drive.TotalBytes)}")));
        Set("network", pc.Network is { } network
            ? $"네트워크 · 수신 {Rate(network.ReceiveBytesPerSecond)} · 송신 {Rate(network.SendBytesPerSecond)}"
            : "네트워크 사용량 · 활성 연결 미확인");
        Set("sensors", sensor == null ? "센서 · 확인 중" :
            $"센서 · {Stamp(DateTimeOffset.FromUnixTimeMilliseconds(sensor.UpdatedAt))}" + (sensor.CpuTempSource switch
            { "firmware" => " · Windows 펌웨어", "core-temp" => " · Core Temp", _ => "" }));
        measured.Text = "이 PC 측정 · " + Stamp(DateTimeOffset.FromUnixTimeMilliseconds(pc.UpdatedAt));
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
        deck = readMira?.Invoke() ?? miraReader!.ReadLocal();
        var deviceStatus = deck.Online switch { true => "기기 연결됨", false => "기기 연결 끊김", _ => "기기 연결 미확인" };
        measured.Text = deviceStatus + " · " + Stamp(DateTimeOffset.FromUnixTimeMilliseconds(deck.UpdatedAt));
        measured.ToolTip = measured.Text;
        // Timestamps and refreshed one-use switch offers do not move keyboard focus.
        var selection = (deck.Selected?.ProfileId, deck.Following);
        var selectedIndex = Array.FindIndex(deck.Profiles, profile => profile.Id == selection.Item1);
        var selectedPage = Math.Max(0, selectedIndex) / MiraTabsPerPage;
        if (miraSelection != selection || selectedMiraTabPage != selectedPage)
        {
            miraSelection = selection;
            selectedMiraTabPage = miraTabPage = selectedPage;
        }
        var shape = JsonSerializer.Serialize(new { deck.Online, deck.LayoutId, deck.HasPage, deck.UnavailableReason, deck.Selected, deck.DeviceActive,
            deck.Following, deck.Profiles, deck.Slots, deck.Settings, deck.Status, WebKeysAvailable, CanSync = deck.SyncRevision != null });
        if (miraShape == shape) { UpdateMiraAnimation(); return; }
        miraShape = shape;
        RenderMira();
    }

    private void RenderMira(string? focus = null)
    {
        if (deck == null) return;
        if (focus == null && Keyboard.FocusedElement is Button button && IsAncestorOf(button))
            focus = AutomationProperties.GetAutomationId(button);
        commands.Clear();
        miraKeyButtons.Clear();
        miraAnimations.Clear();
        miraRows!.Children.Clear();
        miraOptions!.Children.Clear();
        var canSelect = false;
        if (deck.Settings is { } config)
        {
            var tools = new WrapPanel();
            if (!deck.Following)
                tools.Children.Add(Button("기기 활성 페이지로 돌아가기", () => Run("mira-follow"), command: true));
            tools.Children.Add(Button(config.SyncDevice ? "기기 동기화 끄기" : "기기 동기화 켜기",
                () => Run(config.SyncDevice ? "mira-sync-off" : "mira-sync-on"), command: true));
            tools.Children.Add(Button("새로고침", () => { RefreshMira(); return Task.CompletedTask; }));
            miraRows.Children.Add(tools);
            canSelect = !config.SyncDevice || deck.SyncRevision != null;
            AddMiraTabs(deck, canSelect, config.SyncDevice, focus);
            if (!canSelect) miraRows.Children.Add(Label("기기 동기화를 사용하려면 Stream Dock에서 연결된 XL을 선택하고 새로고침해 주세요."));
        }
        AddMiraPages(deck, canSelect);
        if (!deck.HasPage && deck.Selected != null) miraRows.Children.Add(Label("표시할 Stream Dock XL 페이지가 없습니다."));
        if (deck.Status?.Codex is { } codex) AddMiraStatus(codex);
        if (deck.Status?.GitHub is { } github) AddMiraStatus(github);
        var keys = new UniformGrid { Columns = 8, Rows = 4 };
        miraGrid = keys;
        ResizeMiraGrid();
        var slots = deck.Slots.ToDictionary(key => key.Index);
        var layout = deck.LayoutId;
        for (var index = 0; index < 32; index++)
        {
            if (!slots.TryGetValue(index, out var key))
            {
                var dot = new Ellipse { Width = 3, Height = 3, Opacity = .42,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                dot.SetResourceReference(Shape.FillProperty, "HabitMuted");
                keys.Children.Add(dot);
                continue;
            }
            var title = key.Title ?? key.Kind;
            var name = $"{key.Index + 1} · {title}";
            var hint = key.UnavailableReason switch
            {
                "local-target-unavailable" => PcMiraBoxDevice.Reader.LocalTargetUnavailable,
                PcMiraBoxSpecial.Missing or PcMiraBoxSpecial.Invalid or PcMiraBoxSpecial.Unresponsive => PcMiraBoxSpecial.Explain(key.UnavailableReason),
                _ when key.Mode == "hardware" => "이 키는 Stream Dock 기기에서 사용할 수 있습니다.",
                _ when key.Kind == "웹" && !WebKeysAvailable => PcMiraBoxDevice.Reader.OnlineRequired,
                _ when deck.Online != true => "Stream Dock XL 연결을 확인해 주세요.",
                _ when !layout.HasValue => PcMiraBoxDevice.Reader.FollowToRun,
                _ => null
            };
            var state = PcMiraBoxSpecial.StateLabel(key.State);
            var runnable = layout.HasValue && deck.Online == true && (hint == null ||
                key is { Mode: "confirm", UnavailableReason: PcMiraBoxSpecial.Unresponsive });
            var keyButton = Button(state == null ? name : $"{name} · {state}",
                () => Run($"mira-key/{layout}/{key.Index}", name, (layout!.Value, key.Index), key.Mode == "confirm"));
            keyButton.Content = MiraKeyFace(key, title);
            keyButton.IsEnabled = runnable;
            keyButton.HorizontalAlignment = HorizontalAlignment.Stretch;
            keyButton.Padding = new Thickness(1);
            keyButton.Margin = new Thickness(1);
            keyButton.MinHeight = 0;
            AutomationProperties.SetAutomationId(keyButton, $"mira-key-{key.Index}");
            if (runnable) miraKeyButtons.Add(key.Index, keyButton);
            keyButton.ToolTip = string.Join(" · ", new[] { name, key.Detail, hint, state }.Where(value => value != null));
            AutomationProperties.SetHelpText(keyButton, hint ?? state ?? "");
            ToolTipService.SetShowOnDisabled(keyButton, true);
            keys.Children.Add(keyButton);
        }
        miraRows.Children.Add(keys);
        if (deck.Status?.GitHubFooter is { } footer) AddMiraStatus(footer);
        UpdateMiraAnimation();
        if (deck.UnavailableReason == "unsupported-device")
        {
            miraRows.Children.Add(Label(PcMiraBoxDevice.Reader.UnsupportedDevice));
            miraRows.Children.Add(Button("Stream Dock 열기", () =>
            {
                result.Text = PcMiraBoxDevice.OpenControls();
                UpdateCommands();
                return Task.CompletedTask;
            }));
        }
        if (deck.Settings is { } monitors) AddMiraMonitors(monitors, focus);
        miraOptions.Children.Add(Button("Stream Dock 제어판", () => Run("mira-controls"), command: true));
        UpdateCommands();
        if (focus != null) miraKeyButtons.Values.FirstOrDefault(button => AutomationProperties.GetAutomationId(button) == focus)?.Focus();
    }

    private void AddMiraStatus(string text)
    {
        var status = Notice();
        status.Text = text;
        status.ToolTip = text;
        status.TextWrapping = TextWrapping.NoWrap;
        status.TextTrimming = TextTrimming.CharacterEllipsis;
        miraRows!.Children.Add(status);
    }

    private void UpdateMiraAnimation()
    {
        if (miraAnimations.Count > 0 && Expanded && SystemParameters.ClientAreaAnimation) miraAnimationTimer?.Start();
        else miraAnimationTimer?.Stop();
    }

    private void ResizeMiraGrid()
    {
        if (miraGrid == null) return;
        var scale = WidgetPresentation.ValidScale(placement?.ScalePercent ?? 100) / 100d;
        var width = (ActualWidth / scale - 24) / 8;
        var height = (ActualHeight / scale - 130) / 4;
        miraGrid.Height = 4 * Math.Clamp(Math.Min(width, height), 25, 72);
    }

    private FrameworkElement MiraKeyFace(PcLocalMiraKey key, string title)
    {
        var face = new Grid();
        face.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) });
        face.RowDefinitions.Add(new() { Height = GridLength.Auto });
        FrameworkElement icon;
        const string png = "data:image/png;base64,";
        if (key.Animation is "google" or "youtube" or "propig" && ReadMiraFrames(key.Animation) is { Length: > 0 } frames)
        {
            var image = new Image { Source = frames[miraFrame % frames.Length], Stretch = Stretch.Uniform, MaxHeight = 36, MaxWidth = 36 };
            miraAnimations.Add((image, frames));
            icon = image;
        }
        else if (key.Art is { } art && art.StartsWith(png, StringComparison.Ordinal))
        {
            using var stream = new MemoryStream(Convert.FromBase64String(art[png.Length..]));
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.StreamSource = stream;
            bitmap.EndInit();
            bitmap.Freeze();
            icon = new Image { Source = bitmap, Stretch = Stretch.Uniform, MaxHeight = 36, MaxWidth = 36 };
        }
        else
        {
            var glyph = new TextBlock
            {
                FontFamily = new FontFamily("Segoe MDL2 Assets"),
                FontSize = 12,
                Text = key.Kind switch
                {
                    "앱" => "\uE737", "웹" => "\uE774", "폴더" => "\uE8B7", "프로필" => "\uE80A",
                    "페이지" => "\uE7C3", "Codex" => "\uE756", "GitHub" => "\uE8A1", _ => "\uE765"
                }
            };
            glyph.SetResourceReference(TextBlock.ForegroundProperty, "HabitMint");
            icon = glyph;
        }
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        icon.VerticalAlignment = VerticalAlignment.Center;
        var detail = PcMiraBoxSpecial.StateLabel(key.State) ?? key.Detail;
        var caption = new TextBlock { Text = detail == null ? title : title + "\n" + detail, TextAlignment = TextAlignment.Center, FontSize = 9,
            TextTrimming = TextTrimming.CharacterEllipsis };
        Grid.SetRow(caption, 1);
        face.Children.Add(icon);
        face.Children.Add(caption);
        if (key.Kind is not ("Codex" or "GitHub")) return face;
        var tile = new Border { BorderThickness = new Thickness(2, 0, 0, 0), Padding = new Thickness(2, 0, 0, 0), Child = face };
        tile.SetResourceReference(BorderBrushProperty, key.State == PcMiraBoxSpecial.Failed ? "HabitMuted" : "HabitMint");
        return tile;
    }

    private BitmapFrame[] ReadMiraFrames(string animation)
    {
        if (miraFrames.TryGetValue(animation, out var frames)) return frames;
        try
        {
            var asset = Application.GetResourceStream(new Uri($"pack://application:,,,/ProPig.Habits;component/Assets/MiraBox/{animation}.gif"));
            using var stream = asset?.Stream;
            return miraFrames[animation] = stream == null ? [] :
                new GifBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames.ToArray();
        }
        catch (Exception error) when (error is IOException or NotSupportedException or FileFormatException)
        { return miraFrames[animation] = []; }
    }

    private void AddMiraMonitors(PcLocalMiraSettings config, string? focus)
    {
        var monitors = config.Monitors;
        var selected = Array.FindIndex(monitors, screen => screen.Id == config.EffectiveMonitorId);
        if (effectiveMonitor != config.EffectiveMonitorId)
        {
            effectiveMonitor = config.EffectiveMonitorId;
            miraMonitorPage = Math.Max(0, selected) / MiraTabsPerPage;
        }
        var lastPage = Math.Max(0, monitors.Length - 1) / MiraTabsPerPage;
        miraMonitorPage = Math.Clamp(miraMonitorPage, 0, lastPage);
        var reason = config.MonitorId == null ? "자동" : config.MonitorId == config.EffectiveMonitorId ? "선택됨" : "선택한 화면 연결 끊김 · 대체 화면";
        var heading = new WrapPanel();
        heading.Children.Add(Label("실행 화면 · " + (selected < 0 ? "연결된 화면 확인 불가" : $"{monitors[selected].Label} ({reason})")));
        var buttons = new Dictionary<string, Button>();
        Button Add(Panel row, string id, string label, Func<Task> action, bool command = false)
        {
            var button = Button(label, action, command);
            AutomationProperties.SetAutomationId(button, id);
            row.Children.Add(button);
            buttons.Add(id, button);
            return button;
        }
        var automatic = Add(heading, "mira-monitor-default", "자동", () => config.MonitorId == null
            ? Task.CompletedTask : Run("mira-monitor/default"), command: true);
        AutomationProperties.SetName(automatic, config.MonitorId == null ? "위젯 화면 자동 선택 · 선택됨" : "위젯 화면 자동 선택");
        if (config.MonitorId == null) automatic.SetResourceReference(BorderBrushProperty, "HabitMint");
        miraRows!.Children.Add(heading);
        if (monitors.Length == 0) return;
        var displays = new WrapPanel();
        AutomationProperties.SetName(displays, "실행 모니터");
        UseMiraWheel(displays, () => miraMonitorPage, lastPage, page => miraMonitorPage = page);
        void Pager(int step, string id, string label, string glyph)
        {
            var target = miraMonitorPage + step;
            var pager = Add(displays, id, glyph, () => { miraMonitorPage = target; RenderMira(id); return Task.CompletedTask; });
            pager.IsEnabled = target >= 0 && target <= lastPage;
            pager.ToolTip = $"{label} · {miraMonitorPage + 1} / {lastPage + 1}";
            AutomationProperties.SetName(pager, label);
        }
        if (lastPage > 0) Pager(-1, "mira-monitor-previous", "이전 모니터 목록", "‹");
        var first = miraMonitorPage * MiraTabsPerPage;
        for (var index = first; index < Math.Min(first + MiraTabsPerPage, monitors.Length); index++)
        {
            var monitor = monitors[index];
            var isTarget = selected == index;
            var isPicked = config.MonitorId == monitor.Id;
            var button = Add(displays, monitor.Id, monitor.Label, () => isPicked
                ? Task.CompletedTask : Run("mira-monitor/" + monitor.Id), command: true);
            if (isTarget) button.SetResourceReference(BorderBrushProperty, "HabitMint");
            AutomationProperties.SetName(button, monitor.Label + (isPicked ? " · 선택됨" :
                isTarget ? config.MonitorId == null ? " · 자동 실행 화면" : " · 대체 실행 화면" : ""));
            var current = index;
            button.PreviewKeyDown += (_, e) =>
            {
                var target = e.Key switch
                {
                    Key.Left or Key.Up => current - 1,
                    Key.Right or Key.Down => current + 1,
                    Key.Home => 0,
                    Key.End => monitors.Length - 1,
                    Key.PageUp => current - MiraTabsPerPage,
                    Key.PageDown => current + MiraTabsPerPage,
                    _ => int.MinValue
                };
                if (target == int.MinValue) return;
                e.Handled = true;
                target = Math.Clamp(target, 0, monitors.Length - 1);
                if (target / MiraTabsPerPage == miraMonitorPage) buttons[monitors[target].Id].Focus();
                else
                {
                    miraMonitorPage = target / MiraTabsPerPage;
                    RenderMira(monitors[target].Id);
                }
            };
        }
        if (lastPage > 0) Pager(1, "mira-monitor-next", "다음 모니터 목록", "›");
        miraRows.Children.Add(displays);
        if (focus != null && buttons.TryGetValue(focus, out var nextFocus))
            (nextFocus.IsEnabled ? nextFocus : buttons[monitors[first].Id]).Focus();
    }

    private void AddMiraTabs(PcLocalMiraBox current, bool canSelect, bool sync, string? focus)
    {
        var profiles = current.Profiles;
        if (profiles.Length == 0) return;
        var lastPage = (profiles.Length - 1) / MiraTabsPerPage;
        miraTabPage = Math.Min(miraTabPage, lastPage);
        var row = new Grid();
        UseMiraWheel(row, () => miraTabPage, lastPage, page => miraTabPage = page);
        var buttons = new Dictionary<string, Button>();
        void Add(string id, Button button, GridLength width)
        {
            Grid.SetColumn(button, row.ColumnDefinitions.Count);
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
            row.Children.Add(button);
            AutomationProperties.SetAutomationId(button, id);
            buttons.Add(id, button);
        }
        void Pager(int step, string label, string icon)
        {
            var id = step < 0 ? "mira-scenes-previous" : "mira-scenes-next";
            var target = miraTabPage + step;
            var pager = Button(icon, () => { miraTabPage = target; RenderMira(id); return Task.CompletedTask; });
            pager.IsEnabled = target >= 0 && target <= lastPage;
            AutomationProperties.SetName(pager, label);
            pager.ToolTip = $"{label} · {miraTabPage + 1} / {lastPage + 1}";
            Add(id, pager, GridLength.Auto);
        }
        if (lastPage > 0) Pager(-1, "이전 프로필 목록", "‹");
        var start = miraTabPage * MiraTabsPerPage;
        for (var index = start; index < start + MiraTabsPerPage; index++)
        {
            if (index >= profiles.Length)
            {
                row.ColumnDefinitions.Add(new ColumnDefinition());
                continue;
            }
            var profile = profiles[index];
            var selected = current.Selected?.ProfileId == profile.Id;
            var active = current.DeviceActive?.ProfileId == profile.Id;
            var name = MiraProfileName(profile, index);
            var tab = Button(name, () => !selected || (current.Following ? !sync : sync)
                ? ChoosePage(profile.Id, selected ? current.Selected!.PageId : profile.PreferredPageId)
                : Task.CompletedTask, command: canSelect);
            tab.IsEnabled = canSelect;
            tab.HorizontalAlignment = HorizontalAlignment.Stretch;
            var title = (TextBlock)tab.Content;
            title.TextWrapping = TextWrapping.NoWrap;
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            var face = new Grid();
            tab.Content = face;
            var caption = new DockPanel();
            if (active)
            {
                var dot = new Ellipse { Width = 6, Height = 6, VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 4, 2), IsHitTestVisible = false };
                dot.SetResourceReference(Shape.FillProperty, "HabitMint");
                caption.Children.Add(dot);
            }
            caption.Children.Add(title);
            face.Children.Add(caption);
            if (selected)
            {
                var underline = new Rectangle { Height = 2, MinWidth = 6, VerticalAlignment = VerticalAlignment.Bottom,
                    IsHitTestVisible = false };
                underline.SetResourceReference(Shape.FillProperty, "HabitMint");
                face.Children.Add(underline);
            }
            var description = name + (selected ? " · 선택됨" : "") + (active ? " · 기기 활성" : "");
            AutomationProperties.SetName(tab, description);
            tab.ToolTip = description;
            var tabIndex = index;
            tab.PreviewKeyDown += (_, e) =>
            {
                var target = e.Key switch
                {
                    Key.Left => (tabIndex + profiles.Length - 1) % profiles.Length,
                    Key.Right => (tabIndex + 1) % profiles.Length,
                    Key.Home => 0,
                    Key.End => profiles.Length - 1,
                    _ => -1
                };
                if (target < 0) return;
                e.Handled = true;
                if (target / MiraTabsPerPage == miraTabPage) buttons[profiles[target].Id].Focus();
                else
                {
                    miraTabPage = target / MiraTabsPerPage;
                    RenderMira(profiles[target].Id);
                }
            };
            Add(profile.Id, tab, new GridLength(1, GridUnitType.Star));
        }
        if (lastPage > 0) Pager(1, "다음 프로필 목록", "›");
        miraRows!.Children.Add(row);
        if (focus != null && buttons.TryGetValue(focus, out var nextFocus))
        {
            var available = nextFocus.IsEnabled ? nextFocus : buttons.GetValueOrDefault(current.Selected?.ProfileId ?? "")
                ?? buttons.Values.FirstOrDefault(candidate => candidate.IsEnabled);
            available?.Focus();
        }
    }

    private void UseMiraWheel(FrameworkElement element, Func<int> current, int lastPage, Action<int> select)
    {
        if (lastPage == 0) return;
        element.PreviewMouseWheel += (_, args) =>
        {
            var next = Math.Clamp(current() - Math.Sign(args.Delta), 0, lastPage);
            if (next == current()) return;
            args.Handled = true;
            select(next);
            RenderMira();
        };
    }

    private static string MiraProfileName(PcLocalMiraProfile profile, int index) => profile.Title ?? $"프로필 {index + 1}";

    private void AddMiraPages(PcLocalMiraBox current, bool canSelect)
    {
        var profiles = current.Profiles;
        var selectedIndex = Array.FindIndex(profiles, profile => profile.Id == current.Selected?.ProfileId);
        var selected = selectedIndex < 0 ? null : profiles[selectedIndex];
        var pageIndex = selected == null ? -1 : Array.FindIndex(selected.Pages, page => page.Id == current.Selected?.PageId);
        if (selected == null || pageIndex < 0)
        {
            miraRows!.Children.Add(Label("위젯 표시 · 페이지 확인 불가"));
        }
        else
        {
            var displayed = Label($"위젯 표시 · {MiraProfileName(selected, selectedIndex)} · {selected.Pages[pageIndex].Number} / {selected.Pages.Length} 페이지");
            if (current.Settings == null) miraRows!.Children.Add(displayed);
            else
            {
                var pager = new DockPanel { HorizontalAlignment = HorizontalAlignment.Left };
                void Page(int offset, string label, string icon, Dock position)
                {
                    var index = pageIndex + offset;
                    var enabled = canSelect && index >= 0 && index < selected.Pages.Length;
                    var page = Button(icon, () => ChoosePage(selected.Id, selected.Pages[index].Id), command: enabled);
                    page.IsEnabled = enabled;
                    AutomationProperties.SetName(page, label);
                    page.ToolTip = label;
                    DockPanel.SetDock(page, position);
                    pager.Children.Add(page);
                }
                Page(-1, "이전 페이지", "‹", Dock.Left);
                Page(1, "다음 페이지", "›", Dock.Right);
                displayed.VerticalAlignment = VerticalAlignment.Center;
                displayed.Margin = new Thickness(0, 2, 5, 3);
                pager.Children.Add(displayed);
                miraRows!.Children.Add(pager);
            }
        }
        var activeIndex = Array.FindIndex(profiles, profile => profile.Id == current.DeviceActive?.ProfileId);
        var activePage = activeIndex < 0 ? null : profiles[activeIndex].Pages.FirstOrDefault(page => page.Id == current.DeviceActive!.PageId);
        miraRows!.Children.Add(Label(activePage == null ? "기기 활성 · 페이지 확인 불가" :
            $"기기 활성 · {MiraProfileName(profiles[activeIndex], activeIndex)} · {activePage.Number}페이지"));
    }

    private Task ChoosePage(string profile, string page) => deck?.Settings?.SyncDevice == true
        ? deck.SyncRevision is { } token ? Run($"mira-sync/{token}/{profile}/{page}") : Task.CompletedTask
        : Run($"mira-view/{profile}/{page}");

    private void AddDockGroup(string part, string heading, string[] ids)
    {
        var group = new StackPanel();
        group.Children.Add(Label(heading));
        var buttons = new WrapPanel();
        foreach (var id in ids) buttons.Children.Add(Button(PcWidgetActions.Names[id], () => Run(id), command: true));
        group.Children.Add(buttons);
        AddPart(part, group);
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
        retry.IsEnabled = !IsRunning;
        result.ToolTip = result.Text;
        if (localWarning != null)
            localWarning.Text = permitted ? "" : "Windows 동작을 사용하려면 기존 계정으로 연결해 주세요.";
    }

    private async Task Run(string target, string? keyName = null, (long Layout, int Index)? key = null, bool plugin = false)
    {
        if (IsRunning || !Expanded || canRun?.Invoke() != true || execute == null) return;
        IsRunning = true;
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
            if (!disposed) { Refresh(); UpdateCommands(); ActionFinished?.Invoke(); }
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        timer.Stop();
        miraAnimationTimer?.Stop();
        miraChangeTimer?.Stop();
        miraWatcher?.Dispose();
        if (owner != null) owner.WidgetCollapseChanged -= UpdatePolling;
        system?.Dispose();
    }
}
