using System.Collections.Concurrent;
using System.Security.Claims;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using ScoutPages.Core.Entities;
using ScoutPages.Core.Enums;
using ScoutPages.Core.Interfaces;
using ScoutPages.Core.Models;
using ScoutPages.Infrastructure.Data;

namespace ScoutPages.Api.Services;

/// <summary>What the app needs to know about a unit, cached in memory.</summary>
public sealed record OrgInfo(int Id, string Slug, string Name, OrgType UnitType, bool IsSystemAdmin, string? CustomDomain,
    string? City = null, string? State = null, bool Unlisted = false);

/// <summary>
/// All units (organizations), kept in memory: looked up on every request by slug (path, subdomain, header), by custom
/// domain, or by id (the token). Refreshed at startup and whenever a unit is created or changed.
/// </summary>
public partial class OrgDirectory(IServiceScopeFactory scopes)
{
    private ConcurrentDictionary<int, OrgInfo> byId = new();

    public async Task ReloadAsync(CancellationToken ct = default)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var all = await db.Organizations.AsNoTracking().ToListAsync(ct);
        byId = new ConcurrentDictionary<int, OrgInfo>(all.ToDictionary(o => o.Id, o => new OrgInfo(o.Id, o.Slug, o.Name, o.UnitType, o.IsSystemAdmin, o.CustomDomain, o.City, o.State, o.Unlisted)));
    }

    public IReadOnlyCollection<OrgInfo> All => byId.Values.OrderBy(o => o.Id).ToList();
    public OrgInfo? ById(int id) => byId.GetValueOrDefault(id);
    public OrgInfo? BySlug(string? slug) =>
        string.IsNullOrWhiteSpace(slug) ? null : byId.Values.FirstOrDefault(o => string.Equals(o.Slug, slug.Trim(), StringComparison.OrdinalIgnoreCase));
    /// <summary>The unit whose custom domain this host is ("troop4.com" or "www.troop4.com").</summary>
    public OrgInfo? ByDomain(string? host)
    {
        var domain = NormalizeDomain(host);
        return domain == "" ? null : byId.Values.FirstOrDefault(o => string.Equals(o.CustomDomain, domain, StringComparison.OrdinalIgnoreCase));
    }
    /// <summary>Single-unit deployments: the unit (the oldest, if there were ever more).</summary>
    public OrgInfo? Single => byId.Values.OrderBy(o => o.Id).FirstOrDefault();
    public OrgInfo? SystemAdmin => byId.Values.Where(o => o.IsSystemAdmin).OrderBy(o => o.Id).FirstOrDefault();

    [GeneratedRegex("^[a-z0-9](?:[a-z0-9-]{1,38}[a-z0-9])$")]
    private static partial Regex SlugShape();

    /// <summary>
    /// First path segments the web app and server already use, so a unit can't take them as its slug (/events would
    /// be ambiguous).
    /// </summary>
    public static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "api", "hubs", "swagger", "openapi", "healthz", "assets", "media", "units", "manage-units", "login", "register", "auth", "events", "posts",
        "channels", "documents", "lists", "equipment", "members", "people", "profile", "admin", "system", "invite", "www", "app",
        "signin-microsoft", "signin-google", "signin-apple", "signin-facebook", "favicon.ico", "favicon.svg", "favicon.png", "apple-touch-icon.png", "index.html", "static", "pages", "privacy", "terms", "license", "forgot-password", "reset-password",
    };

    /// <summary>Why a slug can't be used, or null when it can.</summary>
    public string? SlugProblem(string slug)
    {
        if (!SlugShape().IsMatch(slug)) return "Use 3-40 lowercase letters, digits and hyphens (not at the start or end).";
        if (Reserved.Contains(slug)) return $"\"{slug}\" is used by the site itself. Choose another.";
        if (BySlug(slug) != null) return $"\"{slug}\" is already taken.";
        return null;
    }

    [GeneratedRegex(@"^(?=.{4,253}$)(?:[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\.)+[a-z](?:[a-z0-9-]{0,61}[a-z0-9])$")]
    private static partial Regex DomainShape();

    /// <summary>
    /// A custom domain as stored: lowercase, without a scheme, path, port, trailing dot or leading "www." (the www form
    /// is accepted automatically). "https://www.Troop4.com/" → "troop4.com".
    /// </summary>
    public static string NormalizeDomain(string? value)
    {
        var d = (value ?? "").Trim().ToLowerInvariant();
        var scheme = d.IndexOf("://", StringComparison.Ordinal);
        if (scheme >= 0) d = d[(scheme + 3)..];
        var end = d.IndexOfAny(['/', '?', '#', ':']);
        if (end >= 0) d = d[..end];
        d = d.TrimEnd('.');
        return d.StartsWith("www.", StringComparison.Ordinal) ? d[4..] : d;
    }

    /// <summary>
    /// Why a (normalized) custom domain can't be used by a unit, or null when it can. The site's own host and its
    /// subdomains are refused: those addresses already belong to the site and its units' slugs.
    /// </summary>
    public string? DomainProblem(string domain, int unitId, string publicUrl)
    {
        if (!DomainShape().IsMatch(domain)) return "Enter a domain name like troop4.com (without http:// or a path).";
        var siteHost = Uri.TryCreate(publicUrl, UriKind.Absolute, out var u) ? NormalizeDomain(u.Host) : "";
        if (siteHost != "" && (domain == siteHost || domain.EndsWith("." + siteHost, StringComparison.Ordinal)))
            return $"{domain} is part of this site's own address. Use the unit's slug instead, or a domain of its own.";
        if (byId.Values.Any(o => o.Id != unitId && string.Equals(o.CustomDomain, domain, StringComparison.OrdinalIgnoreCase)))
            return $"{domain} is already used by another unit.";
        return null;
    }

    /// <summary>
    /// A unit's address at this host has no slug in front: its custom domain, or its subdomain (troop-12.example.org).
    /// Elsewhere (the site's own host) its pages are under /slug/.
    /// </summary>
    public bool AtRoot(OrgInfo org, string host)
    {
        if (ByDomain(host)?.Id == org.Id) return true;
        var dot = host.IndexOf('.');
        return dot > 0 && string.Equals(host[..dot], org.Slug, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The full address of a page in a unit's web app, for emails: on its custom domain when it has one (multi-unit
    /// deployments), else PUBLIC_URL with /slug in front (multi-unit) or as is (single unit).
    /// </summary>
    public static string Link(AppSettings settings, OrgInfo? org, string path)
    {
        var site = settings.PublicUrl.TrimEnd('/');
        if (!settings.MultiUnit || org == null) return site + path;
        if (org.CustomDomain is { Length: > 0 } domain)
            return $"{(Uri.TryCreate(site, UriKind.Absolute, out var u) ? u.Scheme : "https")}://{domain}{path}";
        return $"{site}/{org.Slug}{path}";
    }

    /// <summary>A slug made from a name: "Troop 12 Springfield" → "troop-12-springfield".</summary>
    public static string Slugify(string name)
    {
        var s = Regex.Replace(name.Trim().ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
        if (s.Length > 40) s = s[..40].Trim('-');
        return s.Length < 3 ? "unit" : s;
    }
}

/// <summary>
/// The unit the current request works in (see TenantMiddleware). The database context reads OrganizationId to filter
/// every query and stamp new rows. Outside a request (startup) or for work across units, code sets it explicitly.
/// </summary>
public class TenantContext(IHttpContextAccessor http, OrgDirectory orgs, AppSettings settings) : ITenantProvider
{
    public const string OrgClaim = "org";
    public const string OrgSlugClaim = "org_slug";

    private OrgInfo? org;

    /// <summary>
    /// Multi-unit deployments: the address named no unit, so the System Admin unit was used (the site's own front page).
    /// </summary>
    public bool IsDefault { get; private set; }

    /// <summary>
    /// The current unit. Falls back to the signed-in token's unit, so it also holds where the middleware didn't run
    /// (live messaging calls, which get their own services).
    /// </summary>
    public OrgInfo? Org => org ??= FromClaims();
    public int? OrganizationId => Org?.Id;
    public OrgInfo Require => Org ?? throw new InvalidOperationException("No unit is chosen for this request.");
    public OrgType UnitType => Require.UnitType;

    public void Set(OrgInfo? value, bool isDefault = false) { org = value; IsDefault = isDefault; }

    private OrgInfo? FromClaims()
    {
        var user = http.HttpContext?.User;
        if (user?.Identity?.IsAuthenticated != true) return null;
        return int.TryParse(user.FindFirstValue(OrgClaim), out var id) ? orgs.ById(id) : settings.MultiUnit ? null : orgs.Single;
    }
}

/// <summary>
/// Chooses the unit for each request: from the signed-in token, otherwise (before sign-in) from the X-Org header the
/// web app sends, ?org=, the unit's custom domain (troop4.com or www.troop4.com) or the subdomain (troop-12.example.org). Single-unit deployments always use their one unit. In
/// a multi-unit deployment, an address that names no unit gets the System Admin unit (the site's front page); before
/// there is one, unit data without a unit is refused (400, unitRequired).
/// </summary>
public partial class TenantMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext ctx, TenantContext tenant, OrgDirectory orgs, AppSettings settings)
    {
        var user = ctx.User;
        OrgInfo? org = null;
        var isDefault = false;
        if (user.Identity?.IsAuthenticated == true && user.Identity.AuthenticationType != "External")
        {
            // Signed in: the account's unit, whatever the address says. Tokens from before units existed have none; on a
            // single-unit site that can only be the one unit.
            org = int.TryParse(user.FindFirstValue(TenantContext.OrgClaim), out var id) ? orgs.ById(id)
                : settings.MultiUnit ? null : orgs.Single;
            if (org == null) { ctx.Response.StatusCode = StatusCodes.Status401Unauthorized; return; }
        }
        else if (!settings.MultiUnit) org = orgs.Single;
        else
        {
            org = orgs.BySlug(ctx.Request.Headers["X-Org"].FirstOrDefault())
                  ?? orgs.BySlug(ctx.Request.Query["org"].FirstOrDefault())
                  ?? FromHost(ctx.Request.Host.Host, orgs);
            if (org == null && orgs.SystemAdmin is { } admin) { org = admin; isDefault = true; }
        }
        tenant.Set(org, isDefault);

        var path = ctx.Request.Path.Value ?? "";
        if (org == null && NeedsUnit(path))
        {
            ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
            await ctx.Response.WriteAsJsonAsync(new { error = "Choose a unit first.", unitRequired = true });
            return;
        }
        await next(ctx);
    }

    /// <summary>A unit's custom domain (troop4.com, www.troop4.com), else troop-12.example.org → "troop-12", if that's a unit.</summary>
    private static OrgInfo? FromHost(string host, OrgDirectory orgs)
    {
        if (orgs.ByDomain(host) is { } org) return org;
        var dot = host.IndexOf('.');
        return dot > 0 ? orgs.BySlug(host[..dot]) : null;
    }

    /// <summary>API calls about a unit's data. The unit directory, public icons, health and docs work without one.</summary>
    private static bool NeedsUnit(string path) =>
        (path.StartsWith("/api/", StringComparison.OrdinalIgnoreCase) || path.StartsWith("/hubs/", StringComparison.OrdinalIgnoreCase))
        && !path.StartsWith("/api/units", StringComparison.OrdinalIgnoreCase)
        && !path.StartsWith("/api/auth/external-callback", StringComparison.OrdinalIgnoreCase)
        // A member's calendar feed: the token says which unit.
        && !path.StartsWith("/api/calendar/feed/", StringComparison.OrdinalIgnoreCase)
        && !IconPath().IsMatch(path);

    [GeneratedRegex(@"^/api/lookups/(ranks|awards|positions|units|listitems)/\d+/icon$", RegexOptions.IgnoreCase)]
    private static partial Regex IconPath();
}
