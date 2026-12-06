using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ProPig.Habits;

internal sealed class WidgetSettingsFile<T>(string path) where T : class
{
    internal bool Exists => File.Exists(path);

    // Keep the existing layout mutex name so older local builds can finish their saves safely.
    private readonly string mutexName = "ProPig.WidgetLayout." + Convert.ToHexString(
        SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(path).ToUpperInvariant())));

    internal T ReadOrUpdate(Func<T> create, Action<T>? change = null, bool persistNew = false, bool replaceInvalid = false,
        Action<T>? inspect = null, Action<T>? afterWrite = null, Func<bool>? shouldWrite = null)
    {
        using var mutex = new Mutex(false, mutexName,
            new NamedWaitHandleOptions { CurrentUserOnly = true, CurrentSessionOnly = false });
        try
        {
            if (!mutex.WaitOne(TimeSpan.FromSeconds(2))) throw new IOException("Widget settings are busy.");
        }
        catch (AbandonedMutexException) { /* Only a completed write is visible at the destination. */ }
        try
        {
            var exists = File.Exists(path);
            T settings;
            if (exists)
            {
                try
                {
                    using var reader = File.OpenRead(path);
                    settings = JsonSerializer.Deserialize<T>(reader) ?? throw new JsonException("Invalid widget settings.");
                }
                catch (JsonException) when (replaceInvalid) { settings = create(); }
            }
            else settings = create();

            inspect?.Invoke(settings);
            change?.Invoke(settings);
            if ((change != null || !exists && persistNew) && (shouldWrite == null || shouldWrite()))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                var temporary = path + ".tmp";
                using (var writer = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    JsonSerializer.Serialize(writer, settings);
                    writer.Flush(flushToDisk: true);
                }
                File.Move(temporary, path, overwrite: true);
                afterWrite?.Invoke(settings);
            }
            return settings;
        }
        finally { mutex.ReleaseMutex(); }
    }
}
