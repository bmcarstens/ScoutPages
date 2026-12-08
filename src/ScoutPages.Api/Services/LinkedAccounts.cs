using Microsoft.EntityFrameworkCore;
using ScoutPages.Infrastructure.Data;

namespace ScoutPages.Api.Services;

/// <summary>An account in another unit that belongs to the same person (same social sign-in).</summary>
public record LinkedAccount(OrgInfo Org, int UserId, string DisplayName);

/// <summary>
/// Finds a member's accounts in other units by their social sign-in (the user menu's "Switch unit"). Accounts are per
/// unit; the same Google, Microsoft, Apple or Facebook account signing in to several units links them.
/// </summary>
public class LinkedAccounts(AppDbContext db, OrgDirectory orgs)
{

    /// <summary>
    /// Accounts in other units that share one of this account's social identities (provider + the provider's own
    /// account key). Logins are stored as "unitId:key" (older ones as the bare key); the registration's
    /// SocialProviderId ("Provider:key") counts too.
    /// </summary>
    public async Task<List<LinkedAccount>> ForAsync(int userId)
    {
        var me = await db.Users.IgnoreQueryFilters().AsNoTracking().FirstAsync(u => u.Id == userId);
        string Bare(string key, int org) => key.StartsWith($"{org}:") ? key[(org.ToString().Length + 1)..] : key;
        var identities = (await db.UserLogins.AsNoTracking().Where(l => l.UserId == userId).ToListAsync())
            .Select(l => (Provider: l.LoginProvider, Key: Bare(l.ProviderKey, me.OrganizationId))).ToList();
        if (me.SocialProviderId?.Split(':', 2) is [var sp, var sk]) identities.Add((sp, sk));
        identities = identities.Distinct().ToList();
        if (identities.Count == 0) return [];

        var providers = identities.Select(i => i.Provider).Distinct().ToList();
        var keys = identities.Select(i => i.Key).Distinct().ToList();
        var socialIds = identities.Select(i => $"{i.Provider}:{i.Key}").ToList();
        // Candidates: logins of the same providers whose key ends with one of ours, and registrations with the same id.
        var logins = new List<(int UserId, string Provider, string ProviderKey)>();
        foreach (var key in keys)
            logins.AddRange((await db.UserLogins.AsNoTracking()
                .Where(l => l.UserId != userId && providers.Contains(l.LoginProvider) && (l.ProviderKey == key || l.ProviderKey.EndsWith(":" + key)))
                .Select(l => new { l.UserId, l.LoginProvider, l.ProviderKey }).ToListAsync())
                .Select(l => (l.UserId, l.LoginProvider, l.ProviderKey)));
        var byRegistration = await db.Users.IgnoreQueryFilters().AsNoTracking()
            .Where(u => u.Id != userId && u.SocialProviderId != null && socialIds.Contains(u.SocialProviderId)).Select(u => u.Id).ToListAsync();
        var ids = logins.Select(l => l.UserId).Concat(byRegistration).Distinct().ToList();
        var accounts = await db.Users.IgnoreQueryFilters().AsNoTracking()
            .Where(u => ids.Contains(u.Id) && u.OrganizationId != me.OrganizationId && u.IsActive && !u.IsDeleted)
            .Select(u => new { u.Id, u.OrganizationId, u.DisplayName }).ToListAsync();
        var mine = identities.ToHashSet();
        return accounts
            // The login's key must be exactly ours within its own unit ("unitId:key", or a bare key).
            .Where(a => byRegistration.Contains(a.Id) || logins.Any(l => l.UserId == a.Id && mine.Contains((l.Provider, Bare(l.ProviderKey, a.OrganizationId)))))
            .Select(a => orgs.ById(a.OrganizationId) is { } org ? new LinkedAccount(org, a.Id, a.DisplayName) : null)
            .OfType<LinkedAccount>()
            .GroupBy(a => a.Org.Id).Select(g => g.First())
            .ToList();
    }

}
