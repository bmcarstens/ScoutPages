using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ScoutPages.Api.Services;
using ScoutPages.Core.Entities;
using ScoutPages.Core.Enums;
using ScoutPages.Infrastructure.Data;

namespace ScoutPages.Api.Controllers;

/// <summary>
/// Attendance at an event that takes it (Event.AttendanceEnabled). Event Managers and the event's Event Master mark
/// anyone present; when the event allows it, members check themselves in from 2 hours before it starts until 6 hours
/// after it ends.
/// </summary>
[Authorize, Route("api/events/{id:int}/attendance")]
public class AttendanceController(AppDbContext db, AccessService access) : ApiControllerBase
{
    private static readonly TimeSpan OpensBefore = TimeSpan.FromHours(2);

    /// <summary>Whether members can check themselves in now (the event's self check-in window).</summary>
    public static bool SelfCheckInWindow(Event ev, DateTime now) =>
        now >= ev.StartDateTime - OpensBefore && now <= ev.EndDateTime + EventsController.UpcomingGrace;

    private async Task<bool> CanTakeAsync(int id) =>
        Me.Has(SystemRoles.EventManager) || await access.HasEventPositionAsync(id, EventPosition.EventMaster);

    /// <summary>An event members can see (Event Managers and Content Writers also see unpublished and scheduled ones).</summary>
    private async Task<Event?> LoadAsync(int id)
    {
        var ev = await db.Events.AsNoTracking().FirstOrDefaultAsync(e => e.Id == id);
        var seesDrafts = Me.Has(SystemRoles.EventManager) || Me.Has(SystemRoles.ContentWriter);
        return ev != null && (AccessService.IsShown(ev, DateTime.UtcNow) || seesDrafts) ? ev : null;
    }

    /// <summary>
    /// Event Managers and the Event Master: everyone who responded (other than No) or is checked in, with whether
    /// they're present, plus the other active members, to add someone who came without responding.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> List(int id, [FromQuery] string? format)
    {
        var ev = await LoadAsync(id);
        if (ev == null) return NotFound();
        if (!await CanTakeAsync(id)) return Forbidden();
        if (!ev.AttendanceEnabled) return Problem400("This event doesn't take attendance. Turn it on in the event's settings.");

        var rsvps = await db.EventRsvps.AsNoTracking().Where(r => r.EventId == id && r.IsCurrent && r.Status != RsvpStatus.No)
            .Select(r => new { r.UserId, r.Status }).ToListAsync();
        var present = await db.EventAttendances.AsNoTracking().Where(a => a.EventId == id)
            .Select(a => new { a.UserId, a.CheckedInAt, a.SelfCheckIn, a.RecordedByUserId }).ToListAsync();
        var ids = rsvps.Select(r => r.UserId).Concat(present.Select(p => p.UserId)).Distinct().ToList();
        var users = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id))
            .Select(u => new { u.Id, u.DisplayName, u.UserType, unit = u.Unit!.Name }).ToListAsync();
        var recorders = await db.Users.AsNoTracking().Where(u => present.Select(p => p.RecordedByUserId).Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.DisplayName);
        var people = users.Select(u =>
        {
            var a = present.FirstOrDefault(p => p.UserId == u.Id);
            return new
            {
                userId = u.Id, u.DisplayName, u.UserType,
                unit = u.unit ?? (u.UserType == UserType.Scout ? "No den/patrol" : "Adults"),
                rsvpStatus = rsvps.FirstOrDefault(r => r.UserId == u.Id)?.Status,
                present = a != null, checkedInAt = a?.CheckedInAt, selfCheckIn = a?.SelfCheckIn ?? false,
                recordedBy = a != null && !a.SelfCheckIn ? recorders.GetValueOrDefault(a.RecordedByUserId) : null,
            };
        }).OrderBy(p => p.unit == "Adults").ThenBy(p => p.unit).ThenBy(p => p.DisplayName).ToList();

        if (format == "csv")
        {
            var csv = new System.Text.StringBuilder("Name,Den/Patrol,RSVP,Present,Checked in (UTC),How\r\n");
            static string Cell(string? v) => "\"" + (v ?? "").Replace("\"", "\"\"") + "\"";
            foreach (var p in people)
                csv.Append(string.Join(",", Cell(p.DisplayName), Cell(p.unit), Cell(p.rsvpStatus?.ToString()), p.present ? "Yes" : "No",
                    Cell(p.checkedInAt?.ToString("yyyy-MM-dd HH:mm")), Cell(p.present ? (p.selfCheckIn ? "Self check-in" : "Marked by " + p.recordedBy) : ""))).Append("\r\n");
            return File(System.Text.Encoding.UTF8.GetBytes(csv.ToString()), "text/csv", $"attendance-{id}.csv");
        }

        var others = await db.Users.AsNoTracking().Where(u => u.IsActive && u.ApprovedAt != null && !ids.Contains(u.Id))
            .OrderBy(u => u.DisplayName).Select(u => new { u.Id, u.DisplayName, u.UserType }).ToListAsync();
        return Ok(new { ev.Id, ev.Title, ev.StartDateTime, ev.EndDateTime, ev.SelfCheckIn, people, others });
    }

    public record AttendanceRequest(bool Present);

    /// <summary>
    /// Marks someone present (or not). Event Managers and the Event Master can for anyone, at any time; a member can
    /// check themselves in (or out) while the event's self check-in is open.
    /// </summary>
    [HttpPut("{userId:int}")]
    public async Task<IActionResult> Set(int id, int userId, [FromBody] AttendanceRequest req)
    {
        var ev = await LoadAsync(id);
        if (ev == null) return NotFound();
        if (!ev.AttendanceEnabled) return Problem400("This event doesn't take attendance.");
        var taker = await CanTakeAsync(id);
        if (!taker)
        {
            if (userId != Me.Id || !ev.SelfCheckIn) return Forbidden("Only Event Managers and the Event Master take attendance.");
            if (!AccessService.IsShown(ev, DateTime.UtcNow)) return NotFound();
            if (!SelfCheckInWindow(ev, DateTime.UtcNow)) return Problem400("Check-in opens 2 hours before the event starts and closes 6 hours after it ends.");
        }
        if (!await db.Users.AnyAsync(u => u.Id == userId && u.IsActive)) return NotFound();

        var current = await db.EventAttendances.FirstOrDefaultAsync(a => a.EventId == id && a.UserId == userId);
        if (req.Present && current == null)
            db.EventAttendances.Add(current = new EventAttendance
            {
                EventId = id, UserId = userId, RecordedByUserId = Me.Id, SelfCheckIn = userId == Me.Id && !taker,
            });
        else if (!req.Present && current != null)
        {
            db.EventAttendances.Remove(current);
            current = null;
        }
        await db.SaveChangesAsync();
        return Ok(new { present = current != null, checkedInAt = current?.CheckedInAt });
    }
}
