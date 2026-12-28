using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using System.Threading.Channels;

// Resample the selected endpoint's shared mix. No "default" fallback at open time.
internal sealed class AudioInput
{
    readonly BufferedWaveProvider source;
    readonly ISampleProvider samples;
    readonly float[] frames = new float[1600];
    readonly byte[] pcm = new byte[3200];

    public AudioInput(WaveFormat format)
    {
        if (format.Channels is not (1 or 2) || format.SampleRate is < 8000 or > 192000)
            throw new NotSupportedException();
        source = new(format) { ReadFully = false };
        var input = source.ToSampleProvider();
        if (format.Channels == 2) input = new StereoToMonoSampleProvider(input);
        samples = format.SampleRate == 16000 ? input : new WdlResamplingSampleProvider(input, 16000);
    }

    public void Push(byte[] bytes, Action<byte[], int, int> sink)
    {
        source.AddSamples(bytes, 0, bytes.Length);
        // WDL performs a final short read when the source runs out. Keep enough
        // native frames for a full 100 ms output block, including filter history.
        while (source.BufferedDuration.TotalMilliseconds >= 115)
        {
            var count = samples.Read(frames, 0, frames.Length);
            if (count == 0) throw new IOException();
            int peak = 0;
            for (int i = 0; i < count; i++)
            {
                int n = (int)(Math.Clamp(frames[i], -1f, 1f) * 32767);
                peak = Math.Max(peak, Math.Abs(n));
                pcm[i * 2] = (byte)n;
                pcm[i * 2 + 1] = (byte)(n >> 8);
            }
            try { sink(pcm, count * 2, peak); }
            finally { Array.Clear(frames); Array.Clear(pcm); }
        }
    }
}

internal sealed class Capture
{
    // Blocks of 10 ms. A busy PC can need a moment to be sure of a word. Listen() gives up on audio that is too old long
    // before this is full.
    readonly Channel<(byte[] Data, long Time)> audio = Channel.CreateBounded<(byte[], long)>(
        new BoundedChannelOptions(200) { SingleReader = true, SingleWriter = true });
    readonly CancellationTokenSource cancel = new();
    public int Level;

    public void Stop() => cancel.Cancel();

    public async Task Listen(string root, string id, Action ready, Action<int> command, Action unclear)
    {
        var token = cancel.Token;
        using var model = new Command(root);
        token.ThrowIfCancellationRequested();
        using var devices = new MMDeviceEnumerator();
        using var mic = devices.GetDevice(id);
        if (mic.State != DeviceState.Active || mic.DataFlow != DataFlow.Capture ||
            !string.Equals(id, mic.ID, StringComparison.OrdinalIgnoreCase)) throw new IOException();
        using var driver = new WasapiCapture(mic, true, 100);
        var input = new AudioInput(driver.WaveFormat);
        driver.DataAvailable += (_, e) =>
        {
            if (e.BytesRecorded <= 0 || token.IsCancellationRequested) return;
            var copy = e.Buffer.AsSpan(0, e.BytesRecorded).ToArray();
            if (!audio.Writer.TryWrite((copy, Environment.TickCount64)))
            {
                Array.Clear(copy);
                audio.Writer.TryComplete(new IOException());
            }
        };
        driver.RecordingStopped += (_, e) => audio.Writer.TryComplete(e.Exception ?? new IOException());
        token.ThrowIfCancellationRequested();
        driver.StartRecording();
        try
        {
            bool first = true;
            while (!token.IsCancellationRequested)
            {
                var frame = await audio.Reader.ReadAsync(token).AsTask().WaitAsync(TimeSpan.FromSeconds(4));
                try
                {
                    if (Environment.TickCount64 - frame.Time > 1500) throw new IOException();
                    input.Push(frame.Data, (pcm, size, peak) =>
                    {

                        Interlocked.Exchange(ref Level, peak);
                        if (first) { first = false; ready(); }
                        int code = model.Push(pcm, size, unclear);
                        if (code != 0 && !token.IsCancellationRequested && Environment.TickCount64 - frame.Time < 1500)
                            command(code);
                    });
                }
                finally { Array.Clear(frame.Data); }
            }
        }
        finally
        {
            audio.Writer.TryComplete();
            while (audio.Reader.TryRead(out var queued)) Array.Clear(queued.Data);
            driver.StopRecording();
        }
    }
}
