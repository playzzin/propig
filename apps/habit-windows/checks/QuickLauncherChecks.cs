using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using ProPig.Habits;

internal static partial class QuickLauncherChecks
{
    private const string Owner = "quick-launcher-fixture";
    private const string FirstUrl = "https://first.invalid/project", SecondUrl = "https://second.invalid/guide?q=1#top";
    private static readonly ConstructorInfo DragArgs = typeof(DragEventArgs).GetConstructor(BindingFlags.Instance | BindingFlags.NonPublic,
        null, [typeof(IDataObject), typeof(DragDropKeyStates), typeof(DragDropEffects), typeof(DependencyObject), typeof(Point)], null)!;
    private sealed record Files(string Exe, string LinkTarget, string Link, string Folder);

    internal static bool TryRun(string[] args)
    {
        if (args is ["--quick-launcher"]) Run();
        else if (args is ["--program-library"]) RunLibrary();
        else if (args is ["--duo"]) RunScenario("--duo-child", 90_000);
        else if (args is ["--duo-child"]) Native(CheckDuo);
        else if (args is ["--program-library-child"]) DesktopLayerChecks.RunSta(() => RunChild(false, library: true));
        else if (args is ["--launcher-clipboard"]) RunClipboard();
        else if (args is ["--launcher-clipboard-child"]) DesktopLayerChecks.RunSta(() => RunChild(false, clipboard: true));
        else if (args is ["--desktop-shortcut-drop"]) RunShortcutDrop();
        else if (args is ["--desktop-shortcut-drop-child"]) DesktopLayerChecks.RunSta(() => RunChild(false, shortcuts: true));
        else if (args is ["--launcher-wheel"]) RunScenario("--launcher-wheel-child", 90_000);
        else if (args is ["--launcher-wheel-child"]) Native(CheckWheel);
        else if (args is ["--launcher-knob"]) RunKnob();
        else if (args is ["--launcher-knob-child"]) DesktopLayerChecks.RunSta(() => RunChild(false, knobOnly:true));
        else if (args is ["--quick-launcher-dock"]) RunDock();
        else if (args is ["--quick-launcher-skins"]) RunSkins();
        else if (args is ["--quick-launcher-layouts"]) RunLayouts();
        else if (args is ["--quick-launcher-profiles-child"]) Native(CheckProfiles);
        else if (args is ["--quick-launcher-sizes-child"]) Native(CheckLauncherSizePresets);
        else if (args is ["--quick-launcher-layouts-child"]) Native(CheckLayoutWindows);
        else if (args is ["--quick-launcher-strips-child"]) Native(CheckCompactStrips);
        else if (args is ["--quick-launcher-portraits-child"]) Native(root => { CheckSkinState(root); CheckSkinRendering(); });
        else if (args is ["--quick-launcher-skins-child"]) Native(CheckSkinDock);
        else if (args is ["--quick-launcher-child"]) DesktopLayerChecks.RunSta(() => RunChild(false));
        else if (args is ["--quick-launcher-dock-child"]) DesktopLayerChecks.RunSta(() => RunChild(true));
        else return false;
        return true;
    }

    internal static void Run()
    {
        DesktopLayerChecks.RunOnFixtureDesktop("--launcher-stability-child", 90_000);
        RunShortcutDrop();
        RunClipboard();
        RunLibrary();
        RunScenario("--duo-child", 90_000);
        DesktopLayerChecks.RunOnFixtureDesktop("--quick-launcher-child");
        RunDock();
        RunSkins();
        RunLayouts();
    }

    private static void RunLibrary() => DesktopLayerChecks.RunOnFixtureDesktop("--program-library-child", 90_000);
    private static void RunClipboard() => DesktopLayerChecks.RunOnFixtureDesktop("--launcher-clipboard-child", 90_000);
    private static void RunShortcutDrop() => DesktopLayerChecks.RunOnFixtureDesktop("--desktop-shortcut-drop-child", 90_000);
    private static void RunDock() => DesktopLayerChecks.RunOnFixtureDesktop("--quick-launcher-dock-child");

    private static void Native(Action<string> test) => DesktopLayerChecks.RunSta(() => RunChild(false, scenario: test));

    // Independent scenarios should not share a process-wide deadline, cached
    // portraits, an active window or the preceding scenario's saved preferences.
    private static void RunScenario(string scenario, uint timeout)
    {
        var timer = System.Diagnostics.Stopwatch.StartNew();
        DesktopLayerChecks.RunOnFixtureDesktop(scenario, timeout);
        Console.WriteLine($"INFO {scenario} completed in {timer.ElapsedMilliseconds} ms.");
    }

    private static void RunSkins()
    {
        RunScenario("--quick-launcher-portraits-child", 45_000);
        RunScenario("--quick-launcher-skins-child", 45_000);
        Console.WriteLine("PASS launcher artwork: five bundled Geuttun poses, retired selections, native rendering, tint, group tiles and dock menus.");
    }

    private static void RunLayouts()
    {
        RunScenario("--quick-launcher-profiles-child", 90_000);
        RunScenario("--quick-launcher-sizes-child", 90_000);
        RunScenario("--quick-launcher-layouts-child", 90_000);
        RunScenario("--quick-launcher-strips-child", 90_000);
        RunScenario("--launcher-wheel-child", 90_000);
        Console.WriteLine("PASS launcher profiles and layouts: v1 preservation, signed-out isolation, slots, shape hit testing, paging, settings and stale controls.");
        RunKnob();
    }

    private static void RunKnob()
    {
        // The desktops are isolated, but parallel checkouts can contend for the same
        // Windows hotkeys. Only serialize their registration and conflict checks.
        using var exclusive = new Mutex(false, "Geuttun.Checks.LauncherKnob",
            new NamedWaitHandleOptions { CurrentUserOnly = true, CurrentSessionOnly = true });
        try
        {
            if (!exclusive.WaitOne(TimeSpan.FromMinutes(3)))
                throw new TimeoutException("Another launcher hotkey fixture did not finish.");
        }
        catch (AbandonedMutexException) { }
        try { DesktopLayerChecks.RunOnFixtureDesktop("--launcher-knob-child", 90_000); }
        finally { exclusive.ReleaseMutex(); }
    }

    private static void RunChild(bool dockOnly, bool knobOnly = false, bool shortcuts = false,
        bool clipboard = false, bool library = false, Action<string>? scenario = null)
    {
        Check(DesktopLayerChecks.OnFixtureDesktop(), "The launcher window requires a private desktop.");
        var fixture = Directory.CreateTempSubdirectory("propig-quick-launcher-");
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        try
        {
            app.Resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/ProPig.Habits;component/HabitTheme.xaml")
            });
            _ = new WidgetThemeResources(app);
            if (library)
            {
                CheckProgramLibrary(fixture.FullName);
                CheckRunDrag(fixture.FullName);
                return;
            }
            if (clipboard)
            {
                CheckClipboard(fixture.FullName);
                CheckNormalShortcuts(fixture.FullName);
                return;
            }
            if (shortcuts) { CheckShortcutDrops(fixture.FullName); return; }
            if (knobOnly) { CheckKnob(fixture.FullName); return; }
            if (scenario != null) { scenario(fixture.FullName); return; }
            var files = MakeFiles(fixture.FullName);
            if (dockOnly)
            {
                var branded = Path.Combine(fixture.FullName, "branded.exe");
                var alias = Path.Combine(fixture.FullName, "branded.lnk");
                File.Copy(Path.Combine(AppContext.BaseDirectory, "ProPig.Habits.exe"), branded);
                SaveLink(alias, branded);
                var image = Complete(QuickLauncherIcons.LoadAsync(At(branded)));
                Check(image != null && ReferenceEquals(image, Complete(QuickLauncherIcons.LoadAsync(At(alias)))) &&
                    Complete(QuickLauncherIcons.LoadAsync(Web(FirstUrl))) == null,
                    "Local EXE and shortcut icons resolve without fetching web imagery.");
                CheckDockStore(fixture.FullName);
                CheckDockWindow(fixture.FullName, files);
                Console.WriteLine("PASS Quick Launcher dock: legacy lists, slot hit targets, group editing, open-window selection and fold.");
                return;
            }
            CheckCapture(files);
            CheckStorage(fixture.FullName);
            CheckLimits(fixture.FullName);
            CheckRunner(fixture.FullName, files);
            CheckWindow(fixture.FullName, files);
            CheckXLRoute(fixture.FullName, files.Exe);
            Console.WriteLine("PASS Quick Launcher: Explorer and browser drops, groups, limits, restart, account isolation, stale dispatch and WPF clicks.");
        }
        finally
        {
            app.Shutdown();
            var path = Path.GetFullPath(fixture.FullName);
            if (Path.GetDirectoryName(path)?.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath())),
                    StringComparison.OrdinalIgnoreCase) == true && Path.GetFileName(path).StartsWith("propig-quick-launcher-", StringComparison.Ordinal) &&
                (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0)
                Directory.Delete(path, recursive: true);
        }
    }

    private static Files MakeFiles(string root)
    {
        var exe = Path.Combine(root, "fixture-first.exe");
        var second = Path.Combine(root, "fixture-second.exe");
        var original = Path.Combine(AppContext.BaseDirectory, "ProPig.WidgetChecks.exe");
        File.Copy(original, exe);
        File.Copy(original, second);
        var link = Path.Combine(root, "fixture-app.lnk");
        SaveLink(link, second);
        return new(exe, second, link, Directory.CreateDirectory(Path.Combine(root, "fixture folder")).FullName);
    }

    private static void SaveLink(string path, string target, string arguments = "", string? icon = null)
    {
        var shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", throwOnError: true)!)!;
        object? shortcut = null;
        try
        {
            dynamic item = shortcut = ((dynamic)shell).CreateShortcut(path);
            item.TargetPath = target;
            item.Arguments = arguments;
            if (icon != null) item.IconLocation = icon + ",0";
            item.Save();
        }
        finally
        {
            if (shortcut != null) Marshal.ReleaseComObject(shortcut);
            Marshal.ReleaseComObject(shell);
        }
    }

    private static DataObject Explorer(params string[] paths)
    {
        var data = new DataObject();
        data.SetData(DataFormats.FileDrop, paths, false);
        return data;
    }

    private static DataObject Browser(string first = FirstUrl, string second = SecondUrl)
    {
        var data = new DataObject();
        data.SetData("text/uri-list", "# comment\r\n" + first + "\r\n" + second + "\r\n", false);
        data.SetData(DataFormats.UnicodeText, first, false);
        return data;
    }

    private static LauncherItem[] Capture(IDataObject data) => GeuttunDeckDropData.Capture(data).Select(QuickLauncherStore.FromEntry).ToArray();
    private static LauncherItem Web(string url) => QuickLauncherStore.FromEntry(new(false, url));
    private static LauncherItem At(string path) => QuickLauncherStore.FromEntry(new(true, path));

    private static void CheckCapture(Files files)
    {
        var entries = Capture(Explorer(files.Exe, files.Link, files.Folder));
        Check(entries.Select(i => (i.Action, i.Target)).SequenceEqual([("app", files.Exe), ("app", files.Link), ("folder", files.Folder)]) &&
            entries.All(i => !string.IsNullOrWhiteSpace(i.Title)), "Explorer preserves the shortcut, executable and folder in order.");
        Check(Capture(Browser()).Select(i => i.Target).SequenceEqual([FirstUrl, SecondUrl]),
            "The browser URI list wins over fallback text and preserves the query and fragment.");
        var uniform = new DataObject();
        uniform.SetData("UniformResourceLocatorW", new MemoryStream(Encoding.Unicode.GetBytes(SecondUrl + "\0")), false);
        Check(Capture(uniform).Single() is { Action: "web", Target: SecondUrl }, "The native Unicode browser URL format works.");
        Reject(() => Web("https://name:private@fixture.invalid/"));
        Reject(() => At(Path.Combine(files.Folder, "does-not-exist.exe")));
        Reject(() => Web("Ctrl+Shift+Z"));
    }

    private static void CheckStorage(string root)
    {
        var store = new QuickLauncherStore(root, Owner);
        var guest = new QuickLauncherStore(root, null);
        var other = new QuickLauncherStore(root, "different-fixture");
        Check(new[] { store.FilePath, guest.FilePath, other.FilePath }.Distinct(StringComparer.OrdinalIgnoreCase).Count() == 3 &&
            store.FilePath == QuickLauncherStore.PathFor(root, Owner) && !store.FilePath.Contains(Owner, StringComparison.Ordinal),
            "Guest and each account use separate paths without exposing the account ID.");
        var initial = store.Read();
        Check(initial is { Revision: 0, Groups.Count: 0 }, "A new account starts with an empty launcher.");
        var one = store.Add(initial.Revision, null, "Work", [Web(FirstUrl), Web(SecondUrl)]);
        var first = one.Groups.Single();
        Check(one.Revision == 1 && first.Items.Select(i => i.Target).SequenceEqual([FirstUrl, SecondUrl]), "A multi-item drop makes one ordered group.");
        var duplicate = store.Add(one.Revision, first.Id, null, [Web(FirstUrl)]);
        Check(duplicate.Revision == one.Revision && duplicate.Groups.Single().Items.Count == 2, "Adding only a duplicate is a no-op.");
        const string third = "https://third.invalid/";
        var two = store.Add(one.Revision, null, "Work", [Web(SecondUrl), Web(third)]);
        var second = two.Groups.Single(g => g.Id != first.Id);
        var merged = store.Merge(two.Revision, second.Id, first.Id);
        Check(merged.Groups.Single().Id == first.Id && merged.Groups[0].Items.Select(i => i.Target).SequenceEqual([FirstUrl, SecondUrl, third]),
            "Merge preserves destination order and drops identical members even when group names match.");
        var renamed = store.Rename(merged.Revision, first.Id, "Renamed");
        var reopened = new QuickLauncherStore(root, Owner).Read();
        Check(reopened.Revision == renamed.Revision && reopened.Groups.Single().Name == "Renamed" &&
            reopened.Groups[0].Items.SequenceEqual(renamed.Groups[0].Items) && guest.Read().Groups.Count == 0 && other.Read().Groups.Count == 0,
            "Restart preserves the group without sharing it with other accounts or the guest.");
        var saved = File.ReadAllBytes(store.FilePath);
        Reject(() => store.Rename(two.Revision, first.Id, "stale"));
        Reject(() => store.Remove(renamed.Revision, first.Id, 99));
        Reject(() => store.Rename(renamed.Revision, first.Id, "  "));
        Reject(() => store.Add(renamed.Revision, first.Id, null, [new("Invalid", "shell", "unused")]));
        Check(File.ReadAllBytes(store.FilePath).SequenceEqual(saved), "Rejected edits must not replace the current file.");
        var removed = store.Remove(reopened.Revision, first.Id, 1);
        Check(removed.Groups.Single().Items.Select(i => i.Target).SequenceEqual([FirstUrl, third]), "Removing a member leaves its neighbors in order.");
        Check(store.Remove(removed.Revision, first.Id).Groups.Count == 0 && store.Read().Groups.Count == 0, "Removing a group persists to the next read.");
        var unknown = JsonSerializer.SerializeToUtf8Bytes(new LauncherState(999, 20, []));
        Directory.CreateDirectory(Path.GetDirectoryName(guest.FilePath)!);
        File.WriteAllBytes(guest.FilePath, unknown);
        Reject(() => guest.Read());
        Reject(() => guest.Add(20, null, null, [Web(FirstUrl)]));
        Check(File.ReadAllBytes(guest.FilePath).SequenceEqual(unknown), "An unknown file version is preserved.");
    }

    private static void CheckLimits(string root)
    {
        var store = new QuickLauncherStore(root, "limits");
        var items = Enumerable.Range(0, QuickLauncherStore.MaxItems).Select(i => Web($"https://size.invalid/{i}")).ToArray();
        var state = store.Add(0, null, null, items);
        var original = state.Groups.Single();
        var extra = Web("https://size.invalid/overflow");
        var bytes = File.ReadAllBytes(store.FilePath);
        Reject(() => store.Add(state.Revision, original.Id, null, [items[0], extra]));
        Check(File.ReadAllBytes(store.FilePath).SequenceEqual(bytes), "A full group rejects the entire extra drop.");
        state = store.Add(state.Revision, null, null, [extra]);
        var source = state.Groups.Single(g => g.Id != original.Id);
        var atTwo = File.ReadAllBytes(store.FilePath);
        Reject(() => store.Merge(state.Revision, source.Id, original.Id));
        Check(File.ReadAllBytes(store.FilePath).SequenceEqual(atTwo), "An overflowing merge leaves both groups untouched.");
        while (state.Groups.Count < QuickLauncherStore.MaxGroups)
            state = store.Add(state.Revision, null, null, [items[0]]);
        var atLimit = File.ReadAllBytes(store.FilePath);
        Reject(() => store.Add(state.Revision, null, null, [extra]));
        Check(File.ReadAllBytes(store.FilePath).SequenceEqual(atLimit), "The group limit is atomic.");
    }

    private static void CheckRunner(string root, Files files)
    {
        CheckLinkedGroups(root);
        var store = new QuickLauncherStore(root, "runner");
        var missing = Path.Combine(root, "once-present.exe");
        File.Copy(files.Exe, missing);
        var state = store.Add(0, null, "Run", [At(files.Link), At(missing), Web(FirstUrl), At(files.Folder)]);
        var group = state.Groups.Single();
        File.Delete(missing);
        Check(store.Read().Groups.Single().Items[1].Target == missing, "Missing items survive reads so the user can repair or remove them.");
        var sent = new ConcurrentQueue<ProcessStartInfo>();
        uint NoPackage(string _) => throw new InvalidOperationException("Unexpected package activation.");
        var result = Complete(QuickLauncherRunner.RunAsync(store, state, group.Id, null, () => true, sent.Enqueue, NoPackage));
        var requests = sent.ToArray();
        Check(result is { Requested: 3, Failed: 1, Canceled: false } && requests.Length == 3 &&
            requests[0].FileName == files.LinkTarget && requests[1].FileName == FirstUrl && requests[1].UseShellExecute &&
            requests[2].ArgumentList.Contains(files.Folder), "A missing file counts once and the rest dispatch in order.");
        Check(result.FailedIndices.SequenceEqual([1]), "Only the missing file can be retried.");
        File.Copy(files.Exe,missing);
        sent.Clear();
        result = Complete(QuickLauncherRunner.RunAsync(store,state,group.Id,null,()=>true,sent.Enqueue,NoPackage,
            retry:result.FailedIndices));
        Check(result.Requested==1 && sent.Single().FileName==missing, "Retry never opens a successful member twice.");
        File.Delete(missing);
        sent.Clear();
        result = Complete(QuickLauncherRunner.RunAsync(store, state, group.Id, 2, () => true, sent.Enqueue, NoPackage));
        Check(result is { Requested: 1, Failed: 0, Canceled: false } && sent.Single().FileName == FirstUrl, "A selected member dispatches just one URL.");
        sent.Clear();
        var other = new QuickLauncherStore(root, "runner-another-account");
        result = Complete(QuickLauncherRunner.RunAsync(other, state, group.Id, null, () => true, sent.Enqueue, NoPackage));
        Check(result.Canceled && sent.IsEmpty, "A snapshot from another account never dispatches.");
        var active = 1;
        result = Complete(QuickLauncherRunner.RunAsync(store, state, group.Id, null, () => Volatile.Read(ref active) == 1,
            info => { sent.Enqueue(info); Interlocked.Exchange(ref active, 0); }, NoPackage));
        Check(result.Canceled && sent.Count == 1, "An account change interrupts a queued group before its second request.");
        sent.Clear();
        store.Rename(state.Revision, group.Id, "Updated");
        result = Complete(QuickLauncherRunner.RunAsync(store, state, group.Id, null, () => true, sent.Enqueue, NoPackage));
        Check(result.Canceled && sent.IsEmpty, "An old group cannot run after another edit.");
        var changed = Path.Combine(root, "argument-changed.lnk");
        SaveLink(changed, files.LinkTarget);
        var next = store.Add(store.Read().Revision, null, null, [At(changed)]);
        SaveLink(changed, files.LinkTarget, "--unused-fixture");
        result = Complete(QuickLauncherRunner.RunAsync(store, next, next.Groups.Single(g => g.Id != group.Id).Id, 0, () => true, sent.Enqueue, NoPackage));
        Check(result.Failed == 1 && sent.IsEmpty, "Shortcut arguments changed after registration are checked before dispatch.");
    }

    private static void CheckWindow(string root, Files files)
    {
        var store = new QuickLauncherStore(root, "window");
        bool active = true;
        var sent = new ConcurrentQueue<ProcessStartInfo>();
        using var view = new QuickLauncherView(store, () => active, sent.Enqueue, _ => throw new InvalidOperationException("Unexpected package activation."), compact: false);
        var window = new Window { Content = view, Width = 460, Height = 495, ShowInTaskbar = false };
        try
        {
            window.Show();
            Pump();
            var drop = Find<UIElement>(view, "QuickLauncherDrop");
            double DropScale() => drop.TransformToAncestor(window).TransformBounds(new Rect(0, 0, 100, 100)).Width;
            var originalScale = DropScale();
            view.ApplyPresentation(new() { HiddenParts = ["drop-hint"], ScalePercent = 85 });
            window.UpdateLayout();
            Check(drop.IsVisible && Find<UIElement>(view, "QuickLauncherDropHint").Visibility == Visibility.Collapsed &&
                Math.Abs(DropScale() - originalScale * .85) < .01,
                "Hiding the drop hint or scaling the launcher keeps its real drop button available.");
            view.ApplyPresentation(new());
            Check(Find<UIElement>(view, "QuickLauncherDropHint").IsVisible, "The hint can be restored from display settings.");
            var links = Explorer(files.Exe, files.Link, files.Folder);
            Check(Drag(drop, links, DragDrop.DragOverEvent) != DragDropEffects.None && store.Read().Groups.Count == 0 && sent.IsEmpty,
                "Explorer drag-over acknowledges the gesture without registering or starting anything.");
            Check(Drag(drop, links, DragDrop.DropEvent) != DragDropEffects.None, "The main drop surface accepts Explorer's file list.");
            Until(() => store.Read().Groups.Count == 1);
            var group = store.Read().Groups.Single();
            var cardId = "QuickLauncherGroup-" + group.Id;
            Until(() => Locate<UIElement>(view, cardId) != null);
            Check(Drag(Find<UIElement>(view, cardId), Browser(), DragDrop.DropEvent) != DragDropEffects.None, "An existing group accepts browser links.");
            Until(() => store.Read().Groups.Single().Items.Count == 5);
            var saved = store.Read();
            Check(saved.Groups.Single().Items.Select(i => i.Target).SequenceEqual([files.Exe, files.Link, files.Folder, FirstUrl, SecondUrl]) && sent.IsEmpty,
                "Mixed Explorer and browser drops append to the same group and never request a launch.");
            var runId = "QuickLauncherRun-" + group.Id;
            Until(() => Locate<ButtonBase>(view, runId)?.IsEnabled == true);
            Click(Find<ButtonBase>(view, runId));
            Until(() => sent.Count == 5);
            Check(sent.ElementAt(3).FileName == FirstUrl && sent.ElementAt(4).FileName == SecondUrl, "The visible run button dispatches the group's requests.");
            var toggle = "QuickLauncherMembers-" + group.Id;
            var memberId = $"QuickLauncherMemberRun-{group.Id}-4";
            Until(() => Locate<ButtonBase>(view, toggle)?.IsEnabled == true);
            if (Locate<ButtonBase>(view, memberId) == null) Click(Find<ButtonBase>(view, toggle));
            Until(() => Locate<ButtonBase>(view, memberId)?.IsEnabled == true);
            Click(Find<ButtonBase>(view, memberId));
            Until(() => sent.Count == 6);
            Check(sent.Last().FileName == SecondUrl, "Clicking the expanded member dispatches its URL alone.");
            Until(() => Locate<ButtonBase>(view, runId)?.IsEnabled == true);
            Drag(Find<UIElement>(view, "QuickLauncherDrop"), Browser(FirstUrl, "https://merge.invalid/"), DragDrop.DropEvent);
            Until(() => store.Read().Groups.Count == 2);
            var source = store.Read().Groups.Single(item => item.Id != group.Id);
            Until(() => Locate<UIElement>(view, "QuickLauncherGroup-" + source.Id) != null);
            view.DragGroup(source.Id, data => Drag(Find<UIElement>(view, cardId), data, DragDrop.DropEvent, DragDropEffects.Move));
            Until(() => store.Read().Groups is [{ Items.Count: 6 }]);
            Check(store.Read().Groups[0].Items.Last().Target == "https://merge.invalid/" && sent.Count == 6,
                "Moving another card into this group appends only its unique member and never starts it.");
            active = false;
            var before = store.Read().Revision;
            Drag(Find<UIElement>(view, "QuickLauncherDrop"), Browser("https://unused.invalid/a", "https://unused.invalid/b"), DragDrop.DropEvent);
            Click(Find<ButtonBase>(view, runId));
            Pump();
            Check(store.Read().Revision == before && sent.Count == 6, "An old window cannot register or launch for another account.");
        }
        finally { window.Close(); }
    }

    private static void CheckXLRoute(string root, string appFixture)
    {
        const string id = "quick-launcher";
        var widget = WidgetEntry.ById(id);
        Check(widget is { Surface: DesktopSurface.QuickLauncher } && widget.CanOpen(null) &&
            PcWidgetWindows.FromCommandLine(["propig-widgets:" + id]) == id, "The native launcher is accessible without an account.");
        var store = new GeuttunDeckStore(root, "xl-route", GeuttunDeckKind.XL);
        var page = store.Read().ActivePageId;
        var key = new GeuttunDeckKey("Launcher", "widget", id, "#355267", "grid");
        const string companion = "ProPig.Launcher.exe";
        var previous = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ProPig", "Preview",
            "geuttun-launcher-qa-" + Guid.NewGuid().ToString("N"), companion);
        Check(QuickLauncherEntry.IsEntry(companion.ToUpperInvariant()) && !QuickLauncherEntry.IsEntry("ProPig.Habits.exe") &&
            QuickLauncherEntry.IsBundledKey(Path.Combine(AppContext.BaseDirectory, companion)) && QuickLauncherEntry.IsBundledKey(previous) &&
            !QuickLauncherEntry.IsBundledKey(companion) && !QuickLauncherEntry.IsBundledKey(Path.Combine(root, companion)),
            "Only an app key in this bundle or a matching previous preview routes internally.");
        // A new deck now ships with a native launcher key. Remove it to isolate the older companion format.
        store.SetKey(page, 0, null);
        store.SetKey(page, 16, key with { Action = "app", Target = appFixture });
        Check(store.Read().Version < 7, "The ordinary app-key format remains compatible with earlier XL readers.");
        // Model a previously installed app key after the old preview was removed. Create nothing in the preview folder.
        var oldFile = JsonNode.Parse(File.ReadAllBytes(store.FilePath))!;
        oldFile["Pages"]!.AsArray().Single(p => (string?)p!["Id"] == page)!["Keys"]!["16"]!["Target"] = previous;
        File.WriteAllText(store.FilePath, oldFile.ToJsonString());
        store = new GeuttunDeckStore(root, "xl-route", GeuttunDeckKind.XL);
        var ordinary = store.Read().Pages.Single(p => p.Id == page).Keys[16];
        Check(ordinary.Action == "app" && ordinary.Target == previous, "An existing ordinary companion key survives an update.");
        string? opened = null;
        Check(store.Run(page, 16, () => true, target => opened = target, ordinary) == "" && opened == id,
            "A saved bundled app key routes directly to this launcher's widget, including a previous build path.");
        opened = null;
        store.SetKey(page, 17, key);
        Check(new GeuttunDeckStore(root, "xl-route", GeuttunDeckKind.XL).Read().Version == 7,
            "A native launcher widget key is saved with schema 7.");
        var result = store.Run(page, 17, () => true, target => opened = target, key);
        Check(result == "" && opened == id, "An XL key opens the native launcher through the widget catalog.");
        var step = new GeuttunDeckStep("widget", id);
        var empty = key with { Action = "none", Target = "" };
        foreach (var nested in new[] { empty with { Hold = step }, empty with { Double = step },
            key with { Action = "sequence", Target = "", Steps = new([step]) } })
        {
            store.SetKey(page, 17, nested);
            Check(store.Read().Version == 7, "A launcher nested in a key gesture or sequence keeps schema 7.");
        }
        store.SetKey(page, 17, null);
        var after = new GeuttunDeckStore(root, "xl-route", GeuttunDeckKind.XL).Read();
        Check(after.Version < 7 && after.Pages.Single(p => p.Id == page).Keys[16] == ordinary,
            "Removing the last native key releases the version floor and preserves the ordinary companion app key.");
    }

    private static T? Locate<T>(DependencyObject element, string id) where T : DependencyObject
    {
        if (element is T found && AutomationProperties.GetAutomationId(found) == id) return found;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++)
            if (Locate<T>(VisualTreeHelper.GetChild(element, i), id) is { } child) return child;
        return null;
    }

    private static T Find<T>(DependencyObject parent, string id) where T : DependencyObject =>
        Locate<T>(parent, id) ?? throw new InvalidOperationException("Missing launcher control " + id);

    private static DragDropEffects Drag(UIElement element, IDataObject data, RoutedEvent route,
        DragDropEffects allowed = DragDropEffects.Copy | DragDropEffects.Link)
    {
        var args = (DragEventArgs)DragArgs.Invoke([data, DragDropKeyStates.LeftMouseButton, allowed, element, new Point(4, 4)]);
        args.RoutedEvent = route;
        element.RaiseEvent(args);
        return args.Effects;
    }

    private static void Click(ButtonBase button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, button));

    private static T Complete<T>(Task<T> task)
    {
        Until(() => task.IsCompleted);
        return task.GetAwaiter().GetResult();
    }

    private static void Until(Func<bool> ready, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(ready))] string condition = "")
    {
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed < TimeSpan.FromSeconds(7))
        {
            Pump();
            if (ready()) return;
            Thread.Sleep(12);
        }
        throw new TimeoutException("Launcher fixture did not reach " + condition);
    }

    private static void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    private static void Reject(Action action)
    {
        try { action(); }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or IOException or InvalidDataException) { return; }
        throw new InvalidOperationException("The invalid launcher operation unexpectedly succeeded.");
    }

    private static void Check(bool result, string description)
    {
        if (!result) throw new InvalidOperationException(description);
    }
}
