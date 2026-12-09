using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Automation;

namespace ProPig.Habits;

internal partial class WindowsLaunchMonitor(Func<WindowsLaunchMonitor.Display[]>? inventory = null,
    Func<string, string?>? browser = null,
    Func<ProcessStartInfo, WindowsLaunchMonitor.Display, Func<bool>, Task<bool>>? place = null,
    Func<(nint Window, uint? InputTick)>? activation = null)
{
    internal sealed record Display(string Id, string DeviceName, string Label, nint Handle = 0,
        bool Primary = false, Rectangle Bounds = default, Rectangle Work = default);
    internal const string Disconnected = "선택한 실행 모니터가 연결되어 있지 않습니다. 화면을 다시 선택해 주세요.";
    internal Display[] Displays() => inventory?.Invoke() ?? ReadDisplays();
    internal bool HasDisplay(string id) => Displays().Any(screen => screen.Id == id);

    internal Display? ResolveTarget(string? id, nint host)
    {
        var displays = Displays();
        return Resolve(displays, id, displays.FirstOrDefault(screen => host != 0 && screen.Handle == host)?.Id);
    }

    protected static Display? Resolve(Display[] displays, string? id, string? hostId) => id != null
        ? displays.FirstOrDefault(screen => screen.Id == id)
        : displays.FirstOrDefault(screen => screen.Id == hostId) ?? displays.FirstOrDefault(screen => screen.Primary);

    internal enum Outcome { Unconfirmed, Confirmed, MissingBeforeLaunch }
    internal sealed record Report(string Message, Outcome Status = Outcome.Unconfirmed)
    {
        public static implicit operator Report(string text) => new(text);
    }

    protected virtual Task<(ProcessStartInfo Launch, string Kind, string? Error)> PrepareAsync(ProcessStartInfo launch,
        string kind, string? id, Func<string?> validate) => Task.FromResult<(ProcessStartInfo, string, string?)>((launch, kind, null));

    internal async Task<Report> LaunchObservedAsync(ProcessStartInfo launch, string kind, string? id,
        Action<ProcessStartInfo> startNormally, Func<bool> stillConnected, Func<string?>? validateLaunch = null,
        nint hostMonitor = 0, string? shortcut = null, string? appId = null, Func<string, uint>? activatePackage = null, bool strictOwnership = false,
        Func<IDisposable?>? pinTarget = null)
    {
        const string cancelled = "계정 또는 위젯 연결이 변경되어 요청을 취소했습니다.";
        const string unknown = "실행을 요청했습니다. 열린 창의 위치를 확인하지 못했습니다.";
        var packaged = activatePackage != null && appId != null;
        string? Validate() => !stillConnected() ? cancelled : validateLaunch?.Invoke();
        T Dispatch<T>(Func<T> operation)
        {
            if (pinTarget == null) return operation();
            using var pinned = pinTarget() ?? throw new FileNotFoundException();
            return operation();
        }
        string OpenNormally(string message)
        {
            if (Validate() is string error) return error;
            if (packaged) activatePackage!(appId!);
            else Dispatch(() => { startNormally(launch); return true; });
            return message;
        }

        if (!stillConnected()) return cancelled;
        var displays = Displays();
        var hostId = displays.FirstOrDefault(screen => hostMonitor != 0 && screen.Handle == hostMonitor)?.Id;
        var target = Resolve(displays, id, hostId);
        if (target == null) return id != null ? new Report(Disconnected, Outcome.MissingBeforeLaunch) : OpenNormally(unknown);

        var prepared = await PrepareAsync(launch, kind, id, Validate);
        if (prepared.Error is string preparationError) return preparationError;
        launch = prepared.Launch;
        kind = prepared.Kind;

        if (kind == "시스템 폴더") return OpenNormally("파일 탐색기에 내 PC 열기를 요청했습니다. 새 창을 확인할 수 없어 위치는 변경하지 않았습니다.");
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
            if (flag == null) return id != null && !strictOwnership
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
        if (target == null) return id != null ? new Report(Disconnected, Outcome.MissingBeforeLaunch) : OpenNormally(unknown);
        if (Validate() is string finalError) return finalError;
        if (place != null)
        {
            var placed = await Dispatch(() => place(request, target, stillConnected));
            if (id != null && !HasDisplay(id)) return InterruptedPlacement;
            return placed && stillConnected() && HasDisplay(target.Id) ? Observed(target) : unknown;
        }

        var launchTime = DateTime.UtcNow;
        using var started = packaged ? null : Dispatch(() => Process.Start(request));
        AppProcess? process;
        try
        {
            process = packaged ? ReadProcess(activatePackage!(appId!)) :
                started == null ? null : ReadProcess((uint)started.Id, started.SafeHandle.DangerousGetHandle());
        }
        catch (Exception error) when (kind == "파일" && error is InvalidOperationException or Win32Exception) { process = null; }
        // A document association can open a tab or delegate to an existing process. Its newly visible window
        // cannot be tied to this particular file. Only observe the single new process proven to be this launch.
        if (kind == "파일" && !NewDocumentProcess(launchTime, process?.Started))
            return "파일 열기를 요청했습니다. 연결 앱의 새 창을 확인하지 못해 창 위치는 변경하지 않았습니다.";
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
                    launchTime, before, beforeActivation, id, hostId, Current, packaged, strictOwnership));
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

    internal static bool NewDocumentProcess(DateTime launchTime, DateTime? created) => created is { } time && time >= launchTime;

    private const string InterruptedPlacement = "실행 중 선택한 모니터 연결이 끊겼습니다. 열린 창 위치를 확인해 주세요.";

    private static Report Observed(Display screen) => new($"{screen.Label}에서 창을 확인했습니다.", Outcome.Confirmed);

    private sealed record Placement(Display? Screen, bool ReachedTarget = false, bool Ambiguous = false);
    private static readonly Guid AppUserModelPropertySet = new("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3");
    private sealed record AppWindow(nint Handle, uint ProcessId, uint ThreadId, string Class, bool Visible, bool Minimized, string Title);
    private sealed record AppProcess(uint Id, DateTime Started, string? Image, string? AppId);
    private sealed record Candidate(AppWindow Window, AppProcess Process, bool ObserveActivation, bool ObservePage);

    private Placement FindAndPlace(string executable, string? appId, string? folder, Uri? browserPage, AppProcess? launched,
        DateTime launchTime, Dictionary<nint, AppWindow> before, (nint Window, uint? InputTick) beforeActivation,
        string? id, string? hostId, Func<bool> current, bool packaged, bool strictOwnership)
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
                    // A deck may only reposition a window created by this activation. A single-instance app
                    // can reuse an existing window: leave it where it was, even if it took focus.
                    if (strictOwnership && (!fresh || !IsLaunchWindow(window.Handle))) continue;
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
                    if (strictOwnership && (browserPage != null ? !ShowsBrowserPage(window.Handle, browserPage, exact: true)
                        : folder == null && !direct)) continue;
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
                            if (strictOwnership && browserPage != null && !ShowsBrowserPage(next.Window.Handle, browserPage, exact: true)) return false;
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

    // Input method indicators and other non-activating tool windows can belong to the launched process.
    // They cannot identify the application window and must never be repositioned or counted as candidates.
    private static bool IsLaunchWindow(nint handle)
    {
        const int toolWindow = 0x80, noActivate = 0x08000000;
        return (GetWindowLongW(handle, -20) & (toolWindow | noActivate)) == 0 &&
            GetWindowRect(handle, out var frame) && frame.Right > frame.Left && frame.Bottom > frame.Top;
    }

    private static bool ShowsBrowserPage(nint handle, Uri requested, bool exact = false)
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
                MatchesBrowserAddress(requested, ((ValuePattern)value).Current.Value, allowElision: !exact);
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

    protected static bool Same(string? left, string right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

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

    [DllImport("user32.dll")] private static extern int GetWindowLongW(nint hwnd, int index);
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
