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
    private sealed record Move(string Profile, string PageId, int Slot, GeuttunDeckKey Key);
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
    private Point? dragStart;

    internal GeuttunDeckView(GeuttunDeckStore store, Func<bool> current, Action<string> openWidget, GeuttunDeckLauncher? launcher = null, Func<IDataObject?>? readClipboard = null, Action<IDataObject>? writeClipboard = null)
    {
        this.store = store;
        this.current = current;
        this.openWidget = openWidget;
        this.readClipboard = readClipboard ?? Clipboard.GetDataObject;
        this.writeClipboard = writeClipboard ?? (data => Clipboard.SetDataObject(data, copy: false));
        this.launcher = launcher ?? new GeuttunDeckLauncher();
        InitializeComponent();
        ConfigureInspector();
        ConfigureWidgetTab();
        ConfigureXLNavigation();
        ConfigureRegistration();
        Edit.Click += (_, _) => SetEditing(!editing);
        PageMenu.Click += (_, _) => ShowPageMenu();
        GroupParent.Click += (_, _) => LeaveCurrentGroup();
        GroupExit.Click += (_, _) => LeaveCurrentGroup();
        Previous.Click += (_, _) => Step(-1);
        Next.Click += (_, _) => Step(1);
        Pages.SelectionChanged += (_, _) =>
        {
            if (!refreshing && Pages.SelectedItem is ComboBoxItem { Tag: string id } && id != Page?.Id)
                SelectPageFromView(id);
        };
        Retry.Click += (_, _) => LoadState();
        Keys.Rows = store.Model.Rows;
        Keys.Columns = store.Model.Columns;
        for (var i = 0; i < store.Capacity; i++)
        {
            var button = CreateSlot(i);
            Keys.Children.Add(button);
            buttons.Add(button);
        }
        Loaded += (_, _) => { SystemParameters.StaticPropertyChanged += SystemColorsChanged; LoadXL(); LoadState(); };
        Unloaded += (_, _) =>
        {
            SystemParameters.StaticPropertyChanged -= SystemColorsChanged;
            InWidgetSettings = false;
            ReleaseWidgetPanel();
            widgetUndo.Clear();
            widgetRedo.Clear();
            ResetKeySelection();
            CloseInspector();
            editing = false;
            RestoreInspectorPlacement();
            UnloadXL();
        };
        base.PreviewKeyDown += (_, e) =>
        {
            if (e.Handled || editorDialogOpen || HandleLayoutHistoryKey(e)) return;
            if (e.Key == Key.ImeProcessed) return;
            if (e.Key == Key.Escape)
            {
                if (IsXLDropDownOpen || InWidgetSettings && WidgetChoices.IsDropDownOpen) return;
                if (InWidgetSettings && !InspectorOwnsInput(e.OriginalSource as DependencyObject))
                {
                    SetWidgetMode(false);
                    e.Handled = true;
                    return;
                }
                if ((!editing || sequenceRun?.Source.Trial == true) && CancelSequence(announce: true))
                {
                    e.Handled = true;
                    return;
                }
                if (Page?.IsGroup == true && !InspectorOwnsInput(e.OriginalSource as DependencyObject) && LeaveCurrentGroup())
                {
                    e.Handled = true;
                    return;
                }
            }
            if (InspectorOwnsInput(e.OriginalSource as DependencyObject)) return;
            if (e.Key == Key.Escape && editing)
            {
                if (moving != null) { moving = null; Display(); EditingHint(); }
                else if (!CollapseKeySelection()) SetEditing(false);
                e.Handled = true;
            }
            else if (e.Key == Key.F2 && Keyboard.FocusedElement is Button { Tag: int slot } && buttons.Contains((Button)Keyboard.FocusedElement))
            {
                EditSlot(slot, focusName: true);
                e.Handled = true;
            }
        };
    }

    private void SystemColorsChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(SystemParameters.HighContrast)) return;
        if (state != null) Display();
        inspector?.Form.RefreshPreview();
    }

    private static string SlotName(int slot) => $"{slot + 1}번 키";
    internal void OpenEditor() => SetEditing(true);
    internal bool IsEditing => editing;

    internal void ApplyPresentation(DesktopWidgetPlacement placement)
    {
        showLabels = placement.IsVisible("key-labels");
        showPageName = placement.IsVisible("page-name");
        scale = Math.Clamp(placement.ScalePercent, 85, 125) / 100d;
        if (state != null) Display();
    }

    private void SetEditing(bool value)
    {
        if (!current() || editorDialogOpen || editing == value || !value && !FlushInspectorEdit()) return;
        var interrupted = CancelSequence();
        editing = value;
        moving = null;
        if (value) ExpandForInspector();
        else
        {
            InWidgetSettings = false;
            ReleaseWidgetPanel();
            ResetKeySelection();
            CloseInspector();
            RestoreInspectorPlacement();
        }
        FitInspector();
        LoadState();
        if (interrupted) Say(SequenceCanceled, warning: true);
        else if (value && state != null) EditingHint();
    }

    private void EditingHint() => Say("Ctrl+클릭으로 키를 고르고 Shift+클릭으로 범위를 선택하세요. Ctrl+A로 모두 선택합니다.");

    private Button CreateSlot(int slot)
    {
        var button = new SlotButton { Tag = slot, Style = (Style)FindResource("XlSlot") };
        AutomationProperties.SetAutomationId(button, $"GeuttunDeckSlot{slot + 1}");
        WirePressLogic(button, slot);
        button.Click += (_, _) =>
        {
            if (CompleteSlotPress(slot) || !current() || RegistrationInProgress || Page == null || !FlushOtherTaps(slot)) return;
            if (IsBackSlot(slot)) LeaveCurrentGroup();
            else if (moving is { } source) Swap(source, slot);
            else if (editing && Keyboard.Modifiers == ModifierKeys.Control) ToggleKeySelection(slot);
            else if (editing && Keyboard.Modifiers == ModifierKeys.Shift) SelectKeyRectangle(selectionAnchor ?? slot, slot);
            else if (PressSourceAt(slot) is { } press) ActivateTap(press);
            else EditSlot(slot, focusSearch: Page.Keys.GetValueOrDefault(slot) == null);
        };
        var menu = new ContextMenu();
        button.ContextMenu = menu;
        menu.Items.Add(new MenuItem { Header = "키 편집…" });
        menu.Opened += (_, _) =>
        {
            menu.Items.Clear();
            if (IsBackSlot(slot))
            {
                AddMenuItem(menu, BackCaption, () => LeaveCurrentGroup());
                return;
            }
            if (CanGroupSelection) AddMenuItem(menu, "묶음으로 만들기", CreateSelectionGroup);
            if (editing && Page?.Keys.GetValueOrDefault(slot)?.Action == "group")
                AddMenuItem(menu, "묶음 열어 편집", () => OpenSelectedGroup(slot));
            AddMenuItem(menu, SlotName(slot) + " 편집…", () => EditSlot(slot));
            AddRegistrationMenu(menu, slot);
            if (Page?.Keys.ContainsKey(slot) == true)
            {
                AddMenuItem(menu, "비우기 (Delete)", () => ClearSelection(slot));
                AddMenuItem(menu, "자리 바꾸기", () => BeginMove(slot));
            }
        };
        button.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (editing && e.ClickCount == 2 && Keyboard.Modifiers == ModifierKeys.None && OpenSelectedGroup(slot))
            {
                dragStart = null;
                e.Handled = true;
                return;
            }
            dragStart = Keyboard.Modifiers == ModifierKeys.None ? e.GetPosition(this) : null;
        };
        button.PreviewMouseMove += (_, e) =>
        {
            if (!editing || !current() || RegistrationInProgress || Keyboard.Modifiers != ModifierKeys.None ||
                e.LeftButton != MouseButtonState.Pressed || dragStart is not Point p ||
                Page is not { } page || !page.Keys.ContainsKey(slot)) return;
            var here = e.GetPosition(this);
            if (Math.Abs(here.X - p.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(here.Y - p.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            dragStart = null;
            DragKey(slot, data => DragDrop.DoDragDrop(button, data, DragDropEffects.Move));
            e.Handled = true;
        };
        BindSelectionCopy(button);
        WireRegistration(button, slot);
        return button;
    }

    private void BeginMove(int slot)
    {
        if (!current() || Page is not { } page || !page.Keys.TryGetValue(slot, out var key)) return;
        if (!editing) SetEditing(true);
        if (Page?.Keys.GetValueOrDefault(slot) != key) return;
        moving = new(store.ActiveProfile(state!), page.Id, slot, key);
        Display();
        Say($"{SlotName(slot)}와 자리를 바꿀 키를 선택하세요. Esc를 누르면 취소합니다.");
    }

    private void Swap(Move source, int to)
    {
        bool SamePage() => IsLoaded && current() && state != null &&
            source.Profile == store.ActiveProfile(state) && source.PageId == Page?.Id;
        if (!SamePage() || RegistrationInProgress || IsBackSlot(to)) return;
        moving = null;
        if (source.Slot == to) { Display(); EditingHint(); return; }
        if (Page!.Keys.GetValueOrDefault(source.Slot) != source.Key)
        {
            Display();
            Say("! 자리를 바꿀 키가 바뀌었습니다. 다시 선택해 주세요.", warning: true);
            return;
        }
        if (!FlushInspectorEdit()) { Display(); return; }
        if (!SamePage()) return;
        if (!Page!.Keys.TryGetValue(source.Slot, out var key))
        {
            Say("! 자리를 바꿀 키가 바뀌었습니다. 다시 선택해 주세요.", warning: true);
            return;
        }
        var target = Page.Keys.GetValueOrDefault(to);
        var at = RegistrationAt(to, GeuttunDeckBatchKind.Edit);
        if (CommitSlotChanges(at, [new(source.Slot, key, target), new(to, target, key)], restoring: true))
            ShowLayoutNotice($"{SlotName(source.Slot)}와 {SlotName(to)}의 자리를 바꿨어요");
    }

    private void LoadState()
    {
        if (!current()) return;
        WithFeedback(() =>
        {
            state = store.Read();
            Display();
            if (editing) EditingHint();
            else Say(SequenceProgress ?? "");
        });
    }

    private void ChangeLayout(Func<GeuttunDeckState> change, string message)
    {
        if (!current()) return;
        if (!FlushInspectorEdit())
        {
            Display();
            return;
        }
        ApplyDeckChange(change, message);
    }

    private void ApplyDeckChange(Func<GeuttunDeckState> change, string message)
    {
        WithFeedback(() =>
        {
            state = change();
            moving = null;
            Display();
            Say(SequenceProgress ?? message);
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

    private bool feedbackWarning;

    private void Say(string message, bool warning = false, bool retry = false, bool announce = true)
    {
        if (message.Length == 0) message = RestingStatus();
        feedbackWarning = warning;
        Feedback.Text = message;
        FitStatusText();
        Feedback.ToolTip = message;
        Feedback.SetResourceReference(TextBlock.ForegroundProperty, warning ? "GeuttunBrushStatusAttention" : message.StartsWith("✓") ? "GeuttunBrushStatusApplied" : "HabitMuted");
        Footer.Visibility = message.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        Retry.Visibility = warning && retry ? Visibility.Visible : Visibility.Collapsed;
        if (announce && message.Length > 0)
            UIElementAutomationPeer.CreatePeerForElement(Feedback)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private void Display()
    {
        SyncSelectionPage();
        var page = Page;
        var visible = state != null ? GeuttunDeckStore.VisiblePages(state) : [];
        var parentPage = state != null && page?.IsGroup == true ? GeuttunDeckStore.GroupOwner(state, page.Id)?.Page.Id : page?.Id;
        RefreshPressContext();
        ClearKeyResult();
        RefreshRegistration();
        refreshing = true;
        try
        {
            Pages.Items.Clear();
            foreach (var item in visible)
                {
                    var index = Pages.Items.Count + 1;
                    var choice = new ComboBoxItem { Tag = item.Id, Content = showPageName ? item.Name : $"{index} / {visible.Count}" };
                    Pages.Items.Add(choice);
                    if (item.Id == parentPage) Pages.SelectedItem = choice;
                }
        }
        finally { refreshing = false; }
        PaintXLNavigation();
        PaintGroupLocation();
        PaintWidgetMode();
        var turn = visible.Count > 1;
        Previous.IsEnabled = Next.IsEnabled = turn;
        Edit.Content = editing ? "편집 완료" : "키 편집";
        Edit.SetResourceReference(StyleProperty, editing ? "HabitPrimaryButton" : "HabitButton");
        AutomationProperties.SetName(Edit, (string)Edit.Content);
        Edit.IsEnabled = PageMenu.IsEnabled = page != null;
        PageMenu.Visibility = editing && page?.IsGroup != true ? Visibility.Visible : Visibility.Collapsed;
        var visibleIcons = state?.Pages.Where(p => p.Id == page?.Id || p.IsGroup && page?.Keys.Values.Any(key => key.Target == p.Id) == true)
            .SelectMany(p => p.Keys.Values).Select(key => key.Image).Where(image => image != null).ToHashSet();
        foreach (var image in icons.Keys.Where(image => visibleIcons?.Contains(image) != true).ToArray()) icons.Remove(image);
        for (var i = 0; i < buttons.Count; i++)
        {
            var key = page?.Keys.GetValueOrDefault(i);
            var button = buttons[i];
            button.IsEnabled = page != null;
            var back = IsBackSlot(i);
            var empty = editing && page?.IsGroup == true ? " · 키를 끌어 놓거나 눌러서 추가" : " · 빈 자리";
            var name = SlotName(i) + (back ? " · " + BackCaption : key == null ? empty : " · " + key.Title);
            if (key?.Action == "none") name += " · 동작 없음";
            AutomationProperties.SetName(button, name);
            var gestures = "";
            if (!editing && key?.Hold != null)
            {
                gestures += " · 길게 누르기 또는 Shift+Enter";
                // Let the deck handle touch hold instead of promoting it to a right-click.
                Stylus.SetIsPressAndHoldEnabled(button, false);
            }
            else button.ClearValue(Stylus.IsPressAndHoldEnabledProperty);
            if (!editing && key?.Double != null) gestures += " · 두 번 누르기";
            if (!editing && key?.Action == "sequence") gestures += " · 다시 누르거나 Esc로 중단";
            var warning = key?.KeyWarning();
            button.ToolTip = back ? BackCaption : name + (key?.Action == "reveal" ? " · 파일 위치 열기" : "") +
                (editing || key == null || key.Action == "none" || key.MissingTarget() != null ? " · 편집" : " · 실행 (F2로 편집)") + gestures +
                (warning == null ? "" : " · " + warning);
            var help = "파일·폴더·링크 또는 단축키를 놓아 등록합니다. Ctrl+C로 키 복사, Ctrl+V로 붙여넣기, F2로 편집합니다." + gestures;
            AutomationProperties.SetHelpText(button, back ? "원래 페이지로 돌아갑니다." : editing
                ? "Ctrl+클릭으로 개별 키, Shift+클릭 또는 Shift+방향키로 범위, Ctrl+A로 모든 키를 선택합니다. " + help + " " + warning
                : help + " " + warning);
            button.SetResourceReference(BorderBrushProperty, moving?.Slot == i ? "HabitMint" : "HabitControlLine");
            var color = key == null || SystemParameters.HighContrast ? null : (SolidColorBrush)new BrushConverter().ConvertFromString(key.Color)!;
            if (color != null) button.Background = color;
            else button.SetResourceReference(BackgroundProperty, key == null ? "GeuttunBrushSurfaceSunken" : "GeuttunBrushSurfaceRaised");
            button.Content = XLFace(i, key, color);
        }
        RefreshInspector();
        PaintSequenceProgress();
    }

    private void Step(int delta)
    {
        if (state is not { } saved || GeuttunDeckStore.VisiblePages(saved).Count <= 1) return;
        SelectPageFromView(GeuttunDeckStore.CyclePage(saved, saved.ActivePageId, delta));
    }

    private static void AddMenuItem(ContextMenu menu, string name, Action click, bool enabled = true)
    {
        var item = new MenuItem { Header = name, IsEnabled = enabled };
        item.Click += (_, _) => click();
        menu.Items.Add(item);
    }

    private void ShowPageMenu()
    {
        if (!current() || Page is not { IsGroup: false } page || state == null || Window.GetWindow(this) is not { } owner) return;
        var count = GeuttunDeckStore.VisiblePages(state).Count;
        var menu = new ContextMenu { PlacementTarget = PageMenu, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        AddMenuItem(menu, "페이지 추가…", () => EditPageName(owner, null), count < GeuttunDeckStore.MaxPages);
        AddMenuItem(menu, "이름 변경…", () => EditPageName(owner, page));
        AddMenuItem(menu, "페이지 삭제…", () =>
        {
            if (current() && MessageBox.Show(owner, $"‘{page.Name}’ 페이지와 이 페이지의 키를 삭제할까요?", "페이지 삭제",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes)
                ChangeLayout(() => store.RemovePage(page.Id), "✓ 페이지를 삭제했습니다.");
        }, count > 1);
        AddPageBackgroundItems(menu, owner, page);
        menu.IsOpen = true;
    }

    private void EditPageName(Window owner, GeuttunDeckPage? page)
    {
        if (!current()) return;
        var title = page == null ? "페이지 추가" : "페이지 이름 변경";
        if (ShowEditorDialog(() => GeuttunDeckEditor.PageName(owner, title, page?.Name ?? "", name =>
        {
            if (!current()) throw new InvalidOperationException("창 또는 계정이 바뀌었습니다.");
            state = page == null ? store.AddPage(name) : store.RenamePage(page.Id, name);
        })))
        {
            moving = null;
            Display();
            Say("✓ 페이지를 저장했습니다.");
        }
    }

    private void EditSlot(int slot, string? initialAction = null, bool focusName = false, bool replaceExisting = false,
        bool focusSearch = false, string? searchText = null)
    {
        if (!IsLoaded || !current() || InWidgetSettings || editorDialogOpen || RegistrationInProgress || Page == null ||
            Window.GetWindow(this) == null || IsBackSlot(slot)) return;
        if ((initialAction != null || !IsInspectorSlot(slot)) && !FlushInspectorEdit()) return;
        var enteringEdit = !editing;
        if (enteringEdit) SetEditing(true);
        if (!editing || Page == null) return;
        moving = null;
        var changed = SetKeySelection([slot], slot, slot);
        if (!IsInspectorSlot(slot) || replaceExisting) BindInspector(slot, replaceExisting);
        RefreshInspector();
        if (changed && (!enteringEdit || Feedback.Text != SequenceCanceled)) AnnounceKeySelection();
        if (initialAction != null) inspector?.Form.SelectAction(initialAction);
        if (focusName && initialAction != "hotkey") FocusInspectorName();
        if (focusSearch) FocusInspectorSearch(searchText);
    }
}
