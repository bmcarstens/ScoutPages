# ScoutPages

Website for a Scout troop or pack: members and families, events with RSVPs, posts, documents,
equipment, and youth-protection-compliant messaging.

- **Server:** .NET 10 (ASP.NET Core, EF Core 10, SignalR)
- **Web:** Angular 22 (standalone components, signals, zoneless)
- **Databases:** SQLite (local / serverless file), SQL Server, MySQL, PostgreSQL
- **Document storage:** local disk, Azure Blob Storage, Amazon S3 (and S3-compatible), Google Cloud Storage
- **Encryption at rest:** AES-256-GCM using `STORAGE_ENCRYPTION_KEY` (blank = a key is made once and kept as `storage.key` with the data protection keys; files stored unencrypted by earlier versions are encrypted at start-up)
- **Email:** SMTP relay, SendGrid API, or Mailgun API
- **Sign-in:** Microsoft, Google, Apple and Facebook, plus optional email + password

## Run with Docker

```bash
cp .env.example .env              # edit settings
openssl rand -base64 32           # paste into STORAGE_ENCRYPTION_KEY
docker compose -f docker/docker-compose.yml --env-file .env up -d --build
# open http://localhost:8080 and register: the first account gets every role, including System Manager
```

The image keeps its data in three mappable folders:

| Container path | Contents |
|---|---|
| `/data/db` | SQLite database (unused with an external database) |
| `/data/storage` | Documents when `STORAGE_PROVIDER=local` |
| `/data/keys` | Sign-in/session keys and the generated JWT secret. **Persist this**, or everyone is signed out on restart and social sign-in breaks. |

Build the image on its own: `docker build -f docker/Dockerfile -t scoutpages .` (multi-architecture:
`docker buildx build --platform linux/amd64,linux/arm64 -f docker/Dockerfile -t scoutpages .`).

**Optional mail relay:** `docker compose … --profile mail up -d` adds a Postfix relay that signs outgoing mail with DKIM
for your domain and delivers it directly or through your provider; see [docs/EMAIL-RELAY.md](docs/EMAIL-RELAY.md).

**Optional database server:** `docker compose … --profile postgres up -d` (or `mysql`, `sqlserver`) runs PostgreSQL 17,
MySQL 8.4 or SQL Server 2022 next to the app, which waits for it to be healthy. Set the server's password in `.env`
(`POSTGRES_PASSWORD`, `MYSQL_PASSWORD` + `MYSQL_ROOT_PASSWORD`, or `MSSQL_SA_PASSWORD`) and point `DATABASE_PROVIDER` /
`DATABASE_CONNECTION_STRING` at it (examples in `.env.example`). Its data is kept in a named Docker volume.

**Hosting on TrueNAS, with the code on GitHub:** see [docs/TRUENAS.md](docs/TRUENAS.md). GitHub Actions
(`.github/workflows/docker-publish.yml`) builds the image for amd64 and arm64 on every push to `main` and publishes it to
GitHub Container Registry (`ghcr.io/<owner>/scoutpages`, with version tags for `v*.*.*` git tags), and
`docker/docker-compose.truenas.yml` is the app definition to paste into **Apps → Install via YAML**. The container can
run as any user (TrueNAS: `user: "568:568"`, the apps user) as long as it can write the three folders.

Database migrations run automatically at startup for every provider.

## Configuration

Every setting is an environment variable. See [`.env.example`](.env.example) for the full annotated list.

| Variable | Values |
|---|---|
| `DATABASE_PROVIDER` | `sqlite` · `sqlserver` · `mysql` · `postgres` |
| `DATABASE_CONNECTION_STRING` | Provider connection string |
| `STORAGE_PROVIDER` | `local` · `azure` · `s3` · `gcs` |
| `STORAGE_ENCRYPTION_KEY` | Base64 32-byte key. Blank = a key is generated and kept in `DATA_PROTECTION_PATH/storage.key` (back it up) |
| `EMAIL_PROVIDER` | `none` · `smtp` · `sendgrid` · `mailgun` |
| `SMTP_BACKUP_SERVERS` | Optional JSON list of backup SMTP relays, tried in order when the provider fails: `[{"host":"smtp2.example.org","port":587,"security":"starttls","username":"…","password":"…"}]` |
| `AUTH_MICROSOFT_*`, `AUTH_GOOGLE_*`, `AUTH_APPLE_*`, `AUTH_FACEBOOK_*` | A provider is enabled when its client/app id is set |
| `AUTH_ALLOW_LOCAL_LOGIN` | `true` / `false`: email + password accounts |
| `DEPLOYMENT_MODE` | `single` (default): the site is one unit · `multi`: it hosts many units (see below) |
| `PUBLIC_URL` | The site's address, used in emails (multi-unit: links add the unit's slug) and for social sign-in redirects |
| `SITE_NAME`, `UNIT_TYPE` | Single-unit sites: the unit's name and type (the key of a unit type: `troop` · `pack` · `district` · `custom`, or one you add; see Unit types) when it's first set up. After that they're the unit's own settings (System page) |

**Social sign-in redirect URIs** to register with each provider:
`{PUBLIC_URL}/signin-microsoft`, `{PUBLIC_URL}/signin-google`, `{PUBLIC_URL}/signin-apple`, `{PUBLIC_URL}/signin-facebook`.
Behind a reverse proxy, forward `X-Forwarded-Proto` / `X-Forwarded-Host` so the redirect URI is `https`.

**Two-step verification (MFA).** On their profile, a member can make email-and-password sign-in also ask for a code:
from an **authenticator app** (scan a QR code: Google or Microsoft Authenticator, Authy, 1Password…) or **emailed** to
them. They get 10 one-time recovery codes, can get new ones, and can turn it off (each with a code). Signing in with
Google, Microsoft, Apple or Facebook doesn't ask for a code. Wrong codes count toward the lockout like wrong passwords. Turning
it on or off signs the account out everywhere else and emails the member. A User Manager can turn it off for a member who
lost their phone (on the member's page; audited, and the member is emailed).

**Forgot password.** **Forgot password?** on the sign-in page emails a link to choose a new password (it works for
2 hours, once). The page answers the same whether or not the email has an account, so it can't be used to find out who's
a member. Resetting clears a lockout, signs the account out everywhere else and signs you in. It needs email set up
(`EMAIL_PROVIDER`, then each of `SMTP_BACKUP_SERVERS` if it fails; a unit can also use its own SMTP server, SendGrid or Mailgun account from Admin > Email, which is tried first, and only relays on the public internet are allowed for it); with `EMAIL_PROVIDER=none`, set `Logging__LogLevel__ScoutPages.Infrastructure.Email.LogOnlyEmailSender=Debug`
to see the link in the log while trying things out.

**Linking a social login to an existing account.** On their own profile (**Sign-in methods**), a member can link
Google, Microsoft, Apple or Facebook to the account they already have (for example one made with email and password), then
sign in with either. A provider account already used by another member of the unit is refused, a member can't unlink
their only way to sign in, and nothing can be changed while emulating someone. Linking and unlinking are in the audit log.
Signing in with a provider whose email already has an account (but isn't linked yet) says so and asks for that
account's password: entering it links the provider and signs in (wrong passwords count toward the account's lockout).

**Encryption key:** keep a backup. Losing it makes encrypted documents unreadable, and changing it
makes earlier documents unreadable. Documents are stored under random names, never their file names.

### Unit types

The kinds of unit (troop, pack, district, custom) are JSON files in the storage location, stored unencrypted, not
built into the code. Each file sets the type's words (Scout/Cub Scout, patrol/den/committee, Scoutmaster…), a new
unit's defaults (colors, logo, member ID label, user-menu link, whether youth get email and Messaging), its features
(`scoutbookSync`), its official ranks, positions, awards and health forms, with emblem file names, and the lists a new
unit starts with (`lists`).

- `config/unit-types/templates/`: the types that come with ScoutPages. Any that's missing is written at start-up; a
  template is never used as it is.
- `config/unit-types/active/`: the types the site uses. On a new install (nothing there yet) every template is copied
  here. To add a type, copy a template here and give it a new `id` (100 and up) and `key`. To change a type, edit its
  file. To stop offering one for new units, set `"enabled": false` (units already of that type keep working; deleting
  the file does the same for the built-in types).
- `config/unit-types/active/icons/`: the images named by file name: a rank's, position's or award's `icon`
  (`"troop_eagle.jpg"`), a type's `logo` (`"district.svg"`) and the `icon` column of list CSVs (the default merit badge
  list's `"merit-badge_camping.png"`).
- `config/unit-types/active/lists/`: the CSV files of the types' `lists` (`{ "name", "description", "file":
  "merit-badges.csv" }`), copied once each at start-up like the icons (`config/unit-types/lists-installed.txt`).
  Troops and districts start with T-shirt sizes and merit badges; packs and custom units with T-shirt sizes. Every emblem that comes with ScoutPages is copied here
  at start-up, each one once (listed in `config/unit-types/icons-installed.txt`): replace a file to change an emblem,
  delete it to have none, and add your own images for your own types. In source control they're all in
  `src/ScoutPages.Api/SeedData/unit-types/icons/`. (Type files from earlier versions without `icon`s still work: their
  emblems are found as `{iconPrefix}_{title}`.)
- Changes take effect when the site restarts. A file that can't be read, or that reuses another type's id or key, is
  skipped with a warning in the log. The **custom** type is always offered (the built-in one if its file is missing or
  turned off); ids 1-5 belong to the built-in types.
- **District** (id 5): district committee and commissioner positions (District Chair, District Commissioner, Unit and
  Roundtable Commissioners, District Executive, the operating committee chairs, OA chapter…) with their emblems,
  district recognitions (District Award of Merit, Silver Beaver, Scouter's Key, commissioner awards…), no ranks, a
  district logo and navy colors.

## Single-unit and multi-unit deployments

`DEPLOYMENT_MODE=single` (the default) runs one unit, as before: the first account gets every role. Upgrading an
existing site turns it into the first unit; its data, accounts and settings carry over, and signed-in members stay
signed in.

`DEPLOYMENT_MODE=multi` hosts many units (packs and troops) on one site and one database:

- **Every row belongs to one unit.** Each table has an `OrganizationId`, and the database context only ever returns
  the current unit's rows (a named query filter that code can't skip by accident) and stamps it on new rows. Once
  signed in, the account's unit decides what every request sees, whatever the address says. Before sign-in the unit
  comes from the address.
- **Addresses.** Each unit has a slug, used as the first part of the path (`https://scouts.example.org/troop-12/`) or
  as a subdomain (`https://troop-12.scouts.example.org/`, with wildcard DNS and a wildcard certificate). Either one loads
  the unit's sign-in page and its look. After signing in the slug isn't needed. A unit can also have **one custom
  domain** of its own (`troop4.com`), set on its Admin page (Unit tab): `www.troop4.com` works too, and `www.` is dropped when
  saving. Point the domain's DNS at the site, add it to the certificate, and make the proxy pass the original `Host`
  (or `X-Forwarded-Host`). The site's own host and its subdomains can't be used. Emails link to the custom domain.
  Social sign-in on a custom domain (or a unit's subdomain) goes through `PUBLIC_URL`, so only the main site's redirect
  URIs are registered: the browser starts at `PUBLIC_URL`, the provider returns there, and the member is sent back to the
  domain they started on (only one of that unit's own addresses) signed in.
  For local testing, `http://troop-12.localhost:4200` works with `npm start` (the dev server allows `*.localhost` and
  forwards the host to the API).
- **Accounts are per unit.** The same email (or Google/Microsoft account) can have an account in several units, each
  with its own password and roles. You sign in on the unit's page.
- **The front page.** An address that names no unit (`https://scouts.example.org/`) is the System Admin unit's public
  home page, titled with that unit's name (or its title from Appearance), with a **Find your unit** button (and no
  sign-in link). Members of other units who are signed
  in still get their own unit there.
- **The units page** (`/units`, or `/` before the System Admin unit exists) lists every unit (except the System Admin
  unit, which isn't advertised anywhere: its admins sign in at `/login` on the front page, and units marked
  **Unlisted** on their Admin page, which are reached only by their own address) in its own header colors with its logo, location (city and
  state) and address (custom domain or `/slug`), with a search by name or location. "All units" in a unit's menu
  leads back to it on the site's own address (off a subdomain or custom domain). **Create a unit** (`/units/new`) sets
  one up: name, city and state, slug and type (troop, pack, district, custom, or one added in `config/unit-types`). The
  unit starts with whatever its type has of official ranks, positions, awards and health forms, with their emblems, in
  its type's colors (a pack in Cub Scout blue and gold, a district in navy with its logo; the System Admin unit in
  burgundy), and then opens its sign-up page; that first account gets every role, as on a new site. A **Custom** unit
  (any other kind of group) starts with just a "No Rank" rank and no official positions or awards: it adds its own on
  its Admin page, and calls its dens/patrols "groups".
  Anyone can create a unit, so put the site behind your own sign-up process if that matters.
- **Unit settings.** A unit's name, city and state, slug, custom domain and type are on its Admin page's Unit tab (they replace
  `SITE_NAME` and `UNIT_TYPE`). The **Environment** tab (server setup: API, storage location, email relay and the
  environment variables) is only for the System Admin unit; on a single-unit site, for the one unit.
  Branding, features, lists and everything else were already per unit.
- **The System Admin unit** is the first unit created (the page suggests the name "System Admin" and the address
  `system-admin`). Its type is always **Custom** (whatever was chosen; earlier System Admin units of type Admin are
  switched at start-up): it starts with just "No Rank", no official positions or awards and no default lists, in
  burgundy. Its System Managers get a **Units** menu item (also a System tab): every other unit
  with its System Managers, and **Sign in as** one of them for up to 60 minutes to help. That's recorded in both units'
  audit logs and the System Manager is emailed.

`tests/multi_unit_test.py` checks the multi-unit rules (isolation, sign-in, addresses, the System Admin unit) against a
server started with `DEPLOYMENT_MODE=multi` and an empty database.

## Local development

Requires the .NET 10 SDK and Node 22+.

```bash
# API on http://localhost:5080 (SQLite in ./data by default)
cd src/ScoutPages.Api
ASPNETCORE_URLS=http://localhost:5080 dotnet run

# Web on http://localhost:4200 (proxies /api, /hubs and /swagger to :5080)
cd web && npm install && npm start
```

### API documentation

Swagger UI is at **`/swagger`** (OpenAPI document at `/openapi/v1.json`) whenever the API runs in Development,
for example `http://localhost:5080/swagger` or `http://localhost:4200/swagger`. In a container it's off unless
`API_DOCS_ENABLED=true`. Sign in with `POST /api/auth/login`, then paste the token under **Authorize**.
[`docs/API.md`](docs/API.md) explains authentication, errors, uploads, real-time messages and the endpoint groups.

### Adding a migration

Each database has its own migrations project. After changing entities, add the migration to all four:

```bash
dotnet tool install --global dotnet-ef
for p in Sqlite SqlServer MySql PostgreSql; do
  dotnet ef migrations add <Name> --project src/ScoutPages.Migrations.$p --startup-project src/ScoutPages.Migrations.$p -o Migrations
done
```

## How the rules are enforced

All permissions are checked on the server (`src/ScoutPages.Api/Services/AccessService.cs`), using roles
loaded from the database on every request, so role changes and deactivation apply immediately.

**No deletion.** Deletes become `IsDeleted` flags (enforced in `AppDbContext.SaveChanges`) and are hidden by
query filters. RSVP changes add a new row and keep the old ones as history. Audit log rows can't be changed.

**New members.** Anyone can register, but until a User Manager approves the account (Members > Waiting for
approval) the member only gets public-level access: sign-in, public events, posts and documents, and their own
profile. This is enforced in one place on the server (`CurrentUserMiddleware`); pending members also don't appear in
member pickers. User Managers are emailed about each new sign-up, and the member is emailed when approved.
The first account is approved automatically.

**Deactivating members.** A User Manager can use **Deactivate** / **Reactivate** at the top of a member's page.
A deactivated member is signed out at once, can't sign in, and drops out of the directory, pickers and channels
(which re-check the two-adult rule). Their records stay, and reactivating restores everything. User Managers can't
deactivate themselves, and only a System Manager can deactivate a System Manager.

**Profile cards.** Every approved member has a card at `/people/{id}` that any signed-in, approved member can
view: name, profile picture, rank and positions only. Names in chat link to it, and members who can't open a full
profile are shown the card instead.

**Invitations.** Any approved member can invite people by email (Invite). The link only works for the invited
address and expires after 14 days; it can be resent (new link) or revoked. If a User Manager or System Manager sent
it, the account is approved on sign-up; otherwise it waits for approval like any registration.

**Roles.** The first account gets every role: System Manager, User Manager, Event Manager, Content Writer,
Health Officer, Quartermaster, Youth Protection Officer. Later accounts get none. Each role lists the member types
it can be given to (Admin > Groups & positions); User Managers can't give a role to other member types. Member type can only be
picked at registration; afterwards only a User Manager can change it. Default member types per role: Content
Writer: anyone; Quartermaster: Scouts and Registered Leaders; every other role: Registered Leaders (roles still on the
earlier defaults are updated at startup; customized ones are left alone). Members can add their Scout Account ID
(optional) at registration or on their profile. Scouts and Registered Leaders must give a
gender and date of birth.

**Admin page.** One page, with a tab for each area, shown to the members who manage it. System Managers: **Unit**
(name, address, type, sign-in, features), **Appearance**, **Email** (welcome emails, notifications, a test email), **Logs**,
**Tools** (test accounts, sample content, site reset; on a hosted unit of a multi-unit site, **Delete site**, which
removes the unit with its members, content, settings and stored files after the same identity check as a reset and
its address typed in; on the site's own unit, **Unit type files**, which puts back the unit type files, emblems and
lists that come with ScoutPages, backing up each file it replaces in `config/unit-types/backup/`), and on the site's
own unit **Environment** and **Units**. User
Managers: **Groups & positions** (dens/patrols, positions, event positions, roles), **Ranks & awards** and **Health
forms**. The earlier `/system` addresses redirect to it.

**System Manager.** Sees the storage location, email relay and API URL (never
secrets), generates and removes test accounts, and can reset the site. Admin > Environment lists every
environment variable the server reads with what it does (names only, never values). From the Members list a System Manager can
**emulate** a member: a 60-minute session as that member, shown with a banner, until "Stop emulating". Everything done
while emulating is recorded in the audit log with the System Manager's id. Other System Managers can't be emulated,
emulation can't be chained, and the session ends if the emulator loses the role. Only a System Manager can grant or remove System Manager, change which
member types it applies to, or deactivate/remove a System Manager; there is always at least one active System Manager.
Upgraded installs give the role to the first account.

**Appearance and features.** Admin > Unit can turn **Messaging**, **Equipment** and **health form uploads** off (all on by
default): they disappear from the menu and event pages and the server refuses their endpoints; nothing is deleted.
Messaging can also be turned off for some member types (Scouts, Unit Adults, …): packs start with it off for Scouts,
troops with it on for everyone. "Default colors" follows the unit type: green for a troop, Cub Scout blue and gold
for a pack, burgundy for the System Admin unit. Admin > Appearance sets the site title (overrides `SITE_NAME` in the UI and emails), a logo
(PNG, JPEG, GIF, WebP or SVG up to 1 MB; also the browser tab icon) and the colors of the header, buttons, page
background, cards, text, links and borders. Changes preview live and warn about hard-to-read color pairs; nobody else
sees them until saved. The settings are stored in the database and survive a site reset.

**Test accounts.** Admin > Tools creates sample members addressed to the System Manager's own mailbox
(`name+Tag@domain`, e.g. `you+Scout1@example.org`): one per role (except System Manager), 10 scouts with 1 to 3
guardians each (in three sample patrols, or dens for a pack), 2 External Registered Leaders and 3 External Adults
(emergency contacts for scouts 1-9). Scouts get a primary emergency contact; leaders and scouts get unit positions
and some awards (Arrow of Light (Youth), Order of the Arrow, Scouter's Key…). They all share one generated password, stored encrypted with the
data-protection keys and always shown on Admin > Tools; existing test accounts are reset to it. "Remove all test
accounts" deactivates and hides them (their history stays) and frees the addresses.

**Sample content.** Admin > Tools can add three message channels with members and a conversation, three upcoming events (a campout with price tiers and questions, a
service project, a Court of Honor) and three posts (public, guardians-only, leaders-only) filled with lorem ipsum,
and twelve pieces of equipment with asset tags (tents, cooking gear, water jugs, first aid, a canoe). If the sample
campout exists, its tents, stove and chuck box are made available for it. Existing titles and asset tags are
skipped. "Remove sample …" hides only the generated items (flagged as samples), and a site reset removes them too.

**Site reset.** The one exception to "no deletion": after confirming their password (checked on the server, with
lockout), a System Manager can permanently delete all events, posts, documents and stored files (including health
forms), equipment and channels, and optionally every other member. Their own account, roles, ranks, dens/patrols,
positions and the audit log are kept.

**Allergies.** Optional free text on each profile (and at registration). Visible to the member, their guardians,
User Managers and Registered Leaders, and listed on event rosters and the roster CSV.

**Health forms (HIPAA).** A health form can be opened only by:
- a member with the Health Officer role,
- the member it belongs to,
- a guardian of that member, if the member is a scout,
- the Health Officer *assigned to an event* the member is attending (until 7 days after the event).

Nobody else can open one, including User Managers, Event Managers and Event Masters: rosters show only form
type and date. Every view, download and denied attempt is written to the audit log. Guardian links (which grant
access) can only be requested by a User Manager. Health forms can't be shared, published or deleted.

**Health forms and swim tests: who can record them.** Health forms can be uploaded by the member, their guardian
(scouts), a Health Officer or a User Manager; uploading never lets a User Manager open them. Swim classifications and
test dates are recorded by User Managers and Health Officers on the member's page; Health Officers can open member
pages for this.

**Member types.** Scout, Unit Adult (a parent or other adult in the unit), Unit Registered Leader, External
Registered Leader (from outside the unit, such as a merit badge counselor) and External Adult. Earlier versions called
them Scout, Guardian, Registered Leader and Merit Badge Counselor; existing members keep their type. Being a
scout's *guardian* is a relationship (below), separate from the member type.

**Primary emergency contact.** A member, their guardian or a User Manager picks one of the member's guardians or
emergency contacts as the primary emergency contact (marked ★ on the member page). It's the default on RSVPs and comes
first on rosters (after a contact chosen on the RSVP itself). A member's first confirmed guardian or emergency contact
becomes primary automatically.

**Guardians and their scouts.** Guardians can update their scouts' profiles (details, photo, allergies, health form,
emergency contacts): from "Your scouts" on their own page, or "Update their profile" on the scout's profile card.

**Guardians and emergency contacts.** Adding one sends a request that the named person must confirm (or decline)
before it counts; naming yourself needs no confirmation, and links a User Manager adds count straight away (the
person named is told by email). Profiles list who the member is an emergency contact for, and a contact can step down. Until confirmed, a link grants nothing anywhere (a database
query filter hides it). Emergency contacts can be requested by the member, their guardian or a User Manager.

**Youth protection messaging.** Every channel must include two Unit Registered Leaders, or a Unit Registered
Leader and an External Registered Leader, all active. If one is deactivated or removed, the channel is disabled (no posting)
until a member or the Youth Protection Officer adds another qualifying adult. Members can't leave if that would
break the rule. The Youth Protection Officer can see every channel without being a member and doesn't count as
one of the two adults. New members see the full history. Messages arrive live (SignalR), and members get a
pop-up anywhere in the app. Each member's "last seen" time is kept per channel: messages from others after it are
unread (shown on the Messages menu and per channel), and members can see when the others last looked. Members can
star channels as favorites; the list groups Favorites, then channels with unread messages, then the rest. Any member
can remove another member (subject to the two-adult rule); the removed member is notified and stops receiving the
channel's live messages.

**Events.** Event Managers create events with price tiers by RSVP date, eligibility (age, rank, dens/patrols,
member types, swim level), and questions (yes/no, select one, select many, rank choice) that can add cost.
The price tier uses the date of the member's first "Yes". The emergency contact on an RSVP must be one of the
member's guardians or emergency contacts. For rank-choice questions, the first choice's cost
counts. RSVP choices are Yes, Want to, Interested and No (only Yes counts as attending). Scouts answer "Want to",
"Interested" or "No" for themselves and aren't offered "Yes"; only a guardian (or an Event Manager) can mark a scout
"Yes", and a guardian's answer counts as confirmed. Guardians see themselves and their scouts on each event page. Event Managers
lock RSVPs and assign event positions. Event Master and Health Officer are limited to one person per event.
The RSVP buttons are full-size (at least 44 px tall) for tapping on a phone. Choosing Yes, Want to or Interested opens the RSVP form (questions, emergency contact, documents, notes), and nothing
is saved until **Save RSVP** at the bottom; No saves straight away. From the Events page, those buttons open the
event's form when it has questions. Rosters print from the browser (each attendee's answers on a second line) and
export to CSV (one column per question). Any attending Registered Leader can post event messages, optionally hidden
after 24 hours. An event can be marked **Equipment required**; only then does its page list gear to check out. Members whose type an
event doesn't ask for (its "Who should RSVP") get no RSVP buttons for it.

**Documents.** Files are immutable. Replacing one stores a new version, links the two, and moves every
reference (posts, events, RSVPs, messages, photos) to the new copy. Only common document types can be uploaded
(Word, Excel, PowerPoint, OpenDocument, PDF, RTF, TXT, CSV, JPEG, PNG, GIF, WebP, HEIC); the type comes from the
extension and the file's first bytes must match it. The extension and content type are stored with each document.
Images are shown inline in posts, events and messages; images and PDFs open in a popup window, everything else
downloads. On the Documents page, Content Writers and Event Managers see every document; other members see forms
and flyers.

**Attaching documents to posts and events.** Editors attach files with a picker: search existing documents they can
see (Find existing…), upload new ones (public by default; Event Managers may publish plain attachments, forms and
flyers stay with Content Writers), or Remove an attachment (the document stays in the library). One attached image
can be the focus image: wide images are shown as a header, square/tall ones beside the text. Attachments on a public
post are made public when it's saved.

**Markdown.** Post and event descriptions and chat/event messages are written in Markdown (toolbar, preview, and
Ctrl+B / Ctrl+I). Raw HTML is shown as text and the output is sanitized.

**Equipment.** Quartermasters manage items and check them in and out for anyone. Items attached to an
event can be checked out by any member for themselves. Quartermasters, Registered Leaders, and the event's
Quartermaster, Senior Patrol Leader or Assistant Senior Patrol Leader can check event gear out and in for anyone
attending. Checking out asks who is responsible (Quartermasters choose anyone; on an event, anyone attending).
Checking in asks for the item's current condition and optional notes, which are kept in its history. The Equipment
page and an event's equipment list can be searched. Gear can only be assigned to, and checked out for, events marked
Equipment required.

**Drafts.** Posts and events can be saved as drafts (new ones start as drafts; the editors have Save draft /
Publish / Unpublish). Draft posts are visible only to Content Writers; draft events to Content Writers and Event
Managers (who edit and publish them). Nobody else can see a draft, even with a link. Drafts appear greyed out with a
DRAFT badge, never appear publicly, and their
attachments can't be reached through them. A post's "email the audience" goes out when it's first published.

**Pages.** A Content Writer can mark a post **Show as a page**. With a page address (slug) it's at `/pages/{slug}`;
without one it's shown at the top of the home page, above events and posts. Pages aren't in the list of posts (only
Content Writers see them there, to edit them) or the public news. Who sees a page follows the post's settings: public
pages open without signing in, others need a member of its audience. Slugs are lowercase letters, digits and hyphens,
unique within the unit.

**Home page.** Upcoming events and recent posts are each left out when there are none, and the other takes the full width.
Pages with an address are listed under **Pages** in the menu; Content Writers manage them on the Posts screen's Pages tab.

**Show on and hide after.** Publishing and showing are separate: a published post or event can wait for its **show on**
date, and a post can have a **hide after** date. Outside those dates members and visitors don't see it (lists, pages,
the public home page, its attachments); Content Writers and Event Managers do, greyed like a draft with a dashed amber
border and a "Shows …" or "Hidden since …" badge. A post's audience email waits for its show-on date (checked every
minute).

**Upcoming events and RSVPs.** An event stays under upcoming events until 6 hours after it ends, but nobody can RSVP
once it has ended (Event Managers included). Moving an event's start in the editor moves its end and RSVP-by date by
the same amount.

**Calendar feeds.** The Events page's **Calendar feed** gives each member a private iCalendar (`.ics`) address to
subscribe to in Outlook, Google Calendar, Apple Calendar or any app that takes an internet calendar (with Subscribe,
Google Calendar and Outlook buttons). It lists the events they can see (published, past their show-on date, from 90 days
ago on) and updates on its own; the address carries a secret key (calendar apps can't sign in), and **Get a new
address** stops the old one. Each unit also has a public feed of its public events: `/api/calendar/public.ics`
(`?org=slug` on a multi-unit site).

**Attendance and QR codes.** An event can **take attendance**: Event Managers and the event's Event Master open
Attendance on the event page to mark who's there (everyone who responded, plus anyone added), and can download it as
CSV. With **members can check themselves in**, members tap "I'm here" on the event page from 2 hours before it starts
until 6 hours after it ends. Every event has a **QR code** (print or download it for a sign-in table) that opens the
event, and its check-in when that's on.

**License.** ScoutPages is free to use and modify, but neither it nor anything made from it may be used commercially:
[PolyForm Noncommercial License 1.0.0](https://polyformproject.org/licenses/noncommercial/1.0.0/) (the full text, with the
copyright notice to keep with every copy, is in [LICENSE.md](LICENSE.md)). Questions:
bmcarstens@gmail.com. The footer links to `/license`, a plain-language summary (what's allowed, what isn't, no warranty)
with the official text; edit `web/src/app/pages/license.ts`.

**Privacy policy.** `/privacy` (linked from the footer on every page) is the ScoutPages platform's policy (not any
organization's) and describes what the site actually does: what it collects, role-based sharing (health forms only for the
member, guardians and Health Officers), no selling, no advertising or analytics cookies, children's privacy (COPPA) and
retention, and deleting your own account. Edit `web/src/app/pages/privacy.ts` to change it; the contact email is in
`web/src/app/core/site-info.ts`.

**Terms of service.** `/terms` (also in the footer): accounts, acceptable use and Youth Protection online, content,
health information, ending an account, the software license and disclaimers. Edit `web/src/app/pages/terms.ts`.

**Deleting an account.** Members delete their own account from Profile > Security, after confirming who they are
(`DELETE /api/users/me` with the `X-Reauth` ticket). It's deactivated and signed out; only the email and display name
are kept. Everything else on the profile, linked sign-ins, positions, awards, roles and family links are removed, and the
profile photo and health forms are deleted from storage. The unit's only System Manager can't delete their account.

**Lists.** Clicking anywhere in an event or post box opens it (links inside still work; Ctrl/Cmd-click opens a
tab). Focus images in lists don't open on their own. Event cards have the same Yes / Want to / Interested / No
buttons as the event page for you and your scouts; changing the status there keeps answers already given (Yes on
an event with unanswered required questions opens the event). Posts show their audience as a badge.

**Who a question is for.** Event and post questions can be marked for Scouts, Unit Adults and/or Unit Leaders
(none ticked = everyone). Members only see, and only have to answer, the questions for their member type; on a post
whose questions aren't for them, they confirm reading with "I have read this" as usual.

**Post questions (surveys).** Content Writers can add questions to a post, like event questions (yes/no, select
one, select many, rank choice; typed options or a managed list) but without costs. Members answer on the post, and
answering marks it read for them (posts with questions don't show "I have read this"; the list shows Please answer /
Answered). Answering again replaces their answers and keeps the earlier ones. Content Writers can **View responses**
(one row per member, one column per question, plus who hasn't answered) and **Download responses** as CSV.

**Managed lists (Event Managers).** The Lists tab holds named lists of items, each with a description, cost and icon.
Event and post questions can take their options from a list ("Options: From the list …", with Edit list items /
New list… opening the same dialog); changing a list updates the questions that use it on posts and on events that
haven't ended, and answers already given stay attached. Items are typed in or loaded from a CSV whose first row names
the columns `name`, `description`, `cost` and `icon` (only `name` is required). The icon can be the image as base64,
a `data:` URL, the file name of an image in `config/unit-types/active/icons/` (`merit-badge_camping.png`), or a web
address the server downloads; downloads only go to public internet addresses (never the
server's own network, checked when connecting), up to 256 KB and 15 seconds each, and must be images. A CSV with any
problem saves nothing and lists every problem by row. A new unit gets its unit type's lists (a troop: T-shirt sizes and
all 141 merit badges with their emblems from scouting.org, Eagle-required ones marked). A list deleted later isn't
re-added, and a list with the same name as an existing one is skipped. List item icons are kept in `icons/listitems/`.

**Choosing list items per event.** A question that takes its options from a list shows every item with a checkbox
(and a filter for long lists): an event offers only the items checked for it, and on events each item's cost can be
set for that event (a merit badge session that costs more at one event than another). A cost left at the list's
follows the list when it changes; one set for the event stays. Unchecking an item that was already chosen hides it
and keeps the answers; checking it again brings them back. Items added to the list later are offered on questions
that offer the whole list, and left unchecked on those that offer only some.

**Drop-downs with icons.** Choices for ranks, dens/patrols, awards and question options show their icons; a
drop-down falls back to the browser's own when none of its choices has an icon.

**Ranks and awards.** Rank only applies to scouts. Admin > Ranks & awards can **Add Cub Scout ranks** (Lion,
Tiger, Wolf, Bear, Webelos, Arrow of Light; for packs) or **Add Scouts BSA ranks** (Scout through Eagle; for
troops) with their emblems from scoutshop.org, reusing ranks with the same name and keeping uploaded icons, and can
**Remove all ranks** for the unit type (members keep the link, so re-added ranks come back for them). The
Positions panel works the same way: **Add Cub Scout positions** (Denner, Assistant Denner, Cubmaster, Den Leader,
Committee…) or **Add Scouts BSA positions** (Senior Patrol Leader through Webmaster for scouts; Scoutmaster,
Committee, Chaplain, OA Unit Adviser… for Unit Registered Leaders), and **Remove all positions**. Awards (Eagle
Scout, Arrow of Light, Order of the Arrow, Recruiter, NYLT, OKPIK...) can be given to any member by a User Manager,
with an optional date and note; the list of awards is kept on Admin > Ranks & awards, where **Add common awards** adds 50
with their emblems: 50-Miler, Historic Trails, Mile Swim, Firem'n Chit and the like, plus every square knot sold at
scoutshop.org (Honor Medal, Silver Beaver, Silver Buffalo, Scouter's Key, Military Service, Vale La Pena…) and **Remove all awards**
hides them (members get theirs back when they're added again). Positions and awards, with their emblems, show under the member's name on their page and on their profile card.

**Icons and patches.** User Managers can upload an icon or patch (PNG, JPEG, GIF, WebP or SVG, up to 256 KB) for
each rank, award, position and den/patrol on the Admin page. They show next to the item on member pages, profile
cards and event attendee lists, and survive a site reset. On the Admin page and a member's Positions card, positions
are grouped by member type. Every icon saved (uploaded, from a list CSV, or a bundled emblem) is cleaned up: a solid
background around the emblem (usually white or black, as on store photos) becomes transparent, the empty margin is
trimmed and large images are scaled to 256 px; images that already have a transparent surround, a patch photographed
edge to edge (its embroidered rim isn't taken for background: backdrops are smooth, embroidery is textured), and SVGs
are left alone. Icons saved before this were cleaned once at start-up.

**Storage folders.** Each unit's files are in its own folder of the storage location (`STORAGE_PROVIDER`), named by
its organization id: `12/yyyy/MM/` for documents, `12/logo/` for the logo and `12/icons/ranks/`, `12/icons/awards/`,
`12/icons/positions/`, `12/icons/units/` (dens/patrols) and `12/icons/listitems/` for icons. Images are public, so
they aren't encrypted; documents (channel and event message files, health forms, insurance cards, library files) always are. Files stored before units had folders (and images
that earlier versions kept in the database) are moved into the unit's folder automatically at start-up.

**Event attendees and positions.** Each event page lists everyone attending, grouped by den/patrol with their
positions. Positions can only be given to attending scouts and registered leaders, and Event Managers can remove them
from the attendee list or the RSVPs & positions page. The Events page and the dashboard show your own response and
positions. The list of event positions is kept on Admin > Groups & positions. They come from the unit type's file
(`eventPositions`): Event Master and Health Officer are always there, named by the file (`eventMaster`, `healthOfficer`)
and can't be renamed or removed on the Admin page. A new unit gets the type's other positions (a troop: Senior Patrol
Leader, Assistant Senior Patrol Leader, Patrol Leader, Assistant Patrol Leader, Quartermaster and Grubmaster; other types:
Quartermaster and Grubmaster). The unit can rename or remove each of them, and add its own. A position's `access`
(Quartermaster, Senior Patrol Leader and Assistant Senior Patrol Leader give access to the event's equipment and roster)
stays with it when it's renamed. **Add the … event positions** brings back the type's positions that were removed.

**Badges and dialogs.** Status badges sit at the right end of their row with even spacing. Dialogs open centered on
the screen, and attaching an existing document closes the document finder.

## Project layout

```
src/ScoutPages.Core            Entities, enums, interfaces, settings
src/ScoutPages.Infrastructure  EF Core context, storage providers, encryption, email
src/ScoutPages.Migrations.*    Per-database migrations (Sqlite, SqlServer, MySql, PostgreSql)
src/ScoutPages.Api             Controllers, permission rules, SignalR hub, startup
web/                           Angular app
docker/                        Dockerfile and compose file
```

## Tests

`tests/api_rules_test.py` runs about 390 end-to-end checks (health-form access, guardian
confirmation, RSVP history, pricing, two-adult channels, equipment, document versions) against a running
API with a **fresh, empty** database. It passed on SQLite, SQL Server 2022, MySQL 8.4 and PostgreSQL 17.

```bash
BASE_URL=http://localhost:5080 STORAGE_DIR=./data/storage python3 tests/api_rules_test.py
# Multi-unit rules: a server started with DEPLOYMENT_MODE=multi and an empty database
BASE_URL=http://localhost:5081 python3 tests/multi_unit_test.py
```
