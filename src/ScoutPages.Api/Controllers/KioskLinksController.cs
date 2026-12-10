using System.Net.Mail;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using ScoutPages.Api.Services;
using ScoutPages.Core.Entities;
using ScoutPages.Core.Enums;
using ScoutPages.Core.Interfaces;
using ScoutPages.Infrastructure.Data;

namespace ScoutPages.Api.Controllers;

/// <summary>
/// Check-in links (EventKioskLink): the check-in station without signing in, for a locked-down computer at the sign-in
/// table. Event Managers and the event's Event Master make one, copy it or email it, and turn it off. Whoever has the link
/// can only see the members' names (and photos) and check them in and out of that one event, until it expires when the
/// event's check-in closes (6 hours after it ends).
/// </summary>
[ApiController]
public class KioskLinksController(AppDbContext db, AccessService access, Notifier notifier, Audit audit, IDocumentStorage storage,
    IDataProtectionProvider dp, IMemoryCache cache) : ApiControllerBase
{
    /// <summary>Times an event's check-in link can be emailed in an hour (up to 20 addresses each): not a way to send spam.</summary>
    private const int MaxSendsPerHour = 10;
    /// <summary>Check-in link emails one member can send in an hour, over all events.</summary>
    private const int MaxSendsPerSenderPerHour = 20;
    private sealed class SendCount { public int N; }
    private IDataProtector Protector => dp.CreateProtector("ScoutPages.KioskLinks.Token");

    public static string LinkPath(string token) => "/checkin/" + Uri.EscapeDataString(token);

    /// <summary>When a new link for the event stops working: when the event's check-in closes.</summary>
    private static DateTime ExpiryFor(Event ev) => ev.EndDateTime + EventsController.UpcomingGrace;

    private async Task<bool> CanManageAsync(int eventId) =>
        Me.Has(SystemRoles.EventManager) || await access.HasEventPositionAsync(eventId, EventPosition.EventMaster);

    /// <summary>The event, if you can manage its check-in links (it must take attendance).</summary>
    private async Task<(Event? Event, IActionResult? Error)> LoadManagedAsync(int id)
    {
        var ev = await db.Events.AsNoTracking().FirstOrDefaultAsync(e => e.Id == id);
        if (ev == null) return (null, NotFound());
        if (!await CanManageAsync(id)) return (null, Forbidden("Only Event Managers and the Event Master make check-in links."));
        if (!ev.AttendanceEnabled) return (null, Problem400("This event doesn't take attendance. Turn it on in the event's settings first."));
        return (ev, null);
    }

    private Task<EventKioskLink?> ActiveAsync(int eventId) =>
        db.EventKioskLinks.Include(k => k.CreatedBy).Where(k => k.EventId == eventId && k.ExpiresAt > DateTime.UtcNow)
            .OrderByDescending(k => k.CreatedAt).FirstOrDefaultAsync();

    private string? Reveal(EventKioskLink link)
    {
        try
        {
            var token = Protector.Unprotect(link.TokenProtected);
            return InvitationsController.Hash(token) == link.TokenHash ? token : null;
        }
        catch (CryptographicException) { return null; }
    }

    private object Describe(EventKioskLink link, string token) => new
    {
        link.Id, link = LinkPath(token), link.ExpiresAt, link.CreatedAt, createdBy = link.CreatedBy?.DisplayName,
    };

    /// <summary>The event's check-in link, if it has one that still works (null otherwise).</summary>
    [Authorize, HttpGet("api/events/{id:int}/kiosk-link")]
    public async Task<IActionResult> Get(int id)
    {
        var (_, error) = await LoadManagedAsync(id);
        if (error != null) return error;
        var link = await ActiveAsync(id);
        // A link whose token can't be read any more (the server's keys changed) is as good as none: make a new one.
        return Ok(link != null && Reveal(link) is { } token ? Describe(link, token) : null);
    }

    public record CreateRequest(bool Renew = false);

    /// <summary>
    /// Makes the event's check-in link (or returns the one it has). Renew: turns off the current link and makes a new one
    /// (if the link got out, or a computer shouldn't have it any more).
    /// </summary>
    [Authorize, HttpPost("api/events/{id:int}/kiosk-link")]
    public async Task<IActionResult> Create(int id, [FromBody] CreateRequest? req)
    {
        var (ev, error) = await LoadManagedAsync(id);
        if (error != null) return error;
        var current = await ActiveAsync(id);
        if (current != null && req?.Renew != true && Reveal(current) is { } existing) return Ok(Describe(current, existing));
        if (ExpiryFor(ev!) <= DateTime.UtcNow) return Problem400("This event's check-in has closed (6 hours after it ended), so a check-in link wouldn't work.");

        await RevokeAllAsync(id);
        var token = InvitationsController.NewToken();
        var link = new EventKioskLink
        {
            EventId = id, TokenHash = InvitationsController.Hash(token), TokenProtected = Protector.Protect(token),
            CreatedByUserId = Me.Id, ExpiresAt = ExpiryFor(ev!),
        };
        db.EventKioskLinks.Add(link);
        await db.SaveChangesAsync();
        await audit.LogAsync("KioskLinkCreated", "Event", id, $"link={link.Id} expires={link.ExpiresAt:u}");
        link.CreatedBy = Me.User!;
        return Ok(Describe(link, token));
    }

    /// <summary>Turns off the event's check-in link: it stops working at once.</summary>
    [Authorize, HttpDelete("api/events/{id:int}/kiosk-link")]
    public async Task<IActionResult> Revoke(int id)
    {
        var (_, error) = await LoadManagedAsync(id);
        if (error != null) return error;
        if (await RevokeAllAsync(id) > 0) await audit.LogAsync("KioskLinkRevoked", "Event", id);
        return NoContent();
    }

    private async Task<int> RevokeAllAsync(int eventId)
    {
        var links = await db.EventKioskLinks.Where(k => k.EventId == eventId).ToListAsync();
        db.EventKioskLinks.RemoveRange(links); // soft delete
        await db.SaveChangesAsync();
        return links.Count;
    }

    /// <param name="Emails">Addresses typed in (anyone, such as the person setting up the computer).</param>
    /// <param name="UserIds">Members to send it to (their own address).</param>
    public record SendRequest(string[]? Emails, int[]? UserIds);

    /// <summary>Emails the event's check-in link (making it if needed) to addresses and members.</summary>
    [Authorize, HttpPost("api/events/{id:int}/kiosk-link/send")]
    public async Task<IActionResult> Send(int id, [FromBody] SendRequest req)
    {
        var (ev, error) = await LoadManagedAsync(id);
        if (error != null) return error;
        var typed = (req.Emails ?? []).Select(e => e?.Trim() ?? "").Where(e => e.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var bad = typed.Where(e => !MailAddress.TryCreate(e, out var a) || a.Address != e).ToList();
        if (bad.Count > 0) return Problem400($"Not a valid email address: {string.Join(", ", bad)}.");
        var ids = (req.UserIds ?? []).Distinct().ToList();
        // Adults only: the link is for whoever runs the sign-in table (and youth aren't emailed one-to-one by a leader).
        if (await db.Users.AnyAsync(u => ids.Contains(u.Id) && u.UserType == UserType.Scout))
            return Problem400("Check-in links go to adults running the sign-in table, not to youth members.");
        var members = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id) && u.IsActive && u.ApprovedAt != null && u.Email != null)
            .Select(u => u.Email!).ToListAsync();
        var to = typed.Concat(members).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (to.Count == 0) return Problem400("Enter an email address or choose a member.");
        if (to.Count > 20) return Problem400("Send it to at most 20 addresses at a time.");
        var sends = cache.GetOrCreate($"kiosk-send:{id}", e => { e.AbsoluteExpirationRelativeToNow = TimeSpan.FromHours(1); return new SendCount(); })!;
        var mine = cache.GetOrCreate($"kiosk-send-by:{Tenant.Require.Id}:{Me.Id}", e => { e.AbsoluteExpirationRelativeToNow = TimeSpan.FromHours(1); return new SendCount(); })!;
        if (Interlocked.Increment(ref sends.N) > MaxSendsPerHour || Interlocked.Increment(ref mine.N) > MaxSendsPerSenderPerHour)
            return Problem400("This event's check-in link has been emailed many times in the last hour. Try again later, or copy the link instead.");

        var link = await ActiveAsync(id);
        var token = link == null ? null : Reveal(link);
        if (link == null || token == null)
        {
            if (await Create(id, new CreateRequest(Renew: true)) is not OkObjectResult) return Problem400("This event's check-in has closed, so a check-in link wouldn't work.");
            link = await ActiveAsync(id);
            token = Reveal(link!);
        }
        // Times in the unit's time zone (Admin > Email > Notifications), as in its other email.
        var zone = await NotificationSettings.LoadAsync(db);
        var body = $"{Me.User!.DisplayName} sent you the check-in link for {ev!.Title} ({zone.Format(ev.StartDateTime)})."
                   + "\n\nOpen it on the computer or tablet at the sign-in table: people type their name to check in, without signing in. "
                   + "It can only check people in and out of this event, and stops working when check-in closes "
                   + $"({zone.Format(link!.ExpiresAt, withZone: true)}) or a leader turns it off."
                   + "\n\nAnyone with the link can use it, so don't share it beyond the people running the sign-in table.";
        notifier.Send(to, $"Check-in link: {ev.Title}", body, LinkPath(token!), actionLabel: "Open the check-in station", account: true);
        await audit.LogAsync("KioskLinkSent", "Event", id, $"to={string.Join(", ", to)}");
        return Ok(new { sent = to.Count });
    }

    // ───────────── The station, by its link (no sign-in) ─────────────

    /// <summary>The link's event, if the link still works and the event takes attendance.</summary>
    private async Task<(EventKioskLink? Link, Event? Event)> ByTokenAsync(string token)
    {
        var hash = InvitationsController.Hash(token ?? "");
        var now = DateTime.UtcNow;
        var link = await db.EventKioskLinks.AsNoTracking().Include(k => k.Event).Include(k => k.CreatedBy)
            .FirstOrDefaultAsync(k => k.TokenHash == hash && k.ExpiresAt > now);
        // Works only while the event is published and its check-in is open (by its current end time, which may have
        // moved since the link was made), and while whoever made the link is still an active member.
        return link == null || !link.Event.AttendanceEnabled || !AccessService.IsShown(link.Event, now) || ExpiryFor(link.Event) <= now
               || link.CreatedBy is not { IsActive: true, IsDeleted: false }
            ? (null, null) : (link, link.Event);
    }

    private NotFoundObjectResult Gone() =>
        NotFound(new { error = "This check-in link has expired or was turned off. Ask a leader for a new one." });

    /// <summary>The station: every active member's name, whether they said they're coming, and whether they're checked in.</summary>
    [AllowAnonymous, HttpGet("api/kiosk/{token}")]
    public async Task<IActionResult> Station(string token)
    {
        var (link, ev) = await ByTokenAsync(token);
        if (ev == null) return Gone();
        Response.Headers.CacheControl = "no-store";
        var going = (await db.EventRsvps.AsNoTracking().Where(r => r.EventId == ev.Id && r.IsCurrent && r.Status != RsvpStatus.No)
            .Select(r => r.UserId).ToListAsync()).ToHashSet();
        var present = await db.EventAttendances.AsNoTracking().Where(a => a.EventId == ev.Id)
            .ToDictionaryAsync(a => a.UserId, a => new { a.CheckedInAt, a.RecordedByUserId });
        var users = await db.Users.AsNoTracking().Where(u => !u.IsDeleted && u.IsActive && u.ApprovedAt != null).OrderBy(u => u.DisplayName)
            .Select(u => new { u.Id, u.DisplayName, u.UserType, unit = u.Unit!.Name, hasPhoto = u.PhotoDocumentId != null }).ToListAsync();
        var people = users.Select(u => new
        {
            userId = u.Id, u.DisplayName, u.UserType, u.unit, going = going.Contains(u.Id), u.hasPhoto,
            checkedInAt = present.TryGetValue(u.Id, out var at) ? at.CheckedInAt : (DateTime?)null,
            canUndo = at != null && at.RecordedByUserId == link!.CreatedByUserId,
        });
        return Ok(new { ev.Id, ev.Title, ev.StartDateTime, ev.EndDateTime, link!.ExpiresAt, byLink = true, people });
    }

    /// <summary>Checks someone in or out at the station (recorded as marked by whoever made the link).</summary>
    [AllowAnonymous, HttpPut("api/kiosk/{token}/attendance/{userId:int}")]
    public async Task<IActionResult> Set(string token, int userId, [FromBody] AttendanceController.AttendanceRequest req)
    {
        var (link, ev) = await ByTokenAsync(token);
        if (ev == null) return Gone();
        if (!await db.Users.AnyAsync(u => u.Id == userId && !u.IsDeleted && u.IsActive && u.ApprovedAt != null)) return NotFound();
        var current = await db.EventAttendances.FirstOrDefaultAsync(a => a.EventId == ev.Id && a.UserId == userId);
        if (req.Present && current == null)
            db.EventAttendances.Add(current = new EventAttendance { EventId = ev.Id, UserId = userId, RecordedByUserId = link!.CreatedByUserId });
        else if (!req.Present && current != null)
        {
            // Only check-ins made here (recorded as the link's maker), as at the signed-in station.
            if (current.RecordedByUserId != link!.CreatedByUserId)
                return Forbidden("That check-in wasn't made here. Ask a leader to change it.");
            db.EventAttendances.Remove(current);
            current = null;
        }
        await db.SaveChangesAsync();
        db.AuditLogs.Add(new AuditLog { UserId = link!.CreatedByUserId, Action = req.Present ? "KioskLinkCheckIn" : "KioskLinkCheckOut",
            EntityType = "Event", EntityId = ev.Id, Detail = $"user={userId} link={link.Id}" });
        await db.SaveChangesAsync();
        return Ok(new { present = current != null, checkedInAt = current?.CheckedInAt, canUndo = current != null });
    }

    /// <summary>A member's profile photo, for their name at the station.</summary>
    [AllowAnonymous, HttpGet("api/kiosk/{token}/photos/{userId:int}")]
    public async Task<IActionResult> Photo(string token, int userId)
    {
        var (_, ev) = await ByTokenAsync(token);
        if (ev == null) return Gone();
        var doc = await db.Users.AsNoTracking().Where(u => u.Id == userId && !u.IsDeleted && u.IsActive && u.ApprovedAt != null && u.PhotoDocumentId != null)
            .Select(u => db.Documents.FirstOrDefault(d => d.Id == u.PhotoDocumentId)).FirstOrDefaultAsync();
        if (doc == null || doc.IsHealth || !doc.ContentType.StartsWith("image/")) return NotFound();
        Response.Headers.CacheControl = "private, max-age=300";
        Response.Headers.XContentTypeOptions = "nosniff";
        return File(await storage.OpenAsync(doc.StoragePath, doc.IsEncrypted), doc.ContentType);
    }
}
