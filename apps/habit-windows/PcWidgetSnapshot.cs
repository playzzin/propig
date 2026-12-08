using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Win32;

namespace ProPig.Habits;

internal sealed record PcSystem(long UpdatedAt, double? Cpu, double? Ram, double? Swap, double? Disk, string? CpuName, string? GpuName,
    PcDrive[] Drives, PcNetworkRate? Network)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PcHardware? Hardware { get; init; }
}
internal sealed record PcSensors(long UpdatedAt, double? CpuTemp, double? GpuTemp, double? Gpu, string? CpuTempSource = null);
internal sealed record PcProvider(string Id, string Status, double? Short, double? Weekly, long? ShortReset, long? WeeklyReset, long? MeasuredAt = null, string? AuthStatus = null)
{
    // Local-only details. They stay on this PC and are removed before web sharing (PcUsage.ForSharing).
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Plan { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PcLimit[]? Limits { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PcSpend? Today { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Source { get; init; }
}
// Remaining share of one limit window. Expired: its reset passed, so it is shown as full until the next reading.
internal sealed record PcLimit(string Id, double Remaining, long? ResetsAt, int? Minutes, string? Model = null, long? Eta = null, bool Expired = false);
// Today's weighted tokens and the cost they would have at API list prices (null when no model was priced).
internal sealed record PcSpend(string Date, long Tokens, double? Cost, long Unpriced);
internal sealed record PcDay(string Date, long? Tokens);
internal sealed record PcReset(string Granted, string? Expires);
internal sealed record PcUsage(long UpdatedAt, PcProvider[] Providers, PcDay[] Daily, PcReset[] Resets, PcDay[]? ClaudeDaily = null)
{
    internal PcUsage ForSharing() => this with
    {
        Providers = Providers.Select(provider => provider with { Plan = null, Limits = null, Today = null, Source = null }).ToArray()
    };
}
internal sealed record PcSlot(int Index, string Label, bool Runnable = false);
internal sealed record PcMiraBox(long UpdatedAt, int Profiles, int Pages, int Keys, PcSlot[] Slots, bool? Online, long? LayoutId);
internal sealed record PcLocalMiraKey(int Index, string Kind, string? Title, string? Art, string Mode, string? UnavailableReason = null,
    string? State = null, string? Detail = null, string? Animation = null, string? Accent = null, string? Group = null,
    MiraBoxKnob Knob = MiraBoxKnob.None);
internal sealed record PcLocalMiraStatus(string? Codex, string? GitHub, string? GitHubFooter);
internal sealed record PcLocalMiraPage(string Id, int Number);
internal sealed record PcLocalMiraProfile(string Id, string? Title, string PreferredPageId, PcLocalMiraPage[] Pages);
internal sealed record PcLocalMiraLocation(string ProfileId, string PageId);
internal sealed record PcLocalMiraMonitor(string Id, string Label);
internal sealed record PcLocalMiraSettings(bool SyncDevice, string? MonitorId, PcLocalMiraMonitor[] Monitors, string? EffectiveMonitorId = null);
internal sealed record PcLocalMiraBox(long UpdatedAt, bool? Online, bool HasPage, long? LayoutId, string? ProfileTitle, PcLocalMiraKey[] Slots,
    PcLocalMiraProfile[] Profiles, PcLocalMiraLocation? DeviceActive, PcLocalMiraLocation? Selected, bool Following)
{
    public string Model { get; init; } = "xl";
    public string? UnavailableReason { get; init; }
    public string? SyncRevision { get; init; }
    public PcLocalMiraSettings? Settings { get; init; }
    public PcLocalMiraStatus? Status { get; init; }
}
internal sealed record PcShareItems(bool System, bool Usage, bool Mirabox)
{
    internal static readonly PcShareItems All = new(true, true, true);
}

internal sealed record PcSnapshot(int Version, long SampledAt, PcSystem System, PcSensors? Sensors, PcUsage? Usage, PcMiraBox? Mirabox)
{
    public string Source => "windows";
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PcMiraBox? MiraboxN4 { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Alias { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PcShareItems? SharedItems { get; init; }

    internal PcSnapshot ForSharing(string? alias, PcShareItems items) => this with
    {
        Alias = alias,
        SharedItems = items,
        System = items.System ? System : new(SampledAt, null, null, null, null, null, null, [], null),
        Sensors = items.System ? Sensors : null,
        Usage = items.Usage ? Usage?.ForSharing() : null,
        Mirabox = items.Mirabox ? Mirabox : null,
        MiraboxN4 = items.Mirabox ? MiraboxN4 : null
    };
}

internal sealed class PcWidgetSampler : IDisposable
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly PcWindowsSensors sensors;
    private readonly PcAiUsage ai = new();
    private readonly PcSystemResources resources = new();
    private ulong previousIdle, previousTotal;
    private PcSnapshot? last;
    private readonly string? cpuName, gpuName;
    private Task<PcHardware>? hardwareScan;
    private ulong? memoryUsableBytes, memoryUsedBytes;

    internal PcWidgetSampler()
    {
        string? displayName = null;
        try
        {
            using var cpu = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            cpuName = Model(cpu?.GetValue("ProcessorNameString") as string);
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException) { }
        for (uint n = 0; n < 32; n++)
        {
            var adapter = new DisplayDevice { Size = Marshal.SizeOf<DisplayDevice>() };
            if (!EnumDisplayDevices(null, n, ref adapter, 0)) break;
            if ((adapter.Flags & 4) != 0) { gpuName = Model(adapter.Description); displayName = adapter.Name; break; }
        }
        sensors = new PcWindowsSensors(displayName);
    }

    internal PcSnapshot Sample(bool includeHardware = false, bool includeUsage = true)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (last == null || now < last.SampledAt || now - last.SampledAt >= 1500) last = Capture(now);
        var sample = last with { Usage = includeUsage ? SampleUsage() : null };
        if (!includeHardware) return sample;
        hardwareScan ??= Task.Run(PcHardware.Read);
        var hardware = hardwareScan.IsCompletedSuccessfully ? hardwareScan.Result : new PcHardware();
        return sample with { System = last.System with { Hardware = hardware with
        {
            MemoryUsableBytes = memoryUsableBytes,
            MemoryUsedBytes = memoryUsedBytes,
        } } };
    }

    internal PcUsage SampleUsage() => ai.Sample();

    internal bool RefreshUsage() => ai.Refresh();

    private PcSnapshot Capture(long now)
    {
        double? cpu = null, disk = null;
        if (GetSystemTimes(out var idle, out var kernel, out var user))
        {
            var total = kernel + user;
            if (previousTotal > 0 && total > previousTotal && idle >= previousIdle)
                cpu = Percentage(total - previousTotal, idle - previousIdle);
            previousTotal = total;
            previousIdle = idle;
        }
        var memory = new MemoryStatus { Size = (uint)Marshal.SizeOf<MemoryStatus>() };
        var hasMemory = GlobalMemoryStatusEx(ref memory);
        memoryUsableBytes = hasMemory && memory.TotalPhysical > 0 ? memory.TotalPhysical : null;
        memoryUsedBytes = memoryUsableBytes != null && memory.FreePhysical <= memory.TotalPhysical
            ? memory.TotalPhysical - memory.FreePhysical : null;
        try
        {
            var drive = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory)!);
            if (drive.IsReady) disk = Percentage((ulong)drive.TotalSize, (ulong)drive.TotalFreeSpace);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        var system = new PcSystem(now, cpu, hasMemory ? Percentage(memory.TotalPhysical, memory.FreePhysical) : null,
            hasMemory ? Percentage(memory.TotalPage, memory.FreePage) : null, disk, cpuName, gpuName,
            resources.Drives(), resources.Network());
        return new(1, now, system, sensors.Sample(), null, PcMiraBoxDevice.Read()) { MiraboxN4 = PcMiraBoxDevice.Read(MiraBoxFamily.N4) };
    }

    public void Dispose()
    {
        sensors.Dispose();
        ai.Dispose();
    }

    private static string? Model(string? value) => value?.Trim() is { Length: > 0 and <= 100 } model && !model.Any(char.IsControl) ? model : null;
    private static double? Percentage(ulong total, ulong free) => total == 0 ? null : Math.Round(Math.Clamp(100d * (1d - (double)free / total), 0, 100), 1);

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus { public uint Size, Load; public ulong TotalPhysical, FreePhysical, TotalPage, FreePage, TotalVirtual, FreeVirtual, Extended; }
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
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool EnumDisplayDevices(string? name, uint index, ref DisplayDevice device, uint flags);
}
