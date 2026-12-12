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
        int managed = 0;
        WidgetSettingsTab? openedTab = null;
        win.AddWidgetMenu(WidgetEntry.QuickLauncher,() => managed++,tab => openedTab = tab,() => {},() => {},size =>
        {
            received.Add(size);
            win.SetWidgetSize(win.LauncherPreset(size),win.MonitorWorkArea());
        },() => [],() => {});
        dock.ConfigureDock(_=>{},()=>{},()=>ProPigWindow.WidgetSettingsCommand.Execute(WidgetSettingsTab.Behavior, win),
            ()=>{},()=>{},_=>{},extent:win.SetLauncherExtent);
        win.Content=dock;
        try
        {
            win.Show();
            Until(()=>Locate<ButtonBase>(dock,"QuickLauncherEmpty-1")?.IsVisible==true);
            Click(Find<ButtonBase>(dock,"QuickLauncherProfileName"));
            var sheet=Manager(dock,"QuickLauncherTab-Buttons");
            SwitchTab(sheet,"Buttons");
            Click(Find<ButtonBase>(sheet,"QuickLauncherSize-small"));
            var sizes=WidgetPresentation.Sizes(WidgetEntry.QuickLauncher);
            Until(()=>received.SequenceEqual([sizes[0].Size]) && AutomationProperties.GetItemStatus(Find<ButtonBase>(sheet,"QuickLauncherSize-small"))=="선택됨");
            CloseManager(dock);
            var trigger = Find<Button>(dock,"QuickLauncherDockMenu");
            Click(trigger);
            Until(() => trigger.ContextMenu is { IsOpen: true });
            string[] Entries() => trigger.ContextMenu!.Items.OfType<MenuItem>().Select(AutomationProperties.GetAutomationId).ToArray();
            var entries = Entries();
            Check(entries.Length <= 7 && entries.Contains("QuickLauncherWindow") && entries.Contains("QuickLauncherConfigure") &&
                entries.Distinct().Count() == entries.Length && !entries.Contains("QuickLauncherSizeMenu"),
                "Window actions share a submenu and each shortcut has one entry.");
            Until(() => trigger.ContextMenu!.IsVisible && trigger.ContextMenu.ActualHeight > 100);
            GeuttunDeckEditorFlowChecks.Capture(trigger.ContextMenu!, "launcher-menu.png");
            var windowMenu = trigger.ContextMenu!.Items.OfType<MenuItem>().Single(m=>AutomationProperties.GetAutomationId(m)=="QuickLauncherWindow");
            windowMenu.IsSubmenuOpen = true;
            var manage = windowMenu.Items.OfType<MenuItem>().Single(item => item.Command == ProPigWindow.ManageWidgetsCommand);
            var behavior = windowMenu.Items.OfType<MenuItem>().Single(item => AutomationProperties.GetAutomationId(item) == "QuickLauncherSettings");
            Until(() => manage.IsVisible && behavior.IsVisible);
            Check(ReferenceEquals(manage.CommandTarget, win) && manage.IsEnabled, "Widget management targets the launcher window.");
            ProPigWindow.ManageWidgetsCommand.Execute(null, manage.CommandTarget);
            behavior.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, behavior));
            Check(managed == 1 && openedTab == WidgetSettingsTab.Behavior, "Window behavior and widget manager have distinct destinations.");
            windowMenu.IsSubmenuOpen = false;
            trigger.ContextMenu.IsOpen = false;
            Pump();
            var face = Find<ButtonBase>(dock,"QuickLauncherProfileName");
            var right = new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice,
                Environment.TickCount, System.Windows.Input.MouseButton.Right) { RoutedEvent = System.Windows.Input.Mouse.MouseUpEvent };
            face.RaiseEvent(right);
            Pump();
            Check(right.Handled && trigger.ContextMenu is { IsOpen: true } && entries.SequenceEqual(Entries()),
                "Right-click on the character opens the same menu as the ellipsis.");
            trigger.ContextMenu.IsOpen = false;
            ChooseMenu(dock, "QuickLauncherDockMenu", "QuickLauncherConfigure");
            sheet = Manager(dock, "QuickLauncherSize-wide");
            GeuttunDeckEditorFlowChecks.Capture(sheet, "launcher-buttons.png");
            Click(Find<ButtonBase>(sheet, "QuickLauncherSize-wide"));
            Until(()=>received.SequenceEqual([sizes[0].Size,sizes[2].Size]));
            CloseManager(dock);
            var command = ProPigWindow.WidgetSizePresetCommand;
            win.ApplyPresentation(new DesktopWidgetPlacement {Window=new(LockPosition:true)});
            ChooseMenu(dock, "QuickLauncherDockMenu", "QuickLauncherConfigure");
            sheet = Manager(dock, "QuickLauncherSize-small");
            Check(!Find<ButtonBase>(sheet, "QuickLauncherSize-small").IsEnabled && !command.CanExecute(sizes[0].Size,win),
                "The settings sheet and command honor the layout lock.");
            win.ApplyPresentation(new DesktopWidgetPlacement());
            Check(!command.CanExecute(new Size(123,456),win) && store.Read().Revision==initial.Revision,
                "Resizing uses the widget placement path without writing launcher groups or arbitrary sizes.");
        }
        finally { dock.ManagerWindow?.Close();win.Close(); }
    }
}
