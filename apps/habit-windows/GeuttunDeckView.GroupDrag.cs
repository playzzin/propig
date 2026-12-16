using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;

namespace ProPig.Habits;

internal sealed partial class GeuttunDeckView
{
    public static readonly DependencyProperty KeyDragSourceProperty = DependencyProperty.RegisterAttached(
        "KeyDragSource", typeof(bool), typeof(GeuttunDeckView), new PropertyMetadata(false));
    public static bool GetKeyDragSource(DependencyObject element) => (bool)element.GetValue(KeyDragSourceProperty);

    private sealed record DragTarget(RegisterAt At, GeuttunDeckKey? Key, bool MakeGroup, bool Copy);
    private sealed record KeyDrag(Move Origin, Guid Token)
    {
        internal string? Group { get; set; }
        internal DragTarget? Drop { get; set; }
    }

    private sealed record KeyHover(string Page, int Slot, GeuttunDeckKey Target, long Started, CancellationTokenSource Cancel);
    internal static TimeSpan GroupHoverDelay { get; } = TimeSpan.FromMilliseconds(600);
    private KeyDrag? dragging;
    private KeyHover? keyHover;

    internal void DragKey(int slot, Func<IDataObject, DragDropEffects> drag)
    {
        if (!CanPlaceCatalogAction() || catalogDrag != null || !FlushInspectorEdit() ||
            state == null || Page is not { } page || !page.Keys.TryGetValue(slot, out var key)) return;
        var session = new KeyDrag(new(store.ActiveProfile(state), page.Id, slot, key), Guid.NewGuid());
        var data = new DataObject();
        data.SetData(DragFormat, new MemoryStream(session.Token.ToByteArray(), writable: false), autoConvert: false);
        dragging = session;
        RefreshDragSource();
        try
        {
            var effect = drag(data);
            if (session.Drop is { } drop && effect == (drop.Copy ? DragDropEffects.Copy : DragDropEffects.Move))
                _ = Dispatcher.InvokeAsync(() => ApplyKeyDrop(session, drop), DispatcherPriority.Background);
        }
        catch (Exception error) when (RegistrationError(error)) { RefreshAfterConflict(error); }
        finally
        {
            dragging = null;
            RefreshDragSource();
            CancelKeyHover();
            ClearDropHint();
        }
    }

    private void RefreshDragSource()
    {
        var origin = dragging?.Origin ?? copiedBinding?.Cut;
        var slot = origin != null && state != null && Page?.Id == origin.PageId &&
            store.SourceKeyMatches(state, origin.Profile, origin.PageId, origin.Slot, origin.Key) ? origin.Slot : -1;
        for (var i = 0; i < buttons.Count; i++)
            if (GetKeyDragSource(buttons[i]) != (i == slot))
            {
                buttons[i].SetValue(KeyDragSourceProperty, i == slot);
                buttons[i].CoerceValue(AutomationProperties.ItemStatusProperty);
            }
    }

    private bool CanDropKey(IDataObject data, int slot)
    {
        if (!editing || IsBackSlot(slot) || state == null || Page == null || dragging is not { } session ||
            !data.TryGetData<MemoryStream>(DragFormat, false, out var stream) || stream?.Length != 16 ||
            new Guid(stream.ToArray()) != session.Token ||
            !store.SourceKeyMatches(state, session.Origin.Profile, session.Origin.PageId, session.Origin.Slot, session.Origin.Key)) return false;
        return Page.Id == session.Origin.PageId && slot != session.Origin.Slot ||
            Page.Id == session.Group && session.Origin.Key.Action != "group";
    }

    private void ConsiderKeyHover(Button button, int slot)
    {
        if (dragging is not { } session || Page is not { IsGroup: false } page ||
            session.Origin.Key.Action == "group" || !page.Keys.TryGetValue(slot, out var key))
        {
            CancelKeyHover();
            return;
        }
        if (keyHover is { } existing && existing.Page == page.Id && existing.Slot == slot && existing.Target == key) return;
        CancelKeyHover();
        var hover = new KeyHover(page.Id, slot, key, KeyClock.GetTimestamp(), new());
        keyHover = hover;
        _ = WaitForKeyHover(session, hover, button);
    }

    private async Task WaitForKeyHover(KeyDrag session, KeyHover hover, Button button)
    {
        try { await Task.Delay(GroupHoverDelay, KeyClock, hover.Cancel.Token); }
        catch (OperationCanceledException) { return; }
        if (!ReferenceEquals(dragging, session) || !ReferenceEquals(keyHover, hover) || state == null ||
            Page?.Id != hover.Page || Page.Keys.GetValueOrDefault(hover.Slot) != hover.Target || !current() ||
            !store.SourceKeyMatches(state, session.Origin.Profile, session.Origin.PageId, session.Origin.Slot, session.Origin.Key))
        {
            if (ReferenceEquals(keyHover, hover)) CancelKeyHover();
            return;
        }
        if (hover.Target.Action == "group")
        {
            CancelKeyHover();
            if (OpenSelectedGroup(hover.Slot)) session.Group = Page!.Id;
        }
        else PaintDropHint(button, "group", "놓으면 키 폴더 만들기");
    }

    private bool ReadyToGroup(int slot) =>
        keyHover is { } hover && hover.Page == Page?.Id && hover.Slot == slot && hover.Target.Action != "group" &&
        Page?.Keys.GetValueOrDefault(slot) == hover.Target && KeyClock.GetElapsedTime(hover.Started) >= GroupHoverDelay;

    private void CancelKeyHover()
    {
        var hover = keyHover;
        keyHover = null;
        if (hover == null) return;
        hover.Cancel.Cancel();
        hover.Cancel.Dispose();
    }

    private void ApplyKeyDrop(KeyDrag session, DragTarget target)
    {
        if (!editing || !SameRegistration(target.At) || IsBackSlot(target.At.Slot) || state == null || Page == null) return;
        var from = session.Origin;
        if (!store.SourceKeyMatches(state, from.Profile, from.PageId, from.Slot, from.Key) ||
            Page.Keys.GetValueOrDefault(target.At.Slot) != target.Key) return;

        if (target.Copy)
        {
            if (target.Key == null && from.Key.Action != "group" &&
                OfferRegistration(target.At, [new(target.At.Slot, null, from.Key)], existingBinding: true, label: "키 복사"))
                FollowPlacedKey(target.At.Slot);
        }
        else if (Page.Id == session.Group)
        {
            WithFeedback(() =>
            {
                state = store.MoveIntoGroup(from.Profile, from.PageId, from.Slot, from.Key, target.At.Page, target.At.Slot, target.Key);
                SetKeySelection([target.At.Slot], target.At.Slot, target.At.Slot);
                Display();
                ShowLayoutNotice("키를 키 폴더로 옮겼어요");
            });
        }
        else if (target.MakeGroup) CreateGroup([from.Slot, target.At.Slot], target.At.Slot);
        else Swap(from, target.At.Slot);
    }
}
