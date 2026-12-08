using ScoutPages.Core.Entities;
using ScoutPages.Core.Enums;

namespace ScoutPages.Api.Services;

/// <summary>
/// Youth Protection Training (YPT). A registered leader (unit or external) whose training has lapsed is treated as a Unit
/// Adult everywhere: their own access (CurrentUser.Type and roles), two-deep leadership counts, audiences, event RSVPs and
/// event positions. An unknown expiration (null) changes nothing. Training is valid through its expiration day.
/// </summary>
public static class YouthProtection
{
    /// <summary>Member types YPT applies to.</summary>
    public const UserType LeaderTypes = UserType.RegisteredLeader | UserType.ExternalRegisteredLeader;
    /// <summary>How long before it expires training shows as "expiring".</summary>
    public const int ExpiringDays = 60;

    public static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    public static bool Lapsed(UserType type, DateOnly? expiresOn) =>
        (type & LeaderTypes) != 0 && expiresOn is { } d && d < Today;

    public static bool Lapsed(User u) => Lapsed(u.UserType, u.YptExpiresOn);

    /// <summary>The member type the member has access as.</summary>
    public static UserType EffectiveType(UserType type, DateOnly? expiresOn) => Lapsed(type, expiresOn) ? UserType.UnitAdult : type;

    public static UserType EffectiveType(User u) => EffectiveType(u.UserType, u.YptExpiresOn);

    /// <summary>"current", "expiring", "expired", or "unknown" (no date).</summary>
    public static string Status(DateOnly? expiresOn)
    {
        if (expiresOn is not { } d) return "unknown";
        var today = Today;
        if (d < today) return "expired";
        return d <= today.AddDays(ExpiringDays) ? "expiring" : "current";
    }

    /// <summary>Members who count as one of these types (a lapsed leader counts as a Unit Adult only). Translates to SQL.</summary>
    public static IQueryable<User> OfTypes(this IQueryable<User> q, UserType types)
    {
        if (types == UserType.None) return q;
        var today = Today;
        var asAdult = (types & UserType.UnitAdult) != 0;
        return q.Where(u => (u.UserType & LeaderTypes) != 0 && u.YptExpiresOn != null && u.YptExpiresOn < today
            ? asAdult
            : (u.UserType & types) != 0);
    }

    /// <summary>In-memory version of OfTypes (None means everyone).</summary>
    public static bool IsOfTypes(User u, UserType types) => types == UserType.None || (EffectiveType(u) & types) != 0;
}
