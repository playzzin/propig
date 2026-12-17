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

internal sealed class WidgetSettingsFile<T>(string path, int? profileByteLimit = null,
    Func<long, JsonSerializerOptions?>? readOptions = null) where T : class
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

    private static InvalidDataException FileChanged() =>
        new("저장 파일이 바뀌었어요. 최신 설정을 다시 읽고 확인해 주세요.");

    private void MoveProfile(string temporary, WindowsLaunchTarget.FileIdentity stage,
        WindowsLaunchTarget.FileIdentity? original)
    {
        // On Windows an open destination can make MoveFileEx report
        // ACCESS_DENIED instead of SHARING_VIOLATION. Only retry the rename,
        // never the edit, backup, serialization or notification.
        for (int attempt = 0; ; attempt++)
        {
            if (WindowsLaunchTarget.ReadFileIdentity(temporary) != stage ||
                original != null && WindowsLaunchTarget.ReadFileIdentity(path) != original) throw FileChanged();
            try
            {
                // No replace on first creation, even if another program
                // populated this path between the read and the flush.
                File.Move(temporary, path, overwrite: original != null);
                return;
            }
            catch (IOException e) when (original == null && (e.HResult & 0xffff) is 80 or 183)
            {
                throw FileChanged();
            }
            catch (Exception e) when (attempt < 2 &&
                (e is UnauthorizedAccessException || e is IOException && (e.HResult & 0xffff) is 32 or 33))
            {
                // Keep the UI delay short. Never modify file attributes or
                // delete the destination to work around a permissions error.
                if (original != null && (File.GetAttributes(path) & FileAttributes.ReadOnly) != 0) throw;
                Thread.Sleep(attempt == 0 ? 8 : 20);
            }
        }
    }

    // Count actual UTF-8 bytes as they go to the exclusive staging file. Never
    // materialize a second copy of a profile full of images to measure its size.
    private sealed class BoundedWriter(FileStream target, int limit) : Stream
    {
        public override bool CanRead => false;
        public override bool CanWrite => true;
        public override bool CanSeek => false;
        public override long Length => target.Length;
        public override long Position { get => target.Position; set => throw new NotSupportedException(); }
        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));
        public override void Write(ReadOnlySpan<byte> buffer)
        {
            if (buffer.Length > limit - target.Position)
                throw new InvalidDataException("프로필 용량 한도를 넘었어요. 큰 키 이미지를 줄인 뒤 다시 저장해 주세요.");
            target.Write(buffer);
        }
        public override void Flush() => target.Flush();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }

    private void Commit(T settings, WindowsLaunchTarget.FileIdentity? original, Action? beforeReplace)
    {
        var directory = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(directory);
        // A failed write must not truncate a previous run's temporary profile.
        var unique = profileByteLimit.HasValue;
        var temporary = unique ? Path.Combine(directory, Guid.NewGuid().ToString("N") + ".tmp") : path + ".tmp";
        bool staged = false;
        WindowsLaunchTarget.FileIdentity? stage = null;
        try
        {
            using (var writer = new FileStream(temporary, unique ? FileMode.CreateNew : FileMode.Create, FileAccess.Write, FileShare.None))
            {
                staged = true;
                if (profileByteLimit is int limit)
                {
                    using var bounded = new BoundedWriter(writer, limit);
                    JsonSerializer.Serialize(bounded, settings);
                }
                else JsonSerializer.Serialize(writer, settings);
                writer.Flush(flushToDisk: true);
                if (unique) stage = WindowsLaunchTarget.ReadFileIdentity(writer.SafeFileHandle) ?? throw FileChanged();
                // Only a complete, recoverable file can trigger a backup. Check the
                // source again on every rename attempt, without repeating the backup.
                if (beforeReplace != null)
                {
                    if (unique && WindowsLaunchTarget.ReadFileIdentity(path) != original) throw FileChanged();
                    beforeReplace();
                }
            }
            if (stage is { } verified) MoveProfile(temporary, verified, original);
            else File.Move(temporary, path, overwrite: true);
            staged = false;
        }
        finally
        {
            if (unique && staged)
            {
                try
                {
                    if (stage == null || WindowsLaunchTarget.ReadFileIdentity(temporary) == stage)
                        File.Delete(temporary);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
        }
    }

    internal T ReadOrUpdate(Func<T> create, Action<T>? change = null, bool persistNew = false, bool replaceInvalid = false,
        Action<T>? inspect = null, Action<T>? afterWrite = null, Func<bool>? shouldWrite = null,
        Action<FileStream>? observeSource = null, Action? beforeReplace = null) =>
        Exclusive(() =>
        {
            bool exists;
            T settings;
            WindowsLaunchTarget.FileIdentity? original = null;
            using (var reader = OpenExisting())
            {
                exists = reader != null;
                if (reader != null)
                {
                    if (profileByteLimit is int limit && reader.Length > limit)
                        throw new InvalidDataException("프로필 파일이 너무 커서 열 수 없어요. 원본은 그대로 보관했어요.");
                    if (profileByteLimit.HasValue && change != null)
                        original = WindowsLaunchTarget.ReadFileIdentity(reader.SafeFileHandle) ?? throw FileChanged();
                    try
                    {
                        settings = JsonSerializer.Deserialize<T>(reader, readOptions?.Invoke(reader.Length))
                            ?? throw new JsonException("Invalid widget settings.");
                    }
                    catch (JsonException) when (replaceInvalid) { settings = create(); }
                    observeSource?.Invoke(reader);
                }
                else settings = create();
            }

            inspect?.Invoke(settings);
            change?.Invoke(settings);
            if ((change != null || !exists && persistNew) && (shouldWrite == null || shouldWrite()))
            {
                Commit(settings, original, beforeReplace);
                afterWrite?.Invoke(settings);
            }
            return settings;
        });
}
