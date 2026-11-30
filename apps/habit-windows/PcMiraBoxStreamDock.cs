using System.Diagnostics;
using System.Globalization;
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
            if (matches.Count != 1 || matches[0].Current.ProcessId != (int)pid || !matches[0].Current.IsEnabled ||
                !matches[0].TryGetCurrentPattern(SelectionItemPattern.Pattern, out var pattern)) return null;
            return Guard(handle, pid, ((SelectionItemPattern)pattern).Select);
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
        var windows = new List<(nint Handle, uint Pid)>();
        EnumWindows((handle, _) =>
        {
            GetWindowThreadProcessId(handle, out var pid);
            if (trusted.Contains(pid) && IsVendorWindow(handle, pid)) windows.Add((handle, pid));
            return windows.Count < 2;
        }, 0);
        if (windows.Count != 1) return null;
        var (window, owner) = windows[0];
        try { return find(AutomationElement.FromHandle(window), window, owner); }
        catch (ElementNotAvailableException) { return null; }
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
    [DllImport("user32.dll")] private static extern bool EnumWindows(WindowCallback callback, nint data);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint processId);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(nint window, StringBuilder text, int length);
}
