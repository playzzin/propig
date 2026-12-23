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
        WidgetFlyout.UseImmediateMenus(this);
        ConfigureShelves();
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
        PageMenu.Click += (_, _) => ManagePages();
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
        ReadAgain.Click += (_, _) => LoadState();
        ConfigureGridPicker();
        ConfigureWelcome();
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
            if (QuickAdd != null) QuickAdd.IsOpen = false;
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
            if (e.Handled || ShelfOpen || editorDialogOpen || HandleLayoutHistoryKey(e)) return;
            if (e.Key == Key.ImeProcessed) return;
            if (HandleWelcomeKey(e)) return;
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
                if (!e.IsRepeat && Keyboard.Modifiers == ModifierKeys.Shift && Page?.Keys.GetValueOrDefault(slot) is { } key &&
                    ProgramTransfer.CanBeButton(key)) QuickEditSlot(slot);
                else if (!e.IsRepeat) EditSlot(slot, focusName: true);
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
        if (value && ShelfOpen) ReturnToKeys();
        if (!current() || editorDialogOpen || editing == value || !value && !FlushInspectorEdit()) return;
        var interrupted = CancelSequence();
        editing = value;
        FitShelfTabs();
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

    private const string EditingHelp = "끌어서 이동 · Ctrl+끌기로 빈칸에 복사 · Shift+클릭으로 범위 선택 · Ctrl+A 전체 선택";
    private void EditingHint() => Say(EditingHelp);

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
            else if (!editing && !Page.Keys.ContainsKey(slot)) ShowQuickAdd(slot);
            else EditSlot(slot, focusSearch: Page.Keys.GetValueOrDefault(slot) == null);
        };
        Action? cutFromMenu = null;
        var menu = new ContextMenu();
        button.ContextMenu = menu;
        Action? clearFromMenu = null;
        int menuRevision = -1;
        menu.Closed += (_, _) => clearFromMenu = null;
        menu.PreviewKeyDown += (_, e) =>
        {
            var key = e.Key == Key.ImeProcessed ? e.ImeProcessedKey : e.Key;
            if (Keyboard.Modifiers == ModifierKeys.Control && key is Key.C or Key.V && !IsBackSlot(slot))
            {
                e.Handled = true;
                if (e.IsRepeat) return;
                menu.IsOpen = false;
                if (menuRevision != revision || !current()) return;
                if (key == Key.V) _ = RegisterFrom(slot, readClipboard);
                else if (UsesCheckedKeys && selectedSlots.Contains(slot)) CopySelection();
                else CopyBinding(slot);
                return;
            }
            if (e.Key != Key.Delete || Keyboard.Modifiers != ModifierKeys.None || clearFromMenu is not { } clear) return;
            e.Handled = true;
            if (e.IsRepeat) return;
            menu.IsOpen = false;
            clear();
        };
        menu.Items.Add(new MenuItem { Header = "키 편집…" });
        menu.Opened += (_, _) =>
        {
            menuRevision = revision;
            menu.Items.Clear();
            if (IsBackSlot(slot))
            {
                AddMenuItem(menu, BackCaption, () => LeaveCurrentGroup(), icon: "\uE72B");
                return;
            }
            var editItem = AddMenuItem(menu, SlotName(slot) + " 편집…", () => EditSlot(slot), icon: "\uE70F");
            editItem.InputGestureText = "F2";
            AutomationProperties.SetAutomationId(editItem, "GeuttunDeckEditSlot");
            if (Page is { IsGroup:false } currentPage && !currentPage.IsReserved(slot) && !currentPage.Keys.ContainsKey(slot))
            {
                var workspace = AddMenuItem(menu,"작업 환경 연결…",() =>
                {
                    if (menuRevision==revision) PickWorkspace(slot);
                },icon:"\uE7F4");
                AutomationProperties.SetAutomationId(workspace,"DeckWorkspaceLink");
            }
            if (Page?.Keys.GetValueOrDefault(slot) is { } protectedKey)
            {
                var toggle=AddMenuItem(menu,protectedKey.ButtonLocked ? "버튼 잠금 해제" : "버튼 잠금",
                    () => { if (menuRevision==revision) ToggleKeyLock(slot,protectedKey); }, icon:protectedKey.ButtonLocked ? "\uE785" : "\uE72E");
                AutomationProperties.SetAutomationId(toggle,"DeckButtonLock");
                toggle.ToolTip="실행은 유지하고 이동·삭제·덮어쓰기를 막습니다.";
                if (protectedKey.ButtonLocked)
                {
                    editItem.IsEnabled=false;
                    AddMenuItem(menu,"복사",() => CopyBinding(slot),icon:"\uE8C8");
                    return;
                }
                bool batch = editing && selectedSlots.Contains(slot) && HasMultiSelection;
                var style = AddMenuItem(menu, batch ? "선택한 키 꾸미기…" : "버튼 꾸미기…",
                    () => { if (menuRevision == revision) StyleButtons(slot, batch); }, icon: "\uE790");
                AutomationProperties.SetAutomationId(style, "DeckStyle");
            }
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
            if (!editing && Page?.Keys.GetValueOrDefault(slot) is { Action: GeuttunDeckActions.Shelf } shelfKey)
            {
                var ticket = RegistrationAt(slot, GeuttunDeckBatchKind.Edit);
                var relink = AddMenuItem(menu, "보관함 다시 연결…",
                    () => LinkShelf(ticket, shelfKey.Icon == "grid", existing: shelfKey), icon: "\uE71B");
                relink.ToolTip = "이름과 모양은 그대로 두고 이미지나 고정 문구를 다시 선택합니다.";
                AutomationProperties.SetAutomationId(relink, "DeckRelinkShelf");
            }
            if (Page?.Keys.GetValueOrDefault(slot) is { } key && ProgramTransfer.CanBeButton(key))
            {
                var ticket = RegistrationAt(slot, GeuttunDeckBatchKind.Registration);
                var quick = AddMenuItem(menu, "빠른 편집…", () =>
                {
                    if (SameRegistration(ticket)) QuickEditSlot(slot);
                }, icon: "\uE8C1");
                quick.InputGestureText = "Shift+F2";
                AutomationProperties.SetAutomationId(quick, "DeckQuickEditShortcut");
                var send = AddMenuItem(menu, "그뚠런처에 추가", () => _ = SendToLauncher(ticket, key), icon: "\uE8FD");
                AutomationProperties.SetAutomationId(send, "DeckAddToLauncher");
                send.ToolTip = "런처에 독립된 사본을 만듭니다. 이 키는 그대로 유지합니다.";
                var link = AddMenuItem(menu, "런처와 연결", () => _ = SendToLauncher(ticket, key, connect: true), icon: "\uE71B");
                link.ToolTip = "같은 바로가기를 찾아 연결하거나 새로 추가합니다. 그림은 유지하고 실행할 항목은 런처에서 관리합니다.";
                AutomationProperties.SetAutomationId(link, "DeckLinkToLauncher");
            }
            else if (Page?.Keys.GetValueOrDefault(slot) is { Action: GeuttunDeckActions.LauncherGroup } linked)
            {
                var ticket = RegistrationAt(slot, GeuttunDeckBatchKind.Edit);
                if (linkedChoices.GetValueOrDefault(linked.Target) is { Count:1, Symbol:null })
                {
                    var shared = AddMenuItem(menu,"연결된 버튼 편집…",() => RevealLauncherButton(ticket,linked,true), icon:"\uE70F");
                    shared.ToolTip = "런처와 이 버튼에 연결된 키의 실행 대상 및 이름을 함께 변경합니다.";
                    AutomationProperties.SetAutomationId(shared,"DeckEditSharedButton");
                    var detach = AddMenuItem(menu,"독립 버튼으로 전환",() => DetachLauncherButton(ticket,linked), icon:"\uE8C8");
                    detach.ToolTip = "현재 실행 대상과 그림을 유지하고 이 키만 연결 해제합니다. Ctrl+Z로 되돌릴 수 있습니다.";
                    AutomationProperties.SetAutomationId(detach,"DeckDetachShortcut");
                }
                var reveal = AddMenuItem(menu, "런처에서 보기", () => RevealLauncherButton(ticket, linked), icon: "\uE8A7");
                reveal.ToolTip = "실행하지 않고 연결된 런처 버튼으로 이동합니다.";
                AutomationProperties.SetAutomationId(reveal, "DeckShowLauncherLink");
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
                dragStart is not { } start || start.Slot != slot || !LauncherSlotShortcuts.BeyondClick(start.Point, e.GetPosition(this),
                    // A press of the Skydive key with the mouse still in motion is not a drag yet.
                    mousePress?.Source.SkydiveAtDown != null ? 12 : 5)) return;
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

    internal static string ErrorText(Exception error) => error switch
    {
        WidgetSettingsBusyException or BackupRequiredException => error.Message,
        JsonException => "다시 읽거나 자동 백업을 확인해 주세요.",
        IOException io when (io.HResult & 0xffff) is 32 or 33 =>
            "다른 프로그램이 설정 파일을 사용 중이에요.",
        IOException io when (io.HResult & 0xffff) is 39 or 112 =>
            "저장 공간이 부족해요. 여유 공간을 확보한 후 다시 시도해 주세요.",
        UnauthorizedAccessException or System.Security.SecurityException =>
            "설정 파일을 사용 중이거나 접근 권한이 없어요. 파일을 닫고 권한을 확인해 주세요.",
        IOException or TimeoutException =>
            "파일을 읽거나 저장할 수 없습니다. 경로와 쓰기 권한을 확인해 주세요.",
        _ => error.Message
    };

    private void WithFeedback(Action action)
    {
        try { action(); }
        catch (WidgetSettingsBusyException busy)
        {
            moving = null;
            if (state == null) Display();
            Say("! " + busy.Message, warning: true, retry: true);
        }
        catch (Exception e) when (ExpectedError(e))
        {
            moving = null;
            try { state = store.Read(); Display(); }
            catch (Exception readError) when (ExpectedError(readError)) { state = null; Display(); }
            Say("! " + ErrorText(e), warning: true, retry: true);
        }
    }

    private bool feedbackWarning;
    private string? feedbackBrush;

    private void Say(string message, bool warning = false, bool retry = false, bool announce = true)
    {
        if (warning && announce) (Window.GetWindow(this) as ProPigWindow)?.ReactToEdit(true);
        successTimer.Stop();
        if (!warning && !editing && message.StartsWith('✓')) successTimer.Start();
        if (message.Length == 0) message = RestingStatus();
        feedbackWarning = warning;
        Feedback.Text = message;
        FitStatusText();
        Feedback.ToolTip = message;
        var brush = warning ? "GeuttunBrushStatusAttention" : message.StartsWith('✓') ? "GeuttunBrushStatusApplied" : "HabitMuted";
        if (brush != feedbackBrush) Feedback.SetResourceReference(TextBlock.ForegroundProperty, feedbackBrush = brush);
        SyncFooter();
        Retry.Visibility = warning && retry ? Visibility.Visible : Visibility.Collapsed;
        if (state == null && (retry || recovering))
        {
            // A painted overlay alone leaves the page selector in Tab order.
            bool transferFocus = DeckSurface.IsKeyboardFocusWithin;
            ReadProblem.Visibility = Visibility.Visible;
            DeckSurface.IsEnabled = false;
            DeckSurface.Visibility = Visibility.Collapsed;
            RecoveryPortrait.Source ??= QuickLauncherCompanion.Portrait(QuickLauncherSkins.DefaultMascot);
            RecoveryMessage.Text = message.TrimStart('!', ' ');
            RecoveryPortrait.Visibility = ActualHeight >= 245 ? Visibility.Visible : Visibility.Collapsed;
            Footer.Visibility = Visibility.Collapsed;
            if (transferFocus && !recovering) ReadAgain.Focus();
        }
        else if (state != null && ReadProblem.Visibility == Visibility.Visible)
        {
            bool transferFocus = ReadProblem.IsKeyboardFocusWithin;
            DeckSurface.IsEnabled = true;
            DeckSurface.Visibility = Visibility.Visible;
            ReadProblem.Visibility = Visibility.Collapsed;
            if (transferFocus) Edit.Focus();
        }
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

    private int refreshLinksQueued;
    private void LauncherGroupsChanged(string path)
    {
        if (!string.Equals(store.LinkedLauncher.FilePath, path, StringComparison.OrdinalIgnoreCase) ||
            Dispatcher.HasShutdownStarted || Interlocked.Exchange(ref refreshLinksQueued,1) != 0) return;
        Dispatcher.InvokeAsync(() =>
        {
            Interlocked.Exchange(ref refreshLinksQueued,0);
            if (!IsLoaded || !current()) return;
            linksLoaded = false;
            CloseFinder();
            if (Page?.Keys.Values.Any(k => k.Action == "launcher-group") == true) Display();
        });
    }

    private double inlineStatusWidth;

    private void FitActionStatus()
    {
        // Keep warnings, pending moves and multi-line progress at full width. The narrow
        // layout keeps the original two rows so it never obscures the last key or Retry.
        bool both = LayoutNotice.Visibility == Visibility.Visible && Footer.Visibility == Visibility.Visible;
        bool inline = inlineStatusWidth > 0 && !both && !feedbackWarning && moving == null &&
            !RegistrationInProgress && SequenceProgress == null;
        Grid.SetColumn(ActionStatus, inline ? 1 : 0);
        Grid.SetColumnSpan(ActionStatus, inline ? 1 : 3);
        Grid.SetRow(ActionStatus, inline ? 0 : 2);
        ActionStatus.Width = inline ? inlineStatusWidth : double.NaN;
        ActionStatus.HorizontalAlignment = inline ? HorizontalAlignment.Right : HorizontalAlignment.Stretch;
        if (Feedback.ToolTip is EditingHelp)
            Feedback.Text = inline || ActualWidth < 560 ? "끌어서 이동 · Ctrl+끌기로 복사" : EditingHelp;
        LayoutNotice.Margin = new Thickness(3, inline ? 0 : 3, 3, 0);
        Footer.Margin = new Thickness(3, inline ? 0 : 4, 3, 0);
    }

    private void SyncFooter()
    {
        var priority = feedbackWarning || moving != null || launching || skydivePress != null || RegistrationInProgress || SequenceProgress != null;
        Footer.Visibility = Feedback.Text.Length > 0 && (priority || LayoutNotice.Visibility != Visibility.Visible)
            ? Visibility.Visible : Visibility.Collapsed;
        FitActionStatus();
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
            SyncSelector(Pages, visible.Select((item, index) =>
                (item.Id, showPageName ? item.Name : $"{index + 1} / {visible.Count}")), parentPage, profile: false);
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
        PreparePageBackground();
        wideKeys = UseWideKeys();
        int hint = editing ? FirstFreeSlot() : -1;
        for (var i = 0; i < buttons.Count; i++)
        {
            var key = page?.Keys.GetValueOrDefault(i);
            var button = (SlotButton)buttons[i];
            bool reserved = page?.IsReserved(i) == true;
            button.IsEnabled = page != null && !reserved;
            var stamp = CurrentFace(i, key, hint);
            if (stamp != null && stamp == button.Painted) continue;
            var previousFace = button.Painted;
            var rename = OnlyTitleChanged(previousFace, stamp);
            button.Painted = null;
            var back = IsBackSlot(i);
            var name = SlotName(i) + (back ? " · " + BackCaption : reserved ? " · 이전 버전 키 보관 중" :
                key == null ? EmptyCaption(i) : " · " + LinkedCaption(key, key.Title));
            if (key?.Action == "none") name += " · 동작 없음";
            if (key?.ButtonLocked == true) name += " · 잠김";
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
            var tip = back ? BackCaption : name + (key?.Action == "reveal" ? " · 파일 위치 열기" : "") +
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
            ToolTipService.SetShowOnDisabled(button, reserved);
            if (reserved)
            {
                const string hintText = "이전 버전의 동작을 보관 중입니다. 새 키는 다른 빈칸에 추가하세요.";
                tip = hintText;
                AutomationProperties.SetHelpText(button, hintText);
            }
            else if (!back)
            {
                if (key == null || key.Action == "none")
                    tip = CompactPasteHint(tip, name.Length, " · Ctrl+V 붙여넣기\n", "\n");
                var description = CompactPasteHint(AutomationProperties.GetHelpText(button), 0,
                    "놓아 등록하고 Ctrl+C로 복사, Ctrl+V로 붙여넣습니다.", "놓아 등록합니다.");
                if (key == null)
                {
                    tip = tip.Replace(" · 편집", " · 눌러서 추가", StringComparison.Ordinal);
                    description = "눌러서 새 키를 추가합니다. " + description;
                }
                AutomationProperties.SetHelpText(button, description);
            }
            if (button.ToolTip is ToolTip existing) existing.Content = tip;
            else button.ToolTip = new ToolTip { Content = tip, Style = (Style)FindResource("DeckKeyHint") };
            if (rename)
            {
                if (button.Caption != null) button.Caption.Text = FaceTitle(key!);
                liveFaces.GetValueOrDefault(i)?.RefreshAutomation();
                button.Painted = stamp;
                continue;
            }
            var color = key == null || SystemParameters.HighContrast ? null : KeyColor(key.Color);
            if (color != null) button.Background = color;
            else button.SetResourceReference(BackgroundProperty, key == null ? "GeuttunBrushSurfaceSunken" : "GeuttunBrushSurfaceRaised");
            if (!TryUpdateStill(button, previousFace, stamp))
                button.Content = XLFace(i, key, color);
            button.Painted = stamp;
        }
        UpdateXLLiveActivity();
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

    private void ManagePages(bool addPage = false)
    {
        if (!current() || editorDialogOpen || RegistrationInProgress || InWidgetSettings || !FlushInspectorEdit() ||
            Page is not { IsGroup: false } page || state == null ||
            Window.GetWindow(this) is not { } owner) return;
        GeuttunDeckStore.PageEdit expected;
        try { expected = store.BeginPageEdit(state); }
        catch (Exception error) when (ExpectedError(error)) { Say("! " + ErrorText(error), warning: true, retry: true); return; }
        var count = GeuttunDeckStore.VisiblePages(state).Count;
        if (addPage)
        {
            if (count < GeuttunDeckStore.MaxPages) EditPageName(owner, null, expected);
            return;
        }
        var menu = new ContextMenu { PlacementTarget = PageMenu, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        AddMenuItem(menu, "한눈에 보기 · 순서 변경", () => BrowseLayouts(false), icon:"\uE8A9");
        AddMenuItem(menu, "페이지 추가…", () => EditPageName(owner, null, expected), count < GeuttunDeckStore.MaxPages, "\uE710");
        AddMenuItem(menu, "이름 변경…", () => EditPageName(owner, page, expected), icon: "\uE70F");
        AddMenuItem(menu, "페이지 삭제…", () =>
        {
            if (current() && MessageBox.Show(owner, $"‘{page.Name}’ 페이지와 이 페이지의 키를 삭제할까요?", "페이지 삭제",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes)
                ChangeLayout(() => store.RemovePage(page.Id, expected), "✓ 페이지를 삭제했습니다. Ctrl+Z로 되돌릴 수 있어요.");
        }, count > 1, "\uE74D");
        AddPageBackgroundItems(menu, owner, page);
        WidgetFlyout.Attach(menu);
        menu.IsOpen = true;
    }

    private void EditPageName(Window owner, GeuttunDeckPage? page, GeuttunDeckStore.PageEdit expected)
    {
        if (!current()) return;
        var title = page == null ? "페이지 추가" : "페이지 이름 변경";
        if (ShowEditorDialog(() => GeuttunDeckEditor.PageName(owner, title, page?.Name ?? "", name =>
        {
            if (!current()) throw new InvalidOperationException("창 또는 계정이 바뀌었습니다.");
            state = page == null ? store.AddPage(name, expected) : store.RenamePage(page.Id, name, expected);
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
