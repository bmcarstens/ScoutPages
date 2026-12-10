using System.Collections.Concurrent;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using ScoutPages.Api.Services;
using ScoutPages.Infrastructure.Data;

namespace ScoutPages.Api.Hubs;

/// <summary>
/// Real-time channel messages. Each connection joins "user-{id}" for pop-up notifications.
/// Opening a channel joins "channel-{id}" (members and the Youth Protection Officer only).
/// Messages are posted through the REST API, which then broadcasts here.
/// </summary>
[Authorize]
public class MessagingHub(AppDbContext db, CurrentUser cu, AccessService access) : Hub
{
    public static string UserGroup(int id) => $"user-{id}";
    public static string ChannelGroup(int id) => $"channel-{id}";

    /// <summary>Open connections and their users (this server only), so a removed member can be cut off.</summary>
    private static readonly ConcurrentDictionary<string, int> ConnectionUsers = new();

    /// <summary>Drops a removed member's open connections from the channel so they stop receiving its messages.</summary>
    public static async Task RemoveUserFromChannelAsync(IHubContext<MessagingHub> hub, int userId, int channelId)
    {
        foreach (var (connectionId, uid) in ConnectionUsers)
            if (uid == userId) await hub.Groups.RemoveFromGroupAsync(connectionId, ChannelGroup(channelId));
    }

    private async Task<bool> EnsureUserAsync() =>
        cu.IsAuthenticated || await cu.LoadAsync(Context.User!, db);

    public override async Task OnConnectedAsync()
    {
        if (!await EnsureUserAsync()) { Context.Abort(); return; }
        await Groups.AddToGroupAsync(Context.ConnectionId, UserGroup(cu.Id));
        ConnectionUsers[Context.ConnectionId] = cu.Id;
        await base.OnConnectedAsync();
    }

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        ConnectionUsers.TryRemove(Context.ConnectionId, out _);
        return base.OnDisconnectedAsync(exception);
    }

    /// <summary>
    /// Starts receiving a channel's live messages. The channel must be one of this unit's (the database's unit filter
    /// decides): group names use the channel's id alone, and a Youth Protection Officer may view any channel of their own
    /// unit, so without this check one unit's officer could listen to another unit's channels by guessing ids.
    /// </summary>
    public async Task JoinChannel(int channelId)
    {
        if (!await EnsureUserAsync() || !await db.Channels.AnyAsync(c => c.Id == channelId) || !await access.CanViewChannelAsync(channelId))
            throw new HubException("Not allowed.");
        await Groups.AddToGroupAsync(Context.ConnectionId, ChannelGroup(channelId));
    }

    public Task LeaveChannel(int channelId) => Groups.RemoveFromGroupAsync(Context.ConnectionId, ChannelGroup(channelId));
}
