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

    internal static (string Path, string? Profile, bool ProfileExists) StoragePath(string root, string folder, string? profile,
        bool checkAccess = false)
    {
        var legacy = Path.GetFullPath(Path.Combine(root, folder));
        // Preserve installed IndexedDB, drafts and profile settings in place. New profiles share one browser process.
        var shared = Path.GetFullPath(Path.Combine(root, "WidgetBrowser"));
        var sharedProfile = folder + "-" + profile;
        bool Exists(string parent, string name)
        {
            var path = Path.Combine(parent, "EBWebView", "WV2Profile_" + name);
            if (!checkAccess) return Directory.Exists(path);
            try
            {
                if ((File.GetAttributes(path) & FileAttributes.Directory) == 0)
                    throw new InvalidDataException("이전 게스트 메모 프로필 경로를 확인하지 못했어요.");
                return true;
            }
            catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException) { return false; }
        }
        var sharedExists = profile != null && Exists(shared, sharedProfile);
        var keep = profile != null && !sharedExists && Exists(legacy, profile);
        return (keep ? legacy : shared, keep || profile == null ? profile : sharedProfile, sharedExists || keep);
    }

    internal static WidgetBrowserEnvironment Acquire(string root, string folder, string? profile, out string? browserProfile)
    {
        var (path, name, _) = StoragePath(root, folder, profile);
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
