using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using ProPig.Habits;

internal static partial class GeuttunDeckEditorFlowChecks
{
    private static void CheckNavigationAndCharacter(string root)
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
        var host = new ProPigWindow("Private XL navigation", 962, 550, "그뚠xl") { Content = view, ShowInTaskbar = false };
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
        Button Profile(string id) => Id<Button>(view, "GeuttunXLProfile-" + id);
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
            var monitor = Id<Button>(view, "GeuttunXLMonitor-" + displays[1].Id);
            Visible(monitor);
            Press(monitor); Pump();
            Check(store.Read().SelectedMonitorId == displays[1].Id && !footer.IsVisible &&
                AutomationProperties.GetItemStatus(Id<Button>(view, "GeuttunXLMonitor-" + displays[1].Id)) == "선택됨",
                "Choose a display by stable ID without a second row of text.");
            Capture(host, "xl-navigation.png");
            var unchanged = File.ReadAllBytes(store.FilePath);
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
            var stale = Id<Button>(menu, "XLCharacter-geuttun-rest");
            Press(Id<Button>(menu,"XLCharacter-geuttun-wave")); Pump();
            Check(placement.Window.XlCharacter == "geuttun-wave" && image.Source == QuickLauncherCompanion.Portrait("geuttun-wave"),
                "A pose survives serialization and updates the caption.");
            Press(stale); Pump();
            Check(writes == 1, "A detached picker must not rewrite a pose.");
            Capture(host, "xl-navigation-wave.png");
            Press(Id<Button>(Open(), "XLCharacter-none")); Pump();
            Check(gear.IsVisible && !image.IsVisible, "A hidden character keeps an accessible gear.");
            Press(Id<Button>(Open(),"XLCharacter-geuttun-basic")); Pump();
            Check(!gear.IsVisible && image.IsVisible && placement.Window.XlCharacter == null,
                "The gear restores the default artwork without saving a redundant value.");
            Press(Id<Button>(Open(),"XLCharacterSettings")); Pump();
            Check(settings == 1 && writes == 3 && host.Title == "Private XL navigation" &&
                unchanged.SequenceEqual(File.ReadAllBytes(store.FilePath)), "Widget settings are still reachable and poses do not write xl.json.");

            host.Width = 364; host.Height = 349; Pump();
            Visible(Profile(first)); Visible(list); Visible((Button)view.FindName("Edit"));
            list.SelectedItem = list.Items.OfType<ComboBoxItem>().Single(item => Equals(item.Tag, meeting));
            Pump();
            Visible(Profile(meeting));
            Check(store.ActiveProfile(store.Read()) == meeting, "The overflow list reveals its selected profile.");
            Capture(host, "xl-navigation-compact.png");
            Console.WriteLine("PASS XL profile buttons and overflow, selected monitor, idle footer, title poses, hidden gear, settings and stale guard.");
        }
        finally { host.Close(); Pump(); }
    }
}
