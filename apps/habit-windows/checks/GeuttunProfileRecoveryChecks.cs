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
        if (args is ["--launcher-save-benchmark"]) MeasureLauncherSaves();
        else if (args is ["--deck-recovery"]) DesktopLayerChecks.RunOnFixtureDesktop("--deck-recovery-child");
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

    // Simulate a future version's extension without loading any real profile.
    // This is opt-in so the recovery gate does not depend on the disk's speed.
    private static void MeasureLauncherSaves()
    {
        var root = Directory.CreateTempSubdirectory("geuttun-save-time-");
        try
        {
            var store = new QuickLauncherStore(root.FullName, "write-test");
            var row = store.Add(0, null, "작업", [new("예제", "web", "https://example.org/")]);
            var fixture = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllBytes(store.FilePath))!;
            string extension = new('x', 4 * 1024 * 1024);
            fixture["NextVersion"] = extension;
            File.WriteAllBytes(store.FilePath, JsonSerializer.SerializeToUtf8Bytes(fixture));
            string Label(int i) => "프로필 " + (i % 2 + 1);
            void Change(int i) => row = store.RenameProfile(row.Revision, row.ActiveProfileId, Label(i));
            const int count = 20;
            for (int i = 0; i < 4; i++) Change(i);
            using var process = Process.GetCurrentProcess();
            long revision = row.Revision;
            double[] ms = new double[count];
            long live = GC.GetTotalMemory(true);
            long bytes = GC.GetTotalAllocatedBytes(true);
            var cpu = process.TotalProcessorTime;
            for (int i = 0; i < count; i++)
            {
                long start = Stopwatch.GetTimestamp();
                Change(i);
                ms[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            }
            cpu = process.TotalProcessorTime - cpu;
            bytes = GC.GetTotalAllocatedBytes(true) - bytes;
            live = GC.GetTotalMemory(true) - live;
            Array.Sort(ms);
            process.Refresh();
            using var disk = JsonDocument.Parse(File.ReadAllBytes(store.FilePath));
            var actual = store.Read();
            Need(actual.Revision == revision + count && actual.Profiles.Single().Name == Label(count - 1) &&
                disk.RootElement.GetProperty("NextVersion").GetString() == extension, "Lost launcher data.");
            Console.WriteLine(FormattableString.Invariant(
                $"BENCH saveLauncher n={count} medianMs={ms[count/2]:F3} p95Ms={ms[(count*95-1)/100]:F3} cpuMs={cpu.TotalMilliseconds:F1} bytesPerOp={bytes/count} liveDelta={live} handles={process.HandleCount}"));
            Console.WriteLine("PASS 20 launcher saves with an intact 4 MiB extension.");
        }
        finally { root.Delete(true); }
    }

    private sealed class TestProfile
    {
        public int Number { get; set; }
    }

    private sealed class StagedProfile
    {
        public string Label { get; set; } = "";
        public int Reads;
        public string Once => ++Reads == 1 ? "확인" : throw new InvalidOperationException("Serialized twice.");
    }

    private static void CheckStaging(string root)
    {
        var folder = Directory.CreateDirectory(Path.Combine(root, "staged")).FullName;
        var path = Path.Combine(folder, "profile.json");
        var unrelated = path + ".tmp";
        File.WriteAllText(unrelated, "보존");
        string payload = "그뚠" + new string('A', 40000);
        var expected = JsonSerializer.SerializeToUtf8Bytes(new StagedProfile { Label = payload });
        var file = new WidgetSettingsFile<StagedProfile>(path, expected.Length);
        file.ReadOrUpdate(() => new(), data => data.Label = "이전");
        var original = File.ReadAllBytes(path);
        int preparations = 0, writes = 0;
        void Protect()
        {
            preparations++;
            Need(original.SequenceEqual(File.ReadAllBytes(path)), "Backup did not see the existing profile.");
            Need(Directory.GetFiles(folder, "*.tmp").Length == 2, "Expected an exclusive stage before backup.");
        }
        void Test(string text, bool fail = false, bool skip = false) =>
            file.ReadOrUpdate(() => new(), data => data.Label = text, shouldWrite: () => !skip,
                afterWrite: _ => writes++, beforeReplace: () =>
                {
                    Protect();
                    if (fail) throw new InvalidDataException("Backup unavailable.");
                });
        Test(payload, skip: true);
        Refuse(() => Test(payload + "x"), "Allowed a profile one byte over the limit.");
        Need(preparations == 0 && writes == 0, "A skipped or oversized edit rotated the backup.");
        Refuse(() => Test(payload, fail: true), "Saved without a required backup.");
        Need(preparations == 1 && writes == 0 && original.SequenceEqual(File.ReadAllBytes(path)),
            "A failed backup altered the original.");
        Test(payload);
        Need(preparations == 2 && writes == 1 && expected.SequenceEqual(File.ReadAllBytes(path)) &&
            file.ReadOrUpdate(() => new()).Label == payload, "Exact-limit stage was not committed once.");
        Need(Directory.GetFiles(folder, "*.tmp").Single() == unrelated && File.ReadAllText(unrelated) == "보존",
            "A staged write leaked data or deleted a foreign file.");
        Console.WriteLine("PASS One serialization, exact byte limit, no backup on overflow, failed backup rollback and clean staging.");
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

    private static void CheckLongProfilePaths(string root)
    {
        // An extended local path must work even if Windows long paths are
        // disabled. The GUID staging name can be longer than the final file.
        var deep = root;
        while (deep.Length < 265) deep = Path.Combine(deep, new string('가', 44));
        var deck = new GeuttunDeckStore(deep, "practice", GeuttunDeckKind.XL);
        var launcher = deck.LinkedLauncher;
        var page = deck.Read().ActivePageId;
        deck.SetKey(page, 2, new("첫 저장", "timer", "20", "#225248", "clock"));
        var first = launcher.AddAt(launcher.Read().Revision, 0, "자료", [new("웹", "web", "https://example.invalid/")]);
        var target = first.ActiveProfileId + "/" + first.Groups.Single().Id;
        deck.SetKey(page, 3, new("자료", "launcher-group", target, "#25413D", "arrow"));
        var edited = launcher.AddProfile(first.Revision, "작업");
        var again = new GeuttunDeckStore(deep, "practice", GeuttunDeckKind.XL);
        Need(again.UsesLauncherGroup(target) && again.LinkedLauncher.Read().SourceProof == edited.SourceProof &&
            edited.SourceProof?.File != null, "Long profile paths lost the stored link or identity.");
        var original = File.ReadAllBytes(launcher.FilePath);
        Refuse(() => launcher.RemoveProfile(edited.Revision, first.ActiveProfileId), "Deleted a linked profile on a long path.");
        Need(original.SequenceEqual(File.ReadAllBytes(launcher.FilePath)), "Rejected edit changed the long-path profile.");

        var path = Path.Combine(deep, "swap.json");
        var file = new WidgetSettingsFile<TestProfile>(path, 4096);
        file.ReadOrUpdate(() => new(), data => data.Number = 1);
        Refuse(() => file.ReadOrUpdate(() => new(), data => data.Number = 2, beforeReplace: () =>
        {
            File.WriteAllText(path + ".other", "{\"Number\":7}");
            File.Move(path + ".other", path, true);
        }), "Replaced a newer file on a long path.");
        Need(file.ReadOrUpdate(() => new()).Number == 7 && !Directory.EnumerateFiles(deep, "*.tmp", SearchOption.AllDirectories).Any(),
            "External data lost or a long-path staging file remained.");
        Console.WriteLine("PASS long local profile paths preserve both identities, links, external changes and clean staging.");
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
            CheckStaging(root.FullName);
            CheckReplacement(root.FullName);
            CheckLongProfilePaths(root.FullName);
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
                string newest = Directory.GetFiles(Path.Combine(directory, "recent"), "*.json").OrderDescending().First();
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
                Need(!Directory.EnumerateFiles(directory, "*.tmp", SearchOption.AllDirectories).Any(), "Incomplete recovery file remained.");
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
                var pages = (ComboBox)view.FindName("Pages");
                var retry = (Button)view.FindName("ReadAgain");
                var backup = (Button)view.FindName("Recover");
                Need(retry.IsVisible && backup.IsVisible && retry.ActualHeight >= 44 && backup.ActualHeight >= 44,
                    "Deck recovery actions must be at least 44 DIP high.");
                Need(!pages.IsVisible && !pages.IsEnabled && !pages.Focus() && !pages.IsKeyboardFocusWithin &&
                    Buttons(view).Where(b => b.IsVisible && b.IsEnabled).ToHashSet().SetEquals([retry, backup]),
                    "The covered page selector and deck commands cannot receive focus during recovery.");
                Need(retry.Focus() && retry.MoveFocus(new(System.Windows.Input.FocusNavigationDirection.Next)) &&
                    backup.IsKeyboardFocused, "Tab should move directly from retry to backup.");
                GeuttunDeckEditorFlowChecks.Capture(view, "deck-recovery.png");
                host.Close();
            });
            Need(deck.ActiveProfile(deck.Read()) == profile && deck.Read().Pages.Single(p => p.Id == page).Keys[5].Target == "25" &&
                deck.HistoryLabel(deck.Read()) == null, "Recovery should restore profile data and retire stale history.");

            // A locked file can become available while the same window is still open.
            var restored = File.ReadAllBytes(deck.FilePath);
            var retryView = new GeuttunDeckView(deck, () => true, _ => throw new InvalidOperationException());
            var retryHost = new Window { Width = 450, Height = 270, Content = retryView };
            try
            {
                var retry = (Button)retryView.FindName("ReadAgain");
                using (File.Open(deck.FilePath, FileMode.Open, FileAccess.Read, FileShare.None))
                {
                    retryHost.Show();
                    Drain();
                    Need(retry.IsVisible && retry.Focus(), "A locked profile needs an accessible retry.");
                    GeuttunDeckEditorFlowChecks.Capture(retryView, "deck-retry-small.png");
                }
                retry.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, retry));
                Drain();
                var edit = (Button)retryView.FindName("Edit");
                Need(!retry.IsVisible && edit.IsVisible && edit.IsEnabled && edit.IsKeyboardFocused &&
                    File.ReadAllBytes(deck.FilePath).SequenceEqual(restored), "A successful retry must restore focus without writing.");
                GeuttunDeckEditorFlowChecks.Capture(retryView, "deck-restored-small.png");
                Console.WriteLine("PASS recovery only exposes two 44 DIP actions, Tab reaches backup, retry restores keyboard focus without rewriting data.");
            }
            finally { retryHost.Close(); }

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
