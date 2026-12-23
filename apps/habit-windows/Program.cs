using System.Net.Http;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace ProPig.Habits;

internal sealed class Choices : WidgetSelection
{
    [JsonPropertyName("Theme")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public JsonElement? StoredTheme { get; set; }

    [JsonPropertyName("Accent")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public JsonElement? StoredAccent { get; set; }

    [JsonPropertyName("FontFamily")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public JsonElement? StoredFontFamily { get; set; }

    internal string? AccentId
    {
        get => ReadAppearanceId(StoredAccent);
        set => StoredAccent = value == null ? null : JsonSerializer.SerializeToElement(value);
    }

    internal string? FontName
    {
        get => ReadAppearanceId(StoredFontFamily);
        set => StoredFontFamily = value == null ? null : JsonSerializer.SerializeToElement(value);
    }

    private static string? ReadAppearanceId(JsonElement? stored) => stored is { ValueKind: JsonValueKind.String } id ? id.GetString() : null;

    internal WidgetTheme? Theme
    {
        get => WidgetThemes.Parse(StoredTheme);
        set => StoredTheme = value is { } theme ? JsonSerializer.SerializeToElement(WidgetThemes.Id(theme)) : null;
    }
    public Dictionary<string, string[]> Habits { get; set; } = new();
    public bool WeeklyHabits { get; set; }
    public double? Left { get; set; }
    public double? Top { get; set; }
    public double? Width { get; set; }
    public double? Height { get; set; }
    [JsonPropertyName("StartScreen")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public JsonElement? StoredStartScreen { get; set; }
    internal bool StartInManager
    {
        get => StoredStartScreen is { ValueKind: JsonValueKind.String } id && id.GetString() == "main";
        set => StoredStartScreen = value ? JsonSerializer.SerializeToElement("main") : null;
    }
    public bool DesktopShortcutCreated { get; set; }
    public Dictionary<DesktopSurface, DesktopWidgetPlacement> DesktopWidgets { get; set; } = new();
    public Dictionary<string, PcDeviceLink> PcDevices { get; set; } = new();
}

// A display can constrain a large launcher. Preserve the chosen zoom separately,
// but honor an older build, preset or remote controller that changed the rectangle.
internal sealed record LauncherSizing(double Width, double Height, double Zoom)
{
    internal double? For(double? width, double? height) =>
        width == Width && height == Height && Width > 0 && Height > 0 &&
        double.IsFinite(Width) && double.IsFinite(Height) && Zoom is >= .5 and <= 3 ? Zoom : null;
}

internal sealed class DesktopWidgetPlacement
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public LauncherSizing? LauncherSizing { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ControlTheme? ControlTheme { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ControlAbsolute? ControlAbsolute { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public WidgetClockOptions? ClockOptions { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool SystemHardwareAlwaysExpanded { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool CalendarExpanded { get; set; }
    public WidgetWindowOptions Window { get; set; } = new();
    public int ScalePercent { get; set; } = 100;
    public HashSet<string> HiddenParts { get; set; } = new();
    public HashSet<string>? CustomSystemHiddenParts { get; set; }
    public bool UsesCustomSystemView { get; set; }
    internal bool IsVisible(string part) => HiddenParts?.Contains(part) != true;
    internal void SetVisible(string part, bool visible)
    {
        HiddenParts ??= new();
        if (visible) HiddenParts.Remove(part);
        else HiddenParts.Add(part);
    }
    public double? Left { get; set; }
    public double? Top { get; set; }
    public double? Width { get; set; }
    public double? Height { get; set; }
    public WidgetMonitorAnchor? MonitorAnchor { get; set; }
}

internal sealed record WidgetWindowOptions(bool AlwaysOnTop = false, bool HideFromTaskbar = false,
    bool LockPosition = false, int OpacityPercent = 100, WidgetBackdrop Backdrop = WidgetBackdrop.Solid,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool ClickThrough = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool DimOnHover = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool ClearWhenActive = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool HideHeaderCharacter = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? CompactRecords = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool DimWhenIdle = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? XlCharacter = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DeckAppearance? Deck = null);

internal enum WidgetBackdrop { Solid, Mica, Acrylic }

internal sealed record WidgetClockOptions(bool TwelveHour = false, bool HideSeconds = false)
{
    internal WidgetClockOptions? ForStorage() => TwelveHour || HideSeconds ? this : null;
    internal string Format(DateTimeOffset value, CultureInfo culture) => value.ToString(TwelveHour ? "tt h:mm" : "HH:mm", culture);
}

internal sealed partial class HabitApp
{
    private sealed record WidgetLayout(FrameworkElement Root, ContentControl Summary, ScrollViewer List, HabitWidgetMotion Motion, CompletionUndoBar Undo)
    {
        internal Dictionary<(DateOnly Day, string Id), CheckBox> Checks { get; } = [];
    }

    private static Brush Foreground => (Brush)Application.Current.FindResource("HabitText");
    private static Brush Muted => (Brush)Application.Current.FindResource("HabitMuted");
    private static Brush Mint => (Brush)Application.Current.FindResource("HabitMint");
    private static Brush Panel => (Brush)Application.Current.FindResource("HabitWidgetSurface");
    private static Brush FrameLine => (Brush)Application.Current.FindResource("HabitLine");
    private static readonly CultureInfo Korean = CultureInfo.GetCultureInfo("ko-KR");
    private readonly FirebaseHabits firebase;
    private readonly Func<string, CancellationToken, Task<string>> createWidgetSession;
    private readonly CancellationTokenSource lifetime = new();
    private readonly DispatcherTimer refresh = new() { Interval = TimeSpan.FromSeconds(30) };
    private readonly DispatcherTimer workspaceRefresh = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly Window main = new ProPigWindow("그뚠뎃 · 내 프로그램", 1120, 780, closeButtonLabel: "트레이로 숨기기");
    private readonly Grid catalogPanel = new() { MaxWidth = 840 };
    private readonly ContentControl catalogToolbar = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch };
    private readonly WidgetManager manager;
    private readonly DockPanel workspacePanel = new() { Visibility = Visibility.Collapsed };
    private readonly ContentControl workspaceToolbar = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch };
    private readonly ContentControl workspaceBody = new()
    {
        HorizontalContentAlignment = HorizontalAlignment.Stretch,
        VerticalContentAlignment = VerticalAlignment.Stretch
    };
    private readonly string? applicationId = DesktopShortcut.CurrentApplicationId();
    private readonly Dictionary<DesktopSurface, Window> desktopWidgets = new();
    private readonly Dictionary<string, Window> memoWindows = new(StringComparer.Ordinal);
    private int nextMemoNumber;
    private Window? widget;
    private WidgetLayout? widgetLayout;
    private DesktopWorkspace? desktopWorkspace;
    private Button? openMenuWidget;
    private Button? configureMenuWidget;
    private Choices choices = new();
    private IReadOnlyDictionary<DateOnly, IReadOnlyList<Habit>> records = new Dictionary<DateOnly, IReadOnlyList<Habit>>();
    // The account whose habit book filled records. Live XL keys only show records of that owner.
    private (bool Known, string? Uid) recordsOwner;
    private DateOnly date = FirebaseHabits.Today;
    private DateOnly? widgetDate;
    private DateOnly? widgetWeekEnd;
    private IReadOnlyList<Habit> Habits => HabitsOn(date);
    private DateOnly SelectedWidgetDate => widgetDate ?? FirebaseHabits.Today;
    private DateOnly WeekEnd => widgetWeekEnd ?? FirebaseHabits.Today;
    private string status = "연결 확인 중";
    private bool busy;
    private enum AccountConnection { Idle, Waiting, Connected, Failed }
    private AccountConnection connection;
    private bool loaded;
    private bool showDashboard;
    private Task<bool>? desktopShortcutOperation;
    private string? shortcutNotice;
    private readonly PcWidgetHub pcWidgets;
    private readonly DesktopWidgetCatalog catalog;
    private string? pendingPanel;
    internal bool SessionRestored { get; private set; }

    [DllImport("user32.dll")]
    private static extern nint SetThreadDpiAwarenessContext(nint context);

    // The UI thread starts per-monitor aware, but callbacks from a dispatcher
    // HWND can temporarily run at system DPI. Scope native geometry operations
    // to the physical display, then return to the caller's original context.
    internal static void EnablePerMonitorDpi() => SetThreadDpiAwarenessContext(-4); // Per-monitor v2.
    internal static MonitorDpiScope UseMonitorDpi() => new(SetThreadDpiAwarenessContext(-4));

    internal readonly ref struct MonitorDpiScope(nint previous)
    {
        public void Dispose()
        {
            if (previous != 0) SetThreadDpiAwarenessContext(previous);
        }
    }

    [STAThread]
    public static void Main(string[] args)
    {
        if (args is ["--skydive-key", ..])
        {
            EnablePerMonitorDpi();
            Environment.ExitCode = args.Length == 2 ? GeuttunSkydiveKey.Run(args[1]) : 4;
            return;
        }
        if (args is ["--skydive-start" or "--skydive-voice" or "--skydive-probe" or "--skydive-stop" or "--skydive-state" or "--skydive-watch"])
        {
            Environment.ExitCode = GeuttunSkydiveCommand.Run(args[0]);
            return;
        }
        if(args is [GeuttunPackageCheck.Argument])
        {
            Environment.ExitCode=GeuttunPackageCheck.Run();
            return;
        }
        if (QuickLauncherEntry.IsEntry(Environment.ProcessPath))
        {
            if (args.Length != 0) return;
            args = ["propig-widgets:quick-launcher"];
        }
        if (PcWidgetWindows.IsRetiredActivation(args)) return;
        var applicationId = DesktopShortcut.CurrentApplicationId();
        var startup = WidgetStartup.IsWidgetStartup(args, applicationId != null);
        var panel = PcWidgetWindows.LaunchTarget(args, startup);
        using var activation = new PcWidgetWindows.Activation(applicationId);
        if (!activation.Primary)
        {
            if (!startup) activation.Forward(panel);
            return;
        }
        EnablePerMonitorDpi();
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/HabitTheme.xaml", UriKind.Absolute)
        });
        GeuttunDeckClickSound.Output = GeuttunDeckClickSound.Play;
        var controller = new HabitApp(FirebaseHabits.AppDirectory);
        controller.QueueStartupPanel(panel);
        controller.Attach(app, startup);
        activation.Listen(app.Dispatcher, controller.ActivatePanel, controller.WindowRequests);
        app.Run();
    }

    internal void Attach(Application app, bool startup)
    {
        app.MainWindow = main;
        app.Startup += async (_, _) => await StartAsync(startup);
        // Another application can still stop logoff. Mark the app as exiting only when WPF exits.
        app.SessionEnding += (_, args) => args.Cancel = !SaveMemoViews();
        app.Exit += (_, _) => Stop();
    }

    internal HabitApp(string dataDirectory, Func<string, CancellationToken, Task<string>>? createWidgetSession = null,
        Action<string>? copyMemoText = null, Func<string, Action, MemoFirestore>? openMemoFirestore = null,
        Func<string, Action, TodoFirestore>? openTodoFirestore = null,
        Func<string, Action, Func<WindowsControlRest, Task>, CancellationToken, Task>? runWindowsControls = null,
        Func<string, CancellationToken, Task<HttpResponseMessage>>? refreshResponse = null,
        Func<IReadOnlyList<WidgetMonitor>>? readControlMonitors = null, TimeProvider? deviceRegistryClock = null,
        FirebaseEndpoints? firebaseEndpoints = null, Func<Action, WidgetVisibilityHotkey>? createVisibilityHotkey = null,
        DesktopWidgetCatalog? widgetCatalog = null)
    {
        catalog = widgetCatalog ?? DesktopWidgetCatalog.Windows;
        this.createVisibilityHotkey = createVisibilityHotkey ?? (toggle => new WidgetVisibilityHotkey(toggle));
        firebase = new FirebaseHabits(dataDirectory, refreshResponse, firebaseEndpoints);
        observeDeletion = firebaseEndpoints != null ||
            refreshResponse == null && openMemoFirestore == null && openTodoFirestore == null && createWidgetSession == null;
        firebase.DeletionChanged += ScheduleAccountDeletion;
        firebase.AccountUnavailable += () => accountWasDisabled = true;
        this.runWindowsControls = runWindowsControls ?? firebase.RunWindowsControls;
        this.deviceRegistryClock = deviceRegistryClock;
        this.readControlMonitors = readControlMonitors ?? (() => ProPigWindow.WidgetMonitors(identifyDisplays: true));
        this.copyMemoText = copyMemoText;
        this.openMemoFirestore = openMemoFirestore ?? firebase.OpenMemoFirestore;
        this.openTodoFirestore = openTodoFirestore ?? firebase.OpenTodoFirestore;
        this.createWidgetSession = createWidgetSession ?? firebase.CreateWorkspaceSessionAsync;
        layoutStore = new WidgetLayoutStore(dataDirectory, applicationId);
        pcWidgets = new PcWidgetHub(firebase, () => choices.PcDevices, UpdateDevice, ActivatePanel, lifetime.Token);
        manager = new WidgetManager(() => SessionRestored ? catalog.Listed.Concat(managedNotes.Keys) : [], IsWidgetOpen, IsWidgetHidden,
            entry => catalog.CanOpen(entry, firebase.Uid), FindOrOpen, CloseManagedWidget,
            entry => savedLayout.FindPlacement(entry.Id)?.Window.AlwaysOnTop == true,
            entry => SetWindowOptions(ManagerTarget(entry), options => options with { AlwaysOnTop = !options.AlwaysOnTop }),
            entry => ShowWidgetSettings(ManagerTarget(entry), main),
            entry => WidgetWindow(entry) is ProPigWindow { IsWidgetCollapsed: true },
            entry => { if (WidgetWindow(entry) is ProPigWindow window) { window.SetWidgetCollapsed(false); FindOrOpen(entry); } },
            BeginLayoutEdit, FinishLayoutEdit, entry => managedNotes.GetValueOrDefault(entry)?.DetachedWindow?.SurfaceName ?? entry.Label,
            entry => WidgetWindow(entry) is ProPigWindow window ? WidgetLocation(window) : null,
            entry => ManagedMemoEditor(entry)?.MemoState.Warning, OpenManagedMemoRecovery, GroupFoldAction, ToggleGroupFold,
            ManagerVisibilityAction, ToggleWidgetVisibility, ShowSavedLayouts, ApplyWidgetPreset, MakeThemePicker(), compact: catalog.Compact);
        manager.IsVisibleChanged += (_, _) => { if (!manager.IsVisible) FinishLayoutEdit(false); };
        if (catalog.Compact) { main.Width = 580; main.Height = 426; }
        main.MinWidth = 360;
        main.Width = RestoreDimension(null, main.Width, main.MinWidth, SystemParameters.WorkArea.Width);
        main.Height = RestoreDimension(null, main.Height, main.MinHeight, SystemParameters.WorkArea.Height);
        var toolbarFrame = new Border
        {
            Child = workspaceToolbar, Style = (Style)Application.Current.FindResource("ProPigToolbar")
        };
        DockPanel.SetDock(toolbarFrame, Dock.Top);
        workspacePanel.Children.Add(toolbarFrame);
        workspacePanel.Children.Add(workspaceBody);
        catalogPanel.RowDefinitions.Add(new RowDefinition());
        catalogPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(catalogToolbar, 1);
        catalogPanel.Children.Add(manager);
        catalogPanel.Children.Add(catalogToolbar);
        main.Content = new Grid { Children = { workspacePanel, catalogPanel } };

        main.Closing += (_, eventArgs) =>
        {
            if (exiting) return;
            eventArgs.Cancel = true;
            FinishLayoutEdit(false);
            main.Hide();
        };
        refresh.Tick += async (_, _) =>
        {
            ProcessLocalDeletion();
            _ = PollAccountDeletion();
            if (catalog.Includes(WidgetEntry.ById("system"))) _ = pcWidgets.Refresh();
            DeviceHeartbeat();
            if (!catalog.Includes(WidgetEntry.HabitTracker) || busy || (firebase.Uid == null && date == FirebaseHabits.Today)) return;
            await Run(Read, "기록을 새로 불러오지 못했습니다.", paintBefore: false);
        };
        workspaceRefresh.Tick += async (_, _) =>
        {
            if (busy) return;
            workspaceRefresh.Stop();
            if (widget != null && firebase.Uid != null)
                await Run(Read, "기록을 새로 불러오지 못했습니다.", paintBefore: false);
        };
    }

    private async Task Run(Func<Task> operation, string failureMessage, bool paintBefore = true)
    {
        if (busy) return;
        var previous = (records, date, status, loaded);
        busy = true;
        if (paintBefore) Paint();
        try
        {
            await operation();
        }
        catch (Exception error) when (error is not OperationCanceledException || !lifetime.IsCancellationRequested)
        {
            status = failureMessage;
        }
        catch (OperationCanceledException) { }
        finally
        {
            busy = false;
            if (paintBefore || previous.date != date || previous.status != status ||
                previous.loaded != loaded || RecordsChanged(previous.records)) Paint();
        }
    }

    private Task? habitSync;

    private Task Read()
    {
        if (!catalog.Includes(WidgetEntry.HabitTracker)) { DeviceHeartbeat(); return Task.CompletedTask; }
        var uid = firebase.Uid;
        var book = new HabitLedger(firebase.DataDirectory, uid).Read();
        var lastStatus = status;
        var keepStatus = loaded && date == FirebaseHabits.Today && uid != null && book.Pending.Count == 0;
        PaintLocalHabits(uid, book, RecordDates(FirebaseHabits.Today).Distinct().ToArray());
        DeviceHeartbeat();
        if (keepStatus) status = lastStatus;
        if (uid != null && !ActiveCleanupPending() && (habitSync == null || habitSync.IsCompleted || syncingHabitsFor != uid))
        {
            syncingHabitsFor = uid;
            habitSync = SyncHabits(uid);
        }
        return Task.CompletedTask;
    }

    private string? syncingHabitsFor;
    private async Task SyncHabits(string uid)
    {
        var ledger = new HabitLedger(firebase.DataDirectory, uid);
        var guard = firebase.MemoSessionGuard(uid);
        var previous = (records, status, date, loaded);
        HabitLedger.Book? book = null;
        var days = RecordDates(FirebaseHabits.Today).Distinct().ToArray();
        try
        {
            book = ledger.Read();
            if (firebase.ResetGeneration(uid) is { } reset && book.Pending.Any(edit => edit.ResetGeneration == null || edit.ResetGeneration < reset))
            {
                ledger.RetireBefore(reset);
                book = ledger.Read();
            }
            var requested = days.Concat(book.Pending.Select(edit => edit.Day)).Distinct().ToArray();
            var snapshot = await firebase.LoadSnapshot(requested);
            if (observeDeletion && book.Templates.Any(old => snapshot.Rows.Values.All(rows => rows.All(row => row.Id != old.Id))))
                await firebase.CheckCacheRemovalAsync(uid, lifetime.Token);
            var confirmed = new List<HabitLedger.Edit>();
            foreach (var edit in book.Pending)
            {
                if (firebase.Uid != uid || lifetime.IsCancellationRequested) return;
                guard();
                if (ledger.Read().Pending.All(current => current.Revision != edit.Revision)) continue;
                var row = snapshot.Rows.GetValueOrDefault(edit.Day)?.FirstOrDefault(item => item.Id == edit.Id);
                if (row == null) continue; // Keep a pending record for a removed habit. Never recreate the remote habit.
                if (row.Checked != edit.Value)
                {
                    if (snapshot.Revision == null) continue;
                    await firebase.SaveCheckAsync(uid, edit.Day, row, edit.Value, snapshot.Revision, edit.ResetGeneration);
                    snapshot = await firebase.LoadSnapshot(requested);
                }
                if (snapshot.Rows.GetValueOrDefault(edit.Day)?.Any(item => item.Id == edit.Id && item.Checked == edit.Value) == true)
                    confirmed.Add(edit);
            }
            if (firebase.Uid != uid || exiting) return;
            guard();
            book = ledger.Merge(snapshot.Rows, confirmed);
            PaintLocalHabits(uid, book, days);
            status = book.Pending.Count == 0 ? "동기화됨" : "원본 습관 확인 필요 · 이 PC에 기록 보관 중";
        }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException)
        {
            if (firebase.Uid == uid) status = book?.Pending.Count == 0 ? "이 PC의 마지막 기록" : "이 PC에 저장됨 · 동기화 대기";
        }
        catch (Exception error) when (error is InvalidOperationException or IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            if (firebase.Uid == uid) status = "저장 확인 필요 · 다음 동기화 때 다시 시도합니다.";
        }
        finally
        {
            if (!exiting && firebase.Uid == uid && (previous.status != status || previous.date != date ||
                previous.loaded != loaded || RecordsChanged(previous.records))) Paint();
        }
    }

    private void PaintLocalHabits(string? owner, HabitLedger.Book book, DateOnly[] days)
    {
        if (firebase.Uid != owner) return;
        date = FirebaseHabits.Today;
        records = HabitLedger.Rows(book, days);
        recordsOwner = (true, owner);
        loaded = true;
        status = owner == null ? "이 PC에 저장 · 게스트" : "이 PC에 저장됨 · 동기화 대기";
    }

    private void ShowMain()
    {
        if (!main.IsVisible) { main.Show(); PaintMain(); }
        if (main.WindowState == WindowState.Minimized) main.WindowState = WindowState.Normal;
        main.Activate();
    }

    private void OpenMenuWidget(WidgetEntry entry) => OpenManagedWidget(entry, activate: true);

    private void NotifyHabitWrite()
    {
        if (widget != null) workspaceRefresh.Start();
    }

    private void Stop()
    {
        StopWorkspaces();
        _ = PrepareToExit();
        refresh.Stop();
        workspaceRefresh.Stop();
        lifetime.Cancel();
        widgetVisibilityHotkey?.Dispose();
        xlSummonHotkey?.Dispose();
        tray?.Dispose();
        widgetHover.Dispose();
        widgetLayer.Dispose();
        pcWidgets.Dispose();
        desktopWorkspace?.Dispose();
    }

    private void SaveChoices(Action<Choices> change) => choices = layoutStore.Preferences(change);

    private PcDeviceLink UpdateDevice(string account, Action<PcDeviceLink> change)
    {
        SaveChoices(state =>
        {
            if (!state.PcDevices.TryGetValue(account, out var device))
                state.PcDevices[account] = device = new();
            change(device);
        });
        pcWidgets.NotifyConnectionChanged(account);
        return choices.PcDevices[account];
    }

    private async Task CreateDesktopShortcut(bool showResult, bool preserveMissing = false)
    {
        if (applicationId == null) return;
        var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        var operation = desktopShortcutOperation ??= Task.Run(() => DesktopShortcut.EnsureExists(applicationId, desktop, preserveMissing));
        try
        {
            var created = await operation;
            if (!choices.DesktopShortcutCreated)
            {
                try { SaveChoices(state => state.DesktopShortcutCreated = true); }
                catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or JsonException) { }
            }
            if (showResult) shortcutNotice = created
                ? "바탕화면에 ‘그뚠뎃’ 바로가기를 만들었습니다."
                : "바탕화면에 ‘그뚠뎃’ 바로가기가 이미 있습니다.";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or COMException)
        {
            if (showResult) shortcutNotice = "바로가기를 만들 수 없습니다. 바탕화면 폴더와 같은 이름의 파일을 확인해 주세요.";
        }
        finally
        {
            if (ReferenceEquals(desktopShortcutOperation, operation)) desktopShortcutOperation = null;
            if (showResult && !lifetime.IsCancellationRequested) PaintMain();
        }
    }

    private void Paint()
    {
        if (!lifetime.IsCancellationRequested && main.IsVisible) PaintMain();
        if (widget != null) PaintGuestHabitTracker();
    }

    private static TextBlock Text(string message, double fontSize, Brush? color = null) => new()
    {
        Text = message, FontSize = fontSize, Foreground = color ?? Foreground,
        Margin = new Thickness(0, 5, 0, 6), TextWrapping = TextWrapping.Wrap
    };

    private static CheckBox Option(string name, bool value) => new()
    {
        Content = new TextBlock { Text = name, TextWrapping = TextWrapping.Wrap }, IsChecked = value,
        Style = (Style)Application.Current.FindResource("HabitOption")
    };

    private Button Button(string name, Func<Task> action, bool primary = false)
    {
        var button = new Button
        {
            Content = name, IsEnabled = !busy, Margin = new Thickness(0, 0, 6, 6),
            Style = (Style)Application.Current.FindResource(primary ? "HabitPrimaryButton" : "HabitButton")
        };
        button.Click += async (_, _) => await action();
        return button;
    }

}
