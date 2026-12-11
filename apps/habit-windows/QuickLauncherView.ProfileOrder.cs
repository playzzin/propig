using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace ProPig.Habits;

internal sealed partial class QuickLauncherView
{
    private const string ProfileOrderFormat = "ProPig.QuickLauncher.ProfileOrder.v1";
    private sealed class ProfileMove(At position, int from)
    {
        internal At Position { get; } = position;
        internal int From { get; } = from;
        internal string Token { get; } = Guid.NewGuid().ToString("N");
        internal int? Destination;
        internal Border? Guide;

        internal void Mark(Border? guide, bool after = false)
        {
            if (Guide != null && Guide != guide) Guide.Visibility = Visibility.Hidden;
            Guide = guide;
            if (guide == null) return;
            guide.HorizontalAlignment = after ? HorizontalAlignment.Right : HorizontalAlignment.Left;
            guide.Visibility = Visibility.Visible;
        }
    }
    private ProfileMove? movingProfile;

    private Grid ProfileOrderChip(Button chip, string id, int index, At at, Action cancelClick)
    {
        var guide = new Border { Width = 2, CornerRadius = new(1), Margin = new(0,3,0,3),
            IsHitTestVisible = false, Visibility = Visibility.Hidden };
        guide.SetResourceReference(Border.BackgroundProperty, "QrAccent");
        AutomationProperties.SetAutomationId(guide, "QuickLauncherInsertProfile-" + id);
        var host = new Grid { AllowDrop = true, Background = System.Windows.Media.Brushes.Transparent, Children = { chip, guide } };
        chip.Tag = id;
        Point? anchor = null;
        chip.PreviewMouseLeftButtonDown += (_, e) => anchor = e.ClickCount == 1 ? e.GetPosition(chip) : null;
        chip.PreviewMouseLeftButtonUp += (_, _) => anchor = null;
        chip.LostMouseCapture += (_, _) => anchor = null;
        chip.PreviewMouseMove += (_, e) =>
        {
            if (anchor is not { } start || !chip.IsMouseCaptured || e.LeftButton != MouseButtonState.Pressed ||
                !Valid(at) || state!.Profiles.Count < 2) return;
            var travel = e.GetPosition(chip) - start;
            if (Math.Abs(travel.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(travel.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            e.Handled = true;
            cancelClick();
            chip.ReleaseMouseCapture();
            DragProfile(chip, data => DragDrop.DoDragDrop(chip, data, DragDropEffects.Move));
        };

        void Target(object sender, DragEventArgs e)
        {
            if (movingProfile is not { } move) return;
            e.Handled = true;
            e.Effects = DragDropEffects.None;
            move.Mark(null);
            if (move.Position != at || !Valid(at) || !form.IsAncestorOf(host) ||
                !e.AllowedEffects.HasFlag(DragDropEffects.Move) ||
                e.Data.GetData(ProfileOrderFormat, false) is not string token || token != move.Token) return;
            // Choose the side nearest the pointer, then account for removing the source first.
            var after = e.GetPosition(host).X >= host.ActualWidth / 2;
            var insertion = index + (after ? 1 : 0);
            int target = insertion > move.From ? insertion - 1 : insertion;
            if (target == move.From) return;
            e.Effects = DragDropEffects.Move;
            if (e.RoutedEvent == DragDrop.DropEvent) move.Destination = target;
            else move.Mark(guide, after);
        }
        host.DragEnter += Target;
        host.DragOver += Target;
        host.Drop += Target;
        host.DragLeave += (_, e) =>
        {
            if (movingProfile is not { } move) return;
            e.Handled = true;
            if (move.Guide == guide) move.Mark(null);
        };
        return host;
    }

    internal void DragProfile(Button chip, Func<IDataObject, DragDropEffects> performDrag)
    {
        if (movingProfile != null || !showingConfiguration || !form.IsAncestorOf(chip) || chip.Tag is not string id ||
            Position() is not { } at || state == null) return;
        int source = state.Profiles.ToList().FindIndex(p => p.Id == id);
        if (source < 0) return;
        var move = new ProfileMove(at, source);
        var data = new DataObject();
        data.SetData(ProfileOrderFormat, move.Token, false);
        movingProfile = move;
        try
        {
            chip.Opacity = .55;
            if (performDrag(data) != DragDropEffects.Move || move.Destination is not { } to ||
                !Valid(at) || !showingConfiguration || !form.IsAncestorOf(chip) || ManagerWindow?.IsVisible != true) return;
            ChangeConfiguration(at, () => store.MoveProfile(at.Revision, id, to - source), "프로필 순서를 변경했습니다.",
                true, profileDraftField?.Text ?? "", "QuickLauncherProfileSelect-" + id);
        }
        catch (Exception error) when (Expected(error)) { if (Valid(at)) Say(error.Message, true); }
        finally
        {
            movingProfile = null;
            move.Mark(null);
            chip.ClearValue(OpacityProperty);
        }
    }
}
