using System.IO;
using System.Net;
using System.Net.Http;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Media;
using ProPig.Habits;

internal static class WebLinkLogoChecks
{
    private static void Check(bool ok, string label)
    {
        if (!ok) throw new InvalidOperationException(label);
    }

    private sealed class Site(byte[] png) : HttpMessageHandler
    {
        internal readonly List<Uri> Requests = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!;
            Requests.Add(uri);
            var response = new HttpResponseMessage(HttpStatusCode.OK);
            switch (uri.AbsolutePath)
            {
                case "/apps/index.html":
                    response.Content = new StringContent("""
                        <head><link rel='stylesheet' href='ignore.css'><LINK href='../logo.png' rel="shortcut icon">
                        <link rel=apple-touch-icon href="https://cdn.example.test/apple.png"></head>
                        """);
                    break;
                case "/apple.png": response.Content = new StringContent("not a bitmap"); break;
                case "/other": response.StatusCode = HttpStatusCode.Found; response.Headers.Location = new("https://127.0.0.1/"); break;
                default: response.Content = new ByteArrayContent(png); break;
            }
            return Task.FromResult(response);
        }
    }

    internal static WebLinkLogos Run(string launcherFile)
    {
        foreach (string value in new[] { "file:///C:/x", "https://localhost/", "http://127.0.0.1/", "https://u:p@site.test/",
            "https://[::1]/", "https://printer.local/", "https://site.test:8080/" })
            Check(WebLinkLogoSource.Page(value) == null, "Local and credential-bearing link rejected.");
        foreach (string address in new[] { "10.0.0.1", "172.18.1.1", "192.168.0.1", "100.64.1.1", "169.254.10.1", "fd00::1", "fe80::1", "::ffff:127.0.0.1" })
            Check(!WebLinkLogoSource.IsPublic(IPAddress.Parse(address)), "Non-public address rejected.");
        var resource = Application.GetResourceStream(new Uri("pack://application:,,,/ProPig.Habits;component/Assets/ProPig.png"));
        using var source = resource!.Stream;
        using var output = new MemoryStream();
        source.CopyTo(output);
        var site = new Site(output.ToArray());
        using var client = new HttpClient(site);
        const string link = "https://example.test/apps/index.html?private=1#section";
        var cache = new WebLinkLogos(launcherFile, (page, cancel) => WebLinkLogoSource.Download(page, cancel, client));
        var key = GeuttunDeckDropTargets.FromText(link);
        cache.Register(key with { Image = "user artwork" });
        cache.Register(key with { Icon = "star" });
        Check(cache.Get(link).GetAwaiter().GetResult() == null && site.Requests.Count == 0, "No request for saved or customized keys.");
        cache.Register(key);
        cache.Register(key);
        Check(cache.Get(link).GetAwaiter().GetResult() is { IsFrozen:true } &&
            site.Requests.Select(u => u.AbsoluteUri).SequenceEqual(new[] {
                "https://example.test/apps/index.html", "https://cdn.example.test/apple.png", "https://example.test/logo.png" }),
            "Single request, no query string, corrupt first choice, valid relative icon.");
        Check(new WebLinkLogos(launcherFile).Get(link).GetAwaiter().GetResult() != null && site.Requests.Count == 3,
            "Relaunch uses the account-local cached logo.");
        Check(cache.Get("https://example.test/other", register: true).GetAwaiter().GetResult() != null &&
            site.Requests.Count == 5 && site.Requests.Last().AbsolutePath == "/favicon.ico", "Redirect guard and root favicon.");
        var offline = new WebLinkLogos(launcherFile, (_, _) => throw new HttpRequestException());
        Check(offline.Get("https://offline.example.test", true).GetAwaiter().GetResult() == null, "Offline fallback.");
        Console.WriteLine("PASS web logos: metadata, redirects, PNG, fallback, restart, custom icon, privacy and offline.");
        var localPng = GeuttunDeckArtwork.Import(output);
        return new WebLinkLogos(launcherFile, (_, _) => Task.FromResult<string?>(localPng));
    }

    internal static bool Visible(DependencyObject parent)
    {
        if (AutomationProperties.GetAutomationId(parent) == "WebLinkLogo") return true;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); ++i)
            if (Visible(VisualTreeHelper.GetChild(parent, i))) return true;
        return false;
    }
}
