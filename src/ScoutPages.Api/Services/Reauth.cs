using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;

namespace ScoutPages.Api.Services;

/// <summary>
/// Confirming who you are again before opening health forms. After the member signs in again (password, plus their
/// two-step code if it's on, or their linked Google, Microsoft, Apple or Facebook account), they get a short-lived ticket. The
/// web app sends it in the X-Reauth header with health form downloads; without a current one they're refused.
/// </summary>
public class Reauth(IDataProtectionProvider dp, CurrentUser cu, TenantContext tenant)
{
    public const string Header = "X-Reauth";
    /// <summary>How long one confirmation lasts, so a Health Officer can open several forms in a row.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    private ITimeLimitedDataProtector Tickets => dp.CreateProtector("reauth-ticket").ToTimeLimitedDataProtector();

    /// <summary>A ticket for the current member in this unit.</summary>
    public (string Ticket, DateTime ExpiresAt) Issue()
    {
        var expires = DateTime.UtcNow + Lifetime;
        return (Tickets.Protect($"{cu.Id}:{tenant.Require.Id}:{cu.User?.SecurityStamp}", expires), expires);
    }

    /// <summary>The request carries a current ticket for this member (not while emulating someone).</summary>
    public bool Confirmed(HttpRequest request)
    {
        if (cu.EmulatedBy != null || !cu.IsAuthenticated) return false;
        var value = request.Headers[Header].ToString();
        if (string.IsNullOrEmpty(value)) return false;
        try { return Tickets.Unprotect(value) == $"{cu.Id}:{tenant.Require.Id}:{cu.User?.SecurityStamp}"; }
        catch { return false; }
    }

    /// <summary>Null when the request may open a health form; otherwise the refusal to return.</summary>
    public IActionResult? Check(HttpRequest request)
    {
        if (cu.EmulatedBy != null)
            return new ObjectResult(new { error = "Health forms can't be opened while emulating someone." }) { StatusCode = StatusCodes.Status403Forbidden };
        if (Confirmed(request)) return null;
        return new ObjectResult(new { error = "Confirm your identity to open health forms.", reauthRequired = true }) { StatusCode = StatusCodes.Status403Forbidden };
    }
}
