using Microsoft.EntityFrameworkCore;
using ScoutPages.Core.Entities;
using ScoutPages.Core.Enums;
using ScoutPages.Infrastructure.Data;

namespace ScoutPages.Api.Services;

/// <summary>Central permission rules. Health-document rules live here and only here.</summary>
public class AccessService(AppDbContext db, CurrentUser cu)
{
    /// <summary>How long after an event ends its assigned Health Officer keeps access to attendee health forms.</summary>
    public static readonly TimeSpan EventHealthAccessWindow = TimeSpan.FromDays(7);

    /// <summary>
    /// A guardian link grants something only while the member is a youth member (Scout): one who becomes an adult keeps
    /// the link on their profile, but their parent no longer acts for them (email, profile, RSVPs).
    /// </summary>
    public Task<bool> IsGuardianOfAsync(int guardianId, int scoutId) =>
        db.UserRelationships.AnyAsync(r => r.Type == RelationshipType.Guardian && r.UserId == scoutId && r.RelatedUserId == guardianId
                                           && r.User.UserType == UserType.Scout);

    public Task<List<int>> MyScoutIdsAsync() =>
        db.UserRelationships.Where(r => r.Type == RelationshipType.Guardian && r.RelatedUserId == cu.Id && r.User.UserType == UserType.Scout)
            .Select(r => r.UserId).ToListAsync();

    /// <summary>Self, a guardian of the user, or a User Manager.</summary>
    public async Task<bool> CanActForUserAsync(int userId) =>
        userId == cu.Id || cu.Has(SystemRoles.UserManager) || await IsGuardianOfAsync(cu.Id, userId);

    // ───────────── Health (HIPAA) ─────────────
    // Allowed: Health Officer role, the person the form belongs to, a guardian of that person when they
    // are a scout, and the Health Officer assigned to an event the person is attending (through the
    // event + 7 days). Nobody else: not User Managers, not Event Managers, not Event Masters.
    public async Task<bool> CanViewHealthAsync(int subjectUserId)
    {
        if (!cu.IsAuthenticated) return false;
        if (cu.Has(SystemRoles.HealthOfficer)) return true;
        if (subjectUserId == cu.Id) return true;
        var subject = await db.Users.AsNoTracking().Where(u => u.Id == subjectUserId).Select(u => new { u.UserType }).FirstOrDefaultAsync();
        if (subject == null) return false;
        if (subject.UserType == UserType.Scout && await IsGuardianOfAsync(cu.Id, subjectUserId)) return true;
        return await IsEventHealthOfficerForAsync(subjectUserId);
    }

    // ───────────── Address and allergies ─────────────
    // A member's home address: the member and User Managers only (not guardians, leaders, Health Officers or Event
    // Managers). Their allergies: the member, Health Officers, and the Health Officer assigned to an event the member is
    // attending (as for health forms). Nobody else. Where they aren't visible, responses carry null, and saves leave the
    // stored value as it is.

    public bool CanSeeAddress(int subjectUserId) =>
        cu.IsAuthenticated && (subjectUserId == cu.Id || cu.Has(SystemRoles.UserManager));

    /// <summary>Allergies without a database lookup: the member and Health Officers (see CanSeeAllergiesAsync).</summary>
    public bool CanSeeAllergiesDirectly(int subjectUserId) =>
        cu.IsAuthenticated && (subjectUserId == cu.Id || cu.Has(SystemRoles.HealthOfficer));

    public async Task<bool> CanSeeAllergiesAsync(int subjectUserId) =>
        CanSeeAllergiesDirectly(subjectUserId) || (cu.IsAuthenticated && cu.IsApproved && await IsEventHealthOfficerForAsync(subjectUserId));

    /// <summary>
    /// Allergies on one event's lists (roster, health packet): everyone for a Health Officer or the event's own assigned
    /// Health Officer (within the access window), else only the viewer's own. Decided once per list, not per row.
    /// </summary>
    public async Task<bool> SeesEventAllergiesAsync(int eventId)
    {
        if (!cu.IsAuthenticated) return false;
        if (cu.Has(SystemRoles.HealthOfficer)) return true;
        var cutoff = DateTime.UtcNow - EventHealthAccessWindow;
        return await db.EventAssignments.AnyAsync(a => a.EventId == eventId && a.UserId == cu.Id
            && a.PositionType.Builtin == EventPosition.HealthOfficer && a.Event.EndDateTime >= cutoff);
    }

    private async Task<bool> IsEventHealthOfficerForAsync(int subjectUserId)
    {
        var cutoff = DateTime.UtcNow - EventHealthAccessWindow;
        var myEvents = db.EventAssignments
            .Where(a => a.UserId == cu.Id && a.PositionType.Builtin == EventPosition.HealthOfficer && a.Event.EndDateTime >= cutoff)
            .Select(a => a.EventId);
        return await db.EventRsvps.AnyAsync(r => r.IsCurrent && r.Status == RsvpStatus.Yes && r.UserId == subjectUserId && myEvents.Contains(r.EventId));
    }

    /// <summary>
    /// Upload/replace a health form: the person, their guardian (scouts), a Health Officer, or a User Manager.
    /// Uploading never grants viewing: User Managers still can't open health forms (see CanViewHealthAsync).
    /// </summary>
    public async Task<bool> CanUploadHealthForAsync(int subjectUserId)
    {
        if (subjectUserId == cu.Id || cu.Has(SystemRoles.HealthOfficer) || cu.Has(SystemRoles.UserManager)) return true;
        var isScout = await db.Users.AnyAsync(u => u.Id == subjectUserId && u.UserType == UserType.Scout);
        return isScout && await IsGuardianOfAsync(cu.Id, subjectUserId);
    }

    // ───────────── Documents ─────────────
    public static DocumentVisibility VisibilityFor(UserType t) => t switch
    {
        UserType.RegisteredLeader or UserType.ExternalRegisteredLeader => DocumentVisibility.RegisteredLeaders,
        UserType.UnitAdult or UserType.ExternalAdult => DocumentVisibility.Guardians, // shown as "Adults"
        UserType.Scout => DocumentVisibility.Scouts,
        _ => DocumentVisibility.Private
    };

    public async Task<bool> CanViewDocumentAsync(Document doc)
    {
        if (doc.IsHealth) return cu.IsApproved && await CanViewHealthAsync(doc.UserId);
        if (doc.IsPublic || doc.Visibility.HasFlag(DocumentVisibility.Public)) return true;
        if (!cu.IsAuthenticated || !cu.IsApproved) return false;
        if (doc.UserId == cu.Id || doc.UploadedByUserId == cu.Id) return true;
        // Content Writers manage the document library, so they open any document, except private attachments of channels
        // and direct messages and of RSVPs: those follow their own rules below, as for everyone else.
        if (cu.Has(SystemRoles.ContentWriter) && !await IsPrivateAttachmentAsync(doc.Id)) return true;
        var mine = VisibilityFor(cu.Type);
        if (mine != DocumentVisibility.Private && doc.Visibility.HasFlag(mine)) return true;
        if (await db.DocumentSharedWith.AnyAsync(s => s.DocumentId == doc.Id && s.UserId == cu.Id)) return true;
        return await IsReachableThroughReferenceAsync(doc.Id);
    }

    /// <summary>
    /// A member's personal file: attached to a channel or direct message or an RSVP, or someone's profile photo. Only its
    /// uploader may attach it anywhere else, share it, publish it or replace it: being able to see one (a Youth Protection
    /// Officer sees every channel's, an Event Manager every RSVP's) doesn't let you pass it on.
    /// </summary>
    public async Task<bool> IsPersonalAsync(Document doc) =>
        doc.UploadedByUserId != cu.Id && (await IsPrivateAttachmentAsync(doc.Id) || await db.Users.AnyAsync(u => u.PhotoDocumentId == doc.Id));

    /// <summary>A document the member may attach to something they post (an event, post, message or RSVP).</summary>
    public async Task<bool> CanAttachAsync(Document doc) =>
        !doc.IsHealth && await CanViewDocumentAsync(doc) && !await IsPersonalAsync(doc);

    /// <summary>Attached to a channel or direct message, or to an RSVP.</summary>
    public async Task<bool> IsPrivateAttachmentAsync(int docId) =>
        await db.ChannelMessageDocuments.AnyAsync(d => d.DocumentId == docId)
        || await db.ChannelMessagePhotos.AnyAsync(d => d.DocumentId == docId)
        || await db.EventRsvpDocuments.AnyAsync(d => d.DocumentId == docId);

    /// <summary>A private attachment is visible to whoever can see the thing it is attached to.</summary>
    private async Task<bool> IsReachableThroughReferenceAsync(int docId)
    {
        // Profile photos and event attachments/photos: any signed-in member.
        if (await db.Users.AnyAsync(u => u.PhotoDocumentId == docId)) return true;
        // Event attachments: anyone signed in, but a draft's only for Event Managers and its creator.
        var seesDraftEvents = cu.Has(SystemRoles.EventManager) || cu.Has(SystemRoles.ContentWriter) || cu.Has(SystemRoles.HealthOfficer);
        var now = DateTime.UtcNow;
        var me = cu.Id;
        if (await db.EventDocuments.AnyAsync(d => d.DocumentId == docId
                && ((d.Event.IsPublished && (d.Event.ShowOn == null || d.Event.ShowOn <= now)) || seesDraftEvents
                    || d.Event.Editors.Any(x => x.UserId == me)))) return true;
        // Event message photos: as the event's attachments.
        if (await db.EventMessagePhotos.AnyAsync(p => p.DocumentId == docId
                && ((p.EventMessage.Event.IsPublished && (p.EventMessage.Event.ShowOn == null || p.EventMessage.Event.ShowOn <= now)) || seesDraftEvents
                    || p.EventMessage.Event.Editors.Any(x => x.UserId == me)))) return true;

        // Posts the user can see.
        var postIds = await db.PostDocuments.Where(p => p.DocumentId == docId).Select(p => p.PostId).ToListAsync();
        foreach (var pid in postIds)
        {
            var post = await db.Posts.FindAsync(pid);
            if (post != null && (CanViewPost(post) || await IsPostEditorAsync(pid))) return true;
        }

        // Channel attachments: members and the Youth Protection Officer (a message marked deleted: only the officer).
        var ypo = cu.Has(SystemRoles.YouthProtectionOfficer);
        var channelIds = await db.ChannelMessageDocuments.Where(d => d.DocumentId == docId && (d.ChannelMessage.RemovedAt == null || ypo)).Select(d => d.ChannelMessage.ChannelId)
            .Concat(db.ChannelMessagePhotos.Where(d => d.DocumentId == docId && (d.ChannelMessage.RemovedAt == null || ypo)).Select(d => d.ChannelMessage.ChannelId)).ToListAsync();
        foreach (var cid in channelIds.Distinct())
            if (await CanViewChannelAsync(cid)) return true;

        // RSVP attachments: the attendee, their guardians, Event Managers and the event's Event Master.
        var rsvps = await db.EventRsvpDocuments.Where(d => d.DocumentId == docId).Select(d => new { d.Rsvp.UserId, d.Rsvp.EventId }).ToListAsync();
        foreach (var r in rsvps)
        {
            if (r.UserId == cu.Id || cu.Has(SystemRoles.EventManager) || await IsGuardianOfAsync(cu.Id, r.UserId)) return true;
            if (await HasEventPositionAsync(r.EventId, EventPosition.EventMaster)) return true;
        }
        return false;
    }

    /// <summary>Published and within its show-on / hide-after dates: what members and the public can see.</summary>
    public static bool IsShown(Post p, DateTime now) => p.IsPublished && (p.ShowOn == null || p.ShowOn <= now) && (p.HideAfter == null || p.HideAfter > now);
    /// <summary>Published and past its show-on date.</summary>
    public static bool IsShown(Event e, DateTime now) => e.IsPublished && (e.ShowOn == null || e.ShowOn <= now);

    public bool CanViewPost(Post p)
    {
        if (!IsShown(p, DateTime.UtcNow)) return cu.IsAuthenticated && cu.Has(SystemRoles.ContentWriter);
        if (p.IsPublic) return true;
        if (!cu.IsAuthenticated) return false;
        if (p.AuthorUserId == cu.Id || cu.Has(SystemRoles.ContentWriter)) return true;
        return p.Audience == UserType.None || (p.Audience & cu.Type) != 0;
    }

    /// <summary>A Content Writer let this member edit the post (they edit it; they don't see its answers).</summary>
    public Task<bool> IsPostEditorAsync(int postId) =>
        cu.IsAuthenticated ? db.PostEditors.AnyAsync(e => e.PostId == postId && e.UserId == cu.Id) : Task.FromResult(false);

    /// <summary>Content Writers, and the members they let edit this post.</summary>
    public async Task<bool> CanEditPostAsync(int postId) =>
        cu.IsAuthenticated && cu.IsApproved && (cu.Has(SystemRoles.ContentWriter) || await IsPostEditorAsync(postId));

    // ───────────── Events ─────────────
    /// <summary>An Event Manager let this member edit the event (its details only: no roster, RSVPs or attendance).</summary>
    public Task<bool> IsEventEditorAsync(int eventId) =>
        cu.IsAuthenticated ? db.EventEditors.AnyAsync(e => e.EventId == eventId && e.UserId == cu.Id) : Task.FromResult(false);

    /// <summary>Event Managers, and the members they let edit this event.</summary>
    public async Task<bool> CanEditEventAsync(int eventId) =>
        cu.IsAuthenticated && cu.IsApproved && (cu.Has(SystemRoles.EventManager) || await IsEventEditorAsync(eventId));

    public Task<bool> HasEventPositionAsync(int eventId, EventPosition position) =>
        db.EventAssignments.AnyAsync(a => a.EventId == eventId && a.UserId == cu.Id && a.PositionType.Builtin == position);

    public async Task<bool> CanViewEventRosterAsync(int eventId) =>
        cu.Has(SystemRoles.EventManager) || cu.Has(SystemRoles.HealthOfficer)
        || await HasEventPositionAsync(eventId, EventPosition.EventMaster)
        || await HasEventPositionAsync(eventId, EventPosition.HealthOfficer);

    // ───────────── Channels ─────────────
    public async Task<bool> IsChannelMemberAsync(int channelId) =>
        cu.IsAuthenticated && await db.ChannelMembers.AnyAsync(m => m.ChannelId == channelId && m.UserId == cu.Id);

    public async Task<bool> CanViewChannelAsync(int channelId) =>
        cu.Has(SystemRoles.YouthProtectionOfficer) || await IsChannelMemberAsync(channelId);
}
