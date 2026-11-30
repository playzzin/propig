using System.IO;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using Windows.Networking.Connectivity;

namespace ProPig.Habits;

internal sealed record PcDrive(string Letter, long TotalBytes, long FreeBytes);
internal sealed record PcNetworkRate(double ReceiveBytesPerSecond, double SendBytesPerSecond);

internal sealed class PcSystemResources(int driveScanIntervalMs = 15_000)
{
    private PcDrive[] drives = [];
    private Task<PcDrive[]>? scan;
    private long nextScan;
    private Guid? adapterId;
    private NetworkInterface? adapter;
    private NetworkCounters? previous;

    // A sleeping or disconnected disk must not block the widget's dispatcher.
    internal PcDrive[] Drives()
    {
        if (scan?.IsCompletedSuccessfully == true) drives = scan.Result;
        var now = Environment.TickCount64;
        if (now >= nextScan && (scan == null || scan.IsCompleted))
        {
            nextScan = now + driveScanIntervalMs;
            scan = Task.Run(ReadDrives);
        }
        return drives;
    }

    private static PcDrive[] ReadDrives()
    {
        var result = new List<PcDrive>();
        try
        {
            foreach (var drive in DriveInfo.GetDrives())
            {
                try
                {
                    if (drive.DriveType is not (DriveType.Fixed or DriveType.Removable) || !drive.IsReady) continue;
                    var root = drive.Name;
                    if (root.Length != 3 || !char.IsAsciiLetter(root[0]) || root[1] != ':') continue;
                    var total = drive.TotalSize;
                    var free = drive.TotalFreeSpace;
                    if (total > 0 && free >= 0 && free <= total)
                        result.Add(new(root[..2].ToUpperInvariant(), total, free));
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        return result.ToArray();
    }

    internal readonly record struct NetworkCounters(Guid Adapter, long AtMilliseconds, long Received, long Sent);

    internal static PcNetworkRate? Rate(NetworkCounters? previous, NetworkCounters current)
    {
        if (previous is not { } first || first.Adapter != current.Adapter ||
            first.Received < 0 || first.Sent < 0 || current.Received < first.Received || current.Sent < first.Sent)
            return null;
        var elapsed = current.AtMilliseconds - first.AtMilliseconds;
        // A shared PC with no local widget samples about once a minute.
        if (elapsed is <= 0 or > 150_000) return null;
        return new((current.Received - first.Received) * 1000d / elapsed, (current.Sent - first.Sent) * 1000d / elapsed);
    }

    internal PcNetworkRate? Network()
    {
        try
        {
            var id = NetworkInformation.GetInternetConnectionProfile()?.NetworkAdapter?.NetworkAdapterId;
            if (id.HasValue)
            {
                if (adapter == null || id != adapterId)
                {
                    adapter = NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(candidate =>
                        Guid.TryParse(candidate.Id, out var candidateId) && candidateId == id);
                    adapterId = id;
                }
                if (adapter != null)
                {
                    var stats = adapter.GetIPStatistics();
                    var current = new NetworkCounters(id.Value, Environment.TickCount64, stats.BytesReceived, stats.BytesSent);
                    var rate = Rate(previous, current);
                    previous = current;
                    return rate;
                }
            }
        }
        catch (Exception e) when (e is NetworkInformationException or COMException or UnauthorizedAccessException) { }
        adapter = null;
        previous = null;
        return null;
    }
}
