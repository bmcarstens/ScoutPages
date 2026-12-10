using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.EntityFrameworkCore;
using ScoutPages.Api.Services;
using ScoutPages.Core.Entities;
using ScoutPages.Core.Enums;
using ScoutPages.Core.Interfaces;
using ScoutPages.Core.Models;
using ScoutPages.Infrastructure.Data;

namespace ScoutPages.Api.Controllers;

/// <summary>
/// The units (organizations) on the site: which unit a page is for, the public list of units and creating one
/// (multi-unit deployments), a unit's own settings, and the System Admin unit's screen.
/// </summary>
[Route("api/units")]
public class UnitsController(AppDbContext db, AppSettings settings, OrgDirectory orgs, UnitSetup setup, TokenService tokens,
    Notifier notifier, Audit audit, BrandingStore branding, Microsoft.AspNetCore.DataProtection.IDataProtectionProvider dp,
    DomainVerification domains, Microsoft.Extensions.Caching.Memory.IMemoryCache cache) : ApiControllerBase
{
    /// <summary>"troop, pack, district or custom".</summary>
    private static string OfferedNames()
    {
        var names = UnitTypes.Offered.Select(t => t.Name.ToLowerInvariant()).ToList();
        return names.Count == 1 ? names[0] : string.Join(", ", names[..^1]) + " or " + names[^1];
    }

    private static object Dto(OrgInfo o) => new { o.Id, o.Slug, o.Name, o.UnitType, o.IsSystemAdmin, o.CustomDomain, o.City, o.State, o.Unlisted };

    /// <summary>A city or state as stored: trimmed, at most the column length, null when blank.</summary>
    private static string? Place(string? value, int max) => string.IsNullOrWhiteSpace(value) ? null : value.Trim()[..Math.Min(value.Trim().Length, max)];

    /// <summary>
    /// Public: the deployment mode and the unit this request is for (from the sign-in, the X-Org header, the
    /// custom domain, the subdomain or ?org=). Multi-unit: an address naming no unit gets the System Admin unit (isDefault, the site's
    /// front page); null before there is one (show the list of units).
    /// </summary>
    /// <summary>
    /// Public: the unit types (see UnitTypes): those offered for a new unit (offered = true) and any others units may
    /// still be, for their names and words.
    /// </summary>
    [HttpGet("types")]
    public IActionResult Types() => Ok(UnitTypes.All.Select(UnitTypes.Describe));

    [HttpGet("context")]
    public IActionResult Context() => Ok(new
    {
        mode = settings.MultiUnit ? "multi" : "single",
        unit = Tenant.Org is { } o ? Dto(o) : null,
        isDefault = Tenant.IsDefault,
        hasSystemAdmin = orgs.SystemAdmin != null,
        // The site's own address, for leaving a unit's custom domain (the list of units is there).
        siteUrl = settings.PublicUrl,
    });

    /// <summary>
    /// Public, only while the site isn't set up (no member account in any unit yet; 404 after): how the server is
    /// deployed, so whoever is setting it up can check it before creating the first account. The deployment mode, the
    /// site's address (PUBLIC_URL) and API address, the database type, the sign-in methods, the email relay and the
    /// document storage with its encryption. No secrets, connection strings or account names.
    /// </summary>
    [HttpGet("setup")]
    public async Task<IActionResult> Setup([FromServices] IAuthenticationSchemeProvider schemes, [FromServices] IDocumentStorage storage)
    {
        if (await db.Users.IgnoreQueryFilters().AnyAsync()) return NotFound();
        var social = (await schemes.GetAllSchemesAsync()).Select(s => s.Name).Where(LocalLogin.SocialProviders.Contains).ToList();
        var signIn = new List<SystemController.Setting>
        {
            new("Email + password", settings.Auth.AllowLocalLogin
                ? social.Count == 0 ? "On (no social sign-in is set up, so it stays on)" : "Allowed (each unit's System Manager turns it on or off)"
                : "Off (AUTH_ALLOW_LOCAL_LOGIN=false)"),
        };
        foreach (var p in LocalLogin.SocialProviders)
            signIn.Add(new(p, social.Contains(p) ? "On" : "Not set up"));
        signIn.Add(new("Two-step verification", "Authenticator app or emailed code, for email + password sign-in"));
        // Account names (SMTP user, cloud credentials) stay on the server's Environment page.
        static List<SystemController.Setting> Public(List<SystemController.Setting> list) =>
            list.Where(s => s.Label is not ("Sign-in" or "Credentials")).ToList();
        return Ok(new
        {
            mode = settings.MultiUnit ? "multi" : "single",
            publicUrl = settings.PublicUrl,
            apiUrl = $"{Request.Scheme}://{Request.Host}{Request.PathBase}/api",
            database = DatabaseSetup.Normalize(settings.Database.Provider),
            signIn,
            email = Public(SystemController.EmailInfo(settings.Email)),
            storage = Public(SystemController.StorageInfo(settings.Storage, storage.EncryptionEnabled)),
            // Single-unit: the unit made at startup from SITE_NAME and UNIT_TYPE.
            unit = settings.MultiUnit ? null : orgs.All.FirstOrDefault() is { } o ? Dto(o) : null,
        });
    }

    /// <summary>
    /// Public: every unit on the site, for the units page (multi-unit deployments), with its title, logo and header
    /// colors so each unit's card looks like its site. The System Admin unit (need to know) and units marked Unlisted
    /// aren't listed.
    /// </summary>
    [HttpGet]
    public IActionResult List() => Ok(orgs.All.Where(o => !o.IsSystemAdmin && !o.Unlisted).OrderBy(o => o.Name).Select(o =>
    {
        var b = branding.For(o.Id);
        return new
        {
            o.Id, o.Slug, o.Name, o.UnitType, o.IsSystemAdmin, o.CustomDomain, o.City, o.State,
            title = b.SiteName,
            logoUrl = b.LogoVersion == null ? null : $"/api/branding/logo?v={b.LogoVersion}&org={o.Slug}",
            headerBackground = b.Colors.GetValueOrDefault("headerBackground"),
            headerText = b.Colors.GetValueOrDefault("headerText"),
        };
    }));

    public record CreateUnitRequest(string Name, string? Slug, OrgType UnitType, string? City = null, string? State = null);

    /// <summary>
    /// Public, multi-unit deployments: creates a unit with the official ranks, positions and awards for its type. The
    /// first unit created is the System Admin unit (type Custom, whatever was asked; suggested name "System Admin" and
    /// slug "system-admin"). Next, its creator makes the unit's first account (which gets every role) with the returned
    /// registerUrl: it carries the unit's claim (see UnitClaims, valid 7 days), so nobody else can register first and take
    /// the unit over. Limited per client (see RateLimits).
    /// </summary>
    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateUnitRequest req)
    {
        if (!settings.MultiUnit) return NotFound(new { error = "This site hosts one unit." });
        var name = req.Name?.Trim() ?? "";
        if (name.Length is < 2 or > 200) return Problem400("Give the unit a name (2-200 characters).");
        var systemAdmin = orgs.SystemAdmin == null;
        if (!systemAdmin && !UnitTypes.IsOffered(req.UnitType))
            return Problem400($"Choose {OfferedNames()} (Admin is only for the System Admin unit).");
        var slug = string.IsNullOrWhiteSpace(req.Slug) ? OrgDirectory.Slugify(name) : req.Slug.Trim().ToLowerInvariant();
        if (orgs.SlugProblem(slug) is { } problem) return Problem400(problem);
        var org = await setup.CreateAsync(name, slug, req.UnitType, Place(req.City, 100), Place(req.State, 50));
        return Ok(new { unit = Dto(org), registerUrl = $"/{org.Slug}/register?claim={Uri.EscapeDataString(UnitClaims.Issue(dp, org.Id))}" });
    }

    public record UnitSettingsRequest(string Name, string Slug, OrgType UnitType, string? CustomDomain = null, string? City = null, string? State = null,
        bool? Unlisted = null);

    /// <summary>
    /// System Manager: the unit's name, slug (its address), type and (multi-unit deployments) custom domain. Changing
    /// the type shows the other program's ranks and positions (add them from the Admin page); changing the slug changes
    /// the unit's address. The custom domain is stored without "www." (both forms reach the unit); blank removes it (and any
    /// domain waiting to be verified) right away. A new domain only waits: it reaches the unit once its DNS TXT record is
    /// found (POST current/verify-domain, see DomainVerification); until then the unit keeps the domain it had. The answer
    /// is the unit, with pendingDomain (the record to add) when one is waiting.
    /// </summary>
    [Authorize, HttpPut("current")]
    public async Task<IActionResult> UpdateCurrent([FromBody] UnitSettingsRequest req)
    {
        if (!Me.Has(SystemRoles.SystemManager) || Me.EmulatedBy != null) return Forbidden();
        var org = await db.Organizations.FirstAsync(o => o.Id == Tenant.Require.Id);
        var name = req.Name?.Trim() ?? "";
        if (name.Length is < 2 or > 200) return Problem400("Give the unit a name (2-200 characters).");
        // The System Admin unit stays type Custom; other units are troops, packs or custom.
        var unitType = org.IsSystemAdmin ? OrgType.Custom : req.UnitType;
        // A type no longer offered can be kept, not chosen.
        if (!org.IsSystemAdmin && unitType != org.UnitType && !UnitTypes.IsOffered(unitType)) return Problem400($"Choose {OfferedNames()}.");
        var slug = req.Slug?.Trim().ToLowerInvariant() ?? "";
        if (slug != org.Slug && orgs.SlugProblem(slug) is { } problem) return Problem400(problem);
        var domain = OrgDirectory.NormalizeDomain(req.CustomDomain);
        if (domain != "" && !settings.MultiUnit) return Problem400("Custom domains are for multi-unit sites; this site's address is PUBLIC_URL.");
        if (domain != "" && orgs.DomainProblem(domain, org.Id, settings.PublicUrl) is { } domainProblem) return Problem400(domainProblem);
        var before = $"{org.Name} ({org.Slug}, {UnitTypes.Get(org.UnitType).Key}{(org.CustomDomain != null ? ", " + org.CustomDomain : "")})";
        org.Name = name; org.Slug = slug; org.UnitType = unitType;
        if (domain == "") { org.CustomDomain = null; org.PendingCustomDomain = null; org.CustomDomainToken = null; }
        else if (domain != org.CustomDomain && domain != org.PendingCustomDomain)
        {
            // Waits for its TXT record; the unit keeps its current domain meanwhile.
            org.PendingCustomDomain = domain;
            org.CustomDomainToken = DomainVerification.NewToken();
            await audit.LogAsync("CustomDomainRequested", "Organization", org.Id, domain);
        }
        org.City = Place(req.City, 100); org.State = Place(req.State, 50);
        if (req.Unlisted is bool unlisted) org.Unlisted = unlisted;
        await db.SaveChangesAsync();
        await Seeder.EnsureNoRankAsync(db, unitType); // a new type with no ranks yet: scouts can still sign up
        await orgs.ReloadAsync();
        // A type that never had health forms gets its standard ones (the Annual Health and Medical Record for packs and troops).
        if (!await db.HealthFormTypes.IgnoreQueryFilters(QueryFilters.AllButTenant).AnyAsync(h => h.OrgType == unitType))
            await HttpContext.RequestServices.GetRequiredService<UnitCatalog>().AddHealthFormsAsync(unitType);
        await branding.ReloadAsync(org.Id); // the default title is the unit's name
        await audit.LogAsync("UnitSettingsChanged", "Organization", org.Id, $"{before} -> {org.Name} ({org.Slug}, {UnitTypes.Get(org.UnitType).Key}{(org.CustomDomain != null ? ", " + org.CustomDomain : "")})");
        return Ok(WithPending(orgs.ById(org.Id)!, org));
    }

    /// <summary>The unit (Dto) and, for its System Manager, the custom domain waiting for its TXT record.</summary>
    private object WithPending(OrgInfo info, Organization org) => new
    {
        info.Id, info.Slug, info.Name, info.UnitType, info.IsSystemAdmin, info.CustomDomain, info.City, info.State, info.Unlisted,
        pendingDomain = Pending(org),
    };

    private static object? Pending(Organization org) => org.PendingCustomDomain is { } d && org.CustomDomainToken is { } t
        ? new { domain = d, recordName = DomainVerification.RecordName(d), recordValue = DomainVerification.RecordValue(t) }
        : null;

    /// <summary>System Manager: the unit's verified custom domain and the one waiting for its DNS TXT record, if any.</summary>
    [Authorize, HttpGet("current/domain")]
    public async Task<IActionResult> CurrentDomain()
    {
        if (!Me.Has(SystemRoles.SystemManager) || Me.EmulatedBy != null) return Forbidden();
        var org = await db.Organizations.AsNoTracking().FirstAsync(o => o.Id == Tenant.Require.Id);
        return Ok(new { customDomain = org.CustomDomain, pendingDomain = Pending(org) });
    }

    /// <summary>
    /// System Manager: checks DNS for the waiting domain's TXT record ("_scoutpages-verify.&lt;domain&gt;" holding
    /// "scoutpages-verify=&lt;token&gt;"). Found: the domain becomes the unit's custom domain (replacing any earlier one).
    /// Not found: 400 naming the record (DNS changes can take a while to show), and the next check waits 10 seconds.
    /// </summary>
    [Authorize, HttpPost("current/verify-domain")]
    public async Task<IActionResult> VerifyDomain(CancellationToken ct)
    {
        if (!Me.Has(SystemRoles.SystemManager) || Me.EmulatedBy != null) return Forbidden();
        var org = await db.Organizations.FirstAsync(o => o.Id == Tenant.Require.Id, ct);
        if (org.PendingCustomDomain is not { } domain || org.CustomDomainToken is not { } token)
            return Problem400("No domain is waiting to be verified. Enter one in Custom domain and save first.");
        var throttle = $"verify-domain:{org.Id}";
        if (cache.TryGetValue(throttle, out _)) return Problem400("Checked a moment ago. Wait a few seconds and try again.");
        if (!await domains.HasRecordAsync(domain, token, ct))
        {
            cache.Set(throttle, true, TimeSpan.FromSeconds(10)); // not found: the next look waits a little
            return Problem400($"The TXT record wasn't found. Add a TXT record named {DomainVerification.RecordName(domain)} with the value " +
                              $"{DomainVerification.RecordValue(token)} at your DNS provider, then try again. New DNS records can take a while to show up.");
        }
        // Another unit may have verified it since this one asked.
        if (orgs.DomainProblem(domain, org.Id, settings.PublicUrl) is { } problem) return Problem400(problem);
        var before = org.CustomDomain;
        org.CustomDomain = domain; org.PendingCustomDomain = null; org.CustomDomainToken = null;
        await db.SaveChangesAsync(ct);
        await orgs.ReloadAsync(ct);
        await audit.LogAsync("CustomDomainVerified", "Organization", org.Id, $"{before ?? "none"} -> {domain}");
        return Ok(new { customDomain = domain, pendingDomain = (object?)null });
    }

    /// <summary>System Manager: stops waiting for the pending domain (the verified one, if any, stays).</summary>
    [Authorize, HttpDelete("current/pending-domain")]
    public async Task<IActionResult> CancelPendingDomain()
    {
        if (!Me.Has(SystemRoles.SystemManager) || Me.EmulatedBy != null) return Forbidden();
        var org = await db.Organizations.FirstAsync(o => o.Id == Tenant.Require.Id);
        if (org.PendingCustomDomain == null) return NoContent();
        await audit.LogAsync("CustomDomainRequestCancelled", "Organization", org.Id, org.PendingCustomDomain);
        org.PendingCustomDomain = null; org.CustomDomainToken = null;
        await db.SaveChangesAsync();
        return NoContent();
    }

    // ───────────── System Admin unit (multi-unit deployments) ─────────────

    private bool IsSystemAdmin => settings.MultiUnit && Tenant.Org?.IsSystemAdmin == true
                                  && Me.Has(SystemRoles.SystemManager) && Me.EmulatedBy == null;

    /// <summary>
    /// System Admin unit's System Managers: every other unit with its System Managers (the accounts that can be
    /// emulated from here). The only place that reads across units.
    /// </summary>
    [Authorize, HttpGet("admin")]
    public async Task<IActionResult> Admin()
    {
        if (!IsSystemAdmin) return Forbidden();
        string[] anyUnit = [QueryFilters.Tenant];
        var managers = await db.UserRoleAssignments.IgnoreQueryFilters(anyUnit)
            .Where(a => a.Role.Title == SystemRoles.SystemManager && !a.User.IsDeleted && a.User.OrganizationId == a.OrganizationId)
            .Select(a => new { a.OrganizationId, a.UserId, a.User.DisplayName, a.User.Email, a.User.IsActive })
            .ToListAsync();
        var members = await db.Users.IgnoreQueryFilters(anyUnit).Where(u => !u.IsDeleted)
            .GroupBy(u => u.OrganizationId).Select(g => new { g.Key, count = g.Count() }).ToListAsync();
        return Ok(orgs.All.Where(o => !o.IsSystemAdmin).OrderBy(o => o.Name).Select(o => new
        {
            o.Id, o.Slug, o.Name, o.UnitType, o.CustomDomain, o.Unlisted,
            members = members.FirstOrDefault(m => m.Key == o.Id)?.count ?? 0,
            systemManagers = managers.Where(m => m.OrganizationId == o.Id).OrderBy(m => m.DisplayName)
                .Select(m => new { id = m.UserId, m.DisplayName, m.Email, m.IsActive }),
        }));
    }

    /// <summary>
    /// System Admin unit's System Managers: sign in as another unit's System Manager (60 minutes, like emulation within
    /// a unit). Recorded in both units' audit logs, and the System Manager is emailed.
    /// </summary>
    [Authorize, HttpPost("admin/emulate/{userId:int}")]
    public async Task<IActionResult> EmulateSystemManager(int userId)
    {
        if (!IsSystemAdmin) return Forbidden();
        string[] anyUnit = [QueryFilters.Tenant];
        var user = await db.Users.IgnoreQueryFilters(anyUnit).AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId && !u.IsDeleted);
        if (user == null || orgs.ById(user.OrganizationId) is not { IsSystemAdmin: false } unit) return NotFound();
        if (!user.IsActive) return Problem400("Inactive members can't be emulated.");
        if (!await db.UserRoleAssignments.IgnoreQueryFilters(anyUnit)
                .AnyAsync(a => a.UserId == userId && a.OrganizationId == user.OrganizationId && a.Role.Title == SystemRoles.SystemManager))
            return Problem400("Only a unit's System Managers can be emulated from here.");

        var me = Me.User!;
        var when = DateTime.UtcNow;
        await audit.LogAsync("CrossUnitEmulationStarted", "User", userId, $"{unit.Name} ({unit.Slug}): {user.DisplayName}");
        // The other unit's own audit log records it too, and its System Manager is told.
        db.AuditLogs.Add(new AuditLog
        {
            OrganizationId = unit.Id, UserId = userId, Action = "EmulatedBySystemAdmin", EntityType = "User", EntityId = userId,
            Detail = $"{me.DisplayName} ({me.Email}) from the System Admin unit", IpAddress = HttpContext.Connection.RemoteIpAddress?.ToString(),
        });
        await db.SaveChangesAsync();
        notifier.Send([user.Email], "A site administrator signed in as you",
            $"Hi {user.DisplayName}, {me.DisplayName} from the site's System Admin unit signed in as you on {unit.Name} at {when:u} " +
            "to help look after the unit. It lasts up to 60 minutes, and everything done is recorded in your unit's audit log.", account: true);
        return Ok(new { token = tokens.Create(user, emulatedBy: me.Id), user.DisplayName, unit = Dto(unit) });
    }
}
