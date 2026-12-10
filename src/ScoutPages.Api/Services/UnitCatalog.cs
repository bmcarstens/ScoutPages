using Microsoft.EntityFrameworkCore;
using ScoutPages.Core.Entities;
using ScoutPages.Core.Enums;
using ScoutPages.Infrastructure.Data;

namespace ScoutPages.Api.Services;

/// <summary>How many items an "add the official…" run added, brought back (removed before) and gave an emblem.</summary>
public record CatalogResult(int Added, int Restored, int Icons, string SetName);

/// <summary>How many of the unit's items a "refresh unit type defaults" run updated, and how many emblems it replaced.</summary>
public record RefreshDefaultsResult(int Ranks, int Positions, int Awards, int HealthForms, int EventPositions, int Icons);

/// <summary>
/// The official ranks, positions, awards and health forms of each unit type (see UnitTypes: they're in the type's JSON
/// file), with the emblems the file names from the icons folder beside the type files. Used by the Admin page's
/// buttons and when a unit is created. Items with the same name are reused (restored if removed) and keep an icon
/// that was already uploaded.
/// </summary>
public class UnitCatalog(AppDbContext db, SiteAssets assets)
{
    /// <summary>The Annual Health and Medical Record (680-001); parts A and B and parts A, B and C share one download.</summary>
    public const string AhmrUrl = "https://filestore.scouting.org/filestore/HealthSafety/pdf/680-001_AB.pdf";

    /// <summary>The emblem file name for an item of a type: its own "icon", else "{prefix}_{title}".</summary>
    private static string IconName(UnitTypeDef type, string title, string? icon) =>
        string.IsNullOrWhiteSpace(icon) ? $"{type.Prefix}_{SiteAssets.SeedName(title)}" : icon.Trim();

    /// <summary>An award's emblem file name: its own "icon", else its title's ("eagle-scout").</summary>
    public static string AwardIconName(AwardDef award) =>
        string.IsNullOrWhiteSpace(award.Icon) ? SiteAssets.SeedName(award.Title.Trim()) : award.Icon.Trim();

    /// <summary>The type's official ranks, after any that come first (No Rank and the like).</summary>
    public async Task<CatalogResult> AddRanksAsync(UnitTypeDef type)
    {
        var rs = type.Ranks ?? throw new InvalidOperationException($"{type.Name} has no official ranks.");
        var org = type.Type;
        var existing = await db.Ranks.IgnoreQueryFilters(QueryFilters.AllButTenant).Where(r => r.OrgType == org).ToListAsync();
        int added = 0, restored = 0, icons = 0;
        var items = rs.All.ToList();
        for (var i = 0; i < items.Count; i++)
        {
            var title = items[i].Title.Trim();
            if (title.Length == 0) continue;
            var rank = existing.Where(r => string.Equals(r.Title, title, StringComparison.OrdinalIgnoreCase)).OrderBy(r => r.IsDeleted).FirstOrDefault();
            if (rank == null) { rank = new Rank { Title = title, OrgType = org }; db.Ranks.Add(rank); existing.Add(rank); added++; }
            else if (rank.IsDeleted) { rank.IsDeleted = false; rank.DeletedAt = null; restored++; }
            rank.Ordinal = 100 + i;
            await db.SaveChangesAsync();
            if (await assets.SetSeedIconAsync(db, "ranks", rank.Id, rank, IconName(type, title, items[i].Icon))) icons++;
        }
        return new CatalogResult(added, restored, icons, rs.Name);
    }

    /// <summary>The type's official positions, after the unit's own, in the official order.</summary>
    public async Task<CatalogResult> AddPositionsAsync(UnitTypeDef type)
    {
        var ps = type.Positions ?? throw new InvalidOperationException($"{type.Name} has no official positions.");
        var org = type.Type;
        var existing = await db.Positions.IgnoreQueryFilters(QueryFilters.AllButTenant).Where(p => p.OrgType == org).ToListAsync();
        int added = 0, restored = 0, icons = 0;
        var next = existing.Where(p => !p.IsDeleted).Select(p => p.Ordinal).DefaultIfEmpty(-1).Max() + 1;
        foreach (var item in ps.Items.Where(i => !string.IsNullOrWhiteSpace(i.Title)))
        {
            var title = item.Title.Trim();
            var pos = existing.Where(p => string.Equals(p.Title, title, StringComparison.OrdinalIgnoreCase)).OrderBy(p => p.IsDeleted).FirstOrDefault();
            if (pos == null) { pos = new Position { Title = title, OrgType = org, UserType = item.UserType, Ordinal = next++ }; db.Positions.Add(pos); existing.Add(pos); added++; }
            else if (pos.IsDeleted) { pos.IsDeleted = false; pos.DeletedAt = null; pos.Ordinal = next++; restored++; }
            await db.SaveChangesAsync();
            if (await assets.SetSeedIconAsync(db, "positions", pos.Id, pos, IconName(type, title, item.Icon))) icons++;
        }
        return new CatalogResult(added, restored, icons, ps.Name);
    }

    /// <summary>
    /// Startup: positions saved before they had an order (all the same ordinal) are put in the official order for the
    /// unit's type, then the unit's own positions by title. A unit that has ordered its positions is left as it is.
    /// </summary>
    public async Task EnsurePositionOrderAsync(OrgType unitType)
    {
        var positions = await db.Positions.Where(p => p.OrgType == unitType).ToListAsync();
        if (positions.Count < 2 || positions.Select(p => p.Ordinal).Distinct().Count() > 1) return;
        var official = UnitTypes.Get(unitType).Positions?.Items.Select(p => p.Title).ToList() ?? [];
        int Rank(Position p) { var i = official.FindIndex(t => string.Equals(t, p.Title, StringComparison.OrdinalIgnoreCase)); return i < 0 ? int.MaxValue : i; }
        var i = 0;
        foreach (var p in positions.OrderBy(Rank).ThenBy(p => p.Title)) p.Ordinal = i++;
        await db.SaveChangesAsync();
    }

    /// <summary>The event position types the unit sees (its own type's, and those for every type).</summary>
    private async Task<List<EventPositionType>> EventPositionRowsAsync(OrgType unitType) =>
        await db.EventPositionTypes.IgnoreQueryFilters(QueryFilters.AllButTenant).Where(p => p.OrgType == null || p.OrgType == unitType).ToListAsync();

    /// <summary>Startup: Event Master and Health Officer take the names the unit type gives them.</summary>
    public async Task NameFixedEventPositionsAsync(UnitTypeDef type)
    {
        var set = type.EventPositionSet;
        foreach (var p in await EventPositionRowsAsync(type.Type))
        {
            var title = p.Builtin switch { EventPosition.EventMaster => set.EventMaster, EventPosition.HealthOfficer => set.HealthOfficer, _ => null };
            if (title != null && p.Title != title) p.Title = title;
        }
        await db.SaveChangesAsync();
    }

    /// <summary>
    /// The unit type's event positions (besides Event Master and Health Officer). One the unit already has (the same
    /// permissions, or the same title for a title only) is kept as it is, renamed or not, and brought back if removed.
    /// </summary>
    public async Task<CatalogResult> AddEventPositionsAsync(UnitTypeDef type)
    {
        var existing = await EventPositionRowsAsync(type.Type);
        int added = 0, restored = 0;
        foreach (var item in type.EventPositionSet.Items.Where(i => !string.IsNullOrWhiteSpace(i.Title)))
        {
            var title = item.Title.Trim();
            var builtin = item.Builtin;
            var row = existing.Where(p => builtin != null ? p.Builtin == builtin : string.Equals(p.Title, title, StringComparison.OrdinalIgnoreCase))
                .OrderBy(p => p.IsDeleted).FirstOrDefault();
            if (row == null)
            {
                db.EventPositionTypes.Add(row = new EventPositionType { Title = title, Builtin = builtin, OrgType = type.Type });
                existing.Add(row);
                added++;
            }
            else if (row.IsDeleted) { row.IsDeleted = false; row.DeletedAt = null; restored++; }
        }
        await db.SaveChangesAsync();
        return new CatalogResult(added, restored, 0, "Event positions");
    }

    /// <summary>The unit type's awards; nothing for a type without any.</summary>
    public async Task<CatalogResult> AddAwardsAsync(OrgType unitType)
    {
        var def = UnitTypes.Get(unitType).Awards;
        var set = def?.Items.Where(a => !string.IsNullOrWhiteSpace(a.Title)).ToList() ?? [];
        var existing = await db.Awards.IgnoreQueryFilters(QueryFilters.AllButTenant).ToListAsync();
        int added = 0, restored = 0, icons = 0;
        foreach (var item in set)
        {
            var title = item.Title.Trim(); var description = item.Description;
            var award = existing.Where(a => string.Equals(a.Title, title, StringComparison.OrdinalIgnoreCase)).OrderBy(a => a.IsDeleted).FirstOrDefault();
            if (award == null) { award = new Award { Title = title, Description = description }; db.Awards.Add(award); existing.Add(award); added++; }
            else if (award.IsDeleted) { award.IsDeleted = false; award.DeletedAt = null; restored++; }
            award.Description ??= description;
            await db.SaveChangesAsync();
            if (await assets.SetSeedIconAsync(db, "awards", award.Id, award, AwardIconName(item))) icons++;
        }
        return new CatalogResult(added, restored, icons, def?.Name ?? "Awards");
    }

    /// <summary>
    /// The unit type's health forms (see HealthForms), after any the unit added itself. A form with the same title is
    /// reused (restored if it was removed); its link and short title are filled in only where blank.
    /// </summary>
    public async Task<CatalogResult> AddHealthFormsAsync(OrgType unitType)
    {
        var def = UnitTypes.Get(unitType).HealthForms;
        var set = def?.Items.Where(h => !string.IsNullOrWhiteSpace(h.Title)).Select(h => (Title: h.Title.Trim(), Short: h.Short, Url: h.Url)).ToList() ?? [];
        var existing = await db.HealthFormTypes.IgnoreQueryFilters(QueryFilters.AllButTenant).Where(h => h.OrgType == unitType).ToListAsync();
        int added = 0, restored = 0;
        var next = existing.Where(h => !h.IsDeleted).Select(h => h.Ordinal).DefaultIfEmpty(-1).Max() + 1;
        foreach (var (title, shortTitle, url) in set)
        {
            var form = existing.Where(h => string.Equals(h.Title, title, StringComparison.OrdinalIgnoreCase)).OrderBy(h => h.IsDeleted).FirstOrDefault();
            if (form == null) { form = new HealthFormType { Title = title, OrgType = unitType, Ordinal = next++ }; db.HealthFormTypes.Add(form); existing.Add(form); added++; }
            else if (form.IsDeleted) { form.IsDeleted = false; form.DeletedAt = null; form.Ordinal = next++; restored++; }
            if (string.IsNullOrWhiteSpace(form.ShortTitle) && !string.IsNullOrWhiteSpace(shortTitle)) form.ShortTitle = shortTitle;
            if (string.IsNullOrWhiteSpace(form.Url) && !string.IsNullOrWhiteSpace(url)) form.Url = url;
        }
        await db.SaveChangesAsync();
        return new CatalogResult(added, restored, 0, def?.Name ?? "Health forms");
    }

    /// <summary>
    /// Health forms recorded before the types were configurable (A/B = 1, A/B/C = 2) are moved to the unit's matching
    /// form type, which is added (or restored) when it's missing. A unit that never had any health form types gets its
    /// type's defaults once. Safe to repeat.
    /// </summary>
    public async Task MigrateHealthFormsAsync(OrgType unitType)
    {
        if (unitType == OrgType.Admin) return;
        if (!await db.HealthFormTypes.IgnoreQueryFilters(QueryFilters.AllButTenant).AnyAsync(h => h.OrgType == unitType))
            await AddHealthFormsAsync(unitType);
        var users = await db.Users.IgnoreQueryFilters(QueryFilters.AllButTenant).Where(u => u.HealthDocumentType != null).ToListAsync();
        var docs = await db.Documents.IgnoreQueryFilters(QueryFilters.AllButTenant).Where(d => d.HealthDocumentType != null).ToListAsync();
        if (users.Count == 0 && docs.Count == 0) return;
        var forms = await db.HealthFormTypes.IgnoreQueryFilters(QueryFilters.AllButTenant).Where(h => h.OrgType == unitType).ToListAsync();
        var byLegacy = new Dictionary<HealthDocumentType, HealthFormType>();
        foreach (var legacy in new[] { HealthDocumentType.AB, HealthDocumentType.ABC })
        {
            var shortTitle = legacy == HealthDocumentType.AB ? "A/B" : "A/B/C";
            var form = forms.Where(h => string.Equals(h.ShortTitle, shortTitle, StringComparison.OrdinalIgnoreCase)
                                        || h.Title.EndsWith(" " + shortTitle, StringComparison.OrdinalIgnoreCase) || h.Title == shortTitle)
                .OrderBy(h => h.IsDeleted).FirstOrDefault();
            if (form == null)
            {
                form = new HealthFormType
                {
                    Title = $"Annual Health and Medical Record (680-001) {shortTitle}", ShortTitle = shortTitle, Url = AhmrUrl, OrgType = unitType,
                    Ordinal = forms.Select(h => h.Ordinal).DefaultIfEmpty(-1).Max() + 1,
                };
                db.HealthFormTypes.Add(form);
                forms.Add(form);
            }
            else if (form.IsDeleted) { form.IsDeleted = false; form.DeletedAt = null; }
            byLegacy[legacy] = form;
        }
        await db.SaveChangesAsync();
        foreach (var u in users) { u.HealthFormTypeId ??= byLegacy[u.HealthDocumentType!.Value].Id; u.HealthDocumentType = null; }
        foreach (var d in docs) { d.HealthFormTypeId ??= byLegacy[d.HealthDocumentType!.Value].Id; d.HealthDocumentType = null; }
        await db.SaveChangesAsync();
    }

    /// <summary>
    /// Brings the unit's items that match its type's file (by title; removed ones are left removed) up to date with it:
    /// the file's spelling of the title, rank order, a position's member type, an award's description, a health form's
    /// short title and link, Event Master's and Health Officer's names, and the emblems the file names. Items the file
    /// doesn't have, and the file's items the unit doesn't have, are left as they are.
    /// </summary>
    public async Task<RefreshDefaultsResult> RefreshDefaultsAsync(UnitTypeDef type)
    {
        var org = type.Type;
        int ranks = 0, positions = 0, awards = 0, forms = 0, eventPositions = 0, icons = 0;
        static bool Same(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

        if (type.Ranks is { } rs)
        {
            var existing = await db.Ranks.Where(r => r.OrgType == org).ToListAsync();
            var items = rs.All.Where(i => !string.IsNullOrWhiteSpace(i.Title)).ToList();
            for (var i = 0; i < items.Count; i++)
            {
                var title = items[i].Title.Trim();
                if (existing.FirstOrDefault(r => Same(r.Title, title)) is not { } rank) continue;
                var changed = rank.Title != title || rank.Ordinal != 100 + i;
                rank.Title = title; rank.Ordinal = 100 + i;
                await db.SaveChangesAsync();
                if (await assets.ReplaceSeedIconAsync(db, "ranks", rank.Id, rank, IconName(type, title, items[i].Icon))) { icons++; changed = true; }
                if (changed) ranks++;
            }
        }
        if (type.Positions is { } ps)
        {
            var existing = await db.Positions.Where(p => p.OrgType == org).ToListAsync();
            foreach (var item in ps.Items.Where(i => !string.IsNullOrWhiteSpace(i.Title)))
            {
                var title = item.Title.Trim();
                if (existing.FirstOrDefault(p => Same(p.Title, title)) is not { } pos) continue;
                var changed = pos.Title != title || pos.UserType != item.UserType;
                pos.Title = title; pos.UserType = item.UserType;
                await db.SaveChangesAsync();
                if (await assets.ReplaceSeedIconAsync(db, "positions", pos.Id, pos, IconName(type, title, item.Icon))) { icons++; changed = true; }
                if (changed) positions++;
            }
        }
        if (type.Awards is { } aw)
        {
            var existing = await db.Awards.ToListAsync();
            foreach (var item in aw.Items.Where(a => !string.IsNullOrWhiteSpace(a.Title)))
            {
                var title = item.Title.Trim();
                if (existing.FirstOrDefault(a => Same(a.Title, title)) is not { } award) continue;
                var description = string.IsNullOrWhiteSpace(item.Description) ? award.Description : item.Description;
                var changed = award.Title != title || award.Description != description;
                award.Title = title; award.Description = description;
                await db.SaveChangesAsync();
                if (await assets.ReplaceSeedIconAsync(db, "awards", award.Id, award, AwardIconName(item))) { icons++; changed = true; }
                if (changed) awards++;
            }
        }
        if (type.HealthForms is { } hf)
        {
            var existing = await db.HealthFormTypes.Where(h => h.OrgType == org).ToListAsync();
            foreach (var item in hf.Items.Where(h => !string.IsNullOrWhiteSpace(h.Title)))
            {
                var title = item.Title.Trim();
                if (existing.FirstOrDefault(h => Same(h.Title, title)) is not { } form) continue;
                var shortTitle = string.IsNullOrWhiteSpace(item.Short) ? form.ShortTitle : item.Short;
                var url = string.IsNullOrWhiteSpace(item.Url) ? form.Url : item.Url;
                if (form.Title == title && form.ShortTitle == shortTitle && form.Url == url) continue;
                form.Title = title; form.ShortTitle = shortTitle; form.Url = url;
                forms++;
            }
            await db.SaveChangesAsync();
        }
        // Event Master and Health Officer: the names the type gives them.
        var set = type.EventPositionSet;
        foreach (var p in await db.EventPositionTypes.Where(p => p.OrgType == null || p.OrgType == org).ToListAsync())
        {
            var title = p.Builtin switch { EventPosition.EventMaster => set.EventMaster, EventPosition.HealthOfficer => set.HealthOfficer, _ => null };
            if (title != null && p.Title != title) { p.Title = title; eventPositions++; }
        }
        await db.SaveChangesAsync();
        return new RefreshDefaultsResult(ranks, positions, awards, forms, eventPositions, icons);
    }

    /// <summary>
    /// A new unit: whatever its type's file has of official ranks, positions, awards (with emblems) and health forms.
    /// The System Admin unit (type Custom) and other custom units make their own, so they get none of them.
    /// </summary>
    public async Task SetUpAsync(OrgType unitType)
    {
        if (unitType is OrgType.Admin or OrgType.Custom) return;
        var type = UnitTypes.Get(unitType);
        if (type.Ranks != null) await AddRanksAsync(type);
        if (type.Positions != null) await AddPositionsAsync(type);
        if (type.Awards != null) await AddAwardsAsync(unitType);
        if (type.HealthForms != null) await AddHealthFormsAsync(unitType);
    }
}
