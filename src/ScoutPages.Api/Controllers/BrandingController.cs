using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ScoutPages.Api.Services;
using ScoutPages.Core.Enums;
using ScoutPages.Core.Models;
using ScoutPages.Infrastructure.Data;

namespace ScoutPages.Api.Controllers;

/// <summary>Site title, colors and logo. Anyone can read them (the sign-in page is branded); only a System Manager changes them.</summary>
[Route("api/branding")]
public partial class BrandingController(AppDbContext db, BrandingStore store, AppSettings settings, Audit audit, SiteAssets assets) : ApiControllerBase
{
    public const int MaxLogoBytes = 1024 * 1024;

    [GeneratedRegex("^#[0-9a-fA-F]{6}$")]
    private static partial Regex HexColor();

    /// <summary>Public: site title, colors and logo URL.</summary>
    [HttpGet]
    public async Task<IActionResult> Get()
    {
        var b = await store.ReloadAsync();
        return Ok(new
        {
            b.SiteName, b.CustomSiteName, defaultSiteName = Tenant.Require.Name, b.Colors,
            features = new { messaging = b.MessagingEnabled, equipment = b.EquipmentEnabled, messagingUserTypes = (int)b.MessagingUserTypes,
                healthUploads = b.HealthUploadsEnabled },
            // What the unit calls a member's ID (Scoutbook ID by default for packs and troops).
            b.MemberIdLabel, b.CustomMemberIdLabel, defaultMemberIdLabel = BrandingStore.DefaultMemberIdLabel(Tenant.Require.UnitType),
            // The user menu's link to another site (Scoutbook for packs and troops), and how it's set.
            externalLink = b.ExternalLink, externalLinkSetting = b.ExternalLinkSetting,
            defaultExternalLink = BrandingStore.DefaultExternalLink(Tenant.Require.UnitType),
            // The unit's other links (Admin > Unit), and everything in the user menu's Links section.
            menuLinks = b.MenuLinks ?? [], links = b.AllLinks,
            logoUrl = b.LogoVersion == null ? null : $"/api/branding/logo?v={b.LogoVersion}&org={Tenant.Require.Slug}",
        });
    }

    /// <summary>The logo. The URL carries a version, so browsers can cache it forever.</summary>
    [HttpGet("logo")]
    public async Task<IActionResult> Logo()
    {
        var path = await db.SiteSettings.FirstOrDefaultAsync(s => s.Key == BrandingStore.LogoPathKey);
        var type = await db.SiteSettings.FirstOrDefaultAsync(s => s.Key == BrandingStore.LogoTypeKey);
        if (path == null || type == null) return NotFound();
        Response.Headers.CacheControl = "public, max-age=31536000, immutable";
        Response.Headers.XContentTypeOptions = "nosniff";
        // An SVG opened on its own must not run script on this origin.
        Response.Headers.ContentSecurityPolicy = "default-src 'none'; style-src 'unsafe-inline'; sandbox";
        return File(await assets.OpenAsync(path.Value), type.Value);
    }

    /// <summary>
    /// Features to turn on or off. MessagingUserTypes: member types (UserType flags) that can use Messaging; null leaves it
    /// as is. HealthUploads: whether members upload health form files; null leaves it as is.
    /// </summary>
    public record FeaturesRequest(bool Messaging, bool Equipment, int? MessagingUserTypes = null, bool? HealthUploads = null);
    public record BrandingRequest(string? SiteName, Dictionary<string, string>? Colors, FeaturesRequest? Features = null);

    /// <summary>
    /// System Manager: sets the site title, colors (blank title = SITE_NAME), turns Messaging/Equipment on or off and
    /// chooses which member types can use Messaging.
    /// </summary>
    [Authorize, HttpPut]
    public async Task<IActionResult> Save([FromBody] BrandingRequest req)
    {
        if (!IsSm) return Forbidden();
        var name = req.SiteName?.Trim();
        if (name?.Length > 100) return Problem400("The site title can be at most 100 characters.");
        var colors = new Dictionary<string, string>();
        foreach (var (key, value) in req.Colors ?? new())
        {
            if (string.IsNullOrWhiteSpace(value)) continue;
            if (!BrandingStore.ColorKeys.Contains(key)) return Problem400($"Unknown color \"{key}\".");
            if (!HexColor().IsMatch(value.Trim())) return Problem400($"\"{value}\" isn't a color like #2f5d3a.");
            colors[key] = value.Trim().ToLowerInvariant();
        }
        await BrandingStore.SetAsync(db, BrandingStore.SiteNameKey, string.IsNullOrEmpty(name) ? null : name);
        await BrandingStore.SetAsync(db, BrandingStore.ColorsKey, colors.Count == 0 ? null : JsonSerializer.Serialize(colors));
        if (req.Features is { } f) await SetFeaturesAsync(f);
        await db.SaveChangesAsync();
        await audit.LogAsync("BrandingChanged", detail: $"title={(string.IsNullOrEmpty(name) ? "(default)" : name)} colors={colors.Count}"
            + (req.Features is { } ff ? $" messaging={ff.Messaging} equipment={ff.Equipment}"
               + (ff.MessagingUserTypes is int mt ? $" messagingUserTypes={(UserType)mt & BrandingStore.AllMemberTypes}" : "")
               + (ff.HealthUploads is bool h ? $" healthUploads={h}" : "") : ""));
        await store.ReloadAsync();
        return NoContent();
    }

    /// <summary>
    /// System Manager: turns Messaging, Equipment and health form uploads on or off and chooses which member types can use
    /// Messaging, without changing the title, colors or logo.
    /// </summary>
    [Authorize, HttpPut("features")]
    public async Task<IActionResult> SaveFeatures([FromBody] FeaturesRequest f)
    {
        if (!IsSm) return Forbidden();
        await SetFeaturesAsync(f);
        await db.SaveChangesAsync();
        await audit.LogAsync("FeaturesChanged", detail: $"messaging={f.Messaging} equipment={f.Equipment}"
            + (f.MessagingUserTypes is int mt ? $" messagingUserTypes={(UserType)mt & BrandingStore.AllMemberTypes}" : "")
            + (f.HealthUploads is bool h ? $" healthUploads={h}" : ""));
        await store.ReloadAsync();
        return NoContent();
    }

    /// <param name="Mode">"default" (Scoutbook for packs and troops, none otherwise), "none", or "custom" with Label and Url.</param>
    public record ExternalLinkRequest(string? Mode, string? Label, string? Url);

    /// <summary>System Manager: the link to another site in the user menu (opens in a new tab).</summary>
    [Authorize, HttpPut("external-link")]
    public async Task<IActionResult> SetExternalLink([FromBody] ExternalLinkRequest req)
    {
        if (!IsSm) return Forbidden();
        string? stored;
        switch (req.Mode)
        {
            case "default": stored = null; break;
            case "none": stored = BrandingStore.NoExternalLink; break;
            case "custom":
                var label = req.Label?.Trim() ?? "";
                var url = req.Url?.Trim() ?? "";
                if (label.Length == 0 || label.Length > 40) return Problem400("Give the link a name of up to 40 characters.");
                if (url.Length > 500 || !Uri.TryCreate(url, UriKind.Absolute, out var u) || (u.Scheme != Uri.UriSchemeHttps && u.Scheme != Uri.UriSchemeHttp))
                    return Problem400("Enter the link's full web address, starting with https://.");
                stored = System.Text.Json.JsonSerializer.Serialize(new ExternalLink(label, u.ToString()), new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
                break;
            default: return Problem400("Choose the default link, no link, or your own.");
        }
        await BrandingStore.SetAsync(db, BrandingStore.ExternalLinkKey, stored);
        await db.SaveChangesAsync();
        await audit.LogAsync("ExternalLinkChanged", detail: req.Mode == "custom" ? stored : req.Mode);
        var b = await store.ReloadAsync();
        return Ok(new { externalLink = b.ExternalLink, externalLinkSetting = b.ExternalLinkSetting });
    }

    public record MenuLinksRequest(List<ExternalLinkRequest?>? Links);

    /// <summary>
    /// System Manager: the unit's other links in the user menu's Links section (after the link to another site), in order,
    /// each opened in a new tab. Up to 20; an empty list removes them.
    /// </summary>
    [Authorize, HttpPut("menu-links")]
    public async Task<IActionResult> SetMenuLinks([FromBody] MenuLinksRequest req)
    {
        if (!IsSm) return Forbidden();
        var items = req.Links ?? [];
        if (items.Count > BrandingStore.MaxMenuLinks) return Problem400($"Up to {BrandingStore.MaxMenuLinks} links.");
        var links = new List<ExternalLink>();
        foreach (var item in items)
        {
            var label = item?.Label?.Trim() ?? "";
            var url = item?.Url?.Trim() ?? "";
            if (label.Length == 0 || label.Length > 40) return Problem400("Give each link a name of up to 40 characters.");
            if (url.Length > 500 || !Uri.TryCreate(url, UriKind.Absolute, out var u) || (u.Scheme != Uri.UriSchemeHttps && u.Scheme != Uri.UriSchemeHttp))
                return Problem400($"Enter {label}'s full web address, starting with https://.");
            links.Add(new ExternalLink(label, u.ToString()));
        }
        var stored = links.Count == 0 ? null
            : System.Text.Json.JsonSerializer.Serialize(links, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
        await BrandingStore.SetAsync(db, BrandingStore.MenuLinksKey, stored);
        await db.SaveChangesAsync();
        await audit.LogAsync("MenuLinksChanged", detail: string.Join(", ", links.Select(l => $"{l.Label} {l.Url}")) is { Length: > 0 } d ? d[..Math.Min(d.Length, 900)] : "none");
        var b = await store.ReloadAsync();
        return Ok(new { menuLinks = b.MenuLinks ?? [], links = b.AllLinks });
    }

    public record MemberIdLabelRequest(string? Label);

    /// <summary>
    /// System Manager: what the unit calls a member's ID (shown on profiles, registration and the member list); blank goes
    /// back to the default for the unit's type (Scoutbook ID for packs and troops, Member ID otherwise).
    /// </summary>
    [Authorize, HttpPut("member-id-label")]
    public async Task<IActionResult> SetMemberIdLabel([FromBody] MemberIdLabelRequest req)
    {
        if (!IsSm) return Forbidden();
        var label = req.Label?.Trim();
        if (label?.Length > 40) return Problem400("The ID name can be at most 40 characters.");
        await BrandingStore.SetAsync(db, BrandingStore.MemberIdLabelKey, string.IsNullOrEmpty(label) ? null : label);
        await db.SaveChangesAsync();
        await audit.LogAsync("MemberIdLabelChanged", detail: string.IsNullOrEmpty(label) ? "(default)" : label);
        return Ok(new { memberIdLabel = (await store.ReloadAsync()).MemberIdLabel });
    }

    private async Task SetFeaturesAsync(FeaturesRequest f)
    {
        await BrandingStore.SetAsync(db, BrandingStore.MessagingKey, f.Messaging ? null : "false");
        await BrandingStore.SetAsync(db, BrandingStore.EquipmentKey, f.Equipment ? null : "false");
        if (f.HealthUploads is bool hu) await BrandingStore.SetAsync(db, BrandingStore.HealthUploadsKey, hu ? null : "false");
        if (f.MessagingUserTypes is int t)
        {
            // Stored only when it differs from the unit type's default (so a troop that becomes a pack gets the pack default).
            var types = (UserType)t & BrandingStore.AllMemberTypes;
            await BrandingStore.SetAsync(db, BrandingStore.MessagingTypesKey,
                types == BrandingStore.DefaultMessagingTypes(Tenant.Require.UnitType) ? null : ((int)types).ToString());
        }
    }

    /// <summary>System Manager: uploads the logo (PNG, JPEG, GIF, WebP or SVG, up to 1 MB).</summary>
    [Authorize, HttpPost("logo"), RequestSizeLimit(MaxLogoBytes + 64 * 1024)]
    public async Task<IActionResult> UploadLogo(IFormFile file)
    {
        if (!IsSm) return Forbidden();
        if (file.Length == 0 || file.Length > MaxLogoBytes) return Problem400("The logo must be an image of 1 MB or less.");
        using var ms = new MemoryStream();
        await file.CopyToAsync(ms);
        var bytes = ms.ToArray();
        // The type comes from the file's content, not from what the browser claims.
        var type = ImageSniffer.Detect(bytes);
        if (type == null) return Problem400("Use a PNG, JPEG, GIF, WebP or SVG image.");
        var oldPath = (await db.SiteSettings.FirstOrDefaultAsync(s => s.Key == BrandingStore.LogoPathKey))?.Value;
        await BrandingStore.SetAsync(db, BrandingStore.LogoPathKey, await assets.SaveAsync("logo", bytes, type));
        await BrandingStore.SetAsync(db, BrandingStore.LogoTypeKey, type);
        await BrandingStore.SetAsync(db, BrandingStore.LogoVersionKey, Guid.NewGuid().ToString("N")[..12]);
        await db.SaveChangesAsync();
        await assets.DeleteQuietlyAsync(oldPath);
        await audit.LogAsync("BrandingLogoChanged", detail: $"{type} {bytes.Length} bytes");
        await store.ReloadAsync();
        return NoContent();
    }

    /// <summary>System Manager: removes the logo.</summary>
    [Authorize, HttpDelete("logo")]
    public async Task<IActionResult> RemoveLogo()
    {
        if (!IsSm) return Forbidden();
        var oldPath = (await db.SiteSettings.FirstOrDefaultAsync(s => s.Key == BrandingStore.LogoPathKey))?.Value;
        foreach (var key in new[] { BrandingStore.LogoPathKey, BrandingStore.LogoTypeKey, BrandingStore.LogoVersionKey })
            await BrandingStore.SetAsync(db, key, null);
        await db.SaveChangesAsync();
        await assets.DeleteQuietlyAsync(oldPath);
        await audit.LogAsync("BrandingLogoRemoved");
        await store.ReloadAsync();
        return NoContent();
    }

    /// <summary>A real System Manager session (not someone being emulated).</summary>
    private bool IsSm => Me.Has(SystemRoles.SystemManager) && Me.EmulatedBy == null;
}
