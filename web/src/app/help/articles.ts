import { Roles, UserType } from '../core/enums';
import { unitTypeInfo } from '../core/unit-types';

/** The words that change with the unit's program, so articles read right for a pack, a troop or another group. */
export interface HelpWords {
  /** Cub Scout / Scout / youth member, and plurals. */
  youth: string; youths: string;
  /** den / patrol / group. */
  group: string; groups: string;
  /** Cubmaster / Scoutmaster / unit leader. */
  topLeader: string;
  /** Youth members get no email themselves (their guardians do), as in a pack. */
  pack: boolean;
  /** The unit type's official rank set ("Cub Scout", "Scouts BSA"), if it has one. */
  rankSet: string;
  /** Its standard health forms ("Scouting America health forms"), if it has them. */
  healthForms: string;
}

/** From the unit's type (see core/unit-types). */
export const helpWords = (unitType: number | undefined): HelpWords => {
  const t = unitTypeInfo(unitType);
  return { youth: t.words.youth, youths: t.words.youths, group: t.words.group, groups: t.words.groups, topLeader: t.words.topLeader,
    pack: !t.youthEmail, rankSet: t.ranks?.name ?? '', healthForms: t.healthForms?.name ?? '' };
};

/** Who's reading: an article is shown when every condition it sets matches. */
export interface HelpReader {
  userType: number;
  roles: string[];
  /** Has scouts linked to them as a guardian. */
  guardian: boolean;
  messaging: boolean;
  equipment: boolean;
  /** The unit collects health form files (otherwise members only record the form and date). */
  healthUploads: boolean;
  /** Has accounts in other units (Switch unit). */
  otherUnits: boolean;
  unitType: number | undefined;
  words: HelpWords;
}

export interface HelpArticle {
  slug: string;
  title: string;
  summary: string;
  topic: HelpTopic;
  /** Member types it's for (flags); left out = everyone. */
  types?: number;
  /** Shown to members with any of these roles (in addition to `types`, when both are set: either one is enough). */
  roles?: string[];
  /** Also shown to guardians of a youth member (when `types` doesn't already match). */
  guardians?: boolean;
  /** Only when the unit uses this feature (and, for messaging, for this member type). */
  feature?: 'messaging' | 'equipment' | 'otherUnits';
  /** Unit types it applies to (OrgType numbers); left out = every unit. */
  units?: number[];
  body: (r: HelpReader) => string;
}

export type HelpTopic = 'Getting started' | 'Events' | 'Posts and documents' | 'Messages and email' | 'Your family'
  | 'Equipment' | 'Leaders' | 'Event Manager' | 'Content Writer' | 'Quartermaster' | 'Health Officer' | 'User Manager'
  | 'Youth Protection Officer' | 'System Manager';

export const helpTopics: HelpTopic[] = ['Getting started', 'Events', 'Posts and documents', 'Messages and email', 'Your family',
  'Equipment', 'Leaders', 'Event Manager', 'Content Writer', 'Quartermaster', 'Health Officer', 'User Manager',
  'Youth Protection Officer', 'System Manager'];

const Adults = UserType.UnitAdult | UserType.RegisteredLeader | UserType.ExternalRegisteredLeader | UserType.ExternalAdult;
const Leaders = UserType.RegisteredLeader | UserType.ExternalRegisteredLeader;
const isYouth = (r: HelpReader) => r.userType === UserType.Scout;

/** Whether the reader should see the article. */
export function helpFor(a: HelpArticle, r: HelpReader): boolean {
  if (a.units && !a.units.includes(r.unitType ?? 0)) return false;
  if (a.feature === 'messaging' && !r.messaging) return false;
  if (a.feature === 'equipment' && !r.equipment) return false;
  if (a.feature === 'otherUnits' && !r.otherUnits) return false;
  if (!a.types && !a.roles && !a.guardians) return true;
  return (!!a.types && (a.types & r.userType) !== 0)
    || (!!a.roles && a.roles.some(x => r.roles.includes(x)))
    || (!!a.guardians && r.guardian);
}

export const helpArticles: HelpArticle[] = [
  // ───────────── Getting started ─────────────
  {
    slug: 'finding-your-way', topic: 'Getting started', title: 'Finding your way around',
    summary: 'What is in the menu and where to find your own settings.',
    body: r => `
The menu at the top of every page takes you to the main parts of the site:

- **[Events](/events)**: meetings, outings and everything else coming up. RSVP here.
- **[Posts](/posts)**: news, announcements, permission requests and surveys.
${r.messaging ? '- **[Messages](/channels)**: chat channels with your ' + r.words.group + ' and leaders.\n' : ''}- **[Documents](/documents)**: forms and flyers you can download.
${r.equipment ? '- **[Equipment](/equipment)**: the unit\'s gear and anything checked out to you.\n' : ''}
Choose **your name** at the top right for your own things: **Profile**, **Invite**, this **Help**, and
anything your roles let you manage.

## Waiting for approval?

New accounts can sign in straight away, but until a leader approves the account you only see public content and your
own profile. You get an email when you're approved. People invited by a User Manager are approved as soon as they sign up
(and in some units everyone is).`,
  },
  {
    slug: 'your-profile', topic: 'Getting started', title: 'Updating your profile',
    summary: 'Your photo, contact details, allergies and how you sign in.',
    body: r => `
Open **[Profile](/profile)** from the menu under your name. It has tabs:

- **Profile**: your name, phone, address (only you and User Managers see it), (optionally) your member ID (such as your Scoutbook ID), family and emergency
  contacts, awards and which emails you get. Add, change or **remove your photo** at the top; it's shown on your profile
  card, in messages and on event attendee lists. Without a photo, the patch of your highest position is shown instead
  (or your initials if you have none).
- **Health & safety**: your health form, swim classification and **allergies**. Allergies are only shown to you and
  the Health Officers (the unit's, and an event's Health Officer for the events you attend), who plan for them.
- **Security**: connect a Google, Microsoft, Apple or Facebook account, turn on two-step verification for extra security, or
  [delete your account](/help/delete-account).

Other members only see your **profile card**: your name, photo, rank and positions. Contact details stay with leaders.`,
  },
  {
    slug: 'email-preferences', topic: 'Getting started', title: 'Choosing which emails you get',
    summary: 'Turn automatic emails about events, posts, equipment or unread messages on or off.',
    body: () => `
On **[Profile](/profile)**, the **Email notifications** card lets you choose which automatic emails you get:

- **Events**: when a new event you can attend is published, and reminders to RSVP.
- **Posts**: when a new post is shared with you, and reminders to read posts that need confirming.
- **Equipment**: receipts when gear is checked out to you or returned, and reminders to bring it back.
- **Messages**: reminders list the messages you haven't seen yet, the latest few from each conversation.

Messages that leaders send you, invitations, and account emails (like password resets and approval) always arrive.

**Youth members:** every email to a youth member is sent with their parents and guardians copied, so they see everything
the unit sends. The only exceptions are sign-in codes, password reset links and email confirmation links, which go to
the youth member alone.`,
  },
  {
    slug: 'invite-someone', topic: 'Getting started', title: 'Inviting someone to join',
    summary: 'Send a sign-up link to a new family member, leader or friend.',
    types: Adults,
    body: () => `
Choose **[Invite](/invite)** under your name, enter their email address (and their name if you like), add a personal
note and choose **Send invitation**.

- The link only works for that email address and expires after 14 days. You can **Resend** (a fresh link) or
  **Revoke** it from the list below the form.
- You can also copy the link and send it yourself: choose the copy button next to an open invitation in the list.
- Choose their **member type** (yours or less: a Unit Adult can invite youth and adults, not leaders). They sign up as
  that type and can't change it.
- Once they sign up, a User Manager approves the account (unless a User Manager sent the invitation, or the unit
  approves new youth and adults automatically; registered leaders always wait).`,
  },
  {
    slug: 'switch-units', topic: 'Getting started', title: 'Switching between units',
    summary: 'Move between units where you have an account.',
    feature: 'otherUnits',
    body: () => `
If you belong to more than one unit and sign in to each with the same Google, Microsoft, Apple or Facebook account, your units
are listed under **Switch unit** in the menu under your name, each with its logo. The unit you're in is marked with ✓.
Choose another to switch to it; you're signed in there straight away.

Each unit keeps its own profile, roles and settings for you, so update them in each unit.`,
  },
  {
    slug: 'delete-account', topic: 'Getting started', title: 'Deleting your account',
    summary: 'Remove your account and personal information from this unit.',
    body: r => `
You can delete your own account at any time. Open **[Profile](/profile?tab=security)**, choose the **Security** tab,
then **Delete my account**.

1. Read what will be removed, and tick the box to confirm you mean it.
2. **Confirm it's you** by signing in again: your password (and two-step code if it's on), or the Google, Microsoft, Apple or
   Facebook account you sign in with.
3. Choose **Delete my account**. You're signed out straight away, on every device.

**What's removed:** your phone, address, birth date, gender, member ID, Member Record, allergies, swim test, rank,
${r.words.group.toLowerCase()} and time zone; your **profile photo** and **every health form** (deleted from storage);
your password, two-step verification and linked sign-ins; your positions, awards and roles; your calendar feed; and your
guardian and emergency contact links.

**What's kept:** your **email address and display name**, so the unit's past records, such as event sign-ups, messages
and the activity log, still show who they were from. Messages and posts you wrote stay under your name; ask the unit's
leaders if you'd like those removed too.

Deleting can't be undone. To come back later, ask a leader for an invitation or register again. An account in another
unit is separate: delete it there too.${isYouth(r) ? `

If you're a youth member, talk with your parent or guardian first. They can also ask the unit's leaders to remove your
information.` : ''}

The unit's only System Manager can't delete their account until someone else has that role.`,
  },
  {
    slug: 'staying-safe', topic: 'Getting started', title: 'Staying safe online',
    summary: 'How the site protects you, and who to tell if something is wrong.',
    types: UserType.Scout,
    body: r => `
${r.words.pack ? 'Cub Scouts' : 'Youth members'} are protected by the same Youth Protection rules online as at meetings:

- Every message channel with youth includes at least **two registered leaders**, so nobody chats one-on-one with an adult.
- Email to you always goes to your parents and guardians too.
- If anything online or at a meeting makes you uncomfortable, tell your parent, a leader you trust, or call the
  **Scouts First Helpline at 1-844-726-8871**.`,
  },

  // ───────────── Events ─────────────
  {
    slug: 'rsvp', topic: 'Events', title: 'Signing up for an event',
    summary: 'Answer Yes, Want to, Interested or No, and fill in the RSVP form.',
    body: r => `
Open **[Events](/events)** and choose an event, or use the buttons on its card.

- **Yes**: you're going. Only **Yes** counts as attending.
- **Want to**: you'd like to go${isYouth(r) ? ' and need a parent or guardian to confirm' : ''}.
- **Interested**: tell me more.
- **No**: you're not going. This saves straight away.
${isYouth(r) ? `
As a ${r.words.youth}, you answer **Want to**, **Interested** or **No**. A parent or guardian answers **Yes** to sign you up.
` : ''}
Choosing Yes, Want to or Interested opens the RSVP form: answer any questions, choose an emergency contact for the
event, attach documents if asked, and choose **Save RSVP** at the bottom. Nothing is saved until you do.

Some events have a cost that depends on when you first answered Yes, or on your answers. You can change your RSVP
until the event's RSVP date, unless the organizers lock RSVPs.`,
  },
  {
    slug: 'calendar-feed', topic: 'Events', title: 'Adding events to your calendar',
    summary: 'Subscribe to the unit calendar in Google, Outlook or Apple Calendar.',
    body: r => `
On **[Events](/events)**, choose **Add to my calendar**. Use the Apple Calendar, Google Calendar or Outlook buttons, or
copy the address into any calendar app that can subscribe to an internet calendar. On an iPhone, iPad or Mac, **Apple
Calendar** opens Calendar to subscribe; put it in your iCloud account there and it shows on all your Apple devices.
Each time you subscribe, it's added as a calendar of its own.

The feed lists the events for you${r.guardian ? ` and your ${r.words.youths}` : ''} and updates on its own. Each event's title starts
with your RSVP, like **[Yes]** or **[No response]**, and its details list ${r.guardian ? `your own and each ${r.words.youth}'s response` : 'your response'}.
${r.guardian ? `
Below yours, each of your ${r.words.youths} has a calendar of their own, starting each event with their RSVP: subscribe to it on
their phone, or on yours to keep their events separate.
` : ''}
The address is private: if one was shared by mistake, choose **Get a new address** under it and the old one stops working.`,
  },
  {
    slug: 'check-in', topic: 'Events', title: 'Checking in at an event',
    summary: 'Tap "I\'m here" or scan the event\'s QR code.',
    body: () => `
When an event lets members check themselves in, open the event page (or scan the QR code at the sign-in table) and
tap **I'm here**. Check-in opens 2 hours before the event starts and closes 6 hours after it ends.

**No phone handy?** Anyone can set up a check-in station on a tablet or laptop at the sign-in table: while check-in
is open, choose **Check-in station** on the event page. It opens a window (tap **Full screen**, or press F11) where
people start typing their name and tap it: it checks them in after 10 seconds (or straight away with **Yes**), and
**Back** stops it if they picked the wrong name. A check-in made there can also be undone there.

**For a locked-down computer** (one nobody should sign in on), Event Managers and the Event Master can choose
**Check-in link** on the event page. It opens the same check-in station without signing in, and can only check people
in and out of that event. Copy the link, or email it to whoever sets up the computer. It stops working when check-in
closes, or straight away with **Turn off** (**New link** replaces it), so only give it to the people at the sign-in table.

Leaders can also take attendance for you, so don't worry if you forget.`,
  },
  {
    slug: 'event-updates', topic: 'Events', title: 'Posting updates on an event',
    summary: 'Send attendees news like "running 15 minutes late".',
    types: UserType.RegisteredLeader,
    body: () => `
Registered leaders who are attending an event can post messages on its page, for example a change of meeting point or
a late return. You can choose to hide a message after 24 hours so old news doesn't linger.`,
  },

  // ───────────── Posts and documents ─────────────
  {
    slug: 'posts', topic: 'Posts and documents', title: 'Reading posts and answering surveys',
    summary: 'Confirm you have read a post, or answer its questions.',
    body: () => `
**[Posts](/posts)** has news and announcements shared with you. Each post shows who it's for.

- When a post asks you to confirm, choose **I have read this** at the bottom.
- Some posts are surveys: answer the questions and choose **Submit answers**. Answering counts as reading it, and you can change
  your answers later.

You'll get a reminder by email while a post you need to confirm is still unread.`,
  },
  {
    slug: 'documents', topic: 'Posts and documents', title: 'Finding forms and documents',
    summary: 'Download permission slips, health forms and flyers.',
    body: () => `
**[Documents](/documents)** lists the forms and flyers the unit shares, such as permission slips and the Annual Health and
Medical Record. Images and PDFs open in a window; other files download.

Documents attached to an event or post are also on that event's or post's page.`,
  },

  // ───────────── Messages and email ─────────────
  {
    slug: 'messages', topic: 'Messages and email', title: 'Chatting in message channels',
    summary: 'Channels, unread messages and favorites.',
    feature: 'messaging',
    body: r => `
**[Messages](/channels)** lists the channels you're in. Channels with unread messages are marked, and a pop-up tells you
about new ones wherever you are on the site. Star (☆) a channel to keep it at the top.

Messages can include photos and documents, and use **bold**, *italics*, lists and links.

## The two-leader rule

Every channel must include **two registered leaders**. If a leader leaves and that rule breaks, the channel is paused
until another qualifying leader joins. ${isYouth(r) ? `This keeps everyone safe: there's never a private chat between a ${r.words.youth} and an adult.`
  : 'To start a channel, choose **+ New channel** and add members, including two registered leaders.'}`,
  },
  {
    slug: 'email-members', topic: 'Messages and email', title: 'Emailing members',
    summary: 'Write once and send to the whole unit, a den or patrol, member types, a channel or people you choose.',
    roles: [Roles.UserManager, Roles.ContentWriter, Roles.EventManager],
    body: r => `
User Managers, Content Writers and Event Managers can email members. Choose **[Email members](/email)** under your name.

1. Choose who gets it: the whole unit, one of the ${r.words.groups}, member types such as Unit Adults, the members of
   a channel you're in, or **Choose members** and type names to pick people one by one.
2. Write a subject and your message. Markdown works (**bold**, *italics*, lists, links), and the preview shows the email
   exactly as members will see it, in the unit's colors with the Youth Protection footer.
3. Choose **Send**.

Email to a ${r.words.youth} always goes to their parents and guardians too${r.words.pack ? '; in a pack, only to them' : ''}.
Every email you send is kept under **Sent**, where the Youth Protection Officer can also review it.`,
  },

  // ───────────── Your family ─────────────
  {
    slug: 'connect-to-your-youth', topic: 'Your family', title: 'Connecting to your child',
    summary: 'Link your account so you can RSVP for them and update their profile.',
    types: UserType.UnitAdult, guardians: true,
    body: r => `
Ask a User Manager (or any leader) to link your account to your ${r.words.youth}'s as their **guardian**. Once linked:

- Your ${r.words.youths} are listed under **Youth** on your [profile](/profile). Open one to update their details,
  photo, allergies, emergency contacts and health form.
- Every event shows RSVP buttons for you and each of your ${r.words.youths}.
- Email to your ${r.words.youth} comes to you as well.`,
  },
  {
    slug: 'rsvp-for-your-youth', topic: 'Your family', title: 'Signing your child up for events',
    summary: 'Answer Yes for your child and fill in their RSVP form.',
    types: UserType.UnitAdult, guardians: true,
    body: r => `
On an event, you see a row of RSVP buttons for yourself and each ${r.words.youth} linked to you.

- ${r.words.youths} can answer **Want to** themselves. Only a parent or guardian can answer **Yes**, and your Yes confirms them.
- Fill in their RSVP form: questions, the emergency contact for the event, and any documents asked for. Then choose
  **Save RSVP**.
- If the event has a cost, it's shown as you answer.`,
  },
  {
    slug: 'health-form', topic: 'Your family', title: 'Your health form',
    summary: 'Record the health form you completed and when.',
    body: r => `
Most outings need a current health form${r.words.healthForms.includes('Scouting America') ? ', the **Annual Health and Medical Record**' : ''}.
Open the **Health & safety** tab of ${isYouth(r) || r.guardian ? 'the member\'s' : 'your'} [profile](/profile) and use the
**Blank form** link to download it. Fill it in, then choose which form it is and enter the date it was completed.

` + (r.healthUploads ? `Then upload the completed form. Health forms are private. Only the
member${r.guardian || isYouth(r) ? ', their parents and guardians' : ''}, the unit's Health Officer and the Health Officer of
an event they attend can open them. Every view is recorded.`
      : `Give the completed form to the unit's leaders: this unit doesn't keep health form files on the site. The date
shows on event rosters, so leaders can see the form is current.`),
  },
  {
    slug: 'emergency-contacts', topic: 'Your family', title: 'Emergency contacts',
    summary: 'Name who to call, and pick the primary contact.',
    body: () => `
On your [profile](/profile), add the people to call in an emergency. They must have an account in the unit, and each one
is asked to confirm before it counts. Mark one as **primary** (★): it's chosen for you on RSVPs and listed first on
event rosters.

If someone named you as their emergency contact, you can confirm or decline it on your profile, and step down later.`,
  },

  // ───────────── Equipment ─────────────
  {
    slug: 'checking-out-gear', topic: 'Equipment', title: 'Checking out gear for an event',
    summary: 'Borrow unit equipment for an outing and return it.',
    feature: 'equipment',
    body: () => `
Events marked **Equipment required** list the gear set aside for them. On the event page, choose **Check out** next to an
item to take responsibility for it. You get an email receipt.

When you bring it back, choose **Check in** and note its condition (and anything broken or missing). Anything checked
out to you is listed on **[Equipment](/equipment)** under **Checked out to you**, and you'll get reminders until it's
returned.`,
  },

  // ───────────── Leaders ─────────────
  {
    slug: 'members-directory', topic: 'Leaders', title: 'Looking up members',
    summary: 'Contact details, guardians, emergency contacts and allergies.',
    types: UserType.RegisteredLeader, roles: [Roles.UserManager, Roles.HealthOfficer, Roles.SystemManager],
    body: () => `
**[Members](/members)** (under your name) lists everyone in the unit. Open a member to see their contact details,
guardians, emergency contacts, rank, positions and awards. A member's home address is shown only to User Managers, and
their allergies only to Health Officers. Health forms aren't shown here: only the Health Officer can open them.`,
  },
  {
    slug: 'youth-protection-online', topic: 'Leaders', title: 'Youth Protection on the site',
    summary: 'How the site keeps two-deep leadership in messages and email.',
    types: Leaders,
    body: r => `
The site applies Youth Protection rules for you:

- **No one-on-one messages.** Every channel needs two registered leaders. You can be one of them.
- **Email copies.** Email to a ${r.words.youth} always goes to their parents and guardians too.
- **A record of everything.** Sent email and messages are kept, and the Youth Protection Officer can review them.

Keep your Youth Protection training current, and report concerns to the **Scouts First Helpline at 1-844-726-8871**.`,
  },

  // ───────────── Event Manager ─────────────
  {
    slug: 'create-event', topic: 'Event Manager', title: 'Creating an event',
    summary: 'Dates, who can come, prices, questions and publishing.',
    roles: [Roles.EventManager],
    body: r => `
On **[Events](/events)**, choose **New event**.

- **When and where**: moving the start also moves the end and RSVP-by date.
- **Who should RSVP**: member types asked to respond, and who's eligible (age, rank, ${r.words.groups}, swim level).
- **Prices**: price tiers by RSVP date. The tier uses the date of each member's first Yes.
- **Questions**: yes/no, select one, select many or rank choice, optionally adding cost or using a managed list.
- **Equipment required** lets members check out unit gear for it. **Take attendance** and **Members can check
  themselves in** turn on attendance.

New events start as **drafts** that only Content Writers and Event Managers see. When you **Publish**, everyone who can
see the event is emailed (on its **show on** date, if you set one), and members who haven't answered get reminders.`,
  },
  {
    slug: 'manage-rsvps', topic: 'Event Manager', title: 'RSVPs, positions, rosters and attendance',
    summary: 'Lock RSVPs, assign event positions, print rosters and take attendance.',
    roles: [Roles.EventManager],
    body: () => `
From an event's page:

- **RSVPs & positions**: see every response, change one for a member, **lock** RSVPs, and give attending members event
  positions (Event Master, Health Officer, Quartermaster, Senior Patrol Leader and more). Its **Attendance check** shows
  whether the people attending meet the rules: a female registered leader when female youth attend, a male registered
  leader when male youth attend, at least two registered leaders, and, when **Drivers needed** is ticked, enough seats in
  the leaders' vehicles for everyone. On **Events**, a green ✔ means all is covered; a red badge shows what's short:
  👧 female leader, 👦 male leader, 🚙 drivers, 👥 two-deep leadership.
- **Roster**: print it (answers on a second line) or download it as Excel or CSV, with emergency contacts (and allergies,
  for Health Officers and the event's Health Officer).
  Downloads are named with the event's title and start date.
- **Attendance**: mark who's there and download it as CSV. The **QR code** can be printed for a sign-in table.`,
  },
  {
    slug: 'managed-lists', topic: 'Event Manager', title: 'Managed lists',
    summary: 'Reusable options such as T-shirt sizes or merit badges.',
    roles: [Roles.EventManager],
    body: () => `
**[Lists](/lists)** keeps named lists of items, each with a description, cost and icon. Event and post questions can take
their options from a list, and changing the list updates those questions. Load items from a CSV with the columns
**name**, **description**, **cost** and **icon** (only name is required).`,
  },

  // ───────────── Content Writer ─────────────
  {
    slug: 'write-post', topic: 'Content Writer', title: 'Writing a post',
    summary: 'Audience, confirmations, attachments and email.',
    roles: [Roles.ContentWriter],
    body: () => `
On **[Posts](/posts)**, choose **New post**.

- **Audience**: who can see it. Tick **Public** to show it without signing in.
- **Members must confirm they've read it** for permission slips and important news: members are reminded until they do.
- **Attachments**: find existing documents or upload new ones. One image can be the **focus image** at the top.
- **Show on / hide after**: publish now but show it later, or hide it after a date.
- **Email the audience when it's published** sends it to everyone who can see it, on its show-on date.

Posts start as drafts that only Content Writers see, until you **Publish**.`,
  },
  {
    slug: 'pages', topic: 'Content Writer', title: 'Creating pages',
    summary: 'Lasting pages such as "About us" or "Joining", with their own address.',
    roles: [Roles.ContentWriter],
    body: () => `
Tick **Show as a page** on a post to turn it into a page. Give it an address (like \`about-us\`) and it's listed under
**Pages** in the menu at \`/pages/about-us\`; leave the address blank to show it at the top of the home page. Pages
follow the post's audience, so a public page is open to everyone.`,
  },
  {
    slug: 'surveys', topic: 'Content Writer', title: 'Surveys and responses',
    summary: 'Add questions to a post and download the answers.',
    roles: [Roles.ContentWriter],
    body: () => `
Add questions to a post to make it a survey: yes/no, select one, select many or rank choice, each for everyone or only
some member types. Members answer on the post. Choose **View responses** to see each member's answers and who hasn't
answered yet, or **Download responses** for a CSV.`,
  },

  // ───────────── Quartermaster ─────────────
  {
    slug: 'manage-equipment', topic: 'Quartermaster', title: 'Managing equipment',
    summary: 'Add gear, check it out and in, and assign it to events.',
    roles: [Roles.Quartermaster], feature: 'equipment',
    body: () => `
On **[Equipment](/equipment)** you can add items with asset tags, check anything out to anyone and check it back in with
its condition. Each item keeps its full history. Members get an email receipt each time, and reminders until gear comes back.

**Type:** give each item a type (Tent, Stove, Water…). Pick one already in use or type a new one; the list can be
filtered by type.

**Members can check it out:** tick this for gear like tents. It can be set aside for events marked **Equipment required**,
where attendees check it out for themselves. Untick it for **unit equipment** (the trailer, canoes, the big stove): only
a Quartermaster checks it out, and it never shows on events.`,
  },

  // ───────────── Health Officer ─────────────
  {
    slug: 'health-officer', topic: 'Health Officer', title: 'Health forms and swim tests',
    summary: 'Review health forms and record swim classifications.',
    roles: [Roles.HealthOfficer],
    body: () => `
As Health Officer you can open any member's health form from the **Health & safety** tab of their page under
**[Members](/members)**, and record or upload one for them. Every view and download is recorded in the audit log. Record **swim classifications** and test dates on the
member's page; events can require a swim level.

You see every event, including ones not yet published, whether or not you're attending. Open an event's
**Roster** to check that attendees' forms are current, open each one, or **Download health records (PDF)**: one locked PDF with
a summary table first (each attendee's form type and date, whether the form and insurance card are
attached, swim classification and date, and allergies), then every attendee's health form and insurance card, member by member, each page stamped with the member, the event, and who
downloaded it and when.

The Health Officer assigned to a particular event can open the forms of its attendees until 7 days after it ends.

Before a health form opens, you confirm it's you by entering your password again (or signing in again with Google,
Microsoft, Apple or Facebook). That lasts 10 minutes. When you're done, delete every downloaded copy and shred printed copies,
or give them to a leader who can destroy them.`,
  },

  // ───────────── User Manager ─────────────
  {
    slug: 'approve-members', topic: 'User Manager', title: 'Approving new members',
    summary: 'Let new sign-ups see the unit\'s content.',
    roles: [Roles.UserManager],
    body: () => `
You get an email for each new sign-up. Open **[Members](/members)**: the **Waiting for approval** list is at the top.
Check who they are, correct their member type if needed, and approve them. They're emailed when approved.

People you invite yourself are approved as soon as they sign up.

A System Manager can choose to approve new youth, Unit Adults and External Adults automatically when they register
(Admin → Unit → Sign-in → **New members**). Registered leaders (of the unit or external) always wait for you. You still get
an email for each new member then, so you can check who joined and deactivate anyone who shouldn't be there.`,
  },
  {
    slug: 'roles-and-links', topic: 'User Manager', title: 'Roles, guardians and member types',
    summary: 'Give roles, link parents to their children, and deactivate accounts.',
    roles: [Roles.UserManager],
    body: r => `
Open a member from **[Members](/members)** to:

- Give or remove **roles** (Event Manager, Content Writer, Quartermaster, Health Officer, Youth Protection Officer…).
  Each role can only go to the member types set on **[Admin](/admin/positions)** → **Groups & positions**.
- **Link a guardian** to a ${r.words.youth}: the parent then sees them on events and can update their profile.
- Change the **member type**, ${r.words.group}, rank, positions and awards.
- **Deactivate** an account: they're signed out at once and their history is kept. Reactivating restores everything.`,
  },
  {
    slug: 'bulk-invite', topic: 'User Manager', title: 'Inviting many people from a CSV file',
    summary: 'Upload a spreadsheet of names and email addresses.',
    roles: [Roles.UserManager, Roles.SystemManager],
    body: () => `
On **[Invite](/invite)**, use **Invite many people from a CSV file**. Save your spreadsheet as CSV with the columns
**email** and **name** (or **First Name** and **Last Name**); there's a sample file to start from.

When you choose the file, the site checks every row first and lists who will be invited and who is skipped (invalid
addresses, repeats, existing accounts and open invitations). Then choose **Send**. Invitations you send approve the
account on sign-up.`,
  },
  {
    slug: 'admin-page', topic: 'User Manager', title: 'Ranks, positions, awards and health forms',
    summary: 'Set up the lists the unit uses, with their emblems.',
    roles: [Roles.UserManager],
    body: r => `
The **[Admin](/admin)** page (in the menu under your name) has a tab for each list the unit uses:

- **[Groups & positions](/admin/positions)**: the unit's ${r.words.groups}, positions, event positions, and which member types
  each role can go to.
- **[Ranks & awards](/admin/ranks)**: ranks and the awards members can be given.
- **[Health forms](/admin/health)**: the health forms members record, with a link to download each blank form.

Use the **Add ${r.words.rankSet} ranks**, **positions** and **${r.words.healthForms || 'health forms'}**
buttons to add the official lists, and upload your own icon or patch for anything.`,
  },

  // ───────────── Youth Protection Officer ─────────────
  {
    slug: 'ypo', topic: 'Youth Protection Officer', title: 'Reviewing messages, email and invitations',
    summary: 'What you can see as Youth Protection Officer.',
    roles: [Roles.YouthProtectionOfficer],
    body: () => `
As Youth Protection Officer you can review:

- **Every message channel**, without being a member (you don't count as one of a channel's two leaders), and add a
  qualifying leader to a paused channel.
- **Every email** members have sent: [Email members](/email) → **Sent**, then tick **Everyone's email**. Opening someone else's email
  is recorded in the audit log.
- **Every invitation** on [Invite](/invite), including who sent it.`,
  },

  // ───────────── System Manager ─────────────
  {
    slug: 'system-settings', topic: 'System Manager', title: 'Running the site',
    summary: 'Appearance, sign-in, welcome emails and automatic email.',
    roles: [Roles.SystemManager],
    body: () => `
The **[Admin](/admin)** page (in the menu under your name) has a tab for each part of running the site:

- **[Unit](/admin/unit)**: the unit's name, address and type, whether members can sign in with an **email and password** as
  well as Google, Microsoft, Apple or Facebook, and turning **Messaging**, **Equipment** and **health form uploads** on or off.
- **[Appearance](/admin/appearance)**: the site title, logo and colors.
- **[Email](/admin/email)**: the **welcome emails** new members get (one for each member type; until you change one, a
  default written for your unit type is sent), which **automatic emails** go out, how often **reminders** are sent, and a test email.
- **[Logs](/admin/logs)**: the audit log, which you can download as a spreadsheet.
- **[Tools](/admin/tools)**: **test accounts** and **sample content** to try things out, and resetting the site. Use
  **Emulate** on a member's page to see what they see.

If you're also a User Manager, the Groups & positions, Ranks & awards and Health forms tabs are there too.`,
  },
];
