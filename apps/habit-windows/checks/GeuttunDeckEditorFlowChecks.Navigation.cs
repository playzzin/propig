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
        var displays = new[] { "1 · 왼쪽", "2 · 기본", "3 · 오른쪽", "4 · 아래 왼쪽", "5 · 아래", "6 · 아래 오른쪽" }
            .Select((label,i) => new WindowsLaunchMonitor.Display(new string((char)('1'+i),32),"test"+i,label,i+1,i==1)).ToArray();
        var connected = displays;
        var view = new GeuttunDeckView(store, () => true, _ => throw new InvalidOperationException(),
            new GeuttunDeckLauncher(new WindowsLaunchMonitor(() => connected), _ => throw new InvalidOperationException()));
        var placement = new DesktopWidgetPlacement();
        var host = new ProPigWindow("Private XL navigation", 962, 550, "그뚠뎃") { Content = view, ShowInTaskbar = false };
        host.UseWidgetFrame();
        int settings = 0, writes = 0, launcher = 0, manager = 0;
        Size resized = default;
        host.AddWidgetAction("그뚠 런처 열기", () => launcher++, "\uE8FD");
        void ToggleLock()
        {
            placement.Window = placement.Window with { LockPosition = !placement.Window.LockPosition };
            host.ApplyPresentation(placement);
        }
        host.AddWidgetMenu(WidgetEntry.ForSurface(DesktopSurface.GeuttunXL), () => manager++, _ => settings++,
            () => {}, ToggleLock, size => resized = size, () => [], () => {}, change =>
            {
                writes++;
                placement.Window = change(placement.Window);
                placement = JsonSerializer.Deserialize<DesktopWidgetPlacement>(JsonSerializer.Serialize(placement))!;
                host.ApplyPresentation(placement);
            });
        host.ApplyPresentation(placement);
        Button Profile(string id) => Id<Button>(view, "GeuttunXLProfile-" + id);
        Button Screen(int number) => Id<Button>(view, "GeuttunXLMonitor-" + (number == 0 ? "auto" : displays[number - 1].Id));
        var monitorChips = (Panel)view.FindName("MonitorChips");
        void CheckDisplayButtons(bool compact)
        {
            Check(monitorChips.Children.Count == 7 && view.FindName("MonitorChoices") == null,
                "Automatic and six displays are direct buttons, with no display dropdown.");
            for (int i = 0; i <= displays.Length; i++)
            {
                var button = Screen(i);
                Visible(button);
                string label = i == 0 ? "자동" : displays[i - 1].Label;
                Check(button.ActualWidth >= 28 && button.ActualHeight >= 27 &&
                    button.Content is TextBlock text && text.Text == (compact && i > 0 ? i.ToString() : label) &&
                    ((string)button.ToolTip).Contains(label) && AutomationProperties.GetName(button).Contains(label),
                    $"Screen {i} has a usable target, full tooltip and accessible name.");
            }
            Check(((string)Screen(2).ToolTip).Contains("주 화면"), "The primary screen is identifiable by tooltip.");
        }
        void Visible(FrameworkElement control)
        {
            var bounds = control.TransformToAncestor(host).TransformBounds(new Rect(control.RenderSize));
            Check(control.IsVisible && bounds.Width > 14 && bounds.Left >= -1 && bounds.Right <= host.ActualWidth + 1 &&
                bounds.Top >= -1 && bounds.Bottom <= host.ActualHeight + 1, "XL control is clipped: " + control.Name);
        }
        try
        {
            host.Show(); host.Activate(); Pump();
            var list = (ComboBox)view.FindName("XlProfiles");
            var footer = (DockPanel)view.FindName("Footer");
            Check(!footer.IsVisible && !list.IsVisible, "No resting instructions or duplicate list.");
            Visible(Profile(first)); Visible(Profile(work)); Visible(Profile(meeting));
            Press(Profile(work)); Pump();
            Check(store.ActiveProfile(store.Read()) == work &&
                AutomationProperties.GetItemStatus(Profile(work)) == "선택됨", "A profile button switches and marks the selection.");
            Press(Profile(first)); Pump();
            Check(!monitorChips.IsVisible, "A collapsed picker keeps monitor choices off the resting surface.");
            Press((Button)view.FindName("ScreenToggle")); Pump();
            CheckDisplayButtons(compact: false);
            var monitor = Screen(2);
            Visible(monitor);
            Press(monitor); Pump();
            Check(store.Read().SelectedMonitorId == displays[1].Id && !footer.IsVisible &&
                AutomationProperties.GetItemStatus(Id<Button>(view, "GeuttunXLMonitor-" + displays[1].Id)) == "선택됨",
                "Choose a display by stable ID without a second row of text.");
            Capture(host, "xl-navigation.png");
            CheckDeckFullscreen(host, view, store);
            var frame = (Border)host.Template.FindName("Frame",host);
            var title = (Border)host.Template.FindName("TitleBar",host);
            var key = (Button)((UniformGrid)view.FindName("Keys")).Children[0];
            static bool Clear(Brush brush) => brush is SolidColorBrush { Color.A: 0 };
            if (!SystemParameters.HighContrast)
            {
                Check(host.HasXlFrame && Clear(frame.BorderBrush) && Clear(title.Background) && Clear(view.Background) &&
                    Clear(Profile(first).BorderBrush) && Clear(key.BorderBrush) && view.FindName("Chassis") == null,
                    "The XL title, deck, active profile and keys share a borderless surface.");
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
                var style = ReferenceEquals(menu, host.ContextMenu) ? "DeckMenuKey" : "WidgetFlyoutItem";
                Check(menu.IsVisible && menu.ActualHeight > 35 && menu.Template.FindName("Surface", menu) is Border &&
                    menu.Items.OfType<MenuItem>().All(item => item.Style == host.FindResource(style)),
                    "Only the deck caption menu uses the settings key layout.");
                Capture(menu, capture);
            }
            var windowMenu = host.ContextMenu!;
            windowMenu.PlacementTarget = host;
            InspectMenu(windowMenu, "xl-window-menu.png");
            var keys = windowMenu.Items.OfType<MenuItem>().ToArray();
            Check(keys.Select(item => item.Header).SequenceEqual(new[] {
                "창 크기", "불투명도", "이동·크기 잠금", "그뚠 런처 열기", "위젯 관리", "전체 설정" }) &&
                keys.All(item => item.IsVisible && item.ActualWidth >= 88 && item.ActualHeight >= 70 && item.Icon is TextBlock) &&
                keys.Select(item => item.TranslatePoint(new Point(), windowMenu).Y).Distinct().Count() == 2,
                "Six settings keys in two rows, without duplicating the title bar and key editor.");
            Check(AutomationProperties.GetItemStatus(keys[0]).Contains('×') &&
                AutomationProperties.GetItemStatus(keys[1]) == "100%" && AutomationProperties.GetItemStatus(keys[2]) == "꺼짐",
                "Dimensions, transparency and lock state are readable before editing.");
            var transparency = windowMenu.Items.OfType<MenuItem>().Single(m => AutomationProperties.GetAutomationId(m) == "WidgetTransparencyMenu");
            Check(transparency.Items.Cast<MenuItem>().Select(item => item.Header)
                .SequenceEqual(ProPigWindow.OpacityStops.Select(level => $"{level}%")),
                "The deck submenu only lists levels, matching the appearance tab.");
            transparency.Focus();
            transparency.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(transparency)!, 0, Key.Right)
                { RoutedEvent = Keyboard.KeyDownEvent });
            Pump();
            Check(transparency.IsSubmenuOpen && transparency.Items.OfType<MenuItem>().Any(i => i.IsVisible && i.IsChecked),
                "Right opens the transparency submenu and the saved selection stays visible.");
            void InspectChoices(MenuItem key, string capture)
            {
                var panel = (FrameworkElement)((Popup)key.Template.FindName("PART_Popup", key)).Child;
                var strip = new Rect(panel.PointToScreen(new()), panel.PointToScreen(new(panel.ActualWidth, panel.ActualHeight)));
                var top = keys[2].PointToScreen(new(0, keys[2].ActualHeight));
                var bottom = keys[3].PointToScreen(new());
                Check(strip.Top >= top.Y - 2 && strip.Bottom <= bottom.Y + 2 &&
                    strip.Left <= bottom.X + 2 && key.Items.OfType<MenuItem>().All(item =>
                        item.ActualWidth >= 64 && item.ActualHeight >= 32 && strip.Contains(item.PointToScreen(new(item.ActualWidth / 2, item.ActualHeight / 2)))),
                    "Choices open between the two rows without covering a neighbouring key.");
                Capture(panel, capture);
            }
            InspectChoices(transparency, "xl-transparency.png");
            transparency.IsSubmenuOpen = false;
            Pump();
            keys[0].Focus();
            keys[0].IsSubmenuOpen = true;
            Pump();
            InspectChoices(keys[0], "xl-sizes.png");
            keys[0].IsSubmenuOpen = false;
            windowMenu.IsOpen = false; Pump();
            void Choose(MenuItem item) => item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, item));
            Choose((MenuItem)keys[0].Items[0]);
            Choose(keys[3]);
            Choose(keys[4]);
            Choose(keys[5]);
            Check(resized == WidgetPresentation.Sizes(WidgetEntry.ById("geuttun-xl")!)[0].Size &&
                launcher == 1 && manager == 1 && settings == 1, "The settings keys route to their original commands once.");
            Choose((MenuItem)transparency.Items[2]);
            Choose(keys[2]); Pump();
            windowMenu.PlacementTarget = host;
            InspectMenu(windowMenu, "xl-window-locked.png");
            Check(!keys[0].IsEnabled && keys[2].IsChecked && AutomationProperties.GetItemStatus(keys[1]) == "70%" &&
                AutomationProperties.GetItemStatus(keys[2]) == "켜짐", "Reopen refreshes the real lock and transparency.");
            windowMenu.IsOpen = false;
            Choose(keys[2]);
            Choose((MenuItem)transparency.Items[0]); Pump();
            Check(!host.IsLayoutLocked && placement.Window.OpacityPercent == 100 && writes == 2, "Both quick edits can be reverted.");
            var beforePoses = writes;
            var profileMenu = (Button)view.FindName("ProfileMenu");
            Press(profileMenu); Pump();
            InspectMenu(profileMenu.ContextMenu!, "xl-profile-menu.png");
            profileMenu.ContextMenu!.IsOpen = false; Pump();
            key.ContextMenu!.PlacementTarget = key;
            InspectMenu(key.ContextMenu, "xl-key-menu.png");
            Check(key.ContextMenu.Items.OfType<MenuItem>().Any(i => i.InputGestureText == "F2" && i.IsVisible),
                "The dynamically rebuilt key menu keeps its edit gesture.");
            key.ContextMenu.IsOpen = false; Pump();
            host.Activate(); Pump();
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
            var menu = Open();
            Capture(menu, "xl-character.png");
            var shortcuts = Visuals<Button>(menu).Select(AutomationProperties.GetAutomationId)
                .Where(id => id.StartsWith("Deck")).OrderBy(id => id, StringComparer.Ordinal);
            Check(Visuals<Button>(menu).Count(b => AutomationProperties.GetAutomationId(b).StartsWith("XLCharacter-")) == 6 &&
                !Visuals<DeckPreferences>(menu).Any() && shortcuts.SequenceEqual(["DeckFaceFind", "DeckFaceOptions"]),
                "The character picker must have six poses and exactly two shortcuts, without embedding the settings panel.");
            var stale = Id<Button>(menu, "XLCharacter-geuttun-rest");
            Press(Id<Button>(menu,"XLCharacter-geuttun-wave")); Pump();
            Check(placement.Window.XlCharacter == "geuttun-wave" && image.Source == QuickLauncherCompanion.Portrait("geuttun-wave"),
                "A pose survives serialization and updates the caption.");
            Press(stale); Pump();
            Check(writes == beforePoses + 1, "A detached picker must not rewrite a pose.");
            Capture(host, "xl-navigation-wave.png");
            Press(Id<Button>(Open(), "XLCharacter-none")); Pump();
            Check(gear.IsVisible && !image.IsVisible, "A hidden character keeps an accessible gear.");
            Press(Id<Button>(Open(),"XLCharacter-geuttun-basic")); Pump();
            Check(!gear.IsVisible && image.IsVisible && placement.Window.XlCharacter == null,
                "The gear restores the default artwork without saving a redundant value.");
            placement.SetVisible(WidgetPresentation.Toolbar, false);
            host.ApplyPresentation(placement); Pump();
            Press(Id<Button>(Open(), "XLCharacterSettings")); Pump();
            placement.SetVisible(WidgetPresentation.Toolbar, true);
            host.ApplyPresentation(placement); Pump();
            Check(settings == 2 && writes == beforePoses + 3 && host.Title == "Private XL navigation" &&
                unchanged.SequenceEqual(File.ReadAllBytes(store.FilePath)), "Widget settings are still reachable and poses do not write xl.json.");

            host.Width = 364; host.Height = 349; Pump();
            CheckDisplayButtons(compact: true);
            Press(Screen(6)); Pump();
            Check(store.Read().SelectedMonitorId == displays[5].Id && AutomationProperties.GetItemStatus(Screen(6)) == "선택됨",
                "The last compact display button saves the intended monitor.");
            Press(Screen(0)); Pump();
            Check(store.Read().SelectedMonitorId == null && AutomationProperties.GetItemStatus(Screen(0)) == "선택됨",
                "The automatic button clears a saved monitor.");
            Press(Screen(2)); Pump();
            Visible((Button)host.Template.FindName("DeckFullscreenButton", host));
            Visible(Profile(first)); Visible(list); Visible((Button)view.FindName("Edit"));
            list.SelectedItem = list.Items.OfType<ComboBoxItem>().Single(item => Equals(item.Tag, meeting));
            Pump();
            Visible(Profile(meeting));
            Check(store.ActiveProfile(store.Read()) == meeting, "The overflow list reveals its selected profile.");
            Capture(host, "xl-navigation-compact.png");
            list.IsDropDownOpen = true; Pump();
            var popup = (Popup)list.Template.FindName("PART_Popup", list);
            Check(popup.IsOpen && list.Items.OfType<ComboBoxItem>().All(i => i.IsVisible && i.ActualWidth >= 140),
                "Narrow navigation opens a list wide enough for the profile names.");
            list.IsDropDownOpen = false; Pump();
            themes.Apply(WidgetTheme.Paper); Pump();
            Capture(host, "xl-paper.png");
            windowMenu.PlacementTarget = host;
            InspectMenu(windowMenu, "xl-menu-paper.png");
            Check(keys[0].IsEnabled && windowMenu.ActualWidth < host.ActualWidth, "Menu fits the compact window after unlocking.");
            windowMenu.IsOpen = false; Pump();
            themes.UpdateSystemColors(new WidgetSystemColors(Colors.Black, Colors.White, Colors.Black, Colors.Yellow, Colors.Black));
            Pump();
            Check(!Clear(frame.BorderBrush) && !Clear(Profile(meeting).BorderBrush) && !Clear(key.BorderBrush),
                "High contrast restores visible controls without replacing the window.");
            windowMenu.PlacementTarget = host;
            InspectMenu(windowMenu, "xl-menu-contrast.png");
            windowMenu.IsOpen = false; Pump();
            themes.Apply(WidgetTheme.NeonGlass); Pump();
            store.SelectProfile(first);
            store.RemoveProfile(work);
            store.RemoveProfile(meeting);
            store.SetMonitor(displays[5].Id);
            var single = File.ReadAllBytes(store.FilePath);
            var rail = (DockPanel)view.FindName("ProfileRail");
            var notice = (TextBlock)view.FindName("ScreenNotice");
            host.Content = null; Pump();
            connected = displays[..5];
            host.Content = view; Pump();
            Check(!rail.IsVisible && notice.IsVisible && notice.Text.Contains("분리") && monitorChips.Children.Count == 6 &&
                monitorChips.Children.OfType<Button>().All(b => AutomationProperties.GetItemStatus(b) == "") &&
                single.SequenceEqual(File.ReadAllBytes(store.FilePath)),
                "An absent display leaves the saved target intact and does not mark automatic as selected.");
            host.Content = null; Pump();
            connected = displays;
            host.Content = view; Pump();
            Check(!notice.IsVisible && AutomationProperties.GetItemStatus(Screen(6)) == "선택됨" &&
                single.SequenceEqual(File.ReadAllBytes(store.FilePath)), "Reopening with the display connected restores its selection.");
            store.AddProfile("추가");
            view.ReloadProfiles(); Pump();
            Check(rail.IsVisible, "Adding a second profile reveals the switcher.");
            Console.WriteLine("PASS Six display buttons plus automatic, compact targets, character poses, one/many profiles and monitor reconnection.");
            Console.WriteLine("PASS Six caption settings keys, lock, opacity levels, keyboard, launcher, manager and full settings.");
            Console.WriteLine("PASS XL flat frame, editing and high contrast edges, launcher-style flyouts, keyboard submenu and compact list.");
            Console.WriteLine("PASS XL profile buttons and overflow, selected monitor, idle footer, title poses, hidden gear, settings and stale guard.");
        }
        finally { host.Close(); Pump(); }
    }
}
