using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using ProPig.Habits;

// A hide/show soak reuses its controls. This complementary test discards two
// native windows every cycle and checks that their managed views really die.
internal static class DeckLifecycleChecks
{
    internal static bool TryRun(string[] args)
    {
        if (args is ["--deck-lifecycle"]) DesktopLayerChecks.RunOnFixtureDesktop("--deck-lifecycle-child", 360000);
        else if (args is ["--deck-lifecycle-child"]) DesktopLayerChecks.RunSta(() => Check(false));
        else if (args is ["--deck-transitions"]) DesktopLayerChecks.RunOnFixtureDesktop("--deck-transitions-child");
        else if (args is ["--deck-transitions-child"]) DesktopLayerChecks.RunSta(() => Check(true));
        else return false;
        return true;
    }

    private static void Drain() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern nint SendMessage(nint window, int message, nint mode, nint data);

    private static void Transitions(GeuttunDeckStore library, Func<int> count)
    {
        var entry = WidgetEntry.ForSurface(DesktopSurface.GeuttunXL);
        var window = new ProPigWindow("절전 복귀 검사", 1090, 610, entry.Label);
        var deck = new GeuttunDeckView(library, () => window.IsVisible, _ => throw new InvalidOperationException());
        window.UseWidgetFrame();
        window.Content = deck;
        window.ApplyNativePresentation = deck.ApplyPresentation;
        window.AddWidgetMenu(entry, () => { }, _ => { }, () => { }, () => { }, _ => { }, () => [], () => { }, _ => { });
        try
        {
            window.Show();
            Drain();
            var handle = new WindowInteropHelper(window).Handle;
            if (handle == 0 || window.CurrentDeck != deck) throw new InvalidOperationException("Missing fixture window.");
            var grid = (UniformGrid)deck.FindName("Keys");
            var key = (Button)grid.Children[2];
            if (key.Margin.Left < 3 || key.ActualWidth < 88)
                throw new InvalidOperationException($"Initial layout kept a tiny-key inset: {key.Margin.Left} at {key.ActualWidth:F1}.");
            void MouseEvent(RoutedEvent route) => key.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,
                Environment.TickCount, MouseButton.Left) { RoutedEvent = route, Source = key });
            void Down() => MouseEvent(UIElement.PreviewMouseLeftButtonDownEvent);
            void Click() => key.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, key));
            void Up() { MouseEvent(UIElement.PreviewMouseLeftButtonUpEvent); Click(); }
            for (int i = 0; i < 20; i++)
            {
                // Address only our HWND on the fixture desktop. Do not change OS power, USB or display settings.
                Down();
                SendMessage(handle, 0x0218, 4, 0);
                Click();
                SendMessage(handle, 0x0218, i % 2 == 0 ? 18 : 7, 0);
                Up();
                if (count() != i || deck.IsEditing) throw new InvalidOperationException("Stale action across power transition.");
                Down();
                SendMessage(handle, 0x0219, 7, 0);
                Up();
                Down();
                SendMessage(handle, 0x007e, 32, (720 << 16) | 2560);
                Up();
                Drain();
                if (count() != i || deck.IsEditing) throw new InvalidOperationException("Stale action across USB or display change.");
                Down(); Up();
                if (count() != i + 1) throw new InvalidOperationException("First fresh tap after reconnect was lost.");
            }
            Console.WriteLine("PASS 20 synthetic power, USB and display bursts through one private HWND, no stale dispatches, 20 fresh taps.");
        }
        finally { window.Close(); }
    }

    private static void Check(bool transitions)
    {
        if (!DesktopLayerChecks.OnFixtureDesktop()) throw new InvalidOperationException();
        HabitApp.EnablePerMonitorDpi();
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        app.Resources.MergedDictionaries.Add(new ResourceDictionary
            { Source = new Uri("pack://application:,,,/ProPig.Habits;component/HabitTheme.xaml") });
        _ = new WidgetThemeResources(app);
        using var process = Process.GetCurrentProcess();
        var temp = Directory.CreateTempSubdirectory("geuttun-lifecycle-");
        try
        {
            var active = 0;
            var library = new GeuttunDeckStore(temp.FullName, null, GeuttunDeckKind.XL)
            {
                ToggleAudio = (target, valid) =>
                {
                    if (target != "mic" || !valid()) throw new InvalidOperationException("Wrong audio input.");
                    active++;
                    return "✓ 모의 전환";
                }
            };
            library.SetKey("home", 2, new("확인", "audio", "mic", "#24555B", "globe"));
            library.LinkedLauncher.Add(0, null, "작업", [new("테스트", "web", "https://example.org/unused")]);
            var original = File.ReadAllBytes(library.FilePath);
            if (transitions)
            {
                Transitions(library, () => active);
                if (!original.SequenceEqual(File.ReadAllBytes(library.FilePath))) throw new InvalidOperationException("Power event wrote profile.");
                return;
            }
            var decks = new List<WeakReference>();
            var launchers = new List<WeakReference>();
            var clock = Stopwatch.StartNew();
            for (int i = 1; i <= 100; i++)
            {
                RunOnce(library, decks, launchers);
                Drain();
                if (app.Windows.Count != 0 || active != i)
                    throw new InvalidOperationException($"Iteration {i} left {app.Windows.Count} windows or dispatched {active} times.");
                if (i == 1 || i % 25 == 0)
                {
                    Collect();
                    process.Refresh();
                    Console.WriteLine($"LIFE n={i} retainedDecks={decks.Count(d => d.IsAlive)} retainedLaunchers={launchers.Count(d => d.IsAlive)} handles={process.HandleCount} managedKiB={GC.GetTotalMemory(false)/1024} elapsedMs={clock.ElapsedMilliseconds}");
                }
            }
            var deadline = Stopwatch.StartNew();
            while (decks.Concat(launchers).Any(w => w.IsAlive) && deadline.Elapsed < TimeSpan.FromSeconds(8))
            {
                var frame = new DispatcherFrame();
                var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
                timer.Tick += (_, _) => { frame.Continue = false; timer.Stop(); };
                timer.Start();
                Dispatcher.PushFrame(frame);
                Collect();
            }
            if (decks.Concat(launchers).Any(w => w.IsAlive) || LauncherActivity.TrackedCount != 0 ||
                LauncherActivity.CachedProfiles != 0 || !original.SequenceEqual(File.ReadAllBytes(library.FilePath)))
                throw new InvalidOperationException($"A closed view, timer or registration leaked. Deck={decks.Count(w => w.IsAlive)}, launcher={launchers.Count(w => w.IsAlive)}, tracked={LauncherActivity.TrackedCount}.");
            Console.WriteLine("PASS 100 create/activate/close cycles, 200 WPF views collected, 100 exact dispatches, profile unchanged.");
        }
        finally { app.Shutdown(); temp.Delete(true); }
    }

    private static void Collect()
    {
        for (int i = 0; i < 2; i++)
        {
            Drain();
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
        Drain();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RunOnce(GeuttunDeckStore library, List<WeakReference> decks, List<WeakReference> launchers)
    {
        static void Unexpected(string key) => throw new InvalidOperationException("Unexpected action " + key);
        var a = new Window { Width = 995, Height = 510, ShowInTaskbar = false };
        var b = new Window { Width = 300, Height = 430, ShowInTaskbar = false };
        var deck = new GeuttunDeckView(library, () => a.IsVisible, Unexpected);
        using var launcher = new QuickLauncherView(library.LinkedLauncher, () => b.IsVisible, _ => Unexpected("process"), _ => 0);
        launcher.ConfigureDock(launcher.SetDockFolded, () => { }, () => { }, () => { }, () => { }, _ => { });
        a.Content = deck;
        b.Content = launcher;
        decks.Add(new(deck));
        launchers.Add(new(launcher));
        try
        {
            a.Show(); b.Show(); Drain();
            var key = (Button)((UniformGrid)deck.FindName("Keys")).Children[2];
            key.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, key));
            Drain();
        }
        finally { b.Close(); a.Close(); }
    }
}
