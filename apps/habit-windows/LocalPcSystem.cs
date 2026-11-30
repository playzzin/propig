using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace ProPig.Habits;

// The local renderer reads Windows counters without starting the AI or cloud providers.
internal sealed class LocalPcSystem : IDisposable
{
    private readonly PcSystemResources resources = new(driveScanIntervalMs: 20_000);
    private readonly PcWindowsSensors sensors;
    private Task<PcHardware>? hardware;
    private ulong previousIdle, previousTotal;
    private readonly string? cpuName, gpuName;

    internal LocalPcSystem()
    {
        try
        {
            using var cpu = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            cpuName = (cpu?.GetValue("ProcessorNameString") as string)?.Trim();
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException) { }
        string? displayName = null;
        for (uint i = 0; i < 32; i++)
        {
            var adapter = new DisplayDevice { Size = Marshal.SizeOf<DisplayDevice>() };
            if (!EnumDisplayDevices(null, i, ref adapter, 0)) break;
            if ((adapter.Flags & 4) == 0) continue;
            displayName = adapter.Name;
            gpuName = adapter.Description;
            break;
        }
        sensors = new(displayName, refreshMilliseconds: 2000);
    }

    internal (PcSystem System, PcSensors? Sensors) Read()
    {
        double? cpu = null;
        if (GetSystemTimes(out var idle, out var kernel, out var user))
        {
            var total = kernel + user;
            if (previousTotal > 0 && total > previousTotal && idle >= previousIdle)
                cpu = UsedPercent(total - previousTotal, idle - previousIdle);
            previousTotal = total;
            previousIdle = idle;
        }
        var memory = new MemoryStatus { Size = (uint)Marshal.SizeOf<MemoryStatus>() };
        var hasMemory = GlobalMemoryStatusEx(ref memory);
        hardware ??= Task.Run(PcHardware.Read);
        var details = hardware.IsCompletedSuccessfully ? hardware.Result : new PcHardware();
        if (hasMemory && memory.TotalPhysical > 0 && memory.FreePhysical <= memory.TotalPhysical)
            details = details with { MemoryUsableBytes = memory.TotalPhysical, MemoryUsedBytes = memory.TotalPhysical - memory.FreePhysical };
        return (new(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), cpu,
            hasMemory ? UsedPercent(memory.TotalPhysical, memory.FreePhysical) : null,
            hasMemory ? UsedPercent(memory.TotalPage, memory.FreePage) : null, null, cpuName, gpuName,
            resources.Drives(), resources.Network()) { Hardware = details,
                MemoryAvailableBytes = details.MemoryUsedBytes.HasValue ? memory.FreePhysical : null }, sensors.Sample());
    }

    internal void Pause() => previousTotal = 0;

    public void Dispose() => sensors.Dispose();

    private static double? UsedPercent(ulong total, ulong free) =>
        total == 0 || free > total ? null : Math.Round(100d * (total - free) / total, 1);

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Size, Load;
        public ulong TotalPhysical, FreePhysical, TotalPage, FreePage, TotalVirtual, FreeVirtual, Extended;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DisplayDevice
    {
        public int Size;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string? Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string? Description;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string? Id;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string? Key;
    }

    [DllImport("kernel32.dll")] private static extern bool GetSystemTimes(out ulong idle, out ulong kernel, out ulong user);
    [DllImport("kernel32.dll")] private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool EnumDisplayDevices(
        string? device, uint index, ref DisplayDevice display, uint flags);
}
