using System.Net;
using System.Net.Sockets;

namespace ScoutPages.Api.Services;

/// <summary>
/// Downloads icon images named by URL in a list CSV. It can't be used to reach the server's own network: only http
/// and https, and connections go only to public internet addresses (checked when connecting, so redirects and DNS
/// tricks don't get around it). Each icon is limited to 256 KB and 15 seconds, and must be an image.
/// </summary>
public class IconFetcher
{
    private readonly HttpClient http;

    public IconFetcher()
    {
        var handler = new SocketsHttpHandler
        {
            UseProxy = false,
            AllowAutoRedirect = true,
            MaxAutomaticRedirections = 3,
            ConnectTimeout = TimeSpan.FromSeconds(10),
            ConnectCallback = async (ctx, ct) =>
            {
                var addresses = await Dns.GetHostAddressesAsync(ctx.DnsEndPoint.Host, ct);
                var ip = addresses.FirstOrDefault(IsPublic)
                    ?? throw new HttpRequestException($"{ctx.DnsEndPoint.Host} isn't on the public internet.");
                var socket = new Socket(ip.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                try { await socket.ConnectAsync(new IPEndPoint(ip, ctx.DnsEndPoint.Port), ct); return new NetworkStream(socket, ownsSocket: true); }
                catch { socket.Dispose(); throw; }
            },
        };
        http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(15) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("ScoutPages/1.0 (list icon import)");
    }

    /// <summary>The image and its type, or an error to show the user.</summary>
    public async Task<(byte[]? Data, string? Type, string? Error)> GetAsync(Uri url, int maxBytes, CancellationToken ct = default)
    {
        if (url.Scheme != Uri.UriSchemeHttp && url.Scheme != Uri.UriSchemeHttps) return (null, null, "only http and https addresses can be used");
        try
        {
            using var resp = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!resp.IsSuccessStatusCode) return (null, null, $"the site answered {(int)resp.StatusCode} {resp.ReasonPhrase}");
            if (resp.Content.Headers.ContentLength > maxBytes) return (null, null, "the image is larger than 256 KB");
            await using var stream = await resp.Content.ReadAsStreamAsync(ct);
            using var ms = new MemoryStream();
            var buffer = new byte[16 * 1024];
            int n;
            while ((n = await stream.ReadAsync(buffer, ct)) > 0)
            {
                ms.Write(buffer, 0, n);
                if (ms.Length > maxBytes) return (null, null, "the image is larger than 256 KB");
            }
            var data = ms.ToArray();
            var type = ImageSniffer.Detect(data);
            return type == null ? (null, null, "it isn't a PNG, JPEG, GIF, WebP or SVG image") : (data, type, null);
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { return (null, null, "the site took too long to answer"); }
        catch (HttpRequestException ex) { return (null, null, ex.Message); }
    }

    /// <summary>False for loopback, private, link-local, carrier-grade NAT, multicast and other non-public addresses.</summary>
    public static bool IsPublic(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (IPAddress.IsLoopback(ip)) return false;
        if (ip.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = ip.GetAddressBytes();
            return !(b[0] == 0 || b[0] == 10 || b[0] == 127 || b[0] >= 224
                     || (b[0] == 100 && b[1] >= 64 && b[1] <= 127)      // carrier-grade NAT
                     || (b[0] == 169 && b[1] == 254)                     // link-local (cloud metadata)
                     || (b[0] == 172 && b[1] >= 16 && b[1] <= 31)
                     || (b[0] == 192 && b[1] == 168)
                     || (b[0] == 192 && b[1] == 0 && b[2] == 0)
                     || (b[0] == 198 && (b[1] == 18 || b[1] == 19)));    // benchmarking
        }
        if (ip.AddressFamily == AddressFamily.InterNetworkV6)
        {
            var b = ip.GetAddressBytes();
            return !(ip.Equals(IPAddress.IPv6None) || ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || ip.IsIPv6Multicast
                     || (b[0] & 0xFE) == 0xFC);                          // unique local fc00::/7
        }
        return false;
    }
}
