using Microsoft.EntityFrameworkCore;
using ScoutPages.Core.Entities;
using ScoutPages.Core.Enums;
using ScoutPages.Infrastructure.Data;

namespace ScoutPages.Api.Services;

/// <summary>
/// The email members get when an event or post goes live: to everyone who can see it, in the unit's template, under the
/// Youth Protection rules of MemberEmails. One that goes live later (a show-on date) waits for ScheduledAnnouncements.
/// </summary>
public class Announcements(AppDbContext db, Notifier notifier, MemberEmails memberEmails, ILogger<Announcements> log)
{
    /// <summary>Emails a newly published event now, or marks it to go out at its show-on date. The caller saves.</summary>
    public async Task EventPublishedAsync(Event ev)
    {
        var s = await NotificationSettings.LoadAsync(db);
        if (!s.AnnounceEvents || ev.IsSample) return;
        if (ev.ShowOn > DateTime.UtcNow) { ev.NotifyPending = true; return; }
        await SendEventAsync(ev, s);
    }

    /// <summary>
    /// Emails a newly published post's audience now, or marks it to go out at its show-on date. The caller saves. Posts
    /// always announce (if the unit has it on); pages only when the author asked.
    /// </summary>
    public async Task PostPublishedAsync(Post post, bool requested)
    {
        var s = await NotificationSettings.LoadAsync(db);
        var announce = post.IsPage ? requested || post.ReadRsvpRequired : s.AnnouncePosts || requested || post.ReadRsvpRequired;
        if (!announce || post.IsSample) return;
        if (post.ShowOn > DateTime.UtcNow) { post.NotifyPending = true; return; }
        await SendPostAsync(post);
    }

    /// <summary>Every member can see a published event.</summary>
    public async Task SendEventAsync(Event ev, NotificationSettings? settings = null)
    {
        var s = settings ?? await NotificationSettings.LoadAsync(db);
        ev.NotifyPending = false;
        var to = await memberEmails.WantingAsync(await memberEmails.ForAsync(await MemberEmails.MembersAsync(db.Users.AsNoTracking())), EmailTopic.Events);
        var when = $"{s.Format(ev.StartDateTime, withZone: true)} to {s.Format(ev.EndDateTime)}";
        var body = $"""
            ## {Escape(ev.Title)}

            **When:** {when}
            {(string.IsNullOrWhiteSpace(ev.Location) ? "" : $"**Where:** {Escape(ev.Location)}\n")}**RSVP by:** {s.Format(ev.EffectiveRsvpBy)}

            {ev.Description?.Trim()}
            """;
        notifier.Send(to.Select(a => a.Email), $"New event: {ev.Title}", body, $"/events/{ev.Id}", markdown: true, actionLabel: "View and RSVP");
        log.LogInformation("Announced event {Id} to {Count} address(es)", ev.Id, to.Count);
    }

    /// <summary>A post goes to its audience (member types; none = everyone).</summary>
    public async Task SendPostAsync(Post post)
    {
        post.NotifyPending = false;
        var audience = post.Audience;
        var members = await MemberEmails.MembersAsync(db.Users.AsNoTracking().Where(u => audience == UserType.None || (u.UserType & audience) != 0));
        var to = await memberEmails.WantingAsync(await memberEmails.ForAsync(members), EmailTopic.Posts);
        var body = $"""
            ## {Escape(post.Title)}
            {(post.ReadRsvpRequired ? "\n**Please read this and confirm you have.**\n" : "")}
            {post.Description.Trim()}
            """;
        var link = post.IsPage ? (post.PageSlug != null ? $"/pages/{post.PageSlug}" : "/") : $"/posts/{post.Id}";
        notifier.Send(to.Select(a => a.Email), (post.ReadRsvpRequired ? "Please read and confirm: " : "") + post.Title, body, link,
            markdown: true, actionLabel: post.ReadRsvpRequired ? "Read and confirm" : "Read it online");
        log.LogInformation("Announced post {Id} to {Count} address(es)", post.Id, to.Count);
    }

    /// <summary>Text typed into a title, shown as typed rather than read as Markdown.</summary>
    public static string Escape(string text) => System.Text.RegularExpressions.Regex.Replace(text.Trim(), @"([\\`*_\[\]#<>!|~])", @"\$1");
}
