using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

// One dedicated local worker; no HTTP listener, tools or command dispatch here.
// Only user speech reaching the separate command recognizer can launch Skydive.
internal sealed class JarvisWorker(string root) : IDisposable
{
    static string Python => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Geuttun", "OpenJarvis", "runtime", "Scripts", "python.exe");
    static string Script(string root) => Path.Combine(root, "openjarvis_local.py");
    public static bool Installed(string root) => File.Exists(Python) && File.Exists(Script(root));

    public sealed record Reply(string State, string? Heard, string? Answer);
    readonly SemaphoreSlim serial = new(1);
    Process? process;
    bool disposed;
    static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    static async Task<Reply> Receive(Process p)
    {
        var line = await p.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(28));
        if (line is not { Length: > 0 and < 8192 }) throw new IOException();
        return JsonSerializer.Deserialize<Reply>(line, Json) ?? throw new IOException();
    }

    public async Task<Reply> Request(object? body = null)
    {
        await serial.WaitAsync();
        try
        {
            if (disposed) throw new ObjectDisposedException(nameof(JarvisWorker));
            if (process == null || process.HasExited)
            {
                CloseWorker();
                if (!Installed(root)) throw new FileNotFoundException();
                var start = new ProcessStartInfo(Python)
                {
                    WorkingDirectory = Path.GetDirectoryName(Python)!,
                    UseShellExecute = false, CreateNoWindow = true,
                    RedirectStandardInput = true, RedirectStandardOutput = true,
                    StandardInputEncoding = new UTF8Encoding(false),
                    StandardOutputEncoding = new UTF8Encoding(false)
                };
                foreach (string part in new[] { "-I", "-u", "-X", "utf8", Script(root) }) start.ArgumentList.Add(part);
                process = Process.Start(start) ?? throw new IOException();
                if ((await Receive(process)).State != "ready") throw new IOException();
            }
            if (body == null) return new("ready", null, null);
            var p = process;
            await p.StandardInput.WriteLineAsync(JsonSerializer.Serialize(body)).WaitAsync(TimeSpan.FromSeconds(4));
            return await Receive(p);
        }
        catch
        {
            CloseWorker();
            throw;
        }
        finally { serial.Release(); }
    }

    public async void Forget()
    {
        if (disposed || process == null) return;
        try { await Request(new { clear = true }); }
        catch (Exception) { /* Request closes an offline worker, discarding its memory. */ }
    }

    void CloseWorker()
    {
        var p = process;
        process = null;
        if (p == null) return;
        try { p.StandardInput.Close(); }
        catch (Exception e) when (e is IOException or InvalidOperationException) { }
        p.Dispose();
    }

    public void Dispose() { disposed = true; CloseWorker(); }
}

// The normal 16 kHz microphone stream is shared, never opened twice. Memory
// is only allocated for an explicit turn and is cleared at timeout or stop.
internal sealed class JarvisTurn : IDisposable
{
    readonly byte[] buffer = new byte[320000];
    int size, quiet, spoken, elapsed;
    bool started;
    public bool Finished { get; private set; }

    public byte[]? Add(ReadOnlySpan<byte> pcm)
    {
        if (Finished || pcm.Length == 0 || pcm.Length > 3200 || pcm.Length % 2 != 0) return null;
        double sum = 0;
        foreach (var v in MemoryMarshal.Cast<byte, short>(pcm)) sum += (double)v * v;
        bool sound = Math.Sqrt(sum / (pcm.Length / 2)) >= 155;
        elapsed += pcm.Length;
        if (!started && elapsed > 8 * 32000) { Dispose(); return null; }
        if (!started && size >= 9600)
        {
            buffer.AsSpan(size - 6400, 6400).CopyTo(buffer);
            size = 6400;
        }
        if (sound) { started = true; quiet = 0; spoken += pcm.Length; }
        else quiet += pcm.Length;
        if (size + pcm.Length <= buffer.Length)
        {
            pcm.CopyTo(buffer.AsSpan(size));
            size += pcm.Length;
        }
        if (size < buffer.Length - 3200 && (!started || quiet < 32000)) return null;
        if (spoken < 6400 || size < 12800) { Dispose(); return null; }
        var result = buffer.AsSpan(0, size).ToArray();
        Dispose();
        return result;
    }

    public void Dispose() { Array.Clear(buffer); Finished = true; }
}

internal static class JarvisRoute
{
    public const int Local = 4;
    public static int Resolve(int recognized, Settings prefs, bool speaking)
    {
        if (recognized == 2) return 2;
        if (speaking) return 0;
        if (prefs.LocalJarvis)
            return recognized switch
            {
                Command.Call => Local,
                1 when prefs.DirectVoice => Command.Call,
                1 => 1,
                _ => 0
            };
        return recognized == Command.Call && !prefs.DirectVoice ? 1 : recognized;
    }
}
