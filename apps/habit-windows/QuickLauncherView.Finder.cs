using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

namespace ProPig.Habits;

internal sealed partial class QuickLauncherView
{
    internal Popup? ProgramFinder { get; private set; }

    private void FindProgram()
    {
        if (!compact || dockFolded || Position() is not { } at || ProgramFinder?.IsOpen == true) return;
        if (ManagerWindow != null && !showingConfiguration) return;
        ManagerWindow?.Close();
        // Return mouse capture to the dock before opening a light-dismiss popup.
        Dispatcher.InvokeAsync(() =>
        {
            if (Position() != at || dockFolded || state == null || ManagerWindow != null || ProgramFinder != null) return;
            var profile = state.Profiles.First(p => p.Id == state.ActiveProfileId);
            var work = (Window.GetWindow(this) as ProPigWindow)?.MonitorWorkArea() ?? SystemParameters.WorkArea;
            var popup = new Popup { PlacementTarget = this, Placement = PlacementMode.Right,
                AllowsTransparency = true, StaysOpen = false };
            bool Current() => popup.IsOpen && Position() == at && !dockFolded;
            popup.Child = new DeckFinder(ProgramLibrary.Index(state), profile.Name, Accept, store, Current, launcher: true)
            {
                Width = Math.Min(396, work.Width), MaxHeight = Math.Clamp(work.Height - 16, 195, 460)
            };
            popup.Closed += (_, _) =>
            {
                popup.Child = null;
                if (ProgramFinder == popup) ProgramFinder = null;
            };
            ProgramFinder = popup;
            popup.IsOpen = true;

            void Accept(DeckMatch? match, bool edit)
            {
                bool valid = Current();
                popup.IsOpen = false;
                if (!valid || state == null) return;
                if (match == null) { CharacterButton?.Focus(); return; }
                try
                {
                    var group = state.Groups.FirstOrDefault(g => g.Id == match.PageId);
                    if (group == null || store.Read().Revision != at.Revision)
                        throw new InvalidOperationException("목록이 바뀌었어요. 다시 찾아 주세요.");
                    RevealDockGroup(group.Id);
                    if (edit) EditGroup(at, group);
                    else FocusGroup(group.Id);
                }
                catch (Exception error) when (Expected(error)) { Report(at, error); }
            }
        }, DispatcherPriority.Input);
    }
}
