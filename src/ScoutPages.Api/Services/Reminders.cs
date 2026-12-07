using System.Text;
using Microsoft.EntityFrameworkCore;
using ScoutPages.Core.Entities;
using ScoutPages.Core.Enums;
using ScoutPages.Core.Models;
using ScoutPages.Infrastructure.Data;

namespace ScoutPages.Api.Services;

/// <summary>
/// Reminder email (Admin > Email > Email notifications): one email per person listing what's still waiting for them and their
/// Scouts: upcoming events they haven't answered, posts they must confirm and haven't, and equipment to return. Scouts'
/// reminders go to their guardians as well (in a pack, instead) under MemberEmails' Youth Protection rules.
/// </summary>
public class Reminders(AppDbContext db, Notifier notifier, MemberEmails memberEmails, AppSettings settings, TenantContext tenant,
    ILogger<Reminders> log)
{
    /// <summary>Posts stop being reminded about this long after they went live.</summary>
    public static readonly TimeSpan PostWindow = TimeSpan.FromDays(60);

    private enum Section { Events, Posts, Equipment }
    private record Item(Section Section, string Line);

    /// <summary>Sends the reminders now and records the time. Returns how many emails went out.</summary>
    public async Task<int> RunAsync(CancellationToken ct = default)
    {
        var s = await NotificationSettings.LoadAsync(db, ct);
        var now = DateTime.UtcNow;
        var users = await db.Users.AsNoTracking().Where(u => u.IsActive && u.ApprovedAt != null)
            .Include(u => u.Rank).Include(u => u.SwimClassification).ToListAsync(ct);
        var items = new Dictionary<int, List<Item>>();
        void Add(int userId, Section section, string line)
        {
            if (!items.TryGetValue(userId, out var list)) items[userId] = list = [];
            list.Add(new(section, line));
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
                foreach (var u in users.Where(u => (p.Audience == UserType.None || (u.UserType & p.Audience) != 0) && !confirmed.Contains((p.Id, u.Id))))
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

        // Who gets each member's reminders, then one email per address with everything for them and their Scouts.
        var withItems = users.Where(u => items.ContainsKey(u.Id)).Select(u => new MemberEmails.Member(u.Id, u.Email, u.DisplayName, u.UserType)).ToList();
        var addressees = await memberEmails.ByMemberAsync(withItems, ct);
        var perAddress = new Dictionary<string, (string Name, List<(Item Item, string? For)> Items)>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in withItems)
            foreach (var a in addressees[m.Id])
            {
                if (!perAddress.TryGetValue(a.Email, out var entry)) perAddress[a.Email] = entry = (a.Name, []);
                var forName = string.Equals(a.Email, m.Email?.Trim(), StringComparison.OrdinalIgnoreCase) ? null : m.DisplayName;
                entry.Items.AddRange(items[m.Id].Select(i => (i, forName)));
            }

        // Each person's own opt-outs (events, posts, equipment) drop those sections from their email.
        var optOuts = await memberEmails.OptOutsAsync(ct);
        static EmailTopic TopicOf(Section s) => s switch { Section.Events => EmailTopic.Events, Section.Posts => EmailTopic.Posts, _ => EmailTopic.Equipment };
        foreach (var email in perAddress.Keys.ToList())
        {
            var off = optOuts.GetValueOrDefault(email);
            perAddress[email].Items.RemoveAll(x => (off & TopicOf(x.Item.Section)) != 0);
            if (perAddress[email].Items.Count == 0) perAddress.Remove(email);
        }

        foreach (var (email, (name, list)) in perAddress)
        {
            var body = new StringBuilder($"Hi {Announcements.Escape(name)},\n\nHere's what's still waiting:\n");
            foreach (var (section, heading) in new[] { (Section.Events, "Events to RSVP to"), (Section.Posts, "Posts to read and confirm"), (Section.Equipment, "Equipment to return") })
            {
                var lines = list.Where(x => x.Item.Section == section).ToList();
                if (lines.Count == 0) continue;
                body.Append($"\n### {heading}\n\n");
                foreach (var (item, forName) in lines) body.Append($"- {item.Line}{(forName == null ? "" : $" · for {Announcements.Escape(forName)}")}\n");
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
        if (s.ReminderDays <= 0 || !(s.RemindEvents || s.RemindPosts || s.RemindEquipment)) return;
        var now = DateTime.UtcNow;
        if (TimeZoneInfo.ConvertTimeFromUtc(now, s.Zone).Hour < SendFromHour) return;
        // A little slack, so "every day" doesn't drift later each day.
        if (await NotificationSettings.LastReminderRunAsync(db, ct) is { } last && now - last < TimeSpan.FromDays(s.ReminderDays) - TimeSpan.FromHours(2)) return;
        await scope.ServiceProvider.GetRequiredService<Reminders>().RunAsync(ct);
    }
}
