using ScoutPages.Core.Enums;

namespace ScoutPages.Core.Entities;

public class Event : BaseEntity
{
    public string Title { get; set; } = string.Empty;
    /// <summary>Created by System > "Add sample …"; removed by the matching "Remove sample …" button.</summary>
    public bool IsSample { get; set; }
    public string? Description { get; set; }
    public string? Location { get; set; }
    public int? MinAge { get; set; }
    public int? MinRankId { get; set; }
    public Rank? MinRank { get; set; }
    public DateTime StartDateTime { get; set; }
    public DateTime EndDateTime { get; set; }
    /// <summary>Which user types should RSVP.</summary>
    public UserType RsvpUserTypes { get; set; } = UserType.Scout | UserType.RegisteredLeader;
    public bool IsPublic { get; set; }
    /// <summary>Drafts are visible only to their author and the people who manage them (see the controllers).</summary>
    public bool IsPublished { get; set; } = true;
    /// <summary>When it was first published (emails go out then).</summary>
    public DateTime? PublishedAt { get; set; }
    /// <summary>A published event stays hidden from members and the public until then (null: as soon as it's published).</summary>
    public DateTime? ShowOn { get; set; }
    /// <summary>The members' email waits for ShowOn (sent by ScheduledAnnouncements).</summary>
    public bool NotifyPending { get; set; }
    /// <summary>Attendance is taken (by Event Managers and the Event Master; see EventAttendance).</summary>
    public bool AttendanceEnabled { get; set; }
    /// <summary>Members can also check themselves in, from 2 hours before it starts until 6 hours after it ends.</summary>
    public bool SelfCheckIn { get; set; }
    /// <summary>Null means RSVP until the event ends.</summary>
    public DateTime? RsvpBy { get; set; }
    /// <summary>Drivers are needed: attending leaders are asked whether they can drive, and their seats must fit everyone
    /// (see EventCoverage). Stored in the old count column (any count above 0 is yes).</summary>
    public bool DriversNeeded { get; set; }
    /// <summary>The outing needs unit equipment (tents, stoves…), so the Quartermaster should plan for it.</summary>
    public bool EquipmentRequired { get; set; }
    public int? SwimClassificationId { get; set; }
    public SwimClassification? SwimClassification { get; set; }
    public int CreatedByUserId { get; set; }
    /// <summary>One of the attached images, shown as a header (wide) or beside the text (tall). See FocusImage.</summary>
    public int? FocusDocumentId { get; set; }

    public DateTime EffectiveRsvpBy => RsvpBy ?? EndDateTime;

    public ICollection<EventUnit> Units { get; set; } = new List<EventUnit>();
    public ICollection<EventCost> Costs { get; set; } = new List<EventCost>();
    public ICollection<EventQuestion> Questions { get; set; } = new List<EventQuestion>();
    public ICollection<EventRsvp> Rsvps { get; set; } = new List<EventRsvp>();
    public ICollection<EventDocument> Documents { get; set; } = new List<EventDocument>();
    public ICollection<EventEquipment> Equipment { get; set; } = new List<EventEquipment>();
    /// <summary>Members an Event Manager let edit this event (see <see cref="EventEditor"/>).</summary>
    public ICollection<EventEditor> Editors { get; set; } = new List<EventEditor>();
}

public class EventUnit : BaseEntity
{
    public int EventId { get; set; }
    public Event Event { get; set; } = null!;
    public int UnitId { get; set; }
    public Unit Unit { get; set; } = null!;
}

/// <summary>Cost tier: applies when the attendee's first "Yes" was on or before AppliesUntil (null = final/late price).</summary>
public class EventCost : BaseEntity
{
    public int EventId { get; set; }
    public Event Event { get; set; } = null!;
    public string Label { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public DateTime? AppliesUntil { get; set; }
    /// <summary>Optional: only charged to these user types (None = everyone).</summary>
    public UserType AppliesToUserTypes { get; set; }
}

public class EventQuestion : BaseEntity
{
    public int EventId { get; set; }
    public Event Event { get; set; } = null!;
    public string Text { get; set; } = string.Empty;
    public QuestionType Type { get; set; }
    public bool IsRequired { get; set; }
    public int SortOrder { get; set; }
    /// <summary>Boolean questions: cost added when answered Yes.</summary>
    public decimal YesCost { get; set; }
    /// <summary>RankChoice: how many items must be ranked. SelectMany: max selections (0 = unlimited).</summary>
    public int ChoiceCount { get; set; }
    /// <summary>When set, the options come from this managed list (see ListOptions) instead of being typed in.</summary>
    public int? ListId { get; set; }
    /// <summary>Who the question is for (Scouts, Unit Adults, Unit Registered Leaders); None = everyone. Others don't see it.</summary>
    public UserType ForUserTypes { get; set; }
    public ICollection<EventQuestionOption> Options { get; set; } = new List<EventQuestionOption>();
}

public class EventQuestionOption : BaseEntity, IListOption
{
    public int QuestionId { get; set; }
    public EventQuestion Question { get; set; } = null!;
    public string Text { get; set; } = string.Empty;
    public decimal AdditionalCost { get; set; }
    public int SortOrder { get; set; }
    /// <summary>The list item this option was made from, for questions that use a list.</summary>
    public int? ListItemId { get; set; }
    public bool Excluded { get; set; }
    /// <summary>A list item's cost set for this event: kept when the list's cost changes (otherwise it follows the list).</summary>
    public bool CustomCost { get; set; }
}

/// <summary>
/// One row per RSVP submission. Rows are never updated in place: a change adds a new row and
/// clears IsCurrent on the previous one, so the full history is retained.
/// </summary>
/// <summary>Someone was at the event: checked in by an Event Manager or the Event Master, or by themselves.</summary>
public class EventAttendance : BaseEntity
{
    public int EventId { get; set; }
    public Event Event { get; set; } = null!;
    public int UserId { get; set; }
    public User User { get; set; } = null!;
    public DateTime CheckedInAt { get; set; } = DateTime.UtcNow;
    public int RecordedByUserId { get; set; }
    /// <summary>They checked themselves in (rather than being marked present).</summary>
    public bool SelfCheckIn { get; set; }
}

/// <summary>
/// A check-in link for an event: opens the check-in station without signing in (for a locked-down computer at the sign-in
/// table), and can only check people in and out of that event. Made by an Event Manager or the Event Master; it stops
/// working when it expires (when the event's check-in closes) or is turned off (deleted).
/// </summary>
public class EventKioskLink : BaseEntity
{
    public int EventId { get; set; }
    public Event Event { get; set; } = null!;
    /// <summary>SHA-256 of the link's token (the link is found by it).</summary>
    public string TokenHash { get; set; } = string.Empty;
    /// <summary>The token, encrypted with the server's Data Protection keys, to show the link again.</summary>
    public string TokenProtected { get; set; } = string.Empty;
    public int CreatedByUserId { get; set; }
    public User CreatedBy { get; set; } = null!;
    public DateTime ExpiresAt { get; set; }
}

public class EventRsvp : BaseEntity
{
    public int EventId { get; set; }
    public Event Event { get; set; } = null!;
    public int UserId { get; set; }
    public User User { get; set; } = null!;
    /// <summary>Who submitted this response (the user, a guardian, or an event manager).</summary>
    public int SubmittedByUserId { get; set; }
    public RsvpStatus Status { get; set; }
    public bool IsCurrent { get; set; } = true;
    public bool IsLocked { get; set; }

    // Scouts require guardian confirmation
    public bool RequiresGuardianConfirmation { get; set; }
    public int? GuardianConfirmedByUserId { get; set; }
    public DateTime? GuardianConfirmedAt { get; set; }

    // Registered leaders
    public bool? AvailableToDrive { get; set; }
    public int? VehicleSeats { get; set; }
    public bool? ContactIfAssistanceRequired { get; set; }

    public int? EmergencyContactUserId { get; set; }
    public User? EmergencyContact { get; set; }
    public string? Notes { get; set; }

    public ICollection<EventQuestionResponse> QuestionResponses { get; set; } = new List<EventQuestionResponse>();
    public ICollection<EventRsvpDocument> Documents { get; set; } = new List<EventRsvpDocument>();
}

public class EventQuestionResponse : BaseEntity
{
    public int RsvpId { get; set; }
    public EventRsvp Rsvp { get; set; } = null!;
    public int QuestionId { get; set; }
    public EventQuestion Question { get; set; } = null!;
    public bool? BoolValue { get; set; }
    public int? OptionId { get; set; }
    public EventQuestionOption? Option { get; set; }
    /// <summary>RankChoice: 1 = first choice.</summary>
    public int? Rank { get; set; }
}

public class EventRsvpDocument : BaseEntity
{
    public int RsvpId { get; set; }
    public EventRsvp Rsvp { get; set; } = null!;
    public int DocumentId { get; set; }
    public Document Document { get; set; } = null!;
}

/// <summary>Event position assignment (not selectable by the registrant). Assigned by an Event Manager.</summary>
public class EventAssignment : BaseEntity
{
    public int EventId { get; set; }
    public Event Event { get; set; } = null!;
    public int UserId { get; set; }
    public User User { get; set; } = null!;
    public int PositionTypeId { get; set; }
    public EventPositionType PositionType { get; set; } = null!;
    public int AssignedByUserId { get; set; }
}

/// <summary>A position people can hold at an event (Event Master, Grubmaster…), kept on the Admin page.</summary>
public class EventPositionType : BaseEntity
{
    public string Title { get; set; } = string.Empty;
    /// <summary>Which built-in position this is (its permissions come from that); null for positions added on the Admin page.</summary>
    public EventPosition? Builtin { get; set; }
    /// <summary>Null = used by packs and troops.</summary>
    public OrgType? OrgType { get; set; }
}

public class EventDocument : BaseEntity
{
    public int EventId { get; set; }
    public Event Event { get; set; } = null!;
    public int DocumentId { get; set; }
    public Document Document { get; set; } = null!;
}

public class EventMessage : BaseEntity
{
    public int EventId { get; set; }
    public Event Event { get; set; } = null!;
    public int UserId { get; set; }
    public User User { get; set; } = null!;
    public string Message { get; set; } = string.Empty;
    public DateTime PostedAt { get; set; } = DateTime.UtcNow;
    /// <summary>When true the message is hidden 24 hours after PostedAt.</summary>
    public bool Expires { get; set; }
    public ICollection<EventMessagePhoto> Photos { get; set; } = new List<EventMessagePhoto>();
}

public class EventMessagePhoto : BaseEntity
{
    public int EventMessageId { get; set; }
    public EventMessage EventMessage { get; set; } = null!;
    public int DocumentId { get; set; }
    public Document Document { get; set; } = null!;
}

/// <summary>
/// A member an Event Manager let edit one event: its details, costs, questions and attachments. Editing gives nothing
/// else: not the roster, RSVPs, positions or attendance, and not publishing, deleting or adding other editors.
/// </summary>
public class EventEditor : BaseEntity
{
    public int EventId { get; set; }
    public Event Event { get; set; } = null!;
    public int UserId { get; set; }
    public User User { get; set; } = null!;
    public int AddedByUserId { get; set; }
}
