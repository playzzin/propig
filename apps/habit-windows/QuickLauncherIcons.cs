using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ProPig.Habits;

internal static class QuickLauncherIcons
{
    private static readonly SemaphoreSlim slots = new(2, 2);
    private static readonly Dictionary<(string Path, long Write), ImageSource> images = new();

    // Only ask for the icon embedded in a validated local application. No favicon requests,
    // remote shortcut icon paths, shell-extension previews or document thumbnails.
    internal static async Task<ImageSource?> LoadAsync(LauncherItem item)
    {
        if (item.Action != "app" || !GeuttunDeckDropTargets.IsLocalShape(item.Target)) return null;
        await slots.WaitAsync().ConfigureAwait(false);
        try { return await Task.Run(() => Read(item)).ConfigureAwait(false); }
        finally { slots.Release(); }
    }

    private static ImageSource? Read(LauncherItem item)
    {
        try
        {
            if (QuickLauncherRunner.Resolve(item) is not { Packaged: false } app ||
                !GeuttunDeckDropTargets.IsLocalShape(app.Executable) ||
                !Path.GetExtension(app.Executable).Equals(".exe", StringComparison.OrdinalIgnoreCase)) return null;
            var file = new FileInfo(app.Executable);
            if (!file.Exists) return null;
            var key = (file.FullName, file.LastWriteTimeUtc.Ticks);
            lock (images) if (images.TryGetValue(key, out var cached)) return cached;
            using var icon = Icon.ExtractIcon(file.FullName, 0, 32);
            if (icon == null) return null;
            var image = Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            image.Freeze();
            lock (images)
            {
                if (images.Count >= 96) images.Remove(images.Keys.First());
                images[key] = image;
            }
            return image;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or
            InvalidOperationException or ExternalException or NotSupportedException or System.Security.SecurityException)
        { return null; }
    }
}
