using System.Text;
using Microsoft.EntityFrameworkCore;
using ScoutPages.Core.Entities;
using ScoutPages.Core.Enums;
using ScoutPages.Core.Models;
using ScoutPages.Infrastructure.Data;

namespace ScoutPages.Api.Services;

/// <summary>
/// Reminder email (Admin > Email > Email notifications): one email per person listing what's still waiting for them and their
/// Scouts: upcoming events they haven't answered, posts they must confirm and haven't, equipment to return, and messages
/// they haven't seen. A Scout with their own (confirmed) email gets theirs with their guardians copied (Notifier); otherwise
/// (a Cub Scout, or no email) their items go into their guardians' reminders, under MemberEmails' Youth Protection rules.
/// </summary>
public class Reminders(AppDbContext db, Notifier notifier, MemberEmails memberEmails, AppSettings settings, TenantContext tenant,
    BrandingStore branding, ILogger<Reminders> log)
{
    /// <summary>Posts stop being reminded about this long after they went live.</summary>
    public static readonly TimeSpan PostWindow = TimeSpan.FromDays(60);
    /// <summary>Unread messages shown per conversation (the latest), and how long a message is quoted.</summary>
    public const int MessagesShown = 3, MessageQuoteLength = 140;
    /// <summary>Unread messages older than this are counted but not quoted.</summary>
    public static readonly TimeSpan MessageQuoteWindow = TimeSpan.FromDays(30);

    private enum Section { Events, Posts, Equipment, Messages }
    /// <param name="Detail">Indented lines under the item (quoted messages).</param>
    private record Item(Section Section, string Line, string? Detail = null);

    /// <summary>Sends the reminders now and records the time. Returns how many emails went out.</summary>
    public async Task<int> RunAsync(CancellationToken ct = default)
    {
        var s = await NotificationSettings.LoadAsync(db, ct);
        var now = DateTime.UtcNow;
        var users = await db.Users.AsNoTracking().Where(u => u.IsActive && u.ApprovedAt != null)
            .Include(u => u.Rank).Include(u => u.SwimClassification).ToListAsync(ct);
        var items = new Dictionary<int, List<Item>>();
        void Add(int userId, Section section, string line, string? detail = null)
        {
            if (!items.TryGetValue(userId, out var list)) items[userId] = list = [];
            list.Add(new(section, line, detail));
        }

        if (s.RemindEvents)
        {
            var events = await db.Events.AsNoTracking()
                .Where(e => e.IsPublished && (e.ShowOn == null || e.ShowOn <= now) && e.StartDateTime > now && (e.RsvpBy ?? e.EndDateTime) > now)
                .Include(e => e.Units).ThenInclude(u => u.Unit).Include(e => e.MinRank).Include(e => e.SwimClassification)
                .OrderBy(e => e.StartDateTime).ToListAsync(ct);
            var ids = events.Select(e => e.Id).ToList();
            var answered = (await db.EventRsvps.AsNoTracking().Where(r => r.IsCurrent && ids.Contains(r.EventId))
                .Select(r => new { r.EventId, r.UserId }).ToListAsync(ct)).Select(r => (r.EventId, r.UserId)).ToHashSet();
            foreach (var ev in events)
                foreach (var u in users.Where(u => !answered.Contains((ev.Id, u.Id)) && EventLogic.CheckEligibility(ev, u).Errors.Count == 0))
                    Add(u.Id, Section.Events, $"[{Announcements.Escape(ev.Title)}]({Link($"/events/{ev.Id}")}) · {s.Format(ev.StartDateTime)} · RSVP by {s.Format(ev.EffectiveRsvpBy)}");
        }

        if (s.RemindPosts)
        {
            var since = now - PostWindow;
            var posts = await db.Posts.AsNoTracking()
                .Where(p => p.ReadRsvpRequired && p.IsPublished && (p.ShowOn == null || p.ShowOn <= now) && (p.HideAfter == null || p.HideAfter > now)
                            && (p.ShowOn ?? p.PublishedAt) >= since)
                .OrderBy(p => p.ShowOn ?? p.PublishedAt).Select(p => new { p.Id, p.Title, p.Audience, p.IsPage, p.PageSlug }).ToListAsync(ct);
            var ids = posts.Select(p => p.Id).ToList();
            var confirmed = (await db.PostRsvps.AsNoTracking().Where(r => ids.Contains(r.PostId)).Select(r => new { r.PostId, r.UserId }).ToListAsync(ct))
                .Select(r => (r.PostId, r.UserId)).ToHashSet();
            foreach (var p in posts)
            {
                var path = p.IsPage ? (p.PageSlug != null ? $"/pages/{p.PageSlug}" : "/") : $"/posts/{p.Id}";
                foreach (var u in users.Where(u => YouthProtection.IsOfTypes(u, p.Audience) && !confirmed.Contains((p.Id, u.Id))))
                    Add(u.Id, Section.Posts, $"[{Announcements.Escape(p.Title)}]({Link(path)})");
            }
        }

        if (s.RemindEquipment)
        {
            // Event gear once the event is over; other gear once it's been out for a reminder period.
            var outSince = now - TimeSpan.FromDays(Math.Max(1, s.ReminderDays));
            var checkouts = await db.EquipmentCheckouts.AsNoTracking()
                .Where(c => c.CheckinDate == null && (c.EventId != null ? c.Event!.EndDateTime < now : c.CheckoutDate <= outSince))
                .OrderBy(c => c.CheckoutDate)
                .Select(c => new { c.UserId, c.Equipment.Title, c.Equipment.AssetTag, c.CheckoutDate, eventTitle = c.Event != null ? c.Event.Title : null })
                .ToListAsync(ct);
            foreach (var c in checkouts)
                Add(c.UserId, Section.Equipment, $"**{Announcements.Escape(c.Title)}**{(string.IsNullOrWhiteSpace(c.AssetTag) ? "" : $" (#{Announcements.Escape(c.AssetTag)})")}"
                    + $" · checked out {s.Format(c.CheckoutDate)}{(c.eventTitle == null ? "" : $" for {Announcements.Escape(c.eventTitle)}")}");
        }

        var brand = branding.For(tenant.OrganizationId);
        if (s.RemindMessages && brand.MessagingEnabled)
        {
            // Messages from others since the member last had the conversation open (what the unread badge counts).
            var allowed = users.Where(u => brand.MessagingFor(u.UserType)).Select(u => u.Id).ToHashSet();
            var unread = from m in db.ChannelMembers.AsNoTracking()
                         join msg in db.ChannelMessages.AsNoTracking() on m.ChannelId equals msg.ChannelId
                         where msg.UserId != m.UserId && msg.RemovedAt == null && (m.LastReadAt == null || msg.SentAt > m.LastReadAt)
                         select new { m.UserId, m.ChannelId, msg.SentAt, Sender = msg.User.DisplayName, msg.Message };
            var counts = await unread.GroupBy(x => new { x.UserId, x.ChannelId })
                .Select(g => new { g.Key.UserId, g.Key.ChannelId, Count = g.Count(), Latest = g.Max(x => x.SentAt) }).ToListAsync(ct);
            counts = counts.Where(c => allowed.Contains(c.UserId)).ToList();
            if (counts.Count > 0)
            {
                var channelIds = counts.Select(c => c.ChannelId).Distinct().ToList();
                var names = await db.Channels.AsNoTracking().Where(c => channelIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Name, ct);
                var quoteSince = now - MessageQuoteWindow;
                var quoted = (await unread.Where(x => x.SentAt >= quoteSince).ToListAsync(ct))
                    .ToLookup(x => (x.UserId, x.ChannelId));
                foreach (var c in counts.OrderByDescending(c => c.Latest))
                {
                    var detail = new StringBuilder();
                    foreach (var q in quoted[(c.UserId, c.ChannelId)].OrderByDescending(x => x.SentAt).Take(MessagesShown).Reverse())
                        detail.Append($"    - **{Announcements.Escape(q.Sender)}** ({s.Format(q.SentAt)}): {Quote(q.Message)}\n");
                    Add(c.UserId, Section.Messages,
                        $"[{Announcements.Escape(names.GetValueOrDefault(c.ChannelId, "Conversation"))}]({Link($"/channels/{c.ChannelId}")}) · {Plural(c.Count, "unread message")}",
                        detail.Length == 0 ? null : detail.ToString());
                }
            }
        }

        // Who gets each member's reminders, then one email per address with everything for them and their Scouts.
        var withItems = users.Where(u => items.ContainsKey(u.Id))
            .Select(u => new MemberEmails.Member(u.Id, u.EmailConfirmed ? u.Email : null, u.DisplayName, u.UserType)).ToList();
        var addressees = await memberEmails.ByMemberAsync(withItems, ct);
        var perAddress = new Dictionary<string, (string Name, List<(Item Item, string? For)> Items)>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in withItems)
        {
            // A Scout emailed themselves: their guardians are copied on that email rather than getting the items again.
            var own = addressees[m.Id].Where(a => string.Equals(a.Email, m.Email?.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
            var to = m.UserType == UserType.Scout && own.Count > 0 ? own : addressees[m.Id];
            foreach (var a in to)
            {
                if (!perAddress.TryGetValue(a.Email, out var entry)) perAddress[a.Email] = entry = (a.Name, []);
                var forName = string.Equals(a.Email, m.Email?.Trim(), StringComparison.OrdinalIgnoreCase) ? null : m.DisplayName;
                entry.Items.AddRange(items[m.Id].Select(i => (i, forName)));
            }
        }

        // Each person's own opt-outs (events, posts, equipment) drop those sections from their email.
        var optOuts = await memberEmails.OptOutsAsync(ct);
        static EmailTopic TopicOf(Section s) => s switch
        {
            Section.Events => EmailTopic.Events, Section.Posts => EmailTopic.Posts, Section.Messages => EmailTopic.Messages, _ => EmailTopic.Equipment
        };
        foreach (var email in perAddress.Keys.ToList())
        {
            var off = optOuts.GetValueOrDefault(email);
            perAddress[email].Items.RemoveAll(x => (off & TopicOf(x.Item.Section)) != 0);
            if (perAddress[email].Items.Count == 0) perAddress.Remove(email);
        }

        foreach (var (email, (name, list)) in perAddress)
        {
            var body = new StringBuilder($"Hi {Announcements.Escape(name)},\n\nHere's what's still waiting:\n");
            foreach (var (section, heading) in new[] { (Section.Messages, "Messages you haven't seen"), (Section.Events, "Events to RSVP to"),
                         (Section.Posts, "Posts to read and confirm"), (Section.Equipment, "Equipment to return") })
            {
                var lines = list.Where(x => x.Item.Section == section).ToList();
                if (lines.Count == 0) continue;
                body.Append($"\n### {heading}\n\n");
                foreach (var (item, forName) in lines)
                    body.Append($"- {item.Line}{(forName == null ? "" : $" · for {Announcements.Escape(forName)}")}\n{item.Detail}");
            }
            body.Append($"\n_You'll get this reminder every {Plural(s.ReminderDays, "day")} while something is waiting._");
            notifier.Send([email], $"Reminder: {Plural(list.Count, "thing")} waiting for you", body.ToString(), "/", markdown: true);
        }

        await BrandingStore.SetAsync(db, NotificationSettings.LastReminderKey, now.ToString("o"));
        await db.SaveChangesAsync(ct);
        log.LogInformation("Sent {Count} reminder email(s) in {Unit}", perAddress.Count, tenant.Org?.Slug);
        return perAddress.Count;
    }

    private string Link(string path) => OrgDirectory.Link(settings, tenant.Org, path);

    /// <summary>A message on one line, shortened, as literal text.</summary>
    private static string Quote(string message)
    {
        var line = System.Text.RegularExpressions.Regex.Replace(message ?? "", @"\s+", " ").Trim();
        if (line.Length == 0) return "_(a photo or file)_";
        return Announcements.Escape(line.Length > MessageQuoteLength ? line[..MessageQuoteLength].TrimEnd() + "…" : line);
    }
    private static string Plural(int n, string word) => $"{n} {word}{(n == 1 ? "" : "s")}";
}

/// <summary>
/// Sends each unit's reminders every few days (its Email notifications setting), in the morning of the unit's time zone
/// (8 AM or later). Checks every 10 minutes.
/// </summary>
public class ReminderService(IServiceScopeFactory scopes, OrgDirectory orgs, ILogger<ReminderService> log) : BackgroundService
{
    public const int SendFromHour = 8;

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(10));
        do
        {
            foreach (var org in orgs.All)
            {
                try { await RunIfDueAsync(org, ct); }
                catch (Exception ex) when (ex is not OperationCanceledException) { log.LogError(ex, "Reminders failed for {Unit}", org.Slug); }
            }
        } while (await timer.WaitForNextTickAsync(ct));
    }

    private async Task RunIfDueAsync(OrgInfo org, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(org);
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var s = await NotificationSettings.LoadAsync(db, ct);
        if (!s.RemindersOn) return;
        var now = DateTime.UtcNow;
        if (TimeZoneInfo.ConvertTimeFromUtc(now, s.Zone).Hour < SendFromHour) return;
        // A little slack, so "every day" doesn't drift later each day.
        if (await NotificationSettings.LastReminderRunAsync(db, ct) is { } last && now - last < TimeSpan.FromDays(s.ReminderDays) - TimeSpan.FromHours(2)) return;
        await scope.ServiceProvider.GetRequiredService<Reminders>().RunAsync(ct);
    }
}
