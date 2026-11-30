using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Forms;

namespace ProPig.Habits;

internal sealed class PcMiraBoxMonitor(Func<PcMiraBoxMonitor.Display[]>? inventory = null,
    Func<string, string?>? browser = null,
    Func<ProcessStartInfo, PcMiraBoxMonitor.Display, Func<bool>, Task<bool>>? place = null)
{
    internal sealed record Display(string Id, string DeviceName, string Label);
    private Display[] Displays() => inventory?.Invoke() ?? ReadDisplays();
    internal PcLocalMiraMonitor[] Options() => Displays().Select(screen => new PcLocalMiraMonitor(screen.Id, screen.Label)).ToArray();
    internal bool HasDisplay(string id) => Displays().Any(screen => screen.Id == id);

    internal async Task<string> LaunchOnDisplay(ProcessStartInfo launch, string kind, string id,
        Action<ProcessStartInfo> startNormally, Func<bool> stillConnected, Func<string?>? validateLaunch = null)
    {
        const string cancelled = "계정 또는 위젯 연결이 변경되어 요청을 취소했습니다.";
        const string missing = "선택한 모니터 연결이 끊겼습니다. Windows 기본 위치로 실행을 요청했습니다.";
        string? Validate() => !stillConnected() ? cancelled : validateLaunch?.Invoke();
        string DefaultLocation(string message, ProcessStartInfo request)
        {
            if (Validate() is string error) return error;
            startNormally(request);
            return message;
        }
        if (!stillConnected()) return cancelled;
        var selected = Displays().SingleOrDefault(screen => screen.Id == id);
        if (selected == null) return DefaultLocation(missing, launch);
        var original = launch;

        if (kind == "웹")
        {
            var url = new Uri(launch.FileName);
            var executable = (browser ?? DefaultBrowser)(url.Scheme);
            var flag = Path.GetFileName(executable)?.ToLowerInvariant() switch
            {
                "chrome.exe" or "msedge.exe" or "brave.exe" or "vivaldi.exe" or "opera.exe" => "--new-window",
                "firefox.exe" => "-new-window",
                _ => null
            };
            if (flag == null) return DefaultLocation(
                "이 기본 브라우저에서는 모니터를 지정할 수 없습니다. Windows 기본 위치로 열기를 요청했습니다.", original);
            launch = new ProcessStartInfo(executable!);
            launch.ArgumentList.Add(flag);
            launch.ArgumentList.Add(url.AbsoluteUri);
        }

        var before = place == null ? DesktopWindows(visibleOnly: false).Select(window => window.Handle).ToHashSet() : [];
        if (!HasDisplay(id)) return DefaultLocation(missing, original);
        if (Validate() is string error) return error;
        bool placed;
        if (place != null) placed = await place(launch, selected, stillConnected);
        else
        {
            using var started = Process.Start(launch);
            placed = started != null && await Task.Run(() => FindAndPlace(started, launch.FileName, before, id, stillConnected));
        }
        if (!HasDisplay(id)) return "실행을 요청하는 동안 대상 모니터 연결이 끊겼습니다. Windows에서 열린 창의 위치를 확인해 주세요.";
        return placed ? $"{selected.Label}에서 창을 확인했습니다."
            : "실행을 요청했습니다. 선택한 모니터에서 새 창을 확인하지 못했습니다. Windows에서 이미 열린 창을 확인해 주세요.";
    }

    private bool FindAndPlace(Process started, string executable, HashSet<nint> before, string id, Func<bool> stillConnected)
    {
        var previousDpi = SetThreadDpiAwarenessContext(-4); // Per-monitor v2 physical pixels.
        try
        {
            var childId = (uint)started.Id;
            AppWindow[] NewWindows() => DesktopWindows().Where(window => window.ProcessId == childId && !before.Contains(window.Handle)).Take(2).ToArray();
            bool Owns(AppWindow window) => !started.HasExited && MatchesExecutable(window.ProcessId, executable) && NewWindows() is [var only] && only == window;
            var deadline = Stopwatch.StartNew();
            AppWindow? candidate = null;
            long firstSeen = 0;
            while (deadline.ElapsedMilliseconds < 5000 && stillConnected() && !started.HasExited)
            {
                var target = Displays().SingleOrDefault(display => display.Id == id);
                if (target == null) return false;
                var windows = NewWindows();
                if (windows.Length > 1) return false;
                if (windows is [var next])
                {
                    if (candidate != null && candidate != next) return false;
                    if (candidate == null) firstSeen = deadline.ElapsedMilliseconds;
                    candidate = next;
                    if (deadline.ElapsedMilliseconds - firstSeen >= 700 && Owns(next))
                        return Place(next, target, stillConnected, () => Owns(next));
                }
                Thread.Sleep(80);
            }
            return false;
        }
        finally { if (previousDpi != 0) SetThreadDpiAwarenessContext(previousDpi); }
    }

    private bool Place(AppWindow window, Display target, Func<bool> stillConnected, Func<bool> ownsWindow)
    {
        var handle = window.Handle;
        const int restore = 9, maximize = 3;
        const uint moveFlags = 0x4000 | 0x0200 | 0x0010 | 0x0004; // ASYNCWINDOWPOS | NOOWNERZORDER | NOACTIVATE | NOZORDER
        bool CanPlace() => stillConnected() && ownsWindow() && !IsIconic(handle) &&
            Displays().Any(display => display.Id == target.Id && display.DeviceName == target.DeviceName);
        bool OnTarget() => Screen.FromHandle(handle).DeviceName == target.DeviceName;
        bool WaitFor(Func<bool> condition)
        {
            for (var i = 0; i < 10 && CanPlace(); i++)
            {
                if (condition()) return true;
                Thread.Sleep(65);
            }
            return false;
        }
        if (!CanPlace()) return false;
        if (OnTarget()) return true;
        var maximized = IsZoomed(handle);
        var restoreRequested = false;
        try
        {
            if (maximized)
            {
                restoreRequested = ShowWindowAsync(handle, restore);
                if (!restoreRequested || !WaitFor(() => !IsZoomed(handle))) return false;
            }
            var screen = Screen.AllScreens.SingleOrDefault(display => display.DeviceName == target.DeviceName);
            if (screen == null || !GetWindowRect(handle, out var rect)) return false;
            var area = screen.WorkingArea;
            var width = Math.Min(area.Width, rect.Right - rect.Left);
            var height = Math.Min(area.Height, rect.Bottom - rect.Top);
            var left = area.Left + (area.Width - width) / 2;
            var top = area.Top + (area.Height - height) / 2;
            if (width <= 0 || height <= 0 || !CanPlace() || !SetWindowPos(handle, 0, left, top, width, height, moveFlags) || !WaitFor(OnTarget))
                return false;
            if (!maximized) return true;
            if (!CanPlace() || !ShowWindowAsync(handle, maximize)) return false;
            restoreRequested = false;
            return WaitFor(() => IsZoomed(handle) && OnTarget());
        }
        finally
        {
            // If placement is interrupted, restore the original show state on the same window.
            GetWindowThreadProcessId(handle, out var owner);
            if (restoreRequested && owner == window.ProcessId && IsWindowVisible(handle) && !IsIconic(handle))
                ShowWindowAsync(handle, maximize);
        }
    }

    private static Display[] ReadDisplays()
    {
        var displays = new List<Display>();
        foreach (var screen in Screen.AllScreens.Take(32))
        {
            var interfaces = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (uint i = 0; i < 32; i++)
            {
                var monitor = new DisplayDevice { Size = Marshal.SizeOf<DisplayDevice>() };
                if (!EnumDisplayDevices(screen.DeviceName, i, ref monitor, 1)) break; // EDD_GET_DEVICE_INTERFACE_NAME
                if ((monitor.Flags & 1) != 0 && !string.IsNullOrWhiteSpace(monitor.Id)) interfaces.Add(monitor.Id);
            }
            if (interfaces.Count != 1) continue;
            var id = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(interfaces.Single().ToUpperInvariant())).AsSpan(0, 16));
            const string prefix = @"\\.\DISPLAY";
            var number = screen.DeviceName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? screen.DeviceName.AsSpan(prefix.Length) : [];
            var label = int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var n)
                ? $"디스플레이 {n}" : $"디스플레이 {displays.Count + 1}";
            if (screen.Primary) label += " (주 모니터)";
            displays.Add(new(id, screen.DeviceName, label));
        }
        return displays.GroupBy(display => display.Id).Where(group => group.Count() == 1).Select(group => group.Single()).ToArray();
    }

    private static string? DefaultBrowser(string scheme)
    {
        var path = new StringBuilder(1024);
        uint size = (uint)path.Capacity;
        return AssocQueryString(0x1000, 2, scheme, "open", path, ref size) == 0 && Path.IsPathFullyQualified(path.ToString())
            && File.Exists(path.ToString()) ? path.ToString() : null;
    }

    private sealed record AppWindow(nint Handle, uint ProcessId);

    private static List<AppWindow> DesktopWindows(bool visibleOnly = true)
    {
        var windows = new List<AppWindow>();
        EnumWindows((handle, _) =>
        {
            if (visibleOnly && (!IsWindowVisible(handle) || GetWindow(handle, 4) != 0 ||
                DwmGetWindowAttribute(handle, 14, out var cloaked, sizeof(uint)) == 0 && cloaked != 0)) return true;
            GetWindowThreadProcessId(handle, out var pid);
            if (pid != 0) windows.Add(new(handle, pid));
            return true;
        }, 0);
        return windows;
    }

    private static bool MatchesExecutable(uint pid, string expected)
    {
        try
        {
            using var process = Process.GetProcessById((int)pid);
            return string.Equals(process.MainModule?.FileName, expected, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is Win32Exception or ArgumentException or InvalidOperationException) { return false; }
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

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    private delegate bool WindowCallback(nint window, nint data);
    [DllImport("user32.dll")] private static extern bool EnumWindows(WindowCallback callback, nint data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplayDevices(string device, uint index, ref DisplayDevice monitor, uint flags);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint processId);
    [DllImport("user32.dll")] private static extern nint SetThreadDpiAwarenessContext(nint value);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint window);
    [DllImport("user32.dll")] private static extern bool IsZoomed(nint window);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(nint window, int command);
    [DllImport("user32.dll")] private static extern nint GetWindow(nint window, uint relation);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint window, out Rect rect);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint window, uint attribute, out uint value, int size);
    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    private static extern int AssocQueryString(uint flags, uint type, string association, string extra, StringBuilder output, ref uint length);
}
