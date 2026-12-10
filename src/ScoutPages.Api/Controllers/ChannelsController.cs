using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using ScoutPages.Api.Hubs;
using ScoutPages.Api.Services;
using ScoutPages.Core.Entities;
using ScoutPages.Core.Enums;
using ScoutPages.Infrastructure.Data;

namespace ScoutPages.Api.Controllers;

[Authorize, Route("api/channels")]
public class ChannelsController(AppDbContext db, AccessService access, Audit audit, IHubContext<MessagingHub> hub) : ApiControllerBase
{
    private bool IsYpo => Me.Has(SystemRoles.YouthProtectionOfficer);

    /// <summary>
    /// The user's channels with their favorite flag, unread count (messages from others since they last had the channel
    /// open) and whether someone @mentioned them there since. The Youth Protection Officer can list all channels (?all=true).
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] bool all = false)
    {
        await SyncMyGroupsAsync();
        var me = Me.Id;
        var q = db.Channels.AsNoTracking();
        if (!(all && IsYpo)) q = q.Where(c => c.Members.Any(m => m.UserId == me));
        var channels = await q.Select(c => new
        {
            c.Id, c.Name, c.IsDisabled, c.CreatedAt,
            isMember = c.Members.Any(m => m.UserId == me),
            isFavorite = c.Members.Any(m => m.UserId == me && m.IsFavorite),
            mentioned = c.Members.Any(m => m.UserId == me && m.MentionedAt != null),
            lastReadAt = c.Members.Where(m => m.UserId == me).Select(m => m.LastReadAt).FirstOrDefault(),
            unreadCount = c.Messages.Count(msg => msg.UserId != me && msg.RemovedAt == null
                && c.Members.Any(m => m.UserId == me && (m.LastReadAt == null || msg.SentAt > m.LastReadAt))),
            memberCount = c.Members.Count,
            groups = c.Groups.Count,
            lastMessageAt = c.Messages.Max(m => (DateTime?)m.SentAt),
            lastMessage = c.Messages.OrderByDescending(m => m.SentAt)
                .Select(m => m.User.DisplayName + ": " + (m.RemovedAt == null ? m.Message : "(message deleted)")).FirstOrDefault()
        }).ToListAsync();
        return Ok(channels.OrderByDescending(c => c.lastMessageAt ?? c.CreatedAt));
    }

    /// <summary>Total unread messages across the user's channels, and how many channels @mention them (for the menu badge).</summary>
    [HttpGet("unread")]
    public async Task<IActionResult> Unread()
    {
        await SyncMyGroupsAsync();
        var me = Me.Id;
        // A plain join: a correlated SelectMany needs SQL APPLY, which SQLite lacks.
        var total = await (from m in db.ChannelMembers
                           join msg in db.ChannelMessages on m.ChannelId equals msg.ChannelId
                           where m.UserId == me && msg.UserId != me && msg.RemovedAt == null && (m.LastReadAt == null || msg.SentAt > m.LastReadAt)
                           select msg.Id).CountAsync();
        var mentions = await db.ChannelMembers.CountAsync(m => m.UserId == me && m.MentionedAt != null);
        return Ok(new { total, mentions });
    }

    /// <summary>Joins or leaves the signed-in member's den/patrol and member-type channels (see ChannelGroups).</summary>
    private async Task SyncMyGroupsAsync()
    {
        var (joined, left) = await ChannelGroups.SyncForUserAsync(db, Me.Id);
        foreach (var c in joined.Concat(left))
        {
            if (await ChannelRules.RefreshAsync(db, c)) await BroadcastStatus(c);
            await hub.Clients.Group(MessagingHub.ChannelGroup(c.Id)).SendAsync("membersChanged", new { channelId = c.Id });
        }
        foreach (var c in left) await MessagingHub.RemoveUserFromChannelAsync(hub, Me.Id, c.Id);
    }

    /// <summary>Brings a channel's den/patrol and member-type members up to date, and tells whoever joined or left.</summary>
    private async Task SyncGroupsAsync(Channel channel)
    {
        var (added, removed) = await ChannelGroups.SyncAsync(db, channel.Id, Me.Id);
        if (added.Count == 0 && removed.Count == 0) return;
        if (await ChannelRules.RefreshAsync(db, channel)) await BroadcastStatus(channel);
        foreach (var id in added)
            await hub.Clients.Group(MessagingHub.UserGroup(id)).SendAsync("channelAdded", new { channelId = channel.Id, channel.Name });
        foreach (var id in removed)
        {
            await MessagingHub.RemoveUserFromChannelAsync(hub, id, channel.Id);
            await hub.Clients.Group(MessagingHub.UserGroup(id)).SendAsync("channelRemoved", new { channelId = channel.Id, channel.Name, by = Me.User!.DisplayName });
        }
        await hub.Clients.Group(MessagingHub.ChannelGroup(channel.Id)).SendAsync("membersChanged", new { channelId = channel.Id });
    }

    /// <summary>Records that the member has seen everything in the channel up to now (and any @mention of them).</summary>
    [HttpPost("{id:int}/read")]
    public async Task<IActionResult> MarkRead(int id)
    {
        var member = await db.ChannelMembers.FirstOrDefaultAsync(m => m.ChannelId == id && m.UserId == Me.Id);
        if (member == null) return NoContent(); // oversight viewers aren't tracked
        member.LastReadAt = DateTime.UtcNow;
        member.MentionedAt = null;
        await db.SaveChangesAsync();
        return NoContent();
    }

    public record FavoriteRequest(bool Favorite);

    /// <summary>Stars or un-stars a channel for the signed-in member.</summary>
    [HttpPut("{id:int}/favorite")]
    public async Task<IActionResult> SetFavorite(int id, [FromBody] FavoriteRequest req)
    {
        var member = await db.ChannelMembers.FirstOrDefaultAsync(m => m.ChannelId == id && m.UserId == Me.Id);
        if (member == null) return Forbidden("Only channel members can favorite a channel.");
        member.IsFavorite = req.Favorite;
        await db.SaveChangesAsync();
        return NoContent();
    }

    /// <summary>
    /// A channel with its members (and when each last read it, and whether they're in it by name or through a group) and
    /// its groups. Members and the Youth Protection Officer.
    /// </summary>
    [HttpGet("{id:int}")]
    public async Task<IActionResult> Get(int id)
    {
        if (!await access.CanViewChannelAsync(id)) return Forbidden();
        var c = await db.Channels.FirstOrDefaultAsync(c => c.Id == id);
        if (c == null) return NotFound();
        await SyncGroupsAsync(c);
        if (await ChannelRules.RefreshAsync(db, c)) await BroadcastStatus(c);
        var members = await db.ChannelMembers.AsNoTracking().Where(m => m.ChannelId == id)
            .Select(m => new { m.UserId, m.User.DisplayName, m.User.UserType, m.User.YptExpiresOn, m.User.IsActive, isDeleted = m.User.IsDeleted, m.AddedAt, m.LastReadAt, m.IsFavorite, m.User.PhotoDocumentId, m.ViaGroup })
            .ToListAsync();
        var groups = await GroupsAsync(id);
        var isMember = members.Any(m => m.UserId == Me.Id);
        var mine = members.FirstOrDefault(m => m.UserId == Me.Id);
        if (!isMember) await audit.LogAsync("ChannelViewedByYPO", "Channel", id);
        return Ok(new
        {
            c.Id, c.Name, c.IsDisabled, isMember, isFavorite = mine?.IsFavorite ?? false, lastReadAt = mine?.LastReadAt,
            members = members.Select(m => new
            {
                m.UserId, m.DisplayName, m.UserType, m.AddedAt, m.LastReadAt, m.PhotoDocumentId, active = m.IsActive && !m.isDeleted, m.ViaGroup,
                countsAsLeader = m.IsActive && !m.isDeleted && YouthProtection.EffectiveType(m.UserType, m.YptExpiresOn) is UserType.RegisteredLeader or UserType.ExternalRegisteredLeader
            }),
            groups,
            canAddMembers = isMember || IsYpo,
            canRemoveMembers = isMember || IsYpo,
            canRename = isMember || IsYpo,
            // Dens/patrols and member types: only Youth Protection Officers add or remove them.
            canManageGroups = IsYpo,
            // A channel with groups: only Youth Protection Officers delete it.
            canDelete = IsYpo || (c.CreatedByUserId == Me.Id && groups.Count == 0),
            canPost = isMember && !c.IsDisabled,
            isYpo = IsYpo,
        });
    }

    public record GroupView(int Id, int? UnitId, UserType UserType, string Label);

    private async Task<List<GroupView>> GroupsAsync(int channelId) =>
        (await db.ChannelGroups.AsNoTracking().Where(g => g.ChannelId == channelId)
            .Select(g => new { g, unit = g.Unit == null ? null : g.Unit.Name }).ToListAsync())
        .Select(x => new GroupView(x.g.Id, x.g.UnitId, x.g.UserType, ChannelGroups.Label(x.g, x.unit))).OrderBy(g => g.Label).ToList();

    /// <summary>A den/patrol (UnitId) or one member type (UserType).</summary>
    public record GroupRequest(int? UnitId, UserType UserType);

    private async Task<string?> GroupProblemAsync(GroupRequest g)
    {
        if (g.UnitId is int unitId)
            return await db.Units.AnyAsync(u => u.Id == unitId) ? null : "That den or patrol wasn't found.";
        return g.UserType is UserType.Scout or UserType.UnitAdult or UserType.RegisteredLeader or UserType.ExternalRegisteredLeader or UserType.ExternalAdult
            ? null : "Choose a den/patrol or one member type.";
    }

    public record CreateChannelRequest(string Name, List<int>? MemberIds, List<GroupRequest>? Groups = null);

    /// <summary>The longest message, the most files on one message, and the most members added in one request.</summary>
    private const int MaxMessage = 20000, MaxAttachments = 50, MaxMembersPerRequest = 500;

    /// <summary>
    /// Any user can create a channel, but it must meet youth protection from the start (see ChannelRules). Youth
    /// Protection Officers can also put whole dens/patrols or member types in it (Groups).
    /// </summary>
    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateChannelRequest req)
    {
        if (string.IsNullOrWhiteSpace(req.Name)) return Problem400("Channel name is required.");
        var groups = req.Groups ?? [];
        if (groups.Count > 0 && !IsYpo) return Forbidden("Only Youth Protection Officers can add a den, patrol or member type to a channel.");
        foreach (var g in groups) if (await GroupProblemAsync(g) is { } problem) return Problem400(problem);
        if ((req.MemberIds?.Count ?? 0) > MaxMembersPerRequest || groups.Count > MaxMembersPerRequest)
            return Problem400($"Add at most {MaxMembersPerRequest} members at a time.");
        var ids = (req.MemberIds ?? []).Append(Me.Id).Distinct().ToList();
        var users = await db.Users.Where(u => ids.Contains(u.Id) && !u.IsDeleted && u.IsActive && u.ApprovedAt != null).ToListAsync();
        // Everyone the groups bring in counts toward youth protection too.
        var unitIds = groups.Where(g => g.UnitId != null).Select(g => g.UnitId!.Value).ToList();
        var types = groups.Where(g => g.UnitId == null).Aggregate(UserType.None, (t, g) => t | g.UserType);
        var fromGroups = groups.Count == 0 ? [] : await db.Users
            .Where(u => u.IsActive && !u.IsDeleted && u.ApprovedAt != null && !u.IsContactOnly && !ids.Contains(u.Id)
                        && ((u.UnitId != null && unitIds.Contains(u.UnitId.Value)) || (u.UserType & types) != 0)).ToListAsync();
        if (!await ChannelRules.QualifiesAsync(db, users.Concat(fromGroups))) return Problem400(ChannelRules.Requirement);
        var channel = new Channel { Name = req.Name.Trim(), CreatedByUserId = Me.Id };
        db.Channels.Add(channel);
        await db.SaveChangesAsync();
        foreach (var u in users) db.ChannelMembers.Add(new ChannelMember { ChannelId = channel.Id, UserId = u.Id, AddedByUserId = Me.Id });
        foreach (var g in groups.DistinctBy(g => (g.UnitId, g.UnitId == null ? g.UserType : UserType.None)))
            db.ChannelGroups.Add(new ChannelGroup { ChannelId = channel.Id, UnitId = g.UnitId, UserType = g.UnitId == null ? g.UserType : UserType.None, AddedByUserId = Me.Id });
        await db.SaveChangesAsync();
        var (added, _) = await ChannelGroups.SyncAsync(db, channel.Id, Me.Id);
        await ChannelRules.RefreshAsync(db, channel);
        await audit.LogAsync("ChannelCreated", "Channel", channel.Id, string.Join(",", users.Select(u => u.Id))
            + (groups.Count > 0 ? $"; groups {string.Join(",", groups.Select(g => g.UnitId is int u ? $"unit {u}" : g.UserType.ToString()))}" : ""));
        foreach (var uid in users.Select(u => u.Id).Concat(added).Distinct())
            await hub.Clients.Group(MessagingHub.UserGroup(uid)).SendAsync("channelAdded", new { channelId = channel.Id, channel.Name });
        return Ok(new { channel.Id });
    }

    /// <summary>
    /// Starts a chat with a member (from their profile), or opens the one you already have with exactly the same people.
    /// Youth protection: every youth member in it (them, or you) brings their guardians, so no youth is in a conversation
    /// without a parent or guardian. Refused when a youth member has no guardian here and there aren't two adult leaders.
    /// </summary>
    [HttpPost("direct/{userId:int}")]
    public async Task<IActionResult> Direct(int userId)
    {
        if (userId == Me.Id) return Problem400("Choose someone else to chat with.");
        var other = await db.Users.FirstOrDefaultAsync(u => u.Id == userId && !u.IsDeleted && u.IsActive && u.ApprovedAt != null);
        if (other == null) return NotFound();
        var me = await db.Users.FirstAsync(u => u.Id == Me.Id);
        var youth = new[] { me, other }.Where(u => u.UserType == UserType.Scout).Select(u => u.Id).ToList();
        var links = youth.Count == 0 ? [] : await db.UserRelationships
            .Where(r => r.Type == RelationshipType.Guardian && youth.Contains(r.UserId)
                        && r.RelatedUser.IsActive && !r.RelatedUser.IsDeleted && r.RelatedUser.ApprovedAt != null)
            .Select(r => new { r.UserId, Guardian = r.RelatedUser }).ToListAsync();
        var guardians = links.Select(l => l.Guardian).DistinctBy(g => g.Id).ToList();
        var people = new[] { me, other }.Concat(guardians).DistinctBy(u => u.Id).ToList();
        if (!await ChannelRules.QualifiesAsync(db, people))
        {
            var missing = new[] { me, other }.Where(u => u.UserType == UserType.Scout && links.All(l => l.UserId != u.Id)).ToList();
            return Problem400($"Youth protection: {string.Join(" and ", missing.Select(u => u.Id == Me.Id ? "you" : u.DisplayName))} "
                + $"{(missing.Count > 1 || missing.Any(u => u.Id == Me.Id) ? "need" : "needs")} a guardian linked here before a chat can start. Ask a User Manager to add one.");
        }
        var ids = people.Select(u => u.Id).ToList();
        // The chat you already have with exactly these people (not a den/patrol or member-type channel).
        var existingId = await db.Channels
            .Where(c => !c.Groups.Any() && c.Members.Count == ids.Count && c.Members.All(m => ids.Contains(m.UserId)))
            .OrderByDescending(c => c.CreatedAt).Select(c => (int?)c.Id).FirstOrDefaultAsync();
        if (existingId is int found) return Ok(new { id = found, existing = true });

        var names = new[] { me, other }.Select(u => u.DisplayName).Concat(guardians.Where(g => g.Id != me.Id && g.Id != other.Id).Select(g => g.DisplayName));
        var name = string.Join(", ", names);
        if (name.Length > 200) name = name[..197] + "…";
        var channel = new Channel { Name = name, CreatedByUserId = Me.Id };
        db.Channels.Add(channel);
        await db.SaveChangesAsync();
        foreach (var u in people) db.ChannelMembers.Add(new ChannelMember { ChannelId = channel.Id, UserId = u.Id, AddedByUserId = Me.Id });
        await db.SaveChangesAsync();
        await audit.LogAsync("ChannelCreated", "Channel", channel.Id, $"chat with {userId}; members {string.Join(",", ids)}");
        foreach (var u in people)
            await hub.Clients.Group(MessagingHub.UserGroup(u.Id)).SendAsync("channelAdded", new { channelId = channel.Id, channel.Name });
        return Ok(new { id = channel.Id, existing = false });
    }

    public record RenameRequest(string Name);

    /// <summary>Renames a channel: any member, or the Youth Protection Officer. The old and new names go in the activity log.</summary>
    [HttpPut("{id:int}/name")]
    public async Task<IActionResult> Rename(int id, [FromBody] RenameRequest req)
    {
        if (!await access.IsChannelMemberAsync(id) && !IsYpo) return Forbidden();
        var name = req.Name?.Trim() ?? "";
        if (name.Length == 0) return Problem400("Channel name is required.");
        if (name.Length > 200) return Problem400("A channel name can be at most 200 characters.");
        var channel = await db.Channels.FirstOrDefaultAsync(c => c.Id == id);
        if (channel == null) return NotFound();
        if (channel.Name == name) return NoContent();
        var old = channel.Name;
        channel.Name = name;
        await db.SaveChangesAsync();
        await audit.LogAsync("ChannelRenamed", "Channel", id, $"{old} → {name}");
        await hub.Clients.Group(MessagingHub.ChannelGroup(id)).SendAsync("membersChanged", new { channelId = id });
        return NoContent();
    }

    /// <summary>
    /// Youth Protection Officer: puts a whole den/patrol or member type in the channel. Its members join now, and members
    /// who join the den/patrol or become that type later join too. Youth protection is re-checked (the channel is
    /// disabled until it has two adult leaders or each youth member's guardian).
    /// </summary>
    [HttpPost("{id:int}/groups")]
    public async Task<IActionResult> AddGroup(int id, [FromBody] GroupRequest req)
    {
        if (!IsYpo) return Forbidden("Only Youth Protection Officers can add a den, patrol or member type to a channel.");
        var channel = await db.Channels.FirstOrDefaultAsync(c => c.Id == id);
        if (channel == null) return NotFound();
        if (await GroupProblemAsync(req) is { } problem) return Problem400(problem);
        var type = req.UnitId == null ? req.UserType : UserType.None;
        if (await db.ChannelGroups.AnyAsync(g => g.ChannelId == id && g.UnitId == req.UnitId && g.UserType == type)) return NoContent();
        db.ChannelGroups.Add(new ChannelGroup { ChannelId = id, UnitId = req.UnitId, UserType = type, AddedByUserId = Me.Id });
        await db.SaveChangesAsync();
        await audit.LogAsync("ChannelGroupAdded", "Channel", id, req.UnitId is int u ? $"unit {u}" : type.ToString());
        await SyncGroupsAsync(channel);
        await hub.Clients.Group(MessagingHub.ChannelGroup(id)).SendAsync("membersChanged", new { channelId = id });
        return NoContent();
    }

    /// <summary>
    /// Youth Protection Officer: takes a den/patrol or member type out of the channel. Members who were only in it
    /// through that group leave it; members added by name stay. Refused if it would leave a youth member without two
    /// adult leaders or their guardian.
    /// </summary>
    [HttpDelete("{id:int}/groups/{groupId:int}")]
    public async Task<IActionResult> RemoveGroup(int id, int groupId)
    {
        if (!IsYpo) return Forbidden("Only Youth Protection Officers can remove a den, patrol or member type from a channel.");
        var channel = await db.Channels.FirstOrDefaultAsync(c => c.Id == id);
        if (channel == null) return NotFound();
        var group = await db.ChannelGroups.FirstOrDefaultAsync(g => g.Id == groupId && g.ChannelId == id);
        if (group == null) return NotFound();
        // Who would be left: everyone added by name, plus members of the other groups.
        var others = await db.ChannelGroups.Where(g => g.ChannelId == id && g.Id != groupId).ToListAsync();
        var remaining = (await db.ChannelMembers.Where(m => m.ChannelId == id).Select(m => new { m.ViaGroup, m.User }).ToListAsync())
            .Where(m => !m.ViaGroup || ChannelGroups.Matches(others, m.User.UnitId, m.User.UserType)).Select(m => m.User).ToList();
        if (!channel.IsDisabled && !await ChannelRules.QualifiesAsync(db, remaining))
            return Problem400("Youth protection: removing this group would leave a youth member without two adult leaders or their guardian. Add someone first.");
        db.ChannelGroups.Remove(group); // soft delete
        await db.SaveChangesAsync();
        await audit.LogAsync("ChannelGroupRemoved", "Channel", id, group.UnitId is int u ? $"unit {u}" : group.UserType.ToString());
        await SyncGroupsAsync(channel);
        await hub.Clients.Group(MessagingHub.ChannelGroup(id)).SendAsync("membersChanged", new { channelId = id });
        return NoContent();
    }

    /// <summary>
    /// Any member (or the Youth Protection Officer) can add people. New members see the full history.
    /// Adding a qualifying adult re-enables a disabled channel. Someone already in it through a group is then in it by name.
    /// </summary>
    [HttpPost("{id:int}/members")]
    public async Task<IActionResult> AddMembers(int id, [FromBody] List<int> userIds)
    {
        if (!await access.IsChannelMemberAsync(id) && !IsYpo) return Forbidden();
        var channel = await db.Channels.FirstOrDefaultAsync(c => c.Id == id);
        if (channel == null) return NotFound();
        userIds ??= [];
        if (userIds.Count > MaxMembersPerRequest) return Problem400($"Add at most {MaxMembersPerRequest} members at a time.");
        var existing = await db.ChannelMembers.Where(m => m.ChannelId == id).ToListAsync();
        foreach (var m in existing.Where(m => m.ViaGroup && userIds.Contains(m.UserId))) m.ViaGroup = false;
        var existingIds = existing.Select(m => m.UserId).ToList();
        var toAdd = await db.Users.Where(u => userIds.Contains(u.Id) && !existingIds.Contains(u.Id) && u.IsActive && !u.IsDeleted && u.ApprovedAt != null).ToListAsync();
        foreach (var u in toAdd) db.ChannelMembers.Add(new ChannelMember { ChannelId = id, UserId = u.Id, AddedByUserId = Me.Id });
        await db.SaveChangesAsync();
        await audit.LogAsync("ChannelMembersAdded", "Channel", id, string.Join(",", toAdd.Select(u => u.Id)));
        if (await ChannelRules.RefreshAsync(db, channel)) await BroadcastStatus(channel);
        foreach (var u in toAdd)
            await hub.Clients.Group(MessagingHub.UserGroup(u.Id)).SendAsync("channelAdded", new { channelId = id, channel.Name });
        await hub.Clients.Group(MessagingHub.ChannelGroup(id)).SendAsync("membersChanged", new { channelId = id });
        return NoContent();
    }

    /// <summary>
    /// Leave (self), or remove someone else (any member, or the Youth Protection Officer). Blocked if it would leave
    /// fewer than two adult leaders, and for anyone in it through a den/patrol or member type (a Youth Protection Officer
    /// removes the group instead). The removed member is told and stops receiving the channel's live messages.
    /// </summary>
    [HttpDelete("{id:int}/members/{userId:int}")]
    public async Task<IActionResult> RemoveMember(int id, int userId)
    {
        if (userId != Me.Id && !IsYpo && !await access.IsChannelMemberAsync(id)) return Forbidden();
        var member = await db.ChannelMembers.Include(m => m.User).FirstOrDefaultAsync(m => m.ChannelId == id && m.UserId == userId);
        if (member == null) return NotFound();
        var groups = await db.ChannelGroups.Include(g => g.Unit).Where(g => g.ChannelId == id).ToListAsync();
        if (groups.FirstOrDefault(g => ChannelGroups.Matches([g], member.User.UnitId, member.User.UserType)) is { } via)
            return Problem400($"{(userId == Me.Id ? "You're" : member.User.DisplayName + " is")} in this channel as part of {ChannelGroups.Label(via, via.Unit?.Name)}. "
                + "Only a Youth Protection Officer can change that, by removing the group.");
        var remaining = await db.ChannelMembers.Where(m => m.ChannelId == id && m.UserId != userId).Select(m => m.User).ToListAsync();
        var channel = await db.Channels.FirstAsync(c => c.Id == id);
        if (!channel.IsDisabled && !await ChannelRules.QualifiesAsync(db, remaining))
            return Problem400("Youth protection: removing this member would leave a youth member without two adult leaders or their guardian. Add someone first.");
        db.ChannelMembers.Remove(member); // soft delete
        await db.SaveChangesAsync();
        await audit.LogAsync(userId == Me.Id ? "ChannelLeft" : "ChannelMemberRemoved", "Channel", id, userId.ToString());
        if (await ChannelRules.RefreshAsync(db, channel)) await BroadcastStatus(channel);
        // The Youth Protection Officer keeps oversight access, so only cut off everyone else.
        if (!await db.UserRoleAssignments.AnyAsync(r => r.UserId == userId && r.Role.Title == SystemRoles.YouthProtectionOfficer))
            await MessagingHub.RemoveUserFromChannelAsync(hub, userId, id);
        await hub.Clients.Group(MessagingHub.ChannelGroup(id)).SendAsync("membersChanged", new { channelId = id });
        if (userId != Me.Id)
            await hub.Clients.Group(MessagingHub.UserGroup(userId)).SendAsync("channelRemoved", new { channelId = id, channel.Name, by = Me.User!.DisplayName });
        return NoContent();
    }

    /// <summary>
    /// Deletes a channel for everyone: whoever started it, or the Youth Protection Officer (only the officer when it has
    /// a den/patrol or member type in it). Its members are told and it disappears from their lists. Youth protection: the
    /// channel and its messages are only marked deleted (kept in the database, like every deleted record), never erased,
    /// and the deletion is in the activity log.
    /// </summary>
    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id)
    {
        var channel = await db.Channels.FirstOrDefaultAsync(c => c.Id == id);
        if (channel == null) return NotFound();
        var groups = await db.ChannelGroups.Where(g => g.ChannelId == id).ToListAsync();
        if (!IsYpo && groups.Count > 0) return Forbidden("A channel with a den, patrol or member type in it can only be deleted by a Youth Protection Officer.");
        if (channel.CreatedByUserId != Me.Id && !IsYpo) return Forbidden("Only whoever started this channel, or the Youth Protection Officer, can delete it.");
        var members = await db.ChannelMembers.Where(m => m.ChannelId == id).ToListAsync();
        db.ChannelMembers.RemoveRange(members); // soft delete: no unread counts or reminders for it any more
        db.ChannelGroups.RemoveRange(groups); // soft delete
        db.Channels.Remove(channel); // soft delete
        await db.SaveChangesAsync();
        await audit.LogAsync("ChannelDeleted", "Channel", id, $"{channel.Name}; members {string.Join(",", members.Select(m => m.UserId))}");
        foreach (var m in members.Where(m => m.UserId != Me.Id))
            await hub.Clients.Group(MessagingHub.UserGroup(m.UserId))
                .SendAsync("channelRemoved", new { channelId = id, channel.Name, by = Me.User!.DisplayName, deleted = true });
        await hub.Clients.Group(MessagingHub.ChannelGroup(id)).SendAsync("channelRemoved", new { channelId = id, channel.Name, by = Me.User!.DisplayName, deleted = true });
        foreach (var m in members) await MessagingHub.RemoveUserFromChannelAsync(hub, m.UserId, id);
        return NoContent();
    }

    // ───────────── Messages ─────────────

    public record DocumentView(int DocumentId, string FileName, string? Title, string ContentType);
    public record MessageView(int Id, int ChannelId, int UserId, string DisplayName, int? PhotoDocumentId, string Message, DateTime SentAt,
        DateTime? EditedAt, DateTime? RemovedAt, string? RemovedBy, List<int> Photos, List<DocumentView> Documents);

    private IQueryable<MessageView> MessageViews(IQueryable<ChannelMessage> q) => q.Select(m => new MessageView(
        m.Id, m.ChannelId, m.UserId, m.User.DisplayName, m.User.PhotoDocumentId, m.Message, m.SentAt, m.EditedAt, m.RemovedAt,
        m.RemovedBy == null ? null : m.RemovedBy.DisplayName,
        m.Photos.Select(p => p.DocumentId).ToList(),
        m.Documents.Select(d => new DocumentView(d.DocumentId, d.Document.FileName, d.Document.Title, d.Document.ContentType)).ToList()));

    /// <summary>
    /// A message marked deleted shows only that it was deleted (and by whom); the Youth Protection Officer still sees what
    /// it said, for youth protection records.
    /// </summary>
    private static MessageView Shown(MessageView m, bool ypo) =>
        m.RemovedAt == null || ypo ? m : m with { Message = "", Photos = [], Documents = [] };

    /// <summary>Channel messages, oldest first, 100 at a time (pass beforeId for older ones).</summary>
    [HttpGet("{id:int}/messages")]
    public async Task<IActionResult> Messages(int id, [FromQuery] int? beforeId, [FromQuery] int take = 100)
    {
        if (!await access.CanViewChannelAsync(id)) return Forbidden();
        var q = db.ChannelMessages.AsNoTracking().Where(m => m.ChannelId == id);
        if (beforeId != null) q = q.Where(m => m.Id < beforeId);
        var list = await MessageViews(q.OrderByDescending(m => m.Id).Take(Math.Clamp(take, 1, 200))).ToListAsync();
        list.Reverse();
        var ypo = IsYpo;
        return Ok(list.Select(m => Shown(m, ypo)));
    }

    public record MessageRequest(string? Message, List<int>? PhotoDocumentIds, List<int>? DocumentIds, List<int>? MentionUserIds = null);

    /// <summary>
    /// Posts a Markdown message with optional photo and document attachments. Members only; blocked while the channel
    /// lacks two adult leaders. MentionUserIds: members @mentioned in it, whose channel is marked important until they
    /// open it.
    /// </summary>
    [HttpPost("{id:int}/messages")]
    public async Task<IActionResult> Send(int id, [FromBody] MessageRequest req)
    {
        if (!await access.IsChannelMemberAsync(id)) return Forbidden("Only channel members can post.");
        var channel = await db.Channels.FirstOrDefaultAsync(c => c.Id == id);
        if (channel == null) return NotFound();
        await SyncGroupsAsync(channel);
        if (await ChannelRules.RefreshAsync(db, channel)) await BroadcastStatus(channel);
        if (channel.IsDisabled)
            return Problem400("This channel is disabled until a second adult leader, or the youth members' guardians, are added (youth protection).");
        if (string.IsNullOrWhiteSpace(req.Message) && (req.PhotoDocumentIds?.Count ?? 0) == 0 && (req.DocumentIds?.Count ?? 0) == 0)
            return Problem400("Message is empty.");
        if (req.Message?.Trim().Length > MaxMessage) return Problem400($"A message can be at most {MaxMessage} characters.");
        if ((req.PhotoDocumentIds?.Count ?? 0) + (req.DocumentIds?.Count ?? 0) > MaxAttachments) return Problem400($"Attach at most {MaxAttachments} files.");

        var msg = new ChannelMessage { ChannelId = id, UserId = Me.Id, Message = req.Message?.Trim() ?? "" };
        foreach (var did in (req.PhotoDocumentIds ?? []).Concat(req.DocumentIds ?? []).Distinct())
        {
            var doc = await db.Documents.FindAsync(did);
            if (doc == null || doc.IsHealth || !await access.CanViewDocumentAsync(doc)) return Problem400("Attachment not found.");
        }
        foreach (var pid in (req.PhotoDocumentIds ?? []).Distinct()) msg.Photos.Add(new ChannelMessagePhoto { DocumentId = pid });
        foreach (var did in (req.DocumentIds ?? []).Distinct()) msg.Documents.Add(new ChannelMessageDocument { DocumentId = did });
        db.ChannelMessages.Add(msg);
        // Posting means the sender has seen the channel.
        (await db.ChannelMembers.FirstAsync(m => m.ChannelId == id && m.UserId == Me.Id)).LastReadAt = msg.SentAt;
        var mentioned = await MarkMentionsAsync(id, req.MentionUserIds, msg.SentAt);
        await db.SaveChangesAsync();

        var dto = await MessageViews(db.ChannelMessages.AsNoTracking().Where(m => m.Id == msg.Id)).FirstAsync();
        // Live update for anyone with the channel open, plus a pop-up for every member (marked for those @mentioned).
        await hub.Clients.Group(MessagingHub.ChannelGroup(id)).SendAsync("message", dto);
        var memberIds = await db.ChannelMembers.Where(m => m.ChannelId == id && m.UserId != Me.Id).Select(m => m.UserId).ToListAsync();
        var preview = msg.Message.Length > 140 ? msg.Message[..140] + "…" : msg.Message;
        var others = memberIds.Except(mentioned).ToList();
        if (others.Count > 0)
            await hub.Clients.Groups(others.Select(MessagingHub.UserGroup).ToList())
                .SendAsync("notify", new { channelId = id, channelName = channel.Name, from = Me.User!.DisplayName, preview, messageId = msg.Id });
        if (mentioned.Count > 0)
            await hub.Clients.Groups(mentioned.Select(MessagingHub.UserGroup).ToList())
                .SendAsync("notify", new { channelId = id, channelName = channel.Name, from = Me.User!.DisplayName, preview, messageId = msg.Id, mention = true });
        return Ok(dto);
    }

    /// <summary>
    /// Flags the channel as important for the members @mentioned. Only other active members of this channel can be
    /// mentioned; anyone else in the list is ignored. Returns the members flagged.
    /// </summary>
    private async Task<List<int>> MarkMentionsAsync(int channelId, List<int>? userIds, DateTime at)
    {
        var ids = (userIds ?? []).Where(u => u != Me.Id).Distinct().ToList();
        if (ids.Count == 0) return [];
        var rows = await db.ChannelMembers.Where(m => m.ChannelId == channelId && ids.Contains(m.UserId)
            && m.User.IsActive && !m.User.IsDeleted).ToListAsync();
        foreach (var r in rows) r.MentionedAt = at;
        return rows.Select(r => r.UserId).ToList();
    }

    public record EditMessageRequest(string? Message, List<int>? MentionUserIds = null);

    /// <summary>
    /// The sender changes the text of their message (attachments stay as they are). The earlier text is kept for youth
    /// protection, and the message shows that it was edited. Not once it's marked deleted, or while the channel is disabled.
    /// </summary>
    [HttpPut("{id:int}/messages/{messageId:int}")]
    public async Task<IActionResult> Edit(int id, int messageId, [FromBody] EditMessageRequest req)
    {
        var msg = await db.ChannelMessages.Include(m => m.Photos).Include(m => m.Documents).FirstOrDefaultAsync(m => m.Id == messageId && m.ChannelId == id);
        if (msg == null) return NotFound();
        if (msg.UserId != Me.Id || !await access.IsChannelMemberAsync(id)) return Forbidden("You can only edit your own messages.");
        if (msg.RemovedAt != null) return Problem400("This message was deleted.");
        var channel = await db.Channels.FirstAsync(c => c.Id == id);
        if (channel.IsDisabled) return Problem400("This channel is disabled until a second adult leader, or the youth members' guardians, are added (youth protection).");
        var text = req.Message?.Trim() ?? "";
        if (text.Length == 0 && msg.Photos.Count == 0 && msg.Documents.Count == 0) return Problem400("Message is empty. Delete it instead.");
        if (text.Length > MaxMessage) return Problem400($"A message can be at most {MaxMessage} characters.");
        if (text == msg.Message) return Ok(await ViewAsync(messageId));
        db.ChannelMessageEdits.Add(new ChannelMessageEdit { ChannelMessageId = msg.Id, PreviousMessage = msg.Message });
        msg.Message = text;
        msg.EditedAt = DateTime.UtcNow;
        var mentioned = await MarkMentionsAsync(id, req.MentionUserIds, msg.EditedAt.Value);
        await db.SaveChangesAsync();
        await audit.LogAsync("ChannelMessageEdited", "ChannelMessage", messageId, $"channel {id}");
        var dto = await ViewAsync(messageId);
        await hub.Clients.Group(MessagingHub.ChannelGroup(id)).SendAsync("messageUpdated", dto);
        if (mentioned.Count > 0)
        {
            var preview = text.Length > 140 ? text[..140] + "…" : text;
            await hub.Clients.Groups(mentioned.Select(MessagingHub.UserGroup).ToList())
                .SendAsync("notify", new { channelId = id, channelName = channel.Name, from = Me.User!.DisplayName, preview, messageId, mention = true });
        }
        return Ok(dto);
    }

    /// <summary>
    /// Marks a message deleted: its sender, or a Youth Protection Officer. Members then see only that it was deleted; the
    /// message itself is kept and Youth Protection Officers can still read it.
    /// </summary>
    [HttpDelete("{id:int}/messages/{messageId:int}")]
    public async Task<IActionResult> Remove(int id, int messageId)
    {
        var msg = await db.ChannelMessages.FirstOrDefaultAsync(m => m.Id == messageId && m.ChannelId == id);
        if (msg == null) return NotFound();
        var own = msg.UserId == Me.Id && await access.IsChannelMemberAsync(id);
        if (!own && !IsYpo) return Forbidden("Only the sender or a Youth Protection Officer can delete a message.");
        if (msg.RemovedAt != null) return NoContent();
        msg.RemovedAt = DateTime.UtcNow;
        msg.RemovedByUserId = Me.Id;
        await db.SaveChangesAsync();
        await audit.LogAsync("ChannelMessageDeleted", "ChannelMessage", messageId, $"channel {id}{(own ? "" : "; by Youth Protection Officer")}");
        await hub.Clients.Group(MessagingHub.ChannelGroup(id)).SendAsync("messageUpdated", Shown(await ViewAsync(messageId), false));
        return NoContent();
    }

    /// <summary>A message's earlier text, newest first: its sender and Youth Protection Officers.</summary>
    [HttpGet("{id:int}/messages/{messageId:int}/history")]
    public async Task<IActionResult> History(int id, int messageId)
    {
        var msg = await db.ChannelMessages.AsNoTracking().FirstOrDefaultAsync(m => m.Id == messageId && m.ChannelId == id);
        if (msg == null) return NotFound();
        if (!IsYpo && !(msg.UserId == Me.Id && msg.RemovedAt == null && await access.IsChannelMemberAsync(id))) return Forbidden();
        return Ok(await db.ChannelMessageEdits.AsNoTracking().Where(e => e.ChannelMessageId == messageId).OrderByDescending(e => e.EditedAt)
            .Select(e => new { e.PreviousMessage, e.EditedAt }).ToListAsync());
    }

    private Task<MessageView> ViewAsync(int messageId) =>
        MessageViews(db.ChannelMessages.AsNoTracking().Where(m => m.Id == messageId)).FirstAsync();

    private Task BroadcastStatus(Channel c) =>
        hub.Clients.Group(MessagingHub.ChannelGroup(c.Id)).SendAsync("channelStatus", new { channelId = c.Id, c.IsDisabled });
}
