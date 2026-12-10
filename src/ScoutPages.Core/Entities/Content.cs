using ScoutPages.Core.Enums;

namespace ScoutPages.Core.Entities;

public class Post : BaseEntity
{
    public string Title { get; set; } = string.Empty;
    /// <summary>Created by System > "Add sample …"; removed by the matching "Remove sample …" button.</summary>
    public bool IsSample { get; set; }
    public string Description { get; set; } = string.Empty;
    /// <summary>Which user types the post is for (None = everyone).</summary>
    public UserType Audience { get; set; }
    public bool IsPublic { get; set; }
    public bool ReadRsvpRequired { get; set; }
    /// <summary>Drafts are visible only to their author and the people who manage them (see the controllers).</summary>
    public bool IsPublished { get; set; } = true;
    /// <summary>When it was first published (emails go out then, or at ShowOn if that's later).</summary>
    public DateTime? PublishedAt { get; set; }
    /// <summary>A published post stays hidden from members and the public until then (null: as soon as it's published).</summary>
    public DateTime? ShowOn { get; set; }
    /// <summary>Hidden from members and the public after this (null: never).</summary>
    public DateTime? HideAfter { get; set; }
    /// <summary>The audience email waits for ShowOn (sent by ScheduledAnnouncements).</summary>
    public bool NotifyPending { get; set; }
    /// <summary>One of the attached images, shown as a header (wide) or beside the text (tall). See FocusImage.</summary>
    public int? FocusDocumentId { get; set; }
    /// <summary>
    /// A page rather than news: left out of the post lists. With a PageSlug it's at /pages/{slug}; without one it's shown
    /// at the top of the home page, above events and posts. Who sees it follows the same rules as posts.
    /// </summary>
    public bool IsPage { get; set; }
    /// <summary>Lowercase letters, digits and hyphens; unique among the unit's pages. Null: home page content.</summary>
    public string? PageSlug { get; set; }
    public int AuthorUserId { get; set; }
    public User Author { get; set; } = null!;
    public ICollection<PostDocument> Documents { get; set; } = new List<PostDocument>();
    public ICollection<PostRsvp> Rsvps { get; set; } = new List<PostRsvp>();
    public ICollection<PostQuestion> Questions { get; set; } = new List<PostQuestion>();
    /// <summary>Members a Content Writer let edit this post (see <see cref="PostEditor"/>).</summary>
    public ICollection<PostEditor> Editors { get; set; } = new List<PostEditor>();
}

/// <summary>
/// A member a Content Writer let edit one post: its text, audience, questions and attachments. Editing gives nothing
/// else: not the answers or who has read it, and not publishing, deleting or adding other editors.
/// </summary>
public class PostEditor : BaseEntity
{
    public int PostId { get; set; }
    public Post Post { get; set; } = null!;
    public int UserId { get; set; }
    public User User { get; set; } = null!;
    public int AddedByUserId { get; set; }
}

/// <summary>A question on a post (a survey). Like event RSVP questions, without costs. Answering counts as reading the post.</summary>
public class PostQuestion : BaseEntity
{
    public int PostId { get; set; }
    public Post Post { get; set; } = null!;
    public string Text { get; set; } = string.Empty;
    public QuestionType Type { get; set; }
    public bool IsRequired { get; set; }
    public int SortOrder { get; set; }
    /// <summary>RankChoice: how many items must be ranked. SelectMany: max selections (0 = unlimited).</summary>
    public int ChoiceCount { get; set; }
    /// <summary>When set, the options come from this managed list (see ListOptions) instead of being typed in.</summary>
    public int? ListId { get; set; }
    /// <summary>Who the question is for (Scouts, Unit Adults, Unit Registered Leaders); None = everyone. Others don't see it.</summary>
    public UserType ForUserTypes { get; set; }
    public ICollection<PostQuestionOption> Options { get; set; } = new List<PostQuestionOption>();
}

public class PostQuestionOption : BaseEntity, IListOption
{
    public int QuestionId { get; set; }
    public PostQuestion Question { get; set; } = null!;
    public string Text { get; set; } = string.Empty;
    public int SortOrder { get; set; }
    /// <summary>The list item this option was made from, for questions that use a list.</summary>
    public int? ListItemId { get; set; }
    public bool Excluded { get; set; }
}

/// <summary>
/// A member's answers to a post's questions. Changing them adds a new row and clears IsCurrent on the previous one,
/// so earlier answers are kept.
/// </summary>
public class PostResponse : BaseEntity
{
    public int PostId { get; set; }
    public Post Post { get; set; } = null!;
    public int UserId { get; set; }
    public User User { get; set; } = null!;
    public bool IsCurrent { get; set; } = true;
    public ICollection<PostAnswer> Answers { get; set; } = new List<PostAnswer>();
}

public class PostAnswer : BaseEntity
{
    public int ResponseId { get; set; }
    public PostResponse Response { get; set; } = null!;
    public int QuestionId { get; set; }
    public bool? BoolValue { get; set; }
    public int? OptionId { get; set; }
    /// <summary>RankChoice: 1 = first choice.</summary>
    public int? Rank { get; set; }
}

public class PostDocument : BaseEntity
{
    public int PostId { get; set; }
    public Post Post { get; set; } = null!;
    public int DocumentId { get; set; }
    public Document Document { get; set; } = null!;
}

/// <summary>"I have read this" acknowledgement.</summary>
public class PostRsvp : BaseEntity
{
    public int PostId { get; set; }
    public Post Post { get; set; } = null!;
    public int UserId { get; set; }
    public User User { get; set; } = null!;
    public DateTime RsvpAt { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// Immutable stored file. Replacing a document creates a new row; the old row points at its
/// replacement and every reference is moved to the new copy.
/// </summary>
public class Document : BaseEntity
{
    /// <summary>The user the document belongs to (for health documents: the person the form is about).</summary>
    public int UserId { get; set; }
    public User User { get; set; } = null!;
    public int UploadedByUserId { get; set; }
    public bool IsPublic { get; set; }
    public string StoragePath { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    /// <summary>From the FileTypes allow-list, not from the browser.</summary>
    public string ContentType { get; set; } = "application/octet-stream";
    /// <summary>Lower-case file extension including the dot (".pdf").</summary>
    public string Extension { get; set; } = string.Empty;
    public long FileSizeBytes { get; set; }
    public bool IsEncrypted { get; set; }
    public DocumentVisibility Visibility { get; set; }
    public DocumentType DocumentType { get; set; } = DocumentType.General;
    public string? Title { get; set; }
    /// <summary>Health documents: the date the form was completed.</summary>
    public DateOnly? CompletedOn { get; set; }
    public int? HealthFormTypeId { get; set; }
    /// <summary>Before health form types were configurable (see User.HealthDocumentType).</summary>
    public HealthDocumentType? HealthDocumentType { get; set; }
    public int? ReplacedByDocumentId { get; set; }
    public int? ReplacesDocumentId { get; set; }
    public ICollection<DocumentSharedWith> SharedWith { get; set; } = new List<DocumentSharedWith>();

    public bool IsHealth => DocumentType.HasFlag(DocumentType.Health);
}

public class DocumentSharedWith : BaseEntity
{
    public int DocumentId { get; set; }
    public Document Document { get; set; } = null!;
    public int UserId { get; set; }
    public User User { get; set; } = null!;
}

public class Equipment : BaseEntity
{
    public string Title { get; set; } = string.Empty;
    /// <summary>Created by System > "Add sample …"; removed by the matching "Remove sample …" button.</summary>
    public bool IsSample { get; set; }
    public string? AssetTag { get; set; }
    /// <summary>What kind of gear it is ("Tent", "Stove"): typed by the Quartermaster, suggested from other items.</summary>
    public string? Type { get; set; }
    /// <summary>
    /// Members can check it out themselves (tents, sleeping pads), and it can be offered on events. Otherwise it's unit
    /// equipment (trailer, canoes, the big stove): only Quartermasters check it out, and it never shows on events.
    /// </summary>
    public bool MemberCheckout { get; set; } = true;
    public EquipmentCondition Condition { get; set; } = EquipmentCondition.Good;
    public string? Location { get; set; }
    public DateOnly? DateAcquired { get; set; }
    public DateOnly? DateRetired { get; set; }
    public ICollection<EquipmentCheckout> Checkouts { get; set; } = new List<EquipmentCheckout>();
}

public class EquipmentCheckout : BaseEntity
{
    public int EquipmentId { get; set; }
    public Equipment Equipment { get; set; } = null!;
    public int UserId { get; set; }
    public User User { get; set; } = null!;
    public int CheckedOutByUserId { get; set; }
    public DateTime CheckoutDate { get; set; } = DateTime.UtcNow;
    public EquipmentCondition CheckoutCondition { get; set; }
    public DateTime? CheckinDate { get; set; }
    public EquipmentCondition? CheckinCondition { get; set; }
    /// <summary>What the person checking it in noted about its condition (damage, missing parts...).</summary>
    public string? CheckinNotes { get; set; }
    public int? CheckedInByUserId { get; set; }
    public int? EventId { get; set; }
    public Event? Event { get; set; }
}

/// <summary>Equipment made available for an event.</summary>
public class EventEquipment : BaseEntity
{
    public int EventId { get; set; }
    public Event Event { get; set; } = null!;
    public int EquipmentId { get; set; }
    public Equipment Equipment { get; set; } = null!;
}

public class Channel : BaseEntity
{
    public string Name { get; set; } = string.Empty;
    /// <summary>Created by System > "Add sample channels"; removed by "Remove sample channels".</summary>
    public bool IsSample { get; set; }
    public int CreatedByUserId { get; set; }
    /// <summary>True while the channel lacks two qualifying adult leaders.</summary>
    public bool IsDisabled { get; set; }
    public ICollection<ChannelMember> Members { get; set; } = new List<ChannelMember>();
    public ICollection<ChannelMessage> Messages { get; set; } = new List<ChannelMessage>();
    /// <summary>Whole dens/patrols or member types in the channel (only Youth Protection Officers add or remove them).</summary>
    public ICollection<ChannelGroup> Groups { get; set; } = new List<ChannelGroup>();
}

/// <summary>
/// A den/patrol (UnitId) or a member type (UserType) whose members are all in a channel. Members join and leave it as
/// they join or leave the group (see ChannelGroups); only Youth Protection Officers add or remove groups, and only they
/// can delete a channel that has any.
/// </summary>
public class ChannelGroup : BaseEntity
{
    public int ChannelId { get; set; }
    public Channel Channel { get; set; } = null!;
    /// <summary>A den or patrol; null for a member type.</summary>
    public int? UnitId { get; set; }
    public Unit? Unit { get; set; }
    /// <summary>A member type (one flag); None for a den or patrol.</summary>
    public UserType UserType { get; set; }
    public int AddedByUserId { get; set; }
}

public class ChannelMember : BaseEntity
{
    public int ChannelId { get; set; }
    public Channel Channel { get; set; } = null!;
    public int UserId { get; set; }
    public User User { get; set; } = null!;
    public int AddedByUserId { get; set; }
    public DateTime AddedAt { get; set; } = DateTime.UtcNow;
    /// <summary>When the member last had the channel open; later messages from others are unread.</summary>
    public DateTime? LastReadAt { get; set; }
    public bool IsFavorite { get; set; }
    /// <summary>In the channel only through one of its groups (a den/patrol or member type), not added by name.</summary>
    public bool ViaGroup { get; set; }
    /// <summary>Someone @mentioned the member since they last opened the channel: important until they do.</summary>
    public DateTime? MentionedAt { get; set; }
}

public class ChannelMessage : BaseEntity
{
    public int ChannelId { get; set; }
    public Channel Channel { get; set; } = null!;
    public int UserId { get; set; }
    public User User { get; set; } = null!;
    public string Message { get; set; } = string.Empty;
    public DateTime SentAt { get; set; } = DateTime.UtcNow;
    /// <summary>When the sender last changed the text (earlier text is kept in <see cref="Edits"/>).</summary>
    public DateTime? EditedAt { get; set; }
    /// <summary>
    /// Marked deleted by the sender or a Youth Protection Officer: members see that it was deleted, not what it said.
    /// The message itself is kept for Youth Protection Officers (youth protection records).
    /// </summary>
    public DateTime? RemovedAt { get; set; }
    public int? RemovedByUserId { get; set; }
    public User? RemovedBy { get; set; }
    public ICollection<ChannelMessagePhoto> Photos { get; set; } = new List<ChannelMessagePhoto>();
    public ICollection<ChannelMessageDocument> Documents { get; set; } = new List<ChannelMessageDocument>();
    public ICollection<ChannelMessageEdit> Edits { get; set; } = new List<ChannelMessageEdit>();
}

/// <summary>A message's text before an edit (youth protection: what was said is never lost).</summary>
public class ChannelMessageEdit : BaseEntity
{
    public int ChannelMessageId { get; set; }
    public ChannelMessage ChannelMessage { get; set; } = null!;
    public string PreviousMessage { get; set; } = string.Empty;
    public DateTime EditedAt { get; set; } = DateTime.UtcNow;
}

public class ChannelMessagePhoto : BaseEntity
{
    public int ChannelMessageId { get; set; }
    public ChannelMessage ChannelMessage { get; set; } = null!;
    public int DocumentId { get; set; }
    public Document Document { get; set; } = null!;
}

public class ChannelMessageDocument : BaseEntity
{
    public int ChannelMessageId { get; set; }
    public ChannelMessage ChannelMessage { get; set; } = null!;
    public int DocumentId { get; set; }
    public Document Document { get; set; } = null!;
}

/// <summary>
/// An email a member sent from Email members, kept as sent (subject, Markdown, recipients and the HTML itself). The
/// sender and the unit's Youth Protection Officers can read it; nobody can change or remove it.
/// </summary>
public class SentEmail : BaseEntity
{
    public int SenderUserId { get; set; }
    public User Sender { get; set; } = null!;
    public DateTime SentAt { get; set; } = DateTime.UtcNow;
    /// <summary>Who it was addressed to, as the sender chose it: "Whole unit", "Patrol: Eagles", "Youth, Unit Adults".</summary>
    public string Audience { get; set; } = string.Empty;
    public string Subject { get; set; } = string.Empty;
    /// <summary>The message as written (Markdown); also the plain-text part of the email.</summary>
    public string Body { get; set; } = string.Empty;
    /// <summary>The HTML part exactly as sent: the unit's header and footer and the rendered message.</summary>
    public string Html { get; set; } = string.Empty;
    public int RecipientCount { get; set; }
    /// <summary>One recipient per line: "Name &lt;email&gt;" (guardians copied and the sender's own copy included).</summary>
    public string Recipients { get; set; } = string.Empty;
}
