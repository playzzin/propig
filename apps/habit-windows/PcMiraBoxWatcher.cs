using System.IO;

namespace ProPig.Habits;

// All open MiraBox renderers on this PC share the vendor watcher. The backstop
// also detects USB changes and recovers from missing directories or lost events.
internal sealed class PcMiraBoxWatcher(string root, TimeSpan? backstop = null)
{
    private static readonly TimeSpan QuietPeriod = TimeSpan.FromMilliseconds(160);
    private static readonly HashSet<string> Artwork = new(StringComparer.OrdinalIgnoreCase)
        { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".ico" };
    private readonly object gate = new();
    private event Action? changed;
    private Timer? settle, reconcile;
    private FileSystemWatcher? watcher;

    internal IDisposable Subscribe(Action refresh)
    {
        lock (gate)
        {
            if (changed == null)
            {
                settle = new(_ => Refresh(fromBackstop: false));
                var period = backstop ?? TimeSpan.FromSeconds(30);
                reconcile = new(_ => Refresh(fromBackstop: true), null, period, period);
                Connect();
            }
            changed += refresh;
        }
        return new Subscription(this, refresh);
    }

    private void Connect()
    {
        if (watcher != null || !PlainDirectory(root)) return;
        try
        {
            watcher = new(root) { IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size };
            watcher.Changed += OnChange;
            watcher.Created += OnChange;
            watcher.Deleted += OnChange;
            watcher.Renamed += OnChange;
            watcher.Error += OnError;
            watcher.EnableRaisingEvents = true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            Disconnect();
        }
    }

    private void Disconnect()
    {
        var previous = watcher;
        watcher = null;
        previous?.Dispose();
    }

    private void OnChange(object sender, FileSystemEventArgs e)
    {
        if (!Relevant(e.FullPath) && (e is not RenamedEventArgs rename || !Relevant(rename.OldFullPath))) return;
        lock (gate)
            if (ReferenceEquals(sender, watcher)) settle?.Change(QuietPeriod, Timeout.InfiniteTimeSpan);
    }

    private void OnError(object sender, ErrorEventArgs e)
    {
        lock (gate)
        {
            if (!ReferenceEquals(sender, watcher)) return;
            Disconnect();
            settle?.Change(QuietPeriod, Timeout.InfiniteTimeSpan);
        }
    }

    private void Refresh(bool fromBackstop)
    {
        Action? callback;
        lock (gate)
        {
            callback = changed;
            if (callback == null) return;
            if (!PlainDirectory(root)) Disconnect();
            Connect();
            if (fromBackstop) settle?.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }
        callback();
    }

    private bool Relevant(string path)
    {
        var names = Path.GetRelativePath(root, path).Split(Path.DirectorySeparatorChar);
        var top = names[0];
        var leaf = names[^1];
        bool Is(string value, string expected) => value.Equals(expected, StringComparison.OrdinalIgnoreCase);
        var relevant = Is(top, "config") && (names.Length == 1 || names.Length == 2 && Is(leaf, "StreamDockConfig.ini"))
            || Is(top, "profiles") && (names.Length == 1 || Is(leaf, "profiles") || Is(leaf, "Images")
                || leaf.EndsWith(".sdProfile", StringComparison.OrdinalIgnoreCase) || Is(leaf, "manifest.json")
                || names.Length >= 4 && Is(names[^2], "Images") && Artwork.Contains(Path.GetExtension(leaf)))
            || Is(top, "plugins") && (names.Length == 1 || names[1].StartsWith("com.local.mirabox.", StringComparison.OrdinalIgnoreCase)
                && (names.Length == 2 || Is(leaf, "manifest.json") || Is(leaf, "package.json") || Is(leaf, "index.js")));
        if (!relevant || !PlainDirectory(root)) return false;
        var directory = root;
        foreach (var name in names)
        {
            directory = Path.Combine(directory, name);
            try { if (File.GetAttributes(directory).HasFlag(FileAttributes.ReparsePoint)) return false; }
            catch (FileNotFoundException) { break; }
            catch (DirectoryNotFoundException) { break; }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return false; }
        }
        return true;
    }

    private static bool PlainDirectory(string path)
    {
        try { return (File.GetAttributes(path) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) == FileAttributes.Directory; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return false; }
    }

    private void Release(Action refresh)
    {
        lock (gate)
        {
            changed -= refresh;
            if (changed != null) return;
            Disconnect();
            settle?.Dispose();
            reconcile?.Dispose();
            settle = reconcile = null;
        }
    }

    private sealed class Subscription(PcMiraBoxWatcher owner, Action refresh) : IDisposable
    {
        private PcMiraBoxWatcher? active = owner;
        public void Dispose() => Interlocked.Exchange(ref active, null)?.Release(refresh);
    }
}
