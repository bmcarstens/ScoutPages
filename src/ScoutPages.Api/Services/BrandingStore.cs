using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ScoutPages.Core.Entities;
using ScoutPages.Core.Enums;
using ScoutPages.Infrastructure.Data;

namespace ScoutPages.Api.Services;

/// <summary>Site title, colors and logo chosen by a System Manager. Stored in SiteSettings, so a site reset keeps them.</summary>
public record Branding(string SiteName, string? CustomSiteName, IReadOnlyDictionary<string, string> Colors, string? LogoVersion, string? LogoContentType,
    bool MessagingEnabled = true, bool EquipmentEnabled = true, UserType MessagingUserTypes = BrandingStore.AllMemberTypes,
    bool HealthUploadsEnabled = true, string MemberIdLabel = BrandingStore.DefaultMemberIdLabelText, string? CustomMemberIdLabel = null,
    ExternalLink? ExternalLink = null, string ExternalLinkSetting = "default", IReadOnlyList<ExternalLink>? MenuLinks = null)
{
    /// <summary>The user menu's Links section: the link to another site (see ExternalLink), then the unit's other links.</summary>
    public IReadOnlyList<ExternalLink> AllLinks => (ExternalLink == null ? [] : new[] { ExternalLink }).Concat(MenuLinks ?? []).ToList();

    /// <summary>Whether a member of this type can use Messaging (members without a type always can).</summary>
    public bool MessagingFor(UserType type) => MessagingEnabled && (type == UserType.None || (MessagingUserTypes & type) != 0);
}

/// <summary>A link to another site in the user menu (Scoutbook for packs and troops), opened in a new tab.</summary>
public record ExternalLink(string Label, string Url);

/// <summary>
/// Keeps each unit's branding in memory so emails and pages can use the site title without a query. Reloaded at
/// startup, after every change, and whenever the public branding endpoint is read.
/// </summary>
public class BrandingStore(IServiceScopeFactory scopes, IHttpContextAccessor http, OrgDirectory orgs)
{
    public const string SiteNameKey = "Branding.SiteName";
    public const string ColorsKey = "Branding.Colors";
    /// <summary>"false" turns the feature off; missing means on.</summary>
    public const string MessagingKey = "Features.Messaging";
    public const string EquipmentKey = "Features.Equipment";
    /// <summary>"false": the unit doesn't collect health form files (members still record the form type and date).</summary>
    public const string HealthUploadsKey = "Features.HealthUploads";
    /// <summary>What the unit calls a member's ID in its national organization's system (User.ScoutAccountId); missing = the default for its type.</summary>
    public const string MemberIdLabelKey = "Members.IdLabel";
    public const string DefaultMemberIdLabelText = "Member ID";

    /// <summary>The ID label a unit starts with: Scoutbook ID for packs and troops, Member ID otherwise.</summary>
    public static string DefaultMemberIdLabel(OrgType unitType) =>
        UnitTypes.Get(unitType).MemberIdLabel is { Length: > 0 } label ? label : DefaultMemberIdLabelText;

    /// <summary>
    /// The user menu's link to another site: missing = the default for the unit's type, "none" = no link, otherwise
    /// JSON { label, url }.
    /// </summary>
    public const string ExternalLinkKey = "Links.External";
    public const string NoExternalLink = "none";
    /// <summary>The unit's other links in the user menu's Links section (System Manager): JSON [{ label, url }].</summary>
    public const string MenuLinksKey = "Links.Menu";
    public const int MaxMenuLinks = 20;

    public static List<ExternalLink> ReadMenuLinks(string? stored)
    {
        if (string.IsNullOrWhiteSpace(stored)) return [];
        try
        {
            return (JsonSerializer.Deserialize<List<ExternalLink>>(stored, new JsonSerializerOptions(JsonSerializerDefaults.Web)) ?? [])
                .Where(l => l is { Label.Length: > 0, Url.Length: > 0 }).Take(MaxMenuLinks).ToList();
        }
        catch (JsonException) { return []; }
    }
    /// <summary>Packs and troops start with a link to Scoutbook (Scoutbook Plus); other units with none.</summary>
    public static ExternalLink? DefaultExternalLink(OrgType unitType) =>
        UnitTypes.Get(unitType).ExternalLink is { Label.Length: > 0, Url.Length: > 0 } l ? new ExternalLink(l.Label, l.Url) : null;

    /// <summary>The link a stored setting means (see ExternalLinkKey), and whether it's "default", "none" or "custom".</summary>
    public static (ExternalLink? Link, string Setting) ReadExternalLink(string? stored, OrgType unitType)
    {
        if (string.IsNullOrWhiteSpace(stored)) return (DefaultExternalLink(unitType), "default");
        if (stored == NoExternalLink) return (null, "none");
        try
        {
            var link = JsonSerializer.Deserialize<ExternalLink>(stored, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            return link is { Label.Length: > 0, Url.Length: > 0 } ? (link, "custom") : (DefaultExternalLink(unitType), "default");
        }
        catch (JsonException) { return (DefaultExternalLink(unitType), "default"); }
    }
    /// <summary>
    /// The member types that can use Messaging (UserType flags). Missing means the default for the unit's type: everyone
    /// in a troop; everyone but Scouts in a pack (Cub Scouts are young for chat).
    /// </summary>
    public const string MessagingTypesKey = "Features.MessagingUserTypes";
    public const UserType AllMemberTypes = UserType.Scout | UserType.UnitAdult | UserType.RegisteredLeader
                                           | UserType.ExternalRegisteredLeader | UserType.ExternalAdult;
    public static UserType DefaultMessagingTypes(OrgType unitType) =>
        UnitTypes.Get(unitType).YouthMessaging ? AllMemberTypes : AllMemberTypes & ~UserType.Scout;

    /** The System Admin unit's colors: burgundy. */
    public static readonly IReadOnlyDictionary<string, string> AdminColors = new Dictionary<string, string>
    {
        ["headerBackground"] = "#6d1a36", ["button"] = "#7b1e3c", ["background"] = "#f7f1f2", ["text"] = "#2a1a1f",
        ["mutedText"] = "#6e5d63", ["link"] = "#8c2343", ["border"] = "#e0d0d5",
    };

    /// <summary>
    /// A new unit's colors (the web app's "Default colors" matches): burgundy for the System Admin unit, blue and gold
    /// for a pack; null keeps the site's green.
    /// </summary>
    public static IReadOnlyDictionary<string, string>? DefaultColors(OrgType unitType, bool systemAdmin = false) =>
        systemAdmin || unitType == OrgType.Admin ? AdminColors : UnitTypes.Get(unitType).Colors is { Count: > 0 } c ? c : null;
    /// <summary>Path of the logo in the storage location (see SiteAssets).</summary>
    public const string LogoPathKey = "Branding.LogoPath";
    /// <summary>Earlier versions kept the logo itself here (base64); moved to storage at startup.</summary>
    public const string LegacyLogoKey = "Branding.Logo";
    public const string LogoTypeKey = "Branding.LogoType";
    public const string LogoVersionKey = "Branding.LogoVersion";

    /// <summary>Colors a System Manager can set. The web app maps each to a CSS variable.</summary>
    public static readonly string[] ColorKeys =
        ["headerBackground", "headerText", "background", "card", "text", "mutedText", "link", "button", "buttonText", "border"];

    private readonly System.Collections.Concurrent.ConcurrentDictionary<int, Branding> cache = new();

    private int? CurrentOrgId() => http.HttpContext?.RequestServices.GetService<TenantContext>()?.OrganizationId;

    /// <summary>The current unit's branding (the unit of this request).</summary>
    public Branding Current => For(CurrentOrgId());

    /// <summary>A unit's branding; its name until anything is customized.</summary>
    public Branding For(int? orgId) =>
        orgId is int id && cache.TryGetValue(id, out var b) ? b
            : new Branding(orgs.ById(orgId ?? 0)?.Name ?? "ScoutPages", null, new Dictionary<string, string>(), null, null,
                MemberIdLabel: orgs.ById(orgId ?? 0) is { } o ? DefaultMemberIdLabel(o.UnitType) : DefaultMemberIdLabelText,
                ExternalLink: orgs.ById(orgId ?? 0) is { } o2 ? DefaultExternalLink(o2.UnitType) : null);

    /// <summary>Reads a unit's branding again (the current unit when none is given).</summary>
    public async Task<Branding> ReloadAsync(int? orgId = null, CancellationToken ct = default)
    {
        if ((orgId ?? CurrentOrgId()) is not int id || orgs.ById(id) is not { } org) return For(null);
        using var scope = scopes.CreateScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(org);
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var keys = new[] { SiteNameKey, ColorsKey, LogoTypeKey, LogoVersionKey, MessagingKey, EquipmentKey, MessagingTypesKey, HealthUploadsKey, MemberIdLabelKey, ExternalLinkKey, MenuLinksKey };
        var rows = await db.SiteSettings.AsNoTracking().Where(s => keys.Contains(s.Key)).ToDictionaryAsync(s => s.Key, s => s.Value, ct);
        var custom = rows.GetValueOrDefault(SiteNameKey);
        Dictionary<string, string> colors;
        try { colors = JsonSerializer.Deserialize<Dictionary<string, string>>(rows.GetValueOrDefault(ColorsKey) ?? "{}") ?? new(); }
        catch (JsonException) { colors = new(); }
        var branding = new Branding(string.IsNullOrWhiteSpace(custom) ? org.Name : custom, custom, colors,
            rows.GetValueOrDefault(LogoVersionKey), rows.GetValueOrDefault(LogoTypeKey),
            MessagingEnabled: rows.GetValueOrDefault(MessagingKey) != "false",
            EquipmentEnabled: rows.GetValueOrDefault(EquipmentKey) != "false",
            MessagingUserTypes: int.TryParse(rows.GetValueOrDefault(MessagingTypesKey), out var types)
                ? (UserType)types & AllMemberTypes : DefaultMessagingTypes(org.UnitType),
            HealthUploadsEnabled: rows.GetValueOrDefault(HealthUploadsKey) != "false",
            MemberIdLabel: string.IsNullOrWhiteSpace(rows.GetValueOrDefault(MemberIdLabelKey)) ? DefaultMemberIdLabel(org.UnitType) : rows[MemberIdLabelKey],
            CustomMemberIdLabel: string.IsNullOrWhiteSpace(rows.GetValueOrDefault(MemberIdLabelKey)) ? null : rows[MemberIdLabelKey]);
        var (link, linkSetting) = ReadExternalLink(rows.GetValueOrDefault(ExternalLinkKey), org.UnitType);
        branding = branding with { ExternalLink = link, ExternalLinkSetting = linkSetting, MenuLinks = ReadMenuLinks(rows.GetValueOrDefault(MenuLinksKey)) };
        cache[id] = branding;
        return branding;
    }

    /// <summary>Sets (or with null, removes) a SiteSettings row. The caller saves.</summary>
    public static async Task SetAsync(AppDbContext db, string key, string? value)
    {
        var row = await db.SiteSettings.FirstOrDefaultAsync(s => s.Key == key);
        if (value == null) { if (row != null) db.SiteSettings.Remove(row); return; }
        if (row == null) db.SiteSettings.Add(new SiteSetting { Key = key, Value = value });
        else row.Value = value;
    }
}
