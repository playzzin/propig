using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace ProPig.Habits;

internal sealed partial class GeuttunDeckView
{
    private CancellationTokenSource? pageHover;
    private Button? hoveringTab;
    private UniformGrid? pagePreview;

    private void EndPagePreview()
    {
        if (pagePreview!=null && hoveringTab!=null)
        {
            if (System.Windows.Automation.AutomationProperties.GetItemStatus(hoveringTab)=="선택됨")
                hoveringTab.SetResourceReference(BackgroundProperty,editing||appearance.Classic ? "GeuttunBrushChromeChoiceSelected":"DeckLauncherSelected");
            else hoveringTab.ClearValue(BackgroundProperty);
        }
        hoveringTab = null;
        pageHover?.Cancel();
        pageHover?.Dispose();
        pageHover = null;
        if (pagePreview != null) DeckBody.Children.Remove(pagePreview);
        pagePreview = null;
    }

    private void EnablePageDrop(Button tab, GeuttunDeckPage page)
    {
        tab.AllowDrop = true;
        tab.ToolTip=$"{page.Name} · 키를 끌어 놓으면 첫 빈칸으로 이동합니다. 잠시 머물면 위치를 직접 고를 수 있어요.";
        tab.DragOver += (_, e) => PageDrag(tab, page, null, e, false);
        tab.Drop += (_, e) => PageDrag(tab, page, null, e, true);
        tab.DragLeave += (_, _) =>
        {
            if (hoveringTab == tab && pagePreview == null) EndPagePreview();
        };
    }

    private void PageDrag(Button tab, GeuttunDeckPage page, int? slot, DragEventArgs e, bool drop)
    {
        e.Effects = DragDropEffects.None;
        e.Handled = true;
        if (dragging is not { } session || !current() || !CurrentDrag(e.Data) ||
            Page?.Id != session.Origin.PageId || !IsLoaded || !tab.IsLoaded) return;
        if (slot == null && hoveringTab != tab) EndPagePreview();
        if (page.Id == session.Origin.PageId) return;
        bool copy = e.KeyStates.HasFlag(DragDropKeyStates.ControlKey);
        if (copy ? session.Origin.Key.Action == "group" : session.Origin.Key.ButtonLocked) return;
        int index = slot ?? Enumerable.Range(0, buttons.Count)
            .FirstOrDefault(i => !page.IsReserved(i) && !page.Keys.ContainsKey(i), -1);
        if (slot == null && !drop && hoveringTab == null)
        {
            hoveringTab = tab;
            pageHover = new();
            CancelKeyHover();
            ClearDropHint();
            _ = PreviewDropPage(tab, page, session, pageHover.Token);
        }
        if (index < 0 || page.IsReserved(index) || page.Keys.ContainsKey(index)) return;
        e.Effects = e.AllowedEffects & (copy ? DragDropEffects.Copy : DragDropEffects.Move);
        if (drop && e.Effects != DragDropEffects.None) session.PageDrop = (page.Id, index, copy);
    }

    // A hover never writes the active page. Esc, leaving the app or a failed drop keeps the original layout.
    private async Task PreviewDropPage(Button tab, GeuttunDeckPage page, KeyDrag session, CancellationToken cancel)
    {
        try { await Task.Delay(TimeSpan.FromMilliseconds(370), KeyClock, cancel); }
        catch (OperationCanceledException) { return; }
        if (cancel.IsCancellationRequested || !ReferenceEquals(session, dragging) || !tab.IsLoaded ||
            !current() || !IsLoaded || Page?.Id != session.Origin.PageId) return;
        var grid = new UniformGrid { Rows = Keys.Rows, Columns = Keys.Columns, Background = KeyColor("#111923") };
        tab.Background=KeyColor("#087E81");
        for (int i = 0; i < buttons.Count; i++)
        {
            int slot = i;
            var key = page.Keys.GetValueOrDefault(i);
            bool free = key == null && !page.IsReserved(i);
            var cell = new Border
            {
                AllowDrop = true, Margin = new Thickness(2), CornerRadius = new CornerRadius(6),
                Background = KeyColor(free ? "#203844" : "#282D36"), BorderThickness = new Thickness(1),
                BorderBrush = KeyColor(free ? "#468A92" : "#3C4550"),
                Child = new TextBlock { Text = key?.Title ?? (free ? $"+  {slot+1}" : "사용 중"), TextAlignment = TextAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
                    Foreground = free ? Brushes.White : Brushes.Silver, IsHitTestVisible = false }
            };
            if (key?.Image is { } picture && GeuttunDeckArtwork.LoadKeyImage(picture) is { } art)
            {
                var visual=new DockPanel { IsHitTestVisible=false, Margin=new(4) };
                var text=cell.Child;
                cell.Child=null;
                DockPanel.SetDock(text,Dock.Bottom);
                visual.Children.Add(text);
                visual.Children.Add(new Image {Source=art.Poster,Stretch=Stretch.Uniform,MaxWidth=54,MaxHeight=54,Opacity=.64});
                cell.Child=visual;
            }
            cell.DragOver += (_, e) =>
            {
                PageDrag(tab, page, slot, e, false);
                if (free) cell.Background = KeyColor(e.Effects == DragDropEffects.None ? "#203844" : "#087E81");
            };
            cell.DragLeave += (_, _) => { if (free) cell.Background = KeyColor("#203844"); };
            cell.Drop += (_, e) => PageDrag(tab, page, slot, e, true);
            grid.Children.Add(cell);
        }
        DeckBody.Children.Add(pagePreview = grid);
    }

    private void ApplyPageDrop(KeyDrag session, (string Page, int Slot, bool Copy) to)
    {
        var from = session.Origin;
        if (!CanUseLayoutHistory() || InWidgetSettings || session.Editing != editing || session.Revision != revision ||
            Page?.Id != from.PageId || state == null || !store.SourceKeyMatches(state, from.Profile, from.PageId, from.Slot, from.Key)) return;
        WithFeedback(() => FinishOrganization(store.PlaceKeyInVacancy(from.Profile, from.PageId, from.Slot, from.Key,
            to.Page, to.Slot, to.Copy, switchPage: true), $"{to.Slot+1}번으로 " + (to.Copy ? "복사했어요" : "옮겼어요")));
    }
}
