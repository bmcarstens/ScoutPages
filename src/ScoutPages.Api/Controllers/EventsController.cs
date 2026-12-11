using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ScoutPages.Api.Services;
using ScoutPages.Core.Entities;
using ScoutPages.Core.Enums;
using ScoutPages.Core.Interfaces;
using ScoutPages.Core.Models;
using ScoutPages.Infrastructure.Data;
using static ScoutPages.Api.Services.EventLogic;

namespace ScoutPages.Api.Controllers;

[Authorize, Route("api/events")]
public class EventsController(AppDbContext db, AccessService access, IDocumentStorage storage, Audit audit, Notifier notifier, Announcements announce,
    AppSettings settings, BrandingStore branding) : ApiControllerBase
{
    private bool IsManager => Me.Has(SystemRoles.EventManager);
    /// <summary>Leadership and driver coverage (see EventCoverage): Event Managers, leaders and Youth Protection Officers.</summary>
    private bool SeesCoverage => IsManager || Me.IsLeader || Me.Has(SystemRoles.YouthProtectionOfficer);

    /// <summary>An event stays under "upcoming" until this long after it ends (RSVPs close when it ends).</summary>
    public static readonly TimeSpan UpcomingGrace = TimeSpan.FromHours(6);

    /// <summary>
    /// Unpublished events, and published ones before their show-on date, are visible only to Content Writers and Event
    /// Managers (who edit and publish them).
    /// </summary>
    /// <summary>Unpublished events too: Event Managers, Content Writers and Health Officers (who look after every event's health forms).</summary>
    private bool SeesDrafts => IsManager || Me.Has(SystemRoles.ContentWriter) || Me.Has(SystemRoles.HealthOfficer);
    private bool CanSee(Event ev) => AccessService.IsShown(ev, DateTime.UtcNow) || SeesDrafts;

    private Task<Event?> LoadEvent(int id) => db.Events
        .Include(e => e.MinRank).Include(e => e.SwimClassification)
        .Include(e => e.Units).ThenInclude(u => u.Unit)
        .Include(e => e.Costs)
        .Include(e => e.Questions).ThenInclude(q => q.Options)
        .AsSplitQuery()
        .FirstOrDefaultAsync(e => e.Id == id);

    /// <summary>
    /// Upcoming (or past) events with your own response, your family's RSVPs and positions. Events count as upcoming
    /// until 6 hours after they end.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] bool past = false)
    {
        var now = DateTime.UtcNow;
        var meId = Me.Id;
        var family = (await access.MyScoutIdsAsync()).Append(meId).ToList();
        var seesDrafts = SeesDrafts;
        // Drafts: also the ones an Event Manager let you edit.
        var q = db.Events.AsNoTracking().Where(e => (e.IsPublished && (e.ShowOn == null || e.ShowOn <= now)) || seesDrafts || e.Editors.Any(x => x.UserId == meId));
        var cutoff = now - UpcomingGrace;
        q = past ? q.Where(e => e.EndDateTime < cutoff).OrderByDescending(e => e.StartDateTime)
                 : q.Where(e => e.EndDateTime >= cutoff).OrderBy(e => e.StartDateTime);
        var list = await q.Take(200).Select(e => new
        {
            e.Id, e.Title, e.Location, e.StartDateTime, e.EndDateTime, e.IsPublic, e.RsvpBy, e.RsvpUserTypes, e.FocusDocumentId, e.IsPublished, e.EquipmentRequired,
            e.DriversNeeded, e.ShowOn, isVisible = e.IsPublished && (e.ShowOn == null || e.ShowOn <= now),
            canEdit = e.Editors.Any(x => x.UserId == meId),
            hasRequiredQuestions = e.Questions.Any(x => x.IsRequired),
            hasQuestions = e.Questions.Any(),
            units = e.Units.Select(u => u.Unit.Name),
            attending = e.Rsvps.Count(r => r.IsCurrent && r.Status == RsvpStatus.Yes),
            // Your own answer, for the dashboard.
            myStatus = e.Rsvps.Where(r => r.IsCurrent && r.UserId == meId).Select(r => (RsvpStatus?)r.Status).FirstOrDefault(),
            rsvps = e.Rsvps.Where(r => r.IsCurrent && family.Contains(r.UserId))
                .Select(r => new { r.UserId, r.User.DisplayName, r.Status, r.IsLocked, needsConfirmation = r.RequiresGuardianConfirmation && r.GuardianConfirmedAt == null }),
        }).ToListAsync();
        var familyUsers = await db.Users.AsNoTracking().Where(u => family.Contains(u.Id) && u.IsActive && !u.IsDeleted)
            .Select(u => new { u.Id, u.DisplayName, u.UserType, u.YptExpiresOn }).ToListAsync();
        // Event positions held by you and your scouts (a separate query: a DbSet inside the projection can't be translated).
        var eventIds = list.Select(e => e.Id).ToList();
        var positions = await db.EventAssignments.AsNoTracking()
            .Where(a => eventIds.Contains(a.EventId) && family.Contains(a.UserId))
            .Select(a => new { a.EventId, a.UserId, a.User.DisplayName, a.PositionTypeId }).ToListAsync();
        var titles = await PositionTitlesAsync();
        var coverage = SeesCoverage
            ? await EventCoverage.ForEventsAsync(db, eventIds, eid => list.First(x => x.Id == eid).DriversNeeded)
            : new Dictionary<int, EventCoverage.Result>();
        return Ok(list.Select(e => new
        {
            coverage = coverage.GetValueOrDefault(e.Id),
            e.Id, e.Title, e.Location, e.StartDateTime, e.EndDateTime, e.IsPublic, e.RsvpBy, e.RsvpUserTypes, e.FocusDocumentId, e.IsPublished, e.EquipmentRequired,
            e.ShowOn, e.isVisible, e.units, e.attending, e.myStatus, e.rsvps, e.hasRequiredQuestions, e.hasQuestions,
            canEdit = IsManager || e.canEdit,
            rsvpOpen = now <= (e.RsvpBy ?? e.EndDateTime) && now <= e.EndDateTime,
            // Over: nobody can RSVP any more (still listed as upcoming for a few hours).
            ended = now > e.EndDateTime,
            // You and your scouts, if the event asks for your member type, for the quick RSVP buttons.
            people = familyUsers.Where(u => e.RsvpUserTypes == UserType.None || (e.RsvpUserTypes & YouthProtection.EffectiveType(u.UserType, u.YptExpiresOn)) != 0)
                .OrderBy(u => u.Id != meId).ThenBy(u => u.DisplayName)
                .Select(u =>
                {
                    var r = e.rsvps.FirstOrDefault(x => x.UserId == u.Id);
                    return new { userId = u.Id, u.DisplayName, u.UserType, isSelf = u.Id == meId, status = r?.Status, isLocked = r?.IsLocked ?? false,
                        needsConfirmation = r?.needsConfirmation ?? false };
                }),
            positions = positions.Where(a => a.EventId == e.Id)
                .Select(a => new { a.UserId, a.DisplayName, position = a.PositionTypeId, title = titles[a.PositionTypeId], isMe = a.UserId == meId }),
        }));
    }

    /// <summary>An event with costs, questions, documents, equipment, attendees (with den/patrol and positions), and an RSVP form for you and your scouts.</summary>
    [HttpGet("{id:int}")]
    public async Task<IActionResult> Get(int id)
    {
        var ev = await LoadEvent(id);
        var isEditor = await access.IsEventEditorAsync(id);
        if (ev == null || !(CanSee(ev) || isEditor)) return NotFound();
        var scoutIds = await access.MyScoutIdsAsync();
        var family = await db.Users.AsNoTracking().Include(u => u.Rank).Include(u => u.SwimClassification)
            .Where(u => u.Id == Me.Id || scoutIds.Contains(u.Id)).ToListAsync();
        var titles = await PositionTitlesAsync();
        var mine = await db.EventAssignments.Where(a => a.EventId == id && a.UserId == Me.Id).Select(a => a.PositionTypeId).ToListAsync();
        var myAssignments = await db.EventPositionTypes.IgnoreQueryFilters(QueryFilters.AllButTenant).Where(p => mine.Contains(p.Id) && p.Builtin != null)
            .Select(p => p.Builtin!.Value).ToListAsync();

        var people = new List<object>();
        foreach (var u in family.OrderBy(u => u.Id != Me.Id))
        {
            var history = await db.EventRsvps.AsNoTracking().Include(r => r.QuestionResponses).Include(r => r.Documents).ThenInclude(d => d.Document)
                .Where(r => r.EventId == id && r.UserId == u.Id).OrderByDescending(r => r.CreatedAt).ToListAsync();
            var current = history.FirstOrDefault(r => r.IsCurrent);
            var firstYes = history.Where(r => r.Status == RsvpStatus.Yes).Select(r => (DateTime?)r.CreatedAt).Min();
            var (errors, warnings) = CheckEligibility(ev, u);
            var contactOptions = await RsvpContactOptionsAsync(u.Id);
            // The member's primary emergency contact, else the first in the list (guardians, then emergency contacts).
            var defaultContact = contactOptions.Any(o => o.UserId == u.PrimaryContactUserId) ? u.PrimaryContactUserId
                : contactOptions.Select(o => (int?)o.UserId).FirstOrDefault();
            people.Add(new
            {
                userId = u.Id, u.DisplayName, u.UserType, isSelf = u.Id == Me.Id,
                // Members whose type the event doesn't ask for get no RSVP buttons.
                forThisEvent = YouthProtection.IsOfTypes(u, ev.RsvpUserTypes),
                eligible = errors.Count == 0, errors, warnings,
                cost = CalculateCost(ev, u, firstYes, current),
                defaultEmergencyContactUserId = defaultContact,
                contactOptions,
                rsvp = current == null ? null : MapRsvp(current),
                historyCount = history.Count
            });
        }

        // Options made from a list show the list item's icon.
        var optionItemIds = ev.Questions.SelectMany(q => q.Options).Where(o => o.ListItemId != null).Select(o => o.ListItemId!.Value).Distinct().ToList();
        var optionIcons = (await db.ItemListItems.AsNoTracking().Where(i => optionItemIds.Contains(i.Id) && i.IconVersion != null)
                .Select(i => new { i.Id, i.IconVersion }).ToListAsync())
            .ToDictionary(i => i.Id, i => ImageSniffer.IconUrl(ListsController.IconKind, i.Id, i.IconVersion));
        var docs = await db.EventDocuments.Where(d => d.EventId == id)
            .Select(d => new { d.Document.Id, d.Document.Title, d.Document.FileName, d.Document.DocumentType, d.Document.ContentType }).ToListAsync();
        var equipment = await db.EventEquipment.Where(x => x.EventId == id && x.Equipment.MemberCheckout).Select(x => new
        {
            x.Equipment.Id, x.Equipment.Title, x.Equipment.AssetTag, x.Equipment.Condition,
            checkedOutTo = x.Equipment.Checkouts.Where(c => c.CheckinDate == null && !c.IsDeleted).Select(c => new { c.Id, c.UserId, c.User.DisplayName }).FirstOrDefault()
        }).ToListAsync();
        // Equipment is turned off on this site, or this outing doesn't need any.
        if (!branding.Current.EquipmentEnabled || !ev.EquipmentRequired) equipment.Clear();
        var assignments = (await db.EventAssignments.Where(a => a.EventId == id)
                .Select(a => new { a.Id, a.UserId, a.User.DisplayName, a.PositionTypeId }).ToListAsync())
            .Select(a => new { a.Id, a.UserId, a.DisplayName, position = a.PositionTypeId, title = titles[a.PositionTypeId] }).ToList();
        var drivers = await db.EventRsvps.Where(r => r.EventId == id && r.IsCurrent && r.Status == RsvpStatus.Yes && r.AvailableToDrive == true).CountAsync();
        // Everyone attending, for the attendee list (grouped by den/patrol on the page) and position/equipment pickers.
        var attendees = (await db.EventRsvps.AsNoTracking().Where(r => r.EventId == id && r.IsCurrent && r.Status == RsvpStatus.Yes)
                .Select(r => new { r.UserId, r.User.DisplayName, r.User.UserType, unit = r.User.Unit!.Name }).ToListAsync())
            .Select(r => new
            {
                r.UserId, r.DisplayName, r.UserType,
                unit = r.unit ?? (r.UserType == UserType.Scout ? "No den/patrol" : "Adults"),
                positions = assignments.Where(a => a.UserId == r.UserId).Select(a => new { a.Id, a.position, a.title }),
            }).OrderBy(r => r.unit == "Adults").ThenBy(r => r.unit).ThenBy(r => r.DisplayName).ToList();
        var myCheckIn = ev.AttendanceEnabled
            ? await db.EventAttendances.Where(a => a.EventId == id && a.UserId == Me.Id).Select(a => (DateTime?)a.CheckedInAt).FirstOrDefaultAsync() : null;

        return Ok(new
        {
            ev.Id, ev.Title, ev.Description, ev.Location, ev.MinAge, ev.MinRankId, minRank = ev.MinRank?.Title, ev.FocusDocumentId,
            ev.StartDateTime, ev.EndDateTime, ev.RsvpUserTypes, ev.IsPublic, ev.IsPublished, ev.PublishedAt, ev.ShowOn,
            isVisible = AccessService.IsShown(ev, DateTime.UtcNow), ev.RsvpBy, rsvpDeadline = ev.EffectiveRsvpBy, ended = DateTime.UtcNow > ev.EndDateTime,
            ev.AttendanceEnabled, ev.SelfCheckIn, myCheckIn, selfCheckInOpen = ev.SelfCheckIn && AttendanceController.SelfCheckInWindow(ev, DateTime.UtcNow),
            attendedCount = ev.AttendanceEnabled ? await db.EventAttendances.CountAsync(a => a.EventId == id) : 0,
            canTakeAttendance = ev.AttendanceEnabled && (IsManager || await access.HasEventPositionAsync(id, EventPosition.EventMaster)),
            ev.DriversNeeded, driversConfirmed = drivers,
            coverage = SeesCoverage ? (await EventCoverage.ForEventsAsync(db, [id], _ => ev.DriversNeeded)).GetValueOrDefault(id) : null, ev.EquipmentRequired, ev.SwimClassificationId, swimClassification = ev.SwimClassification?.Title,
            units = ev.Units.Select(u => new { u.UnitId, u.Unit.Name }),
            costs = ev.Costs.OrderBy(c => c.AppliesUntil == null).ThenBy(c => c.AppliesUntil).Select(c => new { c.Id, c.Label, c.Amount, c.AppliesUntil, c.AppliesToUserTypes }),
            questions = ev.Questions.OrderBy(q => q.SortOrder).Select(q => new
            {
                q.Id, q.Text, q.Type, q.IsRequired, q.SortOrder, q.YesCost, q.ChoiceCount, q.ListId, q.ForUserTypes,
                options = q.Options.OrderBy(o => o.SortOrder).Select(o => new { o.Id, o.Text, o.AdditionalCost, o.SortOrder, o.ListItemId,
                    iconUrl = o.ListItemId is int li && optionIcons.TryGetValue(li, out var url) ? url : null })
            }),
            documents = docs, equipment, assignments, people, attendees,
            myPositions = mine.Select(x => titles[x]),
            permissions = new
            {
                manage = IsManager,
                // Edit the event's details only (Event Managers, and members they let edit it).
                edit = IsManager || isEditor,
                roster = await access.CanViewEventRosterAsync(id),
                healthForms = Me.Has(SystemRoles.HealthOfficer) || myAssignments.Contains(EventPosition.HealthOfficer),
                postMessage = await CanPostMessageAsync(ev),
                // Check equipment out and in for attending members.
                quartermaster = Me.Has(SystemRoles.Quartermaster) || Me.IsLeader || myAssignments.Contains(EventPosition.Quartermaster)
                    || myAssignments.Contains(EventPosition.SeniorPatrolLeader) || myAssignments.Contains(EventPosition.AssistantSeniorPatrolLeader),
            }
        });
    }

    private static object MapRsvp(EventRsvp r) => new
    {
        r.Id, r.Status, r.IsLocked, r.CreatedAt, r.SubmittedByUserId,
        r.RequiresGuardianConfirmation, r.GuardianConfirmedAt, r.GuardianConfirmedByUserId,
        r.AvailableToDrive, r.VehicleSeats, r.ContactIfAssistanceRequired, r.EmergencyContactUserId, r.Notes,
        answers = r.QuestionResponses.GroupBy(a => a.QuestionId).Select(g => new
        {
            questionId = g.Key, boolValue = g.Select(a => a.BoolValue).FirstOrDefault(a => a != null),
            optionIds = g.Where(a => a.OptionId != null).OrderBy(a => a.Rank ?? 0).Select(a => a.OptionId!.Value)
        }),
        documents = r.Documents.Select(d => new { d.DocumentId, d.Document?.FileName, d.Document?.Title, d.Document?.ContentType })
    };

    // ───────────── Create / update ─────────────

    public record CostDto(int? Id, string Label, decimal Amount, DateTime? AppliesUntil, UserType AppliesToUserTypes);
    public record OptionDto(int? Id, string Text, decimal AdditionalCost);
    /// <summary>
    /// ListId: take the options from a managed list (Event Managers' Lists tab); Options is then ignored. ListItems: which
    /// of the list's items this event offers and what each costs here (a null cost is the list's); null keeps the
    /// question's current choices (a new question offers every item).
    /// </summary>
    public record QuestionDto(int? Id, string Text, QuestionType Type, bool IsRequired, decimal YesCost, int ChoiceCount, List<OptionDto>? Options, int? ListId = null,
        UserType ForUserTypes = UserType.None, List<ListChoice>? ListItems = null);
    public record EventRequest(
        string Title, string? Description, string? Location, int? MinAge, int? MinRankId, DateTime StartDateTime, DateTime EndDateTime,
        UserType RsvpUserTypes, bool IsPublic, DateTime? RsvpBy, bool DriversNeeded, int? SwimClassificationId,
        List<int>? UnitIds, List<CostDto>? Costs, List<QuestionDto>? Questions, List<int>? DocumentIds, int? FocusDocumentId = null,
        bool IsPublished = true, bool EquipmentRequired = false, DateTime? ShowOn = null, bool AttendanceEnabled = false, bool SelfCheckIn = false);

    /// <summary>Event Manager: creates an event with costs, questions, dens/patrols, documents and a focus image.</summary>
    [HttpPost]
    public async Task<IActionResult> Create([FromBody] EventRequest req)
    {
        if (!IsManager) return Forbidden();
        var ev = new Event { CreatedByUserId = Me.Id };
        var err = Apply(ev, req) ?? await ReferencesProblemAsync(req, null) ?? await FocusImage.ValidateAsync(db, req.FocusDocumentId, req.DocumentIds);
        if (err != null) return Problem400(err);
        db.Events.Add(ev);
        await db.SaveChangesAsync();
        await SyncChildren(ev, req);
        // Members are emailed when it's first published: now, or on its show-on date.
        if (ev.IsPublished) { await announce.EventPublishedAsync(ev); await db.SaveChangesAsync(); }
        return Ok(new { ev.Id });
    }

    /// <summary>
    /// Event Manager, or a member they let edit this event: updates it. Removed questions keep the answers already given.
    /// An editor changes its details, costs, questions and attachments; publishing, show-on and public stay with Event
    /// Managers, and new attachments must be the editor's own uploads.
    /// </summary>
    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int id, [FromBody] EventRequest req)
    {
        if (!IsManager && !await access.CanEditEventAsync(id)) return Forbidden();
        var ev = await LoadEvent(id);
        if (ev == null) return NotFound();
        if (!IsManager)
        {
            req = req with { IsPublished = ev.IsPublished, IsPublic = ev.IsPublic, ShowOn = ev.ShowOn };
            if (Me.User?.UserType == UserType.Scout) req = KeepForYouth(ev, req);
            var attached = await db.EventDocuments.Where(d => d.EventId == id).Select(d => d.DocumentId).ToListAsync();
            var added = (req.DocumentIds ?? []).Except(attached).Distinct().ToList();
            if (added.Count > 0 && await db.Documents.CountAsync(d => added.Contains(d.Id) && d.UploadedByUserId == Me.Id) != added.Count)
                return Problem400("Attach documents you uploaded yourself.");
            await audit.LogAsync("EventEditedByEditor", "Event", id);
        }
        var firstPublish = ev.PublishedAt == null && req.IsPublished;
        // Checked before Apply changes the tracked event, so a refused request leaves it as it was.
        var err = await ReferencesProblemAsync(req, id) ?? Apply(ev, req) ?? await FocusImage.ValidateAsync(db, req.FocusDocumentId, req.DocumentIds);
        if (err != null) return Problem400(err);
        await db.SaveChangesAsync();
        await SyncChildren(ev, req);
        if (firstPublish) { await announce.EventPublishedAsync(ev); await db.SaveChangesAsync(); }
        return NoContent();
    }

    /// <summary>
    /// Event Manager: starts a draft copy of an event one week later at the same time of day (in the unit's time zone, so
    /// a daylight-saving change in between doesn't move it an hour). The copy keeps the details, dens/patrols, costs,
    /// questions, attachments, focus image, editors and equipment offered; its RSVP-by, show-on and price-tier dates move
    /// with it. RSVPs, positions, attendance and messages aren't copied.
    /// </summary>
    [HttpPost("{id:int}/copy")]
    public async Task<IActionResult> Copy(int id)
    {
        if (!IsManager) return Forbidden();
        var src = await LoadEvent(id);
        if (src == null) return NotFound();
        var zone = (await NotificationSettings.LoadAsync(db)).Zone;
        DateTime Later(DateTime utc)
        {
            var local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone).AddDays(7);
            local = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
            // A time skipped by a spring-forward change: move it past the gap.
            while (zone.IsInvalidTime(local)) local = local.AddMinutes(30);
            return DateTime.SpecifyKind(TimeZoneInfo.ConvertTimeToUtc(local, zone), DateTimeKind.Utc);
        }
        var ev = new Event
        {
            CreatedByUserId = Me.Id, Title = src.Title, Description = src.Description, Location = src.Location,
            MinAge = src.MinAge, MinRankId = src.MinRankId, SwimClassificationId = src.SwimClassificationId,
            StartDateTime = Later(src.StartDateTime), EndDateTime = Later(src.EndDateTime),
            RsvpBy = src.RsvpBy is { } by ? Later(by) : null, ShowOn = src.ShowOn is { } show ? Later(show) : null,
            RsvpUserTypes = src.RsvpUserTypes, IsPublic = src.IsPublic, IsPublished = false,
            DriversNeeded = src.DriversNeeded, EquipmentRequired = src.EquipmentRequired,
            AttendanceEnabled = src.AttendanceEnabled, SelfCheckIn = src.SelfCheckIn, FocusDocumentId = src.FocusDocumentId,
        };
        foreach (var u in src.Units) ev.Units.Add(new EventUnit { UnitId = u.UnitId });
        foreach (var c in src.Costs)
            ev.Costs.Add(new EventCost { Label = c.Label, Amount = c.Amount, AppliesToUserTypes = c.AppliesToUserTypes,
                AppliesUntil = c.AppliesUntil is { } until ? Later(until) : null });
        foreach (var q in src.Questions.OrderBy(q => q.SortOrder))
        {
            var nq = new EventQuestion { Text = q.Text, Type = q.Type, IsRequired = q.IsRequired, SortOrder = q.SortOrder, YesCost = q.YesCost,
                ChoiceCount = q.ChoiceCount, ListId = q.ListId, ForUserTypes = q.ForUserTypes };
            foreach (var o in q.Options.OrderBy(o => o.SortOrder))
                nq.Options.Add(new EventQuestionOption { Text = o.Text, AdditionalCost = o.AdditionalCost, SortOrder = o.SortOrder,
                    ListItemId = o.ListItemId, Excluded = o.Excluded, CustomCost = o.CustomCost });
            ev.Questions.Add(nq);
        }
        foreach (var did in await db.EventDocuments.Where(d => d.EventId == id).Select(d => d.DocumentId).Distinct().ToListAsync())
            ev.Documents.Add(new EventDocument { DocumentId = did });
        foreach (var uid in await db.EventEditors.Where(e => e.EventId == id).Select(e => e.UserId).Distinct().ToListAsync())
            ev.Editors.Add(new EventEditor { UserId = uid, AddedByUserId = Me.Id });
        foreach (var eid in await db.EventEquipment.Where(x => x.EventId == id).Select(x => x.EquipmentId).Distinct().ToListAsync())
            ev.Equipment.Add(new EventEquipment { EquipmentId = eid });
        db.Events.Add(ev);
        await db.SaveChangesAsync();
        await audit.LogAsync("EventCopied", "Event", ev.Id, $"from event {id}");
        return Ok(new { ev.Id });
    }

    /// <summary>
    /// A youth editor changes the title, description, location, questions and attachments only: the dates (when), who it's
    /// for (member types, dens/patrols), requirements, options and costs stay as they are, and so do the prices on
    /// questions (new questions and choices cost nothing).
    /// </summary>
    private static EventRequest KeepForYouth(Event ev, EventRequest req)
    {
        static DateTime Utc(DateTime d) => DateTime.SpecifyKind(d, DateTimeKind.Utc);
        var questions = req.Questions?.Select(rq =>
        {
            var q = rq.Id == null ? null : ev.Questions.FirstOrDefault(x => x.Id == rq.Id);
            return rq with
            {
                YesCost = q?.YesCost ?? 0, ForUserTypes = q?.ForUserTypes ?? UserType.None, ListId = q?.ListId, ListItems = null,
                Options = rq.Options?.Select(ro => ro with
                {
                    AdditionalCost = (ro.Id == null ? null : q?.Options.FirstOrDefault(o => o.Id == ro.Id))?.AdditionalCost ?? 0
                }).ToList()
            };
        }).ToList();
        return req with
        {
            StartDateTime = Utc(ev.StartDateTime), EndDateTime = Utc(ev.EndDateTime), RsvpBy = ev.RsvpBy is { } by ? Utc(by) : null,
            RsvpUserTypes = ev.RsvpUserTypes, UnitIds = ev.Units.Select(u => u.UnitId).ToList(),
            MinAge = ev.MinAge, MinRankId = ev.MinRankId, SwimClassificationId = ev.SwimClassificationId,
            DriversNeeded = ev.DriversNeeded, EquipmentRequired = ev.EquipmentRequired,
            AttendanceEnabled = ev.AttendanceEnabled, SelfCheckIn = ev.SelfCheckIn,
            Costs = ev.Costs.Select(c => new CostDto(c.Id, c.Label, c.Amount, c.AppliesUntil is { } u ? Utc(u) : null, c.AppliesToUserTypes)).ToList(),
            Questions = questions,
        };
    }

    /// <summary>
    /// Why the ids an event request refers to can't be used, or null when they can: the rank, swim classification and
    /// dens/patrols must exist in this unit (a missing one used to fail the save with a server error), and every newly
    /// attached document must be one the member can open themselves and not a health form: attaching a document shows it
    /// to everyone who sees the event, so it must not become a way to read someone else's private file. On a public
    /// event (shown to visitors) a new attachment must also be public already, the member's own upload, or attached by a
    /// Content Writer.
    /// </summary>
    private async Task<string?> ReferencesProblemAsync(EventRequest req, int? eventId)
    {
        if (req.MinRankId is int rank && !await db.Ranks.AnyAsync(r => r.Id == rank)) return "Choose a rank from the list.";
        if (req.SwimClassificationId is int swim && !await db.SwimClassifications.AnyAsync(s => s.Id == swim)) return "Choose a swim classification from the list.";
        var unitIds = (req.UnitIds ?? []).Distinct().ToList();
        if (unitIds.Count > 0 && await db.Units.CountAsync(u => unitIds.Contains(u.Id)) != unitIds.Count) return "Choose dens or patrols from the list.";
        var docIds = (req.DocumentIds ?? []).Distinct().ToList();
        if (docIds.Count > MaxAttachments) return $"Attach at most {MaxAttachments} documents.";
        var attached = eventId is int eid ? await db.EventDocuments.Where(d => d.EventId == eid).Select(d => d.DocumentId).ToListAsync() : new List<int>();
        var isPublic = req.IsPublic;
        foreach (var did in docIds.Except(attached))
        {
            var doc = await db.Documents.FindAsync(did);
            if (doc == null || !await access.CanAttachAsync(doc)) return "Attachment not found.";
            if (isPublic && !doc.IsPublic && !doc.Visibility.HasFlag(DocumentVisibility.Public) && doc.UploadedByUserId != Me.Id && !Me.Has(SystemRoles.ContentWriter))
                return "A public event can only have documents that are already public, or that you uploaded, attached.";
        }
        return null;
    }

    /// <summary>The most documents a post, event or message can have attached.</summary>
    private const int MaxAttachments = 50;
    /// <summary>The longest RSVP note and event message.</summary>
    private const int MaxNotes = 2000, MaxMessage = 20000;

    private static string? Apply(Event ev, EventRequest r)
    {
        if (string.IsNullOrWhiteSpace(r.Title)) return "Title is required.";
        if (r.EndDateTime < r.StartDateTime) return "End must be after start.";
        if (r.RsvpBy != null && r.RsvpBy > r.EndDateTime) return "RSVP-by date must be before the event ends.";
        ev.Title = r.Title.Trim(); ev.Description = r.Description; ev.Location = r.Location; ev.MinAge = r.MinAge; ev.MinRankId = r.MinRankId;
        ev.StartDateTime = DateTime.SpecifyKind(r.StartDateTime.ToUniversalTime(), DateTimeKind.Utc);
        ev.EndDateTime = DateTime.SpecifyKind(r.EndDateTime.ToUniversalTime(), DateTimeKind.Utc);
        ev.RsvpBy = r.RsvpBy?.ToUniversalTime();
        ev.RsvpUserTypes = r.RsvpUserTypes; ev.IsPublic = r.IsPublic; ev.DriversNeeded = r.DriversNeeded;
        ev.SwimClassificationId = r.SwimClassificationId;
        ev.EquipmentRequired = r.EquipmentRequired;
        ev.FocusDocumentId = r.FocusDocumentId;
        ev.IsPublished = r.IsPublished;
        if (r.IsPublished) ev.PublishedAt ??= DateTime.UtcNow;
        ev.ShowOn = r.ShowOn is { } show ? DateTime.SpecifyKind(show.ToUniversalTime(), DateTimeKind.Utc) : null;
        ev.AttendanceEnabled = r.AttendanceEnabled; ev.SelfCheckIn = r.AttendanceEnabled && r.SelfCheckIn;
        return null;
    }

    private async Task SyncChildren(Event ev, EventRequest req)
    {
        // Units
        var unitIds = req.UnitIds ?? [];
        var units = await db.EventUnits.Where(u => u.EventId == ev.Id).ToListAsync();
        foreach (var u in units.Where(u => !unitIds.Contains(u.UnitId))) db.EventUnits.Remove(u);
        foreach (var uid in unitIds.Distinct().Where(i => units.All(u => u.UnitId != i))) db.EventUnits.Add(new EventUnit { EventId = ev.Id, UnitId = uid });

        // Costs
        var costs = await db.EventCosts.Where(c => c.EventId == ev.Id).ToListAsync();
        var reqCosts = req.Costs ?? [];
        foreach (var c in costs.Where(c => reqCosts.All(r => r.Id != c.Id))) db.EventCosts.Remove(c);
        foreach (var rc in reqCosts)
        {
            var c = rc.Id == null ? null : costs.FirstOrDefault(x => x.Id == rc.Id);
            if (c == null) { c = new EventCost { EventId = ev.Id }; db.EventCosts.Add(c); }
            c.Label = rc.Label; c.Amount = rc.Amount; c.AppliesUntil = rc.AppliesUntil?.ToUniversalTime(); c.AppliesToUserTypes = rc.AppliesToUserTypes;
        }

        // Questions + options (removed ones are soft-deleted; answers already given are kept)
        var questions = await db.EventQuestions.Include(q => q.Options).Where(q => q.EventId == ev.Id).ToListAsync();
        var reqQs = req.Questions ?? [];
        var listIds = reqQs.Where(q => q.Type != QuestionType.Boolean && q.ListId != null).Select(q => q.ListId!.Value).Distinct().ToList();
        var listItems = new Dictionary<int, List<ItemListItem>>();
        foreach (var lid in listIds)
            if (await db.ItemLists.AnyAsync(l => l.Id == lid)) listItems[lid] = await ListOptions.ItemsAsync(db, lid);
        await ListOptions.LoadExcludedAsync(db, questions);
        foreach (var q in questions.Where(q => reqQs.All(r => r.Id != q.Id)))
        {
            // Soft delete in place (Remove() would try to sever the loaded options).
            q.IsDeleted = true; q.DeletedAt = DateTime.UtcNow;
            foreach (var o in q.Options) { o.IsDeleted = true; o.DeletedAt = DateTime.UtcNow; }
        }
        for (var i = 0; i < reqQs.Count; i++)
        {
            var rq = reqQs[i];
            var q = rq.Id == null ? null : questions.FirstOrDefault(x => x.Id == rq.Id);
            if (q == null) { q = new EventQuestion { EventId = ev.Id }; db.EventQuestions.Add(q); }
            q.Text = rq.Text; q.Type = rq.Type; q.IsRequired = rq.IsRequired; q.YesCost = rq.YesCost; q.ChoiceCount = Math.Max(0, rq.ChoiceCount); q.SortOrder = i;
            q.ForUserTypes = rq.ForUserTypes;
            q.ListId = rq.Type != QuestionType.Boolean && rq.ListId is int l && listItems.ContainsKey(l) ? l : null;
            if (q.ListId is int listId) { ListOptions.Apply(q, listItems[listId], rq.ListItems); continue; }
            var reqOpts = rq.Type == QuestionType.Boolean ? [] : rq.Options ?? [];
            foreach (var o in q.Options.Where(o => !o.IsDeleted && reqOpts.All(r => r.Id != o.Id)).ToList()) { o.IsDeleted = true; o.DeletedAt = DateTime.UtcNow; }
            for (var j = 0; j < reqOpts.Count; j++)
            {
                var ro = reqOpts[j];
                var o = ro.Id == null ? null : q.Options.FirstOrDefault(x => x.Id == ro.Id);
                if (o == null) { o = new EventQuestionOption(); q.Options.Add(o); }
                o.Text = ro.Text; o.AdditionalCost = ro.AdditionalCost; o.SortOrder = j; o.ListItemId = null; o.CustomCost = false;
            }
        }

        // Documents
        var docIds = req.DocumentIds ?? [];
        var docs = await db.EventDocuments.Where(d => d.EventId == ev.Id).ToListAsync();
        foreach (var d in docs.Where(d => !docIds.Contains(d.DocumentId))) db.EventDocuments.Remove(d);
        foreach (var did in docIds.Distinct().Where(i => docs.All(d => d.DocumentId != i)))
            if (await db.Documents.AnyAsync(d => d.Id == did && (d.DocumentType & DocumentType.Health) == 0))
                db.EventDocuments.Add(new EventDocument { EventId = ev.Id, DocumentId = did });
        await db.SaveChangesAsync();
    }

    // ───────────── Editors ─────────────

    /// <summary>Event Manager: the members allowed to edit this event.</summary>
    [HttpGet("{id:int}/editors")]
    public async Task<IActionResult> Editors(int id)
    {
        if (!IsManager) return Forbidden();
        return Ok(await db.EventEditors.AsNoTracking().Where(e => e.EventId == id).OrderBy(e => e.User.DisplayName)
            .Select(e => new { e.UserId, e.User.DisplayName, e.User.UserType, e.CreatedAt }).ToListAsync());
    }

    /// <summary>
    /// Event Manager: lets a member edit this event's details, costs, questions and attachments. It gives nothing else:
    /// not the roster, RSVPs, positions or attendance, and not publishing or deleting it.
    /// </summary>
    [HttpPost("{id:int}/editors/{userId:int}")]
    public async Task<IActionResult> AddEditor(int id, int userId)
    {
        if (!IsManager) return Forbidden();
        if (!await db.Events.AnyAsync(e => e.Id == id)) return NotFound();
        if (!await db.Users.AnyAsync(u => u.Id == userId && u.IsActive && !u.IsDeleted && u.ApprovedAt != null && !u.IsContactOnly))
            return Problem400("Choose an active member.");
        if (!await db.EventEditors.AnyAsync(e => e.EventId == id && e.UserId == userId))
        {
            db.EventEditors.Add(new EventEditor { EventId = id, UserId = userId, AddedByUserId = Me.Id });
            await db.SaveChangesAsync();
            await audit.LogAsync("EventEditorAdded", "Event", id, userId.ToString());
        }
        return NoContent();
    }

    /// <summary>Event Manager: stops a member editing this event.</summary>
    [HttpDelete("{id:int}/editors/{userId:int}")]
    public async Task<IActionResult> RemoveEditor(int id, int userId)
    {
        if (!IsManager) return Forbidden();
        var rows = await db.EventEditors.Where(e => e.EventId == id && e.UserId == userId).ToListAsync();
        if (rows.Count == 0) return NotFound();
        db.EventEditors.RemoveRange(rows); // soft delete
        await db.SaveChangesAsync();
        await audit.LogAsync("EventEditorRemoved", "Event", id, userId.ToString());
        return NoContent();
    }

    /// <summary>Event Manager: deletes an event (hidden, not erased).</summary>
    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id)
    {
        if (!IsManager) return Forbidden();
        var ev = await db.Events.FindAsync(id);
        if (ev == null) return NotFound();
        db.Events.Remove(ev); // soft delete
        await db.SaveChangesAsync();
        return NoContent();
    }

    // ───────────── RSVP ─────────────

    /// <summary>Who can be named as a member's emergency contact on an RSVP: their guardians and emergency contacts.</summary>
    private async Task<List<ContactOption>> RsvpContactOptionsAsync(int userId)
    {
        var rels = await db.UserRelationships.AsNoTracking()
            .Where(r => r.UserId == userId && (r.Type == RelationshipType.Guardian || r.Type == RelationshipType.EmergencyContact)
                        && r.RelatedUser.IsActive && !r.RelatedUser.IsDeleted)
            .Select(r => new { r.RelatedUserId, r.RelatedUser.DisplayName, r.RelatedUser.Phone, r.Type, r.RelatedUser.UserType })
            .ToListAsync();
        // Someone who is both is listed once, as a guardian.
        return rels.GroupBy(r => r.RelatedUserId)
            .Select(g => g.OrderBy(r => r.Type).First())
            .OrderBy(r => r.Type).ThenBy(r => r.DisplayName)
            .Select(r => new ContactOption(r.RelatedUserId, r.DisplayName, YouthPrivacy.Shown(Me, r.UserType, r.Phone),
                r.Type == RelationshipType.Guardian ? "Guardian" : "Emergency contact"))
            .ToList();
    }

    public record ContactOption(int UserId, string DisplayName, string? Phone, string Relation);

    public record RsvpRequest(RsvpStatus Status, bool? AvailableToDrive, int? VehicleSeats, bool? ContactIfAssistanceRequired,
        int? EmergencyContactUserId, string? Notes, List<AnswerDto>? Answers, List<int>? DocumentIds);

    /// <summary>
    /// Submit or change an RSVP for yourself, your scout (as guardian) or anyone (Event Manager). Scouts answer
    /// "Want to" or "No" for themselves; "Yes" for a scout comes from a guardian (or an Event Manager).
    /// Every change is a new row; the previous row stays as history.
    /// </summary>
    [HttpPost("{id:int}/rsvp/{userId:int}")]
    public async Task<IActionResult> Rsvp(int id, int userId, [FromBody] RsvpRequest req)
    {
        var ev = await LoadEvent(id);
        if (ev == null || !CanSee(ev)) return NotFound();
        var isSelf = userId == Me.Id;
        var isGuardian = !isSelf && await access.IsGuardianOfAsync(Me.Id, userId);
        if (!isSelf && !isGuardian && !IsManager) return Forbidden();

        var user = await db.Users.Include(u => u.Rank).Include(u => u.SwimClassification).FirstOrDefaultAsync(u => u.Id == userId && !u.IsDeleted && u.IsActive);
        if (user == null) return NotFound();
        var current = await db.EventRsvps.Include(r => r.QuestionResponses).Include(r => r.Documents)
            .FirstOrDefaultAsync(r => r.EventId == id && r.UserId == userId && r.IsCurrent);
        // A scout can say they want to go (or can't); only a guardian, or an Event Manager, marks them as going. A scout
        // already marked as going can still change their answers (keeping "Yes"), but can't come back to "Yes" themselves.
        if (user.UserType == UserType.Scout && isSelf && req.Status == RsvpStatus.Yes && !IsManager && current?.Status != RsvpStatus.Yes)
            return Forbidden("Choose \"Want to\". A guardian marks you as going.");

        // Nobody RSVPs to an event that's over, Event Managers included.
        if (DateTime.UtcNow > ev.EndDateTime) return Forbidden("This event has ended, so RSVPs are closed.");
        if (!IsManager)
        {
            if (current?.IsLocked == true) return Forbidden("This RSVP is locked. Contact an Event Manager to change it.");
            if (DateTime.UtcNow > ev.EffectiveRsvpBy) return Forbidden("RSVPs for this event are closed.");
            if (req.Status != RsvpStatus.No)
            {
                var (errors, _) = CheckEligibility(ev, user);
                if (errors.Count > 0) return Problem400(errors.ToArray());
            }
        }
        // The emergency contact must be one of the member's guardians or emergency contacts. Re-saving an RSVP
        // (e.g. an Event Manager changing its status) may keep the contact it already had.
        if (req.EmergencyContactUserId is int ec && ec != current?.EmergencyContactUserId
            && (await RsvpContactOptionsAsync(userId)).All(o => o.UserId != ec))
            return Problem400("Choose one of this member's guardians or emergency contacts.");

        if (req.Notes?.Trim().Length > MaxNotes) return Problem400($"Notes can be at most {MaxNotes} characters.");
        if ((req.DocumentIds?.Count ?? 0) > MaxAttachments) return Problem400($"Attach at most {MaxAttachments} documents.");
        var answers = req.Answers ?? [];
        var answerErrors = ValidateAnswers(ev, user.UserType, answers, req.Status == RsvpStatus.Yes);
        if (answerErrors.Count > 0) return Problem400(answerErrors.ToArray());

        var isLeader = YouthProtection.EffectiveType(user) == UserType.RegisteredLeader;
        // Leaders are asked whether they can drive only when the event needs drivers.
        var asksDriving = ev.DriversNeeded && (YouthProtection.EffectiveType(user) & (UserType.RegisteredLeader | UserType.ExternalRegisteredLeader)) != 0;
        var row = new EventRsvp
        {
            EventId = id, UserId = userId, SubmittedByUserId = Me.Id, Status = req.Status, IsCurrent = true,
            IsLocked = current?.IsLocked ?? false,
            AvailableToDrive = asksDriving && req.Status == RsvpStatus.Yes ? req.AvailableToDrive : null,
            VehicleSeats = asksDriving && req.Status == RsvpStatus.Yes && req.AvailableToDrive == true ? Math.Max(0, req.VehicleSeats ?? 0) : null,
            ContactIfAssistanceRequired = isLeader && req.Status == RsvpStatus.No ? req.ContactIfAssistanceRequired : null,
            EmergencyContactUserId = req.EmergencyContactUserId, Notes = req.Notes,
            RequiresGuardianConfirmation = user.UserType == UserType.Scout,
        };
        // Scout RSVPs need a guardian's confirmation. A guardian submitting confirms it; an unchanged
        // status keeps an earlier confirmation.
        if (row.RequiresGuardianConfirmation)
        {
            if (isGuardian) { row.GuardianConfirmedByUserId = Me.Id; row.GuardianConfirmedAt = DateTime.UtcNow; }
            else if (current != null && current.Status == req.Status && current.GuardianConfirmedAt != null)
            { row.GuardianConfirmedByUserId = current.GuardianConfirmedByUserId; row.GuardianConfirmedAt = current.GuardianConfirmedAt; }
        }
        foreach (var r in ToResponses(ev, answers)) row.QuestionResponses.Add(r);
        foreach (var did in (req.DocumentIds ?? []).Distinct())
        {
            var doc = await db.Documents.FindAsync(did);
            if (doc == null || !await access.CanAttachAsync(doc)) return Problem400("Attached document not found.");
            row.Documents.Add(new EventRsvpDocument { DocumentId = did });
        }
        if (current != null) current.IsCurrent = false;
        db.EventRsvps.Add(row);
        await db.SaveChangesAsync();

        if (row.RequiresGuardianConfirmation && row.GuardianConfirmedAt == null)
        {
            var guardians = await db.UserRelationships.Where(r => r.UserId == userId && r.Type == RelationshipType.Guardian && r.RelatedUser.IsActive)
                .Select(r => r.RelatedUser.Email).ToListAsync();
            notifier.Send(guardians, $"Please confirm {user.DisplayName}'s RSVP",
                $"{user.DisplayName} responded \"{req.Status}\" to {ev.Title} ({ev.StartDateTime:MMM d}). Please review and confirm.", $"/events/{id}");
        }
        return Ok(MapRsvp(row));
    }

    /// <summary>Guardian: confirms a scout's RSVP set by an Event Manager.</summary>
    public record StatusRequest(RsvpStatus Status);

    /// <summary>
    /// Changes only the RSVP status (the list buttons). Answers, documents, notes, driving and emergency contact are
    /// carried over from the current RSVP, and the same rules as a full RSVP apply (required questions for Yes, scouts
    /// can't mark themselves Yes, locks, deadlines).
    /// </summary>
    [HttpPut("{id:int}/rsvp/{userId:int}/status")]
    public async Task<IActionResult> SetStatus(int id, int userId, [FromBody] StatusRequest req)
    {
        var current = await db.EventRsvps.AsNoTracking().Include(r => r.QuestionResponses).Include(r => r.Documents)
            .FirstOrDefaultAsync(r => r.EventId == id && r.UserId == userId && r.IsCurrent);
        var answers = current?.QuestionResponses.GroupBy(a => a.QuestionId)
            .Select(g => new AnswerDto(g.Key, g.Select(a => a.BoolValue).FirstOrDefault(a => a != null),
                g.Where(a => a.OptionId != null).OrderBy(a => a.Rank ?? 0).Select(a => a.OptionId!.Value).ToList()))
            .ToList() ?? [];
        return await Rsvp(id, userId, new RsvpRequest(req.Status, current?.AvailableToDrive, current?.VehicleSeats, current?.ContactIfAssistanceRequired,
            current?.EmergencyContactUserId, current?.Notes, answers, current?.Documents.Select(d => d.DocumentId).ToList()));
    }

    [HttpPost("{id:int}/rsvp/{userId:int}/confirm")]
    public async Task<IActionResult> Confirm(int id, int userId)
    {
        if (!await access.IsGuardianOfAsync(Me.Id, userId)) return Forbidden("Only a guardian can confirm a youth member's RSVP.");
        if (await db.Events.AnyAsync(e => e.Id == id && e.EndDateTime < DateTime.UtcNow)) return Forbidden("This event has ended, so RSVPs are closed.");
        var current = await db.EventRsvps.FirstOrDefaultAsync(r => r.EventId == id && r.UserId == userId && r.IsCurrent);
        if (current == null) return NotFound();
        if (current.GuardianConfirmedAt == null)
        {
            current.GuardianConfirmedAt = DateTime.UtcNow;
            current.GuardianConfirmedByUserId = Me.Id;
            await db.SaveChangesAsync();
        }
        return NoContent();
    }

    /// <summary>Every RSVP submission for a member (the member, their guardian, or an Event Manager).</summary>
    [HttpGet("{id:int}/rsvp/{userId:int}/history")]
    public async Task<IActionResult> History(int id, int userId)
    {
        if (userId != Me.Id && !IsManager && !await access.IsGuardianOfAsync(Me.Id, userId)) return Forbidden();
        var rows = await db.EventRsvps.AsNoTracking().Include(r => r.QuestionResponses).Include(r => r.Documents)
            .Where(r => r.EventId == id && r.UserId == userId).OrderByDescending(r => r.CreatedAt).ToListAsync();
        var names = await db.Users.Where(u => rows.Select(r => r.SubmittedByUserId).Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName);
        return Ok(rows.Select(r => new { rsvp = MapRsvp(r), submittedBy = names.GetValueOrDefault(r.SubmittedByUserId), r.IsCurrent }));
    }

    /// <summary>All current RSVPs with answers and costs (Event Managers, Event Master, Health Officers).</summary>
    [HttpGet("{id:int}/rsvps")]
    public async Task<IActionResult> AllRsvps(int id)
    {
        if (!await access.CanViewEventRosterAsync(id)) return Forbidden();
        var ev = await LoadEvent(id);
        if (ev == null) return NotFound();
        var rows = await db.EventRsvps.AsNoTracking().Include(r => r.User).ThenInclude(u => u.Rank)
            .Include(r => r.QuestionResponses).Include(r => r.Documents).ThenInclude(d => d.Document)
            .Where(r => r.EventId == id && r.IsCurrent).OrderBy(r => r.User.DisplayName).ToListAsync();
        var firstYes = await db.EventRsvps.Where(r => r.EventId == id && r.Status == RsvpStatus.Yes)
            .GroupBy(r => r.UserId).Select(g => new { g.Key, first = g.Min(r => r.CreatedAt) }).ToDictionaryAsync(x => x.Key, x => x.first);
        var assignments = await db.EventAssignments.Where(a => a.EventId == id).ToListAsync();
        var titles = await PositionTitlesAsync();
        return Ok(rows.Select(r => new
        {
            r.UserId, r.User.DisplayName, r.User.UserType, rank = r.User.Rank?.Title,
            rsvp = MapRsvp(r),
            cost = CalculateCost(ev, r.User, firstYes.TryGetValue(r.UserId, out var f) ? f : null, r),
            positions = assignments.Where(a => a.UserId == r.UserId).Select(a => new { a.Id, position = a.PositionTypeId, title = titles[a.PositionTypeId] })
        }));
    }

    /// <summary>Event Manager: locks or unlocks an RSVP so only managers can change it.</summary>
    [HttpPut("{id:int}/rsvp/{userId:int}/lock")]
    public async Task<IActionResult> Lock(int id, int userId, [FromQuery] bool locked = true)
    {
        if (!IsManager) return Forbidden();
        var current = await db.EventRsvps.FirstOrDefaultAsync(r => r.EventId == id && r.UserId == userId && r.IsCurrent);
        if (current == null) return NotFound();
        current.IsLocked = locked;
        await db.SaveChangesAsync();
        return NoContent();
    }

    public record AssignmentRequest(int UserId, int Position);

    /// <summary>
    /// Event positions are assigned by Event Managers to scouts and registered leaders who are attending. Position is an
    /// event position id from /api/lookups. Event Master and Health Officer: one person per event.
    /// </summary>
    [HttpPost("{id:int}/assignments")]
    public async Task<IActionResult> Assign(int id, [FromBody] AssignmentRequest req)
    {
        if (!IsManager) return Forbidden();
        if (!await db.Events.AnyAsync(e => e.Id == id)) return NotFound();
        var type = await db.EventPositionTypes.FirstOrDefaultAsync(p => p.Id == req.Position);
        if (type == null) return Problem400("Choose an event position.");
        if (type.OrgType != null && type.OrgType != UnitType) return Problem400($"{type.Title} isn't used by a {UnitTypes.Get(UnitType).Name.ToLowerInvariant()}.");
        var attendee = await db.EventRsvps.Where(r => r.EventId == id && r.UserId == req.UserId && r.IsCurrent && r.Status == RsvpStatus.Yes)
            .Select(r => new { r.User.UserType, r.User.YptExpiresOn }).FirstOrDefaultAsync();
        if (attendee == null) return Problem400("Event positions can only be given to people attending (RSVP Yes).");
        if (YouthProtection.Lapsed(attendee.UserType, attendee.YptExpiresOn))
            return Problem400("This leader's Youth Protection Training has lapsed, so they can't hold event positions.");
        if ((attendee.UserType & EventPositions.HolderTypes) == 0) return Problem400("Event positions can only be given to youth and registered leaders.");
        // The event's Health Officer opens attendees' health forms, and its Event Master sees the roster (with
        // emergency contacts): adults' jobs, never a youth member's.
        if (type.Builtin is EventPosition.HealthOfficer or EventPosition.EventMaster && attendee.UserType != UserType.RegisteredLeader)
            return Problem400($"{type.Title} can only be given to a registered leader.");
        if (await db.EventAssignments.AnyAsync(a => a.EventId == id && a.UserId == req.UserId && a.PositionTypeId == type.Id)) return NoContent();
        if (type.Builtin is { } b && EventPositions.OnePerEvent(b) && await db.EventAssignments.AnyAsync(a => a.EventId == id && a.PositionTypeId == type.Id))
            return Problem400($"This event already has a {type.Title}. Remove them first.");
        db.EventAssignments.Add(new EventAssignment { EventId = id, UserId = req.UserId, PositionTypeId = type.Id, AssignedByUserId = Me.Id });
        await db.SaveChangesAsync();
        await audit.LogAsync("EventPositionAssigned", "Event", id, $"{type.Title} -> {req.UserId}");
        return NoContent();
    }

    /// <summary>Every event position's title, including removed ones (events that used them keep showing them).</summary>
    private Task<Dictionary<int, string>> PositionTitlesAsync() =>
        db.EventPositionTypes.IgnoreQueryFilters(QueryFilters.AllButTenant).AsNoTracking().ToDictionaryAsync(p => p.Id, p => p.Title);

    /// <summary>Event Manager: removes an event position.</summary>
    [HttpDelete("{id:int}/assignments/{assignmentId:int}")]
    public async Task<IActionResult> Unassign(int id, int assignmentId)
    {
        if (!IsManager) return Forbidden();
        var a = await db.EventAssignments.FirstOrDefaultAsync(x => x.Id == assignmentId && x.EventId == id);
        if (a == null) return NotFound();
        db.EventAssignments.Remove(a);
        await db.SaveChangesAsync();
        await audit.LogAsync("EventPositionRemoved", "Event", id, $"{a.PositionTypeId} -> {a.UserId}");
        return NoContent();
    }

    // ───────────── Roster & health forms ─────────────

    /// <summary>
    /// Event roster: attendees (current "Yes") with their answers to the event's questions (one CSV column per
    /// question). Health form type/date only; downloading forms needs the Health Officer role or the event's
    /// Health Officer position.
    /// </summary>
    [HttpGet("{id:int}/roster")]
    public async Task<IActionResult> Roster(int id, [FromQuery] string? format)
    {
        if (!await access.CanViewEventRosterAsync(id)) return Forbidden();
        var ev = await db.Events.AsNoTracking().FirstOrDefaultAsync(e => e.Id == id);
        if (ev == null) return NotFound();
        var canHealth = Me.Has(SystemRoles.HealthOfficer) || await access.HasEventPositionAsync(id, EventPosition.HealthOfficer);
        // Allergies: Health Officers and this event's assigned Health Officer see everyone's; others only their own (see
        // AccessService). Decided once for the whole list.
        var seesAllergies = await access.SeesEventAllergiesAsync(id);
        var rsvps = await db.EventRsvps.AsNoTracking()
            .Where(r => r.EventId == id && r.IsCurrent && r.Status == RsvpStatus.Yes)
            .Select(r => new
            {
                r.Id, r.UserId, r.User.DisplayName, r.User.Email, r.User.Phone, r.User.UserType, r.User.Allergies,
                rank = r.User.Rank!.Title, swim = r.User.SwimClassification!.Title, r.User.SwimClassificationDate,
                healthFormType = r.User.HealthFormType == null ? null : (r.User.HealthFormType.ShortTitle ?? r.User.HealthFormType.Title),
                r.User.HealthDocumentDate, hasHealth = r.User.HealthDocumentId != null,
                ecId = r.EmergencyContactUserId, primary = r.User.PrimaryContactUserId,
                needsConfirmation = r.RequiresGuardianConfirmation && r.GuardianConfirmedAt == null
            }).OrderBy(r => r.UserType).ThenBy(r => r.DisplayName).ToListAsync();

        // Emergency contact: the one on the RSVP, else the member's primary contact, else their first emergency contact, else a guardian.
        var userIds = rsvps.Select(r => r.UserId).ToList();
        var rels = await db.UserRelationships.AsNoTracking().Where(r => userIds.Contains(r.UserId))
            .Select(r => new { r.UserId, r.Type, r.RelatedUserId }).ToListAsync();
        var contactIds = rsvps.Select(r => r.ecId).Where(x => x != null).Select(x => x!.Value).Concat(rels.Select(r => r.RelatedUserId)).Distinct().ToList();
        var contacts = await db.Users.AsNoTracking().Where(u => contactIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => new { u.DisplayName, u.Phone, u.Email, u.UserType });
        var positions = await db.EventAssignments.Where(a => a.EventId == id).ToListAsync();
        var titles = await PositionTitlesAsync();
        // Answers to the event's questions; options removed since keep their text.
        var questions = await db.EventQuestions.AsNoTracking().Where(q => q.EventId == id).OrderBy(q => q.SortOrder)
            .Select(q => new { q.Id, q.Text, q.Type }).ToListAsync();
        var qIds = questions.Select(q => q.Id).ToList();
        var optionText = await db.EventQuestionOptions.IgnoreQueryFilters(QueryFilters.AllButTenant).AsNoTracking().Where(o => qIds.Contains(o.QuestionId))
            .ToDictionaryAsync(o => o.Id, o => o.Text);
        var rsvpIds = rsvps.Select(r => r.Id).ToList();
        var answerRows = await db.EventQuestionResponses.AsNoTracking().Where(a => rsvpIds.Contains(a.RsvpId))
            .Select(a => new { a.RsvpId, a.QuestionId, a.BoolValue, a.OptionId, a.Rank }).ToListAsync();
        List<string> AnswersFor(int rsvpId) => questions.Select(q => Questions.Describe(q.Type,
            answerRows.Where(a => a.RsvpId == rsvpId && a.QuestionId == q.Id).Select(a => (a.BoolValue, a.OptionId, a.Rank)),
            o => optionText.TryGetValue(o, out var t) ? t : null)).ToList();

        // Youth Protection: a youth member's email and phone are on screen only for User Managers and Youth Protection
        // Officers, and never in the CSV.
        // Downloads (CSV or Excel) never carry a youth member's contact details.
        var csv = format is "csv" or "xlsx";
        var seesYouth = YouthPrivacy.SeesYouthContact(Me) && !csv;
        string? Contact(UserType type, string? value) => type == UserType.Scout && !seesYouth ? null : value;
        var rows = rsvps.Select(r =>
        {
            var cid = r.ecId
                ?? (rels.Any(x => x.UserId == r.UserId && x.RelatedUserId == r.primary) ? r.primary : null)
                ?? rels.Where(x => x.UserId == r.UserId && x.Type == RelationshipType.EmergencyContact).Select(x => (int?)x.RelatedUserId).FirstOrDefault()
                ?? rels.Where(x => x.UserId == r.UserId && x.Type == RelationshipType.Guardian).Select(x => (int?)x.RelatedUserId).FirstOrDefault();
            var c = cid != null && contacts.TryGetValue(cid.Value, out var cc) ? cc : null;
            return new
            {
                r.UserId, name = r.DisplayName, Email = Contact(r.UserType, r.Email), Phone = Contact(r.UserType, r.Phone), r.UserType, r.rank,
                Allergies = seesAllergies || r.UserId == Me.Id ? r.Allergies : null,
                swimClassification = r.swim, r.SwimClassificationDate, r.healthFormType, healthFormDate = r.HealthDocumentDate,
                emergencyContactName = c?.DisplayName, emergencyContactPhone = c == null ? null : Contact(c.UserType, c.Phone),
                emergencyContactEmail = c == null ? null : Contact(c.UserType, c.Email),
                positions = positions.Where(p => p.UserId == r.UserId).Select(p => titles[p.PositionTypeId]).ToList(),
                answers = AnswersFor(r.Id),
                r.needsConfirmation, canDownloadHealth = canHealth && r.hasHealth
            };
        }).ToList();

        await audit.LogAsync("EventRosterViewed", "Event", id, format);
        if (csv)
        {
            // The Allergies column only for those who see allergies.
            var headers = new[] { "Name", "Type", "Rank", "Email", "Phone", "Swim Classification", "Swim Date",
                "Health Form Type", "Health Form Date", "Allergies", "Emergency Contact", "EC Phone", "EC Email", "Positions" }
                .Where(h => seesAllergies || h != "Allergies").Concat(questions.Select(q => q.Text)).ToList();
            var cells = rows.Select(r => (IReadOnlyList<string?>)new string?[] { r.name, UserTypes.Label(r.UserType), r.rank, r.Email, r.Phone, r.swimClassification,
                    r.SwimClassificationDate?.ToString("yyyy-MM-dd"), r.healthFormType, r.healthFormDate?.ToString("yyyy-MM-dd") }
                    .Concat(seesAllergies ? new[] { r.Allergies } : Array.Empty<string?>())
                    .Concat(new string?[] { r.emergencyContactName, r.emergencyContactPhone, r.emergencyContactEmail, string.Join(" / ", r.positions) })
                    .Concat(r.answers).ToList()).ToList();
            var name = $"{await FileBaseAsync(ev)} roster";
            if (format == "xlsx")
                return File(SimpleXlsx.Write("Roster", headers, cells), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"{name}.xlsx");
            var sb = new StringBuilder(string.Join(",", headers.Select(Csv)) + "\n");
            foreach (var r in cells) sb.AppendLine(string.Join(",", r.Select(Csv)));
            return File(Encoding.UTF8.GetBytes(sb.ToString()), "text/csv", $"{name}.csv");
        }
        return Ok(new { ev.Id, ev.Title, ev.StartDateTime, ev.EndDateTime, ev.Location, canDownloadHealth = canHealth, seesAllergies,
            questions = questions.Select(q => new { q.Id, q.Text }), rows });
    }

    private static string Csv(string? v) => CsvCell.Of(v);

    /// <summary>
    /// Every attendee's health form and insurance card in one locked PDF (collated by member, stamped on each page with the
    /// member, the event, who downloaded it and when): Health Officer role (any event) or the event's assigned Health Officer only.
    /// Needs a current identity confirmation (X-Reauth header); never while emulating.
    /// </summary>
    [HttpGet("{id:int}/health-forms")]
    public async Task<IActionResult> HealthForms(int id, [FromServices] Reauth reauth)
    {
        if (!Me.Has(SystemRoles.HealthOfficer) && !await access.HasEventPositionAsync(id, EventPosition.HealthOfficer))
        {
            await audit.LogAsync("HealthFormsBundleDenied", "Event", id);
            return Forbidden();
        }
        if (reauth.Check(Request) is { } refused) return refused;
        var ev = await db.Events.AsNoTracking().FirstOrDefaultAsync(e => e.Id == id);
        if (ev == null) return NotFound();
        var attendees = await db.EventRsvps.Where(r => r.EventId == id && r.IsCurrent && r.Status == RsvpStatus.Yes)
            .Select(r => new
            {
                r.UserId, r.User.DisplayName, r.User.HealthDocumentId, r.User.InsuranceDocumentId, r.User.Allergies,
                formType = r.User.HealthFormType == null ? null : (r.User.HealthFormType.ShortTitle ?? r.User.HealthFormType.Title),
                r.User.HealthDocumentDate, swim = r.User.SwimClassification == null ? null : r.User.SwimClassification.Title, r.User.SwimClassificationDate
            })
            .OrderBy(r => r.DisplayName).ToListAsync();
        var members = new List<HealthPacket.Member>();
        var summary = new List<HealthPacket.Summary>();
        // Allergies: as on the roster (an assigned Health Officer past the access window gets the packet without them).
        var seesAllergies = await access.SeesEventAllergiesAsync(id);
        foreach (var a in attendees.DistinctBy(a => a.UserId))
        {
            var items = new List<HealthPacket.Item>();
            if ((a.HealthDocumentId != null || a.InsuranceDocumentId != null) && await access.CanViewHealthAsync(a.UserId))
                foreach (var (docId, label) in new[] { (a.HealthDocumentId, "Health form"), (a.InsuranceDocumentId, "Insurance card") })
                {
                    if (docId is not int did) continue;
                    var doc = await db.Documents.AsNoTracking().FirstOrDefaultAsync(d => d.Id == did);
                    if (doc == null || doc.StoragePath == "") continue;
                    items.Add(new(label, doc.ContentType, () => storage.OpenAsync(doc.StoragePath, doc.IsEncrypted)));
                    await audit.LogAsync("HealthDocumentViewed", "Document", doc.Id, $"subject={a.UserId} via event {id} health packet ({label.ToLowerInvariant()})");
                }
            if (items.Count > 0) members.Add(new(a.DisplayName, items));
            summary.Add(new(a.DisplayName, a.formType, a.HealthDocumentDate, items.Any(i => i.Label == "Health form"),
                items.Any(i => i.Label == "Insurance card"), a.swim, a.SwimClassificationDate, seesAllergies || a.UserId == Me.Id ? a.Allergies : null));
        }
        var zone = (await NotificationSettings.LoadAsync(db)).Zone;
        var now = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, zone);
        var zoneName = zone.IsDaylightSavingTime(now) ? zone.DaylightName : zone.StandardName;
        var stamp = $"Downloaded by {Me.User!.DisplayName} on {now:yyyy-MM-dd HH:mm:ss} ({zoneName})";
        var log = HttpContext.RequestServices.GetRequiredService<ILogger<EventsController>>();
        var pdf = await HealthPacket.BuildAsync(ev.Title, members, summary, stamp,
            (name, label, ex) => log.LogWarning(ex, "Couldn't add {Label} for {Member} to the event {EventId} health packet", label, name, id));
        await audit.LogAsync("HealthPacketDownloaded", "Event", id, $"attending={summary.Count} with files={members.Count}");
        Response.Headers.CacheControl = "no-store";
        return File(pdf, "application/pdf", $"{await FileBaseAsync(ev)} health records.pdf");
    }

    /// <summary>Download names: the event's title and its start date in the unit's time zone ("Winter Campout 2027-01-15").</summary>
    private async Task<string> FileBaseAsync(Event ev)
    {
        var zone = (await NotificationSettings.LoadAsync(db)).Zone;
        var start = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(ev.StartDateTime, DateTimeKind.Utc), zone);
        var invalid = Path.GetInvalidFileNameChars().Concat("\"<>|:*?\\/").ToHashSet();
        var title = string.Join(" ", new string(ev.Title.Select(c => invalid.Contains(c) || char.IsControl(c) ? ' ' : c).ToArray())
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)).Trim('.', ' ');
        if (title.Length > 80) title = title[..80].TrimEnd();
        return $"{(title.Length == 0 ? "Event" : title)} {start:yyyy-MM-dd}";
    }

    // ───────────── Event messages ─────────────

    /// <summary>Event messages (attendees and followers), with photos. Expiring messages disappear after 24 hours.</summary>
    [HttpGet("{id:int}/messages")]
    public async Task<IActionResult> Messages(int id)
    {
        var ev = await db.Events.AsNoTracking().FirstOrDefaultAsync(e => e.Id == id);
        if (ev == null || !CanSee(ev)) return NotFound();
        var cutoff = DateTime.UtcNow.AddHours(-24);
        return Ok(await db.EventMessages.AsNoTracking().Where(m => m.EventId == id && (!m.Expires || m.PostedAt >= cutoff))
            .OrderByDescending(m => m.PostedAt).Select(m => new
            {
                m.Id, m.UserId, m.User.DisplayName, m.Message, m.PostedAt, m.Expires,
                expiresAt = m.Expires ? m.PostedAt.AddHours(24) : (DateTime?)null,
                photos = m.Photos.Select(p => p.DocumentId)
            }).ToListAsync());
    }

    public record EventMessageRequest(string Message, bool Expires, List<int>? PhotoDocumentIds);

    /// <summary>
    /// Who posts event messages: Registered Leaders attending (RSVP Yes), before, during and after the event. Once it has
    /// ended (photos, thank-yous, lost and found), also leaders who checked in at it and Event Managers.
    /// </summary>
    private async Task<bool> CanPostMessageAsync(Event ev)
    {
        if (!Me.IsAuthenticated) return false;
        var ended = DateTime.UtcNow > ev.EndDateTime;
        if (ended && IsManager) return true;
        if (!Me.IsLeader) return false;
        if (await db.EventRsvps.AnyAsync(r => r.EventId == ev.Id && r.UserId == Me.Id && r.IsCurrent && r.Status == RsvpStatus.Yes)) return true;
        return ended && await db.EventAttendances.AnyAsync(a => a.EventId == ev.Id && a.UserId == Me.Id);
    }

    /// <summary>Attending Registered Leaders; after the event, also leaders who checked in and Event Managers.</summary>
    [HttpPost("{id:int}/messages")]
    public async Task<IActionResult> PostMessage(int id, [FromBody] EventMessageRequest req)
    {
        var ev = await db.Events.AsNoTracking().FirstOrDefaultAsync(e => e.Id == id);
        if (ev == null || !CanSee(ev)) return NotFound();
        if (!await CanPostMessageAsync(ev))
            return Forbidden("Only attending Registered Leaders (and, after the event, Event Managers) can post event messages.");
        if (string.IsNullOrWhiteSpace(req.Message) && (req.PhotoDocumentIds?.Count ?? 0) == 0) return Problem400("Message is empty.");
        if (req.Message?.Trim().Length > MaxMessage) return Problem400($"A message can be at most {MaxMessage} characters.");
        if ((req.PhotoDocumentIds?.Count ?? 0) > MaxAttachments) return Problem400($"Attach at most {MaxAttachments} photos.");
        var m = new EventMessage { EventId = id, UserId = Me.Id, Message = req.Message?.Trim() ?? "", Expires = req.Expires };
        foreach (var pid in (req.PhotoDocumentIds ?? []).Distinct())
        {
            var doc = await db.Documents.FindAsync(pid);
            if (doc == null || doc.IsHealth || doc.UploadedByUserId != Me.Id) return Problem400("Photo not found.");
            m.Photos.Add(new EventMessagePhoto { DocumentId = pid });
        }
        db.EventMessages.Add(m);
        await db.SaveChangesAsync();
        return Ok(new { m.Id });
    }

    // ───────────── Equipment for event ─────────────

    /// <summary>Event Manager or Quartermaster: makes an item available for the event (only events marked as needing equipment).</summary>
    [HttpPost("{id:int}/equipment/{equipmentId:int}")]
    public async Task<IActionResult> AddEquipment(int id, int equipmentId)
    {
        if (!IsManager && !Me.Has(SystemRoles.Quartermaster) && !await access.HasEventPositionAsync(id, EventPosition.Quartermaster)) return Forbidden();
        var ev = await db.Events.FirstOrDefaultAsync(e => e.Id == id);
        if (ev == null) return NotFound();
        if (!ev.EquipmentRequired) return Problem400("This event isn't marked as needing equipment. Edit the event and tick \"Equipment required\" first.");
        var item = await db.Equipment.Where(e => e.Id == equipmentId).Select(e => new { e.MemberCheckout }).FirstOrDefaultAsync();
        if (item == null) return NotFound();
        if (!item.MemberCheckout) return Problem400("That's unit equipment. Only equipment members can check out can be offered on an event.");
        if (!await db.EventEquipment.AnyAsync(x => x.EventId == id && x.EquipmentId == equipmentId))
        {
            db.EventEquipment.Add(new EventEquipment { EventId = id, EquipmentId = equipmentId });
            await db.SaveChangesAsync();
        }
        return NoContent();
    }

    /// <summary>Event Manager or Quartermaster: removes an item from the event.</summary>
    [HttpDelete("{id:int}/equipment/{equipmentId:int}")]
    public async Task<IActionResult> RemoveEquipment(int id, int equipmentId)
    {
        if (!IsManager && !Me.Has(SystemRoles.Quartermaster) && !await access.HasEventPositionAsync(id, EventPosition.Quartermaster)) return Forbidden();
        var x = await db.EventEquipment.FirstOrDefaultAsync(x => x.EventId == id && x.EquipmentId == equipmentId);
        if (x != null) { db.EventEquipment.Remove(x); await db.SaveChangesAsync(); }
        return NoContent();
    }
}
