using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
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
    private bool inspectorComposing;
    private bool UsesInspector => editing && ActualWidth >= InspectorMinWidth;
    internal Func<GeuttunDeckEditor.DraftChoice>? InspectorDraftPrompt { get; init; }

    private void ConfigureInspector()
    {
        SizeChanged += (_, _) => FitInspector();
        DeckBody.PreviewKeyDown += (_, e) =>
        {
            if (!UsesInspector || moving != null || RegistrationInProgress || Keyboard.Modifiers != ModifierKeys.None ||
                e.OriginalSource is not Button { Tag: int slot } key || !buttons.Contains(key)) return;

            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                SelectInspectorSlot(slot, focusName: true);
                return;
            }
            var columns = Keys.Columns;
            var destination = e.Key switch
            {
                Key.Left when slot % columns > 0 => slot - 1,
                Key.Right when slot % columns < columns - 1 && slot + 1 < buttons.Count => slot + 1,
                Key.Up when slot >= columns => slot - columns,
                Key.Down when slot + columns < buttons.Count => slot + columns,
                _ => slot
            };
            if (destination != slot && SelectInspectorSlot(destination)) buttons[destination].Focus();
            if (e.Key is Key.Left or Key.Right or Key.Up or Key.Down) e.Handled = true;
        };

        InspectorHost.AddHandler(TextCompositionManager.PreviewTextInputStartEvent,
            new TextCompositionEventHandler((_, _) => inspectorComposing = true), true);
        InspectorHost.AddHandler(TextCompositionManager.PreviewTextInputUpdateEvent,
            new TextCompositionEventHandler((_, _) => inspectorComposing = true), true);
        InspectorHost.AddHandler(TextCompositionManager.TextInputEvent,
            new TextCompositionEventHandler((_, _) => inspectorComposing = false), true);
        InspectorHost.LostKeyboardFocus += (_, _) => inspectorComposing = false;
        InspectorHost.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape || inspectorComposing || Keyboard.Modifiers != ModifierKeys.None || SelectedInspectorKey() is not { } key)
                return;
            e.Handled = key.Focus();
        };

        // The navigation handler in ConfigureXL runs after this one. Page keys inside the form belong to its scroll area.
        PreviewKeyDown += (_, e) =>
        {
            if (!InspectorHost.IsKeyboardFocusWithin || e.Key is not (Key.PageUp or Key.PageDown)) return;
            if (!inspectorComposing && Keyboard.Modifiers == ModifierKeys.None)
            {
                if (Keyboard.FocusedElement is ComboBox) return;
                if (inspector?.Form.Scroll is { } scroll)
                {
                    if (e.Key == Key.PageUp) scroll.PageUp(); else scroll.PageDown();
                }
            }
            e.Handled = true;
        };
    }

    private bool OnInspectorPage(InspectorSlot selection) =>
        state != null && Page?.Id == selection.PageId && store.ActiveProfile(state) == selection.Profile;

    private Button? SelectedInspectorKey() =>
        inspector is { } selected && OnInspectorPage(selected) ? buttons[selected.Index] : null;

    private void FitInspector()
    {
        var visibility = UsesInspector ? Visibility.Visible : Visibility.Collapsed;
        if (InspectorHost.Visibility == visibility) return;
        var restoreFocus = !UsesInspector && InspectorHost.IsKeyboardFocusWithin;
        InspectorHost.Visibility = visibility;
        PaintInspectorSelection();
        if (restoreFocus) (SelectedInspectorKey() ?? Edit).Focus();
    }

    private void PaintInspectorSelection()
    {
        var selected = UsesInspector ? SelectedInspectorKey() : null;
        foreach (var key in buttons) SetInspectorSelected(key, ReferenceEquals(key, selected));
    }

    private bool SelectInspectorSlot(int index, string? initialAction = null, bool focusName = false)
    {
        if (!IsLoaded || !current() || RegistrationInProgress || Page == null) return false;
        if (inspector is not { } selected || selected.Index != index || !OnInspectorPage(selected) || initialAction != null)
        {
            if (!ResolveInspectorDraft() || !BindInspector(index, initialAction)) return false;
            PaintInspectorSelection();
        }
        if (focusName) FocusInspectorName();
        return true;
    }

    private bool BindInspector(int index, string? initialAction = null)
    {
        if (state is not { } snapshot || Page is not { } page ||
            Window.GetWindow(this) is not { } owner || index < 0 || index >= buttons.Count) return false;
        var profile = store.ActiveProfile(snapshot);
        var pageId = page.Id;
        var expected = page.Keys.GetValueOrDefault(index);
        var slot = new GeuttunDeckEditor.EditorSlot(SlotName(index), expected, key =>
        {
            if (!IsLoaded || !current() || !editing) throw new InvalidOperationException("창 또는 계정이 바뀌었습니다.");
            state = store.ApplySlotChanges(profile, pageId, [new(index, expected, key)]);
        }, null);

        void Saved(bool advance)
        {
            if (advance) BindInspector(index + 1);
            Display();
            Say("✓ 키를 저장했습니다.");
            FocusInspectorName();
        }

        var form = GeuttunDeckEditor.BuildForm(owner, slot, snapshot.Pages, initialAction,
            saved: () => Saved(false), advance: index + 1 < buttons.Count ? () => Saved(true) : null,
            cancel: RevertInspectorDraft, inspectorChip: (Style)FindResource("XlChip"));
        inspector = new(profile, pageId, index, expected, snapshot.Pages.Select(p => (p.Id, p.Name)).ToArray(), form);
        InspectorEmpty.Visibility = InspectorNotice.Visibility = Visibility.Collapsed;
        InspectorContent.Content = form.Content;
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
        PaintInspectorSelection();
    }

    private void RefreshInspector(bool discard = false)
    {
        FitInspector();
        if (inspector is not { } selected) return;
        var samePage = OnInspectorPage(selected);
        var sameKey = samePage && Page!.Keys.GetValueOrDefault(selected.Index) == selected.Expected;
        if (!discard && selected.Form.HasDraft())
        {
            // A refresh from another window can arrive after it changes the active profile, page or key.
            InspectorNotice.Visibility = sameKey ? Visibility.Collapsed : Visibility.Visible;
            PaintInspectorSelection();
            return;
        }

        if (state != null && (samePage || Page?.Keys.ContainsKey(selected.Index) == true))
        {
            if (discard || !sameKey || !selected.Pages.SequenceEqual(state.Pages.Select(p => (p.Id, p.Name))))
            {
                var hadFocus = InspectorHost.IsKeyboardFocusWithin;
                BindInspector(selected.Index);
                if (hadFocus) FocusInspectorName();
            }
        }
        else CloseInspector();
        PaintInspectorSelection();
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

    private bool ResolveInspectorDraft()
    {
        if (inspector is not { } selected || !selected.Form.HasDraft()) return true;
        var choice = InspectorDraftPrompt?.Invoke() ?? (Window.GetWindow(this) is { } owner
            ? GeuttunDeckEditor.ConfirmDraft(owner, SlotName(selected.Index), (Style)FindResource("XlChip"))
            : GeuttunDeckEditor.DraftChoice.Cancel);
        if (!current()) return false;

        switch (choice)
        {
            case GeuttunDeckEditor.DraftChoice.Save:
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
}
