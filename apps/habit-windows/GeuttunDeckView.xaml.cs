using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace ProPig.Habits;

internal sealed partial class GeuttunDeckView : UserControl
{
    private sealed record Move(string Profile, string PageId, int Slot, GeuttunDeckKey Key);
    private const string DragFormat = "ProPig.GeuttunDeck.Move";
    private readonly GeuttunDeckStore store;
    private readonly Func<bool> current;
    private readonly Action<string> openWidget;
    private readonly List<Button> buttons = [];
    private GeuttunDeckState? state;
    private GeuttunDeckPage? Page => state?.Pages.FirstOrDefault(page => page.Id == state.ActivePageId);
    private bool editing, refreshing, showLabels = true, showPageName = true;
    private double scale = 1;
    private Move? moving;
    private (int Slot, int Revision, Point Point)? dragStart;

    internal GeuttunDeckView(GeuttunDeckStore store, Func<bool> current, Action<string> openWidget, GeuttunDeckLauncher? launcher = null, Func<IDataObject?>? readClipboard = null, Action<IDataObject>? writeClipboard = null)
    {
        this.store = store;
        this.current = current;
        this.openWidget = openWidget;
        this.readClipboard = readClipboard ?? Clipboard.GetDataObject;
        this.writeClipboard = writeClipboard ?? (data => Clipboard.SetDataObject(data, copy: false));
        this.launcher = launcher ?? new GeuttunDeckLauncher();
        InitializeComponent();
        ConfigureOrganization();
        ConfigureFinder();
        ConfigureInspector();
        ConfigureWidgetTab();
        ConfigureXLNavigation();
        AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((_, e) =>
        {
            if (!e.Handled && !editing && IsLoaded && current() && !appearance.MuteClicks && e.OriginalSource is Button)
                ClickFeedback?.Invoke();
        }), handledEventsToo: true);
        ConfigureRegistration();
        Edit.Click += (_, _) => SetEditing(!editing);
        DeckTools.Click += (_, _) => host?.OpenDeckTools(DeckTools);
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
        ConfigureGridPicker();
        FitKeyGrid();
        Loaded += (_, _) =>
        {
            SystemParameters.StaticPropertyChanged += SystemColorsChanged;
            linksLoaded = false;
            QuickLauncherStore.GroupsChanged += LauncherGroupsChanged;
            GeuttunDeckStore.RoutingChanged += RoutingChanged;
            LoadXL();
            AttachHost();
            LoadState();
        };
        Unloaded += (_, _) =>
        {
            DetachHost();
            SystemParameters.StaticPropertyChanged -= SystemColorsChanged;
            QuickLauncherStore.GroupsChanged -= LauncherGroupsChanged;
            GeuttunDeckStore.RoutingChanged -= RoutingChanged;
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
    private string EmptyCaption(int slot) => editing && Page?.IsGroup == true ? " · 키를 끌어 놓거나 눌러서 추가"
        : slot == addSlot ? " · 빈 자리 · 키 추가" : " · 빈 자리";
    internal void OpenEditor() => SetEditing(true);
    internal Action? ClickFeedback { get; set; } = GeuttunDeckClickSound.Output;
    internal bool IsEditing => editing;

    internal void ApplyPresentation(DesktopWidgetPlacement placement)
    {
        appearance = placement.Window.Deck ?? new();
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
        pickingKeys = false;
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

    private void EditingHint() => Say("끌어서 이동 · Ctrl+끌기로 빈칸에 복사 · Shift+클릭으로 범위 선택 · Ctrl+A 전체 선택");

    private Button CreateSlot(int slot)
    {
        var button = new SlotButton { Tag = slot, Style = (Style)FindResource("XlSlot") };
        AutomationProperties.SetAutomationId(button, $"GeuttunDeckSlot{slot + 1}");
        LauncherSlotShortcuts.Attach(button, () => editing);
        button.GotKeyboardFocus += (_, _) =>
        {
            if (!editing && copiedBinding?.Cut is { } cut && Page is { } page &&
                !page.Keys.ContainsKey(slot) && !IsBackSlot(slot) && !IsSequenceRunning)
                Say($"Ctrl+V로 ‘{cut.Key.Title}’ 키를 {SlotName(slot)}로 이동 · Esc 취소");
        };
        WirePressLogic(button, slot);
        button.Click += (_, _) =>
        {
            if (CompleteSlotPress(slot) || !current() || RegistrationInProgress || Page == null || !FlushOtherTaps(slot)) return;
            if (IsBackSlot(slot)) LeaveCurrentGroup();
            else if (moving is { } source) Swap(source, slot);
            else if (editing && (Keyboard.Modifiers == ModifierKeys.Control || pickingKeys && Keyboard.Modifiers == ModifierKeys.None))
                ToggleKeySelection(slot);
            else if (editing && Keyboard.Modifiers == ModifierKeys.Shift) SelectKeyRectangle(selectionAnchor ?? slot, slot);
            else if (PressSourceAt(slot) is { } press) ActivateTap(press);
            else EditSlot(slot, focusSearch: Page.Keys.GetValueOrDefault(slot) == null);
        };
        Action? cutFromMenu = null;
        var menu = new ContextMenu();
        button.ContextMenu = menu;
        Action? clearFromMenu = null;
        menu.Closed += (_, _) => clearFromMenu = null;
        menu.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Delete || Keyboard.Modifiers != ModifierKeys.None || clearFromMenu is not { } clear) return;
            e.Handled = true;
            if (e.IsRepeat) return;
            menu.IsOpen = false;
            clear();
        };
        menu.Items.Add(new MenuItem { Header = "키 편집…" });
        menu.Opened += (_, _) =>
        {
            menu.Items.Clear();
            if (IsBackSlot(slot))
            {
                AddMenuItem(menu, BackCaption, () => LeaveCurrentGroup(), icon: "\uE72B");
                return;
            }
            var editItem = AddMenuItem(menu, SlotName(slot) + " 편집…", () => EditSlot(slot), icon: "\uE70F");
            editItem.InputGestureText = "F2";
            AutomationProperties.SetAutomationId(editItem, "GeuttunDeckEditSlot");
            if (CanGroupSelection) AddMenuItem(menu, "키 폴더로 만들기", CreateSelectionGroup, icon: "\uE8B7");
            if (editing && selectedSlots.Contains(slot) && HasMultiSelection)
            {
                AddMenuItem(menu, "선택한 키 복사", CopySelection, icon: "\uE8C8");
                AddMenuItem(menu, "선택한 키 페이지 이동…", () => ShowMoveKeys(button), icon: "\uE8AB");
                AddMenuItem(menu, "선택한 키 삭제", () => ClearSelection(), icon: "\uE74D");
            }
            if (editing && Page?.Keys.GetValueOrDefault(slot)?.Action == "group")
                AddMenuItem(menu, "키 폴더 열어 편집", () => OpenSelectedGroup(slot), icon: "\uE8B7");
            if (!editing && Page?.Keys.ContainsKey(slot) == true)
            {
                var opened = revision;
                cutFromMenu = () =>
                {
                    if (revision == opened) CutBinding(slot);
                    else Say("! 배치가 바뀌었습니다. 이동할 키를 다시 선택해 주세요.", warning: true);
                };
                AddMenuItem(menu, "키 이동 준비 (Ctrl+X)", cutFromMenu, icon: "\uE8C6");
            }
            AddRegistrationMenu(menu, slot);
            if (Page?.Keys.ContainsKey(slot) == true)
            {
                var openedAt = revision;
                clearFromMenu = () =>
                {
                    if (revision == openedAt) ClearSelection(slot);
                    else Say("! 배치가 바뀌었습니다. 비울 키를 다시 선택해 주세요.", warning: true);
                };
                AddMenuItem(menu, "비우기 (Delete)", clearFromMenu, icon: "\uE74D");
                AddMenuItem(menu, "자리 바꾸기", () => BeginMove(slot), icon: "\uE8AB");
            }
        };
        menu.Closed += (_, _) => cutFromMenu = null;
        menu.PreviewKeyDown += (_, e) =>
        {
            if ((e.Key == Key.ImeProcessed ? e.ImeProcessedKey : e.Key) != Key.X ||
                Keyboard.Modifiers != ModifierKeys.Control || cutFromMenu is not { } cut) return;
            e.Handled = true;
            if (e.IsRepeat) return;
            menu.IsOpen = false;
            cut();
        };
        WidgetFlyout.Attach(menu);
        button.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (editing && e.ClickCount == 2 && Keyboard.Modifiers == ModifierKeys.None && OpenSelectedGroup(slot))
            {
                dragStart = null;
                e.Handled = true;
                return;
            }
            dragStart = Keyboard.Modifiers is ModifierKeys.None or ModifierKeys.Control &&
                !IsBackSlot(slot) && Page?.Keys.ContainsKey(slot) == true ? (slot, revision, e.GetPosition(this)) : null;
        };
        button.LostMouseCapture += (_, _) => { if (dragStart?.Slot == slot) dragStart = null; };
        button.PreviewMouseMove += (_, e) =>
        {
            if (!button.IsMouseCaptured || e.LeftButton != MouseButtonState.Pressed ||
                dragStart is not { } start || start.Slot != slot || !LauncherSlotShortcuts.BeyondClick(start.Point, e.GetPosition(this))) return;
            dragStart = null;
            e.Handled = true;
            bool consumed = mousePress?.Consumed == true;
            // A drag owns this press, including its pending single / double and hold timers.
            if (mousePress != null) mousePress.Consumed = true;
            FinishContact(ref mousePress, activate: false);
            RemovePendingTap(slot);
            button.ReleaseMouseCapture();
            if (consumed || revision != start.Revision || Keyboard.Modifiers is not (ModifierKeys.None or ModifierKeys.Control)) return;
            DragKey(slot, data => DragDrop.DoDragDrop(button, data, DragDropEffects.Move | DragDropEffects.Copy));
        };
        BindSelectionCopy(button);
        WireRegistration(button, slot);
        return button;
    }

    private void BeginMove(int slot)
    {
        if (!current() || Page is not { } page || !page.Keys.TryGetValue(slot, out var key)) return;
        EditSlot(slot);
        if (!IsInspectorSlot(slot) || Page?.Id != page.Id || Page.Keys.GetValueOrDefault(slot) != key) return;
        moving = new(store.ActiveProfile(state!), page.Id, slot, key);
        Display();
        buttons[slot].Focus();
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
        {
            FollowPlacedKey(to);
            ShowLayoutNotice($"{SlotName(source.Slot)}와 {SlotName(to)}의 자리를 바꿨어요");
        }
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
        successTimer.Stop();
        if (!warning && !editing && message.StartsWith('✓')) successTimer.Start();
        if (message.Length == 0) message = RestingStatus();
        feedbackWarning = warning;
        Feedback.Text = message;
        FitStatusText();
        Feedback.ToolTip = message;
        Feedback.SetResourceReference(TextBlock.ForegroundProperty, warning ? "GeuttunBrushStatusAttention" : message.StartsWith("✓") ? "GeuttunBrushStatusApplied" : "HabitMuted");
        SyncFooter();
        Retry.Visibility = warning && retry ? Visibility.Visible : Visibility.Collapsed;
        if (announce && message.Length > 0)
            UIElementAutomationPeer.CreatePeerForElement(Feedback)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private bool linksLoaded;
    private Dictionary<string, LauncherGroupChoice> linkedChoices = [];
    private void ReadLinkedChoices()
    {
        try { linkedChoices = store.LinkedLauncher.GroupChoices().ToDictionary(c => c.Target); linksLoaded = true; }
        catch (Exception e) when (ExpectedError(e)) { linkedChoices.Clear(); linksLoaded = false; }
    }
    private string LinkedCaption(GeuttunDeckKey key, string fallback) => key.Action == "launcher-group"
        ? linkedChoices.GetValueOrDefault(key.Target)?.Face ?? "연결 끊김" : MissingProfile(key) ? "연결 끊김" : fallback;

    private bool MissingProfile(GeuttunDeckKey? key) => key?.Action == GeuttunDeckActions.Profile && state != null &&
        store.Profiles(state).All(profile => profile.Id != key.Target);

    private void RoutingChanged(string path, GeuttunDeckState routing, bool switched, bool automatic)
    {
        if (switched || !string.Equals(store.FilePath, path, StringComparison.OrdinalIgnoreCase) ||
            Dispatcher.HasShutdownStarted) return;
        Dispatcher.InvokeAsync(() =>
        {
            if (!IsLoaded || !current() || state == null || store.ActiveProfile(state) != store.ActiveProfile(routing)) return;
            state = state with { AutoProfilesPaused = routing.AutoProfilesPaused, AutoProfilesLocked = routing.AutoProfilesLocked };
            autoProfiles?.Refresh(state);
        });
    }

    private void LauncherGroupsChanged(string path)
    {
        if (!string.Equals(store.LinkedLauncher.FilePath, path, StringComparison.OrdinalIgnoreCase) ||
            Dispatcher.HasShutdownStarted) return;
        Dispatcher.InvokeAsync(() =>
        {
            if (!IsLoaded || !current()) return;
            linksLoaded = false;
            CloseFinder();
            if (Page?.Keys.Values.Any(k => k.Action == "launcher-group") == true) Display();
        });
    }

    private void SyncFooter()
    {
        var priority = feedbackWarning || moving != null || launching || RegistrationInProgress || SequenceProgress != null;
        Footer.Visibility = Feedback.Text.Length > 0 && (priority || LayoutNotice.Visibility != Visibility.Visible)
            ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Display()
    {
        CloseFinder();
        if (!linksLoaded && Page?.Keys.Values.Any(k => k.Action == "launcher-group") == true)
            ReadLinkedChoices();
        FitKeyGrid();
        ArrangeRunKeys();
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
        ScreenOnlyLegend.Visibility = editing && !InWidgetSettings && buttons.Count > GeuttunDeckGrid.Default.Capacity
            ? Visibility.Visible : Visibility.Collapsed;
        var turn = visible.Count > 1;
        Previous.IsEnabled = Next.IsEnabled = turn;
        Edit.Content = editing ? "편집 완료" : "키 편집";
        Edit.SetResourceReference(StyleProperty, editing ? "HabitPrimaryButton" : "XlAction");
        Edit.SetResourceReference(BackgroundProperty, editing ? "HabitMint" : "DeckLauncherSelected");
        AutomationProperties.SetName(Edit, (string)Edit.Content);
        Edit.IsEnabled = PageMenu.IsEnabled = page != null;
        PageMenu.Visibility = editing && page?.IsGroup != true ? Visibility.Visible : Visibility.Collapsed;
        for (var i = 0; i < buttons.Count; i++)
        {
            var key = page?.Keys.GetValueOrDefault(i);
            var button = buttons[i];
            button.IsEnabled = page != null;
            var back = IsBackSlot(i);
            var name = SlotName(i) + (back ? " · " + BackCaption : key == null ? EmptyCaption(i) : " · " + LinkedCaption(key, key.Title));
            if (key?.Action == "none") name += " · 동작 없음";
            if (editing && i >= GeuttunDeckGrid.Default.Capacity) name += " · 화면 전용 키";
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
            if (key?.Action == "launcher-group")
                warning = linkedChoices.GetValueOrDefault(key.Target)?.Details ?? "연결 끊김 · F2로 다른 그룹에 다시 연결";
            if (key?.Image is { } data && !GeuttunDeckArtwork.IsThumbnail(data))
                warning = warning == null ? GeuttunDeckArtwork.MissingArtworkHint : warning + " · " + GeuttunDeckArtwork.MissingArtworkHint;
            button.ToolTip = back ? BackCaption : name + (key?.Action == "reveal" ? " · 파일 위치 열기" : "") +
                (editing || key == null || key.Action == "none" || key.MissingTarget() != null ? " · 편집" : " · 실행 (F2로 편집)") + gestures +
                (warning == null ? "" : " · " + warning) +
                (key == null || key.Action == "none" ? "\n파일·폴더·링크 끌어놓기 · Ctrl+V 붙여넣기" : "") +
                (editing ? "" : "\n" + (key == null ? LauncherSlotShortcuts.VacancyHint :
                    LauncherSlotShortcuts.Hint + "\n" + LauncherSlotShortcuts.DragHint));
            var help = "우클릭 또는 F2로 키를 편집합니다. 파일·폴더·링크 또는 단축키를 놓아 등록하고 Ctrl+C로 복사, Ctrl+V로 붙여넣습니다." + gestures;
            AutomationProperties.SetHelpText(button, back ? "원래 페이지로 돌아갑니다." : editing
                ? "Ctrl+클릭으로 개별 키, Shift+클릭 또는 Shift+방향키로 범위, Ctrl+A로 모든 키를 선택합니다. " + help + " " + warning
                : (key == null ? LauncherSlotShortcuts.VacancyHint : LauncherSlotShortcuts.Hint) + ". " + help + " " + warning);
            button.SetResourceReference(BorderBrushProperty, moving?.Slot == i ? "GeuttunBrushChromeFocusRing" :
                "WidgetFlatEdge");
            var color = key == null || SystemParameters.HighContrast ? null : (SolidColorBrush)new BrushConverter().ConvertFromString(key.Color)!;
            if (color != null) button.Background = color;
            else button.SetResourceReference(BackgroundProperty, key == null ? "GeuttunBrushSurfaceSunken" : "GeuttunBrushSurfaceRaised");
            button.Content = XLFace(i, key, color);
        }
        RefreshDragSource();
        RefreshInspector();
        PaintSequenceProgress();
    }

    private void Step(int delta)
    {
        if (state is not { } saved || GeuttunDeckStore.VisiblePages(saved).Count <= 1) return;
        SelectPageFromView(GeuttunDeckStore.CyclePage(saved, saved.ActivePageId, delta));
    }

    private static MenuItem AddMenuItem(ContextMenu menu, string name, Action click, bool enabled = true, string? icon = null)
    {
        var item = new MenuItem { Header = name, IsEnabled = enabled, Icon = WidgetFlyout.Icon(icon) };
        item.Click += (_, _) => click();
        menu.Items.Add(item);
        return item;
    }

    private void ShowPageMenu()
    {
        if (!current() || Page is not { IsGroup: false } page || state == null || Window.GetWindow(this) is not { } owner) return;
        var count = GeuttunDeckStore.VisiblePages(state).Count;
        var menu = new ContextMenu { PlacementTarget = PageMenu, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        AddMenuItem(menu, "페이지 추가…", () => EditPageName(owner, null), count < GeuttunDeckStore.MaxPages, "\uE710");
        AddMenuItem(menu, "이름 변경…", () => EditPageName(owner, page), icon: "\uE70F");
        AddMenuItem(menu, "페이지 삭제…", () =>
        {
            if (current() && MessageBox.Show(owner, $"‘{page.Name}’ 페이지와 이 페이지의 키를 삭제할까요?", "페이지 삭제",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes)
                ChangeLayout(() => store.RemovePage(page.Id), "✓ 페이지를 삭제했습니다.");
        }, count > 1, "\uE74D");
        AddPageBackgroundItems(menu, owner, page);
        WidgetFlyout.Attach(menu);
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
        if ((uint)slot >= (uint)buttons.Count || !IsLoaded || !current() || InWidgetSettings || editorDialogOpen || RegistrationInProgress || Page == null ||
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
