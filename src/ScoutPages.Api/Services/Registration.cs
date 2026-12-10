using Microsoft.EntityFrameworkCore;
using ScoutPages.Core.Enums;
using ScoutPages.Infrastructure.Data;

namespace ScoutPages.Api.Services;

/// <summary>
/// How a unit treats new registrations. By default a User Manager approves each new member before they see members-only
/// pages; a System Manager can choose to approve new youth, Unit Adults and External Adults automatically (Admin > Unit >
/// Sign-in). Registered leaders (of the unit or external) always wait for a User Manager, unless a User Manager's or System
/// Manager's invitation (which chose their type) approves them.
/// </summary>
public static class Registration
{
    /// <summary>SiteSettings key: "true" approves new members as soon as they register. Missing (the default) means off.</summary>
    public const string AutoApproveKey = "Members.AutoApprove";

    /// <summary>The member types the unit's automatic approval covers: youth, Unit Adults and External Adults.</summary>
    public static bool AutoApprovable(UserType t) => t is UserType.Scout or UserType.UnitAdult or UserType.ExternalAdult;

    /// <summary>Whether this unit approves new members automatically (only those of AutoApprovable types).</summary>
    public static Task<bool> AutoApproveAsync(AppDbContext db) =>
        db.SiteSettings.AsNoTracking().AnyAsync(s => s.Key == AutoApproveKey && s.Value == "true");
}
