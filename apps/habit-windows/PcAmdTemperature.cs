using System.IO;
using System.IO.MemoryMappedFiles;

namespace ProPig.Habits;

internal static class PcAmdTemperature
{
    // AMD Software's CPU Metrics Server. The request byte and event ask for one telemetry sample.
    // The layout is also exercised by the MIT-licensed win11-taskbar-power-hud CPU reader.
    private const string Channel = @"Local\954b280e-5529-4492-bab2-bb7a502552f8";
    private const int TemperatureSupported = 0x78, SampleStart = 0x1C8, SampleWords = 4, TemperatureWord = 2;
    private static readonly object Gate = new();
    private static long nextRequest;
    private static double? cached;

    internal static double? Read()
    {
        lock (Gate)
        {
            var now = Environment.TickCount64;
            if (now < nextRequest) return cached;
            nextRequest = now + 2500;
            cached = Request();
            return cached;
        }
    }

    private static double? Request()
    {
        try
        {
            using var mapping = MemoryMappedFile.OpenExisting(Channel, MemoryMappedFileRights.ReadWrite);
            using var signal = EventWaitHandle.OpenExisting(Channel + "_event");
            using var view = mapping.CreateViewAccessor(0, 0x1F8, MemoryMappedFileAccess.ReadWrite);
            if (view.ReadUInt16(TemperatureSupported) != 1 || view.ReadByte(0) > 1) return null;

            var previous = new long[SampleWords];
            var sample = new long[SampleWords];
            view.ReadArray(SampleStart, previous, 0, SampleWords);
            view.Write(0, (byte)1);
            if (!signal.Set()) return null;
            for (var attempt = 0; attempt < 10; attempt++)
            {
                Thread.Sleep(45);
                view.ReadArray(SampleStart, sample, 0, SampleWords);
                if (sample.AsSpan().SequenceEqual(previous)) continue;
                var temperature = BitConverter.Int64BitsToDouble(sample[TemperatureWord]);
                if (temperature is > 0 and < 150) return Math.Round(temperature, 1);
            }
            return null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or
            WaitHandleCannotBeOpenedException or ArgumentException)
        {
            return null;
        }
    }
}
