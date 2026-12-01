using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Automation;

namespace ProPig.Habits;

internal interface IPcMiraBoxControls
{
    Action? FindProfile(string title);
    Action? FindPage(int number, int count);
}

// Scoped to the installed vendor UI in this Windows session. All searches and
// pattern calls run on the sync worker, outside the WPF dispatcher.
internal sealed class PcMiraBoxStreamDock(string[] installedPaths) : IPcMiraBoxControls
{
    public Action? FindProfile(string title)
    {
        return Find((root, handle, pid) =>
        {
            var matches = root.FindAll(TreeScope.Descendants, new AndCondition(
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.RadioButton),
                new PropertyCondition(AutomationElement.NameProperty, title)));
            if (matches.Count != 1 || matches[0].Current.ProcessId != (int)pid || !matches[0].Current.IsEnabled) return null;
            if (matches[0].TryGetCurrentPattern(SelectionItemPattern.Pattern, out var select))
                return Guard(handle, pid, ((SelectionItemPattern)select).Select);
            if (matches[0].TryGetCurrentPattern(InvokePattern.Pattern, out var invoke))
                return Guard(handle, pid, ((InvokePattern)invoke).Invoke);
            return null;
        });
    }

    public Action? FindPage(int number, int count)
    {
        return Find((root, handle, pid) =>
        {
            var button = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button);
            var anchors = root.FindAll(TreeScope.Descendants, new AndCondition(button,
                new PropertyCondition(AutomationElement.NameProperty, "1")));
            AutomationElement? target = null;
            foreach (AutomationElement anchor in anchors)
            {
                var group = TreeWalker.RawViewWalker.GetParent(anchor);
                if (group == null) continue;
                var numbered = new Dictionary<int, AutomationElement>();
                foreach (AutomationElement child in group.FindAll(TreeScope.Children, button))
                {
                    var name = child.Current.Name;
                    if (!int.TryParse(name, NumberStyles.None, CultureInfo.InvariantCulture, out var value)) continue;
                    if (value < 1 || value > count || name != value.ToString(CultureInfo.InvariantCulture) || !numbered.TryAdd(value, child))
                    {
                        numbered.Clear();
                        break;
                    }
                }
                if (numbered.Count != count) continue;
                if (target != null) return null;
                target = numbered[number];
            }
            if (target == null || target.Current.ProcessId != (int)pid || !target.Current.IsEnabled ||
                !target.TryGetCurrentPattern(InvokePattern.Pattern, out var pattern))
                return null;
            return Guard(handle, pid, ((InvokePattern)pattern).Invoke);
        });
    }

    private Action? Find(Func<AutomationElement, nint, uint, Action?> find)
    {
        if (FindVendorWindow() is not { } window) return null;
        Action? Query()
        {
            try
            {
                return IsVendorWindow(window.Handle, window.Owner)
                    ? find(AutomationElement.FromHandle(window.Handle), window.Handle, window.Owner) : null;
            }
            catch (ElementNotAvailableException) { return null; }
        }
        var action = Query();
        if (action != null) return action;

        // Qt also rebuilds the pager in an already-visible window after a page change.
        if (!IsWindowVisible(window.Handle) || IsIconic(window.Handle))
            Guard(window.Handle, window.Owner, () => Restore(window.Handle))();
        for (var attempt = 0; attempt < 5; attempt++)
        {
            Thread.Sleep(80);
            if (Query() is { } restored) return restored;
        }
        return null;
    }

    internal string Open()
    {
        if (FindVendorWindow() is { } window)
        {
            Guard(window.Handle, window.Owner, () => Restore(window.Handle))();
            SetForegroundWindow(window.Handle);
            return "Stream Dock 제어판 열기를 요청했습니다.";
        }
        var exe = installedPaths.FirstOrDefault(File.Exists);
        if (exe == null) return "Stream Dock 제어판을 찾지 못했습니다.";
        using var process = Process.Start(new ProcessStartInfo(exe)
        {
            UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe)!
        });
        return "Windows에 Stream Dock 제어판 열기를 요청했습니다.";
    }

    private static void Restore(nint window) => ShowWindowAsync(window, IsIconic(window) ? 9 : 4);

    private (nint Handle, uint Owner)? FindVendorWindow()
    {
        using var self = Process.GetCurrentProcess();
        var trusted = new HashSet<uint>();
        foreach (var process in Process.GetProcessesByName("StreamDock"))
        {
            using (process)
            {
                if (IsVendorProcess(process, self.SessionId)) trusted.Add((uint)process.Id);
            }
        }
        if (trusted.Count == 0) return null;
        var windows = new List<(nint Handle, uint Owner)>();
        EnumWindows((handle, _) =>
        {
            GetWindowThreadProcessId(handle, out var pid);
            if (trusted.Contains(pid) && IsVendorWindow(handle, pid)) windows.Add((handle, pid));
            return windows.Count < 2;
        }, 0);
        return windows.Count == 1 ? windows[0] : null;
    }

    private Action Guard(nint handle, uint owner, Action invoke) => () =>
    {
        using var self = Process.GetCurrentProcess();
        using var process = Process.GetProcessById((int)owner);
        if (!IsVendorProcess(process, self.SessionId) || !IsVendorWindow(handle, owner)) throw new InvalidOperationException();
        invoke();
    };

    private bool IsVendorProcess(Process process, int session)
    {
        try
        {
            return process.SessionId == session &&
                installedPaths.Contains(process.MainModule?.FileName, StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { return false; }
    }

    private static bool IsVendorWindow(nint handle, uint owner)
    {
        GetWindowThreadProcessId(handle, out var process);
        // Stream Dock may keep its titled top-level window in the tray with its UIA tree still available.
        if (process != owner) return false;
        var title = new StringBuilder(256);
        GetWindowText(handle, title, title.Capacity);
        return title.ToString().StartsWith("Stream Dock", StringComparison.Ordinal);
    }

    private delegate bool WindowCallback(nint window, nint data);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint window);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(nint window, int command);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll")] private static extern bool EnumWindows(WindowCallback callback, nint data);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint processId);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(nint window, StringBuilder text, int length);
}
