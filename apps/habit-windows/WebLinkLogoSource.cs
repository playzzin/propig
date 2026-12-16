using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;

namespace ProPig.Habits;

// Registration is the only network entry point. Never navigate the URL or run page content.
internal static class WebLinkLogoSource
{
    private static readonly HttpClient client = new(new SocketsHttpHandler
    {
        UseCookies = false, UseProxy = false, AllowAutoRedirect = false,
        AutomaticDecompression = DecompressionMethods.All, ConnectTimeout = TimeSpan.FromSeconds(3),
        MaxResponseHeadersLength = 32, PooledConnectionLifetime = TimeSpan.FromMinutes(3),
        ConnectCallback = ConnectPublic
    });

    internal static Uri? Page(string target)
    {
        var url = GeuttunDeckDropTargets.Web(target);
        if (url == null || !url.IsDefaultPort || url.UserInfo.Length != 0) return null;
        // Never send a deep link's query, fragment or credentials to a logo service.
        var clean = new UriBuilder(url) { Scheme = "https", Port = -1, Fragment = "", Query = "" }.Uri;
        return Allowed(clean) ? clean : null;
    }

    private static bool Allowed(Uri uri) => uri is { IsAbsoluteUri: true, Scheme: "https", IsDefaultPort: true,
        UserInfo.Length: 0, HostNameType: UriHostNameType.Dns } && uri.AbsoluteUri.Length <= 2048 &&
        !uri.IsLoopback && uri.IdnHost.Contains('.') && !uri.IdnHost.EndsWith('.') &&
        uri.IdnHost.Split('.')[^1].ToLowerInvariant() is not ("local" or "localhost" or "internal" or "lan" or "home" or "onion");

    internal static bool IsPublic(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        var b = ip.GetAddressBytes();
        if (b.Length == 16)
            return (b[0] & 0xe0) == 0x20 && !(b[0] == 0x20 && (b[1] == 2 ||
                b[1] == 1 && (b[2] <= 1 || b[2] == 0xd && b[3] == 0xb8)));
        return b[0] is not (0 or 10 or 127 or >= 224) &&
            !(b[0] == 100 && b[1] is >= 64 and <= 127 || b[0] == 169 && b[1] == 254 ||
              b[0] == 172 && b[1] is >= 16 and <= 31 || b[0] == 192 && b[1] is 0 or 168 ||
              b[0] == 198 && (b[1] is 18 or 19 || b[1] == 51 && b[2] == 100) ||
              b[0] == 203 && b[1] == 0 && b[2] == 113);
    }

    private static async ValueTask<Stream> ConnectPublic(SocketsHttpConnectionContext context, CancellationToken cancel)
    {
        var endpoint = context.DnsEndPoint;
        var addresses = await Dns.GetHostAddressesAsync(endpoint.Host, cancel).ConfigureAwait(false);
        var usable = addresses.Where(IsPublic).OrderBy(ip => ip.AddressFamily != AddressFamily.InterNetwork).ToArray();
        if (usable.Length == 0) throw new HttpRequestException();
        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            // Connect to the inspected addresses, without a second DNS lookup.
            await socket.ConnectAsync(usable, endpoint.Port, cancel).ConfigureAwait(false);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch { socket.Dispose(); throw; }
    }

    private static readonly Regex tags = new(@"<link\s+[^<>]{1,4096}>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        TimeSpan.FromMilliseconds(100));
    private static readonly Regex attributes = new("""(?:^|\s)(rel|href|sizes|type)\s*=\s*(?:"([^"]*)"|'([^']*)'|([^\s>]+))""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    internal static IEnumerable<Uri> Candidates(Uri page, string html)
    {
        var links = new List<(Uri Icon, int Score)>();
        foreach (Match tag in tags.Matches(html).Take(96))
        {
            var properties = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            foreach (Match attr in attributes.Matches(tag.Value))
                properties[attr.Groups[1].Value] = WebUtility.HtmlDecode(attr.Groups.Cast<Group>().Skip(2).First(g => g.Success).Value);
            var rel = properties.GetValueOrDefault("rel", "").ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            var touch = rel.Contains("apple-touch-icon") || rel.Contains("apple-touch-icon-precomposed");
            if ((!touch && !rel.Contains("icon")) || !properties.TryGetValue("href", out var href) ||
                string.IsNullOrWhiteSpace(href) || !Uri.TryCreate(page, href, out var icon) || !Allowed(icon) ||
                icon.AbsolutePath.EndsWith(".svg", StringComparison.OrdinalIgnoreCase) ||
                properties.GetValueOrDefault("type") == "image/svg+xml") continue;
            int.TryParse(properties.GetValueOrDefault("sizes", "").Split('x','X')[0], out int pixels);
            links.Add((icon, touch ? 256 : Math.Clamp(pixels, 0, 255)));
        }
        return links.OrderByDescending(pair => pair.Score).Select(pair => pair.Icon)
            .Take(3).Append(new Uri(page, "/favicon.ico")).Distinct();
    }

    private static async Task<(Uri Address, byte[] Bytes)?> Read(HttpClient http, Uri url, bool metadata, CancellationToken cancel)
    {
        int limit = metadata ? 96 * 1024 : 512 * 1024;
        for (int hop = 0; hop < 4 && Allowed(url); hop++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.UserAgent.ParseAdd("GeuttunDesktop/1.0");
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancel).ConfigureAwait(false);
            if ((int)response.StatusCode is 301 or 302 or 303 or 307 or 308 &&
                response.Headers.Location is { } location && Uri.TryCreate(url, location, out var next))
            { url = next; continue; }
            if (!response.IsSuccessStatusCode || !metadata && response.Content.Headers.ContentLength > limit) return null;
            using var input = await response.Content.ReadAsStreamAsync(cancel).ConfigureAwait(false);
            var buffer = new byte[limit + 1];
            int count = 0;
            while (count < buffer.Length)
            {
                int n = await input.ReadAsync(buffer.AsMemory(count), cancel).ConfigureAwait(false);
                if (n == 0) break;
                count += n;
                if (metadata && buffer.AsSpan(0, count).IndexOf("</head>"u8) >= 0) break;
            }
            if (count > limit && !metadata) return null;
            return (url, buffer[..Math.Min(limit, count)]);
        }
        return null;
    }

    internal static async Task<string?> Download(Uri page, CancellationToken cancel, HttpClient? http = null)
    {
        if (!Allowed(page)) return null;
        http ??= client;
        var candidates = new[] { new Uri(page, "/favicon.ico") };
        try
        {
            if (await Read(http, page, true, cancel).ConfigureAwait(false) is { } head)
                candidates = Candidates(head.Address, Encoding.UTF8.GetString(head.Bytes)).ToArray();
        }
        catch (Exception e) when (!cancel.IsCancellationRequested && e is HttpRequestException or IOException or
            RegexMatchTimeoutException or OperationCanceledException or UriFormatException) { }
        foreach (var icon in candidates)
        {
            cancel.ThrowIfCancellationRequested();
            try
            {
                if (await Read(http, icon, false, cancel).ConfigureAwait(false) is not { } resource) continue;
                var data = resource.Bytes;
                if (data is not ([0,0,1,0,..] or [137,80,78,71,13,10,26,10,..] or [255,216,255,..])) continue;
                using var source = new MemoryStream(data, writable: false);
                return GeuttunDeckArtwork.Import(source, legacyFormats: true);
            }
            catch (Exception e) when (!cancel.IsCancellationRequested && e is HttpRequestException or IOException or InvalidDataException
                or ArgumentException or InvalidOperationException or NotSupportedException or FormatException or OperationCanceledException) { }
        }
        return null;
    }
}
