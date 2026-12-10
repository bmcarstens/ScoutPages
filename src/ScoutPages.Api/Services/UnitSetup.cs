using Microsoft.EntityFrameworkCore;
using ScoutPages.Core.Entities;
using ScoutPages.Core.Enums;
using ScoutPages.Core.Models;
using ScoutPages.Infrastructure.Data;

namespace ScoutPages.Api.Services;

/// <summary>
/// Creates units and gets each one ready: lookup data (roles, ranks, positions, swim levels, built-in event positions),
/// a new unit's official ranks, positions and awards with emblems, images moved to storage, default lists and branding.
/// </summary>
public class UnitSetup(IServiceScopeFactory scopes, OrgDirectory orgs, BrandingStore branding, AppSettings settings, ILogger<UnitSetup> log)
{
    /// <summary>
    /// Startup. Units carried over from before multi-unit support get their name and type from SITE_NAME and
    /// UNIT_TYPE; a single-unit deployment with no unit yet gets one. Then every unit is prepared.
    /// </summary>
    public async Task EnsureAsync(CancellationToken ct = default)
    {
        var created = new HashSet<int>();
        using (var scope = scopes.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            foreach (var o in await db.Organizations.ToListAsync(ct))
            {
                if (string.IsNullOrWhiteSpace(o.Name)) o.Name = settings.SiteName;
                if (o.UnitType == 0) o.UnitType = ConfiguredType;
                // The System Admin unit is always type Custom (it was type Admin before; earlier ones are switched).
                if (o.IsSystemAdmin) o.UnitType = OrgType.Custom;
            }
            await db.SaveChangesAsync(ct);
            if (!settings.MultiUnit && !await db.Organizations.AnyAsync(ct))
            {
                var org = new Organization { Name = settings.SiteName, Slug = OrgDirectory.Slugify(settings.SiteName), UnitType = ConfiguredType };
                db.Organizations.Add(org);
                await db.SaveChangesAsync(ct);
                created.Add(org.Id);
                log.LogInformation("Created the unit {Name} ({Slug})", org.Name, org.Slug);
            }
        }
        await orgs.ReloadAsync(ct);
        foreach (var org in orgs.All) await PrepareAsync(org, created.Contains(org.Id), ct);
        if (settings.MultiUnit && orgs.SystemAdmin == null && orgs.All.Count > 0)
            log.LogWarning("Multi-unit deployment without a System Admin unit: the next unit created on the units page becomes it.");
    }

    /// <summary>UNIT_TYPE: the key of a unit type ("troop", "pack", "district", or one in config/unit-types); troop when unknown.</summary>
    private OrgType ConfiguredType => UnitTypes.ByKey(settings.UnitType) is { } t && t.Type != OrgType.Admin ? t.Type : settings.OrgType;

    /// <summary>
    /// Multi-unit deployments: a new unit from the public units page. The first one becomes the System Admin unit.
    /// Its first account gets every role, as on a new site.
    /// </summary>
    private readonly SemaphoreSlim creating = new(1, 1);

    public async Task<OrgInfo> CreateAsync(string name, string slug, OrgType unitType, string? city = null, string? state = null, CancellationToken ct = default)
    {
        Organization org;
        // One at a time: two units created at the same moment must not both become the System Admin unit.
        await creating.WaitAsync(ct);
        try
        {
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var systemAdmin = !await db.Organizations.AnyAsync(o => o.IsSystemAdmin, ct);
            org = new Organization
            {
                Name = name.Trim(), Slug = slug, IsSystemAdmin = systemAdmin, City = city, State = state,
                // The System Admin unit is always type Custom, whatever was asked.
                UnitType = systemAdmin ? OrgType.Custom : unitType,
            };
            db.Organizations.Add(org);
            await db.SaveChangesAsync(ct);
            await orgs.ReloadAsync(ct);
        }
        finally { creating.Release(); }
        var info = orgs.ById(org.Id)!;
        await PrepareAsync(info, isNew: true, ct);
        using (var scope = scopes.CreateScope())
        {
            scope.ServiceProvider.GetRequiredService<TenantContext>().Set(info);
            await scope.ServiceProvider.GetRequiredService<Audit>().LogAsync("UnitCreated", "Organization", org.Id,
                $"{org.Name} ({org.Slug}, {UnitTypes.Get(org.UnitType).Key}{(org.IsSystemAdmin ? ", System Admin" : "")})");
        }
        return info;
    }

    /// <summary>One unit's lookup data, catalog (new units), images, default lists and branding. Safe to repeat.</summary>
    public async Task PrepareAsync(OrgInfo org, bool isNew, CancellationToken ct = default)
    {
        using var scope = scopes.CreateScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(org);
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        // New units, the Admin unit and custom units get only their own type's lookups (the Admin unit: no ranks,
        // positions or awards; a custom unit: just "No Rank", then its own).
        // Units from before (troops and packs) keep getting both programs' legacy lookups, as earlier versions did.
        await Seeder.SeedAsync(db, isNew || org.UnitType is not (OrgType.Troop or OrgType.Pack) ? org.UnitType : null, ct);
        await Seeder.EnsureNoRankAsync(db, org.UnitType, ct);
        var catalog = scope.ServiceProvider.GetRequiredService<UnitCatalog>();
        if (isNew) await catalog.SetUpAsync(org.UnitType);
        // Event Master and Health Officer go by the unit type's names; a new unit gets its type's other event positions.
        await catalog.NameFixedEventPositionsAsync(UnitTypes.Get(org.UnitType));
        if (isNew && !org.IsSystemAdmin) await catalog.AddEventPositionsAsync(UnitTypes.Get(org.UnitType));
        // Health forms recorded as A/B or A/B/C before the types were configurable, and each unit's first set of types.
        await catalog.MigrateHealthFormsAsync(org.UnitType);
        // Positions from before they had an order get the official one.
        await catalog.EnsurePositionOrderAsync(org.UnitType);
        // A new unit starts in its type's colors (a pack in Cub Scout blue and gold), the System Admin unit in burgundy
        // (Admin > Appearance changes it).
        if (isNew && BrandingStore.DefaultColors(org.UnitType, org.IsSystemAdmin) is { } colors && !await db.SiteSettings.AnyAsync(s => s.Key == BrandingStore.ColorsKey, ct))
        {
            await BrandingStore.SetAsync(db, BrandingStore.ColorsKey, System.Text.Json.JsonSerializer.Serialize(colors));
            await db.SaveChangesAsync(ct);
        }
        var assets = scope.ServiceProvider.GetRequiredService<SiteAssets>();
        // ...and its type's logo, if it has one (a district's).
        if (isNew && !org.IsSystemAdmin && UnitTypes.Get(org.UnitType).Logo is { } logo)
            await assets.SetSeedLogoAsync(db, logo, ct);
        await assets.MoveLegacyAsync(db, ct);
        await assets.MoveIntoUnitFolderAsync(db, ct);
        await assets.CleanExistingIconsAsync(db, ct);
        // The unit type's lists (T-shirt sizes, merit badges…), not for the System Admin unit.
        if (!org.IsSystemAdmin && org.UnitType != OrgType.Admin)
            await scope.ServiceProvider.GetRequiredService<ListImport>().SeedDefaultsAsync(UnitTypes.Get(org.UnitType), log, ct);
        await branding.ReloadAsync(org.Id, ct);
    }
}
