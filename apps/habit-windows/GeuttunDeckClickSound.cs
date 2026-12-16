using System.IO;
using System.Media;

namespace ProPig.Habits;

internal static class GeuttunDeckClickSound
{
    // The desktop entry point enables audio. Hosted views can supply their own feedback.
    internal static Action? Output { get; set; }
    private static int playing;
    private static readonly Lazy<SoundPlayer> Player = new(() => new SoundPlayer(new MemoryStream(Click(), false)));

    internal static void Play()
    {
        // Never block a launch or build up delayed clicks during rapid input.
        if (Interlocked.Exchange(ref playing, 1) != 0) return;
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try { Player.Value.PlaySync(); }
            catch (Exception e) when (e is IOException or InvalidOperationException or TimeoutException
                or System.ComponentModel.Win32Exception or System.Runtime.InteropServices.ExternalException)
            { System.Diagnostics.Trace.TraceWarning("Button sound unavailable: {0}", e.GetType().Name); }
            finally { Volatile.Write(ref playing, 0); }
        });
    }

    internal static byte[] Click()
    {
        // A short, low-volume wooden tap, mono PCM with a soft attack and decay.
        const int rate = 24000, count = 960;
        using var stream = new MemoryStream();
        using var output = new BinaryWriter(stream);
        output.Write("RIFF"u8); output.Write(36 + count * 2); output.Write("WAVEfmt "u8);
        output.Write(16); output.Write((short)1); output.Write((short)1);
        output.Write(rate); output.Write(rate * 2); output.Write((short)2); output.Write((short)16);
        output.Write("data"u8); output.Write(count * 2);
        for (int i = 0; i < count; i++)
        {
            double t = i / (double)rate;
            double tone = Math.Sin(Math.Tau * 870 * t) + .45 * Math.Sin(Math.Tau * 1780 * t);
            double level = Math.Min(1, i / 24d) * Math.Exp(-165 * t) * (1 - i / (double)(count - 1));
            output.Write((short)(4800 * tone * level));
        }
        return stream.ToArray();
    }
}
