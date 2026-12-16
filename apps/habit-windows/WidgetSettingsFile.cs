using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ProPig.Habits;

internal sealed class WidgetSettingsBusyException() : IOException("다른 창에서 저장 중이에요. 잠시 후 다시 시도해 주세요.")
{
    internal static int TimeoutMs(bool interactive) =>
        interactive && System.Windows.Threading.Dispatcher.FromThread(Thread.CurrentThread) != null ? 125 : 2000;
}

internal sealed class WidgetSettingsFile<T>(string path, int? profileByteLimit = null) where T : class
{
    internal bool Exists => File.Exists(path);

    // Keep the existing layout mutex name so older local builds can finish their saves safely.
    private readonly string mutexName = "ProPig.WidgetLayout." + Convert.ToHexString(
        SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(path).ToUpperInvariant())));

    internal TResult Exclusive<TResult>(Func<TResult> action)
    {
        using var mutex = new Mutex(false, mutexName,
            new NamedWaitHandleOptions { CurrentUserOnly = true, CurrentSessionOnly = false });
        try
        {
            // Don't freeze an interactive key grid behind a different process's
            // flush. Background saves and recovery still get the normal timeout.
            if (!mutex.WaitOne(WidgetSettingsBusyException.TimeoutMs(profileByteLimit.HasValue))) throw new WidgetSettingsBusyException();
        }
        catch (AbandonedMutexException) { /* Only a completed write is visible at the destination. */ }
        try { return action(); }
        finally { mutex.ReleaseMutex(); }
    }

    private FileStream? OpenExisting()
    {
        // Access errors are not missing profiles. Only create defaults if
        // the file or its parent really is absent.
        if (!profileByteLimit.HasValue && !File.Exists(path)) return null;
        try { return File.OpenRead(path); }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return null; }
    }

    private void Commit(T settings)
    {
        var directory = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(directory);
        // A failed write must not truncate a previous run's temporary profile.
        var unique = profileByteLimit.HasValue;
        var temporary = unique ? Path.Combine(directory, Guid.NewGuid().ToString("N") + ".tmp") : path + ".tmp";
        bool staged = false;
        try
        {
            using (var writer = new FileStream(temporary, unique ? FileMode.CreateNew : FileMode.Create, FileAccess.Write, FileShare.None))
            {
                staged = true;
                JsonSerializer.Serialize(writer, settings);
                if (profileByteLimit is int limit && writer.Length > limit)
                    throw new InvalidDataException("프로필 용량 한도를 넘었어요. 큰 키 이미지를 줄인 뒤 다시 저장해 주세요.");
                writer.Flush(flushToDisk: true);
            }
            File.Move(temporary, path, overwrite: true);
            staged = false;
        }
        finally
        {
            if (unique && staged)
            {
                try { File.Delete(temporary); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
        }
    }

    internal T ReadOrUpdate(Func<T> create, Action<T>? change = null, bool persistNew = false, bool replaceInvalid = false,
        Action<T>? inspect = null, Action<T>? afterWrite = null, Func<bool>? shouldWrite = null,
        Action<FileStream>? observeSource = null) =>
        Exclusive(() =>
        {
            bool exists;
            T settings;
            using (var reader = OpenExisting())
            {
                exists = reader != null;
                if (reader != null)
                {
                    if (profileByteLimit is int limit && reader.Length > limit)
                        throw new InvalidDataException("프로필 파일이 너무 커서 열 수 없어요. 원본은 그대로 보관했어요.");
                    try { settings = JsonSerializer.Deserialize<T>(reader) ?? throw new JsonException("Invalid widget settings."); }
                    catch (JsonException) when (replaceInvalid) { settings = create(); }
                    observeSource?.Invoke(reader);
                }
                else settings = create();
            }

            inspect?.Invoke(settings);
            change?.Invoke(settings);
            if ((change != null || !exists && persistNew) && (shouldWrite == null || shouldWrite()))
            {
                Commit(settings);
                afterWrite?.Invoke(settings);
            }
            return settings;
        });
}
