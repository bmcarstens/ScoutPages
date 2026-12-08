using System.Security.Cryptography;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ScoutPages.Api.Services;
using ScoutPages.Core.Entities;
using ScoutPages.Core.Enums;
using ScoutPages.Core.Models;
using ScoutPages.Infrastructure.Data;

namespace ScoutPages.Api.Controllers;

/// <summary>
/// Calendar feeds in iCalendar (.ics) format, for Outlook, Google Calendar, Apple Calendar and other calendar apps.
/// Each member has their own feed (the events that apply to them and their youth members, with their responses), at an
/// address with a secret token (calendar apps can't sign in); resetting the token stops the old address. A member who's
/// deactivated gets only public events there. Each unit also has a public feed of its public events.
/// </summary>
[Route("api/calendar")]
public class CalendarController(AppDbContext db, AppSettings settings, OrgDirectory orgs, BrandingStore branding, Audit audit, AccessService access) : ApiControllerBase
{
    /// <summary>Events in a feed: everything from 90 days ago on.</summary>
    private static readonly TimeSpan History = TimeSpan.FromDays(90);

    private static string NewToken() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>The member whose feed is asked for: yourself, or (userId) a youth member you're a guardian of. Null when not allowed.</summary>
    private async Task<User?> FeedOwnerAsync(int? userId)
    {
        if (!Me.IsApproved) return null;
        var id = userId ?? Me.Id;
        if (id != Me.Id && !await access.IsGuardianOfAsync(Me.Id, id)) return null;
        return await db.Users.FirstOrDefaultAsync(u => u.Id == id && u.IsActive && !u.IsDeleted);
    }

    /// <summary>
    /// Signed in: your private feed's token (made the first time it's asked for). With userId, the feed of a youth member
    /// you're a guardian of.
    /// </summary>
    [Authorize, HttpGet("token")]
    public async Task<IActionResult> Token([FromQuery] int? userId = null)
    {
        if (await FeedOwnerAsync(userId) is not { } owner) return Forbidden();
        if (owner.CalendarToken == null)
        {
            owner.CalendarToken = NewToken();
            await db.SaveChangesAsync();
        }
        return Ok(new { token = owner.CalendarToken, unit = Tenant.Require.Slug, owner.DisplayName });
    }

    /// <summary>
    /// Signed in: a new token for your private feed (or, with userId, your youth member's); calendars using the old address
    /// stop updating.
    /// </summary>
    [Authorize, HttpPost("token/reset")]
    public async Task<IActionResult> ResetToken([FromQuery] int? userId = null)
    {
        if (await FeedOwnerAsync(userId) is not { } owner) return Forbidden();
        owner.CalendarToken = NewToken();
        await db.SaveChangesAsync();
        await audit.LogAsync("CalendarFeedReset", "User", owner.Id, owner.Id == Me.Id ? null : $"by guardian {Me.Id}");
        return Ok(new { token = owner.CalendarToken });
    }

    /// <summary>
    /// Public (the token is the key): a member's own feed, named for them. The events that apply to them and the youth
    /// members they're a guardian of (asking for their member types, or that one of them responded to or holds a position
    /// at); published and past their show-on date, from 90 days ago on. Each title starts with the member's own response
    /// ([Yes], [No], [Want to], [Interested], or [No response] when the event asks for their member type), and the
    /// description lists the response of everyone in the family the event is for, and their event positions. A member who's deactivated, removed or not yet approved gets only the public events.
    /// </summary>
    [HttpGet("feed/{token}.ics")]
    public async Task<IActionResult> Feed(string token)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > 64) return NotFound();
        string[] anyUnitEvenRemoved = [QueryFilters.Tenant, QueryFilters.SoftDelete];
        var user = await db.Users.IgnoreQueryFilters(anyUnitEvenRemoved).AsNoTracking().FirstOrDefaultAsync(u => u.CalendarToken == token);
        if (user == null || orgs.ById(user.OrganizationId) is not { } org) return NotFound();
        // The feed is the member's unit, whatever the address says.
        Tenant.Set(org);
        var unitName = branding.For(org.Id).SiteName;
        if (!user.IsActive || user.IsDeleted || user.ApprovedAt == null)
            return Calendar(org, $"{unitName} (public)", await EventsAsync(publicOnly: true));

        var family = await db.UserRelationships.Where(r => r.Type == RelationshipType.Guardian && r.RelatedUserId == user.Id)
            .Select(r => r.UserId).ToListAsync();
        family.Add(user.Id);
        var people = await db.Users.AsNoTracking().Where(u => family.Contains(u.Id) && u.IsActive)
            .Select(u => new { u.Id, u.DisplayName, u.UserType, u.YptExpiresOn }).ToListAsync();
        var types = people.Aggregate(UserType.None, (t, p) => t | YouthProtection.EffectiveType(p.UserType, p.YptExpiresOn));
        var now = DateTime.UtcNow; var since = now - History;
        var events = await db.Events.AsNoTracking()
            .Where(e => e.IsPublished && (e.ShowOn == null || e.ShowOn <= now) && e.EndDateTime >= since
                        && (e.RsvpUserTypes == UserType.None || (e.RsvpUserTypes & types) != 0
                            || e.Rsvps.Any(r => r.IsCurrent && family.Contains(r.UserId))
                            || db.EventAssignments.Any(a => a.EventId == e.Id && family.Contains(a.UserId))))
            .OrderBy(e => e.StartDateTime).Take(1000)
            .Select(e => new
            {
                e.Id, e.Title, e.Location, e.Description, e.StartDateTime, e.EndDateTime, e.CreatedAt, e.UpdatedAt, rsvpUserTypes = e.RsvpUserTypes,
                rsvps = e.Rsvps.Where(r => r.IsCurrent && family.Contains(r.UserId)).Select(r => new { r.UserId, r.Status, r.UpdatedAt, r.CreatedAt }).ToList(),
            }).ToListAsync();
        var ids = events.Select(e => e.Id).ToList();
        var positions = await db.EventAssignments.AsNoTracking().Where(a => ids.Contains(a.EventId) && family.Contains(a.UserId))
            .Select(a => new { a.EventId, a.UserId, a.PositionType.Title }).ToListAsync();

        // Names, not "You": a guardian may subscribe to their youth member's feed too.
        string Who(int id) => people.FirstOrDefault(p => p.Id == id)?.DisplayName ?? "";
        bool AsksFor(UserType eventTypes, UserType t) => eventTypes == UserType.None || (eventTypes & t) != 0;
        var items = events.Select(e =>
        {
            // Everyone in the family the event is for (or who answered anyway), the owner first, with their response.
            var lines = people.OrderBy(p => p.Id != user.Id).ThenBy(p => p.DisplayName)
                .Where(p => AsksFor(e.rsvpUserTypes, YouthProtection.EffectiveType(p.UserType, p.YptExpiresOn)) || e.rsvps.Any(r => r.UserId == p.Id))
                .Select(p => e.rsvps.FirstOrDefault(r => r.UserId == p.Id) is { } r
                    ? $"{p.DisplayName}: {RsvpLabel(r.Status)}" : $"{p.DisplayName}: No response")
                .Concat(positions.Where(p => p.EventId == e.Id).Select(p => $"{Who(p.UserId)}: {p.Title}")).ToList();
            // The owner's own response starts the title.
            var own = e.rsvps.FirstOrDefault(r => r.UserId == user.Id);
            var prefix = own != null ? $"[{RsvpLabel(own.Status)}] " : AsksFor(e.rsvpUserTypes, user.UserType) ? "[No response] " : "";
            var changed = e.rsvps.Select(r => r.UpdatedAt ?? r.CreatedAt).Append(e.UpdatedAt ?? e.CreatedAt).Max();
            return new CalendarEvent(e.Id, prefix + e.Title, e.Location, e.Description, e.StartDateTime, e.EndDateTime,
                changed, lines.Count > 0 ? "RSVPs:\n" + string.Join("\n", lines) : null);
        }).ToList();
        return Calendar(org, $"{unitName}: {user.DisplayName}", items);
    }

    /// <summary>Public: the unit's public events (the unit from the address, ?org= or the subdomain).</summary>
    [HttpGet("public.ics")]
    public async Task<IActionResult> Public()
    {
        if (Tenant.Org is not { } org) return NotFound();
        return Calendar(org, $"{branding.For(org.Id).SiteName} (public)", await EventsAsync(publicOnly: true));
    }

    private record CalendarEvent(int Id, string Title, string? Location, string? Description, DateTime Start, DateTime End, DateTime Modified,
        string? Yours = null);

    private static string RsvpLabel(RsvpStatus s) => s switch
    {
        RsvpStatus.Yes => "Yes", RsvpStatus.No => "No", RsvpStatus.WantTo => "Want to", RsvpStatus.Interested => "Interested", _ => s.ToString(),
    };

    /// <summary>Published events past their show-on date, from 90 days ago on (only public ones when asked).</summary>
    private async Task<List<CalendarEvent>> EventsAsync(bool publicOnly)
    {
        var now = DateTime.UtcNow; var since = now - History;
        return (await db.Events.AsNoTracking()
            .Where(e => e.IsPublished && (e.ShowOn == null || e.ShowOn <= now) && e.EndDateTime >= since && (!publicOnly || e.IsPublic))
            .OrderBy(e => e.StartDateTime).Take(1000)
            .Select(e => new { e.Id, e.Title, e.Location, e.Description, e.StartDateTime, e.EndDateTime, e.CreatedAt, e.UpdatedAt })
            .ToListAsync())
            .Select(e => new CalendarEvent(e.Id, e.Title, e.Location, e.Description, e.StartDateTime, e.EndDateTime, e.UpdatedAt ?? e.CreatedAt))
            .ToList();
    }

    private static string Enc(string s) => System.Net.WebUtility.HtmlEncode(s);

    /// <summary>
    /// Everything about the event as HTML for the calendar: RSVPs and positions, the description (from its Markdown),
    /// where (a map link), and a link to the event page.
    /// </summary>
    private static string Html(CalendarEvent e, string link)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(e.Yours))
        {
            var lines = e.Yours.Split('\n');
            parts.Add($"<p><b>{Enc(lines[0])}</b><br>{string.Join("<br>", lines.Skip(1).Select(Enc))}</p>");
        }
        if (!string.IsNullOrWhiteSpace(e.Description)) parts.Add(EmailMarkdown.ToBasicHtml(e.Description.Trim()));
        if (!string.IsNullOrWhiteSpace(e.Location))
        {
            var map = "https://www.google.com/maps/search/?api=1&query=" + Uri.EscapeDataString(e.Location.Trim());
            parts.Add($"<p><b>Where:</b> <a href=\"{Enc(map)}\">{Enc(e.Location.Trim())}</a></p>");
        }
        parts.Add($"<p><a href=\"{Enc(link)}\">Open the event (RSVP, details, documents)</a></p>");
        return string.Join("", parts);
    }

    private FileContentResult Calendar(OrgInfo org, string name, List<CalendarEvent> events)
    {
        var host = Uri.TryCreate(settings.PublicUrl, UriKind.Absolute, out var u) ? u.Host : "scoutpages";
        // Apple Calendar shows HTML descriptions with their tags, so its clients get plain text there (Outlook still reads
        // X-ALT-DESC); everyone else gets the event's content as HTML.
        var ua = Request.Headers.UserAgent.ToString();
        var apple = ua.Contains("CalendarAgent", StringComparison.OrdinalIgnoreCase) || ua.Contains("dataaccessd", StringComparison.OrdinalIgnoreCase)
            || ua.Contains("iOS/", StringComparison.OrdinalIgnoreCase) || ua.Contains("macOS/", StringComparison.OrdinalIgnoreCase)
            || ua.Contains("Mac OS X/", StringComparison.OrdinalIgnoreCase);
        var cal = new Ical(name) { HtmlInDescription = !apple };
        foreach (var e in events)
        {
            var link = OrgDirectory.Link(settings, org, $"/events/{e.Id}");
            var description = string.IsNullOrWhiteSpace(e.Description) ? null : e.Description.Trim();
            var text = string.Join("\n\n", new[] { e.Yours, description == null ? null : EmailMarkdown.ToPlainText(description), link }
                .Where(t => !string.IsNullOrWhiteSpace(t)));
            cal.Add(new Ical.Item($"event-{e.Id}-{org.Id}@{host}", e.Start, e.End, e.Title, e.Location, text, link, e.Modified, Html(e, link)));
        }
        Response.Headers.CacheControl = "no-cache";
        Response.Headers.ContentDisposition = $"inline; filename=\"{org.Slug}.ics\"";
        return File(System.Text.Encoding.UTF8.GetBytes(cal.ToString()), "text/calendar; charset=utf-8");
    }
}
