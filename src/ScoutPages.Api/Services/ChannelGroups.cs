using Microsoft.EntityFrameworkCore;
using ScoutPages.Core.Entities;
using ScoutPages.Core.Enums;
using ScoutPages.Infrastructure.Data;

namespace ScoutPages.Api.Services;

/// <summary>
/// Channels whose members include whole dens/patrols or member types (<see cref="ChannelGroup"/>). The group's members
/// are kept as ordinary channel members marked ViaGroup, so unread counts, favorites and youth protection work as for
/// anyone added by name. They're brought up to date when the channel is opened or posted to, when a member's channel
/// list or unread count is read, and when a member changes (type, den/patrol, deactivated, approved).
/// </summary>
public static class ChannelGroups
{
    /// <summary>Who can be in a group: active, approved members (not emergency-contact-only accounts).</summary>
    private static IQueryable<User> Eligible(AppDbContext db) =>
        db.Users.Where(u => u.IsActive && !u.IsDeleted && u.ApprovedAt != null && !u.IsContactOnly);

    /// <summary>The group as people see it: "Eagle Patrol" or "Youth (all)".</summary>
    public static string Label(ChannelGroup g, string? unitName) =>
        g.UnitId != null ? unitName ?? "Den/patrol" : $"{UserTypes.Label(g.UserType)} (all)";

    /// <summary>Whether a member belongs to any of the groups.</summary>
    public static bool Matches(IEnumerable<ChannelGroup> groups, int? unitId, UserType type) =>
        groups.Any(g => g.UnitId != null ? g.UnitId == unitId : (g.UserType & type) != 0);

    /// <summary>
    /// Brings a channel's group members up to date: adds members of its groups, and removes members who are only in it
    /// through a group they've left. Returns the ids added and removed (to tell them).
    /// </summary>
    public static async Task<(List<int> Added, List<int> Removed)> SyncAsync(AppDbContext db, int channelId, int byUserId)
    {
        var groups = await db.ChannelGroups.Where(g => g.ChannelId == channelId).ToListAsync();
        var members = await db.ChannelMembers.Where(m => m.ChannelId == channelId).ToListAsync();
        var unitIds = groups.Where(g => g.UnitId != null).Select(g => g.UnitId!.Value).ToList();
        var types = groups.Where(g => g.UnitId == null).Aggregate(UserType.None, (t, g) => t | g.UserType);
        var wanted = groups.Count == 0 ? [] : await Eligible(db)
            .Where(u => (u.UnitId != null && unitIds.Contains(u.UnitId.Value)) || (u.UserType & types) != 0)
            .Select(u => u.Id).ToListAsync();
        var added = new List<int>();
        foreach (var id in wanted.Where(id => members.All(m => m.UserId != id)))
        {
            db.ChannelMembers.Add(new ChannelMember { ChannelId = channelId, UserId = id, AddedByUserId = byUserId, ViaGroup = true });
            added.Add(id);
        }
        var removed = members.Where(m => m.ViaGroup && !wanted.Contains(m.UserId)).ToList();
        db.ChannelMembers.RemoveRange(removed); // soft delete
        if (added.Count > 0 || removed.Count > 0) await db.SaveChangesAsync();
        return (added, removed.Select(m => m.UserId).ToList());
    }

    /// <summary>
    /// Brings one member's group channels up to date: joins the channels whose groups they're in, and leaves the ones
    /// they're only in through a group they've left. Returns the channels joined and left.
    /// </summary>
    public static async Task<(List<Channel> Joined, List<Channel> Left)> SyncForUserAsync(AppDbContext db, int userId)
    {
        var joined = new List<Channel>(); var left = new List<Channel>();
        var groups = await db.ChannelGroups.Include(g => g.Channel).ToListAsync();
        if (groups.Count == 0) return (joined, left);
        var user = await Eligible(db).Where(u => u.Id == userId).Select(u => new { u.UnitId, u.UserType }).FirstOrDefaultAsync();
        var mine = await db.ChannelMembers.Where(m => m.UserId == userId).ToListAsync();
        foreach (var byChannel in groups.GroupBy(g => g.ChannelId))
        {
            var inGroup = user != null && Matches(byChannel, user.UnitId, user.UserType);
            var row = mine.FirstOrDefault(m => m.ChannelId == byChannel.Key);
            if (inGroup && row == null)
            {
                db.ChannelMembers.Add(new ChannelMember { ChannelId = byChannel.Key, UserId = userId, AddedByUserId = userId, ViaGroup = true });
                joined.Add(byChannel.First().Channel);
            }
            else if (!inGroup && row is { ViaGroup: true })
            {
                db.ChannelMembers.Remove(row); // soft delete
                left.Add(byChannel.First().Channel);
            }
        }
        if (joined.Count > 0 || left.Count > 0) await db.SaveChangesAsync();
        return (joined, left);
    }
}
