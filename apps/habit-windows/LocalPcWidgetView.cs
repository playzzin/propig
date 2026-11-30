using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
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
    private readonly TextBlock? clock, date;
    private readonly StackPanel? miraRows, miraOptions;
    private readonly Expander? settings;
    private readonly TextBlock? localWarning;
    private Func<Task>? recover;
    private ProPigWindow? owner;
    private LocalPcSystem? system;
    private PcMiraBoxDevice.Reader? guestMira;
    private PcLocalMiraBox? deck;
    private string? miraShape;
    private bool disposed;

    internal bool IsRunning { get; private set; }
    internal event Action? ActionFinished;

    internal LocalPcWidgetView(DesktopSurface surface, Func<string, Task<string>>? execute = null,
        Func<bool>? canRun = null, Func<PcLocalMiraBox>? readMira = null)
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
            content.Children.Add(result);
        }
        if (surface is DesktopSurface.System or DesktopSurface.MiraBox) content.Children.Add(measured);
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
            AddPart("counts", Label());
            miraRows = new StackPanel();
            content.Children.Add(miraRows);
            AddPart("legend", Label("앱·폴더 키 실행 · 웹 키는 온라인 화면에서 사용 · 기타 키는 기기에서 사용"));
            miraOptions = new StackPanel();
            settings = Settings("MiraBox 로컬 설정", miraOptions);
        }
        timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(surface == DesktopSurface.Clock ? 1 : 4) };
        timer.Tick += (_, _) => Refresh();
        Loaded += (_, _) =>
        {
            owner = Window.GetWindow(this) as ProPigWindow;
            if (owner != null) owner.WidgetCollapseChanged += UpdatePolling;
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
        if (IsVisible) RefreshSystemDetails();
    }

    private bool Expanded => !disposed && IsLoaded && IsVisible && owner?.IsWidgetCollapsed != true;
    private void UpdatePolling()
    {
        if (!Expanded)
        {
            timer.Stop();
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

    private void RefreshMira()
    {
        deck = readMira != null ? readMira() : (guestMira ??= PcMiraBoxDevice.CreateLocalReader()).ReadLocal(includeArt: false);
        measured.Text = (deck.Online switch { true => "기기 연결됨", false => "기기 연결 끊김", _ => "기기 연결 미확인" }) +
            " · " + Stamp(DateTimeOffset.FromUnixTimeMilliseconds(deck.UpdatedAt));
        ((TextBlock)parts["counts"]).Text = $"프로필 {deck.Profiles.Length} · 페이지 {deck.Profiles.Sum(p => p.Pages.Length)} · 현재 키 {deck.Slots.Length}";
        // Timestamps and refreshed one-use switch offers do not move keyboard focus.
        var shape = JsonSerializer.Serialize(new { deck.Online, deck.LayoutId, deck.HasPage, deck.Selected,
            deck.Following, deck.Profiles, deck.Slots, deck.Settings, CanSync = deck.SyncRevision != null });
        if (miraShape == shape) return;
        miraShape = shape;
        commands.Clear();
        miraRows!.Children.Clear();
        miraOptions!.Children.Clear();
        miraRows.Children.Add(Label(deck.HasPage ? deck.ProfileTitle ?? "Stream Dock XL" : "표시할 Stream Dock XL 페이지가 없습니다."));
        if (deck.Settings is { } config)
        {
            miraOptions.Children.Add(Button(config.SyncDevice ? "기기 동기화 끄기" : "기기 동기화 켜기",
                () => Run(config.SyncDevice ? "mira-sync-off" : "mira-sync-on"), command: true));
            miraOptions.Children.Add(Label("실행 모니터 · " + (config.MonitorId == null ? "Windows 기본 위치" :
                config.Monitors.FirstOrDefault(m => m.Id == config.MonitorId)?.Label ?? "선택한 모니터 연결 끊김")));
            var displays = new WrapPanel();
            displays.Children.Add(Button("Windows 기본 위치", () => Run("mira-monitor/default"), command: true));
            foreach (var display in config.Monitors)
                displays.Children.Add(Button(display.Label, () => Run("mira-monitor/" + display.Id), command: true));
            miraOptions.Children.Add(displays);
            if (!config.SyncDevice || deck.SyncRevision != null)
            {
                foreach (var profile in deck.Profiles)
                {
                    var pages = new WrapPanel();
                    foreach (var page in profile.Pages)
                        pages.Children.Add(Button($"{page.Number}쪽", () => ChoosePage(profile.Id, page.Id), command: true));
                    var profilePages = new Expander { Header = profile.Title ?? "프로필", Content = pages,
                        IsExpanded = deck.Selected?.ProfileId == profile.Id };
                    miraRows.Children.Add(profilePages);
                }
            }
            else miraRows.Children.Add(Label("기기 동기화를 사용하려면 Stream Dock에서 연결된 XL을 선택해 주세요."));
        }
        if (!deck.Following) miraRows.Children.Add(Button("기기 활성 페이지로 돌아가기", () => Run("mira-follow"), command: true));
        var keys = new WrapPanel();
        var layout = deck.LayoutId;
        foreach (var key in deck.Slots)
        {
            var name = $"{key.Index + 1} · {key.Title ?? key.Kind}";
            var runnable = deck.Online == true && layout.HasValue && key.Mode is "local" or "confirm" && key.Kind is "앱" or "폴더";
            var keyButton = Button(name, () => Run($"mira-key/{layout}/{key.Index}"), command: runnable);
            keyButton.IsEnabled = runnable;
            keyButton.MaxWidth = 180;
            keyButton.ToolTip = name;
            keys.Children.Add(keyButton);
        }
        miraRows.Children.Add(keys);
        miraRows.Children.Add(Button("Stream Dock 제어판", () => Run("mira-controls"), command: true));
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
        retry.IsEnabled = !IsRunning;
        if (localWarning != null)
            localWarning.Text = permitted ? "" : "Windows 동작을 사용하려면 기존 계정으로 연결해 주세요.";
    }

    private async Task Run(string target)
    {
        if (IsRunning || !Expanded || canRun?.Invoke() != true || execute == null) return;
        IsRunning = true;
        result.Text = "Windows에 요청하는 중…";
        UpdateCommands();
        try { result.Text = await execute(target); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException or JsonException)
        { result.Text = "Windows 요청의 결과를 확인하지 못했습니다."; }
        finally
        {
            IsRunning = false;
            if (!disposed) { Refresh(); ActionFinished?.Invoke(); }
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        timer.Stop();
        if (owner != null) owner.WidgetCollapseChanged -= UpdatePolling;
        system?.Dispose();
    }
}
