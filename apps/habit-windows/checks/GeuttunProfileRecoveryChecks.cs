using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using ProPig.Habits;

internal static class GeuttunProfileRecoveryChecks
{
    internal static bool TryRun(string[] args)
    {
        if (args is ["--deck-recovery"]) DesktopLayerChecks.RunOnFixtureDesktop("--deck-recovery-child");
        else if (args is ["--deck-recovery-child"]) DesktopLayerChecks.RunSta(Check);
        else return false;
        return true;
    }

    private static void Need(bool pass, string message)
    {
        if (!pass) throw new InvalidOperationException(message);
    }

    private static void Refuse(Action action, string error)
    {
        try { action(); }
        catch (Exception e) when (e is InvalidDataException or JsonException or InvalidOperationException or OperationCanceledException)
        { return; }
        throw new InvalidOperationException(error);
    }

    private static IEnumerable<Button> Buttons(DependencyObject root)
    {
        if (root is Button button) yield return button;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (var child in Buttons(VisualTreeHelper.GetChild(root, i))) yield return child;
    }

    private sealed class TestProfile
    {
        public int Number { get; set; }
    }

    // Release a real Windows sharing lock at the first failed move. A timer
    // could pass without ever hitting a conflict on a slower build runner.
    private static void CheckReplacement(string root)
    {
        foreach (var scenario in new[] { "release", "hold", "external", "early", "new", "stage", "readonly" })
        {
            var folder = Directory.CreateDirectory(Path.Combine(root, scenario)).FullName;
            var path = Path.Combine(folder, "profile.json");
            var file = new WidgetSettingsFile<TestProfile>(path, 4096);
            if (scenario != "new") file.ReadOrUpdate(() => new(), data => data.Number = 10);
            void Substitute(string target)
            {
                File.WriteAllText(path + ".swap", "{\"Number\":99}");
                File.Move(path + ".swap", target, true);
            }
            if (scenario == "readonly") File.SetAttributes(path, FileAttributes.ReadOnly);
            using var held = scenario is "release" or "hold" or "external" or "stage"
                ? File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read) : null;
            int edits = 0, saved = 0, failures = 0;
            var owner = Environment.CurrentManagedThreadId;
            Exception? injectionError = null;
            void OnError(object? sender, System.Runtime.ExceptionServices.FirstChanceExceptionEventArgs args)
            {
                if (Environment.CurrentManagedThreadId != owner || args.Exception is not (IOException or UnauthorizedAccessException)
                    || (args.Exception.HResult & 65535) is not (5 or 32 or 33) || ++failures != 1 || held == null || scenario == "hold") return;
                try
                {
                    held.Dispose();
                    if (scenario == "external") Substitute(path);
                    if (scenario == "stage") Substitute(Directory.GetFiles(folder, "*.tmp").Single());
                }
                catch (Exception error) { injectionError = error; }
            }

            Exception? refused = null;
            var watch = Stopwatch.StartNew();
            AppDomain.CurrentDomain.FirstChanceException += OnError;
            try
            {
                file.ReadOrUpdate(() => new(), data =>
                {
                    edits++;
                    data.Number++;
                    if (scenario is "early" or "new") Substitute(path);
                }, afterWrite: _ => saved++);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
            { refused = error; }
            finally
            {
                AppDomain.CurrentDomain.FirstChanceException -= OnError;
                watch.Stop();
                if (scenario == "readonly")
                {
                    var attributes = File.GetAttributes(path);
                    File.SetAttributes(path, FileAttributes.Normal);
                    Need(attributes.HasFlag(FileAttributes.ReadOnly), "Read-only protection removed.");
                }
            }

            if (injectionError != null) throw new InvalidOperationException(scenario, injectionError);
            var success = scenario == "release";
            Need(edits == 1 && saved == (success ? 1 : 0) && success == (refused == null),
                $"{scenario}: expected one edit and only a transient lock to commit. Error: {refused?.GetType().Name}");
            var expected = scenario is "new" or "early" or "external" ? 99 : success ? 11 : 10;
            Need(file.ReadOrUpdate(() => new()).Number == expected, $"{scenario}: overwritten profile.");
            Need(held == null || failures is >= 1 and <= 4, $"{scenario}: missing conflict or unbounded retries.");
            Need(watch.ElapsedMilliseconds < 750, $"{scenario}: dispatcher blocked.");
            var pending = Directory.GetFiles(folder, "*.tmp");
            Need(scenario == "stage" ? pending.Length == 1 && File.ReadAllText(pending[0]) == "{\"Number\":99}" : pending.Length == 0,
                $"{scenario}: removed a foreign file or left partial data.");
            Console.WriteLine($"PASS profile move {scenario}, edits={edits}, writes={saved}, contention={failures}, ms={watch.ElapsedMilliseconds}.");
        }
    }

    private static void Check()
    {
        if (!DesktopLayerChecks.OnFixtureDesktop()) throw new InvalidOperationException();
        HabitApp.EnablePerMonitorDpi();
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary
            { Source = new Uri("pack://application:,,,/ProPig.Habits;component/HabitTheme.xaml") });
        _ = new WidgetThemeResources(app);
        var root = Directory.CreateTempSubdirectory("geuttun-rescue-");
        try
        {
            CheckReplacement(root.FullName);
            var deck = new GeuttunDeckStore(root.FullName, null, GeuttunDeckKind.XL);
            var dock = deck.LinkedLauncher;
            deck.AddProfile("영구 보존");
            var profile = deck.ActiveProfile(deck.Read());
            var page = deck.AddPage("집중").ActivePageId;
            deck.SetKey(page, 5, new("복구 테스트", "timer", "25", "#225248", "clock"));
            dock.Add(dock.Read().Revision, null, "내 그룹", [new("내 자료", "web", "https://example.org/docs")]);

            void Scenario(string path, Func<ProfileRecovery> scan, Action<ProfileRecovery, CancellationToken> install, Action show)
            {
                var original = File.ReadAllBytes(path);
                var snapshots = new GeuttunDeckSnapshots(path, TimeProvider.System);
                snapshots.BeforeWrite(whileEditing: true, force: true);
                var directory = GeuttunDeckSnapshots.FolderFor(path);
                string newest = Directory.GetFiles(directory, "*.json").OrderDescending().First();
                File.WriteAllText(path, "{\"Version\":9999,\"unexpected\":true}");
                Refuse(() => scan(), "Never offer recovery over a newer file.");
                Need(File.ReadAllText(path).Contains("9999"), "Future data lost.");
                File.WriteAllText(path, "{\"Version\":2,\"Profiles\":[");
                var broken = File.ReadAllBytes(path);
                snapshots.BeforeWrite(whileEditing: true, force: true);
                show();
                var proposal = scan();
                var back = File.ReadAllBytes(newest);
                Need(original.SequenceEqual(back), "Missing known-good backup.");
                File.WriteAllText(newest, "{\"Version\":2}");
                Refuse(() => install(proposal, default), "A changed backup was applied.");
                File.WriteAllBytes(newest, back);
                Refuse(() => install(proposal, new CancellationToken(true)), "Canceled recovery was applied.");
                Need(File.ReadAllBytes(path).SequenceEqual(broken), "Cancellation wrote a file.");
                File.AppendAllText(path, " ");
                Refuse(() => install(proposal, default), "Stale backup confirmation was reused.");
                File.WriteAllBytes(path, original);
                Refuse(() => install(proposal, default), "Healthy file replaced.");
                File.WriteAllBytes(path, broken);
                install(scan(), default);
                var preserved = Directory.GetFiles(directory, "*.damaged").Single();
                Need(original.SequenceEqual(File.ReadAllBytes(path)) && broken.SequenceEqual(File.ReadAllBytes(preserved)),
                    "Recovery was not byte-exact.");
                Need(!Directory.EnumerateFiles(directory, "*.tmp").Any(), "Incomplete recovery file remained.");
                Refuse(() => scan(), "Offer recovery over a healthy file.");
                Console.WriteLine("PASS " + Path.GetFileName(path) +
                    " broken input, newer version, stale file, changed backup, cancel, recovery UI, retained original and verified snapshot.");
            }

            void Drain() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Scenario(deck.FilePath, deck.FindRecovery, deck.Recover, () =>
            {
                var view = new GeuttunDeckView(deck, () => true, _ => throw new InvalidOperationException());
                var host = new Window { Width = 760, Height = 420, Content = view };
                host.Show();
                Drain();
                Need(((Button)view.FindName("Recover")).IsVisible && ((Button)view.FindName("ReadAgain")).IsVisible,
                    "Deck must expose two recovery options.");
                GeuttunDeckEditorFlowChecks.Capture(view, "deck-recovery.png");
                host.Close();
            });
            Need(deck.ActiveProfile(deck.Read()) == profile && deck.Read().Pages.Single(p => p.Id == page).Keys[5].Target == "25" &&
                deck.HistoryLabel(deck.Read()) == null, "Recovery should restore profile data and retire stale history.");

            Scenario(dock.FilePath, dock.FindRecovery, dock.Recover, () =>
            {
                using var view = new QuickLauncherView(dock, () => true, _ => throw new Exception(), _ => throw new Exception());
                view.ConfigureDock(view.SetDockFolded, () => { }, () => { }, () => { }, () => { }, _ => { });
                var host = new Window { Width = 440, Height = 520, Content = view };
                host.Show();
                Drain();
                var controls = Buttons(view).Where(b => b.IsVisible).Select(AutomationProperties.GetAutomationId).ToArray();
                Need(controls.Contains("LauncherRecoverySlot") && controls.Contains("LauncherRetrySlot"),
                    "Dock must expose recovery even when launcher settings cannot open.");
                var actions = Buttons(view).Where(b => b.IsVisible &&
                    AutomationProperties.GetAutomationId(b) is "LauncherRecoverySlot" or "LauncherRetrySlot").ToArray();
                Need(actions.Length == 2 && actions.All(b => b.ActualWidth >= 130 && b.ActualHeight >= 44),
                    "Both recovery controls must remain touchable on an unreadable vertical launcher.");
                GeuttunDeckEditorFlowChecks.Capture(view, "launcher-recovery.png");
                host.Close();
            });
            Need(dock.Read().Groups.Single().Name == "내 그룹", "Original group not restored.");

            // Independently hold the actual settings mutex. The UI gets a
            // transient warning and the worker still has the normal deadline.
            using var locked = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            var shared = new WidgetSettingsFile<object>(deck.FilePath);
            var holder = Task.Run(() => shared.Exclusive(() => { locked.Set(); return release.Wait(5000); }));
            Need(locked.Wait(3000), "The mutex owner did not start.");
            var watch = Stopwatch.StartNew();
            try
            {
                deck.Read();
                throw new InvalidOperationException("A busy store was not detected.");
            }
            catch (WidgetSettingsBusyException) { watch.Stop(); }
            finally { release.Set(); }
            Need(holder.GetAwaiter().GetResult() && watch.ElapsedMilliseconds is >= 90 and < 750 &&
                deck.ActiveProfile(deck.Read()) == profile, "The UI waited too long or lost the layout.");
            Console.WriteLine($"PASS Settings contention returns in {watch.ElapsedMilliseconds}ms and retry succeeds.");

            locked.Reset();
            release.Reset();
            var current = deck.Read();
            var journal = GeuttunDeckHistory.For(deck.FilePath);
            var saver = Task.Run(() =>
            {
                using (journal.Enter()) { locked.Set(); return release.Wait(5000); }
            });
            Need(locked.Wait(3000), "The history owner did not start.");
            watch.Restart();
            try
            {
                Need(deck.HistoryLabel(current) == null, "Blocked history should not be shown.");
                deck.Read();
                throw new InvalidOperationException("A busy undo journal was not detected.");
            }
            catch (WidgetSettingsBusyException) { watch.Stop(); }
            finally { release.Set(); }
            Need(saver.GetAwaiter().GetResult() && watch.ElapsedMilliseconds is >= 90 and < 750 &&
                deck.ActiveProfile(deck.Read()) == profile, "In-process storage held the dispatcher or lost data.");
            Console.WriteLine($"PASS In-process save contention returns in {watch.ElapsedMilliseconds}ms and retry succeeds.");
        }
        finally { app.Shutdown(); root.Delete(true); }
    }
}
