using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Automation;

namespace ProPig.Habits;

internal sealed class PcMiraBoxMonitor(Func<PcMiraBoxMonitor.Display[]>? inventory = null,
    Func<string, string?>? browser = null,
    Func<ProcessStartInfo, PcMiraBoxMonitor.Display, Func<bool>, Task<bool>>? place = null,
    Func<(nint Window, uint? InputTick)>? activation = null)
{
    internal sealed record Display(string Id, string DeviceName, string Label, nint Handle = 0,
        bool Primary = false, Rectangle Bounds = default, Rectangle Work = default);
    internal const string Disconnected = "선택한 실행 모니터가 연결되어 있지 않습니다. 화면을 다시 선택해 주세요.";
    internal const string DisplayVariable = "MIRABOX_TARGET_DISPLAY";
    private const string PreparationProduct = "MiraBox Dev Server Launcher (Prepare Web v1)";
    private static readonly string DriveLauncher = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Programs", "Rainmeter", "Skins", "Neon Glass", "@Resources", "Dock", "OpenGoogleDrive.exe");

    private Display[] Displays() => inventory?.Invoke() ?? ReadDisplays();
    internal PcLocalMiraMonitor[] Options() => Displays().Select(screen => new PcLocalMiraMonitor(screen.Id, screen.Label)).ToArray();
    internal bool HasDisplay(string id) => Displays().Any(screen => screen.Id == id);

    internal Display? ResolveTarget(string? id, nint host)
    {
        var displays = Displays();
        return Resolve(displays, id, displays.FirstOrDefault(screen => host != 0 && screen.Handle == host)?.Id);
    }

    internal PcLocalMiraSettings Settings(bool syncDevice, string? id, nint host)
    {
        var displays = Displays();
        return new(syncDevice, id, displays.Select(screen => new PcLocalMiraMonitor(screen.Id, screen.Label)).ToArray(),
            Resolve(displays, id, displays.FirstOrDefault(screen => host != 0 && screen.Handle == host)?.Id)?.Id);
    }

    private static Display? Resolve(Display[] displays, string? id, string? hostId) => id != null
        ? displays.FirstOrDefault(screen => screen.Id == id)
        : displays.FirstOrDefault(screen => screen.Id == hostId) ?? displays.FirstOrDefault(screen => screen.Primary);

    internal async Task<string> LaunchOnDisplay(ProcessStartInfo launch, string kind, string? id,
        Action<ProcessStartInfo> startNormally, Func<bool> stillConnected, Func<string?>? validateLaunch = null,
        nint hostMonitor = 0, string? shortcut = null, string? appId = null, Func<string, uint>? activatePackage = null)
    {
        const string cancelled = "계정 또는 위젯 연결이 변경되어 요청을 취소했습니다.";
        const string unknown = "실행을 요청했습니다. 열린 창의 위치를 확인하지 못했습니다.";
        var packaged = activatePackage != null && appId != null;
        string? Validate() => !stillConnected() ? cancelled : validateLaunch?.Invoke();
        string OpenNormally(string message)
        {
            if (Validate() is string error) return error;
            if (packaged) activatePackage!(appId!);
            else startNormally(launch);
            return message;
        }

        if (!stillConnected()) return cancelled;
        var displays = Displays();
        var hostId = displays.FirstOrDefault(screen => hostMonitor != 0 && screen.Handle == hostMonitor)?.Id;
        var target = Resolve(displays, id, hostId);
        if (target == null) return id != null ? Disconnected : OpenNormally(unknown);

        if (kind == "앱" && PreparedWebUrl(launch) is { } localUrl)
        {
            if (Validate() is string error) return error;
            if (!await PrepareLocalServer(launch)) return "개발 서버가 준비되지 않아 브라우저를 열지 못했습니다.";
            if (Validate() is string changed) return changed;
            launch = new ProcessStartInfo(localUrl) { UseShellExecute = true };
            kind = "웹";
        }
        else if (kind == "앱" && Same(launch.FileName, DriveLauncher))
        {
            if (MountedGoogleDrive() is { } root)
            {
                launch = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"));
                launch.ArgumentList.Add(root);
                kind = "폴더";
            }
            else if (id != null) return "Google Drive가 Windows에 연결되면 선택한 모니터에서 열 수 있습니다.";
        }

        var request = launch;
        string? folder = null;
        Uri? browserPage = null;
        if (kind == "웹")
        {
            browserPage = new Uri(launch.FileName);
            var executable = (browser ?? DefaultBrowser)(browserPage.Scheme);
            var flag = Path.GetFileName(executable)?.ToLowerInvariant() switch
            {
                "chrome.exe" or "msedge.exe" or "brave.exe" or "vivaldi.exe" or "opera.exe" => "--new-window",
                "firefox.exe" => "-new-window",
                _ => null
            };
            if (flag == null) return id != null
                ? "현재 기본 브라우저는 지정한 모니터에서 새 창을 확인할 수 없습니다."
                : OpenNormally("기본 브라우저에 열기를 요청했습니다. 이 브라우저에서는 창 위치를 확인할 수 없습니다.");
            request = new ProcessStartInfo(executable!);
            request.ArgumentList.Add(flag);
            request.ArgumentList.Add(browserPage.AbsoluteUri);
        }
        else if (kind == "폴더")
        {
            if (launch.ArgumentList is not [var path]) return id != null ? unknown : OpenNormally(unknown);
            folder = FolderPath(path);
            if (folder == null) return id != null ? unknown : OpenNormally(unknown);
            // Explorer's /n, switch requests a separate window. Verify its actual folder through ShellWindows.
            request = new ProcessStartInfo(launch.FileName, $"/n,\"{path}\"");
        }

        if (shortcut != null) appId ??= ShortcutAppId(shortcut);
        var before = place == null ? DesktopWindows() : new Dictionary<nint, AppWindow>();
        var beforeActivation = ReadActivation();
        if (Validate() is string invalid) return invalid;
        target = Resolve(Displays(), id, hostId);
        if (target == null) return id != null ? Disconnected : OpenNormally(unknown);
        if (place != null)
        {
            var placed = await place(request, target, stillConnected);
            if (id != null && !HasDisplay(id)) return InterruptedPlacement;
            return placed && stillConnected() && HasDisplay(target.Id) ? Observed(target) : unknown;
        }

        var launchTime = DateTime.UtcNow;
        using var started = packaged ? null : Process.Start(request);
        var process = packaged ? ReadProcess(activatePackage!(appId!)) :
            started == null ? null : ReadProcess((uint)started.Id, started.SafeHandle.DangerousGetHandle());
        if (kind == "앱") appId ??= process?.AppId;
        var observation = new TaskCompletionSource<Placement>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var timeout = new CancellationTokenSource();
        // ShellWindows is apartment-threaded. A stalled Shell call cannot hold the UI or move a
        // window after this request has timed out.
        var cancel = timeout.Token;
        var worker = new Thread(() =>
        {
            bool Current() => !cancel.IsCancellationRequested && stillConnected();
            try
            {
                // Packaged windows use their exact app ID, including frames hosted by a different process.
                observation.TrySetResult(FindAndPlace(packaged ? "" : request.FileName, appId, folder, browserPage, process,
                    launchTime, before, beforeActivation, id, hostId, Current, packaged));
            }
            catch (Exception error) when (error is COMException or InvalidOperationException or Win32Exception)
            { observation.TrySetResult(new(null)); }
        }) { IsBackground = true };
        worker.SetApartmentState(ApartmentState.STA);
        worker.Start();
        try
        {
            var result = await observation.Task.WaitAsync(TimeSpan.FromSeconds(8));
            if (!stillConnected()) return unknown;
            if (id != null && !HasDisplay(id)) return InterruptedPlacement;
            if (result.Screen is { } screen)
                return result.ReachedTarget ? Observed(screen) : $"실행을 요청했습니다. 창은 {screen.Label}에서 확인했습니다.";
            return result.Ambiguous ? "실행을 요청했습니다. 여러 후보 창 중 열린 창의 위치를 확인하지 못했습니다." : unknown;
        }
        catch (TimeoutException) { return id != null && !HasDisplay(id) ? InterruptedPlacement : unknown; }
        finally { timeout.Cancel(); }
    }

    private const string InterruptedPlacement = "실행 중 선택한 모니터 연결이 끊겼습니다. 열린 창 위치를 확인해 주세요.";

    private static string? PreparedWebUrl(ProcessStartInfo launch)
    {
        if (launch.ArgumentList.Count > 0 || launch.Arguments.Length > 0) return null;
        var url = Path.GetFileName(launch.FileName).ToLowerInvariant() switch
        {
            "cy-dev.exe" => "http://localhost:3000/",
            "propig-dev.exe" => "http://127.0.0.1:3002/propig",
            "propig-live-data.exe" => "http://localhost:3002/propig",
            _ => null
        };
        return url != null && FileVersionInfo.GetVersionInfo(launch.FileName).ProductName == PreparationProduct ? url : null;
    }

    private static async Task<bool> PrepareLocalServer(ProcessStartInfo launch)
    {
        var request = new ProcessStartInfo(launch.FileName)
        {
            WorkingDirectory = launch.WorkingDirectory,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        request.ArgumentList.Add("--prepare-web");
        using var process = Process.Start(request);
        if (process == null) return false;
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(7));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
            return process.ExitCode == 0;
        }
        catch (OperationCanceledException) { return false; }
    }

    private static string? MountedGoogleDrive()
    {
        foreach (var drive in DriveInfo.GetDrives())
        {
            if (drive.DriveType is not (DriveType.Fixed or DriveType.Network)) continue;
            try
            {
                if (drive.IsReady && Same(drive.VolumeLabel, "Google Drive")) return drive.RootDirectory.FullName;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
        return null;
    }

    private static string Observed(Display screen) => $"{screen.Label}에서 창을 확인했습니다.";

    private sealed record Placement(Display? Screen, bool ReachedTarget = false, bool Ambiguous = false);
    private static readonly Guid AppUserModelPropertySet = new("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3");
    private sealed record AppWindow(nint Handle, uint ProcessId, uint ThreadId, string Class, bool Visible, bool Minimized, string Title);
    private sealed record AppProcess(uint Id, DateTime Started, string? Image, string? AppId);
    private sealed record Candidate(AppWindow Window, AppProcess Process, bool ObserveActivation, bool ObservePage);

    private Placement FindAndPlace(string executable, string? appId, string? folder, Uri? browserPage, AppProcess? launched,
        DateTime launchTime, Dictionary<nint, AppWindow> before, (nint Window, uint? InputTick) beforeActivation,
        string? id, string? hostId, Func<bool> current, bool packaged)
    {
        var previousDpi = SetThreadDpiAwarenessContext(-4); // Per-monitor v2 physical pixels.
        try
        {
            var elapsed = Stopwatch.StartNew();
            Candidate? candidate = null;
            long firstSeen = 0;
            var handlesSeen = new HashSet<nint>();
            while (elapsed.ElapsedMilliseconds < 5600 && current())
            {
                if (id != null && !HasDisplay(id)) return new(null);
                var windows = DesktopWindows();
                var (foreground, input) = ReadActivation();
                var newInput = beforeActivation.InputTick == null || input != beforeActivation.InputTick;
                var processes = new Dictionary<uint, AppProcess?>();
                var folders = folder == null ? null : ExplorerFolders();
                var matches = new List<Candidate>();
                var freshMatches = 0;
                foreach (var window in windows.Values)
                {
                    if (!window.Visible || folder != null && window.Class != "CabinetWClass") continue;
                    var fresh = !before.TryGetValue(window.Handle, out var old);
                    var newlyShown = packaged && !fresh && !old!.Visible;
                    // A pre-existing Explorer frame can contain unrelated tabs. Only move an
                    // independently created frame with a single exact folder observation.
                    if (!fresh && !newlyShown && (folder != null || browserPage != null || newInput || foreground != window.Handle ||
                        foreground == beforeActivation.Window || old!.ProcessId != window.ProcessId || old.ThreadId != window.ThreadId)) continue;
                    if (!processes.TryGetValue(window.ProcessId, out var owner))
                        processes[window.ProcessId] = owner = ReadProcess(window.ProcessId);
                    if (owner == null) continue;
                    var direct = launched != null && (launched.Id == owner.Id && launched.Started == owner.Started ||
                        packaged && FrameContains(window, launched));
                    if (!MatchesIdentity(executable, appId, owner.Image, owner.AppId, () => WindowAppId(window), direct)) continue;
                    if (newlyShown && !direct) continue;
                    if (folder != null && (!folders!.TryGetValue(window.Handle, out var location) || !Same(location, folder))) continue;
                    // An existing process creating a window after launcher exit needs activation
                    // evidence. Existing windows additionally need a visible change or a direct
                    // process association returned by the launch itself.
                    var observeActivation = !fresh && !newlyShown || folder == null && !direct && owner.Started < launchTime;
                    var observePage = false;
                    if (fresh || newlyShown)
                    {
                        if (++freshMatches > 1) return new(null, Ambiguous: true);
                        if (observeActivation && (newInput || window.Handle != foreground))
                        {
                            // A browser may create the requested window in a running process
                            // without taking focus. Its committed address identifies the new window.
                            if (!fresh || browserPage == null || !ShowsBrowserPage(window.Handle, browserPage)) continue;
                            observeActivation = false;
                            observePage = true;
                        }
                    }
                    else if (!direct && old!.Visible && !(old.Minimized && !window.Minimized) &&
                        (window.Title.Length == 0 || window.Title == old.Title)) continue;
                    matches.Add(new(window, owner, observeActivation, observePage));
                }

                foreach (var match in matches) handlesSeen.Add(match.Window.Handle);
                if (handlesSeen.Count > 1) return new(null, Ambiguous: true);
                if (matches is [var next])
                {
                    if (candidate == null || candidate.Window.Handle != next.Window.Handle ||
                        candidate.Process != next.Process || candidate.Window.ThreadId != next.Window.ThreadId)
                    {
                        candidate = next;
                        firstSeen = elapsed.ElapsedMilliseconds;
                    }
                    if (elapsed.ElapsedMilliseconds - firstSeen >= 650)
                    {
                        var target = Resolve(Displays(), id, hostId);
                        bool OwnsWindow()
                        {
                            if (!current() || !IsWindowVisible(next.Window.Handle) ||
                                GetWindowThreadProcessId(next.Window.Handle, out var pid) != next.Window.ThreadId ||
                                pid != next.Process.Id || ReadProcess(pid) is not { } owner || owner.Started != next.Process.Started) return false;
                            if (appId != null && !MatchesIdentity(executable, appId, owner.Image, owner.AppId, () => WindowAppId(next.Window),
                                launched?.Id == pid && launched.Started == owner.Started)) return false;
                            if (packaged && !next.ObserveActivation && launched != null && pid != launched.Id &&
                                owner.Started < launchTime && !FrameContains(next.Window, launched)) return false;
                            if (folder == null) return true;
                            return ExplorerFolders().TryGetValue(next.Window.Handle, out var location) && Same(location, folder) && current();
                        }
                        if (next.ObserveActivation && ReadActivation() != (next.Window.Handle, beforeActivation.InputTick)) return new(null);
                        if (next.ObservePage && !ShowsBrowserPage(next.Window.Handle, browserPage!)) return new(null);
                        var moved = target != null && Place(next.Window.Handle, target, OwnsWindow);
                        if (!moved && id == null && target != null && !HasDisplay(target.Id) && Resolve(Displays(), null, hostId) is { } fallback)
                        {
                            target = fallback;
                            moved = Place(next.Window.Handle, fallback, OwnsWindow);
                        }
                        var actual = OwnsWindow() && !IsIconic(next.Window.Handle)
                            ? Displays().FirstOrDefault(display => display.Handle == MonitorFromWindow(next.Window.Handle, 0))
                            : null;
                        return new(actual, moved && actual?.Id == target?.Id);
                    }
                }
                else candidate = null;
                Thread.Sleep(80);
            }
            return new(null);
        }
        finally { if (previousDpi != 0) SetThreadDpiAwarenessContext(previousDpi); }
    }

    private static bool ShowsBrowserPage(nint handle, Uri requested)
    {
        try
        {
            var root = AutomationElement.FromHandle(handle);
            var document = root.FindFirst(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Document));
            if (document?.TryGetCurrentPattern(ValuePattern.Pattern, out var page) == true &&
                MatchesBrowserAddress(requested, ((ValuePattern)page).Current.Value)) return true;
            var address = root.FindFirst(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.ClassNameProperty, "OmniboxViewViews"));
            return address != null && !address.Current.HasKeyboardFocus &&
                address.TryGetCurrentPattern(ValuePattern.Pattern, out var value) &&
                MatchesBrowserAddress(requested, ((ValuePattern)value).Current.Value, allowElision: true);
        }
        catch (Exception error) when (error is ElementNotAvailableException or InvalidOperationException or COMException or
            UnauthorizedAccessException or Win32Exception) { return false; }
    }

    internal static bool MatchesBrowserAddress(Uri requested, string? address, bool allowElision = false)
    {
        if (string.IsNullOrWhiteSpace(address)) return false;
        if (allowElision && !address.Contains("://", StringComparison.Ordinal))
            address = requested.Scheme + "://" + address;
        if (!Uri.TryCreate(address, UriKind.Absolute, out var actual) || actual.Scheme != requested.Scheme ||
            actual.Port != requested.Port || actual.UserInfo.Length != 0) return false;
        var host = Same(actual.IdnHost, requested.IdnHost) ||
            allowElision && Same("www." + actual.IdnHost, requested.IdnHost);
        return host && actual.PathAndQuery == requested.PathAndQuery &&
            actual.Fragment == requested.Fragment;
    }

    internal static bool MatchesIdentity(string executable, string? appId, string? image, string? processAppId,
        Func<string?> windowAppId, bool direct)
    {
        if (appId != null)
        {
            var group = windowAppId() ?? processAppId;
            if (group != null) return Same(group, appId);
            // A shortcut with an explicit group can share its executable with other shortcuts.
            return direct && Same(image, executable);
        }
        return direct || Same(image, executable);
    }

    private static bool Same(string? left, string right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

    internal static nint[] VisibleAppWindows(string appId) => DesktopWindows().Values.Where(window => window.Visible &&
        Same(WindowAppId(window) ?? ReadProcess(window.ProcessId)?.AppId, appId)).Select(window => window.Handle).ToArray();

    private static bool FrameContains(AppWindow window, AppProcess app)
    {
        if (window.Class != "ApplicationFrameWindow") return false;
        var found = false;
        EnumChildWindows(window.Handle, (child, _) =>
        {
            GetWindowThreadProcessId(child, out var pid);
            found = pid == app.Id && ReadProcess(pid)?.Started == app.Started;
            return !found;
        }, 0);
        return found;
    }

    private bool Place(nint handle, Display target, Func<bool> ownsWindow)
    {
        const int restore = 9, maximize = 3;
        const uint moveFlags = 0x4000 | 0x0200 | 0x0010 | 0x0004; // ASYNCWINDOWPOS | NOOWNERZORDER | NOACTIVATE | NOZORDER
        bool CanPlace() => ownsWindow() && Displays().Any(display => display.Id == target.Id && display.Handle == target.Handle);
        bool OnTarget() => MonitorFromWindow(handle, 0) == target.Handle;
        bool WaitFor(Func<bool> condition)
        {
            for (var i = 0; i < 10 && CanPlace(); i++)
            {
                if (condition()) return true;
                Thread.Sleep(55);
            }
            return false;
        }
        if (!CanPlace()) return false;
        var placement = new WindowPlacement { Length = Marshal.SizeOf<WindowPlacement>() };
        var minimized = IsIconic(handle);
        var maximized = IsZoomed(handle) || minimized && GetWindowPlacement(handle, ref placement) && (placement.Flags & 2) != 0;
        var restoreMaximized = false;
        try
        {
            if (minimized && (!ShowWindowAsync(handle, restore) || !WaitFor(() => !IsIconic(handle)))) return false;
            if (OnTarget() && (!maximized || IsZoomed(handle))) return true;
            if (IsZoomed(handle))
            {
                restoreMaximized = ShowWindowAsync(handle, restore);
                if (!restoreMaximized || !WaitFor(() => !IsZoomed(handle))) return false;
            }
            if (!GetWindowRect(handle, out var rect)) return false;
            var area = target.Work;
            var width = Math.Min(area.Width, rect.Right - rect.Left);
            var height = Math.Min(area.Height, rect.Bottom - rect.Top);
            var left = area.Left + (area.Width - width) / 2;
            var top = area.Top + (area.Height - height) / 2;
            if (width <= 0 || height <= 0 || !CanPlace() ||
                !SetWindowPos(handle, 0, left, top, width, height, moveFlags) || !WaitFor(OnTarget)) return false;
            if (!maximized) return true;
            if (!CanPlace() || !ShowWindowAsync(handle, maximize)) return false;
            restoreMaximized = false;
            return WaitFor(() => IsZoomed(handle) && OnTarget());
        }
        finally
        {
            if (restoreMaximized && ownsWindow()) ShowWindowAsync(handle, maximize);
        }
    }

    internal static Display[] ReadDisplays()
    {
        var displays = new List<Display>();
        var previousDpi = SetThreadDpiAwarenessContext(-4);
        try
        {
            EnumDisplayMonitors(0, 0, (handle, _, _, _) =>
            {
                var screen = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
                if (!GetMonitorInfo(handle, ref screen)) return true;
                var interfaces = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (uint i = 0; i < 32; i++)
                {
                    var monitor = new DisplayDevice { Size = Marshal.SizeOf<DisplayDevice>() };
                    if (!EnumDisplayDevices(screen.DeviceName, i, ref monitor, 1)) break; // EDD_GET_DEVICE_INTERFACE_NAME
                    if ((monitor.Flags & 1) != 0 && !string.IsNullOrWhiteSpace(monitor.Id)) interfaces.Add(monitor.Id);
                }
                if (interfaces.Count == 1)
                {
                    var id = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(interfaces.Single().ToUpperInvariant())).AsSpan(0, 16));
                    displays.Add(new(id, screen.DeviceName, "", handle, (screen.Flags & 1) != 0, screen.Bounds.Area, screen.Work.Area));
                }
                return displays.Count < 32;
            }, 0);
        }
        finally { if (previousDpi != 0) SetThreadDpiAwarenessContext(previousDpi); }
        return LabelDisplays(displays.GroupBy(display => display.Id).Where(group => group.Count() == 1).Select(group => group.Single()));
    }

    internal static Display[] LabelDisplays(IEnumerable<Display> displays)
    {
        var ordered = displays.OrderBy(screen => screen.Bounds.Top)
            .ThenBy(screen => screen.Bounds.Left).ThenBy(screen => screen.Id, StringComparer.Ordinal).ToArray();
        var primary = ordered.FirstOrDefault(screen => screen.Primary);
        return ordered.Select((screen, index) => screen with { Label = $"{index + 1} · {Direction(screen)}" }).ToArray();

        string Direction(Display screen)
        {
            if (screen.Primary) return "기본";
            if (primary == null) return "화면";
            var area = screen.Bounds;
            var main = primary.Bounds;
            if (area.Top >= main.Bottom || area.Bottom <= main.Top)
            {
                var side = area.Top >= main.Bottom ? "아래" : "위";
                var offset = area.Left + area.Width / 2.0 - main.Left - main.Width / 2.0;
                if (offset < -main.Width / 6.0) return side + " 왼쪽";
                if (offset > main.Width / 6.0) return side + " 오른쪽";
                return side;
            }
            if (area.Left < main.Left) return "왼쪽";
            if (area.Left > main.Left) return "오른쪽";
            return area.Top > main.Top ? "아래" : "위";
        }
    }

    private static string? DefaultBrowser(string scheme)
    {
        var path = new StringBuilder(1024);
        uint size = (uint)path.Capacity;
        return AssocQueryString(0x1000, 2, scheme, "open", path, ref size) == 0 && Path.IsPathFullyQualified(path.ToString())
            && File.Exists(path.ToString()) ? path.ToString() : null;
    }

    private (nint Window, uint? InputTick) ReadActivation()
    {
        if (activation != null) return activation();
        var info = new LastInputInfo { Size = (uint)Marshal.SizeOf<LastInputInfo>() };
        return (GetAncestor(GetForegroundWindow(), 2), GetLastInputInfo(ref info) ? info.Tick : null); // GA_ROOT
    }

    private static Dictionary<nint, AppWindow> DesktopWindows()
    {
        var windows = new Dictionary<nint, AppWindow>();
        EnumWindows((handle, _) =>
        {
            if (GetWindow(handle, 4) != 0) return true;
            var thread = GetWindowThreadProcessId(handle, out var pid);
            if (pid == 0 || pid == Environment.ProcessId) return true;
            var visible = IsWindowVisible(handle) &&
                (DwmGetWindowAttribute(handle, 14, out var cloaked, sizeof(uint)) != 0 || cloaked == 0);
            var name = new StringBuilder(128);
            var title = new StringBuilder(512);
            GetClassName(handle, name, name.Capacity);
            GetWindowText(handle, title, title.Capacity);
            windows[handle] = new(handle, pid, thread, name.ToString(), visible, IsIconic(handle), title.ToString());
            return true;
        }, 0);
        return windows;
    }

    private static AppProcess? ReadProcess(uint pid, nint started = 0)
    {
        const uint queryLimitedInformation = 0x1000;
        var process = started != 0 ? started : OpenProcess(queryLimitedInformation, false, pid);
        if (process == 0) return null;
        try
        {
            if (!GetProcessTimes(process, out var created, out _, out _, out _)) return null;
            var image = new StringBuilder(1024);
            uint length = (uint)image.Capacity;
            var imageName = QueryFullProcessImageName(process, 0, image, ref length) ? image.ToString() : null;
            var appId = new StringBuilder(256);
            length = (uint)appId.Capacity;
            var group = GetApplicationUserModelId(process, ref length, appId) == 0 ? appId.ToString() : null;
            return new(pid, DateTime.FromFileTimeUtc(created), imageName, group);
        }
        finally { if (started == 0) CloseHandle(process); }
    }

    internal static string? ShortcutAppId(string path)
    {
        try
        {
            var store = (IPropertyStore)new ShellLink();
            try
            {
                ((System.Runtime.InteropServices.ComTypes.IPersistFile)store).Load(path, 0);
                return ReadAppId(store);
            }
            finally { Marshal.ReleaseComObject(store); }
        }
        catch (COMException) { return null; }
    }

    private static string? WindowAppId(AppWindow window)
    {
        var iid = typeof(IPropertyStore).GUID;
        if (SHGetPropertyStoreForWindow(window.Handle, ref iid, out var store) == 0)
        {
            try { if (ReadAppId(store) is { } group) return group; }
            finally { Marshal.ReleaseComObject(store); }
        }
        if (window.Class != "ApplicationFrameWindow") return null;
        var groups = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        EnumChildWindows(window.Handle, (child, _) =>
        {
            GetWindowThreadProcessId(child, out var pid);
            if (pid != 0 && pid != window.ProcessId && ReadProcess(pid)?.AppId is { } group) groups.Add(group);
            return groups.Count < 2;
        }, 0);
        return groups.Count == 1 ? groups.Single() : null;
    }

    private static string? ReadAppId(IPropertyStore store)
    {
        var key = new PropertyKey { Format = AppUserModelPropertySet, Id = 5 }; // PKEY_AppUserModel_ID
        try
        {
            store.GetValue(ref key, out var value);
            try { return value.Type == 31 ? Marshal.PtrToStringUni(value.String) : null; } // VT_LPWSTR
            finally { PropVariantClear(ref value); }
        }
        catch (COMException) { return null; }
    }

    private static string? FolderPath(string? location)
    {
        if (location == null) return null;
        if (!Path.IsPathFullyQualified(location) && Uri.TryCreate(location, UriKind.Absolute, out var uri) && uri.IsFile)
            location = uri.LocalPath;
        if (!Path.IsPathFullyQualified(location)) return null;
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(location));
    }

    internal static Dictionary<nint, string?> ExplorerFolders()
    {
        var folders = new Dictionary<nint, string?>();
        object? shell = null, windows = null;
        try
        {
            var type = Type.GetTypeFromProgID("Shell.Application");
            if (type == null || (shell = Activator.CreateInstance(type)) == null) return folders;
            windows = ((dynamic)shell).Windows();
            if (windows == null) return folders;
            dynamic listing = windows;
            int count = Math.Min(256, (int)listing.Count);
            for (var index = 0; index < count; index++)
            {
                dynamic? window = null;
                nint handle = 0;
                try
                {
                    window = listing.Item(index);
                    if (window == null) continue;
                    handle = (nint)(long)window.HWND;
                    var path = FolderPath((string?)window.LocationURL);
                    if (!folders.TryAdd(handle, path)) folders[handle] = null;
                }
                catch (Exception error) when (error is COMException or ArgumentException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
                { if (handle != 0) folders[handle] = null; }
                finally { if (window != null) Marshal.ReleaseComObject((object)window); }
            }
        }
        catch (Exception error) when (error is COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException) { }
        finally
        {
            if (windows != null) Marshal.ReleaseComObject(windows);
            if (shell != null) Marshal.ReleaseComObject(shell);
        }
        return folders;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DisplayDevice
    {
        public int Size;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Id;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Key;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfo
    {
        public int Size;
        public Rect Bounds, Work;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left, Top, Right, Bottom;
        public readonly Rectangle Area => Rectangle.FromLTRB(Left, Top, Right, Bottom);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LastInputInfo { public uint Size, Tick; }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowPlacement
    {
        public int Length, Flags, Show;
        public Point Min, Max;
        public Rect Normal;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyKey { public Guid Format; public uint Id; }
    [StructLayout(LayoutKind.Explicit)]
    private struct PropertyValue
    {
        [FieldOffset(0)] public ushort Type;
        [FieldOffset(8)] public nint String;
        [FieldOffset(8)] private CountedArray array;
        [StructLayout(LayoutKind.Sequential)] private struct CountedArray { public uint Count; public nint Data; }
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        void GetCount(out uint count);
        void GetAt(uint index, out PropertyKey key);
        void GetValue(ref PropertyKey key, out PropertyValue value);
    }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLink;

    private delegate bool WindowCallback(nint window, nint data);
    private delegate bool MonitorCallback(nint monitor, nint hdc, nint rect, nint data);
    [DllImport("user32.dll")] private static extern bool EnumWindows(WindowCallback callback, nint data);
    [DllImport("user32.dll")] private static extern bool EnumChildWindows(nint window, WindowCallback callback, nint data);
    [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(nint hdc, nint clip, MonitorCallback callback, nint data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplayDevices(string device, uint index, ref DisplayDevice monitor, uint flags);
    [DllImport("user32.dll")] private static extern nint MonitorFromWindow(nint window, uint flags);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint processId);
    [DllImport("user32.dll")] private static extern nint SetThreadDpiAwarenessContext(nint value);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint window);
    [DllImport("user32.dll")] private static extern bool IsZoomed(nint window);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(nint window, int command);
    [DllImport("user32.dll")] private static extern nint GetWindow(nint window, uint relation);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LastInputInfo info);
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint window, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(nint window, StringBuilder text, int count);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(nint window, StringBuilder text, int count);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint window, out Rect rect);
    [DllImport("user32.dll")] private static extern bool GetWindowPlacement(nint window, ref WindowPlacement placement);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint window, uint attribute, out uint value, int size);
    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    private static extern int AssocQueryString(uint flags, uint type, string association, string extra, StringBuilder output, ref uint length);
    [DllImport("shell32.dll")] private static extern int SHGetPropertyStoreForWindow(nint window, ref Guid iid, out IPropertyStore store);
    [DllImport("ole32.dll")] private static extern int PropVariantClear(ref PropertyValue value);
    [DllImport("kernel32.dll")] private static extern nint OpenProcess(uint access, bool inherit, uint processId);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint handle);
    [DllImport("kernel32.dll")] private static extern bool GetProcessTimes(nint process, out long created, out long exited, out long kernel, out long user);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageName(nint process, uint flags, StringBuilder name, ref uint length);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int GetApplicationUserModelId(nint process, ref uint length, StringBuilder appId);
}
