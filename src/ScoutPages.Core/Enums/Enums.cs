namespace ScoutPages.Core.Enums;

/// <summary>User types. Flags so events/posts can target several types.</summary>
[Flags]
/// <summary>
/// Member types (flags). Values are stored, so they never change: 2 was "Guardian" and 8 "Merit Badge Counselor".
/// The guardian relationship (RelationshipType.Guardian) is separate from the member type.
/// </summary>
public enum UserType
{
    None = 0,
    Scout = 1,
    /// <summary>Unit Adult: a parent or other adult in the unit who isn't a registered leader.</summary>
    UnitAdult = 2,
    /// <summary>Unit Registered Leader.</summary>
    RegisteredLeader = 4,
    /// <summary>External Registered Leader: a registered leader from outside the unit (merit badge counselors and the like).</summary>
    ExternalRegisteredLeader = 8,
    /// <summary>External Adult: an adult from outside the unit who isn't a registered leader.</summary>
    ExternalAdult = 16,
}

/// <summary>Member type names as people see them (UserType.Scout is shown as "Youth").</summary>
public static class UserTypes
{
    public static string Label(UserType type) => type switch
    {
        UserType.Scout => "Youth",
        UserType.UnitAdult => "Unit Adult",
        UserType.RegisteredLeader => "Unit Registered Leader",
        UserType.ExternalRegisteredLeader => "External Registered Leader",
        UserType.ExternalAdult => "External Adult",
        _ => type.ToString(),
    };
}

/// <summary>A unit's type. Admin is only for the System Admin unit (multi-unit deployments): no scouts, ranks or positions.</summary>
/// <summary>
/// A unit's program: Troop (Scouts BSA), Pack (Cub Scouts), Admin (the System Admin unit, no scouts) or Custom (any
/// other group: it makes its own ranks, positions and groups instead of the official ones).
/// </summary>
/// <summary>A unit's type. 1-5 are built in (Admin is the old System Admin type); unit types added in config/unit-types use other numbers.</summary>
public enum OrgType { Troop = 1, Pack = 2, Admin = 3, Custom = 4, District = 5 }

public static class UserTypeNames
{
    public static string Of(UserType t) => t switch
    {
        UserType.Scout => "Scout",
        UserType.UnitAdult => "Unit Adult",
        UserType.RegisteredLeader => "Unit Registered Leader",
        UserType.ExternalRegisteredLeader => "External Registered Leader",
        UserType.ExternalAdult => "External Adult",
        _ => t.ToString()
    };

    /// <summary>The name with "a" or "an": "a Scout", "an External Adult".</summary>
    public static string WithArticle(UserType t) => (Of(t).StartsWith('E') ? "an " : "a ") + Of(t);

    /// <summary>One of the five member types an account can have (not None, not a combination).</summary>
    public static bool IsSingle(UserType t) =>
        t is UserType.Scout or UserType.UnitAdult or UserType.RegisteredLeader or UserType.ExternalRegisteredLeader or UserType.ExternalAdult;

    /// <summary>
    /// How much a member type can do, for "the same or less": Unit Registered Leader 4, External Registered Leader 3, Unit
    /// Adult and External Adult 2, Scout 1 (0 for anything else). An invitation can be for a type up to the inviter's own.
    /// </summary>
    public static int Rank(UserType t) => t switch
    {
        UserType.RegisteredLeader => 4,
        UserType.ExternalRegisteredLeader => 3,
        UserType.UnitAdult or UserType.ExternalAdult => 2,
        UserType.Scout => 1,
        _ => 0,
    };
}

/// <summary>Kinds of automatic email a member can turn off (User.EmailOptOut). Messages people send and account email always come.</summary>
[Flags]
public enum EmailTopic
{
    None = 0,
    /// <summary>New events and RSVP reminders.</summary>
    Events = 1,
    /// <summary>New posts and read-and-confirm reminders.</summary>
    Posts = 2,
    /// <summary>Equipment checkout and check-in receipts, and return reminders.</summary>
    Equipment = 4,
    /// <summary>Unread messages (Messaging) listed in reminders.</summary>
    Messages = 8,
}

public enum RelationshipType
{
    /// <summary>RelatedUser is a guardian of User (User is the scout).</summary>
    Guardian = 1,
    /// <summary>RelatedUser is an emergency contact for User.</summary>
    EmergencyContact = 2
}

public enum HealthDocumentType { AB = 1, ABC = 2 }

/// <summary>Display order: Yes, Want to, Interested, No. Only Yes counts as attending.</summary>
public enum RsvpStatus { Yes = 1, No = 2, WantTo = 3, Interested = 4 }

/// <summary>
/// The built-in event positions. Each is a row in EventPositionTypes (Builtin) that can't be removed; some also give
/// access at the event (see EventPositions.GrantsAccess).
/// </summary>
public enum EventPosition
{
    SeniorPatrolLeader = 1,
    AssistantSeniorPatrolLeader = 2,
    PatrolLeader = 3,
    AssistantPatrolLeader = 4,
    Quartermaster = 5,
    EventMaster = 6,
    HealthOfficer = 7,
    Grubmaster = 8,
}

public static class EventPositions
{
    /// <summary>Youth leadership positions that only exist in a troop.</summary>
    public static bool IsTroopOnly(EventPosition p) => p is EventPosition.SeniorPatrolLeader
        or EventPosition.AssistantSeniorPatrolLeader or EventPosition.PatrolLeader or EventPosition.AssistantPatrolLeader;

    /// <summary>Built-in positions that give access at the event (rosters, health forms, equipment).</summary>
    public static bool GrantsAccess(EventPosition p) => p is not (EventPosition.PatrolLeader or EventPosition.AssistantPatrolLeader or EventPosition.Grubmaster);

    public static string Title(EventPosition p) => p switch
    {
        EventPosition.SeniorPatrolLeader => "Senior Patrol Leader",
        EventPosition.AssistantSeniorPatrolLeader => "Assistant Senior Patrol Leader",
        EventPosition.PatrolLeader => "Patrol Leader",
        EventPosition.AssistantPatrolLeader => "Assistant Patrol Leader",
        EventPosition.Quartermaster => "Quartermaster",
        EventPosition.EventMaster => "Event Master",
        EventPosition.HealthOfficer => "Health Officer",
        EventPosition.Grubmaster => "Grubmaster",
        _ => p.ToString(),
    };

    /// <summary>
    /// Always there, named by the unit type and not editable on the Admin page: Event Master and Health Officer. The
    /// other positions come from the unit type too but each unit can rename or remove them.
    /// </summary>
    public static bool IsFixed(EventPosition p) => p is EventPosition.EventMaster or EventPosition.HealthOfficer;

    /// <summary>Positions only one person can hold at an event.</summary>
    public static bool OnePerEvent(EventPosition p) => p is EventPosition.EventMaster or EventPosition.HealthOfficer;

    /// <summary>Only scouts and registered leaders can hold event positions.</summary>
    public const UserType HolderTypes = UserType.Scout | UserType.RegisteredLeader;
}

public enum QuestionType { Boolean = 1, SelectOne = 2, SelectMany = 3, RankChoice = 4 }

[Flags]
public enum DocumentVisibility
{
    Private = 0,
    Public = 1,
    RegisteredLeaders = 2,
    /// <summary>Unit Adults and External Adults (shown as "Adults").</summary>
    Guardians = 4,
    Scouts = 8
}

[Flags]
public enum DocumentType
{
    General = 1,
    Form = 2,
    Flyer = 4,
    Health = 8,
    /// <summary>A member's health insurance card. Always stored with Health, so it follows the same (HIPAA) rules.</summary>
    Insurance = 16,
    /// <summary>A picture (photo, logo, graphic). Uploads of image files that don't ask for another type get it.</summary>
    Image = 32
}

public enum EquipmentCondition { New = 1, Good = 2, Fair = 3, Poor = 4, Damaged = 5, Lost = 6 }

/// <summary>Seeded system roles. Names are stored in the Roles table.</summary>
public static class SystemRoles
{
    /// <summary>Sees server configuration. Only a System Manager can grant or remove this role.</summary>
    public const string SystemManager = "System Manager";
    public const string UserManager = "User Manager";
    public const string EventManager = "Event Manager";
    public const string ContentWriter = "Content Writer";
    public const string HealthOfficer = "Health Officer";
    public const string Quartermaster = "Quartermaster";
    public const string YouthProtectionOfficer = "Youth Protection Officer";

    public static readonly string[] All =
        [SystemManager, UserManager, EventManager, ContentWriter, HealthOfficer, Quartermaster, YouthProtectionOfficer];

    private const UserType Adults = UserType.RegisteredLeader | UserType.UnitAdult | UserType.ExternalRegisteredLeader | UserType.ExternalAdult;
    private const UserType Everyone = UserType.Scout | Adults;

    /// <summary>Member types each role applies to when first seeded. User Managers can change them afterwards.</summary>
    public static readonly IReadOnlyDictionary<string, UserType> DefaultUserTypes = new Dictionary<string, UserType>
    {
        [SystemManager] = UserType.RegisteredLeader,
        [UserManager] = UserType.RegisteredLeader,
        [EventManager] = UserType.RegisteredLeader,
        [ContentWriter] = Everyone,
        [HealthOfficer] = UserType.RegisteredLeader,
        [Quartermaster] = UserType.Scout | UserType.RegisteredLeader,
        [YouthProtectionOfficer] = UserType.RegisteredLeader,
    };

    /// <summary>The earlier defaults: roles still set to these (never customized) move to the current defaults.</summary>
    public static readonly IReadOnlyDictionary<string, UserType> PreviousDefaultUserTypes = new Dictionary<string, UserType>
    {
        [SystemManager] = Adults,
        [UserManager] = UserType.RegisteredLeader | UserType.UnitAdult,
        [EventManager] = UserType.RegisteredLeader | UserType.UnitAdult,
        [HealthOfficer] = UserType.RegisteredLeader | UserType.UnitAdult,
    };
}
