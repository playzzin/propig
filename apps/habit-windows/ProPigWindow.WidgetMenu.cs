using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;

namespace ProPig.Habits;

internal sealed partial class ProPigWindow
{
    private static readonly DependencyPropertyKey IsLayoutLockedPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(IsLayoutLocked), typeof(bool), typeof(ProPigWindow), new PropertyMetadata(false));
    public static readonly DependencyProperty IsLayoutLockedProperty = IsLayoutLockedPropertyKey.DependencyProperty;
    public bool IsLayoutLocked => (bool)GetValue(IsLayoutLockedProperty);
    internal event Action<ProPigWindow>? SizeMoveStarted;
    internal static readonly RoutedCommand WidgetSizePresetCommand = new();
    internal static readonly RoutedCommand ManageWidgetsCommand = new();
    internal (Func<bool> Compact, Action Toggle)? RecordViewSwitch { get; set; }

    internal void AddWidgetMenu(WidgetEntry entry, Action manage, Action<WidgetSettingsTab> configure, Action pin,
        Action toggleLock, Action<Size> resize, Func<IEnumerable<Window>> peers, Action movedOrResized,
        Action<Func<WidgetWindowOptions, WidgetWindowOptions>>? setWindow = null)
    {
        widgetEntry = entry;
        changeWidgetOptions = setWindow;
        openAppearanceSettings = () => configure(WidgetSettingsTab.Appearance);
        SetValue(HasXlFramePropertyKey, entry.Surface == DesktopSurface.GeuttunXL);
        if (HasXlFrame) SetupDeckFullscreen();
        if (PcMiraBoxModel.IsDeck(entry.Surface))
            SetValue(HasMiraSkinFramePropertyKey, true);
        if (HasMiraSkinFrame || GeuttunDeckRoutes.IsDeck(entry.Surface))
            Loaded += (_, _) => FitToMonitorWorkArea();
        SetValue(HasWidgetSettingsProperty, true);
        CommandBindings.Add(new CommandBinding(WidgetSettingsCommand, (_, e) =>
        {
            if (e.Parameter is WidgetCharacterButton face && IsXlCharacterEnabled)
                ShowXlCharacterPicker(face, () => configure(WidgetSettingsTab.Display));
            else configure(e.Parameter is WidgetSettingsTab tab ? tab : WidgetSettingsTab.Display);
        }));
        CommandBindings.Add(new CommandBinding(ManageWidgetsCommand, (_, _) => manage()));
        CommandBindings.Add(new CommandBinding(ToggleWidgetCollapseCommand, (_, _) => SetWidgetCollapsed(!IsWidgetCollapsed)));
        CommandBindings.Add(new CommandBinding(ToggleWidgetPinCommand, (_, _) => pin()));
        CommandBindings.Add(new CommandBinding(ToggleLayoutLockCommand, (_, _) => toggleLock()));
        CommandBindings.Add(new CommandBinding(WidgetActionCommand, (_, e) =>
            OpenWidgetMenu(e.OriginalSource as UIElement ?? this, PlacementMode.Bottom)));

        MenuItem Item(string label, Action action, string? symbol = null)
        {
            var item = new MenuItem { Header = label, Icon = HasXlFrame ? WidgetFlyout.Icon(symbol) : null };
            item.Click += (_, e) => { e.Handled = true; action(); };
            return item;
        }
        var presets = WidgetPresentation.Sizes(entry);
        bool AllowedPreset(object? parameter) => !IsLayoutLocked && !IsDeckFullscreen && parameter is Size size && presets.Any(p => p.Size == size);
        CommandBindings.Add(new CommandBinding(WidgetSizePresetCommand, (_, e) =>
        {
            if (AllowedPreset(e.Parameter)) resize((Size)e.Parameter);
            e.Handled = true;
        }, (_, e) => { e.CanExecute = AllowedPreset(e.Parameter); e.Handled = true; }));
        var context = new ContextMenu();
        if (RecordViewSwitch is { } records)
        {
            string Label() => records.Compact() ? "전체 화면 보기" : "간편 보기 · 이 PC의 기록";
            var switcher = Item(Label(), records.Toggle);
            System.Windows.Automation.AutomationProperties.SetAutomationId(switcher, "WidgetSwitchRecordView");
            context.Items.Add(switcher);
            context.Items.Add(new Separator());
            context.Opened += (_, _) => switcher.Header = Label();
        }
        var sizes = new MenuItem { Header = "창 크기" };
        foreach (var (label, size) in presets)
            sizes.Items.Add(Item(label, () => resize(size)));
        if (HasMiraSkinFrame)
        {
            sizes.Items.Add(new Separator());
            void Step(int delta)
            {
                var reference = WidgetPresentation.DefaultSize(entry);
                var percent = Math.Clamp((int)Math.Round(WidgetBounds.Width / reference.Width * 100) + delta, 70, 160);
                resize(new Size(reference.Width * percent / 100, reference.Height * percent / 100));
            }
            sizes.Items.Add(Item("크기 키우기 (+10%p)", () => Step(10)));
            sizes.Items.Add(Item("크기 줄이기 (−10%p)", () => Step(-10)));
        }
        var layoutLock = Item("이동·크기 잠금", toggleLock, "\uE72E");
        var alwaysOnTop = Item("항상 위", pin, "\uE718");
        var collapse = Item("창 접기", () => SetWidgetCollapsed(!IsWidgetCollapsed), "\uE70E");
        alwaysOnTop.IsCheckable = true;
        if (HasXlFrame) sizes.Icon = WidgetFlyout.Icon("\uE7F4");
        context.Items.Add(sizes);
        if (setWindow != null)
        {
            var opacity = BuildWidgetTransparencyMenu();
            if (HasXlFrame) opacity.Icon = WidgetFlyout.Icon("\uE790");
            context.Items.Add(opacity);
        }
        context.Items.Add(layoutLock);
        context.Items.Add(alwaysOnTop);
        context.Items.Add(collapse);
        context.Items.Add(new Separator());
        context.Items.Add(Item("위젯 설정…", () => configure(WidgetSettingsTab.Display), "\uE713"));
        context.Items.Add(Item("창 동작 설정", () => configure(WidgetSettingsTab.Behavior), "\uE9E9"));
        foreach (var (label, action, symbol) in widgetMenuActions) context.Items.Add(Item(label, action, symbol));
        context.Items.Add(Item("위젯 관리…", manage, "\uECA5"));
        context.Items.Add(new Separator());
        context.Items.Add(Item("위젯 닫기", RequestClose, "\uE711"));
        context.Opened += (_, _) =>
        {
            SetWidgetMenuActive(true);
            sizes.IsEnabled = !IsLayoutLocked && !IsDeckFullscreen;
            if (HasXlFrame)
            {
                layoutLock.Icon = WidgetFlyout.Icon(IsLayoutLocked ? "\uE785" : "\uE72E");
                collapse.Icon = WidgetFlyout.Icon(IsWidgetCollapsed ? "\uE70D" : "\uE70E");
            }
            layoutLock.Header = IsLayoutLocked ? "잠금 풀기" : "이동·크기 잠금";
            // A summoned XL is temporarily topmost. The menu shows the saved preference.
            alwaysOnTop.IsChecked = presentation?.Window is { } saved ? saved.AlwaysOnTop : Topmost;
            collapse.Header = IsWidgetCollapsed ? "창 펼치기" : "창 접기";
        };
        context.Closed += (_, _) =>
        {
            SetWidgetMenuActive(false);
            context.ClearValue(ContextMenu.PlacementProperty);
            context.ClearValue(ContextMenu.PlacementTargetProperty);
        };
        if (HasXlFrame) WidgetFlyout.Attach(context);
        ContextMenu = context;

        var guides = new WidgetSnapGuides();
        Closed += (_, _) => guides.Dispose();
        IsVisibleChanged += (_, _) => ResetHoverEffect();
        StateChanged += (_, _) => ResetHoverEffect();
        Activated += (_, _) => { if (presentation?.Window is { ClearWhenActive:true } or { DimWhenIdle:true }) ResetHoverEffect(); };
        Deactivated += (_, _) => { if (presentation?.Window is { ClearWhenActive:true } or { DimWhenIdle:true }) ResetHoverEffect(); };
        MouseEnter += (_,_) => { if (presentation?.Window.DimWhenIdle == true) ApplyWindowOptions(); };
        MouseLeave += (_,_) => { if (presentation?.Window.DimWhenIdle == true) ApplyWindowOptions(); };
        SourceInitialized += (_, _) =>
        {
            ApplyWindowOptions();
            HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)?.AddHook(
                (nint _, int message, nint command, nint position, ref bool handled) =>
            {
                const int wmSysCommand = 0x0112, scClose = 0xF060, scMove = 0xF010, scSize = 0xF000, scMaximize = 0xF030;
                const int wmExitSizeMove = 0x0232, wmMoving = 0x0216, wmCancelMode = 0x001F;
                const int wmNcRightButtonUp = 0x00A5, caption = 2;
                if (message == 0x0218 /* WM_POWERBROADCAST */ && command is 4 or 7 or 18)
                    CurrentDeck?.PowerTransition(suspended: command == 4);
                else if (message is 0x007E or 0x02E0 || WorkspaceReconnect.DeviceChanged(message, command))
                    CurrentDeck?.ResetDeviceContacts();
                if (IsDeckFullscreen && message is 0x007E or 0x02E0) // Display topology / DPI changed.
                    Dispatcher.BeginInvoke(new Action(() => { if (IsLoaded) ExitDeckFullscreen(); }));
                if (message is 0x001A or 0x031A or 0x007E or 0x02E0) Dispatcher.BeginInvoke(new Action(ResetHoverEffect));
                if (message == wmNcRightButtonUp && command == caption)
                {
                    OpenWidgetMenu(this, PlacementMode.MousePoint);
                    handled = true;
                }
                if (message is wmCancelMode or wmExitSizeMove or 0x0215 /* WM_CAPTURECHANGED */) guides.Hide();
                if (message == 0x0231 /* WM_ENTERSIZEMOVE */) SizeMoveStarted?.Invoke(this);
                if (message == wmExitSizeMove) movedOrResized();
                if (message == wmMoving && !IsLayoutLocked && SnapMovingWidget(position, peers(), guides))
                {
                    handled = true;
                    return 1;
                }
                if (message == wmSysCommand)
                {
                    var action = command & 0xFFF0;
                    if (action == scClose) { handled = true; RequestClose(); }
                    else if ((IsLayoutLocked || IsDeckFullscreen) && action is scMove or scSize or scMaximize) handled = true;
                }
                return 0;
            });
        };
    }

    private void OpenWidgetMenu(UIElement target, PlacementMode placement)
    {
        if (!IsLoaded || ContextMenu == null) return;
        ContextMenu.PlacementTarget = target;
        ContextMenu.Placement = placement;
        ContextMenu.IsOpen = true;
    }
}
