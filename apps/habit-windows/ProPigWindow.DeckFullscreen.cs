using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

namespace ProPig.Habits;

internal sealed partial class ProPigWindow
{
    public static readonly RoutedCommand ToggleDeckFullscreenCommand = new();
    private static readonly DependencyPropertyKey IsDeckFullscreenPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(IsDeckFullscreen), typeof(bool), typeof(ProPigWindow), new PropertyMetadata(false));
    public static readonly DependencyProperty IsDeckFullscreenProperty = IsDeckFullscreenPropertyKey.DependencyProperty;
    public bool IsDeckFullscreen => (bool)GetValue(IsDeckFullscreenProperty);

    // A temporary view of this deck, never a new saved position or an app launch target.
    private sealed record DeckPlacement(Rect Bounds, WidgetMonitorAnchor? Anchor, Rect Work, bool Maximized, WorkspaceFrame? Frame);
    private DeckPlacement? deckHome;
    internal WorkspaceFrame? WindowedDeckFrame => deckHome?.Frame;
    private bool CanToggleFullscreen => IsDeckFullscreen ||
        !IsWidgetCollapsed && !IsEditingLayout && !IsLayoutLocked;

    private void SetupDeckFullscreen()
    {
        CommandBindings.Add(new CommandBinding(ToggleDeckFullscreenCommand,
            (_, _) => ToggleDeckFullscreen(), (_, e) => e.CanExecute = CanToggleFullscreen));
        // Bubble so that a picker, key editor or folder can consume its own Escape first.
        KeyDown += (_, e) =>
        {
            if (Keyboard.Modifiers != ModifierKeys.None || !CanToggleFullscreen ||
                e.Key != Key.F11 && !(IsDeckFullscreen && e.Key == Key.Escape)) return;
            e.Handled = true;
            if (!e.IsRepeat) ToggleDeckFullscreen();
        };
    }

    private void ToggleDeckFullscreen()
    {
        if (IsDeckFullscreen) { ExitDeckFullscreen(); return; }
        var hwnd = new WindowInteropHelper(this).Handle;
        if (!CanToggleFullscreen || !IsVisible || hwnd == 0 || deckHome != null || WindowState == WindowState.Minimized ||
            ReadWidgetMonitor(GetMonitor(this)) is not { } monitor || WidgetBounds.IsEmpty) return;
        var bounds = WidgetBounds;
        deckHome = new(bounds, CaptureMonitorAnchor(bounds), MonitorWorkArea(), WidgetWasMaximized,
            WindowsLaunchMonitor.Frame(hwnd, WindowsLaunchMonitor.ReadDisplays()));
        SetValue(IsDeckFullscreenPropertyKey, true);
        if (WindowState == WindowState.Maximized) WindowState = WindowState.Normal;
        UpdateCaptionHeight();
        ResetHoverEffect();
        CurrentDeck?.FullscreenChanged();
        // The regular maximized WindowChrome stops at the work area. Fill this monitor in physical pixels.
        var screen = monitor.Pixels;
        const uint noZOrderOrActivation = 0x0004 | 0x0010;
        if (!SetWindowPos(hwnd, 0, (int)screen.Left, (int)screen.Top, (int)screen.Width, (int)screen.Height, noZOrderOrActivation))
            ExitDeckFullscreen();
    }

    internal event Action? DeckWindowRestored;

    internal void ExitDeckFullscreen()
    {
        if (!IsDeckFullscreen || deckHome is not { } saved) return;
        SetValue(IsDeckFullscreenPropertyKey, false);
        UpdateCaptionHeight();
        try
        {
            // Keep returning the original geometry while the native move/resize notifications run.
            RestoreWidgetGeometry(saved.Bounds, saved.Anchor, saved.Work, saved.Maximized);
        }
        finally
        {
            deckHome = null;
            ResetHoverEffect();
            CurrentDeck?.FullscreenChanged();
            DeckWindowRestored?.Invoke();
        }
    }
}
