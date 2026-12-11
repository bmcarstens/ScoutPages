using Microsoft.EntityFrameworkCore;
using ScoutPages.Core.Entities;
using ScoutPages.Core.Enums;
using ScoutPages.Core.Models;

namespace ScoutPages.Infrastructure.Data;

/// <summary>
/// Seeds one unit's lookup data (the context's current unit). Only adds rows that are missing, so it is safe on every
/// start.
/// </summary>
public static class Seeder
{
    /// <param name="onlyType">
    /// A new unit: only its own type's ranks and positions (the official ones, with emblems, are added next by
    /// UnitCatalog). Null (units from before) seeds both, as earlier versions did.
    /// </param>
    public static async Task SeedAsync(AppDbContext db, OrgType? onlyType = null, CancellationToken ct = default)
    {
        var roles = await db.Roles.IgnoreQueryFilters(QueryFilters.AllButTenant).ToListAsync(ct);
        foreach (var title in SystemRoles.All)
        {
            var role = roles.FirstOrDefault(r => r.Title == title);
            if (role == null) db.Roles.Add(role = new Role { Title = title });
            if (role.UserTypes == UserType.None
                || (SystemRoles.PreviousDefaultUserTypes.TryGetValue(title, out var old) && role.UserTypes == old))
                role.UserTypes = SystemRoles.DefaultUserTypes[title];
        }

        if (!await db.Ranks.IgnoreQueryFilters(QueryFilters.AllButTenant).AnyAsync(ct))
        {
            string[] pack = ["No Rank", "Chipmunk", "Lion", "Tiger", "Wolf", "Bear", "Webelos", "Arrow of Light"];
            string[] troop = ["No Rank", "Scout", "Tenderfoot", "Second Class", "First Class", "Star", "Life", "Eagle"];
            if (onlyType is null or OrgType.Pack)
                for (var i = 0; i < pack.Length; i++) db.Ranks.Add(new Rank { Title = pack[i], OrgType = OrgType.Pack, Ordinal = i });
            if (onlyType is null or OrgType.Troop)
                for (var i = 0; i < troop.Length; i++) db.Ranks.Add(new Rank { Title = troop[i], OrgType = OrgType.Troop, Ordinal = i });
        }

        if (!await db.SwimClassifications.IgnoreQueryFilters(QueryFilters.AllButTenant).AnyAsync(ct))
        {
            string[] swim = ["Non-Swimmer", "Beginner", "Swimmer"];
            for (var i = 0; i < swim.Length; i++)
                db.SwimClassifications.Add(new SwimClassification { Title = swim[i], Ordinal = i });
        }
        else await MergeDuplicateSwimClassificationsAsync(db, ct);

        if (!await db.Positions.IgnoreQueryFilters(QueryFilters.AllButTenant).AnyAsync(ct))
        {
            var adult = UserType.RegisteredLeader;
            (string, OrgType, UserType)[] positions =
            [
                ("Scoutmaster", OrgType.Troop, adult), ("Assistant Scoutmaster", OrgType.Troop, adult),
                ("Committee Chair", OrgType.Troop, adult), ("Committee Member", OrgType.Troop, adult),
                ("Senior Patrol Leader", OrgType.Troop, UserType.Scout), ("Assistant Senior Patrol Leader", OrgType.Troop, UserType.Scout),
                ("Patrol Leader", OrgType.Troop, UserType.Scout), ("Assistant Patrol Leader", OrgType.Troop, UserType.Scout),
                ("Scribe", OrgType.Troop, UserType.Scout), ("Quartermaster", OrgType.Troop, UserType.Scout),
                ("Troop Guide", OrgType.Troop, UserType.Scout), ("Den Chief", OrgType.Troop, UserType.Scout),
                ("Historian", OrgType.Troop, UserType.Scout), ("Chaplain Aide", OrgType.Troop, UserType.Scout),
                ("Cubmaster", OrgType.Pack, adult), ("Assistant Cubmaster", OrgType.Pack, adult),
                ("Den Leader", OrgType.Pack, adult), ("Assistant Den Leader", OrgType.Pack, adult),
                ("Committee Chair", OrgType.Pack, adult), ("Denner", OrgType.Pack, UserType.Scout),
            ];
            foreach (var (t, o, u) in positions.Where(p => onlyType == null || p.Item2 == onlyType))
                db.Positions.Add(new Position { Title = t, OrgType = o, UserType = u });
        }

        await db.SaveChangesAsync(ct);
        await EnsureSystemManagerAsync(db, ct);
        await EnsureBuiltInEventPositionsAsync(db, ct);
        await BackfillDocumentTypesAsync(db, ct);
        await BackfillImageTypeAsync(db, ct);
        // The System Admin unit has no scouts; a custom unit chooses its own awards (Admin page).
        // Only troops and packs get the legacy awards: other types add theirs from their unit type (UnitCatalog).
        if (onlyType is null or OrgType.Troop or OrgType.Pack) await SeedAwardsAsync(db, ct);
        // External Adult (16) was added later: a role that covered every member type before covers it too.
        const UserType allBefore = UserType.Scout | UserType.UnitAdult | UserType.RegisteredLeader | UserType.ExternalRegisteredLeader;
        await db.Roles.Where(r => r.UserTypes == allBefore)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.UserTypes, allBefore | UserType.ExternalAdult), ct);
        // Rank only applies to scouts.
        await db.Users.Where(u => u.UserType != UserType.Scout && u.RankId != null)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.RankId, (int?)null), ct);
    }

    /// <summary>
    /// A unit type with no ranks yet (a new custom unit, or a unit that changed type) gets "No Rank", so scouts can
    /// sign up before the unit's own ranks are added.
    /// </summary>
    public static async Task EnsureNoRankAsync(AppDbContext db, OrgType type, CancellationToken ct = default)
    {
        if (type == OrgType.Admin || await db.Ranks.AnyAsync(r => r.OrgType == type, ct)) return;
        db.Ranks.Add(new Rank { Title = "No Rank", OrgType = type, Ordinal = 0 });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Event Master and Health Officer, restored if they were removed (an existing row with the name is taken over rather
    /// than duplicated). The unit type names them (UnitCatalog), and gives a new unit its other event positions, which
    /// the unit can rename or remove.
    /// </summary>
    private static async Task EnsureBuiltInEventPositionsAsync(AppDbContext db, CancellationToken ct)
    {
        var rows = await db.EventPositionTypes.IgnoreQueryFilters(QueryFilters.AllButTenant).ToListAsync(ct);
        foreach (var p in Enum.GetValues<EventPosition>().Where(EventPositions.IsFixed))
        {
            var title = EventPositions.Title(p);
            var row = rows.FirstOrDefault(r => r.Builtin == p)
                ?? rows.Where(r => r.Builtin == null && string.Equals(r.Title, title, StringComparison.OrdinalIgnoreCase)).OrderBy(r => r.IsDeleted).FirstOrDefault();
            if (row == null)
            {
                db.EventPositionTypes.Add(new EventPositionType { Title = title, Builtin = p, OrgType = EventPositions.IsTroopOnly(p) ? OrgType.Troop : null });
                continue;
            }
            row.Builtin = p;
            if (row.IsDeleted) { row.IsDeleted = false; row.DeletedAt = null; }
        }
        await db.SaveChangesAsync(ct);
    }

    /// <summary>The default award catalog; User Managers add or remove awards on the Admin page.</summary>
    private static async Task SeedAwardsAsync(AppDbContext db, CancellationToken ct)
    {
        (string Title, string Description)[] awards =
        [
            ("Eagle Scout", "Highest rank in Scouts BSA."),
            ("Arrow of Light", "Highest rank in Cub Scouts."),
            ("Order of the Arrow", "Scouting's national honor society."),
            ("Recruiter", "Brought a friend into Scouting."),
            ("Religious Emblem", "Completed a faith-based religious emblem program."),
            ("National Outdoor Badge", "Recognizes outdoor experience in camping, hiking, aquatics and more."),
            ("World Conservation Award", "Conservation-focused merit badges or adventures."),
            ("Den Leader Award", "Training, tenure and performance as a den leader."),
            ("Scoutmaster Award of Merit", "Outstanding service as a Scoutmaster."),
            ("District Award of Merit", "Noteworthy service at the district level."),
            ("Silver Beaver", "Distinguished service to youth within a council."),
            ("NYLT", "National Youth Leadership Training."),
            ("OKPIK", "Cold-weather camping program at Northern Tier."),
        ];
        // Adds defaults that were never there; awards a User Manager removed (soft-deleted) stay removed.
        var known = await db.Awards.IgnoreQueryFilters(QueryFilters.AllButTenant).Select(a => a.Title).ToListAsync(ct);
        foreach (var (t, d) in awards.Where(a => !known.Contains(a.Title))) db.Awards.Add(new Award { Title = t, Description = d });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Documents uploaded before extensions were tracked get one from their file name.</summary>
    private static async Task BackfillDocumentTypesAsync(AppDbContext db, CancellationToken ct)
    {
        var docs = await db.Documents.IgnoreQueryFilters(QueryFilters.AllButTenant).Where(d => d.Extension == "").ToListAsync(ct);
        if (docs.Count == 0) return;
        foreach (var d in docs)
        {
            d.Extension = FileTypes.ExtensionOf(d.FileName);
            if (FileTypes.MimeFor(d.Extension) is { } mime) d.ContentType = mime;
        }
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Pictures uploaded before the Image document type was added (as General) become Images.</summary>
    private static async Task BackfillImageTypeAsync(AppDbContext db, CancellationToken ct) =>
        await db.Documents.IgnoreQueryFilters(QueryFilters.AllButTenant)
            .Where(d => d.DocumentType == DocumentType.General && d.ContentType.StartsWith("image/"))
            .ExecuteUpdateAsync(x => x.SetProperty(d => d.DocumentType, DocumentType.Image), ct);

    /// <summary>
    /// Swim levels used to be seeded once per troop and once per pack. Keep one row per title and
    /// point members and events at it; the duplicates are soft-deleted.
    /// </summary>
    private static async Task MergeDuplicateSwimClassificationsAsync(AppDbContext db, CancellationToken ct)
    {
        var all = await db.SwimClassifications.OrderBy(s => s.Id).ToListAsync(ct);
        foreach (var group in all.GroupBy(s => s.Title).Where(g => g.Count() > 1))
        {
            var keep = group.First();
            var dupIds = group.Skip(1).Select(s => s.Id).ToList();
            foreach (var u in await db.Users.IgnoreQueryFilters(QueryFilters.AllButTenant).Where(u => u.SwimClassificationId != null && dupIds.Contains(u.SwimClassificationId.Value)).ToListAsync(ct))
                u.SwimClassificationId = keep.Id;
            foreach (var e in await db.Events.IgnoreQueryFilters(QueryFilters.AllButTenant).Where(e => e.SwimClassificationId != null && dupIds.Contains(e.SwimClassificationId.Value)).ToListAsync(ct))
                e.SwimClassificationId = keep.Id;
            foreach (var dup in group.Skip(1)) db.SwimClassifications.Remove(dup); // soft delete
        }
    }

    /// <summary>Installs that predate the System Manager role give it to the first account.</summary>
    private static async Task EnsureSystemManagerAsync(AppDbContext db, CancellationToken ct)
    {
        var role = await db.Roles.FirstAsync(r => r.Title == SystemRoles.SystemManager, ct);
        if (await db.UserRoleAssignments.AnyAsync(a => a.RoleId == role.Id && !a.User.IsDeleted, ct)) return;
        var first = await db.Users.Where(u => !u.IsDeleted && u.IsActive).OrderBy(u => u.Id).Select(u => (int?)u.Id).FirstOrDefaultAsync(ct);
        if (first == null) return;
        db.UserRoleAssignments.Add(new UserRoleAssignment { UserId = first.Value, RoleId = role.Id });
        db.AuditLogs.Add(new AuditLog { UserId = first.Value, Action = "SystemManagerAssignedToFirstUser", EntityType = "User", EntityId = first.Value });
        await db.SaveChangesAsync(ct);
    }
}
