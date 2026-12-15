using System.IO;
using System.Windows;
using System.Windows.Threading;
using ProPig.Habits;

// Physical Stream Dock keys reach the XL through propig-widgets:geuttun-xl/... commands.
internal static class GeuttunXLRemoteChecks
{
    internal static bool TryRun(string[] args)
    {
        if (args is ["--xl-remote"])
        {
            Parse();
            DesktopLayerChecks.RunOnFixtureDesktop("--xl-remote-child");
            Console.WriteLine("PASS XL remote commands: strict protocol parsing, summon and page targets, wrap-around and numbered pages, missing pages, and no turns while editing.");
            return true;
        }
        if (args is not ["--xl-remote-child"]) return false;
        DesktopLayerChecks.RunSta(View);
        return true;
    }

    private static void Parse()
    {
        string? Parsed(string uri) => PcWidgetWindows.FromCommandLine([uri]);
        foreach (var ok in new[] { "geuttun-xl/summon", "geuttun-xl/page/next", "geuttun-xl/page/previous", "geuttun-xl/page/1", "geuttun-xl/page/16" })
            Check(Parsed("propig-widgets:" + ok) == ok, $"{ok} is a valid command.");
        foreach (var bad in new[] { "geuttun-xl/page/0", "geuttun-xl/page/17", "geuttun-xl/page/01", "geuttun-xl/page/+2", "geuttun-xl/page/",
                     "geuttun-xl/page/next/x", "geuttun-xl/run", "geuttun-xl/summon/now", "GEUTTUN-XL/summon" })
            Check(Parsed("propig-widgets:" + bad) == null, $"{bad} is refused.");
        Check(Parsed("propig-widgets:geuttun-xl") == "geuttun-xl", "The plain XL widget id still opens the XL.");
    }

    private static void View()
    {
        Check(DesktopLayerChecks.OnFixtureDesktop(), "The remote check requires a private desktop.");
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/ProPig.Habits;component/HabitTheme.xaml")
        });
        _ = new WidgetThemeResources(app);
        var root = Directory.CreateTempSubdirectory("xl-remote-");
        try
        {
            var store = new GeuttunDeckStore(root.FullName, null, GeuttunDeckKind.XL);
            var first = store.Read().ActivePageId;
            var second = store.AddPage("둘째").ActivePageId;
            var third = store.AddPage("셋째").ActivePageId;
            store.SelectPage(first);
            var view = new GeuttunDeckView(store, () => true, _ => { });
            var host = new Window { Width = 1019, Height = 657, Content = view, ShowInTaskbar = false };
            string Active() => store.Read().ActivePageId;
            try
            {
                // A just-opened XL turns the page once its layout has loaded.
                Check(view.TurnPageRemotely("3") == "", "A view that has not loaded queues the page command.");
                host.Show();
                Pump();
                Check(Active() == store.Read().Pages[2].Id, "The queued page command runs after the view loads.");
                store.SelectPage(first);
                view.ReloadProfiles();
                Pump();
                var count = store.Read().Pages.Count;
                Check(view.TurnPageRemotely("next") == "✓" && Active() == store.Read().Pages[1].Id, "next turns one page forward.");
                view.TurnPageRemotely(count.ToString());
                Pump();
                Check(Active() == store.Read().Pages[^1].Id, "A page number selects that page.");
                view.TurnPageRemotely("next");
                Pump();
                Check(Active() == store.Read().Pages[0].Id, "next wraps from the last page to the first.");
                view.TurnPageRemotely("previous");
                Pump();
                Check(Active() == store.Read().Pages[^1].Id, "previous wraps from the first page to the last.");
                Check(view.TurnPageRemotely((count + 1).ToString()).StartsWith('!') && Active() == store.Read().Pages[^1].Id,
                    "A missing page number is reported and changes nothing.");
                view.OpenEditor();
                Pump();
                var before = Active();
                Check(view.TurnPageRemotely("next").StartsWith('!') && Active() == before, "Key editing never turns the page from outside.");
                Check(second != third, "Fixture pages are distinct.");
            }
            finally { host.Close(); }
        }
        finally
        {
            try { root.Delete(recursive: true); } catch (IOException) { }
        }
        app.Shutdown();
    }

    private static void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}
