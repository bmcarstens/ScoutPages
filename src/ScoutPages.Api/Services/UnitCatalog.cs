using Microsoft.EntityFrameworkCore;
using ScoutPages.Core.Entities;
using ScoutPages.Core.Enums;
using ScoutPages.Infrastructure.Data;

namespace ScoutPages.Api.Services;

/// <summary>How many items an "add the official…" run added, brought back (removed before) and gave an emblem.</summary>
public record CatalogResult(int Added, int Restored, int Icons, string SetName);

/// <summary>
/// The official ranks and positions (Cub Scouts for packs, Scouts BSA for troops) and the common awards, with their
/// emblems bundled in SeedData (from scoutshop.org). Used by the Admin page's buttons and when a unit is created.
/// Items with the same name are reused (restored if removed) and keep an icon that was already uploaded.
/// </summary>
public class UnitCatalog(AppDbContext db, SiteAssets assets)
{
    /// <summary>The official ranks, in order, with their emblems (SeedData/ranks, from scoutshop.org).</summary>
    public static readonly Dictionary<string, (OrgType Org, string Name, string[] Ranks)> RankSets = new()
    {
        ["cub"] = (OrgType.Pack, "Cub Scout", ["Lion", "Tiger", "Wolf", "Bear", "Webelos", "Arrow of Light"]),
        ["scouts"] = (OrgType.Troop, "Scouts BSA", ["Scout", "Tenderfoot", "Second Class", "First Class", "Star", "Life", "Eagle"]),
    };

    private const UserType Youth = UserType.Scout, Adult = UserType.RegisteredLeader;

    /// <summary>The Annual Health and Medical Record (680-001); parts A and B and parts A, B and C share one download.</summary>
    public const string AhmrUrl = "https://filestore.scouting.org/filestore/HealthSafety/pdf/680-001_AB.pdf";

    /// <summary>
    /// Each unit type's health forms, in order ("Add Scouting America forms" on the Admin page, and a new unit's starting
    /// set). A custom unit has none (it adds its own).
    /// </summary>
    public static (string Title, string Short, string Url)[]? HealthForms(OrgType unitType) => unitType is OrgType.Pack or OrgType.Troop
        ?
        [
            ("Annual Health and Medical Record (680-001) A/B", "A/B", AhmrUrl),
            ("Annual Health and Medical Record (680-001) A/B/C", "A/B/C", AhmrUrl),
        ]
        : null;

    /// <summary>The official unit positions for youth (Scouts) and adults (Unit Registered Leaders), with emblems in SeedData/positions.</summary>
    /// <summary>The official positions for each unit type, in their starting order (seniority: unit leaders first).</summary>
    public static readonly Dictionary<string, (OrgType Org, string Name, (string Title, UserType For)[] Positions)> PositionSets = new()
    {
        ["cub"] = (OrgType.Pack, "Cub Scout",
        [
            ("Cubmaster", Adult), ("Assistant Cubmaster", Adult), ("Den Leader", Adult), ("Assistant Den Leader", Adult),
            ("Committee Chair", Adult), ("Committee Member", Adult), ("Chartered Organization Representative", Adult),
            ("Denner", Youth), ("Assistant Denner", Youth),
        ]),
        ["scouts"] = (OrgType.Troop, "Scouts BSA",
        [
            ("Scoutmaster", Adult), ("Assistant Scoutmaster", Adult), ("Committee Chair", Adult), ("Committee Member", Adult),
            ("Chartered Organization Representative", Adult), ("Chaplain", Adult), ("Order of the Arrow Unit Adviser", Adult),
            ("Senior Patrol Leader", Youth), ("Assistant Senior Patrol Leader", Youth), ("Patrol Leader", Youth), ("Assistant Patrol Leader", Youth),
            ("Troop Guide", Youth), ("Quartermaster", Youth), ("Scribe", Youth), ("Historian", Youth), ("Librarian", Youth),
            ("Chaplain Aide", Youth), ("Instructor", Youth), ("Bugler", Youth), ("Den Chief", Youth), ("Junior Assistant Scoutmaster", Youth),
            ("Outdoor Ethics Guide", Youth), ("Webmaster", Youth), ("Order of the Arrow Unit Representative", Youth),
        ]),
    };

    /// <summary>Common awards and every square knot, with their emblems in SeedData/awards (from scoutshop.org; OKPIK has none).</summary>
    /// <summary>
    /// Each unit type's common awards ("Add common awards" on the Admin page, and a new unit's starting set). Troops and
    /// packs use AwardSet; a custom unit has none (it adds its own).
    /// </summary>
    public static (string Title, string Description)[]? CommonAwards(OrgType unitType) =>
        unitType is OrgType.Troop or OrgType.Pack ? AwardSet : null;

    public static readonly (string Title, string Description)[] AwardSet =
    [
        ("Eagle Scout", "Highest rank in Scouts BSA."),
        ("Arrow of Light", "Highest rank in Cub Scouts."),
        ("Arrow of Light (Youth)", "Earned the Arrow of Light as a Cub Scout (the youth emblem worn on the Scouts BSA uniform)."),
        ("Order of the Arrow", "Scouting's national honor society."),
        ("Recruiter", "Brought a friend into Scouting."),
        ("Religious Emblem", "Completed a faith-based religious emblem program (youth)."),
        ("Adult Religious Award", "Recognized for service to youth through a faith organization."),
        ("National Outdoor Badge", "Recognizes outdoor experience in camping, hiking, aquatics and more."),
        ("World Conservation Award", "Conservation-focused merit badges or adventures."),
        ("Den Leader Award", "Training, tenure and performance as a den leader."),
        ("Scoutmaster Award of Merit", "Outstanding service as a Scoutmaster."),
        ("District Award of Merit", "Noteworthy service at the district level."),
        ("Silver Beaver", "Distinguished service to youth within a council."),
        ("NYLT", "National Youth Leadership Training."),
        ("OKPIK", "Cold-weather camping program at Northern Tier."),
        ("50-Miler Award", "A trek of at least 50 miles over five days, with service along the way."),
        ("Historic Trails Award", "Located and hiked a historic trail, and did a service project on it."),
        ("Paul Bunyan Woodsman", "Skill and safety with woods tools."),
        ("Mile Swim BSA", "Swam a mile after training for it."),
        ("Kayaking BSA", "Basic kayaking skills and safety."),
        ("Snorkeling BSA", "Snorkeling skills and safety."),
        ("BSA Lifeguard", "Trained and certified as a lifeguard."),
        ("Firem'n Chit", "Knows the rules for safe fires and earned the right to build one."),
        ("Messengers of Peace", "Service that helps build peace in the community or the world."),
        ("Military Service Award", "For Scouters who served in the U.S. armed forces (the military veteran knot)."),
        ("Honor Medal", "Saved or attempted to save a life at risk to oneself."),
        ("Heroism Award", "A heroic act that showed skill or resourcefulness, with minimal risk to oneself."),
        ("Medal of Merit", "An outstanding act of service that put Scouting skills and ideals into practice."),
        ("Silver Buffalo", "Scouting America's highest national recognition for distinguished service to youth."),
        ("Silver Antelope", "Distinguished service to youth within a region."),
        ("Scouter's Key", "Training, tenure and performance as a unit leader or commissioner."),
        ("Scouter Training Award", "Training, tenure and performance as an adult leader."),
        ("Distinguished Commissioner Award", "Quality commissioner service over several years."),
        ("Venturing Summit Silver Award", "The Venturing Summit Award or the earlier Venturing Silver Award."),
        // The rest of the square knots sold at scoutshop.org (Patches & Badges > Knot).
        ("Alumni Award", "Service to Scouting by a former Scout or Scouter."),
        ("Asian American Spirit Award", "Service to Asian American youth and communities through Scouting."),
        ("Commissioner Award of Excellence", "Excellence in unit service as a commissioner."),
        ("Doctorate of Commissioner Science", "Completed the Doctorate of Commissioner Science program."),
        ("Community Organization Award", "Service to Scouting through a community or chartered organization."),
        ("International Scouter Award", "Service to international Scouting."),
        ("James E. West Fellowship Award", "Recognized with a gift to the Scouting endowment."),
        ("National Eagle Scout Association", "Member of the National Eagle Scout Association."),
        ("Order of the Arrow Distinguished Service Award", "Outstanding service to the Order of the Arrow at the regional or national level."),
        ("Scouting Service Award", "Outstanding service to Scouting."),
        ("Sea Scouts Quartermaster Award", "Highest award in Sea Scouts."),
        ("Silver World Award", "Distinguished service to youth on an international scale."),
        ("Vale La Pena Award", "Service to Hispanic and Latino youth through Scouting."),
        ("Venturing and Sea Scout Leadership Award", "Exemplary leadership by a Venturer, Sea Scout or adult leader."),
        ("William D. Boyce New Unit Organizer Award", "Organized a new Scouting unit."),
        ("Whitney M. Young Jr. Service Award", "Service that brings Scouting to youth in underserved communities."),
    ];

    /// <summary>The set for a unit type: "cub" for a pack, "scouts" for a troop.</summary>
    public static string SetFor(OrgType unitType) => unitType == OrgType.Pack ? "cub" : "scouts";

    public static string Plural(OrgType unitType) => unitType == OrgType.Pack ? "packs" : "troops";

    private static string Prefix(OrgType org) => org == OrgType.Pack ? "pack" : "troop";

    public async Task<CatalogResult> AddRanksAsync(string set)
    {
        var rs = RankSets[set];
        var existing = await db.Ranks.IgnoreQueryFilters(QueryFilters.AllButTenant).Where(r => r.OrgType == rs.Org).ToListAsync();
        int added = 0, restored = 0, icons = 0;
        for (var i = 0; i < rs.Ranks.Length; i++)
        {
            var title = rs.Ranks[i];
            var rank = existing.Where(r => string.Equals(r.Title, title, StringComparison.OrdinalIgnoreCase)).OrderBy(r => r.IsDeleted).FirstOrDefault();
            if (rank == null) { rank = new Rank { Title = title, OrgType = rs.Org }; db.Ranks.Add(rank); added++; }
            else if (rank.IsDeleted) { rank.IsDeleted = false; rank.DeletedAt = null; restored++; }
            // After any ranks that come first (No Rank and the like), in the official order.
            rank.Ordinal = 100 + i;
            await db.SaveChangesAsync();
            if (await assets.SetSeedIconAsync(db, "ranks", rank.Id, rank, $"{Prefix(rs.Org)}_{SiteAssets.SeedName(title)}")) icons++;
        }
        return new CatalogResult(added, restored, icons, rs.Name);
    }

    public async Task<CatalogResult> AddPositionsAsync(string set)
    {
        var ps = PositionSets[set];
        var existing = await db.Positions.IgnoreQueryFilters(QueryFilters.AllButTenant).Where(p => p.OrgType == ps.Org).ToListAsync();
        int added = 0, restored = 0, icons = 0;
        // Added (or restored) ones go after the unit's own order, in the official order.
        var next = existing.Where(p => !p.IsDeleted).Select(p => p.Ordinal).DefaultIfEmpty(-1).Max() + 1;
        foreach (var (title, forType) in ps.Positions)
        {
            var pos = existing.Where(p => string.Equals(p.Title, title, StringComparison.OrdinalIgnoreCase)).OrderBy(p => p.IsDeleted).FirstOrDefault();
            if (pos == null) { pos = new Position { Title = title, OrgType = ps.Org, UserType = forType, Ordinal = next++ }; db.Positions.Add(pos); existing.Add(pos); added++; }
            else if (pos.IsDeleted) { pos.IsDeleted = false; pos.DeletedAt = null; pos.Ordinal = next++; restored++; }
            await db.SaveChangesAsync();
            if (await assets.SetSeedIconAsync(db, "positions", pos.Id, pos, $"{Prefix(ps.Org)}_{SiteAssets.SeedName(title)}")) icons++;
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
        var official = PositionSets.Values.Where(v => v.Org == unitType).SelectMany(v => v.Positions).Select(p => p.Title).ToList();
        int Rank(Position p) { var i = official.FindIndex(t => string.Equals(t, p.Title, StringComparison.OrdinalIgnoreCase)); return i < 0 ? int.MaxValue : i; }
        var i = 0;
        foreach (var p in positions.OrderBy(Rank).ThenBy(p => p.Title)) p.Ordinal = i++;
        await db.SaveChangesAsync();
    }

    /// <summary>The unit type's common awards (see CommonAwards); nothing for a type without any.</summary>
    public async Task<CatalogResult> AddAwardsAsync(OrgType unitType)
    {
        var set = CommonAwards(unitType) ?? [];
        var existing = await db.Awards.IgnoreQueryFilters(QueryFilters.AllButTenant).ToListAsync();
        int added = 0, restored = 0, icons = 0;
        foreach (var (title, description) in set)
        {
            var award = existing.Where(a => string.Equals(a.Title, title, StringComparison.OrdinalIgnoreCase)).OrderBy(a => a.IsDeleted).FirstOrDefault();
            if (award == null) { award = new Award { Title = title, Description = description }; db.Awards.Add(award); existing.Add(award); added++; }
            else if (award.IsDeleted) { award.IsDeleted = false; award.DeletedAt = null; restored++; }
            award.Description ??= description;
            await db.SaveChangesAsync();
            if (await assets.SetSeedIconAsync(db, "awards", award.Id, award, SiteAssets.SeedName(title))) icons++;
        }
        return new CatalogResult(added, restored, icons, "Common awards");
    }

    /// <summary>
    /// The unit type's health forms (see HealthForms), after any the unit added itself. A form with the same title is
    /// reused (restored if it was removed); its link and short title are filled in only where blank.
    /// </summary>
    public async Task<CatalogResult> AddHealthFormsAsync(OrgType unitType)
    {
        var set = HealthForms(unitType) ?? [];
        var existing = await db.HealthFormTypes.IgnoreQueryFilters(QueryFilters.AllButTenant).Where(h => h.OrgType == unitType).ToListAsync();
        int added = 0, restored = 0;
        var next = existing.Where(h => !h.IsDeleted).Select(h => h.Ordinal).DefaultIfEmpty(-1).Max() + 1;
        foreach (var (title, shortTitle, url) in set)
        {
            var form = existing.Where(h => string.Equals(h.Title, title, StringComparison.OrdinalIgnoreCase)).OrderBy(h => h.IsDeleted).FirstOrDefault();
            if (form == null) { form = new HealthFormType { Title = title, OrgType = unitType, Ordinal = next++ }; db.HealthFormTypes.Add(form); existing.Add(form); added++; }
            else if (form.IsDeleted) { form.IsDeleted = false; form.DeletedAt = null; form.Ordinal = next++; restored++; }
            if (string.IsNullOrWhiteSpace(form.ShortTitle)) form.ShortTitle = shortTitle;
            if (string.IsNullOrWhiteSpace(form.Url)) form.Url = url;
        }
        await db.SaveChangesAsync();
        return new CatalogResult(added, restored, 0, "Scouting America health forms");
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
    /// A new unit: the official ranks and positions for its type, the common awards (with emblems) and its health forms.
    /// The System Admin unit (type Custom) and other custom units make their own, so they get none of them.
    /// </summary>
    public async Task SetUpAsync(OrgType unitType)
    {
        if (unitType is OrgType.Admin or OrgType.Custom) return;
        await AddRanksAsync(SetFor(unitType));
        await AddPositionsAsync(SetFor(unitType));
        await AddAwardsAsync(unitType);
        await AddHealthFormsAsync(unitType);
    }
}
