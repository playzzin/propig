using System.IO;
using Microsoft.Web.WebView2.Core;

namespace ProPig.Habits;

// Serve the packaged editors at their original HTTPS origin so existing IndexedDB and draft storage remain available.
internal static class WidgetOfflinePages
{
    private static readonly Lazy<Dictionary<string, string>> Documents = new(LoadFiles);

    private static Dictionary<string, string> LoadFiles()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "WidgetWeb");
        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string route in new[] { "/propig/desktop/memo", "/propig/desktop/todo" })
        {
            string basename = Path.Combine(root, route.TrimStart('/').Replace('/', Path.DirectorySeparatorChar));
            string document = File.Exists(basename + ".html") ? basename + ".html" : Path.Combine(basename, "index.html");
            if (!File.Exists(document)) return new(StringComparer.Ordinal);
            files.Add(route, document);
        }
        var assets = Path.Combine(root, "_next", "static");
        if (!Directory.Exists(assets)) return new(StringComparer.Ordinal);
        foreach (string file in Directory.EnumerateFiles(assets, "*", SearchOption.AllDirectories))
            files.Add("/" + Path.GetRelativePath(root, file).Replace(Path.DirectorySeparatorChar, '/'), file);
        return files;
    }

    internal static void Attach(CoreWebView2 core)
    {
        var files = Documents.Value;
        if (files.Count == 0) return;
        core.AddWebResourceRequestedFilter(FirebaseHabits.WebOrigin + "/propig/desktop/*", CoreWebView2WebResourceContext.Document);
        core.AddWebResourceRequestedFilter(FirebaseHabits.WebOrigin + "/_next/static/*", CoreWebView2WebResourceContext.All);
        core.WebResourceRequested += (_, e) =>
        {
            if (e.Request.Method != "GET" || !Uri.TryCreate(e.Request.Uri, UriKind.Absolute, out var uri) ||
                uri.GetLeftPart(UriPartial.Authority) != FirebaseHabits.WebOrigin ||
                !files.TryGetValue(uri.AbsolutePath.TrimEnd('/'), out var path)) return;
            string contentType = Path.GetExtension(path).ToLowerInvariant() switch
            {
                ".html" => "text/html; charset=utf-8", ".js" or ".mjs" => "text/javascript; charset=utf-8",
                ".css" => "text/css; charset=utf-8", ".json" or ".map" => "application/json", ".woff2" => "font/woff2",
                ".woff" => "font/woff", ".ttf" => "font/ttf", ".txt" => "text/plain; charset=utf-8", ".png" => "image/png", ".jpg" or ".jpeg" => "image/jpeg",
                ".svg" => "image/svg+xml", ".webp" => "image/webp", ".avif" => "image/avif", ".gif" => "image/gif",
                ".wasm" => "application/wasm", _ => "application/octet-stream"
            };
            // WebView owns this response stream until it finishes delivering the bytes.
            e.Response = core.Environment.CreateWebResourceResponse(File.OpenRead(path), 200, "OK",
                "Content-Type: " + contentType + "\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff");
        };
    }
}
