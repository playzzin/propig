using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using ProPig.Habits;

internal static class WidgetCatalogComfortChecks
{
    internal static bool TryRun(string[] args)
    {
        if (args is ["--widget-catalog-comfort"]) Run();
        else if (args is ["--widget-catalog-comfort-child"]) DesktopLayerChecks.RunSta(Exercise);
        else return false;
        return true;
    }
    internal static void Run() => DesktopLayerChecks.RunOnFixtureDesktop("--widget-catalog-comfort-child");
    private static void Exercise()
    {
        Check(DesktopLayerChecks.OnFixtureDesktop(), "Requires a private desktop");
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new() { Source = new Uri("pack://application:,,,/ProPig.Habits;component/HabitTheme.xaml") });
        _ = new WidgetThemeResources(app);
        var entries = LegacyWidgetFixtures.Catalog.Listed.Append(WidgetEntry.DetachedMemo).ToArray();
        foreach (var entry in entries)
        {
            var window = new ProPigWindow("Fixture", 290, 300);
            try
            {
                if (entry.Surface == DesktopSurface.QuickLauncher) window.UseLauncherDock();
                window.UseWidgetFrame();
                WidgetSettingsTab? chosen = null;
                window.AddWidgetMenu(entry, () => {}, target => chosen = target, () => {}, () => {}, _ => {}, () => [], () => {}, _ => {});
                var menu = window.BuildWidgetTransparencyMenu();
                var advanced = menu.Items.OfType<MenuItem>().Single(i => AutomationProperties.GetAutomationId(i) == "WidgetOpenAppearance");
                advanced.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Check(chosen == WidgetSettingsTab.Appearance && menu.IsEnabled, $"Appearance route missing on {entry.Id}");
            }
            finally { window.Close(); }
        }
        var ids = entries.Select(e => e.Id).ToArray();
        var f = Directory.CreateTempSubdirectory("propig-copy-look-");
        try
        {
            var store = new WidgetLayoutStore(f.FullName, null);
            var baseOptions = new WidgetWindowOptions(AlwaysOnTop:true, HideFromTaskbar:true, LockPosition:true,
                Backdrop:WidgetBackdrop.Mica, ClickThrough:true, DimOnHover:true, HideHeaderCharacter:true, CompactRecords:false);
            store.ReadOrUpdate(layout =>
            {
                foreach (var id in ids)
                {
                    var p = layout.Placement(id);
                    p.Window = baseOptions; p.Width = 343; p.Left = -500; p.ScalePercent = 125; p.SetVisible("some-part", false);
                }
                layout.Placement("clock").Window = new(OpacityPercent:70, ClearWhenActive:true);
            });
            Dictionary<string,WidgetAppearanceCopy.Change> previous = new();
            store.ReadOrUpdate(layout => previous = WidgetAppearanceCopy.Apply(layout, "clock", ids.Concat(ids)));
            Check(previous.Count == ids.Length-1 && !previous.ContainsKey("clock"), "Apply each chosen widget once and exclude the source.");
            var reopened = new WidgetLayoutStore(f.FullName, null).ReadOrUpdate();
            foreach (var id in ids.Where(x => x != "clock"))
            {
                var p = reopened.Placement(id);
                Check(p.Window == (baseOptions with { OpacityPercent=70, ClearWhenActive=true, Backdrop=WidgetBackdrop.Solid }) &&
                    p.Width==343 && p.Left==-500 && p.ScalePercent==125 && !p.IsVisible("some-part"), "Only the stated appearance fields may change.");
            }
            var remote = new DesktopLayout { PlacementOwner = "fixture" };
            remote.Placements["usage"] = new() { Window=baseOptions };
            remote.SetRemotePlacement("fixture", "usage", new() { Window=baseOptions });
            remote.Placement("clock").Window = new(OpacityPercent:70);
            var remoteChange = WidgetAppearanceCopy.Apply(remote, "clock", ["usage"]);
            WidgetAppearanceCopy.Undo(remote, remoteChange, new HashSet<string>{"usage"});
            Check(remote.Placement("usage").Window==baseOptions && remote.Placements["usage"].Window==baseOptions, "Undo respects a saved monitor/account placement override.");
            reopened.Placement("system").Window = reopened.Placement("system").Window with {OpacityPercent=55};
            reopened.Placement("usage").Window = reopened.Placement("usage").Window with {AlwaysOnTop=false};
            var restored = WidgetAppearanceCopy.Undo(reopened, previous, ids.Where(x=>x!="memo-note").ToHashSet());
            Check(!restored.Contains("system") && !restored.Contains("memo-note") && reopened.Placement("system").Window.OpacityPercent==55 &&
                reopened.Placement("usage").Window==(baseOptions with {AlwaysOnTop=false}), "Undo preserves later edits, unrelated changes and a closed note.");
        }
        finally { f.Delete(true); }
        int applies=0, undoes=0;
        WidgetAppearanceTransfer service = new(() => [new("system","시스템 정보",true), new("market","증시",false)], ids =>
        {
            Check(ids.SequenceEqual(["system"]), "Open widgets shortcut must select only eligible open ones.");
            applies++; return new("적용했습니다.", () => { undoes++;return new("되돌렸습니다."); });
        });
        var copy=new WidgetAppearanceCopyPanel(service);
        var host=new Window { Content=copy,Width=340,Height=380 };
        try
        {
            host.Show(); copy.IsExpanded=true; host.UpdateLayout();
            var buttons=Descendants<Button>(copy).ToDictionary(AutomationProperties.GetAutomationId);
            void Click(string id) => buttons[id].RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Check(!buttons["WidgetCopyApply"].IsEnabled && !buttons["WidgetCopyUndo"].IsVisible,"No implicit target or write.");
            Click("WidgetCopySelectOpen"); Click("WidgetCopyApply"); host.UpdateLayout();
            Check(applies==1 && buttons["WidgetCopyUndo"].IsVisible,"Explicit apply offers undo.");
            Click("WidgetCopyUndo");
            Check(undoes==1 && !buttons["WidgetCopyUndo"].IsVisible,"Undo is scoped to the last successful apply.");
        }
        finally { host.Close(); app.Shutdown(); }
        Console.WriteLine($"PASS {entries.Length} desktop window types, appearance entry, atomic copy, disk restore, guarded undo and explicit selection.");
    }
    private static IEnumerable<T> Descendants<T>(DependencyObject node) where T : DependencyObject
    {
        if (node is T item && !string.IsNullOrEmpty(AutomationProperties.GetAutomationId(item))) yield return item;
        for (var i=0;i<VisualTreeHelper.GetChildrenCount(node);i++)
            foreach(var child in Descendants<T>(VisualTreeHelper.GetChild(node,i))) yield return child;
    }
    private static void Check(bool value, string message) { if(!value) throw new InvalidDataException(message); }
}
