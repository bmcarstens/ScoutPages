using Microsoft.EntityFrameworkCore;
using ScoutPages.Core.Entities;
using ScoutPages.Core.Enums;
using ScoutPages.Infrastructure.Data;

namespace ScoutPages.Api.Services;

/// <summary>
/// Youth protection in channels: no youth member is ever in a conversation without two-deep adults. A channel counts when
/// it has two adult leaders (two Unit Registered Leaders, or a Unit Registered Leader and an External Registered Leader),
/// or when every youth member in it has one of their own guardians in it too (a chat started from a member's page adds
/// them; a channel without youth needs neither). Only active, non-deleted member accounts count. The Youth Protection
/// Officer's oversight access does not count (they are not a member).
/// </summary>
public static class ChannelRules
{
    /// <summary>Two adult leaders: two Unit Registered Leaders, or one and an External Registered Leader.</summary>
    public static bool TwoDeepLeaders(IEnumerable<User> members)
    {
        var active = members.Where(u => u.IsActive && !u.IsDeleted).ToList();
        // A leader whose Youth Protection Training has lapsed doesn't count.
        var leaders = active.Count(u => YouthProtection.EffectiveType(u) == UserType.RegisteredLeader);
        var mbc = active.Count(u => YouthProtection.EffectiveType(u) == UserType.ExternalRegisteredLeader);
        return leaders >= 2 || (leaders >= 1 && mbc >= 1);
    }

    /// <summary>Two adult leaders, or each youth member's guardian is in the channel with them.</summary>
    public static async Task<bool> QualifiesAsync(AppDbContext db, IEnumerable<User> members)
    {
        var active = members.Where(u => u.IsActive && !u.IsDeleted).ToList();
        if (TwoDeepLeaders(active)) return true;
        var youth = active.Where(u => u.UserType == UserType.Scout).Select(u => u.Id).ToList();
        if (youth.Count == 0) return true;
        var ids = active.Select(u => u.Id).ToList();
        var withGuardian = await db.UserRelationships.AsNoTracking()
            .Where(r => r.Type == RelationshipType.Guardian && youth.Contains(r.UserId) && ids.Contains(r.RelatedUserId))
            .Select(r => r.UserId).Distinct().ToListAsync();
        return youth.All(withGuardian.Contains);
    }

    /// <summary>What's missing, for error messages.</summary>
    public const string Requirement =
        "Youth protection: a channel with youth members needs two adult leaders (two Unit Registered Leaders, or one and an External Registered Leader), or each youth member's guardian in it with them.";

    /// <summary>Recomputes and stores the channel's disabled flag. Returns true when the flag changed.</summary>
    public static async Task<bool> RefreshAsync(AppDbContext db, Channel channel)
    {
        var members = await db.ChannelMembers.Where(m => m.ChannelId == channel.Id).Select(m => m.User).ToListAsync();
        var disabled = !await QualifiesAsync(db, members);
        if (disabled == channel.IsDisabled) return false;
        channel.IsDisabled = disabled;
        await db.SaveChangesAsync();
        return true;
    }

    /// <summary>Re-checks every channel a user belongs to (after the user is deactivated, reactivated or changes type).</summary>
    public static async Task<List<Channel>> RefreshForUserAsync(AppDbContext db, int userId)
    {
        var channels = await db.ChannelMembers.Where(m => m.UserId == userId).Select(m => m.Channel).ToListAsync();
        var changed = new List<Channel>();
        foreach (var c in channels)
            if (await RefreshAsync(db, c)) changed.Add(c);
        return changed;
    }
}
