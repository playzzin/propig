using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ProPig.Habits;

// Never edit a user's key or undo history when the download finishes. Store only
// the sanitized, bounded PNG next to this account's launcher, keyed by page.
internal sealed class WebLinkLogos(string launcherFile, Func<Uri, CancellationToken, Task<string?>>? fetch = null)
{
    private static readonly SemaphoreSlim slots = new(3);
    private readonly string directory = Path.Combine(Path.GetDirectoryName(launcherFile)!, "WebIcons");
    private readonly Dictionary<string, Task<BitmapSource?>> images = new();
    private static string Id(Uri page) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(page.AbsoluteUri)));

    internal static bool Automatic(GeuttunDeckKey? key) =>
        key is { Action: "web", Icon: "globe", Image: null } && GeuttunDeckBrandFace.Brand(key) == null;

    internal void Register(GeuttunDeckKey? key, GeuttunDeckKey? old = null)
    {
        if (Automatic(key) && (!Automatic(old) || old!.Target != key!.Target))
            _ = Get(key!.Target, register: true);
    }

    // A render (including imports, reopens and undo) is strictly local. Only
    // accepted web registrations may start a request. Share in-flight requests.
    internal Task<BitmapSource?> Get(string target, bool register = false)
    {
        if (WebLinkLogoSource.Page(target) is not { } page) return Task.FromResult<BitmapSource?>(null);
        var id = Id(page);
        lock (images)
        {
            if (images.TryGetValue(id, out var found) && (!register || found.IsCompletedSuccessfully && found.Result != null ||
                downloads.Contains(id))) return found;
            if (images.Count >= 160 && images.FirstOrDefault(p => p.Value.IsCompleted).Key is { } oldest)
                images.Remove(oldest);
            if (register) downloads.Add(id);
            return images[id] = Task.Run(async () =>
            {
                try { return await Load(page, id, register).ConfigureAwait(false); }
                catch (Exception e) when (e is not OutOfMemoryException) { return null; }
                finally { if (register) lock (images) downloads.Remove(id); }
            });
        }
    }
    private readonly HashSet<string> downloads = [];

    private async Task<BitmapSource?> Load(Uri page, string id, bool register)
    {
        var file = Path.Combine(directory, id + ".png");
        if (new FileInfo(file) is { Exists: true, Length: > 0 and <= 49152 })
        {
            var bytes = await File.ReadAllBytesAsync(file).ConfigureAwait(false);
            if (GeuttunDeckArtwork.Preview(Convert.ToBase64String(bytes)) is { } cached) return cached;
        }
        if (!register) return null;
        await slots.WaitAsync().ConfigureAwait(false);
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            var encoded = await (fetch == null ? WebLinkLogoSource.Download(page, timeout.Token) :
                fetch(page, timeout.Token)).ConfigureAwait(false);
            if (encoded == null || GeuttunDeckArtwork.Preview(encoded) is not { } logo) return null;
            try
            {
                Directory.CreateDirectory(directory);
                var temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    await File.WriteAllBytesAsync(temp, Convert.FromBase64String(encoded)).ConfigureAwait(false);
                    File.Move(temp, file, overwrite: true);
                }
                finally { if (File.Exists(temp)) File.Delete(temp); }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            return logo;
        }
        finally { slots.Release(); }
    }

    internal void Bind(FrameworkElement owner, string target, double edge, Action<Image> apply)
    {
        async void Loaded(object sender, RoutedEventArgs e)
        {
            owner.Loaded -= Loaded;
            var picture = await Get(target);
            if (!owner.IsLoaded || picture == null || SystemParameters.HighContrast) return;
            var image = new Image { Source = picture, Width = edge, Height = edge, Stretch = Stretch.Uniform,
                IsHitTestVisible = false };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            System.Windows.Automation.AutomationProperties.SetAutomationId(image, "WebLinkLogo");
            apply(image);
        }
        owner.Loaded += Loaded;
    }
}
