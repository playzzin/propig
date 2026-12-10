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
        internal string? Destination { get; set; }
    }

    private GroupDrag? drag;
    private FrameworkElement? highlighted;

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

    private void Paste(At at, string? groupId) => Capture(at, groupId, readClipboard);

    private void Capture(At at, string? groupId, Func<IDataObject?> getData)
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
            _ = Register(at, groupId, items);
        }
        catch (Exception error) when (Expected(error)) { Say(error.Message, true); }
    }

    private void WireDrop(FrameworkElement target, string? groupId)
    {
        target.AllowDrop = true;
        void Over(object sender, DragEventArgs e)
        {
            if (target != drop && target is not GroupCard && OverInput(e.OriginalSource)) return;
            e.Handled = true;
            e.Effects = DropEffect(e.Data, groupId, e.AllowedEffects);
            if (e.Effects == DragDropEffects.None) { ClearHighlight(); return; }
            var surface = target is GroupCard ? target : drop;
            var hint = e.Effects == DragDropEffects.Move ? "이 그룹에 합치기" :
                groupId == null ? "새 바로가기 만들기" : "이 그룹에 항목 추가";
            Highlight(surface, hint);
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
            e.Effects = DropEffect(e.Data, groupId, e.AllowedEffects);
            ClearHighlight();
            if (e.Effects == DragDropEffects.None || Position() is not { } at) return;
            if (e.Effects == DragDropEffects.Move && drag != null) drag.Destination = groupId;
            else Capture(at, groupId, () => e.Data);
        };
    }

    private bool OverInput(object source) => input != null && source is Visual visual &&
        (ReferenceEquals(visual, input) || visual.IsDescendantOf(input));

    private DragDropEffects DropEffect(IDataObject data, string? groupId, DragDropEffects allowed)
    {
        if (busy || !Live || state == null) return DragDropEffects.None;
        var at = new At(lifetime, state.Revision);
        try
        {
            if (data.GetDataPresent(GroupFormat, false))
            {
                // The serialized value is only a nonce. The active in-process drag supplies source and revision.
                return drag is { } own && own.Position == at && groupId != null && groupId != own.Source &&
                    data.TryGetData<string>(GroupFormat, false, out var token) && token == own.Token
                    ? allowed & DragDropEffects.Move : DragDropEffects.None;
            }
            if (drag != null || !GeuttunDeckDropData.Advertised(data)) return DragDropEffects.None;
            if (groupId == null && state!.Groups.Count >= QuickLauncherStore.MaxGroups) return DragDropEffects.None;
            return (allowed & DragDropEffects.Link) != 0 ? DragDropEffects.Link : allowed & DragDropEffects.Copy;
        }
        catch (Exception error) when (Expected(error)) { return DragDropEffects.None; }
    }

    private void Highlight(FrameworkElement target, string hint)
    {
        if (ReferenceEquals(highlighted, target)) return;
        ClearHighlight();
        highlighted = target;
        var border = target is GroupCard ? Border.BorderBrushProperty : Control.BorderBrushProperty;
        var fill = target is GroupCard ? Border.BackgroundProperty : Control.BackgroundProperty;
        target.SetResourceReference(border, "HabitMint");
        target.SetResourceReference(fill, "GeuttunBrushChromeRowSelected");
        AutomationProperties.SetItemStatus(target, hint);
    }

    private void ClearHighlight()
    {
        if (highlighted is not { } target) return;
        highlighted = null;
        if (target is GroupCard)
        {
            target.SetResourceReference(Border.BorderBrushProperty, "HabitLine");
            target.SetResourceReference(Border.BackgroundProperty, "GeuttunBrushSurfaceRaised");
        }
        else
        {
            target.SetResourceReference(Control.BorderBrushProperty, "GeuttunBrushAccentBorder");
            target.SetResourceReference(Control.BackgroundProperty, "GeuttunBrushAccentSoft");
        }
        AutomationProperties.SetItemStatus(target, "");
    }

    private void WireDrag(Button origin, string id)
    {
        Point? anchor = null;
        origin.PreviewMouseLeftButtonDown += (_, e) => anchor = e.GetPosition(this);
        origin.PreviewMouseLeftButtonUp += (_, _) => anchor = null;
        origin.PreviewMouseMove += (_, e) =>
        {
            if (e.LeftButton != MouseButtonState.Pressed) { anchor = null; return; }
            if (anchor is not { } startPoint) return;
            var distance = e.GetPosition(this) - startPoint;
            if (Math.Abs(distance.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(distance.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            anchor = null;
            e.Handled = true;
            origin.ReleaseMouseCapture();
            DragGroup(id, payload => DragDrop.DoDragDrop(origin, payload, DragDropEffects.Move));
        };
    }

    internal void DragGroup(string groupId, Func<IDataObject, DragDropEffects> performDrag)
    {
        if (drag != null || Position() is not { } at || state!.Groups.All(g => g.Id != groupId)) return;
        var session = new GroupDrag(groupId, at, Guid.NewGuid().ToString("N"));
        var data = new DataObject();
        data.SetData(GroupFormat, session.Token, false);
        drag = session;
        try
        {
            var effect = performDrag(data);
            if (effect == DragDropEffects.Move && ReferenceEquals(drag, session) &&
                session.Destination is { } target && Valid(at)) Merge(at, groupId, target);
        }
        catch (Exception error) when (Expected(error)) { if (Valid(at)) Say(error.Message, true); }
        finally
        {
            if (ReferenceEquals(drag, session)) drag = null;
            ClearHighlight();
        }
    }
}
