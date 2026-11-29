using System.Collections;
using System.Runtime.InteropServices;
using Microsoft.CSharp.RuntimeBinder;

namespace ProPig.Habits;

internal sealed record PcHardware
{
    private const ulong MaxSafeJsonInteger = 9_007_199_254_740_991;
    private static readonly HashSet<string> UnspecifiedBoardNames = new(StringComparer.OrdinalIgnoreCase)
        { "Default string", "To be filled by O.E.M.", "Not Specified", "Unknown" };

    public string? BoardManufacturer { get; init; }
    public string? BoardModel { get; init; }
    public string[] MemoryTypes { get; init; } = [];
    public int[] MemorySpeeds { get; init; } = [];
    public int? MemoryModules { get; init; }
    public ulong? MemoryInstalledBytes { get; init; }
    public ulong? MemoryUsableBytes { get; init; }
    public ulong? MemoryUsedBytes { get; init; }
    public int? CpuCores { get; init; }
    public int? CpuThreads { get; init; }
    public int OsBuild { get; init; } = Environment.OSVersion.Version.Build;
    public string OsArchitecture { get; init; } = RuntimeInformation.OSArchitecture.ToString();

    internal static PcHardware Read()
    {
        var hardware = new PcHardware
        {
            MemoryInstalledBytes = GetPhysicallyInstalledSystemMemory(out var kilobytes) && kilobytes is > 0 and <= MaxSafeJsonInteger / 1024
                ? kilobytes * 1024 : null,
        };
        object? locator = null, service = null;
        try
        {
            var type = Type.GetTypeFromProgID("WbemScripting.SWbemLocator");
            if (type == null || (locator = Activator.CreateInstance(type)) == null) return hardware;
            service = ((dynamic)locator).ConnectServer(".", @"root\cimv2");
            if (service == null) return hardware;

            var board = ReadRows(service, "Win32_BaseBoard", "Manufacturer", "Product").FirstOrDefault();
            var memory = ReadRows(service, "Win32_PhysicalMemory", "SMBIOSMemoryType", "MemoryType", "ConfiguredClockSpeed");
            var processors = ReadRows(service, "Win32_Processor", "NumberOfCores", "NumberOfLogicalProcessors");
            return hardware with
            {
                BoardManufacturer = BoardText(board?[0]),
                BoardModel = BoardText(board?[1]),
                MemoryTypes = memory.Select(row => MemoryType(Positive(row[0]) ?? 0, Positive(row[1]) ?? 0)).OfType<string>().Distinct().Order().ToArray(),
                MemorySpeeds = memory.Select(row => Positive(row[2])).OfType<int>().Distinct().Order().ToArray(),
                MemoryModules = memory.Count > 0 ? memory.Count : null,
                CpuCores = ProcessorCount(processors, 0),
                CpuThreads = ProcessorCount(processors, 1),
            };
        }
        catch (Exception error) when (IsWmiUnavailable(error)) { return hardware; }
        finally { Release(service); Release(locator); }
    }

    private static List<object?[]> ReadRows(object service, string table, params string[] fields)
    {
        object? result = null;
        var rows = new List<object?[]>();
        try
        {
            result = ((dynamic)service).ExecQuery($"SELECT {string.Join(", ", fields)} FROM {table}", "WQL", 0);
            foreach (object row in (IEnumerable)result!)
            {
                try { rows.Add(fields.Select(field => ReadProperty(row, field)).ToArray()); }
                finally { Release(row); }
            }
            return rows;
        }
        catch (Exception error) when (IsWmiUnavailable(error)) { return []; }
        finally { Release(result); }
    }

    private static object? ReadProperty(object row, string field)
    {
        object? properties = null, property = null;
        try
        {
            properties = ((dynamic)row).Properties_;
            property = ((dynamic)properties!).Item(field, 0);
            return ((dynamic)property!).Value;
        }
        finally { Release(property); Release(properties); }
    }

    private static int? ProcessorCount(List<object?[]> processors, int column)
    {
        var counts = processors.Select(row => Positive(row[column])).ToArray();
        return counts.Length > 0 && counts.All(count => count.HasValue) ? counts.Sum() : null;
    }

    private static int? Positive(object? value) => value switch
    {
        int number and > 0 and <= 100_000 => number,
        uint number and > 0 and <= 100_000 => (int)number,
        short number and > 0 => number,
        ushort number and > 0 => number,
        _ => null,
    };

    private static string? BoardText(object? value) => (value as string)?.Trim() is { Length: > 0 and <= 100 } text
        && !text.Any(char.IsControl) && !UnspecifiedBoardNames.Contains(text) ? text : null;

    internal static string? MemoryType(int smbios, int cim) => smbios switch
    {
        27 => "LPDDR", 28 => "LPDDR2", 29 => "LPDDR3", 30 => "LPDDR4",
        32 => "HBM", 33 => "HBM2", 34 => "DDR5", 35 => "LPDDR5", 36 => "HBM3",
        _ => (smbios is 0 or 1 or 2 ? cim : smbios) switch
        {
            17 => "SDRAM", 20 => "DDR", 21 => "DDR2", 22 => "DDR2 FB-DIMM", 24 => "DDR3", 26 => "DDR4", _ => null,
        },
    };

    private static bool IsWmiUnavailable(Exception error) => error is COMException or UnauthorizedAccessException or InvalidCastException or RuntimeBinderException;

    private static void Release(object? value)
    {
        if (value != null && Marshal.IsComObject(value)) Marshal.ReleaseComObject(value);
    }

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetPhysicallyInstalledSystemMemory(out ulong totalMemoryInKilobytes);
}
