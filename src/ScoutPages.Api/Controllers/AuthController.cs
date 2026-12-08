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
    OrgDirectory orgs, Audit audit, MfaService mfa, LocalLogin localLogin, LinkedAccounts linked, WelcomeMessages welcome, Reauth reauth) : ApiControllerBase
{
    private ITimeLimitedDataProtector Tickets => dp.CreateProtector("registration-ticket").ToTimeLimitedDataProtector();
    /// <summary>Linking a social login to a signed-in account: "userId:orgId", valid for a few minutes.</summary>
    private ITimeLimitedDataProtector LinkTickets => dp.CreateProtector("link-ticket").ToTimeLimitedDataProtector();
    /// <summary>Confirming identity with a social login: "userId:orgId:returnPath", valid for a few minutes.</summary>
    private ITimeLimitedDataProtector ReauthStarts => dp.CreateProtector("reauth-start").ToTimeLimitedDataProtector();
    private static readonly string[] Social = LocalLogin.SocialProviders;

    /// <summary>Public: which sign-in methods are enabled, the site name, and whether nobody has registered yet.</summary>
    [HttpGet("providers")]
    public async Task<IActionResult> Providers()
    {
        var all = await schemes.GetAllSchemesAsync();
        return Ok(new
        {
            // Email + password: per unit (off unless its System Manager turns it on; see LocalLogin).
            local = await localLogin.AllowedAsync(),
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
    /// <param name="link">A ticket from POST /api/auth/link-ticket: add this login to that account instead of signing in.</param>
    [HttpGet("external/{provider}")]
    public async Task<IActionResult> External(string provider, [FromQuery] string? link = null, [FromQuery] string? reauth = null)
    {
        if (!Social.Contains(provider) || await schemes.GetSchemeAsync(provider) == null) return NotFound();
        if (Tenant.Org is not { } org) return Redirect("/");
        var props = new AuthenticationProperties { RedirectUri = Url.Action(nameof(ExternalCallback)) };
        props.Items["provider"] = provider;
        props.Items["org"] = org.Id.ToString();
        if (link != null)
        {
            if (ReadLinkTicket(link) is not { } who || who.OrgId != org.Id) return Redirect(UnitPath(org, "/profile?linkError=expired"));
            props.Items["link"] = who.UserId.ToString();
        }
        if (reauth != null)
        {
            string[] parts;
            try { parts = ReauthStarts.Unprotect(reauth).Split(':', 3); } catch { return Redirect(UnitPath(org, "/")); }
            if (parts.Length != 3 || parts[1] != org.Id.ToString()) return Redirect(UnitPath(org, "/"));
            props.Items["reauth"] = parts[0];
            props.Items["return"] = parts[2];
            // Ask the provider to sign in again rather than reuse its session where it supports that.
            props.Parameters["prompt"] = "login";
        }
        return Challenge(props, provider);
    }

    /// <summary>
    /// Signed in: a short-lived ticket to link a Google, Microsoft or Facebook login to your account. The web app then
    /// opens GET /api/auth/external/{provider}?link={ticket}. Not while emulating someone.
    /// </summary>
    [Authorize, HttpPost("link-ticket")]
    public IActionResult LinkTicket()
    {
        if (Me.EmulatedBy != null) return Forbidden("You can't link sign-in methods while emulating someone.");
        return Ok(new { ticket = LinkTickets.Protect($"{Me.Id}:{Tenant.Require.Id}", TimeSpan.FromMinutes(5)) });
    }

    private (int UserId, int OrgId)? ReadLinkTicket(string value)
    {
        try
        {
            var parts = LinkTickets.Unprotect(value).Split(':');
            return (int.Parse(parts[0]), int.Parse(parts[1]));
        }
        catch { return null; }
    }

    /// <summary>
    /// Signed in: removes a social login from your account. Refused when it's your only way to sign in (no password and
    /// no other login).
    /// </summary>
    [Authorize, HttpDelete("logins/{provider}")]
    public async Task<IActionResult> RemoveLogin(string provider)
    {
        if (Me.EmulatedBy != null) return Forbidden("You can't change sign-in methods while emulating someone.");
        var u = await users.FindByIdAsync(Me.Id.ToString());
        if (u == null) return NotFound();
        var logins = await users.GetLoginsAsync(u);
        var matching = logins.Where(l => string.Equals(l.LoginProvider, provider, StringComparison.OrdinalIgnoreCase)).ToList();
        if (matching.Count == 0) return NotFound(new { error = $"{provider} isn't linked to your account." });
        if (!await users.HasPasswordAsync(u) && logins.Count == matching.Count)
            return Problem400($"{provider} is your only way to sign in. Link another one first.");
        foreach (var l in matching) await users.RemoveLoginAsync(u, l.LoginProvider, l.ProviderKey);
        await audit.LogAsync("ExternalLoginRemoved", "User", u.Id, matching[0].LoginProvider);
        return NoContent();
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

        // Linking this login to a signed-in member's account (from their profile).
        string? linkId = null;
        result.Properties?.Items.TryGetValue("link", out linkId);
        if (linkId != null) return Redirect(UnitPath(org, "/profile?" + await LinkAsync(linkId, provider, LoginKey(org, key), user)));

        // Confirming identity before opening health forms: the login must be the member's own.
        string? reauthId = null, returnPath = null;
        result.Properties?.Items.TryGetValue("reauth", out reauthId);
        result.Properties?.Items.TryGetValue("return", out returnPath);
        if (reauthId != null)
        {
            var back = LocalPath(returnPath);
            var sep = back.Contains('?') ? '&' : '?';
            if (user == null || user.Id.ToString() != reauthId || !user.IsActive || user.IsDeleted)
                return Redirect(UnitPath(org, back + sep + "reauthError=1"));
            var code = Guid.NewGuid().ToString("N");
            cache.Set("reauth:" + code, user.Id, TimeSpan.FromMinutes(2));
            return Redirect(UnitPath(org, back + sep + "reauth=" + code));
        }

        if (user != null)
        {
            if (!user.IsActive || user.IsDeleted) return Redirect(UnitPath(org, "/login?error=inactive"));
            return Redirect(UnitPath(org, "/auth/callback?code=" + Uri.EscapeDataString(IssueCode(user))));
        }

        // New to this login: hand the SPA a short-lived signed ticket (in this unit).
        var email = p.FindFirstValue(ClaimTypes.Email);
        var ticket = new RegistrationTicket(provider, key, email, p.FindFirstValue(ClaimTypes.Name), p.FindFirstValue("picture"), org.Id);
        var protectedTicket = Tickets.Protect(System.Text.Json.JsonSerializer.Serialize(ticket), TimeSpan.FromMinutes(30));
        // The email already has an account here: sign in to it with its password to link this login (POST link-existing).
        if (!string.IsNullOrWhiteSpace(email) && await users.FindByEmailAsync(email) is { IsDeleted: false })
            return Redirect(UnitPath(org, "/login?link=" + Uri.EscapeDataString(protectedTicket)));
        // Otherwise: registration.
        return Redirect(UnitPath(org, "/register?ticket=" + Uri.EscapeDataString(protectedTicket)));
    }

    /// <summary>A path in this site to come back to: starts with one slash, else the home page.</summary>
    private static string LocalPath(string? path) =>
        !string.IsNullOrEmpty(path) && path.StartsWith('/') && !path.StartsWith("//") && !path.StartsWith("/\\") && path.Length <= 500 ? path : "/";

    // ───────────── Confirming identity (before opening health forms) ─────────────

    /// <summary>Signed in: how you can confirm who you are: your password (and two-step code), or a linked social login.</summary>
    [Authorize, HttpGet("reauth/options")]
    public async Task<IActionResult> ReauthOptions()
    {
        var u = await users.FindByIdAsync(Me.Id.ToString());
        if (u == null) return NotFound();
        var enabled = new List<string>();
        foreach (var p in Social) if (await schemes.GetSchemeAsync(p) != null) enabled.Add(p);
        var logins = (await users.GetLoginsAsync(u)).Select(l => l.LoginProvider).Distinct(StringComparer.OrdinalIgnoreCase);
        return Ok(new
        {
            password = await localLogin.AllowedAsync() && await users.HasPasswordAsync(u),
            mfaMethod = MfaService.Required(u) ? u.MfaMethod : null,
            providers = enabled.Where(p => logins.Contains(p, StringComparer.OrdinalIgnoreCase)),
            emulating = Me.EmulatedBy != null,
        });
    }

    public record ReauthRequest(string? Password, string? Code, bool Recovery = false);

    /// <summary>
    /// Signed in: confirms who you are with your password (and, with two-step verification on, the code: the first call
    /// answers { mfaRequired, method, sentTo }). Returns { ticket, expiresAt } for the X-Reauth header. Wrong passwords
    /// and codes count toward the account's lockout. Not while emulating.
    /// </summary>
    [Authorize, HttpPost("reauth")]
    public async Task<IActionResult> ConfirmIdentity([FromBody] ReauthRequest req)
    {
        if (Me.EmulatedBy != null) return Forbidden("Health forms can't be opened while emulating someone.");
        var u = await users.FindByIdAsync(Me.Id.ToString());
        if (u == null) return NotFound();
        if (!await localLogin.AllowedAsync() || !await users.HasPasswordAsync(u))
            return Problem400("Confirm with the Google, Microsoft or Facebook account you sign in with.");
        // Bad answers are 400s, not 401s: a 401 would sign the member out of the web app.
        var check = await signIn.CheckPasswordSignInAsync(u, req.Password ?? "", lockoutOnFailure: true);
        if (check.IsLockedOut) return Problem400("Account temporarily locked. Try again later.");
        if (!check.Succeeded)
        {
            await audit.LogAsync("IdentityConfirmFailed", "User", u.Id, "password");
            return Problem400("That password isn't right.");
        }
        if (MfaService.Required(u))
        {
            if (string.IsNullOrWhiteSpace(req.Code))
            {
                if (u.MfaMethod == MfaService.Email) await mfa.SendEmailCodeAsync(u, "confirm it's you");
                return Ok(new { mfaRequired = true, method = u.MfaMethod, sentTo = MfaService.Mask(u.Email) });
            }
            if (!await mfa.VerifyAsync(u, req.Code, req.Recovery))
            {
                await users.AccessFailedAsync(u);
                await audit.LogAsync("IdentityConfirmFailed", "User", u.Id, "two-step code");
                return Problem400(req.Recovery ? "That recovery code isn't right, or it was already used." : "That code isn't right.");
            }
            await users.ResetAccessFailedCountAsync(u);
        }
        return await Confirmed("password" + (MfaService.Required(u) ? " and two-step code" : ""));
    }

    /// <summary>Signed in, two-step by email: sends a new code for confirming identity (at most one every 30 seconds).</summary>
    [Authorize, HttpPost("reauth/email-code")]
    public async Task<IActionResult> ReauthEmailCode()
    {
        var u = await users.FindByIdAsync(Me.Id.ToString());
        if (u == null || u.MfaMethod != MfaService.Email) return Problem400("Use the code from your authenticator app.");
        if (!await mfa.SendEmailCodeAsync(u, "confirm it's you")) return Problem400("A code was just sent. Wait a moment before asking for another.");
        return Ok(new { sentTo = MfaService.Mask(u.Email) });
    }

    public record ReauthSocialRequest(string Provider, string? ReturnPath);

    /// <summary>
    /// Signed in: starts confirming identity with a linked social login. The web app opens the returned url; the provider
    /// comes back to ReturnPath (in this unit) with ?reauth={code} for POST reauth/exchange, or ?reauthError=1.
    /// </summary>
    [Authorize, HttpPost("reauth/social")]
    public async Task<IActionResult> ReauthSocial([FromBody] ReauthSocialRequest req)
    {
        if (Me.EmulatedBy != null) return Forbidden("Health forms can't be opened while emulating someone.");
        var provider = Social.FirstOrDefault(p => string.Equals(p, req.Provider, StringComparison.OrdinalIgnoreCase));
        if (provider == null || await schemes.GetSchemeAsync(provider) == null) return Problem400("That sign-in method isn't available.");
        var ticket = ReauthStarts.Protect($"{Me.Id}:{Tenant.Require.Id}:{LocalPath(req.ReturnPath)}", TimeSpan.FromMinutes(10));
        var org = Tenant.Require;
        var url = $"/api/auth/external/{provider}?reauth={Uri.EscapeDataString(ticket)}" + (settings.MultiUnit ? $"&org={Uri.EscapeDataString(org.Slug)}" : "");
        return Ok(new { url });
    }

    /// <summary>Signed in: swaps the one-time code from a social confirmation for { ticket, expiresAt }.</summary>
    [Authorize, HttpPost("reauth/exchange")]
    public async Task<IActionResult> ReauthExchange([FromBody] CodeRequest req)
    {
        if (!cache.TryGetValue("reauth:" + req.Code, out int userId) || userId != Me.Id || Me.EmulatedBy != null)
            return Problem400("That confirmation expired. Try again.");
        cache.Remove("reauth:" + req.Code);
        return await Confirmed("social sign-in");
    }

    private async Task<IActionResult> Confirmed(string how)
    {
        var (ticket, expiresAt) = reauth.Issue();
        await audit.LogAsync("IdentityConfirmed", "User", Me.Id, how);
        return Ok(new { ticket, expiresAt });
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
    public async Task<IActionResult> ReadTicket([FromQuery] string ticket)
    {
        var t = Unprotect(ticket);
        if (t == null || t.OrgId != Tenant.Org?.Id) return BadRequest(new { error = "Registration link expired. Please sign in again." });
        // Whether the email already has an account here (and a password to confirm it with), for linking instead.
        var existing = string.IsNullOrWhiteSpace(t.Email) ? null : await users.FindByEmailAsync(t.Email);
        var exists = existing is { IsDeleted: false };
        return Ok(new
        {
            t.Provider, t.Email, t.Name, accountExists = exists,
            accountHasPassword = exists && await localLogin.AllowedAsync() && await users.HasPasswordAsync(existing!),
        });
    }

    public record ForgotPasswordRequest(string Email);

    /// <summary>
    /// Public: emails a link to reset the password of the account with this email in this unit (valid 2 hours). The
    /// answer is the same whether or not there's such an account, so it can't be used to find out who's a member. At
    /// most one email every 2 minutes per address.
    /// </summary>
    [HttpPost("forgot-password")]
    public async Task<IActionResult> ForgotPassword([FromBody] ForgotPasswordRequest req)
    {
        if (!await localLogin.AllowedAsync()) return NotFound();
        var email = req.Email?.Trim() ?? "";
        var sent = Ok(new { message = "If there's an account for that email here, we've sent a link to reset its password. It works for 2 hours." });
        if (email.Length is 0 or > 256 || !email.Contains('@')) return Problem400("Enter your email address.");
        var org = Tenant.Require;
        var throttle = $"pwreset:{org.Id}:{email.ToUpperInvariant()}";
        if (cache.TryGetValue(throttle, out _)) return sent;
        cache.Set(throttle, true, TimeSpan.FromMinutes(2));
        var user = await users.FindByEmailAsync(email);
        if (user == null || !user.IsActive || user.IsDeleted) return sent;
        var token = await users.GeneratePasswordResetTokenAsync(user);
        notifier.Send([user.Email], "Reset your password",
            $"Hi {user.DisplayName}, someone (hopefully you) asked to reset your password for {branding.For(org.Id).SiteName}. " +
            "Open the link below to choose a new one. It works for 2 hours. If you didn't ask, ignore this email: your password stays the same.",
            $"/reset-password?email={Uri.EscapeDataString(user.Email!)}&token={Uri.EscapeDataString(token)}");
        await audit.LogAsync("PasswordResetRequested", "User", user.Id);
        return sent;
    }

    public record ResetPasswordRequest(string Email, string Token, string Password);

    /// <summary>
    /// Public: sets a new password with the link from the reset email. Clears a lockout, and signs the account out
    /// everywhere else (its security stamp changes).
    /// </summary>
    [HttpPost("reset-password")]
    public async Task<IActionResult> ResetPassword([FromBody] ResetPasswordRequest req)
    {
        if (!await localLogin.AllowedAsync()) return NotFound();
        const string expired = "This reset link has expired or was already used. Ask for a new one.";
        var user = string.IsNullOrWhiteSpace(req.Email) ? null : await users.FindByEmailAsync(req.Email.Trim());
        if (user == null || !user.IsActive || user.IsDeleted || string.IsNullOrWhiteSpace(req.Token)) return Problem400(expired);
        var result = await users.ResetPasswordAsync(user, req.Token, req.Password ?? "");
        if (!result.Succeeded)
            return result.Errors.Any(e => e.Code == "InvalidToken") ? Problem400(expired) : Problem400(result.Errors.Select(e => e.Description).ToArray());
        await users.SetLockoutEndDateAsync(user, null);
        await users.ResetAccessFailedCountAsync(user);
        await audit.LogAsync("PasswordReset", "User", user.Id);
        return NoContent();
    }

    public record LinkExistingRequest(string Ticket, string Password);

    /// <summary>
    /// A social sign-in whose email already has an account here: confirms it's yours with the account's password, links
    /// the social login to it and signs you in. Wrong passwords count toward the account's lockout.
    /// </summary>
    [HttpPost("link-existing")]
    public async Task<IActionResult> LinkExisting([FromBody] LinkExistingRequest req)
    {
        var t = Unprotect(req.Ticket ?? "");
        if (t == null || t.OrgId != Tenant.Org?.Id) return Problem400("The sign-in expired. Please continue with the provider again.");
        var user = string.IsNullOrWhiteSpace(t.Email) ? null : await users.FindByEmailAsync(t.Email);
        if (user == null || user.IsDeleted) return Problem400("There's no account with that email here. Create one instead.");
        if (!user.IsActive) return Unauthorized(new { error = "Your account is inactive. Contact a User Manager." });
        if (!await localLogin.AllowedAsync() || !await users.HasPasswordAsync(user))
            return Problem400($"This account has no password. Sign in the way you did before, then link {t.Provider} on your profile (Sign-in methods).");
        var check = await signIn.CheckPasswordSignInAsync(user, req.Password ?? "", lockoutOnFailure: true);
        if (check.IsLockedOut) return Unauthorized(new { error = "Account temporarily locked. Try again later." });
        if (!check.Succeeded) return Unauthorized(new { error = "That password isn't right." });
        var org = Tenant.Require;
        var loginKey = LoginKey(org, t.Key);
        if ((await users.GetLoginsAsync(user)).Any(l => l.LoginProvider == t.Provider && l.ProviderKey != loginKey))
            return Problem400($"A different {t.Provider} account is already linked. Sign in, then unlink it on your profile first.");
        if (await users.FindByLoginAsync(t.Provider, loginKey) == null)
        {
            var added = await users.AddLoginAsync(user, new UserLoginInfo(t.Provider, loginKey, t.Provider));
            if (!added.Succeeded) return Problem400($"{t.Provider} couldn't be linked.");
            await audit.LogAsync("ExternalLoginLinked", "User", user.Id, $"{t.Provider} (confirmed with password)");
        }
        // Confirmed with the password, so two-step verification applies as for a password sign-in.
        return await SignedInOrCodeAsync(user);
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
        else if (!await localLogin.AllowedAsync()) return Problem400("This unit uses social sign-in: register with Google, Microsoft or Facebook.");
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
        // The unit's welcome email for this member type, if it has one (Admin > Email > Welcome emails).
        await welcome.SendAsync(user);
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
        if (!await localLogin.AllowedAsync()) return NotFound();
        var user = await users.FindByEmailAsync(req.Email);
        if (user == null || !user.IsActive || user.IsDeleted) return Unauthorized(new { error = "Invalid email or password." });
        var result = await signIn.CheckPasswordSignInAsync(user, req.Password, lockoutOnFailure: true);
        if (result.IsLockedOut) return Unauthorized(new { error = "Account temporarily locked. Try again later." });
        if (!result.Succeeded) return Unauthorized(new { error = "Invalid email or password." });
        return await SignedInOrCodeAsync(user);
    }

    /// <summary>
    /// After a right password: the token, or (two-step verification on) the code step: { mfaRequired, mfaToken, method,
    /// sentTo }. Email-code members are sent their code now. Social sign-ins don't come here.
    /// </summary>
    private async Task<IActionResult> SignedInOrCodeAsync(User user)
    {
        if (!MfaService.Required(user)) return Ok(new { token = tokens.Create(user) });
        if (user.MfaMethod == MfaService.Email) await mfa.SendEmailCodeAsync(user, "sign in");
        return Ok(new { mfaRequired = true, mfaToken = mfa.Ticket(user), method = user.MfaMethod, sentTo = MfaService.Mask(user.Email) });
    }

    public record MfaSignInRequest(string? MfaToken, string? Code, bool Recovery = false);

    /// <summary>
    /// The code step of a password sign-in: the code from the authenticator app or email, or a recovery code (used up).
    /// Wrong codes count toward the account's lockout, like wrong passwords.
    /// </summary>
    [HttpPost("login/mfa")]
    public async Task<IActionResult> LoginMfa([FromBody] MfaSignInRequest req)
    {
        var user = await mfa.ReadTicketAsync(req.MfaToken);
        if (user == null) return Unauthorized(new { error = "The sign-in expired. Enter your email and password again.", expired = true });
        if (await users.IsLockedOutAsync(user)) return Unauthorized(new { error = "Account temporarily locked. Try again later." });
        if (!await mfa.VerifyAsync(user, req.Code, req.Recovery))
        {
            await users.AccessFailedAsync(user);
            return Unauthorized(new { error = req.Recovery ? "That recovery code isn't right, or it was already used." : "That code isn't right." });
        }
        await users.ResetAccessFailedCountAsync(user);
        if (req.Recovery)
            await audit.LogAsync("MfaRecoveryCodeUsed", "User", user.Id, $"{await users.CountRecoveryCodesAsync(user)} left");
        return Ok(new { token = tokens.Create(user) });
    }

    public record MfaTicketRequest(string? MfaToken);

    /// <summary>The code step, email-code members: sends a new code (at most one every 30 seconds).</summary>
    [HttpPost("login/mfa/email")]
    public async Task<IActionResult> LoginMfaEmail([FromBody] MfaTicketRequest req)
    {
        var user = await mfa.ReadTicketAsync(req.MfaToken);
        if (user == null) return Unauthorized(new { error = "The sign-in expired. Enter your email and password again.", expired = true });
        if (user.MfaMethod != MfaService.Email) return Problem400("Use the code from your authenticator app.");
        if (!await mfa.SendEmailCodeAsync(user, "sign in")) return Problem400("A code was just sent. Wait a moment before asking for another.");
        return Ok(new { sentTo = MfaService.Mask(user.Email) });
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
            positionIconUrl = u.PhotoDocumentId == null ? await ImageSniffer.PositionPictureAsync(db, u.Id) : null,
            rank = u.Rank?.Title, unit = u.Unit?.Name,
            roles = Me.Roles.OrderBy(r => r), scouts,
            logins = logins.Select(l => l.LoginProvider), hasPassword = await users.HasPasswordAsync(u),
            emulatedBy = Me.EmulatedBy == null ? null : new { Me.EmulatedBy.Id, Me.EmulatedBy.DisplayName }
        });
    }

    // ───────────── Your other units ─────────────

    /// <summary>
    /// The other units where you have an account signed in with the same social login (the same Google, Microsoft or
    /// Facebook account), for switching between them from the user menu. Active accounts only.
    /// </summary>
    [Authorize, HttpGet("my-units")]
    public async Task<IActionResult> MyUnits()
    {
        var current = Tenant.Require;
        var others = Me.EmulatedBy != null ? [] : await linked.ForAsync(Me.Id);
        // Each unit's icon for the menu: its logo, else (logoUrl null) the default logo in its header colors.
        object Look(OrgInfo o)
        {
            var b = branding.For(o.Id);
            return new
            {
                logoUrl = b.LogoVersion == null ? null : $"/api/branding/logo?v={b.LogoVersion}&org={o.Slug}",
                headerBackground = b.Colors.GetValueOrDefault("headerBackground"),
                headerText = b.Colors.GetValueOrDefault("headerText"),
            };
        }
        return Ok(new
        {
            current = new { current.Id, current.Slug, current.Name, current.UnitType, current.CustomDomain, look = Look(current) },
            others = others.Select(o => new { o.Org.Id, o.Org.Slug, o.Org.Name, o.Org.UnitType, o.Org.CustomDomain, o.DisplayName, look = Look(o.Org) })
                .OrderBy(o => o.Name),
        });
    }

    /// <summary>
    /// Switches to your account in another unit (one listed by my-units): a one-time code for it, which that unit's
    /// /auth/callback exchanges for a token. Not while emulating someone.
    /// </summary>
    [Authorize, HttpPost("switch/{orgId:int}")]
    public async Task<IActionResult> SwitchUnit(int orgId)
    {
        if (Me.EmulatedBy != null) return Forbidden("Stop emulating before switching units.");
        var target = (await linked.ForAsync(Me.Id)).FirstOrDefault(o => o.Org.Id == orgId);
        if (target == null) return NotFound(new { error = "You don't have an account in that unit with the same sign-in." });
        var user = await db.Users.IgnoreQueryFilters().FirstAsync(u => u.Id == target.UserId);
        await audit.LogAsync("UnitSwitched", "User", Me.Id, $"to {target.Org.Slug} (user {target.UserId})");
        return Ok(new { code = IssueCode(user), unit = new { target.Org.Slug, target.Org.CustomDomain } });
    }

    /// <summary>Adds the social login to the member's account; the result is the profile page's query ("linked=…" or "linkError=…").</summary>
    private async Task<string> LinkAsync(string linkId, string provider, string loginKey, User? existing)
    {
        var account = await users.FindByIdAsync(linkId);
        if (account == null || !account.IsActive || account.IsDeleted) return "linkError=account";
        if (existing != null) return existing.Id == account.Id ? $"linked={provider}" : "linkError=taken";
        if ((await users.GetLoginsAsync(account)).Any(l => l.LoginProvider == provider)) return "linkError=already";
        var added = await users.AddLoginAsync(account, new UserLoginInfo(provider, loginKey, provider));
        if (!added.Succeeded) return "linkError=failed";
        await audit.LogAsync("ExternalLoginLinked", "User", account.Id, provider);
        return $"linked={provider}";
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

    /// <summary>A page in the unit's web app at this host: no slug on its custom domain or subdomain, else /slug/....</summary>
    private string UnitPath(OrgInfo org, string path) => settings.MultiUnit && !orgs.AtRoot(org, Request.Host.Host) ? $"/{org.Slug}{path}" : path;
    public record CodeRequest(string Code);
    public record LoginRequest(string Email, string Password);
    public record RegisterRequest(
        string? Ticket, string? Email, string? Password, string? DisplayName, string? Phone, string? Address,
        UserType UserType, DateOnly? DateOfBirth, string? Gender, int? RankId, int? UnitId, string? TimeZone, string? Allergies = null,
        string? Invite = null, string? ScoutAccountId = null);
}
