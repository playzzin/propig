using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace ProPig.Habits;

internal sealed partial class ProPigWindow
{
    private Action<Func<WidgetWindowOptions, WidgetWindowOptions>>? changeWidgetOptions;
    private Action? openAppearanceSettings;
    private static readonly DependencyPropertyKey ShowHeaderCharacterPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(ShowHeaderCharacter), typeof(bool), typeof(ProPigWindow), new PropertyMetadata(true));
    public static readonly DependencyProperty ShowHeaderCharacterProperty = ShowHeaderCharacterPropertyKey.DependencyProperty;
    public bool ShowHeaderCharacter => (bool)GetValue(ShowHeaderCharacterProperty);

    internal static readonly int[] OpacityStops = [100, 85, 70, 55];
    internal static WidgetWindowOptions WithIdleDim(WidgetWindowOptions options, bool enabled) =>
        options with { DimWhenIdle = enabled, DimOnHover = !enabled && options.DimOnHover };
    internal static WidgetWindowOptions WithOpacity(WidgetWindowOptions options, int opacity) =>
        options with { OpacityPercent = opacity, Backdrop = opacity == 100 ? options.Backdrop : WidgetBackdrop.Solid };

    internal MenuItem BuildWidgetTransparencyMenu(bool deckLevels = false)
    {
        // The deck shows the same percentages as its Appearance tab. Automatic
        // dimming, focus behaviour and copying appearance live on that tab.
        var menu = new MenuItem { Header = deckLevels ? "불투명도" : "창 투명도", IsEnabled = changeWidgetOptions != null };
        AutomationProperties.SetAutomationId(menu, "WidgetTransparencyMenu");
        var choices = new List<(MenuItem Item, int Opacity)>();
        var clear = new MenuItem { Header = "사용 중에는 불투명하게", IsCheckable = true };
        var idle = new MenuItem { Header = "사용하지 않을 때 흐리게", IsCheckable = true };
        foreach (var opacity in OpacityStops)
        {
            var label = deckLevels ? $"{opacity}%" : opacity == 100 ? "0% · 불투명" : $"{100 - opacity}%";
            var item = new MenuItem { Header = label, IsCheckable = true };
            AutomationProperties.SetName(item, deckLevels ? $"창 불투명도 {opacity}%" : $"창 투명도 {100 - opacity}%");
            AutomationProperties.SetAutomationId(item, $"WidgetTransparency{100 - opacity}");
            item.Click += (_, e) => { e.Handled = true; changeWidgetOptions?.Invoke(o => WithOpacity(o, opacity)); Refresh(); };
            choices.Add((item, opacity));
            menu.Items.Add(item);
        }
        menu.SubmenuOpened += (_, _) => Refresh();
        Refresh();
        if (deckLevels) return menu;
        menu.Items.Add(new Separator());
        AutomationProperties.SetAutomationId(clear, "WidgetOpaqueWhileActive");
        clear.Click += (_, e) => { e.Handled = true; changeWidgetOptions?.Invoke(o => o with { ClearWhenActive = !o.ClearWhenActive }); Refresh(); };
        menu.Items.Add(clear);
        AutomationProperties.SetAutomationId(idle,"WidgetDimWhenIdle");
        idle.Click += (_,e) => { e.Handled = true; changeWidgetOptions?.Invoke(o => WithIdleDim(o,!o.DimWhenIdle)); Refresh(); };
        menu.Items.Add(idle);
        if (openAppearanceSettings != null)
        {
            menu.Items.Add(new Separator());
            var appearance = new MenuItem { Header = "모양 설정 · 다른 위젯에 적용…" };
            AutomationProperties.SetAutomationId(appearance, "WidgetOpenAppearance");
            appearance.Click += (_, e) => { e.Handled = true; openAppearanceSettings(); };
            menu.Items.Add(appearance);
        }
        return menu;

        void Refresh()
        {
            var options = presentation?.Window ?? new WidgetWindowOptions();
            foreach (var (item, opacity) in choices) item.IsChecked = opacity == options.OpacityPercent;
            clear.IsChecked = options.ClearWhenActive;
            idle.IsChecked = options.DimWhenIdle;
        }
    }

    internal void AddDockPlacementActions(ItemsControl menu)
    {
        var pin = new MenuItem { Header = "항상 위", IsCheckable = true, IsChecked = presentation?.Window.AlwaysOnTop == true };
        var locked = new MenuItem { Header = "이동·크기 잠금", IsCheckable = true, IsChecked = IsLayoutLocked };
        pin.Click += (_, e) => { e.Handled = true; ToggleWidgetPinCommand.Execute(null, this); };
        locked.Click += (_, e) => { e.Handled = true; ToggleLayoutLockCommand.Execute(null, this); };
        menu.Items.Add(pin);
        menu.Items.Add(locked);
    }
}

// Only the character handles this gesture. Editors, scroll areas and selection keep their normal input.
internal sealed class WidgetCharacterButton : Button
{
    private DispatcherTimer? pendingPicker;
    private bool pointerRelease;
    private bool secondPress;

    public WidgetCharacterButton()
    {
        DuoCharacter.Attach(this,() => Window.GetWindow(this) is ProPigWindow { CharacterReady:true },
            null,
            () => (Window.GetWindow(this) as ProPigWindow)?.OpenDeckTools(this));
        Loaded += (_, _) =>
        {
            if (Window.GetWindow(this) is ProPigWindow host) host.RefreshXlCharacter(this);
        };
        Unloaded += (_,_) => CancelPicker();
    }

    // A light-dismiss popup takes mouse capture. Opening it on the first mouse-up
    // routes the second press to the popup instead of the title character.
    private void CancelPicker()
    {
        pendingPicker?.Stop();
        pendingPicker = null;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        pointerRelease = IsMouseCaptured && IsPressed;
        try { base.OnMouseLeftButtonUp(e); }
        finally { pointerRelease = secondPress = false; }
    }

    protected override void OnClick()
    {
        CancelPicker();
        if (!pointerRelease || Window.GetWindow(this) is not ProPigWindow { CharacterReady: true } host)
        {
            base.OnClick();
            return;
        }
        // Open on release so the end of the second press cannot dismiss the new finder.
        if (secondPress)
        {
            Dispatcher.InvokeAsync(host.SearchDeck, DispatcherPriority.Input);
            return;
        }
        var timer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
            { Interval = GeuttunDeckView.DoublePressWindow };
        pendingPicker = timer;
        timer.Tick += (_,_) =>
        {
            if (pendingPicker != timer) return;
            CancelPicker();
            if (IsVisible && IsEnabled && IsKeyboardFocusWithin && host.CharacterReady && Window.GetWindow(this) == host &&
                host.XlCharacterPicker?.IsOpen != true && Mouse.LeftButton == MouseButtonState.Released)
                base.OnClick();
        };
        timer.Start();
    }

    private Point? pressed;
    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        secondPress = pendingPicker != null && Keyboard.Modifiers == ModifierKeys.None;
        CancelPicker();
        pressed = e.GetPosition(this);
        base.OnPreviewMouseLeftButtonDown(e);
    }
    protected override void OnPreviewMouseMove(MouseEventArgs e)
    {
        base.OnPreviewMouseMove(e);
        if (pressed is not { } start || e.LeftButton != MouseButtonState.Pressed || !IsMouseCaptured) return;
        var delta = e.GetPosition(this) - start;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        pressed = null;
        // Releasing capture cancels the button click even when moving a locked window.
        ReleaseMouseCapture();
        e.Handled = true;
        (Window.GetWindow(this) as ProPigWindow)?.DragWidgetFromHandle();
    }
    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        pressed = null;
        base.OnLostMouseCapture(e);
    }
}
