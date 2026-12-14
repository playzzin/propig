using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using ProPig.Habits;

internal static partial class QuickLauncherChecks
{
    private static void SwitchTab(Window sheet, string tab)
    {
        var id = "QuickLauncherTab-" + tab;
        var button = Find<ButtonBase>(sheet, id);
        Check(button.IsEnabled && button.IsVisible, "Settings section is reachable: " + tab);
        Click(button);
        Until(() => AutomationProperties.GetItemStatus(Find<ButtonBase>(sheet, id)) == "선택됨", "selected tab " + tab);
    }

    private static void SwitchFromCharacter(QuickLauncherView view, string id)
    {
        var face = CharacterHandle(view);
        Check(face.IsVisible && AutomationProperties.GetName(face).Contains("프로필 전환"), "Character explains profile switching.");
        Click(face);
        var option = "QuickLauncherSwitch-" + id;
        var sheet = Manager(view, option);
        var choice = Find<ButtonBase>(sheet, option);
        Check(choice.IsVisible && choice.IsEnabled && choice.IsTabStop, "Profile is reachable from the character.");
        Click(choice);
        Until(() => view.ManagerWindow == null, "quick profile switch dismisses the character sheet");
    }

    private static void SelectConfigProfile(Window sheet,string id)
    {
        Click(Find<ButtonBase>(sheet,"QuickLauncherProfileSelect-" + id)); Pump();
    }
    private static bool PressDock(UIElement target,Key key)
    {
        var e=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(target),Environment.TickCount,key)
            {RoutedEvent=Keyboard.PreviewKeyDownEvent};
        target.RaiseEvent(e);Pump();return e.Handled;
    }
    private static void CheckLauncherInteraction(string root)
    {
        // The furthest physical slot sets the page, including explicit gaps before it and exact multiples of every page size.
        foreach(int count in Enumerable.Range(1,12))
        foreach(int highest in new[]{-1,0,count-1,count,2*count-1,23}.Distinct())
        {
            var doc=new LauncherState(2,0,highest<0?[]:[new LauncherGroup(Guid.NewGuid().ToString("N"),"Sparse",[]){Slot=highest}]){ButtonCount=count};
            Check(QuickLauncherArrangement.PagesFor(doc)==1+Math.Max(0,highest)/count,"No phantom page after a sparse or exact last slot.");
        }
        foreach(var layout in new[]{"vertical","horizontal","square"})
        {
            var store=new QuickLauncherStore(root,"interaction-"+layout);
            var state=store.SetLayout(0,layout);
            for(int i=0;i<4;i++)state=store.AddAt(state.Revision,i,$"Item {i+1}",[Web(DockUrl(i))]);
            var ids=state.Groups.Select(g=>g.Id).ToArray();
            var sent=new ConcurrentQueue<ProcessStartInfo>();
            using var view=new QuickLauncherView(store,()=>true,sent.Enqueue,_=>throw new InvalidOperationException());
            var host=new Window{Content=view,Width=500,Height=540,WindowStyle=WindowStyle.None,ShowInTaskbar=false};
            try
            {
                host.Show();Pump();
                ButtonBase B(string id)=>Find<ButtonBase>(view,id);
                bool Shows(string id)=>Locate<FrameworkElement>(view,id)?.IsVisible==true;
                var before=File.ReadAllBytes(store.FilePath);
                Check(!B("QuickLauncherPageNext").IsEnabled && !Shows("QuickLauncherDrop") && !Shows("QuickLauncherDockMenu"),
                    "A full page has no permanent menu or add button.");
                Check(!Shows("QuickLauncherPageLabel") && !Shows("QuickLauncherPageNext") && !Shows("QuickLauncherPagePrevious") &&
                    !Shows("QuickLauncherProfileNext"), "A single page or profile must not spend visual space on inert navigation.");
                if (layout == "square")
                {
                    Check(!Shows("QuickLauncherProfileName") && Shows("QuickLauncherMascot"),
                        "A single profile leaves the square dock to the character and buttons.");
                    GeuttunDeckEditorFlowChecks.Capture(PaintedDock(view), "launcher-solo.png");
                }
                var menu = CharacterHandle(view);
                var center = menu.TranslatePoint(new(menu.ActualWidth / 2, menu.ActualHeight / 2), view);
                Check(ReferenceEquals(TargetButton(view, center), menu), "The character owns its actual center.");
                if (layout == "square")
                {
                    var item = B("QuickLauncherRun-" + ids[0]);
                    Check(PressDock(item, Key.Apps), "The keyboard context action goes to the same button editor.");
                    var sheet = Manager(view, "QuickLauncherSlotLabel");
                    Check(Find<TextBlock>(sheet, "QuickLauncherSlotLabel").Text == "1번 칸" && sent.IsEmpty,
                        "No app launches while editing a button.");
                    CloseManager(view);
                }
                Click(menu);
                var options = Manager(view,"QuickLauncherCharacterAdd");
                Click(Find<ButtonBase>(options,"QuickLauncherCharacterAdd"));
                var form=Manager(view,"QuickLauncherInput");
                Check(!B("QuickLauncherPageNext").IsEnabled && Shows("QuickLauncherRun-"+ids[3]),"Starting a next-slot draft does not navigate.");
                Click(Find<ButtonBase>(form,"QuickLauncherCancel"));Pump();
                Check(before.SequenceEqual(File.ReadAllBytes(store.FilePath))&&!B("QuickLauncherPageNext").IsEnabled,"Cancel leaves the data and page unchanged.");
                Check(Drag(menu,Browser(),DragDrop.DragOverEvent)!=DragDropEffects.None&&File.ReadAllBytes(store.FilePath).SequenceEqual(before),
                    "Character hover resolves a destination but never writes or dispatches.");
                Check(Drag(menu,Browser(),DragDrop.DropEvent)!=DragDropEffects.None,"A full page accepts files/links on its character.");
                Until(()=>store.Read().Groups.Count==5&&Shows("QuickLauncherEmpty-6"));
                var newGroup=store.Read().Groups.Single(g=>g.Slot==4);
                Check(Shows("QuickLauncherRun-"+newGroup.Id)&&store.Read().Revision==state.Revision+1&&newGroup.Items.Count==2&&sent.IsEmpty,
                    "The first real addition makes the next page, selects it, and makes one write without opening either link.");
                if (layout == "square")
                {
                    var dots = Find<TextBlock>(view, "QuickLauncherPageLabel");
                    Check(dots.Text == "○●" && dots.IsVisible && !Shows("QuickLauncherPageNext") &&
                        !Shows("QuickLauncherDockFold") && !Shows("QuickLauncherDockMenu") && !Shows("QuickLauncherDrop"),
                        "Only the page dots remain when there are multiple pages.");
                    Check(QuickLauncherView.PageGesture(4, 26, 32, 2, 1) == -1 &&
                        QuickLauncherView.PageGesture(29, 4, 32, 2, 0) == 1 &&
                        QuickLauncherView.PageGesture(25, 25, 32, 2, 0) == 1, "Drag either way or select a dot.");
                    PressDock(menu, Key.PageUp);
                }
                else Click(B("QuickLauncherPagePrevious"));
                Pump();
                var launch=B("QuickLauncherRun-"+ids[0]);launch.Focus();Pump();
                Check(!Shows("QuickLauncherEdit-"+ids[0])&&!Shows("QuickLauncherDelete-"+ids[0]),"Keyboard focus reveals no destructive overlays in normal use.");
                Check(PressDock(launch,Key.F2),"F2 opens the ordinary editor");
                Check(Manager(view,"QuickLauncherGroupAppend-"+ids[0]).IsVisible,"The existing editor is accessible without layout mode.");
                CloseManager(view);
                ChooseDockMenu(view, "QuickLauncherLayoutEdit");
                Check(Shows("QuickLauncherEdit-"+ids[0])&&Shows("QuickLauncherDelete-"+ids[0])&&
                    AutomationProperties.GetItemStatus(CharacterHandle(view))=="배치 편집 중","Only an explicit mode shows editing controls and announces it.");
                var oldEdit=B("QuickLauncherDelete-"+ids[0]);
                var revision=store.Read().Revision;
                Click(B("QuickLauncherRun-"+ids[0]));Pump();
                Check(sent.IsEmpty&&store.Read().Revision==revision,"Selecting an item to move never runs or changes it.");
                if (layout == "square") PressDock(menu, Key.PageDown);
                else Click(B("QuickLauncherPageNext"));
                Pump();Click(B("QuickLauncherEmpty-7"));
                Until(()=>store.Read().Groups.Single(g=>g.Id==ids[0]).Slot==6);
                Check(sent.IsEmpty&&view.ManagerWindow==null,"Choosing a destination moves the original group to its exact slot.");
                Click(B("QuickLauncherDelete-"+ids[0]));form=Manager(view,"QuickLauncherConfirm");
                Check(store.Read().Groups.Any(g=>g.Id==ids[0]),"Delete waits for explicit confirmation in edit mode.");
                Click(Find<ButtonBase>(form,"QuickLauncherCancel"));Pump();
                ChooseDockMenu(view, "QuickLauncherLayoutEdit");
                Check(!Shows("QuickLauncherEdit-"+ids[0])&&!Shows("QuickLauncherDelete-"+ids[0]),"Finishing restores a clean launch tile.");
                Click(oldEdit);Pump();Check(view.ManagerWindow==null,"A detached edit chip cannot reopen delete confirmation.");
                Click(B("QuickLauncherRun-"+ids[0]));Until(()=>sent.Count==1);
                Check(sent.Single().FileName==DockUrl(0),"Only a new normal-mode click dispatches the chosen item.");
                Until(() => CharacterHandle(view).IsEnabled, "launcher idle after dispatch");
                ChooseDockMenu(view, "QuickLauncherLayoutEdit");
                view.RevealDockGroup(ids[0]);
                Click(B("QuickLauncherRun-" + ids[0])); Pump();
                Click(B("QuickLauncherDelete-" + ids[0]));
                Click(Find<ButtonBase>(Manager(view, "QuickLauncherCancel"), "QuickLauncherCancel")); Pump();
                Check(AutomationProperties.GetItemStatus(B("QuickLauncherRun-" + ids[0])) == "이동할 바로가기",
                    "Cancelling a clear preserves the selected move.");
                Click(B("QuickLauncherDelete-" + ids[0]));
                Click(Find<ButtonBase>(Manager(view, "QuickLauncherConfirm"), "QuickLauncherConfirm")); Pump();
                Click(B("QuickLauncherEmpty-7"));
                Check(Manager(view, "QuickLauncherInput").IsVisible && sent.Count == 1, "After clearing the move source, a vacancy opens the add form.");
            }
            finally{view.ManagerWindow?.Close();host.Close();}
        }
        Console.WriteLine("PASS launcher pages, full-page drop and cancel, intentional editing and keyboard access.");
    }
}
