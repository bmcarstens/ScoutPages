using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using ScoutPages.Api.Services;
using ScoutPages.Core.Entities;
using ScoutPages.Core.Enums;
using ScoutPages.Core.Models;
using ScoutPages.Infrastructure.Data;

namespace ScoutPages.Api.Controllers;

public static class ExternalAuth
{
    public const string Scheme = "External";
}

[Route("api/auth")]
public class AuthController(
    UserManager<User> users, SignInManager<User> signIn, AppDbContext db, TokenService tokens,
    IMemoryCache cache, IDataProtectionProvider dp, AppSettings settings, IAuthenticationSchemeProvider schemes, BrandingStore branding, Notifier notifier,
    OrgDirectory orgs) : ApiControllerBase
{
    private ITimeLimitedDataProtector Tickets => dp.CreateProtector("registration-ticket").ToTimeLimitedDataProtector();
    private static readonly string[] Social = ["Microsoft", "Google", "Facebook"];

    /// <summary>Public: which sign-in methods are enabled, the site name, and whether nobody has registered yet.</summary>
    [HttpGet("providers")]
    public async Task<IActionResult> Providers()
    {
        var all = await schemes.GetAllSchemesAsync();
        return Ok(new
        {
            local = settings.Auth.AllowLocalLogin,
            external = all.Where(s => Social.Contains(s.Name)).Select(s => s.Name),
            siteName = branding.Current.SiteName,
            // The unit you're signing in to (accounts belong to one unit).
            unit = Tenant.Org is { } o ? new { o.Slug, o.Name, o.UnitType, o.IsSystemAdmin } : null,
            isFirstUser = !await db.Users.AnyAsync()
        });
    }

    // ───────────── Social login ─────────────
    /// <summary>
    /// Starts a social sign-in (Microsoft, Google or Facebook) for the current unit (?org=slug in multi-unit
    /// deployments). Browser redirect, not for API clients.
    /// </summary>
    [HttpGet("external/{provider}")]
    public async Task<IActionResult> External(string provider)
    {
        if (!Social.Contains(provider) || await schemes.GetSchemeAsync(provider) == null) return NotFound();
        if (Tenant.Org is not { } org) return Redirect("/");
        var props = new AuthenticationProperties { RedirectUri = Url.Action(nameof(ExternalCallback)) };
        props.Items["provider"] = provider;
        props.Items["org"] = org.Id.ToString();
        return Challenge(props, provider);
    }

    /// <summary>Where the social provider returns. Signs in an existing member or starts registration. Browser redirect.</summary>
    [HttpGet("external-callback")]
    public async Task<IActionResult> ExternalCallback()
    {
        var result = await HttpContext.AuthenticateAsync(ExternalAuth.Scheme);
        await HttpContext.SignOutAsync(ExternalAuth.Scheme);
        // The unit the sign-in started from (the provider's redirect carries no unit of its own).
        string? orgId = null;
        result.Properties?.Items.TryGetValue("org", out orgId);
        var org = int.TryParse(orgId, out var oid) ? orgs.ById(oid) : orgs.Single;
        if (org == null || (settings.MultiUnit && orgId == null)) return Redirect("/");
        Tenant.Set(org);
        if (!result.Succeeded || result.Principal == null) return Redirect(UnitPath(org, "/login?error=external"));

        var p = result.Principal;
        string? provider = null;
        result.Properties?.Items.TryGetValue("provider", out provider);
        if (provider == null) return Redirect(UnitPath(org, "/login?error=external"));
        var key = p.FindFirstValue(ClaimTypes.NameIdentifier);
        if (key == null) return Redirect(UnitPath(org, "/login?error=external"));

        // Logins are stored per unit ("unit:key"), so one social account can sign in to several units. Logins saved
        // before that have the bare key; the unit filter on users keeps them to their own unit.
        var user = await users.FindByLoginAsync(provider, LoginKey(org, key)) ?? await users.FindByLoginAsync(provider, key);
        if (user != null)
        {
            if (!user.IsActive || user.IsDeleted) return Redirect(UnitPath(org, "/login?error=inactive"));
            return Redirect(UnitPath(org, "/auth/callback?code=" + Uri.EscapeDataString(IssueCode(user))));
        }

        // New user: hand the SPA a short-lived signed ticket to complete registration (in this unit).
        var ticket = new RegistrationTicket(provider, key, p.FindFirstValue(ClaimTypes.Email),
            p.FindFirstValue(ClaimTypes.Name), p.FindFirstValue("picture"), org.Id);
        var protectedTicket = Tickets.Protect(System.Text.Json.JsonSerializer.Serialize(ticket), TimeSpan.FromMinutes(30));
        return Redirect(UnitPath(org, "/register?ticket=" + Uri.EscapeDataString(protectedTicket)));
    }

    /// <summary>Swaps the one-time code from a social sign-in for an API token.</summary>
    [HttpPost("exchange")]
    public async Task<IActionResult> Exchange([FromBody] CodeRequest req)
    {
        if (!cache.TryGetValue("code:" + req.Code, out int userId)) return Unauthorized();
        cache.Remove("code:" + req.Code);
        var user = await users.FindByIdAsync(userId.ToString());
        if (user == null || !user.IsActive || user.IsDeleted) return Unauthorized();
        return Ok(new { token = tokens.Create(user) });
    }

    /// <summary>Reads a social-registration ticket (provider, email, name) to pre-fill the sign-up form.</summary>
    [HttpGet("ticket")]
    public IActionResult ReadTicket([FromQuery] string ticket)
    {
        var t = Unprotect(ticket);
        return t == null ? BadRequest(new { error = "Registration link expired. Please sign in again." })
            : Ok(new { t.Provider, t.Email, t.Name });
    }

    // ───────────── Registration ─────────────
    /// <summary>Creates an account (email + password, social ticket, or invitation). New members wait for a User Manager's approval unless invited by a manager or first on the site.</summary>
    [HttpPost("register")]
    public async Task<IActionResult> Register([FromBody] RegisterRequest req)
    {
        RegistrationTicket? ticket = null;
        if (!string.IsNullOrEmpty(req.Ticket))
        {
            ticket = Unprotect(req.Ticket);
            if (ticket == null) return Problem400("Registration link expired. Please sign in again.");
            if (ticket.OrgId != Tenant.Require.Id) return Problem400("This sign-up link is for another unit.");
        }
        else if (!settings.Auth.AllowLocalLogin) return Problem400("Please register with a social login.");
        else if (string.IsNullOrWhiteSpace(req.Password)) return Problem400("Password is required.");

        var email = (ticket?.Email ?? req.Email)?.Trim();
        if (string.IsNullOrWhiteSpace(email)) email = req.Email?.Trim();
        if (string.IsNullOrWhiteSpace(email)) return Problem400("Email is required.");

        // An invitation proves the address (the link was emailed to it) and, from a User Manager or System
        // Manager who still holds that role, approves the account. It only works for the invited address.
        Invitation? invite = null;
        var autoApprove = false;
        if (!string.IsNullOrWhiteSpace(req.Invite))
        {
            var hash = InvitationsController.Hash(req.Invite);
            invite = await db.Invitations.Include(i => i.InvitedBy)
                .FirstOrDefaultAsync(i => i.TokenHash == hash && i.AcceptedAt == null && i.ExpiresAt > DateTime.UtcNow);
            if (invite == null) return Problem400("This invitation link is invalid or has expired. Ask for a new one.");
            if (!string.Equals(invite.Email, email, StringComparison.OrdinalIgnoreCase))
                return Problem400($"This invitation was sent to {invite.Email}. Sign up with that address.");
            autoApprove = invite.AutoApprove && invite.InvitedBy.IsActive && !invite.InvitedBy.IsDeleted
                && await db.UserRoleAssignments.AnyAsync(a => a.UserId == invite.InvitedByUserId
                    && (a.Role.Title == SystemRoles.UserManager || a.Role.Title == SystemRoles.SystemManager));
        }

        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(req.DisplayName)) errors.Add("Display name is required.");
        if (req.UserType is not (UserType.Scout or UserType.UnitAdult or UserType.RegisteredLeader or UserType.ExternalRegisteredLeader or UserType.ExternalAdult))
            errors.Add("Choose a member type.");
        if (req.UserType is UserType.Scout or UserType.RegisteredLeader && req.DateOfBirth == null)
            errors.Add("Date of birth is required for youth and registered leaders.");
        if (req.UserType is UserType.Scout or UserType.RegisteredLeader && string.IsNullOrWhiteSpace(req.Gender))
            errors.Add("Gender is required for youth and registered leaders.");
        if (req.Allergies?.Trim().Length > 1000) errors.Add("Allergies can be at most 1000 characters.");
        if (req.ScoutAccountId?.Trim().Length > 50) errors.Add("Scout Account ID can be at most 50 characters.");
        if (req.UserType == UserType.Scout && req.RankId == null) errors.Add("Rank is required for youth.");
        else if (req.UserType == UserType.Scout && !await db.Ranks.AnyAsync(r => r.Id == req.RankId && r.OrgType == UnitType))
            errors.Add($"Choose a {UnitType.ToString().ToLowerInvariant()} rank.");
        if (errors.Count > 0) return Problem400(errors.ToArray());

        await using var tx = await db.Database.BeginTransactionAsync();
        var isFirst = !await db.Users.AnyAsync();
        var user = new User
        {
            Email = email, UserName = email, EmailConfirmed = ticket?.Email != null || invite != null,
            DisplayName = req.DisplayName!.Trim(), Phone = req.Phone, Address = req.Address,
            UserType = req.UserType, DateOfBirth = req.DateOfBirth, Gender = string.IsNullOrWhiteSpace(req.Gender) ? null : req.Gender.Trim(),
            RankId = req.UserType == UserType.Scout ? req.RankId : null,
            UnitId = req.UnitId, TimeZone = req.TimeZone,
            Allergies = string.IsNullOrWhiteSpace(req.Allergies) ? null : req.Allergies.Trim(),
            ScoutAccountId = string.IsNullOrWhiteSpace(req.ScoutAccountId) ? null : req.ScoutAccountId.Trim(),
            ApprovedAt = isFirst || autoApprove ? DateTime.UtcNow : null,
            ApprovedByUserId = autoApprove ? invite!.InvitedByUserId : null,
            SocialProviderId = ticket == null ? null : $"{ticket.Provider}:{ticket.Key}"
        };
        var created = ticket == null ? await users.CreateAsync(user, req.Password!) : await users.CreateAsync(user);
        if (!created.Succeeded) return Problem400(created.Errors.Select(e => e.Description).ToArray());
        if (ticket != null)
        {
            var linked = await users.AddLoginAsync(user, new UserLoginInfo(ticket.Provider, LoginKey(Tenant.Require, ticket.Key), ticket.Provider));
            if (!linked.Succeeded) return Problem400(linked.Errors.Select(e => e.Description).ToArray());
        }

        // The first user to register receives every role.
        if (isFirst)
        {
            foreach (var role in await db.Roles.ToListAsync())
                db.UserRoleAssignments.Add(new UserRoleAssignment { UserId = user.Id, RoleId = role.Id });
            db.AuditLogs.Add(new AuditLog { UserId = user.Id, Action = "FirstUserAllRoles", EntityType = "User", EntityId = user.Id });
            await db.SaveChangesAsync();
        }
        if (invite != null)
        {
            // Every open invitation for this address is used up.
            foreach (var i in await db.Invitations.Where(i => i.Email == invite.Email && i.AcceptedAt == null).ToListAsync())
            { i.AcceptedAt = DateTime.UtcNow; i.AcceptedUserId = user.Id; }
            db.AuditLogs.Add(new AuditLog { UserId = user.Id, Action = "InvitationAccepted", EntityType = "User", EntityId = user.Id,
                Detail = $"invitation={invite.Id} invitedBy={invite.InvitedByUserId} approved={autoApprove}" });
            await db.SaveChangesAsync();
        }
        await tx.CommitAsync();
        if (!isFirst && !autoApprove)
        {
            var managers = await db.UserRoleAssignments.Where(a => a.Role.Title == SystemRoles.UserManager && a.User.IsActive && !a.User.IsDeleted)
                .Select(a => a.User.Email).Distinct().ToListAsync();
            notifier.Send(managers, "New member waiting for approval",
                $"{user.DisplayName} ({UserTypeNames.Of(user.UserType)}, {user.Email}) registered"
                + (invite != null ? $" (invited by {invite.InvitedBy.DisplayName})" : "")
                + " and is waiting for approval. Until then they only see public content.",
                "/members");
        }
        return Ok(new { token = tokens.Create(user), isFirst, pendingApproval = user.ApprovedAt == null, photoUrl = ticket?.Picture });
    }

    /// <summary>Email + password sign-in. Returns the token to send as 'Authorization: Bearer …'.</summary>
    [HttpPost("login")]
    public async Task<IActionResult> Login([FromBody] LoginRequest req)
    {
        if (!settings.Auth.AllowLocalLogin) return NotFound();
        var user = await users.FindByEmailAsync(req.Email);
        if (user == null || !user.IsActive || user.IsDeleted) return Unauthorized(new { error = "Invalid email or password." });
        var result = await signIn.CheckPasswordSignInAsync(user, req.Password, lockoutOnFailure: true);
        if (result.IsLockedOut) return Unauthorized(new { error = "Account temporarily locked. Try again later." });
        if (!result.Succeeded) return Unauthorized(new { error = "Invalid email or password." });
        return Ok(new { token = tokens.Create(user) });
    }

    /// <summary>The signed-in member: roles, scouts, approval and emulation status.</summary>
    [Authorize, HttpGet("me")]
    public async Task<IActionResult> MeInfo()
    {
        var u = await db.Users.AsNoTracking().Include(x => x.Rank).Include(x => x.Unit).FirstAsync(x => x.Id == Me.Id);
        var scouts = await db.UserRelationships.Where(r => r.Type == RelationshipType.Guardian && r.RelatedUserId == u.Id)
            .Select(r => new { r.User.Id, r.User.DisplayName }).ToListAsync();
        var logins = await users.GetLoginsAsync(u);
        return Ok(new
        {
            u.Id, u.Email, u.DisplayName, u.UserType, u.PhotoDocumentId, u.TimeZone, isApproved = u.ApprovedAt != null,
            rank = u.Rank?.Title, unit = u.Unit?.Name,
            roles = Me.Roles.OrderBy(r => r), scouts,
            logins = logins.Select(l => l.LoginProvider), hasPassword = await users.HasPasswordAsync(u),
            emulatedBy = Me.EmulatedBy == null ? null : new { Me.EmulatedBy.Id, Me.EmulatedBy.DisplayName }
        });
    }

    private string IssueCode(User user)
    {
        var code = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32))
            .Replace('+', '-').Replace('/', '_').TrimEnd('=');
        cache.Set("code:" + code, user.Id, TimeSpan.FromMinutes(2));
        return code;
    }

    private RegistrationTicket? Unprotect(string value)
    {
        try { return System.Text.Json.JsonSerializer.Deserialize<RegistrationTicket>(Tickets.Unprotect(value)); }
        catch { return null; }
    }

    public record RegistrationTicket(string Provider, string Key, string? Email, string? Name, string? Picture, int OrgId);

    /// <summary>A social login's key within a unit.</summary>
    private static string LoginKey(OrgInfo org, string key) => $"{org.Id}:{key}";

    /// <summary>A page of the unit's web app: /slug/... in multi-unit deployments.</summary>
    /// <summary>A page in the unit's web app at this host: no slug on its custom domain or subdomain, else /slug/....</summary>
    private string UnitPath(OrgInfo org, string path) => settings.MultiUnit && !orgs.AtRoot(org, Request.Host.Host) ? $"/{org.Slug}{path}" : path;
    public record CodeRequest(string Code);
    public record LoginRequest(string Email, string Password);
    public record RegisterRequest(
        string? Ticket, string? Email, string? Password, string? DisplayName, string? Phone, string? Address,
        UserType UserType, DateOnly? DateOfBirth, string? Gender, int? RankId, int? UnitId, string? TimeZone, string? Allergies = null,
        string? Invite = null, string? ScoutAccountId = null);
}
