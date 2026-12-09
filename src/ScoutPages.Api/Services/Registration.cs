using Microsoft.EntityFrameworkCore;
using ScoutPages.Infrastructure.Data;

namespace ScoutPages.Api.Services;

/// <summary>
/// How a unit treats new registrations. By default a User Manager approves each new member before they see members-only
/// pages; a System Manager can choose to approve everyone who registers automatically (Admin > Unit > Sign-in).
/// </summary>
public static class Registration
{
    /// <summary>SiteSettings key: "true" approves new members as soon as they register. Missing (the default) means off.</summary>
    public const string AutoApproveKey = "Members.AutoApprove";

    /// <summary>Whether this unit approves everyone who registers automatically.</summary>
    public static Task<bool> AutoApproveAsync(AppDbContext db) =>
        db.SiteSettings.AsNoTracking().AnyAsync(s => s.Key == AutoApproveKey && s.Value == "true");
}
