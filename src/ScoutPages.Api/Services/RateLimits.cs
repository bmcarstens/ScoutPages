using System.Net;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;

namespace ScoutPages.Api.Services;

/// <summary>
/// Limits per client address on the endpoints an attacker would hammer without an account: signing in (password
/// guessing across many accounts, which the per-account lockout doesn't stop), two-step codes, registering, password
/// resets and creating units (each new unit seeds data and images). Everything else is unlimited. Over the limit: 429
/// with a message and Retry-After.
/// <list type="bullet">
/// <item>RATE_LIMIT_AUTH_PER_MINUTE (default 30): sign-in, registration and reset requests per address per minute. 0 turns it off.</item>
/// <item>RATE_LIMIT_UNITS_PER_HOUR (default 10): new units per address per hour (multi-unit deployments). 0 turns it off.</item>
/// </list>
/// The address is the client's own, or the one a trusted proxy reports (see TrustedProxies), never a forwarded header
/// from anywhere else: otherwise each request could claim a new address.
/// </summary>
public static class RateLimits
{
    private static readonly string[] AuthPaths =
    [
        "/api/auth/login", "/api/auth/register", "/api/auth/forgot-password", "/api/auth/reset-password",
        "/api/auth/link-existing", "/api/auth/exchange", "/api/auth/reauth", "/api/auth/confirm-email", "/api/invitations/lookup",
    ];

    public static void Add(IServiceCollection services)
    {
        var authPerMinute = Read("RATE_LIMIT_AUTH_PER_MINUTE", 30);
        var unitsPerHour = Read("RATE_LIMIT_UNITS_PER_HOUR", 10);
        services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            o.OnRejected = async (ctx, ct) =>
            {
                if (ctx.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retry))
                    ctx.HttpContext.Response.Headers.RetryAfter = ((int)retry.TotalSeconds).ToString();
                await ctx.HttpContext.Response.WriteAsJsonAsync(new { error = "Too many attempts. Wait a minute and try again." }, ct);
            };
            o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(ctx =>
            {
                var path = ctx.Request.Path.Value ?? "";
                var client = ClientKey(ctx.Connection.RemoteIpAddress);
                // Posts to the sign-in endpoints, and looking up invitation tokens (a GET).
                if (authPerMinute > 0 && AuthPaths.Any(p => path.StartsWith(p, StringComparison.OrdinalIgnoreCase))
                    && (!HttpMethods.IsGet(ctx.Request.Method) || path.StartsWith("/api/invitations/lookup", StringComparison.OrdinalIgnoreCase)))
                    return RateLimitPartition.GetFixedWindowLimiter("auth:" + client, _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = authPerMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0,
                    });
                if (unitsPerHour > 0 && HttpMethods.IsPost(ctx.Request.Method) && path.TrimEnd('/').Equals("/api/units", StringComparison.OrdinalIgnoreCase))
                    return RateLimitPartition.GetFixedWindowLimiter("units:" + client, _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = unitsPerHour, Window = TimeSpan.FromHours(1), QueueLimit = 0,
                    });
                // Checking a Scouting America username and password through this server (Admin > Scoutbook
                // sync): a few tries, so it can't be used to test lists of stolen passwords.
                if (authPerMinute > 0 && HttpMethods.IsPost(ctx.Request.Method) && path.TrimEnd('/').Equals("/api/scoutbook/sign-in", StringComparison.OrdinalIgnoreCase))
                    return RateLimitPartition.GetFixedWindowLimiter("scoutbook:" + client, _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = 5, Window = TimeSpan.FromMinutes(15), QueueLimit = 0,
                    });
                return RateLimitPartition.GetNoLimiter("none");
            });
        });
    }

    /// <summary>
    /// Whose request it is, for the limits: the IPv4 address, or an IPv6 address's /64 (one home or server is normally given
    /// a whole /64, so counting single IPv6 addresses would give one client billions of allowances).
    /// </summary>
    public static string ClientKey(System.Net.IPAddress? ip)
    {
        if (ip == null) return "unknown";
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (ip.AddressFamily != System.Net.Sockets.AddressFamily.InterNetworkV6) return ip.ToString();
        var b = ip.GetAddressBytes();
        Array.Clear(b, 8, 8);
        return new System.Net.IPAddress(b) + "/64";
    }

    private static int Read(string name, int fallback) =>
        int.TryParse(Environment.GetEnvironmentVariable(name), out var v) && v >= 0 ? v : fallback;
}

/// <summary>
/// Which proxies' X-Forwarded-For / -Proto / -Host headers are believed. TRUSTED_PROXIES: comma-separated addresses or
/// ranges (10.0.0.0/8, 203.0.113.7); blank = loopback and private networks (a reverse proxy on the same machine or in
/// the same Docker network). A request from anywhere else keeps its own address, so it can't pretend to be another client
/// (which would get around the rate limits and put false addresses in the audit log).
/// </summary>
public static class TrustedProxies
{
    private static readonly string[] Private = ["127.0.0.0/8", "::1/128", "10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16", "fc00::/7"];

    public static void Configure(ForwardedHeadersOptions o)
    {
        o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost;
        o.KnownIPNetworks.Clear();
        o.KnownProxies.Clear();
        var configured = (Environment.GetEnvironmentVariable("TRUSTED_PROXIES") ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var entry in configured.Length > 0 ? configured : Private)
        {
            var cidr = entry.Contains('/') ? entry : entry + (entry.Contains(':') ? "/128" : "/32");
            if (!System.Net.IPNetwork.TryParse(cidr, out var network)) continue; // not an address or range: ignored
            o.KnownIPNetworks.Add(network);
            // An IPv4 proxy may reach a dual-stack server as ::ffff:a.b.c.d.
            if (network.BaseAddress.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork
                && System.Net.IPNetwork.TryParse($"{network.BaseAddress.MapToIPv6()}/{96 + network.PrefixLength}", out var mapped))
                o.KnownIPNetworks.Add(mapped);
        }
    }
}
