using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace ProPig.Habits;

internal sealed partial class QuickLauncherView
{
    private const string GroupFormat = "ProPig.QuickLauncher.Group.v1";
    private sealed record GroupDrag(string Source, At Position, string Token)
    {
        internal DragDropEffects Accepted { get; set; }
        internal string? Destination { get; set; }
        internal bool? InsertAfter { get; set; }
        internal int? EmptySlot { get; set; }
    }

    private GroupDrag? drag;
    private FrameworkElement? highlighted;
    private string? highlightedAction;
    private Border? insertionGuide;
    private Viewbox? dropPosition;

    private string? CardUnder(DependencyObject source)
    {
        for (var node = source; node != null && node != this;)
        {
            if (node is GroupCard { Tag: string id }) return id;
            node = node is Visual or Visual3D ? VisualTreeHelper.GetParent(node) :
                node is FrameworkContentElement content ? content.Parent : LogicalTreeHelper.GetParent(node);
        }
        return null;
    }


    private void Capture(At at, string? groupId, Func<IDataObject?> getData, bool? insertAfter = null, int? emptySlot = null, bool directSlot = false)
    {
        if (busy || !Valid(at)) return;
        try
        {
            if (getData() is not { } data || data.GetDataPresent(GroupFormat, false) ||
                !GeuttunDeckDropData.Advertised(data))
            {
                Say("이 PC의 파일·폴더 또는 웹 주소를 선택하세요.", true);
                return;
            }
            GeuttunDeckDropData.Entry[] items;
            try { items = GeuttunDeckDropData.Capture(data); }
            catch (ArgumentException) { Say("등록할 항목을 확인해 주세요. 파일 경로나 웹 주소를 한 줄에 하나씩 입력할 수 있습니다.", true); return; }
            _ = Register(at, groupId, items, insertAfter, emptySlot: emptySlot, directSlot: directSlot);
        }
        catch (Exception error) when (Expected(error)) { Say(error.Message, true); }
    }

    private void WireDrop(FrameworkElement target, string? groupId, GroupCard? dockSlot = null, bool? fixedEdge = null, QuickLauncherArrangement.Cell? cell = null, int? emptySlot = null, At? observed = null)
    {
        target.AllowDrop = true;
        bool firstVacancy = ReferenceEquals(target,dockMascot) || ReferenceEquals(target,profileName);
        bool StaleCell() => GroupNamePending ||
            target is GroupCard { IsDock: false } && (!target.IsVisible || !managerRoot.IsAncestorOf(target)) ||
            firstVacancy && (dockFolded || !ReferenceEquals(target, CharacterButton)) ||
            observed is {} before && (!Valid(before) || dockFolded || dockList?.IsAncestorOf(target)!=true);
        bool? Edge(DragEventArgs e)
        {
            if (dockSlot == null || fixedEdge.HasValue) return fixedEdge;
            if (cell != null) return cell.Edge(e.GetPosition(dockSlot));
            var y = e.GetPosition(dockSlot).Y;
            return y < DockEdge ? false : y >= dockSlot.ActualHeight - DockEdge ? true : null;
        }
        void Over(object sender, DragEventArgs e)
        {
            if (target != drop && target is not GroupCard && OverInput(e.OriginalSource)) return;
            e.Handled = true;
            if (StaleCell()) { e.Effects=DragDropEffects.None; ClearHighlight(); return; }
            var edge = Edge(e);
            e.Effects = DropEffect(e.Data, groupId, e.AllowedEffects, edge, emptySlot, e.KeyStates, out var fromDeck);
            if (e.Effects == DragDropEffects.None) { ClearHighlight(); return; }
            bool managerArea = ReferenceEquals(target, managerRoot) || ReferenceEquals(target, drop);
            var surface = (FrameworkElement?)dockSlot ?? (target is GroupCard || emptySlot.HasValue || firstVacancy ? target : compact && !managerArea ? CharacterButton! : drop);
            var hint = (emptySlot ?? (firstVacancy ? FirstFreeInView() : null)) is {} number ? $"{number+1}번 빈칸에 놓기" : edge.HasValue ? (edge.Value ? "이 바로가기 다음에 놓기" : "이 바로가기 앞에 놓기") :
                e.Effects == DragDropEffects.Move ? "이 그룹에 합치기" :
                groupId == null ? "새 바로가기 만들기" : "이 그룹에 항목 추가";
            Highlight(surface, hint, edge.HasValue ? (edge.Value ? dockSlot?.AfterGuide : dockSlot?.BeforeGuide) : null,
                e.Effects == DragDropEffects.Move ? "이동" : drag != null || fromDeck ? "복사" : "등록");
        }
        target.DragEnter += Over;
        target.DragOver += Over;
        target.DragLeave += (_, e) =>
        {
            e.Handled = true;
            if (ReferenceEquals(highlighted, target) || target is not GroupCard) ClearHighlight();
        };
        target.Drop += (_, e) =>
        {
            if (target != drop && target is not GroupCard && OverInput(e.OriginalSource)) return;
            e.Handled = true;
            if (StaleCell()) { e.Effects=DragDropEffects.None; ClearHighlight(); return; }
            var edge = Edge(e);
            e.Effects = DropEffect(e.Data, groupId, e.AllowedEffects, edge, emptySlot, e.KeyStates, out var fromDeck);
            ClearHighlight();
            if (e.Effects == DragDropEffects.None || Position() is not { } at) return;
            if (e.Effects is DragDropEffects.Move or DragDropEffects.Copy && drag != null)
            {
                drag.Accepted = e.Effects;
                drag.Destination = groupId;
                drag.InsertAfter = edge;
                drag.EmptySlot = emptySlot;
            }
            else if (fromDeck && emptySlot is int destination)
            {
                try
                {
                    if (ProgramDrag<LauncherItem>.Match(e.Data, store, item =>
                    {
                        if (!StaleCell() && !DockInputBlocked) RegisterDeckButtons(at, destination, [item]);
                    })) return;
                }
                catch (Exception error) when (Expected(error)) { e.Effects = DragDropEffects.None; return; }
                e.Effects = DragDropEffects.None;
            }
            else Capture(at, groupId, () => e.Data, edge, emptySlot ?? (firstVacancy ? FirstFreeInView() : null),
                directSlot: emptySlot.HasValue);
        };
    }

    private bool OverInput(object source) => input != null && source is Visual visual &&
        (ReferenceEquals(visual, input) || visual.IsDescendantOf(input));

    private DragDropEffects DropEffect(IDataObject data, string? groupId, DragDropEffects allowed, bool? edge, int? emptySlot,
        DragDropKeyStates modifiers, out bool fromDeck)
    {
        fromDeck = false;
        if (busy || !Live || DockInputBlocked || state == null || compact && dockFolded) return DragDropEffects.None;
        var at = VisibleStamp();
        // A drop bubbled from a form title, confirmation or margin must never
        // register in the first empty slot and discard the draft.
        if (formFrame.IsVisible || DockInputBlocked || compact && dockFolded) return DragDropEffects.None;
        if (emptySlot is {} vacant && ((uint)vacant >= QuickLauncherStore.MaxGroups || state.Groups.Any(g=>g.Slot==vacant))) return DragDropEffects.None;
        try
        {
            if (data.GetDataPresent(GroupFormat, false))
            {
                // The serialized value is only a nonce. The active in-process drag supplies source and revision.
                return drag is { Accepted: DragDropEffects.None } own && own.Position == at &&
                    (emptySlot.HasValue || (groupId != null && groupId != own.Source)) &&
                    data.TryGetData<string>(GroupFormat, false, out var token) && token == own.Token
                    ? modifiers.HasFlag(DragDropKeyStates.ControlKey)
                        ? emptySlot.HasValue ? allowed & DragDropEffects.Copy : DragDropEffects.None
                        : allowed & DragDropEffects.Move
                    : DragDropEffects.None;
            }
            if (drag == null && emptySlot.HasValue && ProgramDrag<LauncherItem>.Match(data, store))
            {
                fromDeck = true;
                return allowed & DragDropEffects.Copy;
            }
            if (drag != null || !GeuttunDeckDropData.Advertised(data)) return DragDropEffects.None;
            if ((groupId == null || edge.HasValue) && state.Groups.Count >= QuickLauncherStore.MaxGroups) return DragDropEffects.None;
            return (allowed & DragDropEffects.Link) != 0 ? DragDropEffects.Link : allowed & DragDropEffects.Copy;
        }
        catch (Exception error) when (Expected(error)) { return DragDropEffects.None; }
    }

    private void Highlight(FrameworkElement target, string hint, Border? guide, string emptyAction)
    {
        if (ReferenceEquals(highlighted, target) && ReferenceEquals(insertionGuide, guide) && highlightedAction == emptyAction) return;
        ClearHighlight();
        highlighted = target;
        highlightedAction = emptyAction;
        foreach(var paint in vacantPaint) paint();
        insertionGuide = guide;
        if (guide != null) guide.Visibility = Visibility.Visible;
        var border = target is GroupCard ? Border.BorderBrushProperty : Control.BorderBrushProperty;
        var fill = target is GroupCard ? Border.BackgroundProperty : Control.BackgroundProperty;
        if (compact && (target is GroupCard { IsDock: true } || ReferenceEquals(target, CharacterButton) || SlotUnder(target)>=0))
        {
            target.SetValue(border, Accent);
            if (guide == null) target.SetValue(fill, Colors.Hover);
        }
        else
        {
            target.SetResourceReference(border, "HabitMint");
            if (guide == null) target.SetResourceReference(fill, "GeuttunBrushChromeRowSelected");
        }
        if (target.Parent is DockCellHost host)
        {
            var action = target is not GroupCard tile ? emptyAction :
                guide == null ? "그룹 추가" : guide == tile.BeforeGuide ? "앞에 삽입" : "뒤에 삽입";
            var caption = $"{host.Number + 1}번";
            hint = $"{caption} · {action}";
            dropPosition = new Viewbox
            {
                IsHitTestVisible = false, StretchDirection = StretchDirection.DownOnly,
                Width = host.Width * .78, Height = host.Height * .70,
                Child = new Border
                {
                    Background = Colors.Sheet, BorderBrush = Accent, BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(6), Padding = new Thickness(4, 1, 4, 1),
                    Child = new TextBlock { Text = caption + "\n" + action, TextAlignment = TextAlignment.Center,
                        FontWeight = FontWeights.SemiBold, FontSize = 11, Foreground = Colors.SheetInk }
                }
            };
            AutomationProperties.SetAutomationId(dropPosition, "QuickLauncherDropPosition");
            host.Children.Add(dropPosition);
        }
        AutomationProperties.SetItemStatus(target, hint);
    }

    private void ClearHighlight()
    {
        if (highlighted is not { } target) return;
        highlighted = null;
        highlightedAction = null;
        if (dropPosition?.Parent is DockCellHost host) host.Children.Remove(dropPosition);
        dropPosition = null;
        foreach(var paint in vacantPaint) paint();
        if (insertionGuide != null) insertionGuide.Visibility = Visibility.Hidden;
        insertionGuide = null;
        if (target is GroupCard { IsDock: true } tile)
        {
            tile.Background = tile.BorderBrush = Brushes.Transparent;
        }
        else if (compact && ReferenceEquals(target, CharacterButton)) PaintLayoutMode();
        else if (compact && SlotUnder(target)>=0 && target is Control empty)
        { empty.Background = empty.BorderBrush = Brushes.Transparent; }
        else if (target is GroupCard)
        {
            target.SetResourceReference(Border.BorderBrushProperty, "HabitLine");
            target.SetResourceReference(Border.BackgroundProperty, "GeuttunBrushSurfaceRaised");
        }
        else
        {
            target.SetResourceReference(Control.BorderBrushProperty, "GeuttunBrushAccentBorder");
            target.SetResourceReference(Control.BackgroundProperty, "GeuttunBrushAccentSoft");
        }
        if(!ReferenceEquals(target,CharacterButton)) AutomationProperties.SetItemStatus(target, "");
    }

    private void WireDrag(Button origin, string id)
    {
        (At Source, Point Down)? anchor = null;
        origin.PreviewMouseLeftButtonDown += (_, e) =>
            anchor = Position() is { } at ? (at, e.GetPosition(this)) : null;
        origin.PreviewMouseLeftButtonUp += (_, _) => anchor = null;
        origin.LostMouseCapture += (_, _) => anchor = null;
        origin.PreviewMouseMove += (_, e) =>
        {
            if (e.LeftButton != MouseButtonState.Pressed) { anchor = null; return; }
            if (!origin.IsMouseCaptured || anchor is not { } start ||
                !LauncherSlotShortcuts.BeyondClick(start.Down, e.GetPosition(this))) return;
            anchor = null;
            e.Handled = true;
            origin.ReleaseMouseCapture();
            if (!Valid(start.Source) || !origin.IsVisible || Keyboard.Modifiers is not (ModifierKeys.None or ModifierKeys.Control)) return;
            DragGroup(id, payload => DragDrop.DoDragDrop(origin, payload, DragDropEffects.Move | DragDropEffects.Copy));
        };
    }

    internal void DragGroup(string groupId, Func<IDataObject, DragDropEffects> performDrag)
    {
        if (drag != null || Position() is not { } at || state!.Groups.All(g => g.Id != groupId)) return;
        var session = new GroupDrag(groupId, at, Guid.NewGuid().ToString("N"));
        var data = new DataObject();
        data.SetData(GroupFormat, session.Token, false);
        var origin = state.Groups.Single(g => g.Id == groupId);
        using var toDeck = origin.Items.Count > 0 ? new ProgramDrag<GeuttunDeckKey>(data, store) : null;
        drag = session;
        try
        {
            var effect = performDrag(data);
            if (toDeck?.Requested == true)
            {
                if (effect == DragDropEffects.Copy && ReferenceEquals(drag, session) && Valid(at) &&
                    session.Accepted == DragDropEffects.None && !DockInputBlocked && store.Read().Revision == at.Revision)
                    toDeck.Complete(ProgramTransfer.AsKey(state.ActiveProfileId, origin));
                return;
            }
            if (!ReferenceEquals(drag, session) || !Valid(at) || state == null || effect != session.Accepted ||
                DockInputBlocked || compact && dockFolded) return;
            if (effect == DragDropEffects.Copy && session.EmptySlot is int free)
            {
                var source = state.Groups.Single(g => g.Id == groupId);
                PlaceButton(at, CopyOf(state, source, false), state.ActiveProfileId, free);
            }
            else if (effect == DragDropEffects.Move)
            {
                if(session.EmptySlot is {} vacant) Save(at,()=>store.MoveTo(at.Revision,groupId,vacant),$"{vacant+1}번 칸으로 옮겼습니다.",groupId);
                else if(session.Destination is {} target)
                {
                    if (session.InsertAfter is { } after) Reorder(at, groupId, target, after);
                    else Merge(at, groupId, target);
                }
            }
        }
        catch (Exception error) when (Expected(error)) { if (Valid(at)) Say(error.Message, true); }
        finally
        {
            if (ReferenceEquals(drag, session)) drag = null;
            ClearHighlight();
        }
    }
}
