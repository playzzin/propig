using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Automation;

namespace ProPig.Habits;

internal sealed partial class PcMiraBoxMonitor
{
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
}
