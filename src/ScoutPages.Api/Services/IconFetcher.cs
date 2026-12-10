using System.Net;
using System.Net.Sockets;

namespace ScoutPages.Api.Services;

/// <summary>
/// Downloads icon images named by URL in a list CSV. It can't be used to reach the server's own network: only http
/// and https, and connections go only to public internet addresses (checked when connecting, so redirects and DNS
/// tricks don't get around it), only on ports 80 and 443. Each icon is limited to 256 KB and 15 seconds in all (the
/// download included), and must be an image. Errors don't say how a connection failed, so the import can't be used to
/// find out which hosts and ports answer.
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
                // Checked here, not only on the first URL: a redirect can name another port.
                if (ctx.DnsEndPoint.Port is not (80 or 443))
                    throw new HttpRequestException($"{ctx.DnsEndPoint.Host} uses port {ctx.DnsEndPoint.Port}: only 80 and 443 can be used.");
                var addresses = await Dns.GetHostAddressesAsync(ctx.DnsEndPoint.Host, ct);
                var ip = addresses.FirstOrDefault(IsPublic)
                    ?? throw new NotPublicException($"{ctx.DnsEndPoint.Host} isn't on the public internet.");
                var socket = new Socket(ip.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                try { await socket.ConnectAsync(new IPEndPoint(ip, ctx.DnsEndPoint.Port), ct); return new NetworkStream(socket, ownsSocket: true); }
                catch { socket.Dispose(); throw; }
            },
        };
        http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(15) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("ScoutPages/1.0 (list icon import)");
    }

    /// <summary>The whole download, the body included (HttpClient.Timeout stops at the response headers).</summary>
    private static readonly TimeSpan TotalTime = TimeSpan.FromSeconds(15);
    private const string Unreachable = "the image couldn't be downloaded from that address";
    private const string NotPublic = "only addresses on the public internet can be used";

    /// <summary>The address is on the server's own network (refused by policy: saying so tells nothing about what's there).</summary>
    private sealed class NotPublicException(string message) : IOException(message);

    /// <summary>The image and its type, or an error to show the user.</summary>
    public async Task<(byte[]? Data, string? Type, string? Error)> GetAsync(Uri url, int maxBytes, CancellationToken cancel = default)
    {
        if (url.Scheme != Uri.UriSchemeHttp && url.Scheme != Uri.UriSchemeHttps) return (null, null, "only http and https addresses can be used");
        if (url.IsLoopback || IPAddress.TryParse(url.DnsSafeHost, out var literal) && !IsPublic(literal)) return (null, null, NotPublic);
        if (url.Port is not (80 or 443)) return (null, null, "only addresses on the standard ports (80 and 443) can be used");
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(TotalTime);
        var ct = limit.Token;
        try
        {
            using var resp = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!resp.IsSuccessStatusCode) return (null, null, Unreachable);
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
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { return (null, null, "the site took too long to answer"); }
        catch (HttpRequestException e) when (e.InnerException is NotPublicException) { return (null, null, NotPublic); }
        // One message for refused, unreachable and failed connections, so it can't be used to scan ports (see the class summary).
        catch (HttpRequestException) { return (null, null, Unreachable); }
        catch (IOException) { return (null, null, Unreachable); }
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
                     || (b[0] == 192 && b[1] == 0 && (b[2] == 0 || b[2] == 2))   // IETF protocol assignments, documentation
                     || (b[0] == 192 && b[1] == 88 && b[2] == 99)        // 6to4 relay anycast
                     || (b[0] == 198 && (b[1] == 18 || b[1] == 19))      // benchmarking
                     || (b[0] == 198 && b[1] == 51 && b[2] == 100)       // documentation
                     || (b[0] == 203 && b[1] == 0 && b[2] == 113));      // documentation
        }
        if (ip.AddressFamily == AddressFamily.InterNetworkV6)
        {
            var b = ip.GetAddressBytes();
            if (ip.Equals(IPAddress.IPv6None) || ip.Equals(IPAddress.IPv6Loopback) || ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || ip.IsIPv6Multicast
                || (b[0] & 0xFE) == 0xFC)                               // unique local fc00::/7
                return false;
            // Addresses that carry an IPv4 address (and reach it through a translator or tunnel): judged by that address.
            // IPv4-compatible ::a.b.c.d (first 12 bytes zero),
            if (b.AsSpan(0, 12).IndexOfAnyExcept((byte)0) < 0) return IsPublic(new IPAddress(b.AsSpan(12, 4)));
            // NAT64 64:ff9b::/96 and the local-use 64:ff9b:1::/48,
            if (b[0] == 0x00 && b[1] == 0x64 && b[2] == 0xff && b[3] == 0x9b) return IsPublic(new IPAddress(b.AsSpan(12, 4)));
            // 6to4 2002:a.b.c.d::/16 (the IPv4 address in bytes 2-5),
            if (b[0] == 0x20 && b[1] == 0x02) return IsPublic(new IPAddress(b.AsSpan(2, 4)));
            // Teredo 2001:0::/32 (tunnels to an IPv4 address; never needed for a web image), documentation 2001:db8::/32,
            if (b[0] == 0x20 && b[1] == 0x01 && ((b[2] == 0 && b[3] == 0) || (b[2] == 0x0d && b[3] == 0xb8))) return false;
            // discard-only 100::/64.
            if (b[0] == 0x01 && b[1] == 0x00 && b.AsSpan(2, 6).IndexOfAnyExcept((byte)0) < 0) return false;
            return true;
        }
        return false;
    }
}
