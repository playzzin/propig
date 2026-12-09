using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Threading;

namespace ProPig.Habits;

internal sealed partial class GeuttunDeckView
{
    private const double InspectorMinWidth = 900;
    private sealed record InspectorSlot(string Profile, string PageId, int Index, GeuttunDeckKey? Expected,
        (string Id, string Name)[] Pages, GeuttunDeckEditor.KeyForm Form);

    public static readonly DependencyProperty InspectorSelectedProperty = DependencyProperty.RegisterAttached(
        "InspectorSelected", typeof(bool), typeof(GeuttunDeckView), new PropertyMetadata(false));
    public static bool GetInspectorSelected(DependencyObject element) => (bool)element.GetValue(InspectorSelectedProperty);
    public static void SetInspectorSelected(DependencyObject element, bool value) => element.SetValue(InspectorSelectedProperty, value);

    private InspectorSlot? inspector;
    private bool editorDialogOpen, resolvingInspectorDraft;
    private bool UsesInspector => editing && !editorDialogOpen && (ActualWidth >= InspectorMinWidth || HasUnsavedDraft);
    internal Func<GeuttunDeckEditor.DraftChoice>? InspectorDraftPrompt { get; init; }
    internal bool HasUnsavedDraft => inspector?.Form.HasDraft() == true;

    private void ConfigureInspector()
    {
        SizeChanged += (_, _) => RefreshInspector();
        InspectorHost.SizeChanged += (_, _) => FitInspectorScroll();
        ConfigureInspectorInput();
        ConfigureMultiInspector();
        InspectorUndo.Click += (_, _) => ApplyLayoutHistory(redo: false);
        InspectorRedo.Click += (_, _) => ApplyLayoutHistory(redo: true);
    }

    private bool OnInspectorPage(InspectorSlot selection, GeuttunDeckState? layout) =>
        layout != null && layout.ActivePageId == selection.PageId && store.ActiveProfile(layout) == selection.Profile;

    private bool IsInspectorSlot(int index) =>
        inspector is { } selected && selected.Index == index && OnInspectorPage(selected, state);

    private Button? SelectedInspectorKey() =>
        inspector is { } selected && OnInspectorPage(selected, state) ? buttons[selected.Index] : null;

    private void FocusInspectorDeck()
    {
        var key = selectionLead is { } lead ? buttons[lead] : SelectedInspectorKey();
        if (key?.Focus() != true) Focus();
    }

    private void FitInspector()
    {
        var visible = UsesInspector;
        var stack = visible && ActualWidth < 510;
        InspectorRow.Height = stack ? new GridLength(3, GridUnitType.Star) : new GridLength(0);
        Grid.SetRow(InspectorHost, stack ? 1 : 0);
        Grid.SetColumn(InspectorHost, stack ? 0 : 1);
        Grid.SetColumnSpan(InspectorHost, stack ? 2 : 1);
        InspectorHost.Width = stack ? double.NaN : 326;
        InspectorHost.Margin = stack ? new Thickness(0, 4, 0, 0) : new Thickness(8, 0, 0, 0);
        var visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        if (InspectorHost.Visibility == visibility) return;
        var restoreFocus = !visible && InspectorHost.IsKeyboardFocusWithin;
        InspectorHost.Visibility = visibility;
        PaintInspectorSelection();
        if (restoreFocus) FocusInspectorDeck();
    }

    private void FitInspectorScroll()
    {
        // At short heights the history and form footer scroll with the fields.
        var wholePanel = HasMultiSelection || InspectorHost.ActualHeight < 200;
        InspectorViewport.VerticalScrollBarVisibility = wholePanel ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
        if (inspector is { } selected)
            selected.Form.Scroll.VerticalScrollBarVisibility = wholePanel ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
    }

    private void PaintInspectorSelection()
    {
        var selected = UsesInspector ? SelectedInspectorKey() : null;
        foreach (var key in buttons) SetInspectorSelected(key, ReferenceEquals(key, selected));
        PaintKeySelection();
    }

    private bool ShowEditorDialog(Func<bool> show)
    {
        if (editorDialogOpen) return false;
        var runningProgress = SequenceProgress;
        editorDialogOpen = true;
        RefreshPressContext();
        FitInspector();
        try { return show(); }
        finally
        {
            editorDialogOpen = false;
            FitInspector();
            if (runningProgress != null && Feedback.Text == SequenceCanceled && XLVisible && current())
                Say(SequenceCanceled, warning: true);
        }
    }

    private void SelectInspectorSlot(int index, string? initialAction, bool focusName, bool replaceExisting)
    {
        if ((!IsInspectorSlot(index) || initialAction != null) && !BindInspector(index, initialAction, replaceExisting)) return;
        PaintMultiInspector();
        PaintInspectorSelection();
        if (focusName) FocusInspectorName();
    }

    private bool BindInspector(int index, string? initialAction = null, bool replaceExisting = false)
    {
        if (state is not { } snapshot || Page is not { } page ||
            Window.GetWindow(this) is not { } owner || index < 0 || index >= buttons.Count) return false;
        var profile = store.ActiveProfile(snapshot);
        var pageId = page.Id;
        var expected = page.Keys.GetValueOrDefault(index);
        var original = replaceExisting ? null : expected;
        var slot = new GeuttunDeckEditor.EditorSlot(SlotName(index), original, key =>
        {
            if (!IsLoaded || !current() || !editing) throw new InvalidOperationException("창 또는 계정이 바뀌었습니다.");
            state = store.ApplySlotChanges(profile, pageId, [new(index, expected, key)], label: GeuttunDeckEditor.LogicEditLabel(original, key));
        }, null);

        void Saved(bool advance)
        {
            if (advance && UsesInspector)
            {
                SetKeySelection([index + 1], index + 1, index + 1);
                BindInspector(index + 1);
            }
            Display();
            Say("✓ 키를 저장했습니다.");
            if (advance)
            {
                if (UsesInspector) FocusInspectorName();
                else EditSlot(index + 1, focusName: true);
            }
            else if (!InspectorHost.Focus()) FocusInspectorDeck();
        }

        var form = GeuttunDeckEditor.BuildForm(owner, slot, snapshot.Pages, initialAction,
            saved: () => Saved(false), advance: index + 1 < buttons.Count ? () => Saved(true) : null,
            cancel: RevertInspectorDraft, inspectorChip: (Style)FindResource("XlChip"));
        inspector = new(profile, pageId, index, expected, snapshot.Pages.Select(p => (p.Id, p.Name)).ToArray(), form);
        InspectorEmpty.Visibility = InspectorNotice.Visibility = Visibility.Collapsed;
        InspectorContent.Content = form.Content;
        FitInspectorScroll();
        return true;
    }

    private void FocusInspectorName()
    {
        if (inspector?.Form is not { } form) return;
        _ = Dispatcher.InvokeAsync(() =>
        {
            if (UsesInspector && ReferenceEquals(inspector?.Form, form)) form.FocusName();
        }, DispatcherPriority.Loaded);
    }

    private void CloseInspector()
    {
        inspector = null;
        InspectorContent.Content = null;
        InspectorEmpty.Visibility = Visibility.Visible;
        InspectorNotice.Visibility = Visibility.Collapsed;
    }

    private void RefreshInspector(bool discard = false)
    {
        if (HasMultiSelection)
        {
            if (inspector != null) CloseInspector();
        }
        else if (UsesInspector && !HasUnsavedDraft && selectionLead is { } lead && !IsInspectorSlot(lead))
        {
            BindInspector(lead);
        }
        else if (inspector is { } selected)
        {
            var samePage = OnInspectorPage(selected, state);
            var sameKey = samePage && Page!.Keys.GetValueOrDefault(selected.Index) == selected.Expected;
            if (!discard && selected.Form.HasDraft())
            {
                selected.Form.SetSaveAvailable(samePage);
                ShowInspectorNotice(samePage
                    ? sameKey ? "" : "현재 배치의 키가 바뀌었습니다. 초안을 확인한 뒤 되돌리거나 다른 키를 선택하세요."
                    : DraftLocationNotice(selected));
            }
            else if (state != null && (samePage || Page?.Keys.ContainsKey(selected.Index) == true))
            {
                if (discard || !sameKey || !selected.Pages.SequenceEqual(state.Pages.Select(p => (p.Id, p.Name))))
                {
                    if (selected.Form.Content.IsKeyboardFocusWithin) InspectorHost.Focus();
                    BindInspector(selected.Index);
                }
            }
            else
            {
                if (selected.Form.Content.IsKeyboardFocusWithin) FocusInspectorDeck();
                CloseInspector();
            }
        }
        PaintMultiInspector();
        FitInspector();
        FitInspectorScroll();
        PaintInspectorSelection();
    }

    private string DraftLocationNotice(InspectorSlot selected)
    {
        var profile = state?.Profiles?.FirstOrDefault(p => p.Id == selected.Profile);
        var pages = profile?.Pages ?? (state == null || store.ActiveProfile(state) != selected.Profile ? null : state.Pages);
        var page = pages?.FirstOrDefault(p => p.Id == selected.PageId);
        return page != null
            ? $"초안이 있는 ‘{profile?.Name ?? "기본 프로필"}’ 프로필의 ‘{page.Name}’ 페이지로 돌아가 저장하세요."
            : "초안이 있던 프로필 또는 페이지를 찾을 수 없습니다. 초안을 확인한 뒤 되돌릴 수 있습니다.";
    }

    private void ShowInspectorNotice(string text)
    {
        var changed = InspectorNotice.Text != text || InspectorNotice.Visibility != Visibility.Visible;
        InspectorNotice.Text = text;
        InspectorNotice.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (changed && text.Length > 0)
            UIElementAutomationPeer.FromElement(InspectorNotice)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private void RevertInspectorDraft()
    {
        if (!current()) return;
        WithFeedback(() =>
        {
            state = store.Read();
            RefreshInspector(discard: true);
            Display();
            FocusInspectorName();
        });
    }

    private bool ReturningToDraft(string? profile, string? page)
    {
        if (inspector is not { } selected || state == null || !selected.Form.HasDraft()) return false;
        var activeProfile = store.ActiveProfile(state);
        return (profile == selected.Profile && activeProfile != selected.Profile) ||
            ((profile ?? activeProfile) == selected.Profile && page == selected.PageId && !OnInspectorPage(selected, state));
    }

    internal bool ResolveUnsavedDraft()
    {
        if (!HasUnsavedDraft) return true;
        if (resolvingInspectorDraft || !current()) return false;
        GeuttunDeckState? latest = null;
        try { latest = store.Read(); }
        catch (Exception error) when (ExpectedError(error)) { Say("! " + ErrorText(error), warning: true, retry: true); }
        return ResolveInspectorDraft(latest);
    }

    private bool ResolveInspectorDraft(GeuttunDeckState? latest)
    {
        if (inspector is not { } selected || !selected.Form.HasDraft()) return true;
        if (resolvingInspectorDraft || !current()) return false;
        var canSave = OnInspectorPage(selected, state) && OnInspectorPage(selected, latest);
        resolvingInspectorDraft = true;
        try
        {
            var choice = InspectorDraftPrompt?.Invoke() ?? (Window.GetWindow(this) is { } owner
                ? GeuttunDeckEditor.ConfirmDraft(owner, SlotName(selected.Index), (Style)FindResource("XlChip"), canSave)
                : GeuttunDeckEditor.DraftChoice.Cancel);
            if (!current() || !ReferenceEquals(inspector, selected)) return false;
            switch (choice)
            {
                case GeuttunDeckEditor.DraftChoice.Save when canSave:
                    if (!selected.Form.SaveDraft())
                    {
                        FocusInspectorName();
                        return false;
                    }
                    Display();
                    Say("✓ 키를 저장했습니다.");
                    return true;
                case GeuttunDeckEditor.DraftChoice.Discard:
                    RefreshInspector(discard: true);
                    return true;
                default:
                    return false;
            }
        }
        finally { resolvingInspectorDraft = false; }
    }
}
