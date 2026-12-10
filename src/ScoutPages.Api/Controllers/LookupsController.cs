using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ScoutPages.Api.Services;
using ScoutPages.Core.Entities;
using ScoutPages.Core.Enums;
using ScoutPages.Core.Models;
using ScoutPages.Infrastructure.Data;

namespace ScoutPages.Api.Controllers;

[Route("api/lookups")]
public class LookupsController(AppDbContext db, Audit audit, SiteAssets assets, UnitCatalog catalog) : ApiControllerBase
{
    /// <summary>Public: needed by the registration form. Ranks, dens/patrols and positions are limited to the unit type.</summary>
    [HttpGet]
    public async Task<IActionResult> All()
    {
        var org = UnitType;
        return Ok(new
        {
            unitType = org,
            unitTypeInfo = UnitTypes.Describe(UnitTypes.Get(org)),
            ranks = (await db.Ranks.AsNoTracking().Where(r => r.OrgType == org).OrderBy(r => r.Ordinal).Select(r => new { r.Id, r.Title, r.OrgType, r.Ordinal, r.IconVersion }).ToListAsync())
                .Select(r => new { r.Id, r.Title, r.OrgType, r.Ordinal, iconUrl = ImageSniffer.IconUrl("ranks", r.Id, r.IconVersion) }),
            healthFormTypes = await db.HealthFormTypes.AsNoTracking().Where(h => h.OrgType == org).OrderBy(h => h.Ordinal).ThenBy(h => h.Title)
                .Select(h => new { h.Id, h.Title, h.ShortTitle, h.Url, h.Ordinal }).ToListAsync(),
            swimClassifications = await db.SwimClassifications.AsNoTracking().OrderBy(r => r.Ordinal).Select(r => new { r.Id, r.Title, r.Ordinal }).ToListAsync(),
            units = (await db.Units.AsNoTracking().Where(u => u.OrgType == org).OrderBy(u => u.Name).Select(u => new { u.Id, u.Name, u.OrgType, u.IconVersion }).ToListAsync())
                .Select(u => new { u.Id, u.Name, u.OrgType, iconUrl = ImageSniffer.IconUrl("units", u.Id, u.IconVersion) }),
            positions = (await db.Positions.AsNoTracking().Where(p => p.OrgType == org).OrderBy(p => p.Ordinal).ThenBy(p => p.Title)
                    .Select(p => new { p.Id, p.Title, p.OrgType, p.UserType, p.Ordinal, p.IconVersion }).ToListAsync())
                .Select(p => new { p.Id, p.Title, p.OrgType, p.UserType, p.Ordinal, iconUrl = ImageSniffer.IconUrl("positions", p.Id, p.IconVersion) }),
            // fixed: Event Master and Health Officer (named by the unit type); access: the permissions a position carries.
            eventPositions = (await db.EventPositionTypes.AsNoTracking().Where(p => p.OrgType == null || p.OrgType == org).OrderBy(p => p.Title)
                    .Select(p => new { p.Id, p.Title, p.Builtin }).ToListAsync())
                .OrderBy(p => p.Builtin is { } b && EventPositions.IsFixed(b) ? (int)b : 100).ThenBy(p => p.Title)
                .Select(p => new
                {
                    p.Id, p.Title, p.Builtin,
                    @fixed = p.Builtin is { } b && EventPositions.IsFixed(b),
                    canRemove = !(p.Builtin is { } f && EventPositions.IsFixed(f)),
                    access = p.Builtin is { } a && EventPositions.GrantsAccess(a),
                }),
            roles = await db.Roles.AsNoTracking().OrderBy(r => r.Title).Select(r => new { r.Id, r.Title, r.UserTypes }).ToListAsync(),
            awards = (await db.Awards.AsNoTracking().OrderBy(a => a.Title).Select(a => new { a.Id, a.Title, a.Description, a.IconVersion }).ToListAsync())
                .Select(a => new { a.Id, a.Title, a.Description, iconUrl = ImageSniffer.IconUrl("awards", a.Id, a.IconVersion) }),
        });
    }

    public record UnitRequest(string Name);

    /// <summary>User Manager: adds a den or patrol (for the configured UNIT_TYPE).</summary>
    [Authorize, HttpPost("units")]
    public async Task<IActionResult> AddUnit([FromBody] UnitRequest req)
    {
        if (!Me.Has(SystemRoles.UserManager)) return Forbidden();
        var u = new Unit { Name = req.Name.Trim(), OrgType = UnitType };
        db.Units.Add(u);
        await db.SaveChangesAsync();
        return Ok(new { u.Id });
    }

    /// <summary>User Manager: removes a den or patrol.</summary>
    [Authorize, HttpDelete("units/{id:int}")]
    public async Task<IActionResult> RemoveUnit(int id)
    {
        if (!Me.Has(SystemRoles.UserManager)) return Forbidden();
        var u = await db.Units.FindAsync(id);
        if (u == null) return NotFound();
        db.Units.Remove(u);
        await db.SaveChangesAsync();
        return NoContent();
    }

    public record EventPositionRequest(string Title);

    private bool CanEditEventPositions => Me.Has(SystemRoles.UserManager) || Me.Has(SystemRoles.EventManager);

    /// <summary>The title, or why it can't be used (empty, too long, or another of the unit's event positions has it).</summary>
    private async Task<(string Title, string? Problem)> EventPositionTitleAsync(string? requested, int? except = null)
    {
        var title = requested?.Trim() ?? "";
        if (title.Length is 0 or > 100) return (title, "Enter a title of up to 100 characters.");
        var org = UnitType;
        if (await db.EventPositionTypes.AnyAsync(p => p.Id != except && p.Title == title && (p.OrgType == null || p.OrgType == org)))
            return (title, $"There's already an event position called {title}.");
        return (title, null);
    }

    /// <summary>User Manager or Event Manager: adds an event position (a title only; the unit type's positions carry the permissions).</summary>
    [Authorize, HttpPost("event-positions")]
    public async Task<IActionResult> AddEventPosition([FromBody] EventPositionRequest req)
    {
        if (!CanEditEventPositions) return Forbidden();
        var (title, problem) = await EventPositionTitleAsync(req.Title);
        if (problem != null) return Problem400(problem);
        var p = new EventPositionType { Title = title, OrgType = UnitType };
        db.EventPositionTypes.Add(p);
        await db.SaveChangesAsync();
        await audit.LogAsync("EventPositionTypeAdded", "EventPositionType", p.Id, title);
        return Ok(new { p.Id });
    }

    /// <summary>
    /// User Manager or Event Manager: renames an event position. A position that carries permissions keeps them. Event
    /// Master and Health Officer are named by the unit type (its file's eventPositions), not here.
    /// </summary>
    [Authorize, HttpPut("event-positions/{id:int}")]
    public async Task<IActionResult> RenameEventPosition(int id, [FromBody] EventPositionRequest req)
    {
        if (!CanEditEventPositions) return Forbidden();
        var p = await db.EventPositionTypes.FirstOrDefaultAsync(x => x.Id == id);
        if (p == null) return NotFound();
        if (p.Builtin is { } b && EventPositions.IsFixed(b)) return Problem400($"{p.Title} is named by the unit type, so it can't be renamed here.");
        var (title, problem) = await EventPositionTitleAsync(req.Title, id);
        if (problem != null) return Problem400(problem);
        var old = p.Title;
        p.Title = title;
        await db.SaveChangesAsync();
        await audit.LogAsync("EventPositionTypeRenamed", "EventPositionType", id, $"{old} → {title}");
        return NoContent();
    }

    /// <summary>
    /// User Manager or Event Manager: removes an event position; Event Master and Health Officer can't be removed. Events
    /// that already used it keep showing it, and "Add the event positions" brings back the unit type's.
    /// </summary>
    [Authorize, HttpDelete("event-positions/{id:int}")]
    public async Task<IActionResult> RemoveEventPosition(int id)
    {
        if (!CanEditEventPositions) return Forbidden();
        var p = await db.EventPositionTypes.FirstOrDefaultAsync(x => x.Id == id);
        if (p == null) return NotFound();
        if (p.Builtin is { } b && EventPositions.IsFixed(b)) return Problem400($"{p.Title} is always there, so it can't be removed.");
        db.EventPositionTypes.Remove(p);
        await db.SaveChangesAsync();
        await audit.LogAsync("EventPositionTypeRemoved", "EventPositionType", id, p.Title);
        return NoContent();
    }

    /// <summary>User Manager or Event Manager: adds the unit type's event positions (bringing back removed ones; renamed ones stay as they are).</summary>
    [Authorize, HttpPost("event-positions/defaults")]
    public async Task<IActionResult> AddDefaultEventPositions()
    {
        if (!CanEditEventPositions) return Forbidden();
        var r = await catalog.AddEventPositionsAsync(UnitTypes.Get(UnitType));
        await audit.LogAsync("DefaultEventPositionsAdded", detail: $"added={r.Added} restored={r.Restored}");
        return Ok(new { added = r.Added, restored = r.Restored });
    }

    public record PositionRequest(string Title, UserType UserType);

    /// <summary>User Manager: adds a unit position (for the configured UNIT_TYPE).</summary>
    [Authorize, HttpPost("positions")]
    public async Task<IActionResult> AddPosition([FromBody] PositionRequest req)
    {
        if (!Me.Has(SystemRoles.UserManager)) return Forbidden();
        var next = (await db.Positions.Where(x => x.OrgType == UnitType).MaxAsync(x => (int?)x.Ordinal) ?? -1) + 1;
        var p = new Position { Title = req.Title.Trim(), OrgType = UnitType, UserType = req.UserType, Ordinal = next };
        db.Positions.Add(p);
        await db.SaveChangesAsync();
        return Ok(new { p.Id });
    }

    /// <summary>
    /// User Manager: puts the unit's positions in this order (highest first; dragged on the Admin page's Positions tab).
    /// Every position must be listed once. A member without a photo shows the icon of their highest position.
    /// </summary>
    [Authorize, HttpPut("positions/order")]
    public async Task<IActionResult> OrderPositions([FromBody] int[] ids)
    {
        if (!Me.Has(SystemRoles.UserManager)) return Forbidden();
        var positions = await db.Positions.Where(p => p.OrgType == UnitType).ToListAsync();
        if (ids.Length != positions.Count || ids.Distinct().Count() != ids.Length || !positions.All(p => ids.Contains(p.Id)))
            return Problem400("List every position once. Reload the page and try again.");
        for (var i = 0; i < ids.Length; i++) positions.First(p => p.Id == ids[i]).Ordinal = i;
        await db.SaveChangesAsync();
        await audit.LogAsync("PositionsReordered", detail: string.Join(",", ids));
        return NoContent();
    }

    /// <summary>User Manager: removes a unit position.</summary>
    [Authorize, HttpDelete("positions/{id:int}")]
    public async Task<IActionResult> RemovePosition(int id)
    {
        if (!Me.Has(SystemRoles.UserManager)) return Forbidden();
        var p = await db.Positions.FindAsync(id);
        if (p == null) return NotFound();
        db.Positions.Remove(p);
        await db.SaveChangesAsync();
        return NoContent();
    }

    // ───────────── Icons / patches for ranks, awards and positions ─────────────

    public const int MaxIconBytes = 256 * 1024;

    private async Task<IHasIcon?> FindIconOwnerAsync(string kind, int id) => kind switch
    {
        "ranks" => await db.Ranks.FirstOrDefaultAsync(x => x.Id == id),
        "awards" => await db.Awards.FirstOrDefaultAsync(x => x.Id == id),
        "positions" => await db.Positions.FirstOrDefaultAsync(x => x.Id == id),
        "units" => await db.Units.FirstOrDefaultAsync(x => x.Id == id),
        _ => null,
    };

    /// <summary>Public: a rank, award, position, den/patrol or list item icon. The URL carries a version, so browsers cache it forever.</summary>
    [HttpGet("{kind:regex(^(ranks|awards|positions|units|listitems)$)}/{id:int}/icon")]
    public async Task<IActionResult> Icon(string kind, int id)
    {
        // Item ids are unique across units and icons are public, so this works without a unit (images can't send one).
        var icon = await db.Icons.IgnoreQueryFilters([QueryFilters.Tenant]).AsNoTracking().FirstOrDefaultAsync(i => i.Kind == kind && i.ItemId == id);
        if (icon == null || (icon.StoragePath == null && icon.Data == null)) return NotFound();
        Response.Headers.CacheControl = "public, max-age=31536000, immutable";
        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.ContentSecurityPolicy = "default-src 'none'; style-src 'unsafe-inline'; sandbox";
        return icon.StoragePath != null ? File(await assets.OpenAsync(icon.StoragePath), icon.ContentType) : File(icon.Data!, icon.ContentType);
    }

    /// <summary>User Manager: sets the icon/patch for a rank, award, position or den/patrol (PNG, JPEG, GIF, WebP or SVG, up to 256 KB).</summary>
    [Authorize, HttpPut("{kind:regex(^(ranks|awards|positions|units)$)}/{id:int}/icon"), RequestSizeLimit(MaxIconBytes + 64 * 1024)]
    public async Task<IActionResult> SetIcon(string kind, int id, IFormFile file)
    {
        if (!Me.Has(SystemRoles.UserManager)) return Forbidden();
        var owner = await FindIconOwnerAsync(kind, id);
        if (owner == null) return NotFound();
        if (file.Length == 0 || file.Length > MaxIconBytes) return Problem400("Icons must be images of 256 KB or less.");
        using var ms = new MemoryStream();
        await file.CopyToAsync(ms);
        var bytes = ms.ToArray();
        var type = ImageSniffer.Detect(bytes);
        if (type == null) return Problem400("Use a PNG, JPEG, GIF, WebP or SVG image.");
        await SaveIconAsync(kind, id, owner, bytes, type);
        await audit.LogAsync("IconChanged", kind, id);
        return Ok(new { iconUrl = ImageSniffer.IconUrl(kind, id, owner.IconVersion) });
    }

    private Task SaveIconAsync(string kind, int id, IHasIcon owner, byte[] bytes, string type) => assets.SaveIconAsync(db, kind, id, owner, bytes, type);

    // ───────────── Positions: remove all, add the official positions ─────────────


    /// <summary>
    /// User Manager: removes every position for this unit type. Members keep the link, so a position that's added
    /// again (same name) comes back for them.
    /// </summary>
    [Authorize, HttpDelete("positions")]
    public async Task<IActionResult> RemoveAllPositions()
    {
        if (!Me.Has(SystemRoles.UserManager)) return Forbidden();
        var positions = await db.Positions.Where(p => p.OrgType == UnitType).ToListAsync();
        db.Positions.RemoveRange(positions); // soft delete
        await db.SaveChangesAsync();
        await audit.LogAsync("PositionsRemoved", detail: $"{UnitType}: {positions.Count}");
        return Ok(new { removed = positions.Count });
    }

    /// <summary>
    /// User Manager: adds the official youth and adult positions for the unit's type (set=cub for a pack, set=scouts
    /// for a troop) with their emblems from scoutshop.org. A position with the same name is reused (restored if it
    /// was removed) and keeps an icon that was already uploaded.
    /// </summary>
    [Authorize, HttpPost("positions/defaults")]
    public async Task<IActionResult> AddDefaultPositions([FromQuery] string? set)
    {
        if (!Me.Has(SystemRoles.UserManager)) return Forbidden();
        var mine = UnitTypes.Get(UnitType);
        // No set: the unit's own type's.
        var type = string.IsNullOrWhiteSpace(set) ? mine : UnitTypes.ByPositionSet(set);
        if (type?.Positions == null)
            return Problem400(mine.Positions == null ? $"A {mine.Name.ToLowerInvariant()} unit has no official positions; add its own instead." : $"Choose set={mine.Positions.Key}.");
        if (type.Type != UnitType) return Problem400($"{type.Positions.Name} positions are for {type.PluralName}; this unit is a {mine.Name.ToLowerInvariant()}.");
        var r = await catalog.AddPositionsAsync(type);
        await audit.LogAsync("DefaultPositionsAdded", detail: $"{r.SetName}: added={r.Added} restored={r.Restored} icons={r.Icons}");
        return Ok(new { added = r.Added, restored = r.Restored, icons = r.Icons, set = r.SetName, shown = true });
    }

    /// <summary>
    /// User Manager: brings the unit's ranks, positions, awards, health forms and Event Master / Health Officer names that
    /// match its unit type's file (by title) up to date with it, emblems included. Nothing is added or removed: the
    /// unit's own items, and ones it renamed, are left as they are.
    /// </summary>
    [Authorize, HttpPost("refresh-defaults")]
    public async Task<IActionResult> RefreshDefaults()
    {
        if (!Me.Has(SystemRoles.UserManager)) return Forbidden();
        var r = await catalog.RefreshDefaultsAsync(UnitTypes.Get(UnitType));
        await audit.LogAsync("UnitTypeDefaultsRefreshed",
            detail: $"ranks={r.Ranks} positions={r.Positions} awards={r.Awards} healthForms={r.HealthForms} eventPositions={r.EventPositions} icons={r.Icons}");
        return Ok(new { ranks = r.Ranks, positions = r.Positions, awards = r.Awards, healthForms = r.HealthForms, eventPositions = r.EventPositions, icons = r.Icons });
    }

    // ───────────── Awards: remove all, add the common awards ─────────────


    /// <summary>User Manager: removes every award from the list. Members keep theirs, and get them back if the award is added again.</summary>
    [Authorize, HttpDelete("awards")]
    public async Task<IActionResult> RemoveAllAwards()
    {
        if (!Me.Has(SystemRoles.UserManager)) return Forbidden();
        var awards = await db.Awards.ToListAsync();
        db.Awards.RemoveRange(awards); // soft delete
        await db.SaveChangesAsync();
        await audit.LogAsync("AwardsRemoved", detail: awards.Count.ToString());
        return Ok(new { removed = awards.Count });
    }

    /// <summary>
    /// User Manager: adds the common awards (Eagle Scout, NYLT, 50-Miler, Mile Swim…) with their emblems from
    /// scoutshop.org. An award with the same name is reused (restored if it was removed) and keeps its icon.
    /// </summary>
    [Authorize, HttpPost("awards/defaults")]
    public async Task<IActionResult> AddDefaultAwards()
    {
        if (!Me.Has(SystemRoles.UserManager)) return Forbidden();
        if (UnitTypes.Get(UnitType).Awards == null)
            return Problem400($"A {UnitTypes.Get(UnitType).Name.ToLowerInvariant()} unit has no common awards; add its own instead.");
        var r = await catalog.AddAwardsAsync(UnitType);
        await audit.LogAsync("DefaultAwardsAdded", detail: $"added={r.Added} restored={r.Restored} icons={r.Icons}");
        return Ok(new { added = r.Added, restored = r.Restored, icons = r.Icons });
    }

    // ───────────── Health forms ─────────────

    /// <summary>A health form: its title, an optional short title for rosters (such as "A/B") and an optional download link.</summary>
    public record HealthFormRequest(string Title, string? ShortTitle, string? Url);

    private bool CanManageHealthForms => Me.Has(SystemRoles.UserManager);

    /// <summary>Null when the request is fine; otherwise the reason.</summary>
    private static string? CheckHealthForm(HealthFormRequest req, out string title, out string? shortTitle, out string? url)
    {
        title = req.Title?.Trim() ?? "";
        shortTitle = string.IsNullOrWhiteSpace(req.ShortTitle) ? null : req.ShortTitle.Trim();
        url = string.IsNullOrWhiteSpace(req.Url) ? null : req.Url.Trim();
        if (title.Length is < 1 or > 150) return "Give the health form a name (up to 150 characters).";
        if (shortTitle?.Length > 30) return "The short name can be at most 30 characters.";
        if (url != null && (url.Length > 500 || !Uri.TryCreate(url, UriKind.Absolute, out var u) || (u.Scheme != Uri.UriSchemeHttps && u.Scheme != Uri.UriSchemeHttp)))
            return "The download link must be a web address starting with https:// (up to 500 characters).";
        return null;
    }

    /// <summary>
    /// User Manager: adds a health form for the unit's type (after its existing ones). A removed form
    /// with the same name comes back instead, so members who recorded it get it back.
    /// </summary>
    [Authorize, HttpPost("health-forms")]
    public async Task<IActionResult> AddHealthForm([FromBody] HealthFormRequest req)
    {
        if (!CanManageHealthForms) return Forbidden();
        if (CheckHealthForm(req, out var title, out var shortTitle, out var url) is { } error) return Problem400(error);
        if (await db.HealthFormTypes.AnyAsync(h => h.OrgType == UnitType && h.Title == title)) return Problem400($"There's already a health form called {title}.");
        var form = await db.HealthFormTypes.IgnoreQueryFilters(QueryFilters.AllButTenant).FirstOrDefaultAsync(h => h.OrgType == UnitType && h.Title == title && h.IsDeleted);
        var next = (await db.HealthFormTypes.Where(h => h.OrgType == UnitType).MaxAsync(h => (int?)h.Ordinal) ?? -1) + 1;
        if (form != null) { form.IsDeleted = false; form.DeletedAt = null; }
        else db.HealthFormTypes.Add(form = new HealthFormType { Title = title, OrgType = UnitType });
        form.ShortTitle = shortTitle; form.Url = url; form.Ordinal = next;
        await db.SaveChangesAsync();
        await audit.LogAsync("HealthFormTypeAdded", "HealthFormType", form.Id, title);
        return Ok(new { form.Id });
    }

    /// <summary>User Manager: renames a health form or changes its short name or download link.</summary>
    [Authorize, HttpPut("health-forms/{id:int}")]
    public async Task<IActionResult> UpdateHealthForm(int id, [FromBody] HealthFormRequest req)
    {
        if (!CanManageHealthForms) return Forbidden();
        if (CheckHealthForm(req, out var title, out var shortTitle, out var url) is { } error) return Problem400(error);
        var form = await db.HealthFormTypes.FirstOrDefaultAsync(h => h.Id == id && h.OrgType == UnitType);
        if (form == null) return NotFound();
        if (await db.HealthFormTypes.AnyAsync(h => h.Id != id && h.OrgType == UnitType && h.Title == title)) return Problem400($"There's already a health form called {title}.");
        var before = $"{form.Title} | {form.ShortTitle} | {form.Url}";
        form.Title = title; form.ShortTitle = shortTitle; form.Url = url;
        await db.SaveChangesAsync();
        await audit.LogAsync("HealthFormTypeChanged", "HealthFormType", id, $"{before} -> {title} | {shortTitle} | {url}");
        return NoContent();
    }

    /// <summary>User Manager: removes a health form (hidden; members keep the link and get it back if it's added again).</summary>
    [Authorize, HttpDelete("health-forms/{id:int}")]
    public async Task<IActionResult> RemoveHealthForm(int id)
    {
        if (!CanManageHealthForms) return Forbidden();
        var form = await db.HealthFormTypes.FirstOrDefaultAsync(h => h.Id == id && h.OrgType == UnitType);
        if (form == null) return NotFound();
        db.HealthFormTypes.Remove(form); // soft delete
        await db.SaveChangesAsync();
        await audit.LogAsync("HealthFormTypeRemoved", "HealthFormType", id, form.Title);
        return NoContent();
    }

    /// <summary>User Manager: removes every health form for the unit's type.</summary>
    [Authorize, HttpDelete("health-forms")]
    public async Task<IActionResult> RemoveAllHealthForms()
    {
        if (!CanManageHealthForms) return Forbidden();
        var forms = await db.HealthFormTypes.Where(h => h.OrgType == UnitType).ToListAsync();
        db.HealthFormTypes.RemoveRange(forms); // soft delete
        await db.SaveChangesAsync();
        await audit.LogAsync("HealthFormTypesRemoved", detail: $"{UnitType}: {forms.Count}");
        return Ok(new { removed = forms.Count });
    }

    /// <summary>
    /// User Manager: adds the Scouting America health forms for a pack or troop (the Annual Health and
    /// Medical Record, A/B and A/B/C, with the link to download it). A form with the same name is reused.
    /// </summary>
    [Authorize, HttpPost("health-forms/defaults")]
    public async Task<IActionResult> AddDefaultHealthForms()
    {
        if (!CanManageHealthForms) return Forbidden();
        if (UnitTypes.Get(UnitType).HealthForms == null)
            return Problem400($"A {UnitTypes.Get(UnitType).Name.ToLowerInvariant()} unit has no standard health forms; add its own instead.");
        var r = await catalog.AddHealthFormsAsync(UnitType);
        await audit.LogAsync("DefaultHealthFormTypesAdded", detail: $"added={r.Added} restored={r.Restored}");
        return Ok(new { added = r.Added, restored = r.Restored });
    }

    public record RankRequest(string Title);

    /// <summary>
    /// User Manager: adds a rank of the unit's own (after its existing ones). A removed rank with the same name comes
    /// back instead, so members who had it get it back.
    /// </summary>
    [Authorize, HttpPost("ranks")]
    public async Task<IActionResult> AddRank([FromBody] RankRequest req)
    {
        if (!Me.Has(SystemRoles.UserManager)) return Forbidden();
        var title = req.Title?.Trim() ?? "";
        if (title.Length is < 1 or > 100) return Problem400("Give the rank a name (up to 100 characters).");
        if (await db.Ranks.AnyAsync(r => r.OrgType == UnitType && r.Title == title)) return Problem400($"There's already a rank called {title}.");
        var rank = await db.Ranks.IgnoreQueryFilters(QueryFilters.AllButTenant).FirstOrDefaultAsync(r => r.OrgType == UnitType && r.Title == title && r.IsDeleted);
        var next = (await db.Ranks.Where(r => r.OrgType == UnitType).MaxAsync(r => (int?)r.Ordinal) ?? -1) + 1;
        if (rank != null) { rank.IsDeleted = false; rank.DeletedAt = null; rank.Ordinal = next; }
        else db.Ranks.Add(rank = new Rank { Title = title, OrgType = UnitType, Ordinal = next });
        await db.SaveChangesAsync();
        await audit.LogAsync("RankAdded", "Rank", rank.Id, title);
        return Ok(new { rank.Id });
    }

    /// <summary>User Manager: removes one rank (hidden; members keep the link and get it back if it's added again).</summary>
    [Authorize, HttpDelete("ranks/{id:int}")]
    public async Task<IActionResult> RemoveRank(int id)
    {
        if (!Me.Has(SystemRoles.UserManager)) return Forbidden();
        var rank = await db.Ranks.FirstOrDefaultAsync(r => r.Id == id && r.OrgType == UnitType);
        if (rank == null) return NotFound();
        db.Ranks.Remove(rank); // soft delete
        await db.SaveChangesAsync();
        await audit.LogAsync("RankRemoved", "Rank", id, rank.Title);
        return NoContent();
    }

    /// <summary>
    /// User Manager: removes every rank for the unit's type. Members and events keep the link, so a rank
    /// that's added again (same name) comes back for them.
    /// </summary>
    [Authorize, HttpDelete("ranks")]
    public async Task<IActionResult> RemoveAllRanks()
    {
        if (!Me.Has(SystemRoles.UserManager)) return Forbidden();
        var ranks = await db.Ranks.Where(r => r.OrgType == UnitType).ToListAsync();
        db.Ranks.RemoveRange(ranks); // soft delete
        await db.SaveChangesAsync();
        await audit.LogAsync("RanksRemoved", detail: $"{UnitType}: {ranks.Count}");
        return Ok(new { removed = ranks.Count });
    }

    /// <summary>
    /// User Manager: adds the official ranks for the unit's type (set=cub for a pack, set=scouts for a troop) with
    /// their emblems. A rank with the same name is reused (restored if it was removed) and keeps an icon that was
    /// already uploaded.
    /// </summary>
    [Authorize, HttpPost("ranks/defaults")]
    public async Task<IActionResult> AddDefaultRanks([FromQuery] string? set)
    {
        if (!Me.Has(SystemRoles.UserManager)) return Forbidden();
        var mine = UnitTypes.Get(UnitType);
        var type = string.IsNullOrWhiteSpace(set) ? mine : UnitTypes.ByRankSet(set);
        if (type?.Ranks == null)
            return Problem400(mine.Ranks == null ? $"A {mine.Name.ToLowerInvariant()} unit has no official ranks; add its own instead." : $"Choose set={mine.Ranks.Key}.");
        if (type.Type != UnitType) return Problem400($"{type.Ranks.Name} ranks are for {type.PluralName}; this unit is a {mine.Name.ToLowerInvariant()}.");
        var r = await catalog.AddRanksAsync(type);
        await audit.LogAsync("DefaultRanksAdded", detail: $"{r.SetName}: added={r.Added} restored={r.Restored} icons={r.Icons}");
        return Ok(new { added = r.Added, restored = r.Restored, icons = r.Icons, set = r.SetName, shown = true });
    }

    /// <summary>User Manager: removes the icon from a rank, award, position or den/patrol.</summary>
    [Authorize, HttpDelete("{kind:regex(^(ranks|awards|positions|units)$)}/{id:int}/icon")]
    public async Task<IActionResult> RemoveIcon(string kind, int id)
    {
        if (!Me.Has(SystemRoles.UserManager)) return Forbidden();
        var owner = await FindIconOwnerAsync(kind, id);
        if (owner == null) return NotFound();
        var icon = await db.Icons.FirstOrDefaultAsync(i => i.Kind == kind && i.ItemId == id);
        if (icon != null) db.Icons.Remove(icon);
        owner.IconVersion = null;
        await db.SaveChangesAsync();
        await assets.DeleteQuietlyAsync(icon?.StoragePath);
        await audit.LogAsync("IconRemoved", kind, id);
        return NoContent();
    }

    public record AwardRequest(string Title, string? Description);

    /// <summary>User Manager: adds an award to the catalog.</summary>
    [Authorize, HttpPost("awards")]
    public async Task<IActionResult> AddAward([FromBody] AwardRequest req)
    {
        if (!Me.Has(SystemRoles.UserManager)) return Forbidden();
        if (string.IsNullOrWhiteSpace(req.Title)) return Problem400("Award title is required.");
        var a = new Award { Title = req.Title.Trim(), Description = string.IsNullOrWhiteSpace(req.Description) ? null : req.Description.Trim() };
        db.Awards.Add(a);
        await db.SaveChangesAsync();
        return Ok(new { a.Id });
    }

    /// <summary>User Manager: removes an award from the catalog. Members who hold it keep it on their profile history.</summary>
    [Authorize, HttpDelete("awards/{id:int}")]
    public async Task<IActionResult> RemoveAward(int id)
    {
        if (!Me.Has(SystemRoles.UserManager)) return Forbidden();
        var a = await db.Awards.FindAsync(id);
        if (a == null) return NotFound();
        db.Awards.Remove(a); // soft delete
        await db.SaveChangesAsync();
        return NoContent();
    }

    public record RoleUserTypesRequest(UserType UserTypes);

    /// <summary>User Managers set which member types a role applies to. Only a System Manager can change System Manager.</summary>
    [Authorize, HttpPut("roles/{id:int}")]
    public async Task<IActionResult> SetRoleUserTypes(int id, [FromBody] RoleUserTypesRequest req)
    {
        if (!Me.Has(SystemRoles.UserManager)) return Forbidden();
        var role = await db.Roles.FindAsync(id);
        if (role == null) return NotFound();
        if (role.Title == SystemRoles.SystemManager && !Me.Has(SystemRoles.SystemManager)) return Forbidden("Only a System Manager can change the System Manager role.");
        var all = UserType.Scout | UserType.UnitAdult | UserType.RegisteredLeader | UserType.ExternalRegisteredLeader | UserType.ExternalAdult;
        if ((req.UserTypes & all) == UserType.None) return Problem400("Choose at least one member type.");
        role.UserTypes = req.UserTypes & all;
        await db.SaveChangesAsync();
        await audit.LogAsync("RoleUserTypesChanged", "Role", id, role.UserTypes.ToString());
        return NoContent();
    }
}

/// <summary>Anonymous access to public events and posts (for the public home page).</summary>
[Route("api/public")]
public class PublicController(AppDbContext db) : ApiControllerBase
{
    /// <summary>Public: upcoming public events.</summary>
    [HttpGet("events")]
    public async Task<IActionResult> Events()
    {
        // Listed until 6 hours after they end, like the members' list.
        var now = DateTime.UtcNow; var cutoff = now - EventsController.UpcomingGrace;
        return Ok(await db.Events.AsNoTracking().Where(e => e.IsPublic && e.IsPublished && (e.ShowOn == null || e.ShowOn <= now)
                && e.EndDateTime >= cutoff).OrderBy(e => e.StartDateTime)
            .Select(e => new
            {
                e.Id, e.Title, e.Description, e.Location, e.StartDateTime, e.EndDateTime,
                focusDocumentId = e.Documents.Any(d => d.DocumentId == e.FocusDocumentId
                    && (d.Document.IsPublic || (d.Document.Visibility & DocumentVisibility.Public) != 0)) ? e.FocusDocumentId : null,
            }).Take(50).ToListAsync());
    }

    /// <summary>Public: recent public posts with their public attachments (pages are separate: see PagesController).</summary>
    [HttpGet("posts")]
    public async Task<IActionResult> Posts()
    {
        var now = DateTime.UtcNow;
        return Ok(await db.Posts.AsNoTracking().Where(p => p.IsPublic && p.IsPublished && !p.IsPage
                && (p.ShowOn == null || p.ShowOn <= now) && (p.HideAfter == null || p.HideAfter > now))
            .OrderByDescending(p => p.CreatedAt)
            .Select(p => new
            {
                p.Id, p.Title, p.Description, p.CreatedAt,
                focusDocumentId = p.Documents.Any(d => d.DocumentId == p.FocusDocumentId
                    && (d.Document.IsPublic || (d.Document.Visibility & DocumentVisibility.Public) != 0)) ? p.FocusDocumentId : null,
                documents = p.Documents.Where(d => d.Document.IsPublic || (d.Document.Visibility & DocumentVisibility.Public) != 0)
                    .Select(d => new { d.Document.Id, d.Document.Title, d.Document.FileName, d.Document.ContentType })
            }).Take(20).ToListAsync());
    }
}
