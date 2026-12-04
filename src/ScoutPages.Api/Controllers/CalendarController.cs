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
public class CalendarController(AppDbContext db, AppSettings settings, OrgDirectory orgs, BrandingStore branding, Audit audit) : ApiControllerBase
{
    /// <summary>Events in a feed: everything from 90 days ago on.</summary>
    private static readonly TimeSpan History = TimeSpan.FromDays(90);

    private static string NewToken() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>Signed in: your private feed's token (made the first time it's asked for).</summary>
    [Authorize, HttpGet("token")]
    public async Task<IActionResult> Token()
    {
        if (!Me.IsApproved) return Forbidden();
        var me = await db.Users.FirstAsync(u => u.Id == Me.Id);
        if (me.CalendarToken == null)
        {
            me.CalendarToken = NewToken();
            await db.SaveChangesAsync();
        }
        return Ok(new { token = me.CalendarToken, unit = Tenant.Require.Slug });
    }

    /// <summary>Signed in: a new token for your private feed; calendars using the old address stop updating.</summary>
    [Authorize, HttpPost("token/reset")]
    public async Task<IActionResult> ResetToken()
    {
        if (!Me.IsApproved) return Forbidden();
        var me = await db.Users.FirstAsync(u => u.Id == Me.Id);
        me.CalendarToken = NewToken();
        await db.SaveChangesAsync();
        await audit.LogAsync("CalendarFeedReset", "User", me.Id);
        return Ok(new { token = me.CalendarToken });
    }

    /// <summary>
    /// Public (the token is the key): a member's own feed, named for them. The events that apply to them and the youth
    /// members they're a guardian of (asking for their member types, or that one of them responded to or holds a position
    /// at), with the family's responses and positions in each event's description; published and past their show-on
    /// date, from 90 days ago on. A member who's deactivated, removed or not yet approved gets only the public events.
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
            .Select(u => new { u.Id, u.DisplayName, u.UserType }).ToListAsync();
        var types = people.Aggregate(UserType.None, (t, p) => t | p.UserType);
        var now = DateTime.UtcNow; var since = now - History;
        var events = await db.Events.AsNoTracking()
            .Where(e => e.IsPublished && (e.ShowOn == null || e.ShowOn <= now) && e.EndDateTime >= since
                        && (e.RsvpUserTypes == UserType.None || (e.RsvpUserTypes & types) != 0
                            || e.Rsvps.Any(r => r.IsCurrent && family.Contains(r.UserId))
                            || db.EventAssignments.Any(a => a.EventId == e.Id && family.Contains(a.UserId))))
            .OrderBy(e => e.StartDateTime).Take(1000)
            .Select(e => new
            {
                e.Id, e.Title, e.Location, e.Description, e.StartDateTime, e.EndDateTime, e.CreatedAt, e.UpdatedAt,
                rsvps = e.Rsvps.Where(r => r.IsCurrent && family.Contains(r.UserId)).Select(r => new { r.UserId, r.Status, r.UpdatedAt, r.CreatedAt }).ToList(),
            }).ToListAsync();
        var ids = events.Select(e => e.Id).ToList();
        var positions = await db.EventAssignments.AsNoTracking().Where(a => ids.Contains(a.EventId) && family.Contains(a.UserId))
            .Select(a => new { a.EventId, a.UserId, a.PositionType.Title }).ToListAsync();

        string Who(int id) => id == user.Id ? "You" : people.FirstOrDefault(p => p.Id == id)?.DisplayName ?? "";
        var items = events.Select(e =>
        {
            // Your family's part in it: responses and event positions.
            var lines = e.rsvps.Select(r => $"{Who(r.UserId)}: {RsvpLabel(r.Status)}")
                .Concat(positions.Where(p => p.EventId == e.Id).Select(p => $"{Who(p.UserId)}: {p.Title}")).ToList();
            var notGoing = e.rsvps.Count > 0 && e.rsvps.All(r => r.Status == RsvpStatus.No);
            var changed = e.rsvps.Select(r => r.UpdatedAt ?? r.CreatedAt).Append(e.UpdatedAt ?? e.CreatedAt).Max();
            return new CalendarEvent(e.Id, notGoing ? $"{e.Title} (not going)" : e.Title, e.Location, e.Description, e.StartDateTime, e.EndDateTime,
                changed, lines.Count > 0 ? string.Join("\n", lines) : null);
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

    private FileContentResult Calendar(OrgInfo org, string name, List<CalendarEvent> events)
    {
        var host = Uri.TryCreate(settings.PublicUrl, UriKind.Absolute, out var u) ? u.Host : "scoutpages";
        var cal = new Ical(name);
        foreach (var e in events)
        {
            var link = OrgDirectory.Link(settings, org, $"/events/{e.Id}");
            var text = string.Join("\n\n", new[] { e.Yours, e.Description?.Trim(), link }.Where(t => !string.IsNullOrWhiteSpace(t)));
            cal.Add(new Ical.Item($"event-{e.Id}-{org.Id}@{host}", e.Start, e.End, e.Title, e.Location, text, link, e.Modified));
        }
        Response.Headers.CacheControl = "no-cache";
        Response.Headers.ContentDisposition = $"inline; filename=\"{org.Slug}.ics\"";
        return File(System.Text.Encoding.UTF8.GetBytes(cal.ToString()), "text/calendar; charset=utf-8");
    }
}
