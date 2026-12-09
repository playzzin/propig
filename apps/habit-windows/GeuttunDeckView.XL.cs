using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace ProPig.Habits;

internal sealed partial class GeuttunDeckView
{
    // A single footprint for hit testing and keyboard navigation. Only the cap moves when pressed.
    public static readonly DependencyProperty KeyFeedbackProperty = DependencyProperty.RegisterAttached(
        "KeyFeedback", typeof(string), typeof(GeuttunDeckView), new PropertyMetadata(null));
    public static void SetKeyFeedback(DependencyObject item, string? value) => item.SetValue(KeyFeedbackProperty, value);
    public static string? GetKeyFeedback(DependencyObject item) => item.GetValue(KeyFeedbackProperty) as string;

    private readonly GeuttunDeckLauncher launcher;
    private readonly Dictionary<int, GeuttunDeckLiveFace> liveFaces = [];
    private GeuttunDeckLiveSampler? liveSampler;
    private Window? liveWindow;
    private readonly DispatcherTimer keyLight = new() { Interval = TimeSpan.FromMilliseconds(1650) };
    private Button? litKey;
    private bool launching;
    private int revision;
    private int keySize = 1;
    private int wheelDelta;
    private bool wheelPages;
    private bool choosingXL;

    internal int ActiveLiveTimerCount => liveSampler?.IsRunning == true ? 1 : 0;

    private void ConfigureXL()
    {
        foreach (var arrow in new[] { Previous, Next })
        {
            arrow.Style = (Style)FindResource("XlChip");
            arrow.FontFamily = new FontFamily("Segoe UI");
            arrow.FontSize = 17;
            arrow.Margin = new Thickness(1,0,1,0);
            arrow.MinHeight = 24;
        }
        Pages.MinHeight = 24;
        Pages.HorizontalAlignment = HorizontalAlignment.Stretch;
        PageMenu.Margin = new Thickness(4,0,0,0);
        PageMenu.Style = (Style)FindResource("XlChip");
        PageMenu.MinHeight = 24;
        ProfileMenu.Click += (_, _) => ShowProfileMenu();
        XlProfiles.SelectionChanged += (_, _) =>
        {
            if (!choosingXL && state != null && XlProfiles.SelectedItem is ComboBoxItem { Tag: string id } && store.ActiveProfile(state) != id)
                Change(() => store.SelectProfile(id));
        };
        MonitorChoices.SelectionChanged += (_, _) =>
        {
            if (!choosingXL && MonitorChoices.SelectedItem is ComboBoxItem { IsEnabled: true, Tag: ScreenChoice target })
                SelectScreen(target);
        };
        XlPager.PreviewMouseWheel += (_, e) => WheelXL(e, true);
        MonitorRow.PreviewMouseWheel += (_, e) => WheelXL(e, false);
        PreviewKeyDown += (_, e) =>
        {
            // Modal editors own their keys; open lists keep normal WPF selection semantics.
            if (e.Handled || Pages.IsDropDownOpen || XlProfiles.IsDropDownOpen || MonitorChoices.IsDropDownOpen) return;
            if (e.Key is not (Key.PageUp or Key.PageDown) || Keyboard.Modifiers is not (ModifierKeys.Control or ModifierKeys.None)) return;
            if (Keyboard.Modifiers == ModifierKeys.None && Keyboard.FocusedElement is ComboBox) return;
            if (state is not { Pages.Count: > 1 }) return;
            Step(e.Key == Key.PageUp ? -1 : 1);
            e.Handled = true;
        };
        SizeChanged += (_, _) => { if (IsLoaded && state != null) FitXL(); };
        Keys.SizeChanged += (_, _) =>
        {
            RefreshBackgroundAspect();
            var side = Math.Min(Keys.ActualWidth / 8, Keys.ActualHeight / 4);
            var band = side < 40 ? 0 : side < 60 ? 1 : 2;
            if (band == keySize) return;
            keySize = band;
            if (Page is { } page)
                for (int i = 0; i < buttons.Count; i++)
                {
                    buttons[i].Margin = new Thickness(keySize == 0 ? 1 : 2);
                    var key = page.Keys.GetValueOrDefault(i);
                    liveFaces.GetValueOrDefault(i)?.RestoreAutomation();
                    buttons[i].Content = XLFace(i, key, key == null || SystemParameters.HighContrast ? null : buttons[i].Background as SolidColorBrush);
                }
        };
        IsVisibleChanged += XLLiveVisibilityChanged;
        keyLight.Tick += (_, _) => ExtinguishKey();
    }

    private void LoadXL()
    {
        liveWindow = Window.GetWindow(this);
        if (liveWindow != null) liveWindow.StateChanged += XLLiveWindowStateChanged;
        liveSampler = new(() => XLVisible && current(), PaintXLLiveFaces, sources: store.LiveData);
        SystemEvents.DisplaySettingsChanged += ScreensChanged;
        ReadScreens();
    }

    private void UnloadXL()
    {
        SystemEvents.DisplaySettingsChanged -= ScreensChanged;
        if (liveWindow != null) liveWindow.StateChanged -= XLLiveWindowStateChanged;
        liveWindow = null;
        liveSampler?.Dispose();
        liveSampler = null;
        PaintXLLiveFaces();
        liveFaces.Clear();
        EndRegistrationSession();
        ClearKeyResult();
        wheelDelta = 0;
    }

    private bool XLVisible => IsLoaded && IsVisible &&
        liveWindow is { IsVisible: true, WindowState: not WindowState.Minimized };

    private void XLLiveVisibilityChanged(object sender, DependencyPropertyChangedEventArgs args) => UpdateXLLiveActivity();
    private void XLLiveWindowStateChanged(object? sender, EventArgs args) => UpdateXLLiveActivity();

    private void UpdateXLLiveActivity()
    {
        var visible = XLVisible;
        if (!visible) ExtinguishKey();
        if (liveSampler == null) return;
        if (visible && liveFaces.Count > 0 && current())
            liveSampler.Start(liveFaces.Values.Any(face => face.Target == "system"),
                liveFaces.Values.Select(face => face.Target));
        else liveSampler.Stop();
        PaintXLLiveFaces();
    }

    private void PaintXLLiveFaces()
    {
        foreach (var face in liveFaces.Values) face.Update(liveSampler?.ReadingFor(face.Target));
    }

    private void ScreensChanged(object? sender, EventArgs args)
    {
        if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished) return;
        _ = Dispatcher.InvokeAsync(() =>
        {
            if (!IsLoaded || !current()) return;
            ReadScreens();
            if (state != null) PaintScreens();
        });
    }

    private void WheelXL(MouseWheelEventArgs args, bool pages)
    {
        if (args.Handled || args.Delta == 0 || Pages.IsDropDownOpen || MonitorChoices.IsDropDownOpen || state == null) return;
        if (wheelPages != pages) { wheelPages = pages; wheelDelta = 0; }
        if (Math.Sign(wheelDelta) != Math.Sign(args.Delta)) wheelDelta = 0;
        wheelDelta += args.Delta;
        args.Handled = true;
        if (Math.Abs(wheelDelta) < Mouse.MouseWheelDeltaForOneLine) return;
        var delta = -Math.Sign(wheelDelta);
        wheelDelta = 0;
        if (pages) Step(delta);
        else
        {
            var choices = ScreenChoices().Where(x => !x.Missing).ToArray();
            if (choices.Length < 2) return;
            var index = Array.FindIndex(choices, x => string.Equals(x.Id, state.SelectedMonitorId, StringComparison.OrdinalIgnoreCase));
            SelectScreen(choices[(Math.Max(0, index) + delta + choices.Length) % choices.Length]);
        }
    }

    private string RestingStatus()
    {
        if (Page is not { } page) return "";
        return page.Keys.Count == store.Capacity ? "키를 바꾸려면 파일·링크를 놓거나 우클릭하세요." : "파일·폴더·링크를 키에 놓거나 Ctrl+V로 등록하세요.";
    }

    private void ExtinguishKey()
    {
        keyLight.Stop();
        if (litKey != null) SetKeyFeedback(litKey, null);
        litKey = null;
    }

    private void ClearKeyResult()
    {
        revision++;
        var wasBusy = litKey != null && GetKeyFeedback(litKey) == "busy";
        ExtinguishKey();
        if (wasBusy && Feedback.Text.StartsWith('…')) Say("");
    }

    private void Light(Button button, string phase)
    {
        ExtinguishKey();
        if (!XLVisible) return;
        litKey = button;
        SetKeyFeedback(button, phase);
        if (phase != "busy") keyLight.Start();
    }

    private async Task RunXL(GeuttunDeckPage page, int slot, GeuttunDeckKey key)
    {
        if (launching || !IsLoaded || !current() || state == null) return;
        var generation = revision;
        var profile = store.ActiveProfile(state);
        var index = state.Pages.FindIndex(p => p.Id == page.Id);
        var turn = key.Action is "next-page" or "previous-page" or "page";
        var destination = key.Action == "page" ? key.Target : turn ? state.Pages[(index + (key.Action == "next-page" ? 1 : -1) + state.Pages.Count) % state.Pages.Count].Id : page.Id;
        var source = buttons[slot];
        bool SameView() => IsLoaded && current() && generation == revision && Page?.Id == page.Id &&
            state != null && store.ActiveProfile(state) == profile && Page.Keys.GetValueOrDefault(slot) == key;
        launching = true;
        Light(source, "busy");
        Say($"… {key.Title} 실행 중");
        try
        {
            var monitor = Window.GetWindow(this) is { } owner ? ProPigWindow.GetMonitor(owner) : 0;
            var status = await store.RunAsync(page.Id, slot, SameView, openWidget, key, launcher, monitor);
            if (!SameView()) return;
            var latest = store.Read();
            var sourcePage = latest.Pages.FirstOrDefault(p => p.Id == page.Id);
            var warning = !status.StartsWith("✓", StringComparison.Ordinal);
            if (store.ActiveProfile(latest) != profile || sourcePage?.Keys.GetValueOrDefault(slot) != key ||
                latest.ActivePageId != (warning ? page.Id : destination))
            {
                // A second view/process changed the binding or profile. Never draw its predecessor's result here.
                state = latest; Display(); Say(""); return;
            }
            if (turn && !warning) { state = latest; Display(); }
            else Light(source, warning ? "warning" : "ok");
            Say(status, warning);
        }
        catch (Exception error) when (ExpectedError(error) || error is System.ComponentModel.Win32Exception)
        {
            if (SameView()) { Light(source, "warning"); Say("! " + ErrorText(error), warning: true); }
        }
        finally
        {
            launching = false;
            if (ReferenceEquals(litKey, source) && GetKeyFeedback(source) == "busy") ExtinguishKey();
        }
    }

    private static string CompactTitle(GeuttunDeckKey key)
    {
        // Shorten our supplied captions in small windows. A name chosen in the editor always wins.
        if (key.Action == "next-page" && key.Title == "다음 페이지") return "다음";
        if (key.Action == "previous-page" && key.Title == "이전 페이지") return "이전";
        if (key.Action != "widget" || !GeuttunDeckStore.WidgetTargets.TryGetValue(key.Target, out var original) || key.Title != original)
            return key.Title;
        return key.Target switch
        {
            "clock" => "시계", "system" => "시스템", "memo-workspace" => "메모", "todo-planner" => "할 일", "usage" => "사용량",
            "bookmarks" => "북마크", "market" => "증시", _ => key.Title
        };
    }

    private void FitStatusText()
    {
        var wrap = ActualWidth < 520 && Feedback.Text.StartsWith('!');
        Feedback.TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap;
        Feedback.MaxHeight = wrap ? 38 : double.PositiveInfinity;
    }

    private UIElement XLFace(int slot, GeuttunDeckKey? key, SolidColorBrush? color)
    {
        liveFaces.Remove(slot);
        if (slot == 0) PreparePageBackground();
        ApplyBackgroundTile(slot, key);
        var grid = new Grid { ClipToBounds = true, Margin = new Thickness(keySize == 0 ? 0 : 1) };
        var ink = color == null ? null : GeuttunDeckEditor.OnColor(color);
        var small = keySize < 2;
        var showCaption = key != null && (showLabels || editing);
        grid.RowDefinitions.Add(new RowDefinition());
        if (showCaption) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        if (key == null)
        {
            var empty = new TextBlock { Text = editing ? "+" : "·", FontFamily = new FontFamily("Segoe UI"),
                FontSize = editing ? 20 : 17, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            empty.SetResourceReference(TextBlock.ForegroundProperty, "HabitMuted");
            grid.Children.Add(empty);
        }
        else
        {
            var brand = GeuttunDeckBrandFace.Create(key, buttons[slot]);
            FrameworkElement symbol = brand ?? GeuttunDeckEditor.Graphic(key.Icon, 36, ink, key.Action == "previous-page");
            if (key.Image is { } data)
            {
                if (!icons.TryGetValue(data, out var art) && GeuttunDeckArtwork.Preview(data) is { } decoded) icons[data] = art = decoded;
                if (art != null)
                {
                    symbol = new Image { Source = art, Stretch = Stretch.Uniform, Width = 66, Height = 66 };
                    RenderOptions.SetBitmapScalingMode(symbol, BitmapScalingMode.HighQuality);
                }
            }
            var box = new Viewbox { Child = symbol, MaxWidth = (key.Image == null && brand == null ? 34 : 64) * scale,
                MaxHeight = (key.Image == null && brand == null ? 34 : 64) * scale, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly,
                Margin = new Thickness(2, keySize == 0 ? 0 : small ? 1 : 3, 2, 0), HorizontalAlignment = HorizontalAlignment.Center };
            grid.Children.Add(box);
            if (GeuttunDeckLiveFace.Supports(key))
                liveFaces[slot] = new(GeuttunDeckLiveFace.LiveTarget(key.Target), buttons[slot], box, keySize, scale, ink);
            if (showCaption)
            {
                var caption = new TextBlock { Text = small ? CompactTitle(key) : key.Title, TextAlignment = TextAlignment.Center, FontSize = (keySize == 0 ? 9 : small ? 10 : 11.5) * scale,
                    FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis,
                    TextWrapping = small ? TextWrapping.NoWrap : TextWrapping.Wrap, MaxHeight = (small ? 15 : 32) * scale,
                    Margin = new Thickness(1, 0, 1, small ? 0 : 2) };
                if (ink != null) caption.Foreground = ink; else caption.SetResourceReference(TextBlock.ForegroundProperty, "HabitText");
                Grid.SetRow(caption, 1); grid.Children.Add(caption);
            }
        }
        if (editing && keySize > 0)
        {
            var number = new TextBlock { Text = (slot + 1).ToString("00"), FontFamily = new FontFamily("Segoe UI"), FontSize = 9,
                Margin = new Thickness(2,0,0,0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
            if (ink != null) number.Foreground = ink; else number.SetResourceReference(TextBlock.ForegroundProperty, "HabitMuted");
            grid.Children.Add(number);
        }
        // Both Display and the size-band update build the slots in order.
        if (slot == buttons.Count - 1) UpdateXLLiveActivity();
        return grid;
    }
}
