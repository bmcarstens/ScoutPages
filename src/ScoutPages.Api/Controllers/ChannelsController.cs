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
    /// The user's channels with their favorite flag and unread count (messages from others since they last had the
    /// channel open). The Youth Protection Officer can list all channels (?all=true).
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] bool all = false)
    {
        var me = Me.Id;
        var q = db.Channels.AsNoTracking();
        if (!(all && IsYpo)) q = q.Where(c => c.Members.Any(m => m.UserId == me));
        var channels = await q.Select(c => new
        {
            c.Id, c.Name, c.IsDisabled, c.CreatedAt,
            isMember = c.Members.Any(m => m.UserId == me),
            isFavorite = c.Members.Any(m => m.UserId == me && m.IsFavorite),
            lastReadAt = c.Members.Where(m => m.UserId == me).Select(m => m.LastReadAt).FirstOrDefault(),
            unreadCount = c.Messages.Count(msg => msg.UserId != me
                && c.Members.Any(m => m.UserId == me && (m.LastReadAt == null || msg.SentAt > m.LastReadAt))),
            memberCount = c.Members.Count,
            lastMessageAt = c.Messages.Max(m => (DateTime?)m.SentAt),
            lastMessage = c.Messages.OrderByDescending(m => m.SentAt).Select(m => m.User.DisplayName + ": " + m.Message).FirstOrDefault()
        }).ToListAsync();
        return Ok(channels.OrderByDescending(c => c.lastMessageAt ?? c.CreatedAt));
    }

    /// <summary>Total unread messages across the user's channels (for the menu badge).</summary>
    [HttpGet("unread")]
    public async Task<IActionResult> Unread()
    {
        var me = Me.Id;
        // A plain join: a correlated SelectMany needs SQL APPLY, which SQLite lacks.
        var total = await (from m in db.ChannelMembers
                           join msg in db.ChannelMessages on m.ChannelId equals msg.ChannelId
                           where m.UserId == me && msg.UserId != me && (m.LastReadAt == null || msg.SentAt > m.LastReadAt)
                           select msg.Id).CountAsync();
        return Ok(new { total });
    }

    /// <summary>Records that the member has seen everything in the channel up to now.</summary>
    [HttpPost("{id:int}/read")]
    public async Task<IActionResult> MarkRead(int id)
    {
        var member = await db.ChannelMembers.FirstOrDefaultAsync(m => m.ChannelId == id && m.UserId == Me.Id);
        if (member == null) return NoContent(); // oversight viewers aren't tracked
        member.LastReadAt = DateTime.UtcNow;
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

    /// <summary>A channel with its members (and when each last read it). Members and the Youth Protection Officer.</summary>
    [HttpGet("{id:int}")]
    public async Task<IActionResult> Get(int id)
    {
        if (!await access.CanViewChannelAsync(id)) return Forbidden();
        var c = await db.Channels.FirstOrDefaultAsync(c => c.Id == id);
        if (c == null) return NotFound();
        if (await ChannelRules.RefreshAsync(db, c)) await BroadcastStatus(c);
        var members = await db.ChannelMembers.AsNoTracking().Where(m => m.ChannelId == id)
            .Select(m => new { m.UserId, m.User.DisplayName, m.User.UserType, m.User.YptExpiresOn, m.User.IsActive, isDeleted = m.User.IsDeleted, m.AddedAt, m.LastReadAt, m.IsFavorite, m.User.PhotoDocumentId })
            .ToListAsync();
        var isMember = members.Any(m => m.UserId == Me.Id);
        var mine = members.FirstOrDefault(m => m.UserId == Me.Id);
        if (!isMember) await audit.LogAsync("ChannelViewedByYPO", "Channel", id);
        return Ok(new
        {
            c.Id, c.Name, c.IsDisabled, isMember, isFavorite = mine?.IsFavorite ?? false, lastReadAt = mine?.LastReadAt,
            members = members.Select(m => new
            {
                m.UserId, m.DisplayName, m.UserType, m.AddedAt, m.LastReadAt, m.PhotoDocumentId, active = m.IsActive && !m.isDeleted,
                countsAsLeader = m.IsActive && !m.isDeleted && YouthProtection.EffectiveType(m.UserType, m.YptExpiresOn) is UserType.RegisteredLeader or UserType.ExternalRegisteredLeader
            }),
            canAddMembers = isMember || IsYpo,
            canRemoveMembers = isMember || IsYpo,
            canDelete = c.CreatedByUserId == Me.Id || IsYpo,
            canPost = isMember && !c.IsDisabled
        });
    }

    public record CreateChannelRequest(string Name, List<int> MemberIds);

    /// <summary>Any user can create a channel, but it must meet youth protection from the start (see ChannelRules).</summary>
    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateChannelRequest req)
    {
        if (string.IsNullOrWhiteSpace(req.Name)) return Problem400("Channel name is required.");
        var ids = req.MemberIds.Append(Me.Id).Distinct().ToList();
        var users = await db.Users.Where(u => ids.Contains(u.Id) && !u.IsDeleted && u.IsActive && u.ApprovedAt != null).ToListAsync();
        if (!await ChannelRules.QualifiesAsync(db, users)) return Problem400(ChannelRules.Requirement);
        var channel = new Channel { Name = req.Name.Trim(), CreatedByUserId = Me.Id };
        db.Channels.Add(channel);
        await db.SaveChangesAsync();
        foreach (var u in users) db.ChannelMembers.Add(new ChannelMember { ChannelId = channel.Id, UserId = u.Id, AddedByUserId = Me.Id });
        await db.SaveChangesAsync();
        await audit.LogAsync("ChannelCreated", "Channel", channel.Id, string.Join(",", users.Select(u => u.Id)));
        foreach (var u in users)
            await hub.Clients.Group(MessagingHub.UserGroup(u.Id)).SendAsync("channelAdded", new { channelId = channel.Id, channel.Name });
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
        // The chat you already have with exactly these people.
        var existingId = await db.Channels
            .Where(c => c.Members.Count == ids.Count && c.Members.All(m => ids.Contains(m.UserId)))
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

    /// <summary>
    /// Any member (or the Youth Protection Officer) can add people. New members see the full history.
    /// Adding a qualifying adult re-enables a disabled channel.
    /// </summary>
    [HttpPost("{id:int}/members")]
    public async Task<IActionResult> AddMembers(int id, [FromBody] List<int> userIds)
    {
        if (!await access.IsChannelMemberAsync(id) && !IsYpo) return Forbidden();
        var channel = await db.Channels.FirstOrDefaultAsync(c => c.Id == id);
        if (channel == null) return NotFound();
        var existing = await db.ChannelMembers.Where(m => m.ChannelId == id).Select(m => m.UserId).ToListAsync();
        var toAdd = await db.Users.Where(u => userIds.Contains(u.Id) && !existing.Contains(u.Id) && u.IsActive && !u.IsDeleted && u.ApprovedAt != null).ToListAsync();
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
    /// fewer than two adult leaders. The removed member is told and stops receiving the channel's live messages.
    /// </summary>
    [HttpDelete("{id:int}/members/{userId:int}")]
    public async Task<IActionResult> RemoveMember(int id, int userId)
    {
        if (userId != Me.Id && !IsYpo && !await access.IsChannelMemberAsync(id)) return Forbidden();
        var member = await db.ChannelMembers.FirstOrDefaultAsync(m => m.ChannelId == id && m.UserId == userId);
        if (member == null) return NotFound();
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
    /// Deletes a channel for everyone: whoever started it, or the Youth Protection Officer. Its members are told and it
    /// disappears from their lists. Youth protection: the channel and its messages are only marked deleted (kept in the
    /// database, like every deleted record), never erased, and the deletion is in the activity log.
    /// </summary>
    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id)
    {
        var channel = await db.Channels.FirstOrDefaultAsync(c => c.Id == id);
        if (channel == null) return NotFound();
        if (channel.CreatedByUserId != Me.Id && !IsYpo) return Forbidden("Only whoever started this channel, or the Youth Protection Officer, can delete it.");
        var members = await db.ChannelMembers.Where(m => m.ChannelId == id).ToListAsync();
        db.ChannelMembers.RemoveRange(members); // soft delete: no unread counts or reminders for it any more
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

    /// <summary>Channel messages, oldest first, 100 at a time (pass beforeId for older ones).</summary>
    [HttpGet("{id:int}/messages")]
    public async Task<IActionResult> Messages(int id, [FromQuery] int? beforeId, [FromQuery] int take = 100)
    {
        if (!await access.CanViewChannelAsync(id)) return Forbidden();
        var q = db.ChannelMessages.AsNoTracking().Where(m => m.ChannelId == id);
        if (beforeId != null) q = q.Where(m => m.Id < beforeId);
        var list = await q.OrderByDescending(m => m.Id).Take(Math.Clamp(take, 1, 200)).Select(MapExpr).ToListAsync();
        list.Reverse();
        return Ok(list);
    }

    private static readonly System.Linq.Expressions.Expression<Func<ChannelMessage, object>> MapExpr = m => new
    {
        m.Id, m.ChannelId, m.UserId, m.User.DisplayName, m.User.PhotoDocumentId, m.Message, m.SentAt,
        photos = m.Photos.Select(p => p.DocumentId),
        documents = m.Documents.Select(d => new { d.DocumentId, d.Document.FileName, d.Document.Title, d.Document.ContentType })
    };

    public record MessageRequest(string? Message, List<int>? PhotoDocumentIds, List<int>? DocumentIds);

    /// <summary>Posts a Markdown message with optional photo and document attachments. Members only; blocked while the channel lacks two adult leaders.</summary>
    [HttpPost("{id:int}/messages")]
    public async Task<IActionResult> Send(int id, [FromBody] MessageRequest req)
    {
        if (!await access.IsChannelMemberAsync(id)) return Forbidden("Only channel members can post.");
        var channel = await db.Channels.FirstOrDefaultAsync(c => c.Id == id);
        if (channel == null) return NotFound();
        if (await ChannelRules.RefreshAsync(db, channel)) await BroadcastStatus(channel);
        if (channel.IsDisabled)
            return Problem400("This channel is disabled until a second adult leader, or the youth members' guardians, are added (youth protection).");
        if (string.IsNullOrWhiteSpace(req.Message) && (req.PhotoDocumentIds?.Count ?? 0) == 0 && (req.DocumentIds?.Count ?? 0) == 0)
            return Problem400("Message is empty.");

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
        await db.SaveChangesAsync();

        var dto = await db.ChannelMessages.AsNoTracking().Where(m => m.Id == msg.Id).Select(MapExpr).FirstAsync();
        // Live update for anyone with the channel open, plus a pop-up for every member.
        await hub.Clients.Group(MessagingHub.ChannelGroup(id)).SendAsync("message", dto);
        var memberIds = await db.ChannelMembers.Where(m => m.ChannelId == id && m.UserId != Me.Id).Select(m => m.UserId).ToListAsync();
        var preview = msg.Message.Length > 140 ? msg.Message[..140] + "…" : msg.Message;
        await hub.Clients.Groups(memberIds.Select(MessagingHub.UserGroup).ToList())
            .SendAsync("notify", new { channelId = id, channelName = channel.Name, from = Me.User!.DisplayName, preview, messageId = msg.Id });
        return Ok(dto);
    }

    private Task BroadcastStatus(Channel c) =>
        hub.Clients.Group(MessagingHub.ChannelGroup(c.Id)).SendAsync("channelStatus", new { channelId = c.Id, c.IsDisabled });
}
