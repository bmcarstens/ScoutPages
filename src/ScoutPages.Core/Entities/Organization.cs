using ScoutPages.Core.Enums;

namespace ScoutPages.Core.Entities;

/// <summary>
/// A unit (pack or troop) hosted on the site. Every other table belongs to one organization (OrganizationId), and
/// the database context only ever shows the current organization's rows (see AppDbContext). In a single-unit
/// deployment there is exactly one; in a multi-unit deployment the first one created is the System Admin unit.
/// </summary>
public class Organization
{
    public int Id { get; set; }
    /// <summary>Lowercase letters, digits and hyphens: the first part of the path (/troop-12/...) or the subdomain.</summary>
    public string Slug { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    /// <summary>Troop or pack: which ranks, dens/patrols and positions the unit uses (was the UNIT_TYPE setting).</summary>
    public OrgType UnitType { get; set; } = OrgType.Troop;
    /// <summary>
    /// Multi-unit deployments: the unit's own domain ("troop4.com"), stored without "www."; the www form works too.
    /// Null when the unit only uses its slug.
    /// </summary>
    public string? CustomDomain { get; set; }
    /// <summary>
    /// A custom domain the unit asked for but hasn't proved it controls yet (a DNS TXT record with CustomDomainToken, see
    /// DomainVerification). It reaches the unit only once verified, when it becomes CustomDomain.
    /// </summary>
    public string? PendingCustomDomain { get; set; }
    /// <summary>The value the pending domain's TXT record must hold (random, URL-safe).</summary>
    public string? CustomDomainToken { get; set; }
    /// <summary>Where the unit meets, shown on the units page and searched there.</summary>
    public string? City { get; set; }
    /// <summary>State or province, as entered ("IL", "Illinois").</summary>
    public string? State { get; set; }
    /// <summary>Left off the public list of units: reached only by its own address (slug, subdomain or custom domain).</summary>
    public bool Unlisted { get; set; }
    /// <summary>Multi-unit deployments: the unit whose System Managers look after every other unit.</summary>
    public bool IsSystemAdmin { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>A row that belongs to one organization. Set automatically when the row is added (see AppDbContext).</summary>
public interface IOrgScoped
{
    int OrganizationId { get; set; }
}
