using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using ScoutPages.Core.Models;
using ScoutPages.Infrastructure.Data;

namespace ScoutPages.Api.Services;

/// <summary>
/// Email + password sign-in, per unit. A unit allows it only when its System Manager turns it on (Admin > Unit > Sign-in); it
/// starts off. The server's AUTH_ALLOW_LOCAL_LOGIN=false still turns it off everywhere. A site with no social provider
/// configured always allows it, since otherwise nobody could sign in.
/// </summary>
public class LocalLogin(AppSettings settings, AppDbContext db, IAuthenticationSchemeProvider schemes)
{
    /// <summary>SiteSettings key: "true" when the unit allows email + password sign-in.</summary>
    public const string Key = "Auth.LocalLogin";
    public static readonly string[] SocialProviders = ["Microsoft", "Google", "Apple", "Facebook"];

    /// <param name="Allowed">Whether email + password sign-in works in this unit now.</param>
    /// <param name="UnitSetting">The unit's own choice.</param>
    /// <param name="ServerAllows">AUTH_ALLOW_LOCAL_LOGIN (false turns it off in every unit).</param>
    /// <param name="NoSocial">No social provider is configured, so it stays on whatever the unit chooses.</param>
    public record State(bool Allowed, bool UnitSetting, bool ServerAllows, bool NoSocial);

    public async Task<State> StateAsync()
    {
        var unit = await db.SiteSettings.AsNoTracking().AnyAsync(s => s.Key == Key && s.Value == "true");
        var noSocial = !(await schemes.GetAllSchemesAsync()).Any(s => SocialProviders.Contains(s.Name));
        var server = settings.Auth.AllowLocalLogin;
        return new(server && (unit || noSocial), unit, server, noSocial);
    }

    public async Task<bool> AllowedAsync() => (await StateAsync()).Allowed;

    /// <summary>
    /// Upgrading: a unit that has no choice saved yet keeps working as before if members already sign in with a
    /// password (it's turned on); otherwise it's saved as off. New units have no row, so they start off.
    /// </summary>
    public static async Task EnsureUnitsAsync(IServiceProvider services, ILogger log)
    {
        foreach (var org in services.GetRequiredService<OrgDirectory>().All)
        {
            using var scope = services.CreateScope();
            scope.ServiceProvider.GetRequiredService<TenantContext>().Set(org);
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            if (await db.SiteSettings.AnyAsync(s => s.Key == Key)) continue;
            var hasPasswords = await db.Users.AnyAsync(u => u.PasswordHash != null && !u.IsTestAccount);
            await BrandingStore.SetAsync(db, Key, hasPasswords ? "true" : "false");
            await db.SaveChangesAsync();
            if (hasPasswords) log.LogInformation("{Unit}: email + password sign-in kept on (members already use passwords)", org.Slug);
        }
    }
}
