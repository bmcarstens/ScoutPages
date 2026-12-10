# Security review — December 2026

This file holds two rounds. Round 2 comes first. Round 1, below it, was fixed in commit 64be1ad.

# Round 2

Scope: the whole application again, looking for what round 1 missed and checking that round 1's fixes hold. Most attention went to code that is new or changed since then: check-in links, emailing members, social sign-in and linking, and Scoutbook sync.

Method:
- **Static analysis.** Three independent reviewers each took one slice: accounts and tenancy; content, events and messaging; system, files and the front end. Each was given round 1's report and asked for what it missed. I then traced every reported issue in the code before accepting it, and found two more myself while doing so (H2 and H3).
- **Proofs of concept.** I wrote an exploit for every finding that can run without a social sign-in provider, and ran each one against a fresh instance of the original code and again after the fixes. There are 17 exploit checks.
- **Authorization matrix.** I replayed all 265 OpenAPI operations as four identities: anonymous, pending approval, youth member and adult member without roles. Each was called with real ids of a victim scout's and leader's events, channels, messages, documents, posts and invitations.
- **Schema-driven fuzzing.** 11,334 requests per run, sent as the System Manager so they reach the most code. Every JSON property got wrong types, nulls, integer overflow, deep nesting (2,000 and 3,000 levels), 50,000-element arrays, mass-assignment properties and injection strings. The injection strings covered SQL, XSS, path traversal, CRLF, template, CSV formula, SSRF URLs, NUL, lone surrogates and 100 KB strings. Path and query parameters were fuzzed the same way.
- **Regression suites.** `api_rules_test.py`, `accounts_test.py` and `multi_unit_test.py`, each against a fresh database.

## Summary

| Severity | Found | Fixed | Not changed |
|---|---|---|---|
| High | 6 | 6 | 0 |
| Medium | 9 | 9 | 0 |
| Low | 7 | 7 | 0 |
| Recommendations (owner decisions or design) | 6 | 0 | 6 |

Round 1's fixes all held: C1, H1, M1 to M12 and L1 to L9 were rechecked. Three of them turned out to be incomplete and are completed here: M5 (see M5), M7 (see H4) and L6 (see M4).

What held up well:
- Tenant isolation on every REST endpoint.
- JWT validation with a per-request stamp check, emulation limits, and identity-token lifetimes.
- Storage paths (no traversal), upload allow-lists, and AES-GCM with SPE2 path binding.
- The site operator vs. unit System Manager split.
- Calendar feeds, the YPO two-adult rules on channels, and draft visibility.

The authorization matrix found no endpoint where a low-privilege identity could reach another member's data. The fuzzer found one bug before the fixes (L6) and none after.

## Findings

### High (all fixed)

**H1. One click on a social-link link took over the victim's accounts in other units (multi-unit).**
- **Where:** `AuthController` `link-ticket`, `external/{provider}?link=`, `my-units` and `switch/{orgId}`, and `LinkedAccounts`.
- **Problem:** a link ticket proved who the *attacker* was, but wasn't tied to the browser that finished the provider round trip. So the victim's Google or Microsoft identity was attached to the attacker's account. `LinkedAccounts` then treated that identity as proof that the attacker owned every other unit's account signed in with it, and `switch` handed out sign-in codes for those accounts. No password or two-step code was asked for.
- **Exploit:**
  1. The attacker creates a unit (public) and requests a link ticket.
  2. They send the victim `/api/auth/external/Google?link=<ticket>`. Google completes silently for an app the victim already uses.
  3. The attacker calls `my-units`, then `switch`, and holds the victim's accounts in other units.
- **Round 1 context:** filed as a "low-impact login-CSRF" under its open recommendations.
- **Fix:**
  - `link-ticket` sets a random value in an HttpOnly, SameSite=Lax cookie (`sp.link`, path `/api/auth`, 5 minutes). The ticket carries the same value, and `external` refuses a ticket that arrives without the matching cookie.
  - `link-ticket` also needs a confirmed identity (see M1).
  - The member is emailed whenever a sign-in method is linked or removed.
  - Unlinking a provider clears the registration's `SocialProviderId`, so it stops linking units too.
- **Verification:** code only, because the provider round trip needs a configured OAuth app. The reauth requirement was verified live.

**H2. Two-step verification bypass through `link-existing` (found during verification).**
- **Problem:** `POST /api/auth/link-existing` found the account by the social provider's email claim and linked the provider after checking only the password. The two-step step came after the login was already saved, and social sign-ins skip two-step by design. The claim didn't have to be verified: Microsoft's `common` tenant ("nOAuth") and Facebook let anyone set any address.
- **Exploit:** an attacker with a stolen password, but not the second factor, signs in with Microsoft using the victim's address and enters the password. From then on they sign in with Microsoft and are never asked for a code, even after the victim resets the password.
- **Fix:** accounts with two-step verification are refused here. They link from their profile after a full sign-in, which now needs identity confirmation. A correct password here no longer clears earlier wrong two-step codes (see H3).
- **Verification:** code only (needs a provider).

**H3. Unlimited two-step code guesses (found during verification).**
- **Problem:** a correct password reset the account's wrong-attempt count even when a two-step code was still required. So anyone with the password could sign in again for a fresh two-step ticket and guess 4 codes per cycle, indefinitely. Reauth had the same pattern.
- **Fix:** a correct password only clears the count when it completes the sign-in. While a code is still to come, wrong codes keep counting across sign-ins.
- **Verification:** before the fix, 16 wrong codes were accepted over 4 sign-ins with no lockout (and it would have continued). After, the account locks after 5.

**H4. Content Writers could share, publish, replace or delete private channel, DM and RSVP attachments (round 1's M7 was bypassable).**
- **Problem:** M7 blocked viewing these attachments only. Content Writers could still:
  - share one with themselves (`POST /documents/{id}/share`) and then open it;
  - make one public (`PUT /documents/{id}`, `isPublic: true`), so anyone on the internet could download it;
  - swap its file (`replace`), or delete it.
- **Fix:** a new rule, `AccessService.IsPersonalAsync`. A channel, DM or RSVP attachment, or someone's profile photo, can be changed, shared, published, replaced or deleted only by its uploader.
- **Also fixed:**
  - Share accepts only this unit's members, up to 500.
  - RSVP attachments now refuse health forms, as the other attachment paths already did.
- **Verification:** before the fix, a Content Writer opened a leader's private channel photo (403, then 204 share, then 200) and published it (anonymous 200). After, the share and the update both return 403.

**H5. Generating test accounts could give a member's own account a role.**
- **Where:** `SystemController.GenerateTestAccounts`.
- **Problem:** it reused any account at `<SM-address>+<Role>@<domain>` that was flagged as a test account **or merely named** "Test <Role>". It then approved the account, reset its password and gave it the role. A member controls both their email and their display name, and a social login linked beforehand survives the password reset.
- **Fix:** only accounts flagged as test accounts (which only this feature creates) are reused.
- **Verification:** before the fix, a member's account received Health Officer. After, it gets no role and the address is reported as skipped.

**H6. Duplicate answers skipped question validation (any member, youth included).**
- **Problem:** `Questions.Validate` checked only the first answer for each question, but every answer was stored. One RSVP or survey response could therefore:
  - store millions of rows, filling the database;
  - pick several answers on a select-one question;
  - stuff rank-choice votes;
  - store option ids from other events;
  - apply a negative-cost option many times, lowering what the member owes.
- **Fix:** a question answered more than once is refused, for both event RSVPs and post surveys.
- **Verification:** 200 duplicate answers were accepted before the fix; the request is refused with 400 after.

### Medium (all fixed)

| ID | Issue | Fix | Verified |
|---|---|---|---|
| M1 | Linking a social sign-in needed no reauth. A stolen session token could add the attacker's Google account as a permanent way in. It survived "sign out everywhere" and a password reset, skipped two-step, and could mint reauth tickets for health forms. | `link-ticket` needs `X-Reauth`. The profile's **Link** button asks the member to confirm it's them first (password and code, or a linked social account). Link and unlink are emailed to the member. | Live: 403 `reauthRequired` without the header, 200 with it |
| M2 | Guardian links outlived a youth turning adult. The parent could still change the former scout's email (then reset their password and take over a Registered Leader account), edit their profile and RSVP for them. | `IsGuardianOfAsync` and `MyScoutIdsAsync` count a guardian link only while the member is a Scout, as health-form access already did. The link stays visible on the profile. | Live: 200 before, 403 after |
| M3 | Lockout was check-then-act, so concurrent requests passed it: 24 of 40 simultaneous wrong passwords were checked. Per-address rate limits also counted each IPv6 address separately. | Each attempt is reserved with an atomic `UPDATE … WHERE AccessFailedCount < max` before checking, then the lock is rechecked. Rate limits group IPv6 clients by /64. | Live: 24 of 40 checked before, 4 after (the 5th locks) |
| M4 | A sender could swap the file in a channel message, event-message photo or RSVP after sending it, with no "edited" mark. That makes it possible to tamper with evidence a YPO reviews. Round 1's L6 didn't cover these. | Files sent in messages or with RSVPs can't be replaced; send a new one instead. | Live: 200 before, 400 after |
| M5 | Round 1's M5 rule (attach only what you can see) still let wider-seeing roles re-share personal files. An Event Manager sees every RSVP attachment (permission slips, medical notes), and a YPO sees every DM photo. Either could attach those to a published event, post or channel. | Events, posts, channel messages and RSVPs accept a personal file (see H4) only from its uploader (`AccessService.CanAttachAsync`). | Code (same rule as H4) |
| M6 | Emailing check-in links was throttled per **event** only (10 an hour). Someone who creates a unit (multi-unit) could make many events and send attacker-titled email to any address. The emails could also go to youth members. | Also limited to 20 sends an hour per sender, and the links can't be sent to youth members (they're for adults at the sign-in table). | Live: 30 sends before, 20 after; youth refused |
| M7 | Youth Protection: Email to chosen members could reach a youth with no confirmed guardian, one-to-one with an adult. Direct messages already refused this. | When chosen members include a youth who'd get it with no guardian copied, a second registered leader must be among the recipients. Groups, member types, channels and the whole unit are unchanged. | Live: accepted before, 400 after |
| M8 | Any member could set their member ID to someone else's. Scoutbook sync then copied that person's Youth Protection Training date onto them, which can restore a lapsed leader's access, along with that person's ranks and awards. | Member IDs are unique in a unit. Once set, only a User Manager changes one (the profile field is disabled for others). Sync refuses an ID held by two members, or whose Scoutbook surname doesn't match the member's. | Live: claim and change accepted before, 400 and 403 after |
| M9 | The Scoutbook test sign-in checked any Scouting America username and password with no limit. In a multi-unit deployment anyone can become a System Manager, so it worked as a credential-stuffing oracle that ran from the server's IP. | Limited to 5 per 15 minutes per client address (when rate limits are on). | Code |

### Low (all fixed)

| ID | Issue | Fix |
|---|---|---|
| L1 | Check-in link problems: it worked on draft events; it could remove any check-in, including leaders' self check-ins; its expiry didn't follow later changes to the event's end time; and it kept working after its creator was deactivated. | It works only while the event is published, check-in is open by the event's current end time, and its creator is active. It can only undo check-ins made under the link, as the signed-in station already did. Verified live. |
| L2 | A password reset marked the email confirmed even if the account's address had changed since the link was sent, so it confirmed an address nobody proved. | The address the link went to is remembered (3 hours). Only a reset at that same address confirms it. |
| L3 | Open redirect through the social reauth return path (`/\t/evil.example`): browsers drop the tab and go off-site. | Return paths with control characters or backslashes are refused. |
| L4 | With API docs off, any `/swagger/...` address served the app **without** the CSP. That bypasses the main XSS mitigation. | The exemption applies only when the docs are on. Verified on a production-mode instance. |
| L5 | A list CSV import could name 2,000 remote icon addresses, all fetched from the server: blind GETs and blocklisting. | At most 100 different addresses per file, each fetched once. |
| L6 | Fuzzer: `null` list items caused a 500 on `POST/PUT /api/lists`. | 400. Verified. |
| L7 | `POST /api/email/preview` took a body of any length (parsed by Markdig), and `share` took a user list of any length. | Preview has the same limits as send. Share is capped at 500 members. |

## Behaviour changes

Tell members and admins about these:
- **Linking a sign-in method** (Google, Microsoft, Apple, Facebook) on the profile asks the member to confirm it's them first. The member gets an email whenever one is linked or removed.
- **On the sign-in page**, an account with two-step verification can't link a new social sign-in by entering its password. It links from the profile after signing in.
- **Member ID** (Scoutbook ID): unique in the unit. Once it's set, only a User Manager changes it. Scoutbook sync skips mismatched surnames and IDs used by more than one member.
- **Check-in links:**
  - They work only on published events.
  - They can't undo a check-in made elsewhere.
  - They can't be emailed to youth members.
  - One person can email them up to 20 times an hour.
- **Emailing chosen members:** a youth without a confirmed guardian needs a second registered leader on the email.
- **Attachments:** files sent in messages or with RSVPs can't be replaced. Someone else's message or RSVP files and profile photos can't be re-attached, shared or published.
- **Answers:** each question takes one answer.
- **Guardians:** they no longer act for a member who is no longer a youth member.
- **List CSV import:** icons can come from at most 100 web addresses per file.
- **Scoutbook test sign-in:** 5 tries per 15 minutes.

## Recommendations (not changed)

- **Usernames that are another person's email.** A member can set their username to any address. That address then can't be used to sign up. `accounts_test.py` asserts this behaviour on purpose ("any other email can be a username"), so I left it. Consider allowing only the member's own address.
- **Account enumeration.** The lockout message appears only for real accounts. Unknown names also skip password hashing, so response timing differs. Registration also says when an address is taken. All of these are low impact; registration has to reveal it anyway.
- **Remote images in Markdown** (messages, posts, email) work as tracking pixels: an adult in a channel with youth can learn readers' IP addresses and read times. Consider proxying remote images, or narrowing `img-src`.
- **Test accounts** get Health Officer and YPO with one shared password that can be looked up. On a live unit with real health forms, consider leaving those two roles out.
- **`TRUSTED_PROXIES` default.** Private ranges are trusted by default. Where Docker's userland proxy runs (IPv6 published ports, rootless Docker, Docker Desktop), every client appears to come from the bridge gateway, so `X-Forwarded-For` can be spoofed. Consider defaulting to loopback only, or documenting this.
- **Still open from round 1:**
  - L10: hub sockets aren't closed on deactivation.
  - The check-in station lists every member.
  - JWT in `localStorage`.
  - CI action pinning.
  - `SETUP_TOKEN`.

  Also: leaders checked in through a check-in link can post event messages after the event.

## Verification after fixes

| Check | Before | After |
|---|---|---|
| Exploit checks (17) | 17 exploited | 0 exploited |
| `tests/api_rules_test.py` | 646 / 646 | 647 / 647 (the link-ticket test now confirms identity first, and also checks the refusal) |
| `tests/accounts_test.py` | 76 / 76 | 76 / 76 |
| `tests/multi_unit_test.py` | — | 92 / 92 |
| Authorization matrix (265 operations × 4 identities) | No unauthorized access, no 500s | Same. The only difference: `link-ticket` is refused without identity confirmation. |
| Fuzzer (11,334 requests) | 2 findings (L6) | 0 findings. One connection reset on a `%00` path, which happens intermittently: Kestrel closes the connection when it rejects the path. The server stayed healthy. |
| .NET build, Angular production build | pass | pass |

Notes:
- `accounts_test.py` looks for `[Test Troop]` in email subjects, so run its API with `SITE_NAME="Test Troop"`. With another site name, two checks fail on the original code as well.
- **Not tested live:** the social-provider flows (H1, H2, L3), which need a configured OAuth app. They were verified by code review. The front-end changes (the profile's reauth-before-link step and the disabled member ID field) passed the production build but weren't clicked through in a browser.

# Round 1

Scope: the whole application. That covers the ASP.NET Core API (21 controllers, services, infrastructure), the SignalR hub, the Angular front end's handling of user content, and the Docker and CI configuration.

Method:
- **Static analysis.** I did a manual review of authentication, tenancy and access control. In parallel, independent reviewers each took one slice: accounts and invitations; content, messaging and documents; system, files and outbound HTTP. Every reported issue was traced end to end before it was accepted.
- **Penetration testing.** I ran it against throwaway single-unit and multi-unit instances with fresh SQLite databases.
- **Authorization matrix.** I replayed every one of the 261 OpenAPI operations as four identities: anonymous, pending approval, youth member and adult member. Each was called with real resource ids belonging to other members, 1,516 requests in all.
- **Schema-driven fuzzing.** I mutated every JSON body with wrong types, nulls, integer overflow, 2,000-level nesting, 50,000-element arrays, extra properties (mass assignment) and injection strings. The injection strings covered SQL, XSS, path traversal, CRLF/header, template, CSV formula, SSRF URLs, NUL, lone surrogates and 100 KB strings. Path and query parameters were fuzzed the same way.
- **Targeted exploits.** These included a cross-unit probe suite, a SignalR proof of concept in Node, rate-limit and header-spoofing probes, and lockout probes.

## Summary

| Severity | Found | Fixed | Open (action outside code) |
|---|---|---|---|
| Critical | 1 | 1 | 0 |
| High | 2 | 2 | 1 residual (see H2) |
| Medium | 12 | 12 | 0 |
| Low | 10 | 9 (+1 partly) | 1 (L10) |
| Follow-up hardening (owner decisions) | 7 | 7 | 0 |

What held up well:
- Tenant isolation on every REST endpoint.
- Per-request permission loading.
- Health-form access rules and audit.
- No SQL built from strings.
- No entity serialization: no password hashes, stamps or secrets reached any response.
- Uploads restricted by allow-list and magic bytes, and served `nosniff`.
- The strict CSP (`script-src 'self'`).
- Markdown escaping and sanitizing on the web and in email.
- MimeKit and provider APIs leave no header-injection path.
- Error responses never leak exception details.
- The icon fetcher's connect-time IP check.
- AES-GCM document encryption.

The fuzzer produced no SQL errors, traversal, header injection or information leaks. Its only failures were six 500s from unvalidated foreign keys (L3).

## Findings

### Critical

**C1. Cross-unit live message leak through the messaging hub (multi-unit).** Fixed. Confirmed by exploit.
- **Where:** `MessagingHub.JoinChannel`.
- **Problem:** the hub checked only `CanViewChannelAsync`. That returns true for any Youth Protection Officer, for any channel id, and never consults the unit-filtered database.
- **Why it was easy to exploit:** creating a unit is public and its first account gets every role. Anyone on the internet could therefore become a YPO, join `channel-1…N`, and receive every other unit's channel and direct messages in real time, youth included.
- **PoC:** Troop A's account received Troop B's private message.
- **Fix:** joining requires the channel to exist in the caller's unit. Hub connections now also close when their sign-in expires (`CloseOnAuthenticationExpiration`).
- **Retest:** the join is refused and nothing is received.

### High

**H1. A User Manager could take over higher-privileged accounts.** Fixed.
- **Problem:** a User Manager could change a System Manager's, Health Officer's or YPO's email, reset their two-step verification or unlock them. A password reset then went to the attacker's address, and the old address was never told.
- **Fix:** changing someone else's sign-in details is refused when that member holds a role the actor doesn't (System Managers excepted).
- **Also changed:**
  - An email change by someone else ends the member's sessions.
  - The old address is always notified.

**H2. Anyone could become the first, all-roles account of a newly created unit (multi-unit).** Fixed, with a residual risk.
- **Problem:** `POST /api/units` is anonymous and units are listed publicly. Whoever registered first in someone else's new unit got System Manager.
- **A related race:** two simultaneous creations could both become the System Admin unit.
- **Fix:**
  - Creating a unit returns a register link carrying a signed claim for that unit, valid 7 days (`UnitClaims`). Only a registration with that claim becomes the first account.
  - The register page carries the claim through a social sign-in round trip.
  - Unit creation is serialized.
- **Residual risk:** the very first unit of a brand-new multi-unit deployment (which becomes the System Admin unit), and the first account of a brand-new single-unit deployment, still go to whoever gets there first. Create them before the site is reachable publicly. A `SETUP_TOKEN` gate would close this fully if wanted.

### Medium (all fixed)

| ID | Issue | Fix |
|---|---|---|
| M1 | The invitation link a sender copies is the same token as the emailed one. So the sender could register as the invited address with it "confirmed", or claim an unclaimed emergency contact's account and change their phone number. | Copied links are a server-wrapped form. They still work for signing up, but don't count as proof of the address and can't claim contact accounts. The anonymous lookup no longer returns the contact's phone. |
| M2 | Any member could set their own den or patrol, which auto-joined them to that group's channel (an adult could join a youth patrol's chat). | Only User Managers change den/patrol, and ids are validated against the unit (registration too). |
| M3 | A User Manager could grant themselves Health Officer (every health form) or YPO (every channel). | Only System Managers grant or remove those two roles. |
| M4 | Two-step code checks on the MFA settings endpoints didn't count wrong guesses. A stolen session could brute-force TOTP to mint recovery codes or turn MFA off. | Wrong codes count toward the account lockout. Verified: locks after 5. |
| M5 | An Event Manager could expose any private document by attaching its id to an event. A published event then makes it visible to every member. Posts had the same pattern. | New attachments must already be viewable by the actor, and public events/posts need public or own documents. Verified. |
| M6 | Youth could be assigned an event's Health Officer or Event Master position, which grants every attendee's health form and the roster. | These positions are now Registered Leaders only. |
| M7 | Content Writers could open private channel, direct-message and RSVP attachments. | The Content Writer bypass now excludes those. Event message photos follow the event's draft rules. |
| M8 | No rate limiting anywhere. Also, `X-Forwarded-*` was trusted from any source, so any client could claim any IP address. | Per-address limits on sign-in, registration, reset and invitation lookup (30/min) and on unit creation (10/h). Forwarded headers are trusted only from `TRUSTED_PROXIES` (default loopback and private networks). Verified, including spoofing. |
| M9 | Social sign-in emails were treated as verified. Microsoft's `common` tenant lets any organization set any address ("nOAuth"), so an attacker could get a confirmed email or claim a contact account. | Only Google (`email_verified`) and Apple addresses count as proof. Others are confirmed by emailed link. |
| M10 | Image decompression bombs: a ~300-byte WebP or PNG decoding to gigabytes in icon clean-up and health-packet photos. | Dimensions are checked before decoding (25 MP and 10,000 px caps), with scaled decoding where possible. |
| M11 | CSV formula injection in the roster, attendance and question-response exports. | Shared `CsvCell` helper (apostrophe prefix), used by all four exports. |
| M12 | The `sandbox` CSP on SVG icons and logos was overwritten by the global middleware, and the SVG filter only rejected `<script`. | The middleware keeps a response's own CSP. The SVG filter rejects event handlers, namespaced script, `foreignObject`, external hrefs, entities, `javascript:` and more. |

### Low

| ID | Issue | Status |
|---|---|---|
| L1 | Icon fetcher SSRF gaps: IPv4 embedded in IPv6 (mapped, NAT64, 6to4, Teredo), any port, no time limit on the body, and error messages that worked as a port-scan oracle. | Fixed |
| L2 | A truncated encrypted document was returned without error. | Fixed: decryption requires the final chunk. |
| L3 | Unvalidated ids caused 500s (found by fuzzing): profile `unitId`, positions for missing users, event rank/swim/den ids, null channel member lists. | Fixed: now 400/404. Fuzz rerun: 0 findings. |
| L4 | Admin edit accepted combined or invalid member types. | Fixed |
| L5 | Invitation resend and check-in link emails were unthrottled. | Fixed |
| L6 | An uploader could swap the content of a file after it was published elsewhere. | Fixed |
| L7 | Draft event titles showed in equipment lists, and message sizes were unbounded. | Fixed |
| L8 | Raw SMTP errors were shown to every unit's System Manager. | Fixed: site operator only. |
| L9 | The Docker image made `/data` world-writable (0777). | Narrowed (sticky bit; still writable by any UID for TrueNAS, as documented) |
| L10 | Open hub connections outlived sign-out. | Fixed for expiry. Deactivation and role removal still don't drop an open socket until its token expires (≤ 12 h): open. |

## Follow-up changes (owner decisions, 10 Dec 2026)

| Decision | Implementation |
|---|---|
| Only User Managers see anyone's address | `AccessService.CanSeeAddress`: the member and User Managers. Applies to the member page, roster and exports. A save by someone who can't see the address leaves it unchanged. |
| Only the Health Officer sees allergies | `CanSeeAllergiesAsync`: the member, the Health Officer role, and the Health Officer assigned to an event the member attends (same 7-day window as health forms). Applies to the member page, event roster and CSV, and the health packet PDF. The allergies endpoint is limited to the member and Health Officers. **Guardians no longer see or change their scout's allergies.** |
| Custom domains verified by TXT record | A new domain stays pending until `_scoutpages-verify.<domain>` holds `scoutpages-verify=<token>`. Admin > Unit shows the record with a Verify button (`POST /api/units/current/verify-domain`). A verified domain keeps working while a new one is pending. Pending domains are never public. `DOMAIN_VERIFICATION=skip` is for tests only. |
| Invitations carry a member type | The inviter picks a type equal to or below their own effective type (Registered Leader > External Registered Leader > Unit/External Adult > Youth). A higher type is refused (403). Registration uses the invitation's type and can't change it. Emergency-contact claims use the contact account's type. |
| Unit-wide auto-approve | Applies only to youth, Unit Adults and External Adults. Registered and External Registered Leaders always wait for a User Manager (unless a User/System Manager's auto-approving invitation chose their type). |
| Document encryption bound to identity | Format SPE2: a key id in the header, and the storage path (which includes the unit) in every chunk's AES-GCM associated data. A file copied or swapped to another document fails authentication (verified). Old SPE1 files are refused, which is acceptable during beta. |
| Encryption key rotation | Set `STORAGE_ENCRYPTION_NEW_KEY` and restart. New files use the new key. A background job re-encrypts every stored document, resumably, and deletes each replaced file a minute after its replacement. Admin > Environment (site operator only) shows state, progress, failures, timestamps and the storage location. When it's complete, move the new key into `STORAGE_ENCRYPTION_KEY`, clear the new key and restart. Verified end to end: 5 of 5 re-encrypted, documents open at each step. |

Schema: migration `InviteTypesAndDomainVerification` for SQLite, SQL Server, MySQL and PostgreSQL. It adds `Invitations.UserType`, `Organizations.PendingCustomDomain` and `Organizations.CustomDomainToken`.

## Accepted risks

- `dev.ps1` and `docker/docker-compose.mine.yml` hold plain-text secrets. The owner confirms they're for development and testing only, not production. They are git-ignored and were never in git history.

## Action needed outside the code

1. **Fresh deployments:** create the System Admin unit (multi-unit) or first account (single-unit) before exposing the site (H2 residual).
2. **Behind a reverse proxy that isn't on loopback or a private network:** set `TRUSTED_PROXIES`, or client addresses will be the proxy's and share one rate-limit bucket.
3. **Existing beta storage:** documents encrypted before the SPE2 format can't be opened. Re-upload them or start with fresh storage.

## Open recommendations (not changed)

- **Check-in (kiosk) links show the full member list**, youth names and photos included, to anyone holding the link, until 6 h after the event. Consider limiting it to RSVPs and a shorter lifetime.
- **Hub sockets and access changes:** drop a member's open hub sockets on deactivation or role removal (see L10).
- **Token storage:** the JWT lives in `localStorage` for 12 h. The strict CSP is the main XSS mitigation; keep it strict.
- **Social link tickets** allow a low-impact login-CSRF (linking the victim's social login to the attacker's account).
- **CI:** pin GitHub Actions to commit SHAs and scope `packages: write` to the publish job.
- **UI follow-up:** disable the den/patrol picker on Members for non-User-Managers. The server now refuses the change.
- **First-account gate:** a `SETUP_TOKEN` would close the H2 residual.
- **Rotation interruptions:** if the server stops mid-rotation, files replaced in the last minute stay in storage under the old key. They're no longer referenced, but should be deleted before the old key is considered retired.

## New configuration

| Variable | Default | Purpose |
|---|---|---|
| `TRUSTED_PROXIES` | loopback and private networks | Proxies whose `X-Forwarded-*` headers are believed |
| `RATE_LIMIT_AUTH_PER_MINUTE` | 30 | Sign-in, registration and reset requests per address (0 = off) |
| `RATE_LIMIT_UNITS_PER_HOUR` | 10 | New units per address (0 = off) |
| `STORAGE_ENCRYPTION_NEW_KEY` | blank | Base64 32-byte key to rotate to. When it's set, stored documents are re-encrypted with it. |
| `DOMAIN_VERIFICATION` | blank | `skip` accepts custom domains without DNS. **Tests only.** |

The test suites register many accounts quickly. Run them against an instance with both rate limits set to 0. Run `multi_unit_test.py` with `DOMAIN_VERIFICATION=skip`.

## Verification after fixes

| Check | Result |
|---|---|
| `tests/api_rules_test.py` | 646 / 646 pass (adds invitation type and address/allergy checks) |
| `tests/accounts_test.py` | 76 / 76 pass |
| `tests/multi_unit_test.py` | 92 / 92 pass (adds claim and domain-verification checks) |
| Fix regression checks (H1, M1–M5, M8, L3) | all pass |
| Cross-unit probes and hub proof of concept | all pass; no leak |
| Key rotation and path binding (end to end) | all pass |
| Fuzzer and authorization matrix (265 operations) | 0 findings (was 7). New domain and encryption endpoints refuse every low-privilege identity. |
| .NET solution build, Angular production build | pass |

Tests changed for intentional behaviour changes:
- Copied invitation links differ from the emailed token.
- The invitation lookup no longer returns a phone number.
- New units need their claim.
- Invitations need a member type.
- Custom domains need verifying.
- Address and allergy visibility follows the new rules.
