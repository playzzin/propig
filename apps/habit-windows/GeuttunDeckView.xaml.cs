using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ProPig.Habits;

internal sealed partial class GeuttunDeckView : UserControl
{
    private sealed record Move(string PageId, int Slot, GeuttunDeckKey Key);
    private const string DragFormat = "ProPig.GeuttunDeck.Move";
    private readonly GeuttunDeckStore store;
    private readonly Func<bool> current;
    private readonly Action<string> openWidget;
    private readonly List<Button> buttons = [];
    private readonly Dictionary<string, BitmapSource> icons = [];
    private GeuttunDeckState? state;
    private GeuttunDeckPage? Page => state?.Pages.FirstOrDefault(page => page.Id == state.ActivePageId);
    private bool editing, refreshing, showLabels = true, showPageName = true;
    private double scale = 1;
    private Move? moving;
    private Move? dragging;
    private Point? dragStart;
    private Point? swipeStart;

    internal GeuttunDeckView(GeuttunDeckStore store, Func<bool> current, Action<string> openWidget, GeuttunDeckLauncher? launcher = null)
    {
        this.store = store;
        this.current = current;
        this.openWidget = openWidget;
        this.launcher = launcher ?? new GeuttunDeckLauncher();
        InitializeComponent();
        if (IsXL) ConfigureXL();
        Edit.Click += (_, _) => SetEditing(!editing);
        PageMenu.Click += (_, _) => ShowPageMenu();
        Previous.Click += (_, _) => Step(-1);
        Next.Click += (_, _) => Step(1);
        TouchPrevious.Click += (_, _) => Step(-1);
        TouchNext.Click += (_, _) => Step(1);
        TouchSurface.MouseLeftButtonDown += (_, e) =>
        {
            swipeStart = e.GetPosition(TouchSurface);
            TouchSurface.CaptureMouse();
        };
        TouchSurface.MouseLeftButtonUp += (_, e) =>
        {
            var start = swipeStart;
            if (TouchSurface.IsMouseCaptured) TouchSurface.ReleaseMouseCapture();
            if (start is Point p && Math.Abs(e.GetPosition(TouchSurface).X - p.X) >= 26)
                Step(e.GetPosition(TouchSurface).X < p.X ? 1 : -1);
        };
        TouchSurface.LostMouseCapture += (_, _) => swipeStart = null;
        Pages.SelectionChanged += (_, _) =>
        {
            if (!refreshing && Pages.SelectedItem is ComboBoxItem { Tag: string id } && id != Page?.Id)
                SelectPageFromView(id);
        };
        Retry.Click += (_, _) => LoadState();
        Keys.Rows = store.Model.Rows;
        Keys.Columns = store.Model.Columns;
        if (store.Model.Knobs > 0)
        {
            Knobs.Columns = store.Model.Knobs;
            KnobHeight.Height = new GridLength(.64, GridUnitType.Star);
            TouchBar.Visibility = Knobs.Visibility = Visibility.Visible;
            Previous.Visibility = Next.Visibility = Visibility.Collapsed;
        }
        for (var i = 0; i < store.Capacity; i++)
        {
            var button = CreateSlot(i);
            (IsKnob(i) ? Knobs : Keys).Children.Add(button);
            buttons.Add(button);
        }
        Loaded += (_, _) => { SystemParameters.StaticPropertyChanged += SystemColorsChanged; if (IsXL) LoadXL(); LoadState(); };
        Unloaded += (_, _) => { SystemParameters.StaticPropertyChanged -= SystemColorsChanged; if (IsXL) UnloadXL(); };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && editing)
            {
                if (moving != null) { moving = null; Display(); EditingHint(); }
                else SetEditing(false);
                e.Handled = true;
            }
            else if (e.Key == Key.F2 && Keyboard.FocusedElement is Button { Tag: int slot } && buttons.Contains((Button)Keyboard.FocusedElement))
            {
                EditSlot(slot);
                e.Handled = true;
            }
        };
    }

    private void SystemColorsChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SystemParameters.HighContrast) && state != null) Display();
    }

    private bool IsKnob(int slot) => slot >= store.Model.GridSlots;
    private string SlotName(int slot) => IsKnob(slot) ? $"노브 {slot - store.Model.GridSlots + 1}" : $"{slot + 1}번 키";
    internal void OpenEditor() => SetEditing(true);

    internal void ApplyPresentation(DesktopWidgetPlacement placement)
    {
        showLabels = placement.IsVisible("key-labels");
        showPageName = placement.IsVisible("page-name");
        scale = Math.Clamp(placement.ScalePercent, 85, 125) / 100d;
        if (state != null) Display();
    }

    private void SetEditing(bool value)
    {
        if (!current()) return;
        editing = value;
        moving = null;
        LoadState();
        if (value && state != null) EditingHint();
    }

    private void EditingHint() => Say("키를 선택해 편집하거나 끌어서 자리를 바꾸세요.");

    private Button CreateSlot(int slot)
    {
        var button = new Button { Tag = slot, Style = (Style)FindResource(IsXL ? "XlSlot" : "DeckSlot") };
        AutomationProperties.SetAutomationId(button, $"GeuttunDeckSlot{slot + 1}");
        button.Click += async (_, _) =>
        {
            if (!current() || Page is not { } page) return;
            var binding = page.Keys.GetValueOrDefault(slot);
            if (moving != null) Swap(moving, slot, binding);
            else if (editing || binding == null || IsXL && binding.Action == "none") EditSlot(slot);
            else if (IsXL) await RunXL(page, slot, binding);
            else WithFeedback(() =>
            {
                var status = store.Run(page.Id, slot, current, openWidget, binding);
                if (!current()) return;
                if (status.Length > 0 || binding.Action is "next-page" or "previous-page")
                {
                    state = store.Read();
                    Display();
                }
                Say(status);
            });
        };
        var menu = new ContextMenu();
        button.ContextMenu = menu;
        menu.Items.Add(new MenuItem { Header = "키 편집…" });
        menu.Opened += (_, _) =>
        {
            menu.Items.Clear();
            AddMenuItem(menu, SlotName(slot) + " 편집…", () => EditSlot(slot));
            if (Page?.Keys.GetValueOrDefault(slot) is { } key)
                AddMenuItem(menu, "자리 바꾸기", () => BeginMove(slot, key));
        };
        button.PreviewMouseLeftButtonDown += (_, e) => dragStart = e.GetPosition(this);
        button.PreviewMouseMove += (_, e) =>
        {
            if (!editing || !current() || e.LeftButton != MouseButtonState.Pressed || dragStart is not Point p ||
                Page is not { } page || !page.Keys.TryGetValue(slot, out var key)) return;
            var here = e.GetPosition(this);
            if (Math.Abs(here.X - p.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(here.Y - p.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            dragStart = null;
            dragging = new(page.Id, slot, key);
            try { DragDrop.DoDragDrop(button, new DataObject(DragFormat, "key"), DragDropEffects.Move); }
            finally { dragging = null; }
            e.Handled = true;
        };
        button.DragOver += (_, e) =>
        {
            e.Effects = editing && dragging is { } drag && drag.PageId == Page?.Id && e.Data.GetDataPresent(DragFormat, false)
                ? DragDropEffects.Move : DragDropEffects.None;
            e.Handled = true;
        };
        button.Drop += (_, e) =>
        {
            if (editing && dragging is { } drag && e.Data.GetDataPresent(DragFormat, false))
                Swap(drag, slot, Page?.Keys.GetValueOrDefault(slot));
            e.Handled = true;
        };
        return button;
    }

    private void BeginMove(int slot, GeuttunDeckKey key)
    {
        if (!current() || Page is not { } page) return;
        editing = true;
        moving = new(page.Id, slot, key);
        Display();
        Say($"{SlotName(slot)}와 자리를 바꿀 키를 선택하세요. Esc를 누르면 취소합니다.");
    }

    private void Swap(Move source, int to, GeuttunDeckKey? target)
    {
        if (!current() || source.PageId != Page?.Id) return;
        moving = null;
        if (source.Slot == to) { Display(); EditingHint(); return; }
        Change(() => store.SwapKeys(source.PageId, source.Slot, to, source.Key, target), "✓ 키 자리를 바꿨습니다.");
    }

    private void LoadState()
    {
        WithFeedback(() =>
        {
            state = store.Read();
            Display();
            Say(editing ? "키를 선택해 편집하거나 끌어서 자리를 바꾸세요." : "");
        });
    }

    private void Change(Func<GeuttunDeckState> change, string message = "")
    {
        if (!current()) return;
        WithFeedback(() =>
        {
            state = change();
            moving = null;
            Display();
            Say(message);
        });
    }

    internal static bool ExpectedError(Exception error) => error is InvalidDataException or IOException or UnauthorizedAccessException or
        JsonException or InvalidOperationException or ArgumentException or NotSupportedException or FormatException or TimeoutException;

    internal static string ErrorText(Exception error) => error is IOException or UnauthorizedAccessException or JsonException or TimeoutException
        ? "파일을 읽거나 저장할 수 없습니다. 경로와 쓰기 권한을 확인해 주세요." : error.Message;

    private void WithFeedback(Action action)
    {
        try { action(); }
        catch (Exception e) when (ExpectedError(e))
        {
            moving = null;
            try { state = store.Read(); Display(); }
            catch (Exception readError) when (ExpectedError(readError)) { state = null; Display(); }
            Say("! " + ErrorText(e), warning: true, retry: true);
        }
    }

    private void Say(string message, bool warning = false, bool retry = false)
    {
        if (IsXL && message.Length == 0) message = RestingStatus();
        Feedback.Text = message;
        if (IsXL) FitStatusText();
        Feedback.ToolTip = message;
        Feedback.SetResourceReference(TextBlock.ForegroundProperty, warning ? "GeuttunBrushStatusAttention" : IsXL && message.StartsWith("✓") ? "GeuttunBrushStatusApplied" : "HabitMuted");
        Footer.Visibility = message.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        Retry.Visibility = warning && (!IsXL || retry) ? Visibility.Visible : Visibility.Collapsed;
        if (message.Length > 0)
            UIElementAutomationPeer.FromElement(Feedback)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private void Display()
    {
        var page = Page;
        if (IsXL) ClearKeyResult();
        refreshing = true;
        try
        {
            Pages.Items.Clear();
            if (state != null)
                foreach (var item in state.Pages)
                {
                    var index = Pages.Items.Count + 1;
                    var choice = new ComboBoxItem { Tag = item.Id, Content = showPageName ? item.Name : $"{index} / {state.Pages.Count}" };
                    Pages.Items.Add(choice);
                    if (item.Id == page?.Id) Pages.SelectedItem = choice;
                }
        }
        finally { refreshing = false; }
        if (IsXL) PaintXLNavigation();
        var turn = state?.Pages.Count > 1;
        Previous.IsEnabled = Next.IsEnabled = TouchPrevious.IsEnabled = TouchNext.IsEnabled = turn;
        TouchPage.Text = $"{Pages.SelectedIndex + 1} / {Pages.Items.Count}";
        Edit.Content = editing ? "편집 완료" : "키 편집";
        Edit.SetResourceReference(StyleProperty, editing ? "HabitPrimaryButton" : "HabitButton");
        AutomationProperties.SetName(Edit, (string)Edit.Content);
        Edit.IsEnabled = PageMenu.IsEnabled = page != null;
        PageMenu.Visibility = editing ? Visibility.Visible : Visibility.Collapsed;
        var visibleIcons = page?.Keys.Values.Select(key => key.Image).Where(image => image != null).ToHashSet();
        foreach (var image in icons.Keys.Where(image => visibleIcons?.Contains(image) != true).ToArray()) icons.Remove(image);
        for (var i = 0; i < buttons.Count; i++)
        {
            var key = page?.Keys.GetValueOrDefault(i);
            var button = buttons[i];
            button.IsEnabled = page != null;
            var name = SlotName(i) + (key == null ? " · 빈 자리" : " · " + key.Title);
            if (IsXL && key?.Action == "none") name += " · 동작 미지정";
            AutomationProperties.SetName(button, name);
            button.ToolTip = name + (editing || key == null || (IsXL && key.Action == "none") ? " · 편집" : " · 실행 (F2로 편집)");
            button.SetResourceReference(BorderBrushProperty, moving?.Slot == i ? "HabitMint" : "HabitControlLine");
            var color = key == null || SystemParameters.HighContrast ? null : (SolidColorBrush)new BrushConverter().ConvertFromString(key.Color)!;
            if (color != null && !IsKnob(i)) button.Background = color;
            else button.SetResourceReference(BackgroundProperty, key == null || IsKnob(i) ? "GeuttunBrushSurfaceSunken" : "GeuttunBrushSurfaceRaised");
            button.Content = IsXL ? XLFace(i, key, color) : KeyFace(key, IsKnob(i), showLabels || editing, scale, color);
        }
    }

    private UIElement KeyFace(GeuttunDeckKey? key, bool knob, bool label, double zoom, SolidColorBrush? color)
    {
        var grid = new Grid { ClipToBounds = true, Margin = new Thickness(2) };
        grid.RowDefinitions.Add(new RowDefinition());
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Brush? ink = color == null ? null : GeuttunDeckEditor.OnColor(color);
        FrameworkElement graphic;
        if (key == null)
        {
            var placeholder = new TextBlock { Text = editing ? "+" : "·", FontSize = 19 * zoom,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            placeholder.SetResourceReference(TextBlock.ForegroundProperty, "HabitMuted");
            graphic = placeholder;
        }
        else graphic = GeuttunDeckEditor.Graphic(key.Icon, 24 * zoom, ink, key.Action == "previous-page");
        if (key?.Image is { } data)
        {
            if (!icons.TryGetValue(data, out var bitmap) && GeuttunDeckArtwork.Preview(data) is { } decoded) icons[data] = bitmap = decoded;
            if (bitmap != null) graphic = new Image { Source = bitmap, Width = 46 * zoom, Height = 46 * zoom, Stretch = Stretch.Uniform };
        }
        var face = new Grid { Width = (knob ? 46 : key?.Image == null ? 34 : 48) * zoom, Height = (knob ? 46 : key?.Image == null ? 34 : 48) * zoom };
        if (knob)
        {
            var circle = new Border { CornerRadius = new CornerRadius(64), BorderThickness = new Thickness(2) };
            if (color != null) circle.Background = color;
            else circle.SetResourceReference(Border.BackgroundProperty, "GeuttunBrushSurfaceSunken");
            circle.SetResourceReference(Border.BorderBrushProperty, "GeuttunBrushBorderStrong");
            face.Children.Add(circle);
            graphic.Margin = new Thickness(5);
        }
        face.Children.Add(graphic);
        grid.Children.Add(new Viewbox { Child = face, StretchDirection = StretchDirection.DownOnly,
            Stretch = Stretch.Uniform, Margin = new Thickness(2,4,2,1) });
        if (label && key != null)
        {
            var title = new TextBlock { Text = key.Title, TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
                TextWrapping = TextWrapping.Wrap, MaxHeight = 29 * zoom, FontSize = 11 * zoom, FontWeight = FontWeights.SemiBold, Margin = new Thickness(1,0,1,2) };
            if (!knob && ink != null) title.Foreground = ink;
            else title.SetResourceReference(TextBlock.ForegroundProperty, "HabitText");
            Grid.SetRow(title, 1);
            grid.Children.Add(title);
        }
        return grid;
    }

    private void Step(int delta)
    {
        if (state is not { Pages.Count: > 1 } saved || Page is not { } page) return;
        var index = saved.Pages.IndexOf(page);
        SelectPageFromView(saved.Pages[(index + delta + saved.Pages.Count) % saved.Pages.Count].Id);
    }

    private static void AddMenuItem(ContextMenu menu, string name, Action click, bool enabled = true)
    {
        var item = new MenuItem { Header = name, IsEnabled = enabled };
        item.Click += (_, _) => click();
        menu.Items.Add(item);
    }

    private void ShowPageMenu()
    {
        if (!current() || Page is not { } page || state == null || Window.GetWindow(this) is not { } owner) return;
        var menu = new ContextMenu { PlacementTarget = PageMenu, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        AddMenuItem(menu, "페이지 추가…", () => EditPageName(owner, null), state.Pages.Count < GeuttunDeckStore.MaxPages);
        AddMenuItem(menu, "이름 변경…", () => EditPageName(owner, page));
        AddMenuItem(menu, "페이지 삭제…", () =>
        {
            if (current() && MessageBox.Show(owner, $"‘{page.Name}’ 페이지와 이 페이지의 키를 삭제할까요?", "페이지 삭제",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes)
                Change(() => store.RemovePage(page.Id), "✓ 페이지를 삭제했습니다.");
        }, state.Pages.Count > 1);
        menu.IsOpen = true;
    }

    private void EditPageName(Window owner, GeuttunDeckPage? page)
    {
        if (!current()) return;
        var title = page == null ? "페이지 추가" : "페이지 이름 변경";
        if (GeuttunDeckEditor.PageName(owner, title, page?.Name ?? "", name =>
        {
            if (!current()) throw new InvalidOperationException("창 또는 계정이 바뀌었습니다.");
            state = page == null ? store.AddPage(name) : store.RenamePage(page.Id, name);
        }))
        {
            moving = null;
            Display();
            Say("✓ 페이지를 저장했습니다.");
        }
    }

    private void EditSlot(int slot)
    {
        if (!current() || Page is not { } page || Window.GetWindow(this) is not { } owner) return;
        var previous = page.Keys.GetValueOrDefault(slot);
        moving = null;
        var saved = GeuttunDeckEditor.Edit(owner, SlotName(slot), previous, key =>
        {
            if (!current()) throw new InvalidOperationException("창 또는 계정이 바뀌었습니다.");
            state = store.SetKey(page.Id, slot, key, previous);
        }, IsXL ? state?.Pages : null);
        if (!current()) return;
        if (saved) { Display(); Say("✓ 키를 저장했습니다."); }
        buttons[slot].Focus();
    }
}
