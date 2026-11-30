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
    private readonly Func<Action, IDisposable>? watchMira;
    private IDisposable? miraChanges;
    private readonly StackPanel content = new() { Margin = new Thickness(12, 9, 12, 10) };
    private readonly Dictionary<string, FrameworkElement> parts = new();
    private readonly TextBlock connection = Notice(), result = Notice(), measured = Notice();
    private readonly Button retry;
    private readonly DispatcherTimer timer;
    private readonly List<Button> commands = [];
    private readonly Dictionary<int, Button> miraKeyButtons = new();
    private readonly TextBlock? clock, date;
    private readonly StackPanel? miraRows, miraOptions, miraFooter;
    private readonly DockPanel? miraContent;
    private readonly UniformGrid? miraKeys;
    private readonly Dictionary<int, TextBlock> miraKeyTitles = [];
    private readonly Dictionary<int, FrameworkElement> miraKeyArt = [];
    private readonly HashSet<int> runnableMiraKeys = [];
    private int? focusedMiraKey;
    private readonly Expander? settings;
    private readonly TextBlock? localWarning;
    private Func<Task>? recover;
    private ProPigWindow? owner;
    private LocalPcSystem? system;
    private PcMiraBoxDevice.Reader? guestMira;
    private PcLocalMiraBox? deck;
    private string? miraShape;
    private const int MiraTabsPerPage = 5;
    private int miraTabPage, selectedMiraTabPage = -1;
    private int miraMonitorPage;
    private string? effectiveMonitor;
    private (long Layout, int Index)? keyFeedback;
    private bool hasMiraResult;
    private (string? Profile, bool Following) miraSelection;
    private bool disposed;

    internal bool IsRunning { get; private set; }
    internal int? FocusedMiraKey => focusedMiraKey is int index && miraKeyButtons.GetValueOrDefault(index)?.IsKeyboardFocused == true ? index : null;
    internal event Action? ActionFinished;

    internal void RestoreMiraFocus(int index, bool moveFocus)
    {
        if (!miraKeyButtons.ContainsKey(index)) return;
        SetMiraKeyTab(index);
        if (moveFocus) miraKeyButtons[index].Focus();
    }

    internal LocalPcWidgetView(DesktopSurface surface, Func<string, Task<string>>? execute = null,
        Func<bool>? canRun = null, Func<PcLocalMiraBox>? readMira = null, Func<Action, IDisposable>? watchMira = null)
    {
        this.surface = surface;
        this.execute = execute;
        this.canRun = canRun;
        this.readMira = readMira;
        this.watchMira = watchMira;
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
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
            miraContent = new DockPanel { Margin = new Thickness(8, 5, 8, 5) };
            Content = miraContent;
            content.Children.Clear();
            content.Margin = new Thickness(0);
            content.Children.Add(SingleLine(connection));
            content.Children.Add(retry);
            miraRows = new StackPanel();
            content.Children.Add(miraRows);
            DockPanel.SetDock(content, Dock.Top);
            miraContent.Children.Add(content);
            miraFooter = new StackPanel();
            DockPanel.SetDock(miraFooter, Dock.Bottom);
            miraContent.Children.Add(miraFooter);
            miraFooter.Children.Add(SingleLine(result));
            miraOptions = new StackPanel();
            settings = new Expander { Header = "MiraBox 로컬 설정", Content = miraOptions, Visibility = Visibility.Collapsed };
            settings.Collapsed += (_, _) => CloseMiraSettings();
            miraFooter.Children.Add(settings);
            miraKeys = new UniformGrid { Columns = 8, Rows = 4, Margin = new Thickness(-2, 1, -2, 1) };
            AutomationProperties.SetName(miraKeys, "선택한 페이지 키 배치");
            miraContent.Children.Add(miraKeys);
            SizeChanged += (_, _) => SizeMiraKeys();
        }
        timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(surface == DesktopSurface.Clock ? 1 : 4) };
        timer.Tick += (_, _) => Refresh();
        Loaded += (_, _) =>
        {
            owner = Window.GetWindow(this) as ProPigWindow;
            if (owner != null) owner.WidgetCollapseChanged += UpdatePolling;
            UpdatePolling();
        };
        Unloaded += (_, _) =>
        {
            if (owner != null) owner.WidgetCollapseChanged -= UpdatePolling;
            owner = null;
            StopMiraChanges();
            timer.Stop();
            system?.Pause();
        };
        IsVisibleChanged += (_, _) => UpdatePolling();
        SetConnectionStatus("온라인 화면을 확인하는 중입니다.");
    }

    internal void SetConnectionStatus(string message, Func<Task>? retryOnline = null, bool checkedOnline = false,
        string retryLabel = "온라인 화면 다시 확인")
    {
        if (disposed) return;
        var time = checkedOnline && surface != DesktopSurface.MiraBox ? "\n온라인 화면 확인 · " + Stamp(DateTimeOffset.UtcNow) : "";
        connection.Text = message + time;
        if (surface == DesktopSurface.MiraBox) connection.ToolTip = connection.Text;
        recover = retryOnline;
        ((TextBlock)retry.Content).Text = retryLabel;
        AutomationProperties.SetName(retry, retryLabel);
        retry.Visibility = retryOnline == null ? Visibility.Collapsed : Visibility.Visible;
        UpdateCommands();
    }

    internal void OpenSettings()
    {
        if (settings == null) return;
        if (miraKeys != null)
        {
            settings.Visibility = Visibility.Visible;
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            miraKeys.MinHeight = 120;
        }
        settings.IsExpanded = true;
        settings.BringIntoView();
        settings.Focus();
    }

    private void CloseMiraSettings()
    {
        if (miraKeys == null || settings == null) return;
        settings.Visibility = Visibility.Collapsed;
        VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
        miraKeys.MinHeight = 0;
    }

    private DesktopWidgetPlacement? placement;
    internal void ApplyPresentation(DesktopWidgetPlacement value)
    {
        placement = value;
        var scale = WidgetPresentation.ValidScale(value.ScalePercent) / 100d;
        (miraContent as FrameworkElement ?? content).LayoutTransform = new ScaleTransform(scale, scale);
        foreach (var (key, control) in parts)
            control.Visibility = value.IsVisible(key) ? Visibility.Visible : Visibility.Collapsed;
        if (IsVisible) RefreshSystemDetails();
        SizeMiraKeys();
    }

    private bool Expanded => !disposed && IsLoaded && IsVisible && owner?.IsWidgetCollapsed != true;
    private void UpdatePolling()
    {
        if (!Expanded)
        {
            StopMiraChanges();
            timer.Stop();
            system?.Pause();
            return;
        }
        if (surface == DesktopSurface.MiraBox)
        {
            if (miraChanges != null) return;
            var generation = ++miraWatchGeneration;
            void Invalidate() => Dispatcher.BeginInvoke(() => { if (generation == miraWatchGeneration) Refresh(); });
            miraChanges = watchMira?.Invoke(Invalidate) ?? PcMiraBoxDevice.Changes.Subscribe(Invalidate);
            Refresh();
            return;
        }
        if (timer.IsEnabled) return;
        Refresh();
        if (surface != DesktopSurface.Dock) timer.Start();
    }

    private int miraWatchGeneration;
    private void StopMiraChanges()
    {
        miraWatchGeneration++;
        miraChanges?.Dispose();
        miraChanges = null;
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
        deck = readMira != null ? readMira() : (guestMira ??= PcMiraBoxDevice.CreateLocalReader()).ReadLocal();
        measured.Text = "Stream Dock XL · " + (deck.UnavailableReason switch
        {
            "unsupported-device" => "XL 미선택",
            "config-unavailable" => "설정 확인 필요",
            _ => deck.Online switch { true => "기기 연결됨", false => "기기 연결 끊김", _ => "기기 연결 미확인" }
        });
        measured.ToolTip = measured.Text;
        if (!hasMiraResult && !IsRunning)
        {
            result.Text = deck.UnavailableReason switch
            {
                "unsupported-device" => PcMiraBoxDevice.Reader.UnsupportedDevice,
                "config-unavailable" => PcMiraBoxDevice.Reader.ConfigUnavailable,
                _ when deck.Online == false => "선택한 MiraBox의 USB 연결을 확인해 주세요.",
                _ => ""
            };
            result.ToolTip = result.Text;
        }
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
            deck.Following, deck.Profiles, deck.Slots, deck.Settings, CanSync = deck.SyncRevision != null });
        if (miraShape == shape) return;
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
        miraKeyTitles.Clear();
        miraKeyArt.Clear();
        runnableMiraKeys.Clear();
        if (measured.Parent is DockPanel previousHeading) previousHeading.Children.Remove(measured);
        miraRows!.Children.Clear();
        miraOptions!.Children.Clear();
        miraKeys!.Children.Clear();
        var canSelect = deck.UnavailableReason == null && deck.Settings is { } config &&
            (!config.SyncDevice || deck.SyncRevision != null);
        var heading = new DockPanel();
        var controls = new StackPanel { Orientation = Orientation.Horizontal };
        DockPanel.SetDock(controls, Dock.Right);
        heading.Children.Add(controls);
        controls.Children.Add(MiraControl("↻", "새로고침", () =>
        {
            if (!IsRunning) { hasMiraResult = false; keyFeedback = null; }
            Refresh();
            return Task.CompletedTask;
        }));
        controls.Children.Add(MiraControl("▣", "Stream Dock 제어판", () => Run("mira-controls"), command: true));
        controls.Children.Add(MiraControl("⚙", "MiraBox 로컬 설정", () =>
        {
            if (settings?.IsExpanded == true) settings.IsExpanded = false;
            else OpenSettings();
            return Task.CompletedTask;
        }));
        heading.Children.Add(measured);
        miraRows.Children.Add(heading);
        if (deck.Settings is { } settingsData)
        {
            miraOptions.Children.Add(Button(settingsData.SyncDevice ? "기기 동기화 끄기" : "기기 동기화 켜기",
                () => Run(settingsData.SyncDevice ? "mira-sync-off" : "mira-sync-on"), command: true));
        }
        AddMiraTabs(deck, canSelect, deck.Settings?.SyncDevice == true, focus);
        AddMiraPages(deck, canSelect);

        var layout = deck.LayoutId;
        var hints = new HashSet<string>();
        var slots = deck.Slots.ToDictionary(key => key.Index);
        for (var index = 0; index < 32; index++)
        {
            if (!slots.TryGetValue(index, out var key))
            {
                var empty = new Grid();
                var dot = new Ellipse { Width = 3, Height = 3, Opacity = .38,
                    VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
                dot.SetResourceReference(Shape.FillProperty, "HabitMuted");
                empty.Children.Add(dot);
                AutomationProperties.SetName(empty, $"{index + 1}번 키, 비어 있음");
                miraKeys.Children.Add(empty);
                continue;
            }

            var name = $"{key.Index + 1} · {key.Title ?? key.Kind}";
            var hint = key.UnavailableReason switch
            {
                "local-target-unavailable" => PcMiraBoxDevice.Reader.LocalTargetUnavailable,
                PcMiraBoxSpecial.Missing or PcMiraBoxSpecial.Invalid or PcMiraBoxSpecial.Unresponsive => PcMiraBoxSpecial.Explain(key.UnavailableReason),
                _ when key.Mode == "hardware" => "이 키는 Stream Dock 기기에서 사용할 수 있습니다.",
                _ when key.Kind == "웹" => PcMiraBoxDevice.Reader.OnlineRequired,
                _ when deck.Online == false => "Stream Dock XL의 USB 연결을 확인해 주세요.",
                _ when !layout.HasValue => PcMiraBoxDevice.Reader.FollowToRun,
                _ => null
            };
            if (hint != null) hints.Add(hint);
            var state = PcMiraBoxSpecial.StateLabel(key.State);
            var runnable = layout.HasValue && deck.Online == true && (hint == null ||
                key is { Mode: "confirm", UnavailableReason: PcMiraBoxSpecial.Unresponsive });
            if (runnable) runnableMiraKeys.Add(index);
            var description = string.Join(", ", new[] { name, state, hint, key.Mode == "confirm" ? "실행 확인" : null }
                .Where(part => !string.IsNullOrEmpty(part)));
            var keyButton = Button(description,
                () => runnable && layout is long revision ? Run($"mira-key/{revision}/{key.Index}", name, (revision, key.Index), key.Mode == "confirm")
                    : Task.CompletedTask);
            keyButton.SetResourceReference(StyleProperty, "HabitMiraKey");
            keyButton.Padding = new Thickness(1);
            keyButton.MinWidth = keyButton.MinHeight = 0;
            keyButton.Margin = new Thickness(2);
            keyButton.HorizontalAlignment = HorizontalAlignment.Stretch;
            keyButton.VerticalAlignment = VerticalAlignment.Stretch;
            keyButton.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            keyButton.VerticalContentAlignment = VerticalAlignment.Stretch;
            keyButton.BorderThickness = new Thickness(1, 1.5, 1, 1);
            keyButton.ToolTip = description;
            ToolTipService.SetShowsToolTipOnKeyboardFocus(keyButton, true);
            keyButton.Tag = hint;
            AutomationProperties.SetName(keyButton, state == null ? name : $"{name} · {state}");
            AutomationProperties.SetAutomationId(keyButton, $"mira-key-{index}");
            AutomationProperties.SetHelpText(keyButton, hint ?? "");
            keyButton.GotKeyboardFocus += (_, _) => SetMiraKeyTab(key.Index);
            keyButton.PreviewKeyDown += (_, e) => MoveMiraKey(e, key.Index);
            keyButton.Content = BuildMiraKey(key, hint);
            miraKeyButtons.Add(index, keyButton);
            miraKeys.Children.Add(keyButton);
        }
        SetMiraKeyTab(focusedMiraKey is int previous && miraKeyButtons.ContainsKey(previous) ? previous
            : miraKeyButtons.Count > 0 ? miraKeyButtons.Keys.Min() : null);
        miraOptions.Children.Add(Label($"프로필 {deck.Profiles.Length} · 페이지 {deck.Profiles.Sum(p => p.Pages.Length)} · 현재 키 {deck.Slots.Length}"));
        miraOptions.Children.Add(Label("? 확인 후 실행 · ⊘ 기기 전용 또는 실행 불가 · … 실행 중 · ✓ 완료 · × 실패"));
        foreach (var explanation in hints) miraOptions.Children.Add(Label(explanation));
        while (miraFooter!.Children.Count > 2) miraFooter.Children.RemoveAt(0);
        if (deck.Settings is { } monitors) AddMiraMonitors(monitors, focus);
        UpdateCommands();
        SizeMiraKeys();
        if (focus?.StartsWith("mira-key-", StringComparison.Ordinal) == true)
        {
            var replacement = miraKeyButtons.Values.FirstOrDefault(candidate => AutomationProperties.GetAutomationId(candidate) == focus);
            (replacement ?? (focusedMiraKey is int selected ? miraKeyButtons[selected] : null))?.Focus();
        }
    }

    private FrameworkElement BuildMiraKey(PcLocalMiraKey key, string? hint)
    {
        var face = new Grid { ClipToBounds = true };
        face.RowDefinitions.Add(new RowDefinition());
        face.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var art = MiraArtwork(key);
        art.HorizontalAlignment = HorizontalAlignment.Center;
        art.VerticalAlignment = VerticalAlignment.Center;
        face.Children.Add(art);
        var title = new TextBlock { Text = key.Title ?? key.Kind, FontSize = 12, FontWeight = FontWeights.SemiBold,
            TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis,
            LineHeight = 14, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, Height = 28, ClipToBounds = true };
        Grid.SetRow(title, 1);
        face.Children.Add(title);
        var marker = key.State switch
        {
            "running" => "…", "completed" => "✓", "failed" => "×", "confirmation-needed" => "?",
            _ => key.Mode == "confirm" ? "?" : hint != null ? "⊘" : ""
        };
        if (marker.Length > 0)
        {
            var badge = new TextBlock { Text = marker, FontSize = 11, FontWeight = FontWeights.Bold,
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
            badge.SetResourceReference(TextBlock.BackgroundProperty, "HabitWidgetSurface");
            face.Children.Add(badge);
        }
        miraKeyArt[key.Index] = art;
        miraKeyTitles[key.Index] = title;
        return face;
    }

    private static FrameworkElement MiraArtwork(PcLocalMiraKey key)
    {
        if (key.Kind is not ("Codex" or "GitHub") && key.Art is { } art)
        {
            try
            {
                using var stream = new MemoryStream(Convert.FromBase64String(art));
                var image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.StreamSource = stream;
                image.EndInit();
                image.Freeze();
                return new System.Windows.Controls.Image { Source = image, Stretch = Stretch.Uniform };
            }
            catch (Exception error) when (error is FormatException or IOException or NotSupportedException) { }
        }
        var glyph = key.Kind switch
        {
            "앱" => "\uE737", "폴더" => "\uE8B7", "웹" => "\uE774", "Codex" => "\uE756", "GitHub" => "\uE8A1",
            "단축키" => "\uE765", _ => "\uE80A"
        };
        var icon = new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe MDL2 Assets"), TextAlignment = TextAlignment.Center };
        icon.SetResourceReference(TextBlock.ForegroundProperty, "HabitMint");
        return icon;
    }

    private void SizeMiraKeys()
    {
        if (miraKeys == null) return;
        var scale = ((miraContent!.LayoutTransform as ScaleTransform)?.ScaleX) ?? 1;
        var compact = ActualWidth / scale < 470 || ActualHeight / scale < 350;
        foreach (var (index, art) in miraKeyArt)
        {
            var edge = compact ? 23 : 42;
            art.MaxWidth = art.MaxHeight = edge;
            if (art is TextBlock glyph) glyph.FontSize = compact ? 16 : 29;
            miraKeyTitles[index].Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    private void SetMiraKeyTab(int? index)
    {
        focusedMiraKey = index;
        foreach (var (slot, button) in miraKeyButtons) button.IsTabStop = slot == index;
    }

    private void MoveMiraKey(System.Windows.Input.KeyEventArgs e, int index)
    {
        if (e.Key is Key.PageUp or Key.PageDown && deck is { UnavailableReason: null, Settings: { } config } view &&
            (!config.SyncDevice || view.SyncRevision != null) && !IsRunning)
        {
            var profile = view.Profiles.FirstOrDefault(item => item.Id == view.Selected?.ProfileId);
            var page = profile == null ? -1 : Array.FindIndex(profile.Pages, item => item.Id == view.Selected?.PageId);
            var target = page + (e.Key == Key.PageUp ? -1 : 1);
            e.Handled = true;
            if (profile != null && page >= 0 && target >= 0 && target < profile.Pages.Length)
                _ = ChoosePage(profile.Id, profile.Pages[target].Id);
            return;
        }
        if (e.Key is Key.Home or Key.End)
        {
            e.Handled = true;
            miraKeyButtons[e.Key == Key.Home ? miraKeyButtons.Keys.Min() : miraKeyButtons.Keys.Max()].Focus();
            return;
        }
        var step = e.Key switch { Key.Left => -1, Key.Right => 1, Key.Up => -8, Key.Down => 8, _ => 0 };
        if (step == 0) return;
        e.Handled = true;
        for (var target = index + step; target is >= 0 and < 32; target += step)
        {
            if (Math.Abs(step) == 1 && target / 8 != index / 8) break;
            if (miraKeyButtons.TryGetValue(target, out var button)) { button.Focus(); break; }
        }
    }

    private Button MiraControl(string text, string name, Func<Task> action, bool command = false)
    {
        var button = Button(text, action, command);
        button.Padding = new Thickness(4, 1, 4, 1);
        button.Margin = new Thickness(1, 1, 1, 1);
        button.MinHeight = 22;
        button.MinWidth = 0;
        var label = SingleLine((TextBlock)button.Content);
        label.FontSize = 11;
        label.Margin = new Thickness(0);
        button.ToolTip = name;
        AutomationProperties.SetName(button, name);
        return button;
    }

    private static TextBlock SingleLine(TextBlock label)
    {
        label.TextWrapping = TextWrapping.NoWrap;
        label.TextTrimming = TextTrimming.CharacterEllipsis;
        label.Margin = new Thickness(0, 0, 0, 2);
        return label;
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
        var row = new DockPanel();
        var displays = new StackPanel { Orientation = Orientation.Horizontal };
        DockPanel.SetDock(displays, Dock.Right);
        row.Children.Add(displays);
        var heading = SingleLine(Label("실행 화면 · " + (selected < 0 ? "연결된 화면 확인 불가" : $"{monitors[selected].Label} ({reason})")));
        heading.FontSize = 11;
        heading.ToolTip = heading.Text;
        heading.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(heading);
        var buttons = new Dictionary<string, Button>();
        Button Add(Panel row, string id, string label, Func<Task> action, bool command = false)
        {
            var button = MiraControl(label, label, action, command);
            button.MaxWidth = 74;
            AutomationProperties.SetAutomationId(button, id);
            row.Children.Add(button);
            buttons.Add(id, button);
            return button;
        }
        var automatic = Add(displays, "mira-monitor-default", "자동", () => config.MonitorId == null
            ? Task.CompletedTask : Run("mira-monitor/default"), command: true);
        AutomationProperties.SetName(automatic, config.MonitorId == null ? "위젯 화면 자동 선택 · 선택됨" : "위젯 화면 자동 선택");
        if (config.MonitorId == null) automatic.SetResourceReference(BorderBrushProperty, "HabitMint");
        miraFooter!.Children.Insert(0, row);
        if (monitors.Length == 0) return;
        AutomationProperties.SetName(displays, "실행 모니터");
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
            var pager = MiraControl(icon, label, () => { miraTabPage = target; RenderMira(id); return Task.CompletedTask; });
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
            var tab = MiraControl(name, name, () => !selected || (current.Following ? !sync : sync)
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

    private static string MiraProfileName(PcLocalMiraProfile profile, int index) => profile.Title ?? $"프로필 {index + 1}";

    private void AddMiraPages(PcLocalMiraBox current, bool canSelect)
    {
        var profiles = current.Profiles;
        var selectedIndex = Array.FindIndex(profiles, profile => profile.Id == current.Selected?.ProfileId);
        var selected = selectedIndex < 0 ? null : profiles[selectedIndex];
        var pageIndex = selected == null ? -1 : Array.FindIndex(selected.Pages, page => page.Id == current.Selected?.PageId);
        var row = new DockPanel();
        var controls = new StackPanel { Orientation = Orientation.Horizontal };
        DockPanel.SetDock(controls, Dock.Right);
        row.Children.Add(controls);
        if (selected != null && pageIndex >= 0 && current.Settings != null)
        {
            void Page(int offset, string label, string icon)
            {
                var index = pageIndex + offset;
                var enabled = canSelect && index >= 0 && index < selected.Pages.Length;
                var page = MiraControl(icon, label, () => ChoosePage(selected.Id, selected.Pages[index].Id), command: enabled);
                page.IsEnabled = enabled;
                AutomationProperties.SetAutomationId(page, offset < 0 ? "mira-page-previous" : "mira-page-next");
                controls.Children.Add(page);
            }
            Page(-1, "이전 페이지", "‹");
            Page(1, "다음 페이지", "›");
        }
        if (!current.Following)
        {
            var follow = MiraControl("↳", "기기 활성 페이지로 돌아가기", () => Run("mira-follow"), command: current.UnavailableReason == null);
            follow.IsEnabled = current.UnavailableReason == null;
            controls.Children.Add(follow);
        }
        var locations = new UniformGrid { Rows = 1, Columns = 2, VerticalAlignment = VerticalAlignment.Center };
        void Location(string display, string full)
        {
            var label = SingleLine(Label(display));
            label.FontSize = 11;
            label.ToolTip = full;
            AutomationProperties.SetName(label, full);
            locations.Children.Add(label);
        }
        if (selected == null || pageIndex < 0) Location("위젯 표시 · —", "위젯 표시 · 페이지 확인 불가");
        else Location($"표시 {selected.Pages[pageIndex].Number}/{selected.Pages.Length} · {MiraProfileName(selected, selectedIndex)}",
            $"위젯 표시 · {MiraProfileName(selected, selectedIndex)} · {selected.Pages[pageIndex].Number} / {selected.Pages.Length} 페이지");
        var activeIndex = Array.FindIndex(profiles, profile => profile.Id == current.DeviceActive?.ProfileId);
        var activePage = activeIndex < 0 ? null : profiles[activeIndex].Pages.FirstOrDefault(page => page.Id == current.DeviceActive!.PageId);
        if (activePage == null) Location("기기 활성 · —", "기기 활성 · 페이지 확인 불가");
        else Location($"기기 {activePage.Number} · {MiraProfileName(profiles[activeIndex], activeIndex)}",
            $"기기 활성 · {MiraProfileName(profiles[activeIndex], activeIndex)} · {activePage.Number}페이지");
        row.Children.Add(locations);
        miraRows!.Children.Add(row);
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
            var runnable = permitted && runnableMiraKeys.Contains(index);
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
                button.Cursor = runnable ? Cursors.Hand : Cursors.Arrow;
            }
            AutomationProperties.SetHelpText(button, highlighted ? result.Text : button.Tag as string ?? "");
        }
        retry.IsEnabled = !IsRunning;
        if (localWarning != null)
            localWarning.Text = permitted ? "" : "Windows 동작을 사용하려면 기존 계정으로 연결해 주세요.";
    }

    private async Task Run(string target, string? keyName = null, (long Layout, int Index)? key = null, bool plugin = false)
    {
        if (IsRunning || !Expanded || canRun?.Invoke() != true || execute == null) return;
        IsRunning = true;
        keyFeedback = key;
        hasMiraResult = true;
        void SetResult(string message)
        {
            result.Text = keyName == null ? message : $"{keyName} · {message}";
            if (miraKeys != null) result.ToolTip = result.Text;
        }
        SetResult(key == null ? "Windows에 요청하는 중…" : plugin ? "플러그인 키 요청을 처리하는 중…" : "실행을 요청하고 창 위치를 확인하는 중…");
        UpdateCommands();
        try { SetResult(await execute(target)); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException or JsonException)
        { SetResult("Windows 요청의 결과를 확인하지 못했습니다."); }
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
        StopMiraChanges();
        timer.Stop();
        if (owner != null) owner.WidgetCollapseChanged -= UpdatePolling;
        system?.Dispose();
    }
}
