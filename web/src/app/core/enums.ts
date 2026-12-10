/** Member types (flags; the numbers are stored). The guardian relationship is separate from the Unit Adult type. */
export const UserType = { Scout: 1, UnitAdult: 2, RegisteredLeader: 4, ExternalRegisteredLeader: 8, ExternalAdult: 16 } as const;
/** Member type names (type 1 is "Scout" in the code and stored data; it's shown as Youth). */
export const userTypeLabels: Record<number, string> = {
  1: 'Youth', 2: 'Unit Adult', 4: 'Unit Registered Leader', 8: 'External Registered Leader', 16: 'External Adult',
};
/** The same, plural ("Youth", "Unit Adults"…). */
export const userTypePlurals: Record<number, string> = {
  1: 'Youth', 2: 'Unit Adults', 4: 'Unit Registered Leaders', 8: 'External Registered Leaders', 16: 'External Adults',
};
export const userTypeOptions = [1, 2, 4, 8, 16].map(v => ({ value: v, label: userTypeLabels[v], plural: userTypePlurals[v] }));
/** Unit or External Registered Leaders (they count toward the two-adult rule in channels). */
/**
 * How much a member type can do, for "the same or less" (as the server's UserTypeNames.Rank): Unit Registered Leader 4,
 * External Registered Leader 3, Unit Adult and External Adult 2, Scout 1. Invitations can be for a type up to the sender's.
 */
export const userTypeRank = (t: number) => t === UserType.RegisteredLeader ? 4 : t === UserType.ExternalRegisteredLeader ? 3
  : t === UserType.UnitAdult || t === UserType.ExternalAdult ? 2 : t === UserType.Scout ? 1 : 0;
export const isRegisteredLeader = (userType: number) => (userType & (UserType.RegisteredLeader | UserType.ExternalRegisteredLeader)) !== 0;
export function flagLabels(value: number, labels: Record<number, string>): string {
  const parts = Object.keys(labels).map(Number).filter(k => (value & k) === k && k !== 0).map(k => labels[k]);
  return parts.length ? parts.join(', ') : 'Everyone';
}
export const orgTypeLabels: Record<number, string> = { 1: 'Troop', 2: 'Pack', 3: 'Admin', 4: 'Custom' };
/** What a unit calls its small groups: dens (pack), patrols (troop) or groups (custom). */
export const groupWord = (unitType: number | undefined) => (unitType === 2 ? 'Den' : unitType === 4 ? 'Group' : 'Patrol');
export const rsvpLabels: Record<number, string> = { 1: 'Yes', 2: 'No', 3: 'Want to', 4: 'Interested' };
/** The order RSVP choices are offered in. */
export const rsvpOrder = [1, 3, 4, 2];
/** Only youth and registered leaders can hold event positions. */
export const canHoldEventPosition = (userType: number) => (userType & (UserType.Scout | UserType.RegisteredLeader)) !== 0;
export const genderOptions = ['Male', 'Female', 'Other'];
/** Member types that must give a gender and date of birth. */
export const needsGender = (userType: number) => userType === UserType.Scout || userType === UserType.RegisteredLeader;
export const questionTypeLabels: Record<number, string> = { 1: 'Yes / No', 2: 'Select one', 3: 'Select many', 4: 'Rank choice' };
export const docTypeLabels: Record<number, string> = { 1: 'General', 2: 'Form', 4: 'Flyer', 8: 'Health' };
export const visibilityLabels: Record<number, string> = { 1: 'Public', 2: 'Registered Leaders', 4: 'Adults', 8: 'Youth' };
export const conditionLabels: Record<number, string> = { 1: 'New', 2: 'Good', 3: 'Fair', 4: 'Poor', 5: 'Damaged', 6: 'Lost' };
export const relationshipLabels: Record<number, string> = { 1: 'Guardian', 2: 'Emergency contact' };
export const Roles = {
  SystemManager: 'System Manager', UserManager: 'User Manager', EventManager: 'Event Manager', ContentWriter: 'Content Writer',
  HealthOfficer: 'Health Officer', Quartermaster: 'Quartermaster', YouthProtectionOfficer: 'Youth Protection Officer'
};
export const entries = (m: Record<number, string>) => Object.entries(m).map(([k, v]) => ({ value: +k, label: v }));
export const hasFlag = (v: number, f: number) => (v & f) !== 0;
export const flip = (v: number, f: number) => v ^ f;
