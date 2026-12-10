using Microsoft.AspNetCore.DataProtection;

namespace ScoutPages.Api.Services;

/// <summary>
/// Multi-unit deployments: the claim on a new unit. Creating a unit is public, and a unit's first account gets every role,
/// so without this whoever registered first (anyone watching the public list of units) would own a unit someone else just
/// created. Creating it returns a register link carrying a signed claim for that unit (valid 7 days); only a registration
/// with it becomes the first account. Claims are tamper-proof (data protection), so they need no database.
/// </summary>
public static class UnitClaims
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(7);

    private static ITimeLimitedDataProtector Protector(IDataProtectionProvider dp) =>
        dp.CreateProtector("unit-claim").ToTimeLimitedDataProtector();

    public static string Issue(IDataProtectionProvider dp, int orgId) => Protector(dp).Protect(orgId.ToString(), Lifetime);

    /// <summary>The claim is for this unit and hasn't expired.</summary>
    public static bool Valid(IDataProtectionProvider dp, string? claim, int orgId)
    {
        if (string.IsNullOrWhiteSpace(claim)) return false;
        try { return Protector(dp).Unprotect(claim) == orgId.ToString(); }
        catch { return false; }
    }
}
