using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace ProPig.Habits;

internal sealed partial class GeuttunDeckView
{
    private void ConfigureFinder()
    {
        FindKey.Click += (_, _) => OpenFinder();
        base.PreviewKeyDown += (_, e) =>
        {
            // A held Enter used to locate a key must never auto-repeat into an action.
            if (e.IsRepeat && e.Key == Key.Enter && e.OriginalSource is SlotButton)
            {
                e.Handled = true;
                return;
            }
            if (e.Handled || e.Key != Key.K || Keyboard.Modifiers != ModifierKeys.Control || IsXLDropDownOpen ||
                InWidgetSettings || editorDialogOpen || InputAncestor<TextBox>(e.OriginalSource as DependencyObject) != null ||
                InspectorOwnsInput(e.OriginalSource as DependencyObject)) return;
            e.Handled = true;
            if (!e.IsRepeat) OpenFinder();
        };
        FinderPopup.Closed += (_, _) => { if (!FinderPopup.IsOpen) FinderPopup.Child = null; };
        IsVisibleChanged += (_, _) => { if (!IsVisible) CloseFinder(); };
        Unloaded += (_, _) => CloseFinder();
    }

    private void CloseFinder()
    {
        if (FinderPopup.IsOpen) FinderPopup.IsOpen = false;
    }

    private bool CanLocate => IsLoaded && current() && !InWidgetSettings && !editorDialogOpen &&
        !RegistrationInProgress && !launching && !IsSequenceRunning && moving == null && Page != null;

    internal void QuickSearch(Action? dismiss = null)
    {
        if (FinderPopup.IsOpen) { CloseFinder(); dismiss?.Invoke(); return; }
        if (editing || !CanVisitShelf || !CanLocate) return;
        var shelf = VisibleShelf;
        if (shelf.HasValue) ReturnToKeys();
        OpenFinder(smart:true, cancel:() =>
        {
            if (shelf is bool images) VisitShelf(images);
            dismiss?.Invoke();
        });
    }

    private void OpenFinder(bool smart = false, Action? cancel = null)
    {
        if (!CanLocate || IsXLDropDownOpen || !FlushInspectorEdit() || state == null || Page == null) return;
        var from = Page.Id;
        var profile = store.ActiveProfile(state);
        var name = store.Profiles(state).First(p => p.Id == profile).Name;
        if (state.Pages.Any(p => p.Keys.Values.Any(k => k.Action == GeuttunDeckActions.LauncherGroup)))
            ReadLinkedChoices();
        var matches = DeckMatch.Index(state, MissingProfile, linkedChoices, linksLoaded, showPageName);
        DeckMatch.Annotate(matches,profile,name);
        var focus = Keyboard.FocusedElement as UIElement;
        var openedAt = revision;
        DeckFinder? finder = null;
        finder = new DeckFinder(matches, name, Accept, store.LinkedLauncher, () => CanLocate && openedAt == revision, smart:smart);
        var work = host?.MonitorWorkArea() ?? SystemParameters.WorkArea;
        finder.Width = Math.Min(work.Width, Math.Clamp(ActualWidth - 8, 336, 456));
        finder.MaxHeight = Math.Clamp(work.Height - 16, 195, 460);
        FinderPopup.Child = finder;
        FinderPopup.HorizontalOffset = (FindKey.ActualWidth - finder.Width) / 2;
        FinderPopup.IsOpen = true;

        void Accept(DeckMatch? match, bool edit)
        {
            if (!FinderPopup.IsOpen || !ReferenceEquals(FinderPopup.Child, finder)) return;
            CloseFinder();
            if (!CanLocate || openedAt != revision || state == null || Page?.Id != from || store.ActiveProfile(state) != profile) return;
            if (match == null)
            {
                if (focus?.Focus() != true) FindKey.Focus();
                cancel?.Invoke();
                return;
            }
            if (match.ShelfEntry != null) { FromFinder(match, false); return; }
            if (match.Launcher) { LauncherWorkspaceSession.Host?.RouteResult(match,edit,store.LinkedLauncher); return; }
            if (!match.Hidden && (match.ProfileId!=profile || match.Execute)) { FromFinder(match,edit); return; }
            if (match.Hidden)
            {
                if (ModelPitch.IsVisible) OpenGridPicker();
                else Say("현재 배열 밖에 있는 키예요. 본창에서 키 배열을 늘려 주세요.");
                return;
            }

            WithFeedback(() =>
            {
                state = store.Locate(profile, from, match);
                CloseInspector();
                ResetKeySelection();
                Display();
                Say("");
                if (match.Slot is not int index)
                {
                    var first = buttons.FirstOrDefault(b => b.IsVisible && b.Tag is int slot && Page?.Keys.ContainsKey(slot) == true);
                    if (first?.Focus() != true) FindKey.Focus();
                    return;
                }
                if (edit && match is { RepairRequested: true, Key: { } missing }) { _ = RepairPath(index, missing); return; }
                if (edit || editing) EditSlot(index, focusName: edit);
                var target = buttons[index];
                if (!edit) target.Focus();
                Dispatcher.InvokeAsync(() =>
                {
                    if (IsLoaded && current() && Page?.Id == match.PageId && target.IsVisible) target.BringIntoView();
                }, DispatcherPriority.Loaded);
            });
        }
    }
}
