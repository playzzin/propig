using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace ProPig.Habits;

internal sealed partial class GeuttunDeckView
{
    private const double InspectorWidth = 326, InspectorGap = 8, ComfortableEditingWidth = 900;
    private const int MinimumKeyPitch = 36;
    private sealed record InspectorSlot(string Profile, string PageId, int Index, GeuttunDeckKey? Expected,
        (string Id, string Name)[] Pages, bool? GroupKeepOpen, GeuttunDeckEditor.KeyForm Form);
    private sealed record InspectorPlacement(Window Window, Rect Bounds, WidgetMonitorAnchor? Monitor);

    public static readonly DependencyProperty InspectorSelectedProperty = DependencyProperty.RegisterAttached(
        "InspectorSelected", typeof(bool), typeof(GeuttunDeckView), new PropertyMetadata(false));
    public static bool GetInspectorSelected(DependencyObject element) => (bool)element.GetValue(InspectorSelectedProperty);
    public static void SetInspectorSelected(DependencyObject element, bool value) => element.SetValue(InspectorSelectedProperty, value);

    private InspectorSlot? inspector;
    private InspectorPlacement? inspectorPlacement;
    private bool editorDialogOpen;
    private static bool advancedExpanded;
    internal (Rect Bounds, WidgetMonitorAnchor? Monitor)? InspectorHome =>
        inspectorPlacement is { } placement ? (placement.Bounds, placement.Monitor) : null;

    private void ConfigureInspector()
    {
        SizeChanged += (_, _) => FitInspector();
        KeyViewport.SizeChanged += (_, _) => FitKeyViewport();
        KeyViewport.PreviewMouseWheel += (_, e) =>
        {
            if (KeyViewport.ScrollableWidth <= 0 || Keyboard.Modifiers != ModifierKeys.None) return;
            KeyViewport.ScrollToHorizontalOffset(KeyViewport.HorizontalOffset - Math.Sign(e.Delta) * 2 * MinimumKeyPitch);
            e.Handled = true;
        };
        InspectorHost.SizeChanged += (_, _) =>
        {
            FitInspectorScroll();
            KeepEditorVisibleAfterResize();
        };
        ConfigureInspectorInput();
        ConfigureMultiInspector();
        InspectorUndo.Click += (_, _) => ApplyLayoutHistory(redo: false);
        InspectorRedo.Click += (_, _) => ApplyLayoutHistory(redo: true);
        InspectorClear.Click += (_, _) => ClearSelection();
        InspectorTransfer.Click += (_, _) =>
        {
            if (!CanSelectKeys || inspector is not { } active || !IsInspectorSlot(active.Index)) return;
            if (active.Expected == null) _ = RegisterFrom(active.Index, readClipboard);
            else CopyBinding(active.Index);
        };
    }

    private bool OnInspectorPage(InspectorSlot selection, GeuttunDeckState? layout) =>
        layout != null && layout.ActivePageId == selection.PageId && store.ActiveProfile(layout) == selection.Profile;

    private bool IsInspectorSlot(int index) =>
        inspector is { } selected && selected.Index == index && OnInspectorPage(selected, state);

    private Button? SelectedInspectorKey() =>
        inspector is { } selected && OnInspectorPage(selected, state) ? buttons[selected.Index] : null;

    private void FocusInspectorDeck()
    {
        if (InWidgetSettings)
        {
            if (widgetCards.FirstOrDefault(button => Equals(button.Tag, selectedWidget))?.Focus() != true) WidgetMode.Focus();
            return;
        }
        var key = selectionLead is { } lead ? buttons[lead] : SelectedInspectorKey();
        if (key?.Focus() != true) Focus();
    }

    private void ExpandForInspector()
    {
        if (inspectorPlacement != null ||
            Window.GetWindow(this) is not { WindowState: WindowState.Normal } owner || owner.RestoreBounds.IsEmpty) return;
        var original = owner.RestoreBounds;
        if (original.Width >= ComfortableEditingWidth) return;
        var widget = owner as ProPigWindow;
        var work = widget?.MonitorWorkArea() ?? SystemParameters.WorkArea;
        var width = Math.Min(original.Width + InspectorWidth + InspectorGap, Math.Min(work.Width, owner.MaxWidth));
        width = Math.Max(owner.MinWidth, width);
        var left = Math.Clamp(original.Left, work.Left, Math.Max(work.Left, work.Right - width));
        if (width == original.Width && left == original.Left) return;
        inspectorPlacement = new(owner, original, widget?.CaptureMonitorAnchor(original));
        owner.Left = left;
        owner.Width = width;
    }

    internal void RefreshInspectorPlacement()
    {
        inspectorPlacement = null;
        if (editing) ExpandForInspector();
    }

    private void RestoreInspectorPlacement()
    {
        if (inspectorPlacement is not { } placement) return;
        var owner = placement.Window;
        if (owner.IsVisible)
        {
            owner.Width = placement.Bounds.Width;
            owner.Height = placement.Bounds.Height;
            owner.Left = placement.Bounds.Left;
            owner.Top = placement.Bounds.Top;
        }
        inspectorPlacement = null;
    }

    private void FitInspector()
    {
        if (editing)
        {
            // Leave room for three columns, or two in very small windows.
            var minPanel = Math.Clamp(ActualWidth - 86, 100, 194);
            InspectorHost.Width = Math.Clamp(ActualWidth - 128, minPanel, InspectorWidth);
            // Preserve the key number and all four actions on the same row.
            var icons = InspectorHost.Width < 236 ? (DataTemplate)Resources["InspectorActionIcon"] : null;
            InspectorTransfer.ContentTemplate = InspectorClear.ContentTemplate = icons;
        }
        FitKeyViewport();
        // Use the fixed panel width so a scrollbar cannot flip the column count.
        if (editing) FirstFreePrimary.Columns = InspectorHost.Width < 258 ? 1 : 2;
        var visibility = editing ? Visibility.Visible : Visibility.Collapsed;
        if (InspectorHost.Visibility == visibility) return;
        var restoreFocus = !editing && InspectorHost.IsKeyboardFocusWithin;
        InspectorHost.Visibility = visibility;
        PaintInspectorSelection();
        if (restoreFocus) FocusInspectorDeck();
    }

    // Keep a usable key pitch when the inspector cannot expand to the side of the deck.
    private void FitKeyViewport()
    {
        var minimum = Keys.Columns * MinimumKeyPitch;
        bool scroll = editing && !InWidgetSettings && KeyViewport.ActualWidth < minimum;
        var width = scroll ? minimum : double.NaN;
        if (DeckBody.Width.Equals(width)) return;
        DeckBody.Width = width;
        KeyViewport.PanningMode = scroll ? PanningMode.HorizontalOnly : PanningMode.None;
        KeyViewport.HorizontalScrollBarVisibility = scroll ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
        if (scroll) RevealSelection();
        else KeyViewport.ScrollToLeftEnd();
    }

    private void RevealSelection()
    {
        if (KeyViewport.HorizontalScrollBarVisibility == ScrollBarVisibility.Auto)
            Dispatcher.InvokeAsync(() =>
            {
                if (editing && !InWidgetSettings && selectionLead is int slot && slot < buttons.Count)
                    buttons[slot].BringIntoView();
            }, DispatcherPriority.Loaded);
    }

    private DispatcherOperation? revealResizedField;

    private void KeepEditorVisibleAfterResize()
    {
        // The pinned save bar and the fields have separate viewports. Re-evaluate
        // them after reflow without changing the caret or interfering with scrolling.
        if (!InspectorViewport.IsKeyboardFocusWithin || revealResizedField is { Status: DispatcherOperationStatus.Pending })
            return;
        revealResizedField = Dispatcher.InvokeAsync(() =>
        {
            revealResizedField = null;
            if (!editing || InWidgetSettings || inspector == null || Keyboard.FocusedElement is not TextBox input ||
                !input.IsVisible || !inspector.Form.Scroll.IsAncestorOf(input)) return;
            var view = InspectorViewport.VerticalScrollBarVisibility == ScrollBarVisibility.Disabled
                ? inspector.Form.Scroll : InspectorViewport;
            if (view.ViewportHeight < input.ActualHeight || !view.IsAncestorOf(input)) return;
            var field = input.TransformToAncestor(view).TransformBounds(new Rect(input.RenderSize));
            double inset = Math.Min(5, (view.ViewportHeight - field.Height) / 2);
            if (field.Bottom > view.ViewportHeight - inset)
                view.ScrollToVerticalOffset(view.VerticalOffset + field.Bottom - view.ViewportHeight + inset);
            else if (field.Top < inset)
                view.ScrollToVerticalOffset(view.VerticalOffset + field.Top - inset);
        }, DispatcherPriority.Loaded);
    }

    private void FitInspectorScroll()
    {
        // The quick actions don't have the key form's inner scroll viewer.
        // Keep their last row reachable at every height, with the toolbar pinned.
        var wholePanel = inspector == null || InWidgetSettings || HasMultiSelection || InspectorHost.ActualHeight < 148;
        InspectorViewport.Style = wholePanel ? (Style)FindResource("HabitScrollViewer") : null;
        InspectorViewport.VerticalScrollBarVisibility = wholePanel ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
        if (inspector is { } selected)
            selected.Form.Scroll.VerticalScrollBarVisibility = wholePanel ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
    }

    private void PaintInspectorSelection()
    {
        var selected = editing ? SelectedInspectorKey() : null;
        foreach (var key in buttons) SetInspectorSelected(key, ReferenceEquals(key, selected));
        PaintKeySelection();
    }

    private bool ShowEditorDialog(Func<bool> show)
    {
        if (editorDialogOpen || !FlushInspectorEdit()) return false;
        var runningProgress = SequenceProgress;
        editorDialogOpen = true;
        RefreshPressContext();
        try { return show(); }
        finally
        {
            editorDialogOpen = false;
            if (runningProgress != null && Feedback.Text == SequenceCanceled && XLVisible && current())
                Say(SequenceCanceled, warning: true);
        }
    }

    private void BindInspector(int index, bool replaceExisting = false)
    {
        if (state is not { } snapshot || Page is not { } page || Window.GetWindow(this) is not { } owner) return;
        var profile = store.ActiveProfile(snapshot);
        var pageId = page.Id;
        var expected = page.Keys.GetValueOrDefault(index);
        var original = replaceExisting ? null : expected;
        var form = GeuttunDeckEditor.BuildForm(owner, SlotName(index), original, GeuttunDeckStore.VisiblePages(snapshot), (Style)FindResource("XlChip"),
            (key, group) =>
            {
                if (!IsLoaded || !current() || !editing || inspector is not { } selected || !IsInspectorSlot(index))
                    throw new InvalidOperationException("창 또는 계정이 바뀌었습니다.");
                var previous = selected.Expected;
                var before = state;
                var kind = replaceExisting ? GeuttunDeckBatchKind.Registration : GeuttunDeckBatchKind.Edit;
                try
                {
                    state = store.ApplySlotChanges(profile, pageId, [new(index, previous, key)], kind: kind,
                        label: GeuttunDeckEditor.LogicEditLabel(previous, key), editGroup: group);
                }
                catch (InvalidOperationException error)
                {
                    RefreshAfterConflict(error);
                    throw;
                }
                var saved = Page!.Keys.GetValueOrDefault(index);
                WebLogos?.Register(saved, previous);
                inspector = selected with { Expected = saved };
                Display();
                var removed = RemovedGroupsNotice(before, state);
                if (removed != null) ShowLayoutNotice(removed);
                else if (previous != saved && (replaceExisting || previous?.Action != saved?.Action))
                    ShowLayoutNotice(previous == null ? $"{SlotName(index)}를 등록했어요" : $"{SlotName(index)}를 바꿨어요");
                replaceExisting = false;
            },
            () => TryInspectorKey(index),
            index > (page.IsGroup ? 1 : 0) ? () => EditSlot(index - 1, focusName: true) : null,
            index + 1 < buttons.Count ? () => EditSlot(index + 1, focusName: true) : null,
            advancedExpanded, expanded => advancedExpanded = expanded, shortcut =>
                GeuttunDeckHotkey.MatchingKeys(state?.Pages ?? snapshot.Pages, pageId, index, shortcut),
            GroupOptions(profile, page, index, expected),
            widgetSettings == null ? null : id => SetWidgetMode(true, id), store.LinkedLauncher.GroupChoices, store.Profiles(snapshot));
        CloseInspector();
        inspector = new(profile, pageId, index, expected,
            GeuttunDeckStore.VisiblePages(snapshot).Select(p => (p.Id, p.Name)).ToArray(), GroupSettings(expected)?.KeepOpen, form);
        if (expected == null)
            form.SearchField.PreviewKeyDown += (_, e) => PasteAtVacancy(form, index, e);
        InspectorContent.Content = form.Content;
        FitInspectorScroll();
        InspectorViewport.ScrollToTop();
        RevealSelection();
    }

    private void FocusInspectorName()
    {
        if (inspector?.Form is not { } form) return;
        _ = Dispatcher.InvokeAsync(() =>
        {
            if (editing && ReferenceEquals(inspector?.Form, form)) form.FocusName();
        }, DispatcherPriority.Loaded);
    }

    private void FocusInspectorSearch(string? text)
    {
        if (inspector?.Form is not { } form) return;
        _ = Dispatcher.InvokeAsync(() =>
        {
            if (editing && ReferenceEquals(inspector?.Form, form)) form.FocusSearch(text);
        }, DispatcherPriority.Loaded);
    }

    internal bool FlushInspectorEdit() => inspector?.Form.Flush() != false;

    private void CloseInspector()
    {
        if (inspector is not { } selected) return;
        inspector = null;
        selected.Form.Stop();
        InspectorContent.Content = null;
    }

    private void RefreshInspector()
    {
        InspectorChip.Text = InWidgetSettings ? "위젯" : HasMultiSelection ? $"{selectedSlots.Count}개 선택" :
            selectionLead is int selected ? SlotName(selected) : "키 선택";
        if (InWidgetSettings)
        {
            RefreshWidgetTab();
            return;
        }
        RefreshFirstFree();
        if (editing && !HasMultiSelection && selectionLead is { } lead && state != null && Page is { } page)
        {
            var currentForm = inspector;
            if (currentForm == null || !IsInspectorSlot(lead) || page.Keys.GetValueOrDefault(lead) != currentForm.Expected ||
                currentForm.GroupKeepOpen != GroupSettings(currentForm.Expected)?.KeepOpen ||
                !currentForm.Pages.SequenceEqual(GeuttunDeckStore.VisiblePages(state).Select(p => (p.Id, p.Name))))
            {
                var panelHadFocus = currentForm?.Form.Content.IsKeyboardFocusWithin == true;
                CloseInspector();
                if (panelHadFocus) InspectorHost.Focus();
                BindInspector(lead);
            }
        }
        else CloseInspector();
        if (inspector is { } target)
        {
            var empty = target.Expected == null;
            InspectorTransfer.Content = empty ? "붙여넣기" : "복사";
            InspectorTransfer.Tag = empty ? "\uE77F" : "\uE8C8";
            var label = SlotName(target.Index) + (empty ? "에 붙여넣기" : " 복사");
            InspectorTransfer.ToolTip = label + (empty ? " (Ctrl+V)" : " (Ctrl+C)");
            AutomationProperties.SetName(InspectorTransfer, label);
            AutomationProperties.SetAcceleratorKey(InspectorTransfer, empty ? "Ctrl+V" : "Ctrl+C");
        }
        InspectorClear.Visibility = inspector?.Expected != null ? Visibility.Visible : Visibility.Collapsed;
        var clearTarget = inspector is { Expected: { } key } active ? $"{SlotName(active.Index)} · {key.Title} 비우기 (Delete)" : "";
        InspectorClear.ToolTip = clearTarget;
        AutomationProperties.SetHelpText(InspectorClear, clearTarget);
        PaintMultiInspector();
        FitInspector();
        FitInspectorScroll();
        PaintInspectorSelection();
    }
}
