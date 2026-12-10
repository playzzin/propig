using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using ProPig.Habits;

internal static partial class QuickLauncherChecks
{
    private static void CheckLauncherSizePresets(string root)
    {
        var store = new QuickLauncherStore(root,"size-shortcuts");
        var initial = store.Read();
        using var dock = new QuickLauncherView(store,() => true);
        var baseSize = ProPigWindow.LauncherBaseSize();
        var win = new ProPigWindow("Size fixture",baseSize.Width,baseSize.Height,"그뚠 런처");
        win.UseLauncherDock();
        win.UseWidgetFrame();
        var received = new List<Size>();
        win.AddWidgetMenu(WidgetEntry.QuickLauncher,() => {},_ => {},() => {},() => {},size =>
        {
            received.Add(size);
            win.SetWidgetSize(win.LauncherPreset(size),win.MonitorWorkArea());
        },() => [],() => {});
        dock.ConfigureDock(_=>{},()=>{},()=>{},()=>{},()=>{},_=>{},extent:win.SetLauncherExtent);
        win.Content=dock;
        try
        {
            win.Show();
            Until(()=>Locate<ButtonBase>(dock,"QuickLauncherEmpty-1")?.IsVisible==true);
            Click(Find<ButtonBase>(dock,"QuickLauncherProfileName"));
            var sheet=Manager(dock,"QuickLauncherSize-small");
            Click(Find<ButtonBase>(sheet,"QuickLauncherSize-small"));
            var sizes=WidgetPresentation.Sizes(WidgetEntry.QuickLauncher);
            Until(()=>received.SequenceEqual([sizes[0].Size]) && AutomationProperties.GetItemStatus(Find<ButtonBase>(sheet,"QuickLauncherSize-small"))=="선택됨");
            CloseManager(dock);
            var trigger=Find<Button>(dock,"QuickLauncherDockMenu");
            Click(trigger);
            Until(()=>trigger.ContextMenu is {IsOpen:true});
            var rootItem=trigger.ContextMenu!.Items.OfType<MenuItem>().Single(m=>AutomationProperties.GetAutomationId(m)=="QuickLauncherSizeMenu");
            var wider=rootItem.Items.OfType<MenuItem>().Single(m=>AutomationProperties.GetAutomationId(m)=="QuickLauncherSizeMenu-wide");
            var command=(System.Windows.Input.RoutedCommand)wider.Command;
            Check(ReferenceEquals(wider.CommandTarget,win) && command.CanExecute(wider.CommandParameter,win),"The compact size menu targets its own native window.");
            command.Execute(wider.CommandParameter,win);
            Until(()=>received.SequenceEqual([sizes[0].Size,sizes[2].Size]));
            trigger.ContextMenu.IsOpen=false;
            win.ApplyPresentation(new DesktopWidgetPlacement {Window=new(LockPosition:true)});
            Check(!command.CanExecute(sizes[0].Size,win),"All launcher size shortcuts honor the layout lock.");
            win.ApplyPresentation(new DesktopWidgetPlacement());
            Check(!command.CanExecute(new Size(123,456),win) && store.Read().Revision==initial.Revision,
                "Resizing uses the widget placement path without writing launcher groups or arbitrary sizes.");
        }
        finally { dock.ManagerWindow?.Close();win.Close(); }
    }
}
