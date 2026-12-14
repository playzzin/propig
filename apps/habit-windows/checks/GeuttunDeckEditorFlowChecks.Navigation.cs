using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using ProPig.Habits;

internal static partial class GeuttunDeckEditorFlowChecks
{
    private static void CheckNavigationAndCharacter(string root, WidgetThemeResources themes)
    {
        var store = new GeuttunDeckStore(root, "navigation", GeuttunDeckKind.XL);
        var first = store.ActiveProfile(store.Read());
        var work = store.ActiveProfile(store.AddProfile("업무"));
        var meeting = store.ActiveProfile(store.AddProfile("회의와 화면 공유"));
        store.SelectProfile(first);
        store.SetGrid(first, new(10,5));
        var displays = new[] { "1 · 왼쪽", "2 · 기본", "3 · 오른쪽", "4 · 아래 왼쪽", "5 · 아래" }
            .Select((label,i) => new WindowsLaunchMonitor.Display(new string((char)('1'+i),32),"test"+i,label,i+1,i==1)).ToArray();
        var view = new GeuttunDeckView(store, () => true, _ => throw new InvalidOperationException(),
            new GeuttunDeckLauncher(new WindowsLaunchMonitor(() => displays), _ => throw new InvalidOperationException()));
        var placement = new DesktopWidgetPlacement();
        var host = new ProPigWindow("Private XL navigation", 962, 550, "그뚠뎃") { Content = view, ShowInTaskbar = false };
        host.UseWidgetFrame();
        int settings = 0, writes = 0;
        host.AddWidgetMenu(WidgetEntry.ForSurface(DesktopSurface.GeuttunXL), () => {}, _ => settings++,
            () => {}, () => {}, _ => {}, () => [], () => {}, change =>
            {
                writes++;
                placement.Window = change(placement.Window);
                placement = JsonSerializer.Deserialize<DesktopWidgetPlacement>(JsonSerializer.Serialize(placement))!;
                host.ApplyPresentation(placement);
            });
        host.ApplyPresentation(placement);
        Button Profile(string id) => Id<Button>(host.XlCharacterPicker!.Child, "GeuttunXLProfile-" + id);
        void Visible(FrameworkElement control)
        {
            var bounds = control.TransformToAncestor(host).TransformBounds(new Rect(control.RenderSize));
            Check(control.IsVisible && bounds.Width > 14 && bounds.Left >= -1 && bounds.Right <= host.ActualWidth + 1 &&
                bounds.Top >= -1 && bounds.Bottom <= host.ActualHeight + 1, "XL control is clipped: " + control.Name);
        }
        try
        {
            host.Show(); host.Activate(); Pump();
            var footer = (DockPanel)view.FindName("Footer");
            var face = (WidgetCharacterButton)host.Template.FindName("SettingsButton",host);
            var image = (Image)face.Template.FindName("Character",face);
            var gear = (FrameworkElement)face.Template.FindName("Gear",face);
            FrameworkElement Open()
            {
                ((RoutedCommand)face.Command).Execute(face.CommandParameter, face);
                Pump();
                Check(host.XlCharacterPicker is { IsOpen: true }, "The XL title character opens its picker.");
                return (FrameworkElement)host.XlCharacterPicker!.Child;
            }
            Check(!footer.IsVisible && view.FindName("ProfileRail") == null && view.FindName("XlProfiles") == null &&
                ((Grid)view.FindName("XlPager")).Margin.Left < 5, "Only pages and actions occupy the resting header.");
            var beforePicker = File.ReadAllBytes(store.FilePath);
            Open();
            var oldProfile = Profile(meeting);
            Check(new[]{first,work,meeting}.All(id => Profile(id).IsVisible && Profile(id).ActualWidth >= 90) &&
                AutomationProperties.GetItemStatus(Profile(first)) == "선택됨", "All three profiles fit in the character menu.");
            Press(Profile(first)); Pump();
            Check(host.XlCharacterPicker?.IsOpen == true && beforePicker.SequenceEqual(File.ReadAllBytes(store.FilePath)),
                "Clicking the active profile neither rewrites nor dismisses the picker.");
            Press(Profile(work)); Pump();
            Check(host.XlCharacterPicker == null && store.ActiveProfile(store.Read()) == work &&
                AutomationProperties.GetName(face).Contains("업무"), "Choosing work updates the character hint and closes the picker.");
            Press(oldProfile); Pump();
            Check(store.ActiveProfile(store.Read()) == work, "A detached picker cannot switch profiles.");
            Open();
            Check(AutomationProperties.GetItemStatus(Profile(work)) == "선택됨", "Reopening marks the current profile.");
            Press(Profile(first)); Pump();
            var monitor = Id<Button>(view, "GeuttunXLMonitor-" + displays[1].Id);
            Visible(monitor);
            Press(monitor); Pump();
            Check(store.Read().SelectedMonitorId == displays[1].Id && !footer.IsVisible &&
                AutomationProperties.GetItemStatus(Id<Button>(view, "GeuttunXLMonitor-" + displays[1].Id)) == "선택됨",
                "Choose a display by stable ID without a second row of text.");
            Capture(host, "xl-navigation.png");
            var frame = (Border)host.Template.FindName("Frame",host);
            var title = (Border)host.Template.FindName("TitleBar",host);
            var key = (Button)((UniformGrid)view.FindName("Keys")).Children[0];
            static bool Clear(Brush brush) => brush is SolidColorBrush { Color.A: 0 };
            if (!SystemParameters.HighContrast)
            {
                Check(host.HasXlFrame && Clear(frame.BorderBrush) && Clear(title.Background) && Clear(view.Background) &&
                    Clear(((Button)view.FindName("FindKey")).BorderBrush) && Clear(key.BorderBrush) && view.FindName("Chassis") == null,
                    "The XL title, deck, find button and keys share a borderless surface.");
                host.IsEditingLayout = true; Pump();
                Check(!Clear(frame.BorderBrush), "Layout editing still has a visible active outline.");
                host.IsEditingLayout = false; Pump();
                Check(Clear(frame.BorderBrush), "Leaving layout editing removes its temporary outline.");
            }
            var unchanged = File.ReadAllBytes(store.FilePath);
            void InspectMenu(ContextMenu menu, string capture)
            {
                if (!menu.IsOpen) menu.IsOpen = true;
                Pump(); menu.UpdateLayout();
                Check(menu.IsVisible && menu.ActualHeight > 35 && menu.Template.FindName("Surface", menu) is Border &&
                    menu.Items.OfType<MenuItem>().All(item => item.Style == host.FindResource("WidgetFlyoutItem")),
                    "Window, profile and keyboard menus use the launcher's menu surface.");
                Capture(menu, capture);
            }
            var windowMenu = host.ContextMenu!;
            windowMenu.PlacementTarget = host;
            InspectMenu(windowMenu, "xl-window-menu.png");
            var transparency = windowMenu.Items.OfType<MenuItem>().Single(m => AutomationProperties.GetAutomationId(m) == "WidgetTransparencyMenu");
            transparency.Focus();
            transparency.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(transparency)!, 0, Key.Right)
                { RoutedEvent = Keyboard.KeyDownEvent });
            Pump();
            Check(transparency.IsSubmenuOpen && transparency.Items.OfType<MenuItem>().Any(i => i.IsVisible && i.IsChecked),
                "Right opens the transparency submenu and the saved selection stays visible.");
            transparency.IsSubmenuOpen = false;
            windowMenu.IsOpen = false; Pump();
            Press(Id<Button>(Open(), "GeuttunXLProfileManage")); Pump();
            var profileMenu = view.ProfileActions;
            Check(host.XlCharacterPicker == null && profileMenu is { IsOpen:true }, "Management replaces the picker.");
            InspectMenu(profileMenu!, "xl-profile-menu.png");
            profileMenu!.IsOpen = false; Pump();
            key.ContextMenu!.PlacementTarget = key;
            InspectMenu(key.ContextMenu, "xl-key-menu.png");
            Check(key.ContextMenu.Items.OfType<MenuItem>().Any(i => i.InputGestureText == "F2" && i.IsVisible),
                "The dynamically rebuilt key menu keeps its edit gesture.");
            key.ContextMenu.IsOpen = false; Pump();
            host.Activate(); Pump();
            var menu = Open();
            Capture(menu, "xl-character.png");
            var stale = Id<Button>(menu, "XLCharacter-geuttun-rest");
            Press(Id<Button>(menu,"XLCharacter-geuttun-wave")); Pump();
            Check(placement.Window.XlCharacter == "geuttun-wave" && image.Source == QuickLauncherCompanion.Portrait("geuttun-wave"),
                "A pose survives serialization and updates the caption.");
            Press(stale); Pump();
            Check(writes == 1, "A detached picker must not rewrite a pose.");
            Capture(host, "xl-navigation-wave.png");
            Press(Id<Button>(Open(), "XLCharacter-none")); Pump();
            Check(gear.IsVisible && !image.IsVisible, "A hidden character keeps an accessible gear.");
            var gearMenu = Open();
            Check(Profile(work).IsVisible, "Hiding the character keeps profiles reachable from the gear.");
            Press(Id<Button>(gearMenu,"XLCharacter-geuttun-basic")); Pump();
            Check(!gear.IsVisible && image.IsVisible && placement.Window.XlCharacter == null,
                "The gear restores the default artwork without saving a redundant value.");
            Press(Id<Button>(Open(),"XLCharacterSettings")); Pump();
            Check(settings == 1 && writes == 3 && host.Title == "Private XL navigation" &&
                unchanged.SequenceEqual(File.ReadAllBytes(store.FilePath)), "Widget settings are still reachable and poses do not write xl.json.");

            host.Width = 364; host.Height = 349; Pump();
            Visible(face); Visible((Button)view.FindName("Edit"));
            Check(Grid.GetRow((Grid)view.FindName("XlPager")) == 0, "Narrow decks reclaim the old profile row.");
            Visible((Button)view.FindName("FindKey"));
            Open();
            Press(Profile(meeting)); Pump();
            Check(store.ActiveProfile(store.Read()) == meeting && host.XlCharacterPicker == null,
                "A narrow deck switches directly from the character without an overflow button.");
            Button DisplayChoice(string id) => Id<Button>(view, "GeuttunXLMonitor-" + id);
            var connected = displays;
            Check(view.FindName("MonitorChoices") == null, "No dropdown replaces monitor buttons.");
            foreach (var target in connected)
            {
                var chip = DisplayChoice(target.Id);
                Visible(chip);
                Check(chip.IsTabStop && chip.ActualWidth >= 32 && chip.ToolTip!.ToString()!.Contains(target.Label),
                    "Every compact screen button fits, exposes the full position and is keyboard reachable.");
            }
            Visible(DisplayChoice("auto"));
            var previous = DisplayChoice(connected[0].Id);
            var selectedId = connected[4].Id;
            Press(DisplayChoice(selectedId)); Pump();
            Check(store.Read().SelectedMonitorId == selectedId && AutomationProperties.GetItemStatus(DisplayChoice(selectedId)) == "선택됨",
                "A compact button selects exactly its own display.");
            Capture(host, "xl-navigation-compact.png");
            var beforeDetach = File.ReadAllBytes(store.FilePath);
            displays = connected[..4];
            view.RefreshScreens(); Pump();
            Press(previous); Pump();
            var notice = (TextBlock)view.FindName("ScreenNotice");
            Check(notice.IsVisible && !DisplayChoice(selectedId).IsEnabled &&
                beforeDetach.SequenceEqual(File.ReadAllBytes(store.FilePath)), "Disconnect and stale clicks leave the saved screen intact.");
            Capture(host, "xl-monitor-offline.png");
            displays = connected.Reverse().ToArray();
            view.RefreshScreens(); Pump();
            Check(!notice.IsVisible && DisplayChoice(selectedId).IsEnabled &&
                AutomationProperties.GetItemStatus(DisplayChoice(selectedId)) == "선택됨" &&
                beforeDetach.SequenceEqual(File.ReadAllBytes(store.FilePath)), "Reordered screens reconnect by ID without saving.");
            Press(DisplayChoice("auto")); Pump();
            Check(store.Read().SelectedMonitorId == null && AutomationProperties.GetItemStatus(DisplayChoice("auto")) == "선택됨",
                "The automatic button clears the explicit target.");
            displays = Enumerable.Range(1, 18).Select(i => new WindowsLaunchMonitor.Display(
                i.ToString("X32"), "monitor" + i, i + " · 화면", i, i == 1)).ToArray();
            view.RefreshScreens(); Pump();
            var viewport = (ScrollViewer)view.FindName("MonitorViewport");
            Check(viewport.ScrollableHeight > 0 && viewport.ActualHeight <= 65, "Large topologies keep the deck usable.");
            var lastDisplay = DisplayChoice(displays[^1].Id);
            lastDisplay.Focus(); Pump();
            Visible(lastDisplay);
            Press(lastDisplay); Pump();
            Check(store.Read().SelectedMonitorId == displays[^1].Id, "Last wrapped monitor is reachable by keyboard.");
            displays = connected;
            view.RefreshScreens(); Pump();
            Press(DisplayChoice("auto")); Pump();
            Console.WriteLine("PASS XL compact monitor buttons: five displays, exact selection, detached target, stale click, reordering and automatic.");

            Open();
            var selection = Profile(meeting);
            Check(selection.ActualWidth >= 90 && AutomationProperties.GetName(selection).Contains("회의와 화면 공유"),
                "Names stay accessible at the smallest window width.");
            selection.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(selection)!, 0, Key.Escape)
                { RoutedEvent = Keyboard.PreviewKeyDownEvent });
            Pump();
            Check(host.XlCharacterPicker == null && store.ActiveProfile(store.Read()) == meeting, "Esc closes without switching.");
            themes.Apply(WidgetTheme.Paper); Pump();
            Capture(host, "xl-paper.png");
            themes.UpdateSystemColors(new WidgetSystemColors(Colors.Black, Colors.White, Colors.Black, Colors.Yellow, Colors.Black));
            Pump();
            Check(!Clear(frame.BorderBrush) && !Clear(((Button)view.FindName("FindKey")).BorderBrush) && !Clear(key.BorderBrush),
                "High contrast restores visible controls without replacing the window.");
            themes.Apply(WidgetTheme.NeonGlass); Pump();
            Console.WriteLine("PASS XL flat frame, editing and high contrast edges, launcher-style flyouts, keyboard submenu and compact list.");
            Console.WriteLine("PASS XL character profiles, stale choices, Esc, selected monitor, idle footer, title poses, hidden gear, settings and stale guard.");
        }
        finally { host.Close(); Pump(); }
    }
}
