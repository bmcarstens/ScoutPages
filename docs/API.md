# ScoutPages API

The web app talks to the server only through this JSON API, so anything the app can do, a script can do too.
This guide covers the conventions; the interactive reference (every endpoint, its parameters and a description)
is Swagger.

## Interactive reference (Swagger)

| | |
|---|---|
| Swagger UI | `/swagger` |
| OpenAPI document | `/openapi/v1.json` |

Both are on automatically when running locally (`ASPNETCORE_ENVIRONMENT=Development`, which `dotnet run` uses).
In a container they are off unless `API_DOCS_ENABLED=true`, because the document lists every endpoint. The
Angular dev server (`npm start`) proxies both, so `http://localhost:4200/swagger` works too (restart `npm start`
after pulling this change, since proxy settings are read at start-up).

To call protected endpoints from Swagger: run **POST /api/auth/login**, copy the `token` from the response, choose
**Authorize**, and paste it. The token is remembered while the page is open.

Endpoint descriptions come from the `///` comments on the controllers (`src/ScoutPages.Api/Controllers`), so
updating a comment updates the documentation.

## Units

Every request works in one unit (pack or troop). Once signed in, the token's unit decides. Before sign-in, single-unit
sites use their one unit; multi-unit sites (`DEPLOYMENT_MODE=multi`) take it from the `X-Org: <slug>` header, `?org=<slug>`,
the unit's custom domain (`troop4.com` or `www.troop4.com`) or the subdomain (`troop-12.example.org`); an address naming
no unit gets the System Admin unit (the site's front page; `isDefault` in `/api/units/context`), and refuse unit data without one (`400`, `"unitRequired": true`).
Sign in on the unit you belong to: the same email can have an account in several units.

| Endpoint | What it does |
|---|---|
| `GET /api/units/context` | The deployment mode and the unit this request is for (public) |
| `GET /api/units/setup` | Public only until the first member account exists (`404` after): the deployment mode, site and API addresses, database type, sign-in methods, email relay, and document storage with its encryption (no secrets or account names) |
| `GET /api/units` | Every unit (public; the units page), with its city, state, custom domain, site title, logo URL and header colors |
| `POST /api/units` `{ "name", "slug", "unitType", "city", "state" }` | Multi-unit: creates a unit with its official ranks, positions and awards; the first is the System Admin unit, always type Custom (public) |
| `PUT /api/units/current` `{ "name", "slug", "unitType", "customDomain", "city", "state", "unlisted" }` | System Manager: the unit's own settings (custom domain: multi-unit only, stored without `www.`; blank removes it) |
| `GET /api/units/admin` | System Admin unit: every other unit and its System Managers |
| `POST /api/units/admin/emulate/{userId}` | System Admin unit: a 60-minute token as another unit's System Manager (audited in both units; they're emailed) |

## Signing in

| Method | How |
|---|---|
| Username + password | `POST /api/auth/login` `{ "userName", "password" }` returns `{ "token" }`. `userName` is the username or the email (`email` is accepted as the older name for the field). Usernames are unique per unit; emergency contacts who haven't claimed their account can't sign in |
| Email confirmation | New and changed emails aren't confirmed until the member opens the emailed link (2 hours); until then nothing but account email (confirmation, password reset, sign-in codes, invitations) is sent to them. `POST /api/auth/confirm-email` `{ "userId", "token" }` (public) confirms; signed in, `POST /api/auth/confirm-email/send` sends a new link (once a minute). A User Manager can mark a member's email confirmed without the link: `POST /api/users/{id}/email/confirm` (audited). `GET /api/auth/me` has `userName` and `emailConfirmed` |
| Microsoft / Google / Apple / Facebook | The browser goes to `/api/auth/external/{provider}`; the server redirects back to `/auth/callback?code=…`, and `POST /api/auth/exchange` `{ "code" }` returns `{ "token" }` |
| Two-step verification | A password sign-in with it on returns `{ "mfaRequired": true, "mfaToken", "method", "sentTo" }` instead of a token; `POST /api/auth/login/mfa` `{ "mfaToken", "code", "recovery" }` returns `{ "token" }`, and `POST /api/auth/login/mfa/email` `{ "mfaToken" }` emails a new code. Setup (signed in): `GET /api/auth/mfa`, `POST /api/auth/mfa/authenticator/start` and `/authenticator/confirm`, `/email/send` and `/email/confirm`, `/recovery-codes`, `/disable` (answers that change it carry a new `token`). User Manager: `POST /api/users/{id}/mfa/reset` |
| Forgot password | `POST /api/auth/forgot-password` `{ "email" }` (a username or email) emails a reset link to the account's email (same answer whether or not there's an account; once per 2 minutes); `POST /api/auth/reset-password` `{ "email", "token", "password" }` sets the new password (the link works for 2 hours, once) |
| New account | `POST /api/auth/register` (username + password, a social ticket, or an invitation token) returns `{ "token", "pendingApproval", "userName", "emailConfirmed" }`. `userName` is optional (one is made from the email or name); `email` is optional for youth members. An emergency contact's invitation (`GET /api/invitations/lookup` answers `claim: true`) makes the sign-up claim the contact's account |
| Link a social login | Signed in: `POST /api/auth/link-ticket` returns `{ "ticket" }` (5 minutes); the browser goes to `/api/auth/external/{provider}?link={ticket}` and comes back to `/profile?linked={provider}` (or `?linkError=taken\|already\|expired`). `DELETE /api/auth/logins/{provider}` unlinks (not your only sign-in method). A social sign-in whose email already has an account goes to `/login?link={ticket}`; `POST /api/auth/link-existing` `{ "ticket", "password" }` links it and returns `{ "token" }` |

Send the token on every request: `Authorization: Bearer <token>`. Tokens last `JWT_EXPIRATION_MINUTES`
(default 12 hours). They are checked against the database on every request, so deactivating a member, changing
their roles, or revoking their sessions takes effect immediately.

`GET /api/auth/me` returns the signed-in member: roles, scouts, `isApproved`, and `emulatedBy` while a System
Manager is emulating them.

### Youth Protection Training

Each adult member has a Youth Protection Training (YPT) expiration date (`User.YptExpiresOn`; unknown until set).
Only a Youth Protection Officer changes it: `PUT /api/users/{id}/ypt` `{ "expiresOn": "2027-03-01" }` (`null`
clears it; audited). A Scoutbook sync also sets it, when the adult roster includes it. Training is valid through its
expiration day.

A Unit or External Registered Leader whose training has lapsed has only a Unit Adult's access everywhere, from their
next request until it's renewed:
- `userType` in `GET /api/auth/me` is Unit Adult. `actualUserType` is their real type.
- They keep only the roles their unit lets Unit Adults hold.
- They don't count toward two-deep leadership in chats.
- Audiences, emails, event RSVPs, cost tiers and calendar feeds treat them as a Unit Adult.
- They can't hold event positions.

Where the status appears, as `ypt` `{ expiresOn, status, lapsed }` (`status` is `current`, `expiring` within 60
days, `expired`, or `unknown`):
- `GET /api/auth/me`.
- The full profile `GET /api/users/{id}`, which adds `source`, `updatedAt` and `canEditYpt`.
- The profile card `GET /api/users/{id}/card`, for the member, leaders, User Managers and Youth Protection Officers.

It is never shown for youth.

### Waiting for approval

New members can sign in but get public-level access only until a User Manager approves them
(`POST /api/users/{id}/approve`). Until then every other call returns `403` with `"pendingApproval": true`:
they can use `/api/auth/*`, `/api/public/*`, `/api/branding`, `GET /api/lookups`, public documents, and their own
profile (`GET /api/users/{me}`, `PUT /api/users/{me}/profile`). Invitations from a User Manager or System Manager
approve the account on sign-up.

### Invitations

- Any approved member can invite people with `POST /api/invitations` (`{ email, displayName, message }`). Members who
  aren't managers can have at most 20 open invitations.
- `GET /api/invitations` lists a member's own invitations. User Managers, System Managers and Youth Protection Officers
  see everyone's.
- Each row has `canManage`. Only the inviter or a manager can resend (`POST /api/invitations/{id}/resend`) or revoke
  (`DELETE /api/invitations/{id}`). Youth Protection Officers can only look.

**Inviting from a CSV file.** User Managers and System Managers can send `POST /api/invitations/import?send=false|true`
as multipart form data, with `file` (CSV, up to 1 MB and 500 people) and an optional `message` that goes in every email.

- **Columns:** `email` and `name`. A header row is optional; without one, the first column is the email and the second is
  the name. With one, `First Name` and `Last Name` columns are joined into the name.
- **`send=false`** only checks the file. Each row comes back as `invite` or `skip`, with a reason.
- **`send=true`** sends the invitations.
- **Skipped rows:** invalid addresses, repeats within the file, people who already have an account, and people who
  already have an open invitation.
- **Response:** `{ rows: [{ line, email, name, status, reason }], toInvite, sent, skipped }`.

## Permissions

Every rule is enforced on the server for the signed-in member; the web app only hides what you can't use. The
roles are System Manager, User Manager, Event Manager, Content Writer, Health Officer, Quartermaster and Youth
Protection Officer, plus the member type (Scout, Unit Adult, Unit Registered Leader, External Registered Leader, External Adult) and confirmed
guardian links. The rules themselves are described in the README ("How the rules are enforced") and mostly live in
`src/ScoutPages.Api/Services/AccessService.cs`.

## Conventions

- **JSON** with camelCase names. Dates are ISO 8601 in UTC (`2027-03-01T15:00:00Z`); date-only fields are
  `yyyy-MM-dd`.
- **Enums are numbers**, for example member type `1` Scout, `2` Unit Adult, `4` Unit Registered Leader, `8` External
  Registered Leader, `16` External Adult (these are flags: `5` = Scout + Unit Registered Leader). Questions'
  `forUserTypes` uses the same flags (`0` = everyone). RSVP status: `1` Yes, `2` No, `3` Want to,
  `4` Interested. The names are in `src/ScoutPages.Core/Enums/Enums.cs` and `web/src/app/core/enums.ts`.
- **Errors**: `400` with `{ "error": "message", "errors": ["…"] }` for invalid input; `401` when not signed in or
  the token is no longer valid; `403` with `{ "error": "…" }` when not allowed; `404` when the item doesn't exist
  or you can't see it.
- **Drafts.** Posts and events have `isPublished`; requests that leave it out create published items. Drafts
  return `404` to members who can't see them.
- **No deletion.** `DELETE` hides the item (a soft delete) and keeps its history. The only exception is the
  System Manager's site reset.
- **Uploads** are `multipart/form-data` with a `file` field. Allowed types: PDF, Word, Excel, PowerPoint,
  OpenDocument, RTF, TXT, CSV, JPEG, PNG, GIF, WebP and HEIC. The type comes from the extension and the file's
  first bytes must match it.
- **Downloads**: `GET /api/documents/{id}` downloads; add `?inline=true` to show images and PDFs in the browser
  (other types always download).

## Endpoint groups

| Path | What it covers |
|---|---|
| `/api/auth` | Sign-in, registration, the signed-in member. `my-units` lists your accounts in other units with the same social sign-in; `POST /switch/{unitId}` gives a one-time code for one (open that unit's `/auth/callback?code=…`) Confirming identity before opening health forms: `GET reauth/options`, `POST reauth` (password, then `code` when two-step verification is on), `POST reauth/social` (returns a URL to sign in again with a linked Google, Microsoft, Apple or Facebook account; it comes back with `?reauth={code}` for `POST reauth/exchange`). Each returns `{ ticket, expiresAt }` (10 minutes). Send the ticket as the `X-Reauth` header on health form downloads (`GET /api/users/{id}/health-document`, `GET /api/events/{id}/health-forms`, `GET /api/documents/{id}` for a health form); without it they answer 403 with `reauthRequired`. Never while emulating. |
| `/api/users` | Your automatic-email choices (`me/email-preferences`: events, posts, equipment, messages), directory, roster, profiles, profile cards (`/{id}/card`), roles, positions, awards, active/inactive (`PUT /{id}/active`), guardians and emergency contacts (requests and confirmations; `POST /{id}/emergency-contacts` `{ "displayName", "email", "phone" }` adds someone who isn't a member as a contact-only account and invites them to claim it; claiming, from the invitation or by signing up with Google, Microsoft, Apple or Facebook with the same email, keeps the same account and its emergency contact links), username and email (`PUT /{id}/account` `{ "userName", "email" }`: the member, their guardian or a User Manager; a new email must be confirmed), a youth member's email, phone and date of birth only for User Managers, Youth Protection Officers, themselves and their guardians (others get `age`; never in CSV downloads), deleting your own account (`DELETE /me` with the `X-Reauth` ticket: deactivates it and keeps only the email and display name), approval, photos (`POST /{id}/photo`, `DELETE /{id}/photo`; without one, `positionIconUrl` is the icon of the member's highest position), health forms (`POST /{id}/health-document` with `typeId`, `completedOn` and `storageAuthorized=true`, refused while the unit has health form uploads off; `PUT /{id}/health-date` with `completedOn` and `typeId` for the form and date only; `DELETE /{id}/health-document` deletes the files), swim tests |
| `/api/events` | Events, RSVPs (for you and your scouts; `PUT …/rsvp/{userId}/status` changes only the status; closed once the event ends), positions, rosters (`?format=csv`), health-form bundles, event messages, event equipment. `showOn` hides a published event until then; upcoming lists keep events until 6 hours after they end. A question with a `listId` can send `listItems: [{ itemId, included, cost }]`: the list items it offers and their cost at this event (null: the list's); leaving it out keeps the question's choices. `POST /{id}/copy` (Event Manager) starts a draft copy one week later at the same time, with its costs, questions, attachments, editors and equipment, and returns `{ id }` |
| `/api/calendar` | Calendar feeds (iCalendar): `GET /token` and `POST /token/reset` (your private feed's key; `?userId=` for a youth member you're a guardian of), `GET /feed/{token}.ics` (no sign-in; the token is the key; each title starts with the owner's response, e.g. `[Yes]`, and the description lists the family's responses) and `GET /public.ics` (the unit's public events). Each event's content (RSVPs and positions, the description from its Markdown, where with a map link, and a link to the event) is HTML: in DESCRIPTION, and in X-ALT-DESC for Outlook. Apple Calendar, which shows HTML as text, gets plain text in DESCRIPTION (recognized by its User-Agent) |
| `/api/events/{id}/attendance` | Attendance (events with `attendanceEnabled`): the list for Event Managers and the Event Master (`?format=csv`), and `PUT /{userId}` `{ "present" }` to mark someone (members themselves when `selfCheckIn` is on, from 2 hours before the start to 6 hours after the end) |
| `/api/posts` | Posts, "I've read this" confirmations, questions: `POST /{id}/responses` to answer, `GET /{id}/responses` (`?format=csv`) for Content Writers. `isPage` and `pageSlug` make a post a page; `showOn` / `hideAfter` limit when a published post is seen |
| `/api/pages` | Pages you can see (public without signing in): the list with addresses, `GET /home` (pages without a slug, for the home page) and `GET /{slug}` |
| `/api/documents` | Document library, uploads, versions (`/{id}/replace`), sharing. An upload without a `title` (or titled with the file's own name) gets one made from the file name (`permission_slip-2026.pdf` → "Permission Slip 2026"). `PUT /{id}` `{ title, documentType, visibility, isPublic }` edits one: Content Writers any, the uploader their own (publishing as when uploading) |
| `/api/channels` | Message channels, members, messages, unread counts, favorites. `POST /direct/{userId}` starts (or reopens) a chat with a member, adding any youth member's guardians. A channel with youth needs two adult leaders or each youth member's guardian. `DELETE /{id}` deletes a channel for everyone (whoever started it, or the Youth Protection Officer; `canDelete` on `GET /{id}`): members are told, it leaves every list and unread count, and its messages are kept marked deleted (audited) |
| `/api/scoutbook` | User Managers and System Managers (not while emulating), in units whose type has the `scoutbookSync` feature (packs and troops); read only on the Scoutbook side: sign in with your own Scoutbook account (`POST /sign-in` `{ "username", "password" }`; the password is never stored, the token is kept in server memory for at most 2 hours; `GET /session`, `POST /sign-out`, `GET /units`), then `POST /lookup` `{ "memberId", "organizationGuid" }` finds a BSA member ID on the unit's Scoutbook rosters and returns their name, rank, merit badges, awards and positions (contact, family, health and birth details removed), the ScoutPages member with the same member ID, a comparison, and the Member Record a sync would save. `POST /sync-all` `{ "organizationGuid" }` syncs every member with a member ID found on the unit's rosters (one at a time; returns each member's result with `match`: how the records were matched (member ID, roster, names, member type) and `rank`: `{ status: updated | unchanged | none | noMatch | notYouth, scoutbook, before, after }`, and `ranksUpdated`); A different name in Scoutbook doesn't stop a sync: the result has a `nameNote` (and `scoutbookName` in sync-all), and the audit entry records Scoutbook's name. `POST /sync` (same body as lookup) updates a youth member's rank to their latest Scoutbook rank that the unit has (by name) and saves that Member Record to the ScoutPages member with the same member ID (`User.MemberRecord`, JSON: completed ranks, merit badges and awards, named positions, and an adult's `yptExpiresOn`; audited). For an adult, the Youth Protection Training expiration is read from the roster entry and from their Scoutbook training record (`/advancements/v2/{userId}/trainings/ypt`, then `/advancements/v2/users/{userId}/trainings`; the later date wins). When one is found, sync also sets their YPT status (`User.YptExpiresOn`, source `Scoutbook`) and it appears as `memberRecord` on `GET /api/users/{id}/card`. Uses Scouting America's unofficial API, which can change without notice; never changes anything in Scoutbook |
| `/api/equipment` | Equipment, check-out and check-in. Each item has a free-text `type` (`GET /types` lists those in use) and `memberCheckout`: true (the default) for gear members check out themselves and that can be offered on events; false for unit equipment, which only Quartermasters check out and which never shows on events |
| `/api/invitations` | Invitations by email |
| `/api/email` | Email members (User Managers, Content Writers and Event Managers): the whole unit, a patrol or den, or member types, in the unit's email template. `preview` returns the recipient count and the rendered email; `send` queues it. Scouts' guardians are always copied; in a pack, Cub Scouts' email goes to their parents. Every email is kept: `sent` lists your own (`all=true`: everyone's, Youth Protection Officers), `sent/{id}` shows one as it went out with every recipient |
| `/api/lists` | Managed lists for event and post questions (Event Managers): items, CSV upload (`/{id}/csv`), item icons |
| `/api/units/types` | Public: the unit types (from `config/unit-types/active/` in storage): `id`, `key`, `name`, `plural`, `offered` (can be chosen for a unit), `words`, `colors`, `features`, and the official `ranks`, `positions`, `awards` and `healthForms` sets they have, and the names of the `lists` a new unit starts with |
| `/api/lookups` | Ranks, dens/patrols, positions, event positions, swim levels, roles and the award catalog (public); event positions; ranks and positions (`DELETE /ranks`, `POST /ranks/defaults` adds the unit type's official ranks (`?set=` is optional and must be the type's own set), same for `/positions`; positions come in their order, highest first, set with `PUT /positions/order` and every position's id) and awards (`DELETE /awards`, `POST /awards/defaults`) for User Managers; health forms (`healthFormTypes`: title, short title, download `url`; `POST`/`PUT`/`DELETE /health-forms[/{id}]`, `POST /health-forms/defaults` adds the unit type's standard forms, such as the Annual Health and Medical Record A/B and A/B/C) and `unitTypeInfo` (the unit's type, as in `/api/units/types`) for User Managers. `POST /refresh-defaults` (User Managers) updates the unit's ranks, positions, awards and health forms whose titles match its unit type's file (the file's spelling, rank order, a position's member type, an award's description, a health form's short title and link, and the emblems the file names, replacing uploaded ones), and Event Master's and Health Officer's names; nothing is added or removed, and other items are left alone. Returns how many of each changed and `icons` replaced. Event positions (`fixed`: Event Master and Health Officer, named by the unit type; `access`: gives access at the event) for User and Event Managers: `POST /event-positions`, `PUT /event-positions/{id}` to rename, `DELETE /event-positions/{id}` (not the fixed ones), `POST /event-positions/defaults` adds the unit type's |
| `/api/public` | Public events and posts (no sign-in) |
| `/api/branding` | Site title, colors, logo, and the Messaging/Equipment switches (`features`; `PUT /features` saves them alone, with `messagingUserTypes`: the member-type flags that can use Messaging, and `healthUploads`: whether members upload health form files), and what the unit calls a member's ID (`memberIdLabel`: Scoutbook ID by default for packs and troops, Member ID otherwise; `PUT /member-id-label` `{ label }`, blank for the default), and the user menu's link to another site (`externalLink` `{ label, url }` or null; Scoutbook by default for packs and troops, none otherwise; `PUT /external-link` `{ mode: "default" | "none" | "custom", label, url }`). `PUT /menu-links` `{ "links": [{ "label", "url" }] }` (System Managers, up to 20) sets the unit's other links in the user menu's **Links** section; `links` on `GET` is the whole section (the link to another site, then those) |
| `/api/audit` | System Managers: the audit log. `GET` (filters `q`, `action`, `userId`, `from`, `to`; `skip`/`take` up to 200) lists entries newest first with the total, `GET /filters` the actions logged, `GET /csv` downloads what matches (up to 100,000 rows; the download is logged). A unit's System Managers see their unit; in a multi-unit deployment the System Admin unit's see every unit (`unitId` narrows to one, and rows carry the unit) |
| `/api/system` | System Manager tools: unit settings, a test email (`POST /test-email`; other units only to their own address; a failure lists each route tried, with the relay's own message for the unit's own provider and the site operator), the unit's own email provider (`GET /email-provider`: `own` (null: the site's) without passwords or API keys (`hasSmtpPassword`, `hasApiKey`, each backup's `hasPassword`), `site` and `from`; `PUT /email-provider` with `X-Reauth` `{ provider: smtp|sendgrid|mailgun, fromAddress, fromName, smtpHost, smtpPort, smtpSecurity, smtpUsername, smtpPassword, apiKey, apiDomain, apiBaseUrl, backups: [{ host, port, security, username, password }] }` (up to 5 backups; a blank password or key keeps the saved one for the same server and user name; Mailgun only at its US or EU address; relays on private networks are refused when sending), stored encrypted; `DELETE /email-provider` goes back to the site's; the unit's email is tried through it first, then the site's provider and `SMTP_BACKUP_SERVERS`), email + password sign-in for the unit (`GET/PUT /sign-in`), welcome emails per member type (`GET/PUT /welcome`, `POST /welcome/test`; until a unit writes its own, a default for its unit type is sent and `isDefault` is true; `reset: true` goes back to it), email notifications (`GET/PUT /notifications`: announcements when events and posts go live, equipment receipts, reminders every N days, including `remindMessages`: the messages each member hasn't seen; `POST /notifications/send-reminders` sends them now). Email to a youth member always goes to them with their confirmed guardians copied (Cc), except sign-in codes, password reset and email confirmation links, emulation, test accounts, sample content, site reset. Server setup (`/server`: API, database, storage, email relay), environment variables (`/environment`, names only) and `POST /unit-types/refresh` (puts back the unit type files, emblems and lists that come with ScoutPages, backing up what it replaces) are for the System Admin unit (or a single-unit site's unit). `POST /delete-site` `{ confirm: "<the unit's address>" }` with `X-Reauth` deletes a hosted unit of a multi-unit site |
| `/healthz` | Health check |

## Real-time messages (SignalR)

The hub is at `/hubs/messaging`. Browsers pass the token as `?access_token=<token>` because WebSockets can't send
headers. Each connection automatically receives its member's notifications; call `JoinChannel(channelId)` /
`LeaveChannel(channelId)` to receive a channel's messages live. Events sent to clients:

| Event | When |
|---|---|
| `message` | A message was posted in a joined channel |
| `notify` | A message was posted in one of your channels (for pop-ups and unread counts) |
| `channelAdded` / `channelRemoved` | You were added to or removed from a channel |
| `channelStatus` | A channel was disabled or re-enabled (two-adult rule) |
| `membersChanged` | A channel's members changed |
| `relationshipRequested` / `relationshipAnswered` | Someone asked you to be a guardian or emergency contact, or answered your request |

Messages are posted through `POST /api/channels/{id}/messages`, not through the hub.

## Examples

```bash
BASE=http://localhost:5080

# Sign in and keep the token
TOKEN=$(curl -s $BASE/api/auth/login -H 'Content-Type: application/json' \
  -d '{"email":"you@example.org","password":"your-password"}' | python -c 'import json,sys; print(json.load(sys.stdin)["token"])')

# Who am I?
curl -s $BASE/api/auth/me -H "Authorization: Bearer $TOKEN"

# Upcoming events, with my response and positions
curl -s $BASE/api/events -H "Authorization: Bearer $TOKEN"

# RSVP "Interested" to event 3 for myself (member id 12)
curl -s $BASE/api/events/3/rsvp/12 -H "Authorization: Bearer $TOKEN" -H 'Content-Type: application/json' \
  -d '{"status":4,"answers":[]}'

# Upload a PDF and attach it to a new post (Content Writer)
DOC=$(curl -s $BASE/api/documents -H "Authorization: Bearer $TOKEN" -F file=@flyer.pdf -F title=Flyer \
  | python -c 'import json,sys; print(json.load(sys.stdin)["id"])')
curl -s $BASE/api/posts -H "Authorization: Bearer $TOKEN" -H 'Content-Type: application/json' \
  -d "{\"title\":\"Spring flyer\",\"description\":\"**See attached.**\",\"audience\":0,\"isPublic\":false,\"readRsvpRequired\":false,\"documentIds\":[$DOC],\"notify\":false}"
```

## Tests

`tests/api_rules_test.py` signs in as several kinds of member and checks about 375 rules end to end against a
running API with an empty database. It doubles as a set of working examples for most endpoints:

```bash
BASE_URL=http://localhost:5080 STORAGE_DIR=./data/storage python3 tests/api_rules_test.py
```
