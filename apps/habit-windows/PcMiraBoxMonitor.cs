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
        Action<ProcessStartInfo> startNormally, Func<bool> stillConnected)
    {
        const string cancelled = "계정 또는 위젯 연결이 변경되어 요청을 취소했습니다.";
        if (!stillConnected()) return cancelled;
        var selected = Displays().SingleOrDefault(screen => screen.Id == id);
        if (selected == null)
        {
            if (!stillConnected()) return cancelled;
            startNormally(launch);
            return "선택한 모니터 연결이 끊겼습니다. Windows 기본 위치로 실행을 요청했습니다.";
        }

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
            if (flag == null)
            {
                if (!stillConnected()) return cancelled;
                startNormally(launch);
                return "이 기본 브라우저에서는 모니터를 지정할 수 없습니다. Windows 기본 위치로 열기를 요청했습니다.";
            }
            launch = new ProcessStartInfo(executable!);
            launch.ArgumentList.Add(flag);
            launch.ArgumentList.Add(url.AbsoluteUri);
        }

        if (!stillConnected()) return cancelled;
        var placed = await (place ?? StartAndPlace)(launch, selected, stillConnected);
        return placed ? $"{selected.Label}에서 창을 확인했습니다."
            : "실행을 요청했습니다. 선택한 모니터에서 새 창을 확인하지 못했습니다.";
    }

    private async Task<bool> StartAndPlace(ProcessStartInfo start, Display target, Func<bool> stillConnected)
    {
        var before = DesktopWindows(visibleOnly: false).Select(window => window.Handle).ToHashSet();
        if (!stillConnected()) return false;
        using var launched = Process.Start(start);
        var childId = launched?.Id;
        return await Task.Run(() =>
        {
            var previousDpi = SetThreadDpiAwarenessContext(-4); // Per-monitor v2 physical pixels.
            try
            {
                var deadline = Stopwatch.StartNew();
                AppWindow? candidate = null;
                while (deadline.ElapsedMilliseconds < 5000 && stillConnected())
                {
                    var current = Displays().SingleOrDefault(display => display.Id == target.Id);
                    if (current == null) return false;
                    var matches = DesktopWindows().Where(window => !before.Contains(window.Handle) &&
                        (window.ProcessId == childId || MatchesExecutable(window.ProcessId, start.FileName))).Take(2).ToArray();
                    if (matches.Length == 1 && matches[0] == candidate && stillConnected())
                        return Place(matches[0], current, stillConnected);
                    candidate = matches.Length == 1 ? matches[0] : null;
                    Thread.Sleep(160);
                }
                return false;
            }
            finally { if (previousDpi != 0) SetThreadDpiAwarenessContext(previousDpi); }
        });
    }

    private bool Place(AppWindow window, Display target, Func<bool> stillConnected)
    {
        bool SameDisplay() => Displays().Any(display => display.Id == target.Id && display.DeviceName == target.DeviceName);
        GetWindowThreadProcessId(window.Handle, out var processId);
        if (processId != window.ProcessId || !IsWindowVisible(window.Handle) || IsIconic(window.Handle) || !SameDisplay()) return false;
        var screen = Screen.AllScreens.SingleOrDefault(display => display.DeviceName == target.DeviceName);
        if (screen == null) return false;
        if (Screen.FromHandle(window.Handle).DeviceName == screen.DeviceName) return true;
        if (IsZoomed(window.Handle) || !GetWindowRect(window.Handle, out var rect)) return false;
        var area = screen.WorkingArea;
        var width = Math.Min(area.Width, rect.Right - rect.Left);
        var height = Math.Min(area.Height, rect.Bottom - rect.Top);
        var left = area.Left + (area.Width - width) / 2;
        var top = area.Top + (area.Height - height) / 2;
        if (width <= 0 || height <= 0 || !SetWindowPos(window.Handle, 0, left, top, width, height, 0x4214)) return false;
        for (var i = 0; i < 8 && stillConnected(); i++)
        {
            if (!SameDisplay()) return false;
            GetWindowThreadProcessId(window.Handle, out processId);
            if (processId != window.ProcessId) return false;
            if (Screen.FromHandle(window.Handle).DeviceName == screen.DeviceName) return true;
            Thread.Sleep(65);
        }
        return false;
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
    [DllImport("user32.dll")] private static extern nint GetWindow(nint window, uint relation);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint window, out Rect rect);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint window, uint attribute, out uint value, int size);
    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    private static extern int AssocQueryString(uint flags, uint type, string association, string extra, StringBuilder output, ref uint length);
}
