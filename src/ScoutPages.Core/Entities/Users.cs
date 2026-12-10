using Microsoft.AspNetCore.Identity;
using ScoutPages.Core.Enums;

namespace ScoutPages.Core.Entities;

public class User : IdentityUser<int>, ISoftDelete, IOrgScoped
{
    /// <summary>The unit the account belongs to. The same email can have an account in several units.</summary>
    public int OrganizationId { get; set; }
    public string DisplayName { get; set; } = string.Empty;
    /// <summary>Profile photo, stored as a Document in blob storage.</summary>
    public int? PhotoDocumentId { get; set; }
    public Document? PhotoDocument { get; set; }
    public string? Phone { get; set; }
    public string? Address { get; set; }
    public UserType UserType { get; set; }
    public bool IsActive { get; set; } = true;
    /// <summary>
    /// Set when a User Manager approves the account. Until then the member only has public-level access
    /// (see CurrentUserMiddleware). The first account is approved automatically.
    /// </summary>
    public DateTime? ApprovedAt { get; set; }
    public int? ApprovedByUserId { get; set; }
    /// <summary>Created by the System Manager's "Generate test accounts"; removed together.</summary>
    public bool IsTestAccount { get; set; }
    /// <summary>
    /// An emergency contact a member added from their profile (name, email and/or phone). It can't sign in until the
    /// person claims it with the invitation emailed to them (see Invitation.ClaimUserId); without an email it stays a
    /// contact record only.
    /// </summary>
    public bool IsContactOnly { get; set; }
    public bool IsDeleted { get; set; }
    public DateTime? DeletedAt { get; set; }
    public string? TimeZone { get; set; }
    public DateOnly? DateOfBirth { get; set; }
    /// <summary>Provider name + key of the social login used at registration (e.g. "Google:1234").</summary>
    public string? SocialProviderId { get; set; }
    public int? RankId { get; set; }
    public Rank? Rank { get; set; }
    public string? Gender { get; set; }
    /// <summary>Optional: the member's Scouting America (my.scouting) account / member ID.</summary>
    public string? ScoutAccountId { get; set; }
    /// <summary>
    /// The member's record from a remote system (Scoutbook), as JSON (MemberRecord in ScoutPages.Api): where it came from,
    /// when, and the completed ranks, merit badges, awards and positions. Saved by a System Manager's sync; shown as
    /// "Member Record" on the profile card. Null until synced.
    /// </summary>
    public string? MemberRecord { get; set; }
    /// <summary>
    /// When the member's Youth Protection Training expires (null: not known). Set by a Youth Protection Officer or by a
    /// Scoutbook sync. A registered leader whose training has lapsed gets only a Unit Adult's access (see YouthProtection).
    /// </summary>
    public DateOnly? YptExpiresOn { get; set; }
    /// <summary>Where YptExpiresOn came from: "Scoutbook" or the Youth Protection Officer who entered it.</summary>
    public string? YptSource { get; set; }
    public DateTime? YptUpdatedAt { get; set; }
    /// <summary>Secret key in the address of the member's calendar feed (see CalendarController); null until first asked for.</summary>
    public string? CalendarToken { get; set; }
    /// <summary>Two-step verification for email-and-password sign-in: "authenticator" or "email" (with TwoFactorEnabled); null when off.</summary>
    public string? MfaMethod { get; set; }
    /// <summary>Automatic email the member turned off (their own choice, on their profile).</summary>
    public EmailTopic EmailOptOut { get; set; }
    /// <summary>
    /// The member's primary emergency contact: one of their confirmed guardians or emergency contacts. Used as the
    /// default on RSVPs and first on rosters; ignored if that link is removed.
    /// </summary>
    public int? PrimaryContactUserId { get; set; }
    /// <summary>Optional free text (food, medication, insect stings...). Shown on event rosters.</summary>
    public string? Allergies { get; set; }
    public int? SwimClassificationId { get; set; }
    public SwimClassification? SwimClassification { get; set; }
    public DateOnly? SwimClassificationDate { get; set; }

    // Health (HIPAA protected: the document itself is only reachable through HealthAccess rules)
    public DateOnly? HealthDocumentDate { get; set; }
    /// <summary>Which of the unit's health forms (see <see cref="HealthFormType"/>) the member completed.</summary>
    public int? HealthFormTypeId { get; set; }
    public HealthFormType? HealthFormType { get; set; }
    /// <summary>Before health form types were configurable: A/B or A/B/C. Moved to HealthFormTypeId at startup, then cleared.</summary>
    public HealthDocumentType? HealthDocumentType { get; set; }
    public int? HealthDocumentId { get; set; }
    public Document? HealthDocument { get; set; }
    /// <summary>Health insurance card (PDF or photo): a health document, under the same rules as the health form.</summary>
    public int? InsuranceDocumentId { get; set; }
    public Document? InsuranceDocument { get; set; }

    /// <summary>Den # or Patrol.</summary>
    public int? UnitId { get; set; }
    public Unit? Unit { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? UpdatedAt { get; set; }

    public ICollection<UserPosition> Positions { get; set; } = new List<UserPosition>();
    public ICollection<UserAward> Awards { get; set; } = new List<UserAward>();
    public ICollection<UserRoleAssignment> RoleAssignments { get; set; } = new List<UserRoleAssignment>();
    /// <summary>Relationships where this user is the subject (e.g. this scout's guardians).</summary>
    public ICollection<UserRelationship> Relationships { get; set; } = new List<UserRelationship>();
    /// <summary>Relationships where this user is the related party (e.g. scouts this user is guardian of).</summary>
    public ICollection<UserRelationship> RelatedTo { get; set; } = new List<UserRelationship>();
}

/// <summary>
/// A rank, award, position or den/patrol that can have an icon/patch. The image itself is an <see cref="Icon"/> row,
/// so loading these items never loads images; the version changes on every upload so URLs can be cached forever.
/// </summary>
public interface IHasIcon
{
    string? IconVersion { get; set; }
}

/// <summary>Icon/patch image for a catalog item. The image is in the storage location (see SiteAssets); survives resets.</summary>
public class Icon : IOrgScoped
{
    public int Id { get; set; }
    public int OrganizationId { get; set; }
    /// <summary>ranks | awards | positions | units | listitems</summary>
    public string Kind { get; set; } = string.Empty;
    public int ItemId { get; set; }
    public string ContentType { get; set; } = string.Empty;
    /// <summary>Path in the storage location ("icons/ranks/...").</summary>
    public string? StoragePath { get; set; }
    /// <summary>Only for icons saved by an earlier version; moved to storage at startup, then cleared.</summary>
    public byte[]? Data { get; set; }
}

/// <summary>Den or Patrol.</summary>
public class Unit : BaseEntity, IHasIcon
{
    public string Name { get; set; } = string.Empty;
    public OrgType OrgType { get; set; }
    /// <summary>Changes on every upload, so icon URLs can be cached forever.</summary>
    public string? IconVersion { get; set; }
    /// <summary>Created with the test accounts; removed with them unless something else still uses it.</summary>
    public bool IsSample { get; set; }
}

/// <summary>Position catalog (Scoutmaster, Patrol Leader, Scribe ...).</summary>
public class Position : BaseEntity, IHasIcon
{
    public string Title { get; set; } = string.Empty;
    public OrgType OrgType { get; set; }
    public UserType UserType { get; set; }
    /// <summary>Changes on every upload, so icon URLs can be cached forever.</summary>
    public string? IconVersion { get; set; }
    /// <summary>
    /// Seniority, lowest first (the order on the Admin page's Positions tab): a member without a photo shows the icon of
    /// their highest position.
    /// </summary>
    public int Ordinal { get; set; }
}

public class UserPosition : BaseEntity
{
    public int UserId { get; set; }
    public User User { get; set; } = null!;
    public int PositionId { get; set; }
    public Position Position { get; set; } = null!;
}

public class Role : BaseEntity
{
    public string Title { get; set; } = string.Empty;
    /// <summary>Member types that can hold this role.</summary>
    public UserType UserTypes { get; set; }
}

public class UserRoleAssignment : BaseEntity
{
    public int UserId { get; set; }
    public User User { get; set; } = null!;
    public int RoleId { get; set; }
    public Role Role { get; set; } = null!;
    public int? AssignedByUserId { get; set; }
}

public class UserRelationship : BaseEntity
{
    public int UserId { get; set; }
    public User User { get; set; } = null!;
    public int RelatedUserId { get; set; }
    public User RelatedUser { get; set; } = null!;
    public RelationshipType Type { get; set; }
    public int? RequestedByUserId { get; set; }
    /// <summary>
    /// Set when the related person (the guardian or emergency contact) accepts the request. Until then the link
    /// is pending and grants nothing: the query filter hides it everywhere.
    /// </summary>
    public DateTime? ConfirmedAt { get; set; }
}

/// <summary>Award catalog (Eagle Scout, Arrow of Light, Order of the Arrow, Recruiter...). Any member can hold awards.</summary>
public class Award : BaseEntity, IHasIcon
{
    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }
    /// <summary>Changes on every upload, so icon URLs can be cached forever.</summary>
    public string? IconVersion { get; set; }
}

public class UserAward : BaseEntity
{
    public int UserId { get; set; }
    public User User { get; set; } = null!;
    public int AwardId { get; set; }
    public Award Award { get; set; } = null!;
    public DateOnly? DateEarned { get; set; }
    public string? Notes { get; set; }
    public int AwardedByUserId { get; set; }
}

public class Rank : BaseEntity, IHasIcon
{
    public string Title { get; set; } = string.Empty;
    public OrgType OrgType { get; set; }
    public int Ordinal { get; set; }
    /// <summary>Changes on every upload, so icon URLs can be cached forever.</summary>
    public string? IconVersion { get; set; }
}

/// <summary>
/// A health form a unit collects (for packs and troops, the Annual Health and Medical Record parts A/B and A/B/C), set up
/// on the Admin page like ranks: each unit has its own, for its unit type, with an optional link to the blank form.
/// </summary>
public class HealthFormType : BaseEntity
{
    public string Title { get; set; } = string.Empty;
    /// <summary>Shown on rosters and the member list (such as "A/B"); the title when blank.</summary>
    public string? ShortTitle { get; set; }
    /// <summary>Where to download the blank form (http or https).</summary>
    public string? Url { get; set; }
    public OrgType OrgType { get; set; }
    public int Ordinal { get; set; }
    public string Label => string.IsNullOrWhiteSpace(ShortTitle) ? Title : ShortTitle;
}

/// <summary>Swim test level. The same for troops and packs.</summary>
public class SwimClassification : BaseEntity
{
    public string Title { get; set; } = string.Empty;
    public int Ordinal { get; set; }
}

/// <summary>An emailed sign-up link. Only a hash of the link's token is stored. Revoking soft-deletes it.</summary>
public class Invitation : BaseEntity
{
    public string Email { get; set; } = string.Empty;
    public string? DisplayName { get; set; }
    public string TokenHash { get; set; } = string.Empty;
    /// <summary>
    /// The link's token, encrypted with the server's Data Protection keys, so the inviter can copy the link again from the
    /// invitation list. Null for invitations sent before it was kept (resend one for a link to copy).
    /// </summary>
    public string? TokenProtected { get; set; }
    public int InvitedByUserId { get; set; }
    public User InvitedBy { get; set; } = null!;
    /// <summary>Sent by a User Manager or System Manager: the new account is approved when they sign up.</summary>
    public bool AutoApprove { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime? AcceptedAt { get; set; }
    public int? AcceptedUserId { get; set; }
    /// <summary>
    /// Sent for an emergency contact added from a member's profile: signing up with it claims that contact-only account
    /// (User.IsContactOnly) instead of creating a new one. The link was emailed to the address, which confirms it.
    /// </summary>
    public int? ClaimUserId { get; set; }
    /// <summary>
    /// The member type the account will have, chosen by whoever sent it (the same as theirs or less, see
    /// UserTypeNames.Rank); signing up can't change it. Null for invitations from before it was kept (any type).
    /// </summary>
    public UserType? UserType { get; set; }
}

/// <summary>A unit's own settings (branding, features, the protected test account password…). Key is unique per unit.</summary>
public class SiteSetting : IOrgScoped
{
    public int OrganizationId { get; set; }
    public string Key { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
}

/// <summary>Append-only audit trail (health document access, role changes, etc).</summary>
public class AuditLog : IOrgScoped
{
    public long Id { get; set; }
    public int OrganizationId { get; set; }
    public DateTime At { get; set; } = DateTime.UtcNow;
    public int? UserId { get; set; }
    public string Action { get; set; } = string.Empty;
    public string? EntityType { get; set; }
    public int? EntityId { get; set; }
    public string? Detail { get; set; }
    public string? IpAddress { get; set; }
}

/// <summary>
/// A sign-in token that was signed out before it expired (POST /api/auth/logout): refused from then on. Tokens are
/// identified by their jti claim; rows can go once the token would have expired anyway. Not per unit: jti values are
/// unique across the server.
/// </summary>
public class RevokedToken
{
    public int Id { get; set; }
    public string Jti { get; set; } = string.Empty;
    public int UserId { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime RevokedAt { get; set; } = DateTime.UtcNow;
}
