using Microsoft.EntityFrameworkCore;
using ScoutPages.Core.Entities;
using ScoutPages.Core.Enums;
using ScoutPages.Infrastructure.Data;

namespace ScoutPages.Api.Services;

/// <summary>
/// Youth protection: a channel must always contain two adult leaders: two Unit Registered Leaders, or a
/// Unit Registered Leader and an External Registered Leader. Only active, non-deleted member accounts count.
/// The Youth Protection Officer's oversight access does not count (they are not a member).
/// </summary>
public static class ChannelRules
{
    public static bool Qualifies(IEnumerable<User> members)
    {
        var active = members.Where(u => u.IsActive && !u.IsDeleted).ToList();
        var leaders = active.Count(u => u.UserType == UserType.RegisteredLeader);
        var mbc = active.Count(u => u.UserType == UserType.ExternalRegisteredLeader);
        return leaders >= 2 || (leaders >= 1 && mbc >= 1);
    }

    /// <summary>Recomputes and stores the channel's disabled flag. Returns true when the flag changed.</summary>
    public static async Task<bool> RefreshAsync(AppDbContext db, Channel channel)
    {
        var members = await db.ChannelMembers.Where(m => m.ChannelId == channel.Id).Select(m => m.User).ToListAsync();
        var disabled = !Qualifies(members);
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
