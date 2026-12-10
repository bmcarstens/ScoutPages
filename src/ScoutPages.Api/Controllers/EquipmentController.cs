using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ScoutPages.Api.Services;
using ScoutPages.Core.Entities;
using ScoutPages.Core.Enums;
using ScoutPages.Infrastructure.Data;

namespace ScoutPages.Api.Controllers;

[Authorize, Route("api/equipment")]
public class EquipmentController(AppDbContext db, AccessService access, EquipmentReceipts receipts) : ApiControllerBase
{
    private bool IsQm => Me.Has(SystemRoles.Quartermaster);

    /// <summary>
    /// Sees the titles of draft events (unpublished, or before their show-on date) on checkouts: those who see draft
    /// events anyway, and Quartermasters, who make equipment available for events. Others see "Unpublished event".
    /// </summary>
    private bool SeesDraftEvents => IsQm || Me.Has(SystemRoles.EventManager) || Me.Has(SystemRoles.ContentWriter) || Me.Has(SystemRoles.HealthOfficer);
    private const string DraftEventTitle = "Unpublished event";

    /// <summary>All equipment with who has each item checked out.</summary>
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] bool includeRetired = false)
    {
        var drafts = SeesDraftEvents;
        var now = DateTime.UtcNow;
        var q = db.Equipment.AsNoTracking();
        if (!includeRetired) q = q.Where(e => e.DateRetired == null);
        return Ok(await q.OrderBy(e => e.Title).Select(e => new
        {
            e.Id, e.Title, e.AssetTag, e.Type, e.MemberCheckout, e.Condition, e.Location, e.DateAcquired, e.DateRetired,
            checkout = e.Checkouts.Where(c => c.CheckinDate == null && !c.IsDeleted)
                .Select(c => new { c.Id, c.UserId, c.User.DisplayName, c.CheckoutDate, c.EventId,
                    eventTitle = c.Event == null ? null
                        : drafts || (c.Event.IsPublished && (c.Event.ShowOn == null || c.Event.ShowOn <= now)) ? c.Event.Title : DraftEventTitle }).FirstOrDefault()
        }).ToListAsync());
    }

    /// <summary>Every checkout of an item, with conditions and check-in notes.</summary>
    [HttpGet("{id:int}/history")]
    public async Task<IActionResult> History(int id)
    {
        var drafts = SeesDraftEvents;
        var now = DateTime.UtcNow;
        return Ok(await db.EquipmentCheckouts.AsNoTracking().Where(c => c.EquipmentId == id).OrderByDescending(c => c.CheckoutDate)
            .Select(c => new { c.Id, c.UserId, c.User.DisplayName, c.CheckoutDate, c.CheckoutCondition, c.CheckinDate, c.CheckinCondition, c.CheckinNotes, c.EventId,
                eventTitle = c.Event == null ? null
                    : drafts || (c.Event.IsPublished && (c.Event.ShowOn == null || c.Event.ShowOn <= now)) ? c.Event.Title : DraftEventTitle })
            .ToListAsync());
    }

    /// <summary>The equipment types in use (for the type field's suggestions), most used first.</summary>
    [HttpGet("types")]
    public async Task<IActionResult> Types() =>
        Ok(await db.Equipment.AsNoTracking().Where(e => e.Type != null && e.Type != "")
            .GroupBy(e => e.Type!).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).Select(g => g.Key).ToListAsync());

    /// <param name="Type">Any text: an existing type or a new one.</param>
    /// <param name="MemberCheckout">Members can check it out themselves and it can be offered on events (default); false for unit equipment.</param>
    public record EquipmentRequest(string Title, string? AssetTag, EquipmentCondition Condition, string? Location, DateOnly? DateAcquired, DateOnly? DateRetired,
        string? Type = null, bool MemberCheckout = true);

    /// <summary>Quartermaster: adds an item.</summary>
    [HttpPost]
    public async Task<IActionResult> Create([FromBody] EquipmentRequest req)
    {
        if (!IsQm) return Forbidden();
        if (Invalid(req) is { } error) return Problem400(error);
        var e = new Equipment();
        Apply(e, req);
        db.Equipment.Add(e);
        await db.SaveChangesAsync();
        return Ok(new { e.Id });
    }

    /// <summary>Quartermaster: edits an item.</summary>
    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int id, [FromBody] EquipmentRequest req)
    {
        if (!IsQm) return Forbidden();
        if (Invalid(req) is { } error) return Problem400(error);
        var e = await db.Equipment.FindAsync(id);
        if (e == null) return NotFound();
        Apply(e, req);
        // Unit equipment isn't offered on events.
        if (!e.MemberCheckout) db.EventEquipment.RemoveRange(db.EventEquipment.Where(x => x.EquipmentId == id));
        await db.SaveChangesAsync();
        return NoContent();
    }

    private static string? Invalid(EquipmentRequest r) =>
        string.IsNullOrWhiteSpace(r.Title) ? "Enter a title."
        : r.Type?.Trim().Length > AppDbContext.EquipmentTypeMaxLength ? $"Keep the type under {AppDbContext.EquipmentTypeMaxLength} characters." : null;

    private static void Apply(Equipment e, EquipmentRequest r)
    {
        e.Title = r.Title.Trim(); e.AssetTag = r.AssetTag; e.Condition = r.Condition; e.Location = r.Location;
        e.DateAcquired = r.DateAcquired; e.DateRetired = r.DateRetired;
        e.Type = string.IsNullOrWhiteSpace(r.Type) ? null : r.Type.Trim(); e.MemberCheckout = r.MemberCheckout;
    }

    public record CheckoutRequest(int EquipmentId, int? UserId, int? EventId, EquipmentCondition? Condition);

    /// <summary>
    /// For an event's equipment: Quartermasters, Registered Leaders, and the event's Quartermaster, Senior Patrol
    /// Leader or Assistant Senior Patrol Leader. They can check it out and in for anyone attending.
    /// </summary>
    private async Task<bool> CanHandleEventGearAsync(int eventId) =>
        IsQm || Me.IsLeader
        || await access.HasEventPositionAsync(eventId, EventPosition.Quartermaster)
        || await access.HasEventPositionAsync(eventId, EventPosition.SeniorPatrolLeader)
        || await access.HasEventPositionAsync(eventId, EventPosition.AssistantSeniorPatrolLeader);

    /// <summary>
    /// Quartermasters can check out anything for anyone. For event equipment (members' checkout gear), any member can check it out
    /// for themselves, and the people in CanHandleEventGearAsync can check it out for an attending member.
    /// </summary>
    [HttpPost("checkout")]
    public async Task<IActionResult> Checkout([FromBody] CheckoutRequest req)
    {
        var eq = await db.Equipment.FindAsync(req.EquipmentId);
        if (eq == null || eq.DateRetired != null) return NotFound();
        if (await db.EquipmentCheckouts.AnyAsync(c => c.EquipmentId == eq.Id && c.CheckinDate == null))
            return Problem400("This item is already checked out.");
        var target = req.UserId ?? Me.Id;
        if (req.EventId != null && !await db.Events.AnyAsync(e => e.Id == req.EventId && e.EquipmentRequired))
            return Problem400("This event doesn't need equipment, so nothing can be checked out for it.");
        if (!IsQm)
        {
            if (!eq.MemberCheckout) return Forbidden("This is unit equipment: only a Quartermaster can check it out.");
            if (req.EventId == null || !await db.EventEquipment.AnyAsync(x => x.EventId == req.EventId && x.EquipmentId == eq.Id))
                return Forbidden("Only Quartermasters can check out equipment that isn't assigned to an event.");
            if (target != Me.Id)
            {
                var attending = await db.EventRsvps.AnyAsync(r => r.EventId == req.EventId && r.UserId == target && r.IsCurrent && r.Status == RsvpStatus.Yes);
                if (!await CanHandleEventGearAsync(req.EventId.Value))
                    return Forbidden("Only a Quartermaster, Senior Patrol Leader, Assistant Senior Patrol Leader or Registered Leader can check out for someone else.");
                if (!attending) return Problem400("Equipment for an event can only be checked out to someone attending it.");
            }
        }
        var c = new EquipmentCheckout
        {
            EquipmentId = eq.Id, UserId = target, CheckedOutByUserId = Me.Id, EventId = req.EventId,
            CheckoutCondition = req.Condition ?? eq.Condition
        };
        db.EquipmentCheckouts.Add(c);
        await db.SaveChangesAsync();
        await receipts.CheckedOutAsync(c.Id);
        return Ok(new { c.Id });
    }

    public record CheckinRequest(EquipmentCondition Condition, string? Location, string? Notes);

    /// <summary>Checks an item back in with its current condition and optional notes. The borrower, a Quartermaster, or someone who can handle the event's gear.</summary>
    [HttpPost("checkouts/{checkoutId:int}/checkin")]
    public async Task<IActionResult> Checkin(int checkoutId, [FromBody] CheckinRequest req)
    {
        var c = await db.EquipmentCheckouts.Include(x => x.Equipment).FirstOrDefaultAsync(x => x.Id == checkoutId);
        if (c == null) return NotFound();
        if (c.CheckinDate != null) return Problem400("Already checked in.");
        var allowed = IsQm || c.UserId == Me.Id || (c.EventId != null && await CanHandleEventGearAsync(c.EventId.Value));
        if (!allowed) return Forbidden();
        if (req.Notes?.Trim().Length > 1000) return Problem400("Notes can be at most 1000 characters.");
        c.CheckinDate = DateTime.UtcNow; c.CheckinCondition = req.Condition; c.CheckedInByUserId = Me.Id;
        c.CheckinNotes = string.IsNullOrWhiteSpace(req.Notes) ? null : req.Notes.Trim();
        c.Equipment.Condition = req.Condition;
        if (!string.IsNullOrWhiteSpace(req.Location)) c.Equipment.Location = req.Location;
        await db.SaveChangesAsync();
        await receipts.CheckedInAsync(c.Id);
        return NoContent();
    }

    /// <summary>Items checked out to the signed-in member.</summary>
    [HttpGet("mine")]
    public async Task<IActionResult> Mine() =>
        Ok(await db.EquipmentCheckouts.AsNoTracking().Where(c => c.UserId == Me.Id && c.CheckinDate == null)
            .Select(c => new { c.Id, c.EquipmentId, c.Equipment.Title, c.Equipment.AssetTag, c.Equipment.Condition, c.CheckoutDate, c.EventId, eventTitle = c.Event!.Title }).ToListAsync());
}
