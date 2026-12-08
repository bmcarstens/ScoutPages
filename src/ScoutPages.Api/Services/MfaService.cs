using System.Text.Encodings.Web;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Caching.Memory;
using ScoutPages.Core.Entities;

namespace ScoutPages.Api.Services;

/// <summary>
/// Two-step verification (MFA) for email-and-password sign-in: a code from an authenticator app (TOTP) or one emailed
/// to the member, plus one-time recovery codes. Social sign-ins don't use it (the provider does its own). Built on
/// ASP.NET Identity's token providers; the method is kept on the user (User.MfaMethod).
/// </summary>
public class MfaService(UserManager<User> users, IDataProtectionProvider dp, Notifier notifier, BrandingStore branding, IMemoryCache cache)
{
    public const string Authenticator = "authenticator";
    public const string Email = "email";
    public const int RecoveryCodeCount = 10;

    private ITimeLimitedDataProtector Tickets => dp.CreateProtector("mfa-ticket").ToTimeLimitedDataProtector();

    /// <summary>The password was right: a short-lived ticket for the code step (tied to the account's security stamp).</summary>
    public string Ticket(User u) => Tickets.Protect($"{u.Id}:{u.OrganizationId}:{u.SecurityStamp}", TimeSpan.FromMinutes(10));

    public async Task<User?> ReadTicketAsync(string? ticket)
    {
        try
        {
            var parts = Tickets.Unprotect(ticket ?? "").Split(':', 3);
            var user = await users.FindByIdAsync(parts[0]);
            return user != null && user.OrganizationId.ToString() == parts[1] && user.SecurityStamp == parts[2] && user.IsActive && !user.IsDeleted
                ? user : null;
        }
        catch { return null; }
    }

    /// <summary>Whether this password sign-in needs a code.</summary>
    public static bool Required(User u) => u.TwoFactorEnabled && u.MfaMethod is Authenticator or Email;

    /// <summary>Emails a 6-digit code (valid about 10 minutes). At most one every 30 seconds per member.</summary>
    public async Task<bool> SendEmailCodeAsync(User u, string why)
    {
        var key = $"mfa-email:{u.Id}";
        if (cache.TryGetValue(key, out _)) return false;
        cache.Set(key, true, TimeSpan.FromSeconds(30));
        var code = await users.GenerateTwoFactorTokenAsync(u, TokenOptions.DefaultEmailProvider);
        var site = branding.For(u.OrganizationId).SiteName;
        notifier.Send([u.Email], $"Your code: {code}",
            $"Your {site} code is {code}. Use it to {why}. It works for about 10 minutes.\n\n" +
            "If you didn't ask for it, someone may know your password: change it.", account: true, copyGuardians: false); // a sign-in code
        return true;
    }

    /// <summary>
    /// Checks a code from the member's method (authenticator app or email), or a recovery code (used up once used).
    /// Spaces and dashes are ignored.
    /// </summary>
    public async Task<bool> VerifyAsync(User u, string? code, bool recovery = false, string? method = null)
    {
        if (recovery)
        {
            // Stored as "ABCDE-12345": accept lower case and a missing dash.
            var rc = new string((code ?? "").Where(ch => !char.IsWhiteSpace(ch)).ToArray()).ToUpperInvariant();
            if (rc.Length == 10 && !rc.Contains('-')) rc = rc[..5] + "-" + rc[5..];
            return rc.Length > 0 && (await users.RedeemTwoFactorRecoveryCodeAsync(u, rc)).Succeeded;
        }
        var c = new string((code ?? "").Where(ch => !char.IsWhiteSpace(ch) && ch != '-').ToArray());
        if (c.Length == 0) return false;
        return (method ?? u.MfaMethod) switch
        {
            Authenticator => await users.VerifyTwoFactorTokenAsync(u, TokenOptions.DefaultAuthenticatorProvider, c),
            Email => await users.VerifyTwoFactorTokenAsync(u, TokenOptions.DefaultEmailProvider, c),
            _ => false,
        };
    }

    /// <summary>Turns it on with the method (the code was checked) and returns new recovery codes.</summary>
    public async Task<List<string>> EnableAsync(User u, string method)
    {
        u.MfaMethod = method;
        await users.SetTwoFactorEnabledAsync(u, true); // saves, and changes the security stamp (other sessions end)
        var codes = (await users.GenerateNewTwoFactorRecoveryCodesAsync(u, RecoveryCodeCount))?.ToList() ?? [];
        Notice(u, "Two-step verification is on",
            $"Two-step verification is now on for your account ({(method == Authenticator ? "authenticator app" : "email codes")}). " +
            "Signing in with your email and password will also ask for a code.");
        return codes;
    }

    /// <summary>Turns it off: the authenticator key and recovery codes are removed.</summary>
    public async Task DisableAsync(User u, string? byWhom = null)
    {
        u.MfaMethod = null;
        await users.SetTwoFactorEnabledAsync(u, false);
        await users.RemoveAuthenticationTokenAsync(u, "[AspNetUserStore]", "AuthenticatorKey");
        await users.RemoveAuthenticationTokenAsync(u, "[AspNetUserStore]", "RecoveryCodes");
        Notice(u, "Two-step verification is off",
            $"Two-step verification was turned off for your account{(byWhom != null ? $" by {byWhom}" : "")}. " +
            "If you didn't expect this, change your password and turn it back on from your profile.");
    }

    /// <summary>A new authenticator key (setup): the key to type in and the otpauth:// address for the QR code.</summary>
    public async Task<(string Key, string Uri)> NewAuthenticatorKeyAsync(User u)
    {
        await users.ResetAuthenticatorKeyAsync(u); // changes the security stamp
        var key = await users.GetAuthenticatorKeyAsync(u) ?? "";
        var issuer = branding.For(u.OrganizationId).SiteName;
        var uri = $"otpauth://totp/{UrlEncoder.Default.Encode(issuer)}:{UrlEncoder.Default.Encode(u.Email ?? u.DisplayName)}" +
                  $"?secret={key}&issuer={UrlEncoder.Default.Encode(issuer)}&digits=6";
        var grouped = string.Join(" ", Enumerable.Range(0, (key.Length + 3) / 4).Select(i => key.Substring(i * 4, Math.Min(4, key.Length - i * 4))));
        return (grouped.ToLowerInvariant(), uri);
    }

    /// <summary>a***@example.org</summary>
    public static string Mask(string? email)
    {
        var at = email?.IndexOf('@') ?? -1;
        return at < 1 ? email ?? "" : email![0] + new string('*', Math.Min(at - 1, 6)) + email[at..];
    }

    private void Notice(User u, string subject, string text) => notifier.Send([u.Email], subject, $"Hi {u.DisplayName}, {char.ToLower(text[0])}{text[1..]}", "/profile", account: true);
}
