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
    private Move? dragging;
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
        ConfigureXLNavigation();
        ConfigureRegistration();
        Edit.Click += (_, _) => SetEditing(!editing);
        PageMenu.Click += (_, _) => ShowPageMenu();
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
            ResetKeySelection();
            HideConfirmation();
            UnloadXL();
        };
        base.PreviewKeyDown += (_, e) =>
        {
            if (e.Handled || editorDialogOpen || HandleLayoutHistoryKey(e)) return;
            if (e.Key == Key.ImeProcessed) return;
            if (e.Key == Key.Escape)
            {
                if (confirmation != null)
                {
                    if (!FinishBatchPrompt(accept: false)) CancelConfirmation();
                    e.Handled = true;
                    return;
                }
                if (IsXLDropDownOpen) return;
                if (!editing && CancelSequence(announce: true))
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
        if (!current() || editorDialogOpen || !value && !ResolveUnsavedDraft()) return;
        editing = value;
        moving = null;
        if (!value)
        {
            ResetKeySelection();
            CloseInspector();
        }
        FitInspector();
        LoadState();
        if (value && state != null) EditingHint();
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
            if (moving is { } source) Swap(source, slot);
            else if (editing && Keyboard.Modifiers == ModifierKeys.Control) ToggleKeySelection(slot);
            else if (editing && Keyboard.Modifiers == ModifierKeys.Shift) SelectKeyRectangle(selectionAnchor ?? slot, slot);
            else if (PressSourceAt(slot) is { } press) ActivateTap(press);
            else EditSlot(slot);
        };
        var menu = new ContextMenu();
        button.ContextMenu = menu;
        menu.Items.Add(new MenuItem { Header = "키 편집…" });
        menu.Opened += (_, _) =>
        {
            menu.Items.Clear();
            AddMenuItem(menu, SlotName(slot) + " 편집…", () => EditSlot(slot));
            AddRegistrationMenu(menu, slot);
            if (Page?.Keys.ContainsKey(slot) == true)
                AddMenuItem(menu, "자리 바꾸기", () => BeginMove(slot));
        };
        button.PreviewMouseLeftButtonDown += (_, e) => dragStart = Keyboard.Modifiers == ModifierKeys.None ? e.GetPosition(this) : null;
        button.PreviewMouseMove += (_, e) =>
        {
            if (!editing || !current() || RegistrationInProgress || Keyboard.Modifiers != ModifierKeys.None ||
                e.LeftButton != MouseButtonState.Pressed || dragStart is not Point p ||
                Page is not { } page || !page.Keys.TryGetValue(slot, out var key)) return;
            var here = e.GetPosition(this);
            if (Math.Abs(here.X - p.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(here.Y - p.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            dragStart = null;
            dragging = new(store.ActiveProfile(state!), page.Id, slot, key);
            try { DragDrop.DoDragDrop(button, new DataObject(DragFormat, "key"), DragDropEffects.Move); }
            finally { dragging = null; ClearDropHint(); }
            e.Handled = true;
        };
        BindSelectionCopy(button);
        WireRegistration(button, slot);
        return button;
    }

    private void BeginMove(int slot)
    {
        if (!current() || Page is not { } page || !page.Keys.TryGetValue(slot, out var key)) return;
        editing = true;
        moving = new(store.ActiveProfile(state!), page.Id, slot, key);
        Display();
        Say($"{SlotName(slot)}와 자리를 바꿀 키를 선택하세요. Esc를 누르면 취소합니다.");
    }

    private void Swap(Move source, int to)
    {
        bool SamePage() => IsLoaded && current() && state != null &&
            source.Profile == store.ActiveProfile(state) && source.PageId == Page?.Id;
        if (!SamePage() || RegistrationInProgress) return;
        moving = null;
        if (source.Slot == to) { Display(); EditingHint(); return; }
        if (Page!.Keys.GetValueOrDefault(source.Slot) != source.Key)
        {
            Display();
            Say("! 자리를 바꿀 키가 바뀌었습니다. 다시 선택해 주세요.", warning: true);
            return;
        }
        if (!ResolveUnsavedDraft()) { Display(); return; }
        if (!SamePage()) return;
        if (!Page!.Keys.TryGetValue(source.Slot, out var key))
        {
            Say("! 자리를 바꿀 키가 바뀌었습니다. 다시 선택해 주세요.", warning: true);
            return;
        }
        var target = Page.Keys.GetValueOrDefault(to);
        ApplyDeckChange(() => store.ApplySlotChanges(source.Profile, source.PageId,
            [new(source.Slot, key, target), new(to, target, key)], restoring: true), "✓ 키 자리를 바꿨습니다.");
    }

    private void LoadState()
    {
        if (!current()) return;
        WithFeedback(() =>
        {
            var latest = store.Read();
            var profile = store.ActiveProfile(latest);
            if (HasUnsavedDraft && !resolvingInspectorDraft && state is { } shown &&
                (store.ActiveProfile(shown) != profile || shown.ActivePageId != latest.ActivePageId) &&
                !ReturningToDraft(profile, latest.ActivePageId))
            {
                // Another view already moved the saved layout. Cancel keeps the draft while the selectors show where the file is now.
                ResolveInspectorDraft(latest);
                if (!current()) return;
                latest = store.Read();
            }
            state = latest;
            Display();
            if (editing) EditingHint();
            else Say(SequenceProgress ?? "");
        });
    }

    private void ChangeLayout(Func<GeuttunDeckState> change, string message, string? profile = null, string? page = null)
    {
        if (!current()) return;
        if (!ReturningToDraft(profile, page) && !ResolveUnsavedDraft())
        {
            Display(); // Restore a page or profile selector that requested the canceled change.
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
        ResetBatchPrompt();
        var page = Page;
        RefreshPressContext();
        ClearKeyResult();
        RefreshRegistration();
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
        PaintXLNavigation();
        var turn = state?.Pages.Count > 1;
        Previous.IsEnabled = Next.IsEnabled = turn;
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
            if (key?.Action == "none") name += " · 동작 미지정";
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
            button.ToolTip = name + (key?.Action == "reveal" ? " · 파일 위치 열기" : "") +
                (editing || key == null || key.Action == "none" ? " · 편집" : " · 실행 (F2로 편집)") + gestures;
            var help = "파일·폴더·링크 또는 단축키를 놓아 등록합니다. Ctrl+C로 키 복사, Ctrl+V로 붙여넣기, F2로 편집합니다." + gestures;
            AutomationProperties.SetHelpText(button, editing
                ? "Ctrl+클릭으로 개별 키, Shift+클릭 또는 Shift+방향키로 범위, Ctrl+A로 모든 키를 선택합니다. " + help
                : help);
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
                ChangeLayout(() => store.RemovePage(page.Id), "✓ 페이지를 삭제했습니다.");
        }, state.Pages.Count > 1);
        AddPageBackgroundItems(menu, owner, page);
        menu.IsOpen = true;
    }

    private void EditPageName(Window owner, GeuttunDeckPage? page)
    {
        if (!current() || page == null && !ResolveUnsavedDraft()) return;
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

    private void EditSlot(int slot, string? initialAction = null, bool focusName = false, bool replaceExisting = false)
    {
        if (!IsLoaded || !current() || editorDialogOpen || RegistrationInProgress || Window.GetWindow(this) is not { } owner) return;
        var location = CurrentSelectionPage();
        if ((!UsesInspector || initialAction != null || !IsInspectorSlot(slot)) && !ResolveUnsavedDraft()) return;
        if (editing && (location == null || location != CurrentSelectionPage())) return;
        if (editing && SetKeySelection([slot], slot, slot)) AnnounceKeySelection();
        if (UsesInspector)
        {
            moving = null;
            SelectInspectorSlot(slot, initialAction, focusName, replaceExisting);
            return;
        }
        if (Page is not { } page || state == null) return;
        var profile = store.ActiveProfile(state);
        var pageId = page.Id;
        var last = slot;
        moving = null;
        GeuttunDeckEditor.EditorSlot Step(int index, GeuttunDeckPage snapshot, bool manualRegistration)
        {
            var expected = snapshot.Keys.GetValueOrDefault(index);
            var replacing = replaceExisting && index == slot;
            return new(SlotName(index), replacing ? null : expected, key =>
            {
                if (!IsLoaded || !current()) throw new InvalidOperationException("창 또는 계정이 바뀌었습니다.");
                GeuttunDeckSlotChange[] changes = [new(index, expected, key)];
                state = store.ApplySlotChanges(profile, pageId, changes, label: GeuttunDeckEditor.LogicEditLabel(replacing ? null : expected, key));
                var savedKey = state.Pages.Single(p => p.Id == pageId).Keys.GetValueOrDefault(index);
                if (manualRegistration && expected != savedKey) store.ShowRegistrationUndo(state);
                expected = savedKey;
                last = index;
            }, index + 1 >= buttons.Count ? null : () =>
            {
                if (!IsLoaded || !current()) throw new InvalidOperationException("창 또는 계정이 바뀌었습니다.");
                var latest = store.Read();
                if (store.ActiveProfile(latest) != profile || latest.ActivePageId != pageId) throw new InvalidOperationException("프로필 또는 페이지가 바뀌었습니다.");
                state = latest;
                last = index + 1;
                return Step(index + 1, latest.Pages.Single(p => p.Id == pageId), false);
            });
        }
        PaintMultiInspector();
        PaintInspectorSelection();
        var saved = ShowEditorDialog(() => GeuttunDeckEditor.Edit(owner, Step(slot, page, initialAction != null), state.Pages, initialAction));
        if (!IsLoaded || !current()) return;
        if (editing && CurrentSelectionPage() == location && SetKeySelection([last], last, last)) PaintInspectorSelection();
        if (saved) { WithFeedback(() => { state = store.Read(); Display(); Say("✓ 키를 저장했습니다."); }); }
        buttons[last].Focus();
    }
}
