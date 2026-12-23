using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace ProPig.Habits;

internal sealed partial class GeuttunShelfPanel
{
    private sealed record SortStart(Button Source, Point Start, object[] Items);
    private SortStart? sortSource;
    private Border? insertion;
    private bool sorting, after;

    private void BindCard(Border frame, object item, Button action, Button? check)
    {
        frame.Tag = item;
        if (selecting && check != null) marks[ShelfState.IdOf(item)] = (frame, check);
        // Use only the card face, never its copy, delete, or star controls.
        action.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (e.StylusDevice == null) StartSort(action, e.GetPosition(Scroller));
        };
    }

    private void ConfigureSort()
    {
        PreviewMouseMove += (_, e) =>
        {
            if (sortSource == null) return;
            if (e.LeftButton != MouseButtonState.Pressed) { CancelSort(); return; }
            var point = e.GetPosition(Scroller);
            if (!sorting)
            {
                if (!PastThreshold(point)) return;
                // Transfer capture before ButtonBase can turn the drag into a click.
                if (!CaptureMouse()) { CancelSort(); return; }
                if (Keyboard.Modifiers == ModifierKeys.Alt && !selecting && sortSource?.Source.Tag is ShelfPicture picture)
                {
                    e.Handled = true;
                    sortSource = null;
                    _ = DragImageOutside(picture);
                    return;
                }
            }
            TrackSort(point);
            if (sorting) e.Handled = true;
        };
        PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (sortSource == null) return;
            if (sorting) e.Handled = true;
            FinishSort(e.GetPosition(Scroller));
        };
        LostMouseCapture += (_, e) =>
        {
            if (ReferenceEquals(e.OriginalSource, this) && sorting) CancelSort();
        };
    }

    // Only an explicit Alt-drag can share a picture. No plaintext temp file or clipboard write.
    private async Task DragImageOutside(ShelfPicture picture)
    {
        var ticket = revision;
        copying = true;
        try
        {
            var prepared = await Task.Run(() => GeuttunShelfImages.ForPaste(store.ReadPicture(picture)));
            if (!Here || !Images || Modal || ticket != revision || !IsMouseCaptured ||
                Mouse.LeftButton != MouseButtonState.Pressed || !state.Pictures.Contains(picture)) return;
            ReleaseMouseCapture();
            var payload = GeuttunShelfImages.ClipboardImage(prepared.Bitmap, prepared.Png);
            var result = DragDrop.DoDragDrop(this, payload, DragDropEffects.Copy);
            if (Here && ticket == revision) Say(result == DragDropEffects.Copy ? "이미지를 전달했어요." : "복사를 취소했어요.");
        }
        catch (Exception error) when (Recoverable(error)) { if (Here) Say(Warning(error)); }
        finally { if (IsMouseCaptured) ReleaseMouseCapture(); copying = false; }
    }

    internal void StartSort(Button source, Point point)
    {
        if (!Here || Modal || pick != null || copying || importing || removing || organizing ||
            source.Tag is not (ShelfPicture or ShelfText)) return;
        var items = chosen.Contains(ShelfState.IdOf(source.Tag)) ? Selected : [source.Tag];
        sortSource = new(source, point, items);
    }

    private bool PastThreshold(Point point) => sortSource is { } drag &&
        (Math.Abs(point.X - drag.Start.X) >= SystemParameters.MinimumHorizontalDragDistance ||
         Math.Abs(point.Y - drag.Start.Y) >= SystemParameters.MinimumVerticalDragDistance);

    internal void TrackSort(Point point)
    {
        if (sortSource is not { } drag || !Here) return;
        if (!sorting)
        {
            if (!PastThreshold(point)) return;
            sorting = true;
            Cursor = Cursors.SizeAll;
            drag.Source.Opacity = .52;
        }
        ShowInsertion(null);
        if (Target(point, drag) is not { } hit)
        {
            Say("같은 영역의 항목 위에 놓으세요  ·  Esc로 취소");
            return;
        }
        ShowInsertion(hit);
        Say($"{drag.Items.Length}개 이동  ·  표시된 위치에 놓기  ·  Esc로 취소");
        if (point.Y < 26) Scroller.ScrollToVerticalOffset(Scroller.VerticalOffset - 16);
        else if (point.Y > Scroller.ActualHeight - 26) Scroller.ScrollToVerticalOffset(Scroller.VerticalOffset + 16);
    }

    private Border? Target(Point point, SortStart drag)
    {
        if (!new Rect(Scroller.RenderSize).Contains(point)) return null;
        Panel group = Images ? Gallery : ShelfState.Starred(drag.Source.Tag) ? Pinned : Recents;
        foreach (var card in group.Children.OfType<Border>())
        {
            var box = new Rect(card.TranslatePoint(new(), Scroller), card.RenderSize);
            box.Inflate(3, 3);
            if (!box.Contains(point)) continue;
            if (drag.Items.Any(x => x.Equals(card.Tag) || ShelfState.Starred(x) != ShelfState.Starred(card.Tag))) return null;
            // Dropping on a card takes that card's position, in either direction.
            var order = group.Children.OfType<Border>().Select(x => x.Tag).ToList();
            after = order.IndexOf(card.Tag) > order.IndexOf(drag.Source.Tag);
            return card;
        }
        return null;
    }

    private void ShowInsertion(Border? next)
    {
        if (insertion != null)
        {
            insertion.BorderThickness = new(1);
            insertion.SetResourceReference(Border.BorderBrushProperty, Marked(insertion.Tag) ? "HabitMint" : "DeckLauncherEdge");
        }
        insertion = next;
        if (next == null) return;
        next.SetResourceReference(Border.BorderBrushProperty, "HabitMint");
        next.BorderThickness = next.Parent == Recents || next.Parent is WrapPanel panel && panel.ItemWidth * 2 > panel.ActualWidth
            ? new Thickness(1, after ? 1 : 4, 1, after ? 4 : 1)
            : new Thickness(after ? 1 : 4, 1, after ? 4 : 1, 1);
    }

    private void CancelSort()
    {
        var drag = sortSource;
        sortSource = null;
        if (!sorting) return;
        sorting = false;
        ShowInsertion(null);
        if (drag != null) drag.Source.Opacity = 1;
        Cursor = null;
        if (IsMouseCaptured) ReleaseMouseCapture();
        Guide();
    }

    internal void FinishSort(Point point)
    {
        var drag = sortSource;
        var hit = sorting && drag != null ? Target(point, drag) : null;
        var placeAfter = after;
        CancelSort();
        if (hit != null && drag != null && Here && !Modal) _ = SaveOrder(drag.Items, hit.Tag, placeAfter);
    }

    private async Task SaveOrder(object[] items, object target, bool placeAfter)
    {
        if (organizing || removing) return;
        organizing = true;
        try
        {
            await Arrange(s => s.MoveCards(items, target, placeAfter), target is ShelfPicture, "순서", "순서를 저장했어요.");
        }
        finally { organizing = false; if (Here) SyncSelectionTools(); }
    }
}
