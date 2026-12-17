using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ProPig.Habits;

// This exact fixture also runs against the pre-change application. No OS
// launch, system input, external clipboard, web request or global shortcut.
internal static class LauncherProductChecks
{
    internal static bool TryRun(string[] args)
    {
        if (args is ["--launcher-workload"]) DesktopLayerChecks.RunOnFixtureDesktop("--launcher-workload-child", 900000);
        else if (args is ["--launcher-workload-child"]) DesktopLayerChecks.RunSta(Workload);
        else return false;
        return true;
    }

    private static void Need(bool ok, string reason)
    {
        if (!ok) throw new InvalidOperationException(reason);
    }

    private static IEnumerable<Button> Children(DependencyObject parent)
    {
        if (parent is Button button) yield return button;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            foreach (var child in Children(VisualTreeHelper.GetChild(parent, i))) yield return child;
    }

    private static void Workload()
    {
        Need(DesktopLayerChecks.OnFixtureDesktop(), "A private desktop is required.");
        HabitApp.EnablePerMonitorDpi();
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        app.Resources.MergedDictionaries.Add(new ResourceDictionary
            { Source = new Uri("pack://application:,,,/ProPig.Habits;component/HabitTheme.xaml") });
        _ = new WidgetThemeResources(app);
        var temp = Directory.CreateTempSubdirectory("geuttun-dock-bench-");
        var window = new Window { Width = 440, Height = 490, ShowInTaskbar = false };
        try
        {
            using var process = Process.GetCurrentProcess();
            var store = new QuickLauncherStore(temp.FullName, "bench");
            var state = store.Read();
            string Address(int i) => $"https://example.org/test/{i}";
            for (int i = 0; i < 12; i++)
                state = store.Add(state.Revision, null, $"키 {i + 1}", [new($"바로가기 {i + 1}", "web", Address(i))]);
            var original = File.ReadAllBytes(store.FilePath);
            var calls = new ConcurrentQueue<string>();
            using var view = new QuickLauncherView(store, () => window.IsVisible,
                request => calls.Enqueue(request.FileName), _ => throw new InvalidOperationException());
            view.ConfigureDock(view.SetDockFolded, () => { }, () => { }, () => { }, () => { }, _ => { });
            window.Content = view;
            window.Show();
            void Drain() => window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Drain();
            var slots = state.Groups.Take(4).Select(group => Children(view).Single(button =>
                AutomationProperties.GetAutomationId(button) == "QuickLauncherRun-" + group.Id && button.IsVisible)).ToArray();
            void Tap(int index)
            {
                int position = index % slots.Length;
                var button = slots[position];
                if (!button.IsVisible || !button.IsEnabled) throw new InvalidOperationException($"Button {index} unavailable.");
                var frame = new DispatcherFrame();
                void OnEnabled(object sender, DependencyPropertyChangedEventArgs args)
                {
                    if (button.IsEnabled) frame.Continue = false;
                }
                button.IsEnabledChanged += OnEnabled;
                var timeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
                timeout.Tick += (_, _) => { timeout.Stop(); frame.Continue = false; };
                try
                {
                    void Click() => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, button));
                    Click();
                    Click(); // A duplicate routed event before the worker has completed.
                    if (!button.IsEnabled)
                    {
                        timeout.Start();
                        Dispatcher.PushFrame(frame);
                    }
                    Drain();
                    Need(button.IsEnabled && calls.TryDequeue(out var actual) && actual == Address(position) && calls.IsEmpty,
                        $"Unacknowledged, duplicate or wrong action at tap {index}.");
                }
                finally { timeout.Stop(); button.IsEnabledChanged -= OnEnabled; }
            }
            for (int i = 0; i < 20; i++) Tap(i);
            var ms = new double[1000];
            long live = GC.GetTotalMemory(true);
            long bytes = GC.GetTotalAllocatedBytes(true);
            var cpu = process.TotalProcessorTime;
            for (int i = 0; i < ms.Length; i++)
            {
                long start = Stopwatch.GetTimestamp();
                Tap(i);
                ms[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                if (i % 250 == 249) Console.WriteLine($"INFO {i+1} launcher taps completed.");
            }
            cpu = process.TotalProcessorTime - cpu;
            bytes = GC.GetTotalAllocatedBytes(true) - bytes;
            live = GC.GetTotalMemory(true) - live;
            Array.Sort(ms);
            process.Refresh();
            Console.WriteLine(FormattableString.Invariant(
                $"BENCH launcher n=1000 medianMs={ms[500]:F3} p95Ms={ms[949]:F3} cpuMs={cpu.TotalMilliseconds:F1} bytesPerOp={bytes/1000} liveDelta={live} handles={process.HandleCount}"));
            Need(calls.IsEmpty && original.SequenceEqual(File.ReadAllBytes(store.FilePath)), "The app wrote the profile during activation.");
            Console.WriteLine("PASS 1,000 launcher taps and 1,000 queued duplicates, 1,000 exact mock dispatches, no profile writes.");
        }
        finally { window.Close(); app.Shutdown(); temp.Delete(true); }
    }
}
