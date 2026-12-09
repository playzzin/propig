using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Windows;
using ProPig.Habits;
using Form = System.Windows.Forms;

internal static class GeuttunDeckMonitorChecks
{
    private const string ProfileKey = "PROPIG_DECK_PROBE_FIXTURE", ModeKey = "PROPIG_DECK_PROBE_MODE";
    private const string Prefix = "propig-xl-monitors-", Marker = ".deck-monitor-fixture";

    internal static bool TryRun(string[] args)
    {
        if (args is ["--widget-deck-monitors"]) { Run(); return true; }
        if (args is ["--widget-deck-monitors-isolated", var directory])
        {
            var profile = Inspect(directory);
            try { Sta(() => GuestDesktop(profile.FullName)); }
            catch (Exception error) { File.WriteAllText(Path.Combine(profile.FullName, "failure"), error.ToString()); throw; }
            return true;
        }
        // Run the actual executable without any launch arguments. Only the child on the fixture desktop can do this.
        if (args.Length == 0 && Environment.GetEnvironmentVariable(ProfileKey) is { } owned && DesktopLayerChecks.OnFixtureDesktop())
        {
            var profile = Inspect(owned);
            if (Environment.GetEnvironmentVariable(ModeKey) == "window") Sta(() => Probe(profile.FullName));
            return true;
        }
        return false;
    }

    internal static void Run()
    {
        var profile = Directory.CreateTempSubdirectory(Prefix);
        try
        {
            File.WriteAllText(Path.Combine(profile.FullName, Marker), profile.Name);
            try { DesktopLayerChecks.RunOnFixtureDesktop($"--widget-deck-monitors-isolated \"{profile.FullName}\"", 65000); }
            catch (Exception error) when (File.Exists(Path.Combine(profile.FullName, "failure")))
            { throw new InvalidOperationException(File.ReadAllText(Path.Combine(profile.FullName, "failure")), error); }
        }
        finally { profile.Delete(recursive: true); }
    }

    private static DirectoryInfo Inspect(string directory)
    {
        var p = new DirectoryInfo(Path.GetFullPath(directory));
        Require(DesktopLayerChecks.OnFixtureDesktop() && string.Equals(p.Parent?.FullName,
            Path.TrimEndingDirectorySeparator(Path.GetTempPath()), StringComparison.OrdinalIgnoreCase) &&
            p.Name.StartsWith(Prefix, StringComparison.Ordinal) && !p.Attributes.HasFlag(FileAttributes.ReparsePoint) &&
            File.ReadAllText(Path.Combine(p.FullName, Marker)) == p.Name, "An isolated test desktop and its own temporary directory are required.");
        return p;
    }

    private static void Sta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() => { try { action(); } catch (Exception error) { failure = error; } });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join();
        if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private static void GuestDesktop(string root)
    {
        HabitApp.EnablePerMonitorDpi();
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        Exception? failure = null;
        app.Startup += async (_, _) =>
        {
            try { await CheckRoutes(root, app); }
            catch (Exception ex) { failure = ex; }
            finally { app.Shutdown(); }
        };
        app.Run();
        if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private static async Task CheckRoutes(string root, Application app)
    {
        var exe = Path.Combine(AppContext.BaseDirectory, "ProPig.WidgetChecks.exe");
        var link = Path.Combine(root, "owned app.lnk");
        var other = Path.Combine(root, "with arguments.lnk");
        MakeShortcut(link, exe, ""); MakeShortcut(other, exe, "--unused");
        var key = new GeuttunDeckKey("검사", "app", link, "#125A6C", "app");
        bool Current() { app.Dispatcher.VerifyAccess(); return true; }
        static bool Warning(string s) => s.StartsWith("! ", StringComparison.Ordinal);
        Require(GeuttunDeckLauncher.CanUseTarget("app", link) && GeuttunDeckLauncher.CanUseTarget("folder", root) &&
            !GeuttunDeckLauncher.CanUseTarget("app", other) && !GeuttunDeckLauncher.CanUseTarget("app", exe + " --unused") &&
            !GeuttunDeckLauncher.CanUseTarget("folder", @"\\unavailable\fixture") &&
            !GeuttunDeckLauncher.CanUseTarget("web", "https://example@example.invalid/") &&
            !GeuttunDeckLauncher.CanUseTarget("web", "file:///C:/fixture"), "Only a local resolved action or credential-free HTTP(S) should run.");
        var primary = new WindowsLaunchMonitor.Display(new string('1', 32), "p", "기본", 1, true);
        var right = new WindowsLaunchMonitor.Display(new string('2', 32), "r", "오른쪽", 2);
        WindowsLaunchMonitor.Display[] screens = [primary, right];
        var placed = new List<(string Id, ProcessStartInfo Request)>();
        var ordinary = 0; bool unplug = false;
        var monitor = new WindowsLaunchMonitor(() => screens, _ => @"C:\fixture\msedge.exe", async (request, destination, valid) =>
        {
            Require(await Task.Run(valid), "WPF validity checks must run on the original dispatcher from the observer.");
            placed.Add((destination.Id, request));
            if (unplug) screens = [primary];
            return true;
        });
        var launcher = new GeuttunDeckLauncher(monitor, _ => ordinary++);
        Require(launcher.Displays() is [{ Primary: true }, { Primary: false }], "Expose available display identities and the current primary.");
        Require((await launcher.RunAsync(key, null, right.Handle, Current)).StartsWith("✓ ") && placed[^1].Id == right.Id, "Automatic should use the host display.");
        Require((await launcher.RunAsync(key, null, 0, Current)).StartsWith("✓ ") && placed[^1].Id == primary.Id, "Automatic should use primary without a host display.");
        var web = key with { Action = "web", Target = "https://example.invalid/probe?q=1" };
        Require((await launcher.RunAsync(web, right.Id, primary.Handle, Current)).StartsWith("✓ ") &&
            placed[^1].Id == right.Id && placed[^1].Request.ArgumentList.SequenceEqual(["--new-window", web.Target]),
            "An explicit display should override the host and open only the exact user-selected HTTP(S) page.");
        var folder = key with { Action = "folder", Target = root };
        Require((await launcher.RunAsync(folder, right.Id, primary.Handle, Current)).StartsWith("✓ ") &&
            Path.GetFileName(placed[^1].Request.FileName).Equals("explorer.exe", StringComparison.OrdinalIgnoreCase),
            "An explicit folder is routed as a verified Explorer window.");
        screens = [primary];
        var recovered = await launcher.RunAsync(key, right.Id, right.Handle, Current);
        Require(Warning(recovered) && recovered.Contains("이번 실행에만") && placed[^1].Id == primary.Id && placed.Count == 5,
            "A disconnected selection should use automatic exactly once and explain that the saved choice is retained.");
        screens = [primary, right]; unplug = true;
        var interrupted = await launcher.RunAsync(key, right.Id, 0, Current);
        Require(Warning(interrupted) && interrupted.Contains("실행 중") && placed.Count == 6, "Hot-unplug after launch must not dispatch a second action.");
        screens = [];
        var unknown = await launcher.RunAsync(web, null, 0, Current);
        Require(Warning(unknown) && unknown.Contains("위치를 확인하지 못") && ordinary == 1, "A system open request must not claim observed placement.");
        var canceled = await launcher.RunAsync(key, null, 0, () => false);
        Require(Warning(canceled) && canceled.Contains("취소") && ordinary == 1 && placed.Count == 6, "Stale actions must not launch.");
        var changed = false;
        var guarded = new GeuttunDeckLauncher(new WindowsLaunchMonitor(() =>
        {
            if (!changed) { changed = true; MakeShortcut(link, exe, "--edited"); }
            return [primary];
        }, place: (_, _, _) => throw new InvalidOperationException("A changed shortcut was dispatched.")));
        Require((await guarded.RunAsync(key, null, primary.Handle, Current)).Contains("대상이 바뀌었습니다"), "A shortcut edited after selection must be checked again before launch.");
        MakeShortcut(link, exe, "");

        var actual = new GeuttunDeckLauncher();
        var screensNow = actual.Displays();
        Require(screensNow.Length > 0 && screensNow.All(s => s.Id.Length == 32 && s.Id.All(char.IsAsciiHexDigit)) &&
            screensNow.Select(s => s.Id).SequenceEqual(actual.Displays().Select(s => s.Id)), "Windows must provide repeatable display identities.");
        var target = screensNow.FirstOrDefault(s => !s.Primary) ?? screensNow[0];
        var actualDisplay = WindowsLaunchMonitor.ReadDisplays().Single(d => d.Id == target.Id);
        var previousRoot = Environment.GetEnvironmentVariable(ProfileKey);
        var previousMode = Environment.GetEnvironmentVariable(ModeKey);
        try
        {
            Environment.SetEnvironmentVariable(ProfileKey, root);
            Environment.SetEnvironmentVariable(ModeKey, "window");
            var result = await actual.RunAsync(key, target.Id, 0, Current);
            var window = OwnedProbe(root);
            Require(result.StartsWith("✓ ") && result.Contains(target.Label) && window != 0 &&
                Form.Screen.FromHandle(window).DeviceName == actualDisplay.DeviceName, "Confirm the monitor of the actual fixture window. " + result);
            Environment.SetEnvironmentVariable(ModeKey, "exit");
            var another = screensNow.FirstOrDefault(s => s.Id != target.Id) ?? target;
            var unconfirmed = await actual.RunAsync(key, another.Id, 0, Current);
            Require(Warning(unconfirmed) && unconfirmed.Contains("확인하지 못") && OwnedProbe(root) == window &&
                Form.Screen.FromHandle(window).DeviceName == actualDisplay.DeviceName, "A second process that opens no window must not move the existing same-image fixture.");
            Console.WriteLine($"PASS XL monitor selection: {screensNow.Length} physical display(s), confirmed own window on {target.Label}. No unrelated window was moved.");
        }
        finally
        {
            var own = OwnedProbe(root);
            if (own != 0)
            {
                GetWindowThreadProcessId(own, out var pid);
                using var probe = Process.GetProcessById((int)pid);
                PostMessage(own, 0x0010, 0, 0);
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
                await probe.WaitForExitAsync(timeout.Token);
            }
            Environment.SetEnvironmentVariable(ProfileKey, previousRoot); Environment.SetEnvironmentVariable(ModeKey, previousMode);
        }
    }

    private static void MakeShortcut(string path, string exe, string args)
    {
        var shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
        object? link = null;
        try { dynamic item = link = ((dynamic)shell).CreateShortcut(path); item.TargetPath = exe; item.Arguments = args; item.Save(); }
        finally { if (link != null) Marshal.ReleaseComObject(link); Marshal.ReleaseComObject(shell); }
    }

    private static void Probe(string root)
    {
        HabitApp.EnablePerMonitorDpi();
        using var window = new Form.Form { Text = Path.GetFileName(root), ShowInTaskbar = true, Width = 240, Height = 170,
            StartPosition = Form.FormStartPosition.Manual };
        var screen = Form.Screen.PrimaryScreen ?? Form.Screen.AllScreens[0];
        window.Left = screen.WorkingArea.Left + 30; window.Top = screen.WorkingArea.Top + 30;
        using var autoClose = new Form.Timer { Interval = 22000 };
        autoClose.Tick += (_, _) => window.Close();
        window.Shown += (_, _) =>
        {
            using var self = Process.GetCurrentProcess();
            File.WriteAllLines(Path.Combine(root, "probe"), [Environment.ProcessId.ToString(CultureInfo.InvariantCulture),
                self.StartTime.ToUniversalTime().Ticks.ToString(CultureInfo.InvariantCulture), window.Handle.ToString()]);
            autoClose.Start();
        };
        Form.Application.Run(window);
    }

    private static nint OwnedProbe(string root)
    {
        if (!File.Exists(Path.Combine(root, "probe"))) return 0;
        var rows = File.ReadAllLines(Path.Combine(root, "probe"));
        if (rows is not [var id, var start, var win] || !int.TryParse(id, out var pid) || !long.TryParse(start, out var ticks) ||
            !long.TryParse(win, out var handle) || GetWindowThreadProcessId((nint)handle, out var owning) == 0 || owning != pid) return 0;
        try
        {
            using var proc = Process.GetProcessById(pid);
            return proc.StartTime.ToUniversalTime().Ticks == ticks && string.Equals(proc.MainModule?.FileName,
                Path.Combine(AppContext.BaseDirectory, "ProPig.WidgetChecks.exe"), StringComparison.OrdinalIgnoreCase) ? (nint)handle : 0;
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or Win32Exception) { return 0; }
    }

    private static void Require(bool test, string text) { if (!test) throw new InvalidOperationException(text); }
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hwnd, out uint pid);
    [DllImport("user32.dll")] private static extern bool PostMessage(nint hwnd, uint msg, nint w, nint l);
}
