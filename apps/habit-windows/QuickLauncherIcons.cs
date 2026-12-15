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

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StockInfo
    {
        internal uint Size;
        internal IntPtr Icon;
        internal int SystemIndex, ResourceIndex;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] internal string Path;
    }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHGetStockIconInfo(uint stockId, uint flags, ref StockInfo result);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr icon);

    // Ask Windows only for a generic local icon. No user path or shell handler is needed.
    private static ImageSource? Stock(string kind)
    {
        var key = ("stock:" + kind, 0L);
        lock (images) if (images.TryGetValue(key,out var hit)) return hit;
        var stock = new StockInfo { Size = (uint)Marshal.SizeOf<StockInfo>(), Path = "" };
        try
        {
            uint id = kind switch { "folder" => 3u, "app" => 2u, _ => 0u };
            if (SHGetStockIconInfo(id, 0x100, ref stock) != 0 || stock.Icon == IntPtr.Zero) return null;
            var image = Imaging.CreateBitmapSourceFromHIcon(stock.Icon,Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());
            image.Freeze();
            lock (images) images[key] = image;
            return image;
        }
        finally { if (stock.Icon != IntPtr.Zero) DestroyIcon(stock.Icon); }
    }

    // Use the shortcut's verified local ICO or the icon embedded in its executable. No favicon requests,
    // remote shortcut icon paths, shell-extension previews or document thumbnails.
    internal static async Task<ImageSource?> LoadAsync(LauncherItem item)
    {
        if (item.Action is not ("app" or "folder" or "file") || !GeuttunDeckDropTargets.IsLocalShape(item.Target)) return null;
        await slots.WaitAsync().ConfigureAwait(false);
        try { return await Task.Run(() => Read(item)).ConfigureAwait(false); }
        finally { slots.Release(); }
    }

    private static ImageSource? Read(LauncherItem item)
    {
        try
        {
            if (item.Action is "folder" or "file") return Stock(item.Action);
            if (QuickLauncherRunner.Resolve(item) is not { Packaged: false } app ||
                !GeuttunDeckDropTargets.IsLocalShape(app.Executable) ||
                !Path.GetExtension(app.Executable).Equals(".exe", StringComparison.OrdinalIgnoreCase)) return null;
            if (GeuttunDeckArtwork.Preview(app.ShortcutArtwork()) is { } custom) return custom;
            var file = new FileInfo(app.Executable);
            if (!file.Exists) return null;
            var key = (file.FullName, file.LastWriteTimeUtc.Ticks);
            lock (images) if (images.TryGetValue(key, out var cached)) return cached;
            using var icon = Icon.ExtractIcon(file.FullName, 0, 32);
            if (icon == null) return Stock("app");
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
