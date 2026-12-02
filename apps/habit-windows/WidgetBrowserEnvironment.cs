using System.IO;
using Microsoft.Web.WebView2.Core;

namespace ProPig.Habits;

internal sealed class WidgetBrowserEnvironment : IDisposable
{
    private static readonly Dictionary<string, WidgetBrowserEnvironment> Active = new(StringComparer.OrdinalIgnoreCase);
    private readonly string path;
    private int users;
    internal Task<CoreWebView2Environment> Environment { get; }

    private WidgetBrowserEnvironment(string path)
    {
        this.path = path;
        Environment = CoreWebView2Environment.CreateAsync(userDataFolder: path);
    }

    internal static (string Path, string? Profile) StoragePath(string root, string folder, string? profile)
    {
        var legacy = Path.GetFullPath(Path.Combine(root, folder));
        // Preserve installed IndexedDB, drafts and profile settings in place. New profiles share one browser process.
        var shared = Path.GetFullPath(Path.Combine(root, "WidgetBrowser"));
        var sharedProfile = folder + "-" + profile;
        var sharedExists = Directory.Exists(Path.Combine(shared, "EBWebView", "WV2Profile_" + sharedProfile));
        var keep = profile != null && !sharedExists && Directory.Exists(Path.Combine(legacy, "EBWebView", "WV2Profile_" + profile));
        return (keep ? legacy : shared, keep || profile == null ? profile : sharedProfile);
    }

    internal static WidgetBrowserEnvironment Acquire(string root, string folder, string? profile, out string? browserProfile)
    {
        var (path, name) = StoragePath(root, folder, profile);
        browserProfile = name;
        lock (Active)
        {
            if (!Active.TryGetValue(path, out var browser) || browser.Environment.IsFaulted || browser.Environment.IsCanceled)
                Active[path] = browser = new(path);
            browser.users++;
            return browser;
        }
    }

    public void Dispose()
    {
        lock (Active)
        {
            if (--users == 0 && Active.GetValueOrDefault(path) == this) Active.Remove(path);
        }
    }
}
