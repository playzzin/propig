using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using ProPig.Habits;

// Same workload before and after a change. The desktop is private, all inputs are
// routed WPF events, and the only registered action goes to an in-memory recorder.
internal static class DeckProductChecks
{
    internal static bool TryRun(string[] args)
    {
        if (args is not ["--deck-benchmark" or "--deck-benchmark-child" or
            "--deck-artwork-benchmark" or "--deck-artwork-benchmark-child"]) return false;
        try
        {
            bool images = args[0].StartsWith("--deck-artwork", StringComparison.Ordinal);
            if (!args[0].EndsWith("-child", StringComparison.Ordinal))
                DesktopLayerChecks.RunOnFixtureDesktop(args[0] + "-child", images ? 600000u : 240000u);
            else DesktopLayerChecks.RunSta(() => Benchmark(images));
        }
        catch (Exception failure)
        {
            Console.Error.WriteLine(failure);
            Environment.ExitCode = 1;
        }
        return true;
    }

    private static string[] LoadPictures()
    {
        // Embedded assets only. One page has 50 distinct thumbnails, the second
        // reuses the five larger portraits. Never read a personal profile.
        List<string> result = [];
        void Add(Stream stream)
        {
            using (stream)
            using (var data = new MemoryStream())
            {
                stream.CopyTo(data);
                result.Add(GeuttunDeckArtwork.Import(data));
            }
        }
        void AddResource(string resource) => Add(Application.GetResourceStream(
            new Uri($"pack://application:,,,/ProPig.Habits;component/Assets/{resource}.png"))!.Stream);
        foreach (var pose in new[] { "basic", "wave", "think", "rest", "cheer" }) AddResource("Launcher/geuttun-" + pose);
        var app = typeof(GeuttunDeckView).Assembly;
        foreach (var resource in app.GetManifestResourceNames().Order(StringComparer.Ordinal))
            if (resource.StartsWith("MiraBox.Codex.", StringComparison.Ordinal) && resource.EndsWith(".png", StringComparison.Ordinal))
                Add(app.GetManifestResourceStream(resource)!);
        foreach (var name in new[] { "clear-day", "clear-night", "fog", "hail", "not-available", "overcast", "partly-cloudy-day",
            "partly-cloudy-night", "rain", "sleet", "snow", "thunderstorms-rain", "wind" }) AddResource("Weather/" + name);
        AddResource("ProPig");
        foreach (var source in new[] { "google", "propig", "youtube" }) AddResource($"MiraBox/{source}-frames");
        var unique = result.Distinct(StringComparer.Ordinal).Take(50).ToArray();
        if (unique.Length != 50) throw new InvalidOperationException($"Expected 50 distinct pictures, found {unique.Length}.");
        return unique;
    }

    private static void Benchmark(bool images)
    {
        if (!DesktopLayerChecks.OnFixtureDesktop()) throw new InvalidOperationException("Private desktop required.");
        HabitApp.EnablePerMonitorDpi();
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary
            { Source = new Uri("pack://application:,,,/ProPig.Habits;component/HabitTheme.xaml") });
        _ = new WidgetThemeResources(app);
        var root = Directory.CreateTempSubdirectory("geuttun-bench-");
        var host = new Window { Width = 1200, Height = 690, ShowInTaskbar = false, ShowActivated = false };
        try
        {
            int actions = 0, wrong = 0;
            string expected = "";
            string Activate(string target, Func<bool> current)
            {
                if (!current() || target != expected) wrong++;
                actions++;
                return "✓ 모의 전환";
            }
            var store = new GeuttunDeckStore(root.FullName, null, GeuttunDeckKind.XL)
            {
                ToggleAudio = Activate, ControlMedia = Activate
            };
            var first = store.AddPage("웹앱").ActivePageId;
            var second = store.AddPage("웹앱 2").ActivePageId;
            var profile = store.ActiveProfile(store.Read());
            store.SetGrid(profile, new(10, 5));
            string[] pictures = images ? LoadPictures() : [];
            string Target(int i) => images ? GeuttunDeckMedia.All[i % GeuttunDeckMedia.All.Count].Id : i % 2 == 0 ? "mic" : "speaker";
            foreach (var id in new[] { second, first })
            {
                store.SelectPage(id);
                var changes = Enumerable.Range(0, 50).Select(i => new GeuttunDeckSlotChange(i, null,
                    new GeuttunDeckKey($"{(id == first ? "업무" : "도구")} {i+1}", images ? "media" : "audio", Target(i),
                        i % 2 == 0 ? "#24555B" : "#40586A", "globe",
                        images ? pictures[id == first ? i : i % 5] : null))).ToArray();
                store.ApplySlotChanges(profile, id, changes);
            }

            static void Unexpected(string target) => throw new InvalidOperationException("Unexpected dispatch " + target);
            var deck = new GeuttunDeckView(store, () => true, Unexpected, new GeuttunDeckLauncher(start: _ => Unexpected("process")));
            host.Content = deck;
            host.Show();
            var keys = (UniformGrid)deck.FindName("Keys");
            void Drain() => host.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Drain();
            if (keys.Children.Count != 50 || !keys.IsVisible) throw new InvalidOperationException("Expected 50 real buttons.");
            if (images)
            {
                Console.WriteLine($"INFO 2 pages, 100 embedded pictures, {pictures.Length} distinct assets, {new FileInfo(store.FilePath).Length} bytes.");
                GeuttunDeckEditorFlowChecks.Capture(deck, "deck-artwork-workload.png");
            }
            void Reload(int i)
            {
                deck.ReloadProfiles();
                host.UpdateLayout();
            }
            void Turn(int i)
            {
                if (deck.TurnPageRemotely(i % 2 == 0 ? "next" : "previous") != "✓" ||
                    ((ComboBox)deck.FindName("Pages")).SelectedItem is not ComboBoxItem { Tag: string id } ||
                    id != (i % 2 == 0 ? second : first)) throw new InvalidOperationException($"Turn {i} failed.");
                var expectedName = i % 2 == 0 ? "도구 50" : "업무 50";
                if (!AutomationProperties.GetName(keys.Children[49]).Contains(expectedName, StringComparison.Ordinal))
                    throw new InvalidOperationException("A live key kept its previous accessible caption.");
                host.UpdateLayout();
            }
            void Tap(int i)
            {
                int slot = i * 17 % 50;
                expected = Target(slot);
                var key = (Button)keys.Children[slot];
                int before = actions;
                void MouseEvent(RoutedEvent route) => key.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,
                    Environment.TickCount, MouseButton.Left) { RoutedEvent = route, Source = key });
                MouseEvent(UIElement.PreviewMouseLeftButtonDownEvent);
                MouseEvent(UIElement.PreviewMouseLeftButtonUpEvent);
                key.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, key));
                if (actions != before + 1 || wrong != 0)
                    throw new InvalidOperationException($"Tap {i}, slot {slot}: {actions - before} activations, {wrong} wrong.");
                host.UpdateLayout();
            }

            for (var i = 0; i < 10; i++) { Reload(i); Turn(i); Tap(i); }
            Drain();
            actions = 0;
            // Report UI-thread work incl. synchronous storage and layout. Presentation
            // and compositor latency are intentionally outside each timed sample.
            void Measure(string name, int count, Action<int> run)
            {
                var ms = new double[count];
                using var process = Process.GetCurrentProcess();
                var live = GC.GetTotalMemory(true);
                var start = process.TotalProcessorTime;
                var allocated = GC.GetTotalAllocatedBytes(true);
                for (var i = 0; i < count; i++)
                {
                    var begin = Stopwatch.GetTimestamp();
                    run(i);
                    ms[i] = Stopwatch.GetElapsedTime(begin).TotalMilliseconds;
                    if (i % 10 == 9) Drain();
                }
                Drain();
                long bytes = GC.GetTotalAllocatedBytes(true) - allocated;
                var cpu = (process.TotalProcessorTime - start).TotalMilliseconds;
                var retained = GC.GetTotalMemory(true) - live;
                Array.Sort(ms);
                Console.WriteLine(FormattableString.Invariant(
                    $"BENCH {name} n={count} medianMs={ms[count/2]:F3} p95Ms={ms[(count*95-1)/100]:F3} cpuMs={cpu:F1} bytesPerOp={bytes/count} liveDelta={retained} handles={process.HandleCount}"));
            }
            // A no-op reload may rebuild every control on one version and none
            // on another. Compare the first image page changes before those 100
            // reloads as well, with the same ten warm-up turns on both versions.
            if (images) Measure("turnEarly", 100, Turn);
            Measure("reload", 100, Reload);
            Measure("turn", 100, Turn);
            if (store.Read().ActivePageId != first) throw new InvalidOperationException("Page turn round trip failed.");
            for (int i = 0; i < 200; i++) Tap(i);
            Drain();
            actions = 0;
            Measure("tap", 1000, Tap);
            if (images)
            {
                // Separate file validation/commit cost from work on the visual tree.
                Measure("read", 100, _ => store.Read());
                Measure("writePage", 100, i => store.SelectPage(i % 2 == 0 ? second : first));
            }
            if (actions != 1000 || wrong != 0 || store.Read().Pages.Single(p => p.Id == first).Keys.Count != 50)
                throw new InvalidOperationException("Saved keys or dispatch counts changed.");
            Console.WriteLine("PASS 100 reloads, 100 page turns, 1000 routed taps, 1000 expected actions. No external effects.");
        }
        finally
        {
            host.Close();
            app.Shutdown();
            root.Delete(recursive: true);
        }
    }
}
