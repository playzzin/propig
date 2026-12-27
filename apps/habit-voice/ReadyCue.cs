using System.Media;

// A quiet two-note earcon. Don't synthesize words into the room microphone.
// Play asynchronously without changing any system audio or mute setting.
// It rises once the app listens. Lower and falling, it says that a command did not work.
internal static class ReadyCue
{
    public static void Play(bool good) => _ = Task.Run(() =>
    {
        try
        {
            using var stream = Build(good);
            using var player = new SoundPlayer(stream);
            player.PlaySync();
        }
        catch (Exception e) when (e is InvalidOperationException or IOException or TimeoutException or
            System.ComponentModel.Win32Exception or PlatformNotSupportedException) { }
    });

    internal static MemoryStream Build(bool good)
    {
        var (first, second) = good ? (659.25, 987.77) : (440.0, 293.66);
        const int rate = 24000, samples = rate * 17 / 100;
        var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, System.Text.Encoding.ASCII, leaveOpen: true);
        writer.Write("RIFF"u8);
        writer.Write(36 + 2 * samples);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)1);
        writer.Write(rate);
        writer.Write(rate * 2);
        writer.Write((short)2);
        writer.Write((short)16);
        writer.Write("data"u8);
        writer.Write(2 * samples);
        for (int i = 0; i < samples; i++)
        {
            double t = (double)i / rate;
            double Note(double seconds, double hz) => seconds is > 0 and < .11 ?
                Math.Sin(2 * Math.PI * seconds * hz) * Math.Pow(Math.Sin(Math.PI * seconds / .11), 2) : 0;
            writer.Write((short)(3550 * (Note(t, first) + Note(t - .06, second))));
        }
        stream.Position = 0;
        return stream;
    }
}
