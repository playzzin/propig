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

    private sealed record DragTarget(RegisterAt At, GeuttunDeckKey? Key, bool MakeGroup, bool Copy, bool? After);
    private sealed record KeyDrag(Move Origin, Guid Token, int Revision, bool Editing)
    {
        internal string? Group { get; set; }
        internal DragTarget? Drop { get; set; }
        internal (string Page, int Slot, bool Copy)? PageDrop { get; set; }
    }

    private sealed record KeyHover(string Page, int Slot, GeuttunDeckKey Target, long Started, CancellationTokenSource Cancel);
    internal static TimeSpan GroupHoverDelay { get; } = TimeSpan.FromMilliseconds(600);
    private KeyDrag? dragging;
    private KeyHover? keyHover;

    internal void DragKey(int slot, Func<IDataObject, DragDropEffects> drag)
    {
        if (!CanUseLayoutHistory() || InWidgetSettings || IsSequenceRunning || catalogDrag != null || !FlushInspectorEdit() ||
            state == null || Page is not { } page || !page.Keys.TryGetValue(slot, out var key)) return;
        var session = new KeyDrag(new(store.ActiveProfile(state), page.Id, slot, key), Guid.NewGuid(), revision, editing);
        var data = new DataObject();
        data.SetData(DragFormat, new MemoryStream(session.Token.ToByteArray(), writable: false), autoConvert: false);
        using var toLauncher = ProgramTransfer.CanBeButton(key) ? new ProgramDrag<LauncherItem>(data, store.LinkedLauncher) : null;
        dragging = session;
        RefreshDragSource();
        try
        {
            var effect = drag(data);
            if (toLauncher?.Requested == true)
            {
                if (effect == DragDropEffects.Copy && session.Drop == null && current() && IsLoaded &&
                    session.Revision == revision && store.SourceKeyMatches(store.Read(), session.Origin.Profile, page.Id, slot, key))
                    toLauncher.Complete(ProgramTransfer.AsButton(key));
                return;
            }
            if (session.PageDrop is { } cross && effect == (cross.Copy ? DragDropEffects.Copy : DragDropEffects.Move))
                _ = Dispatcher.InvokeAsync(() => ApplyPageDrop(session, cross), DispatcherPriority.Background);
            else if (session.Drop is { } drop && effect == (drop.Copy ? DragDropEffects.Copy : DragDropEffects.Move))
                _ = Dispatcher.InvokeAsync(() => ApplyKeyDrop(session, drop), DispatcherPriority.Background);
        }
        catch (Exception error) when (RegistrationError(error)) { RefreshAfterConflict(error); }
        finally
        {
            dragging = null;
            EndPagePreview();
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
        if (IsBackSlot(slot) || !CurrentDrag(data) || dragging is not { } session || Page == null) return false;
        return Page.Id == session.Origin.PageId && slot != session.Origin.Slot ||
            Page.Id == session.Group && session.Origin.Key.Action != "group";
    }

    private bool CurrentDrag(IDataObject data)
    {
        if (InWidgetSettings || state == null || Page == null || dragging is not { } session || session.PageDrop != null ||
            session.Editing != editing || !editing && revision != session.Revision || session.Drop != null ||
            !data.TryGetData<MemoryStream>(DragFormat, false, out var stream) || stream?.Length != 16 ||
            new Guid(stream.ToArray()) != session.Token ||
            !store.SourceKeyMatches(state, session.Origin.Profile, session.Origin.PageId, session.Origin.Slot, session.Origin.Key)) return false;
        return true;
    }

    private bool? InsertionEdge(Button button, int slot, DragEventArgs e)
    {
        if (editing || e.Effects != DragDropEffects.Move || Page?.Keys.ContainsKey(slot) != true) return null;
        var point = e.GetPosition(button);
        return LauncherSlotShortcuts.InsertAfter(Keys.Columns == 1
            ? point.Y / Math.Max(1, button.ActualHeight)
            : point.X / Math.Max(1, button.ActualWidth));
    }

    private void PreviewRunDrop(Button button, int slot, DragEventArgs e)
    {
        var target = Page!.Keys.GetValueOrDefault(slot);
        var after = InsertionEdge(button, slot, e);
        var hint = after switch
        {
            false => "앞에 삽입",
            true => "뒤에 삽입",
            _ when target == null => $"{slot + 1}번 이동",
            _ when Page.IsGroup || dragging!.Origin.Key.Action == "group" => "자리 바꾸기",
            _ when target.Action == "group" => "폴더에 추가",
            _ => "키 폴더 만들기"
        };
        PaintDropHint(button, target == null ? "add" : "arrange", hint, hint);
        if (after is bool trailing)
        {
            var line = (Keys.Columns == 1, trailing) switch
            {
                (true, true) => new Thickness(0, 0, 0, 4),
                (true, false) => new Thickness(0, 4, 0, 0),
                (false, true) => new Thickness(0, 0, 4, 0),
                _ => new Thickness(4, 0, 0, 0)
            };
            if (GetInsertionLine(button) != line) button.SetValue(InsertionLineProperty, line);
        }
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
        if (editing != session.Editing || InWidgetSettings || !CanUseLayoutHistory() || !SameRegistration(target.At) ||
            IsBackSlot(target.At.Slot) || state == null || Page == null) return;
        var from = session.Origin;
        if (!store.SourceKeyMatches(state, from.Profile, from.PageId, from.Slot, from.Key) ||
            Page.Keys.GetValueOrDefault(target.At.Slot) != target.Key) return;

        if (!editing) ApplyRunDrop(from, target);
        else if (target.Copy)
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

    private void ApplyRunDrop(Move from, DragTarget target)
    {
        var at = target.At;
        int slot = at.Slot;
        string message;
        try
        {
            if (target.Key == null)
            {
                state = store.PlaceKeyInVacancy(from.Profile, from.PageId, from.Slot, from.Key, at.Page, slot, target.Copy);
                message = $"{SlotName(slot)}로 {(target.Copy ? "복사했어요" : "옮겼어요")}";
            }
            else if (target.After.HasValue || Page!.IsGroup || from.Key.Action == "group")
            {
                (state, slot) = store.ArrangeRunKeys(at.Profile, at.Page, from.Slot, at.Slot, target.After, at.Keys);
                if (slot == from.Slot) { Say("이미 같은 순서예요."); return; }
                message = target.After.HasValue ? "키 순서를 바꿨어요" : "키 자리를 바꿨어요";
            }
            else if (target.Key.Action == "group")
            {
                state = store.AppendKeyToFolder(at.Profile, at.Page, from.Slot, from.Key, slot, target.Key);
                message = "키 폴더에 추가했어요";
            }
            else
            {
                state = store.CreateGroup(at.Profile, at.Page,
                    new Dictionary<int, GeuttunDeckKey?> { [from.Slot] = from.Key, [slot] = target.Key }, slot);
                message = "키 폴더를 만들었어요";
            }
            Display();
            FollowPlacedKey(slot);
            Say("", announce: false);
            ShowLayoutNotice(message);
        }
        catch (Exception error) when (RegistrationError(error)) { RefreshAfterConflict(error); }
    }
}
