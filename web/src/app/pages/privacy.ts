import { Component, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { UnitService } from '../core/unit';
import { CONTACT_EMAIL } from '../core/site-info';

/**
 * The privacy policy of the ScoutPages platform, linked from the footer on every page: who we are, what we collect and
 * how, how we use and share it, your choices, children's privacy, security and retention, changes, questions. It speaks
 * for the platform only (not for any organization a unit belongs to) and describes what the site actually does.
 */
@Component({
  imports: [RouterLink],
  template: `
  <article class="card policy">
    <h1 style="margin-top:0">Privacy Policy</h1>
    <p class="muted small">Effective December 7, 2026</p>
    <p>This policy explains what information the ScoutPages platform collects through this website, why, and how it is protected. Youth members, their
      families and volunteers trust us with their information, and we treat it with care and respect.</p>

    <h2>Who we are</h2>
    <p>"We", "us" and "our" mean ScoutPages, the platform that runs this website. Units and groups use the platform to manage their members, events
      and communications.
      @if (units.multi) { This site hosts several units. Each unit's information is kept separate, and each unit's leaders manage its own members' information. }
      This policy covers the platform only. Organizations a unit belongs to, and other services you use, have their own privacy policies.</p>

    <h2>What we collect</h2>
    <ul>
      <li><strong>Membership information</strong> you or a parent or guardian provide when registering: name, email address, phone number, postal address,
        date of birth, gender, member type (youth or adult), den, patrol or group, and member ID (such as a Scoutbook ID).</li>
      <li><strong>Family and emergency contacts</strong>: guardians, emergency contacts and the primary emergency contact for a youth member.</li>
      <li><strong>Health and safety information</strong>: Annual Health and Medical Record forms you upload, allergies, and swim classification.</li>
      <li><strong>Program information</strong>: ranks, positions, awards, event RSVPs and answers to event or post questions, event positions,
        attendance and check-ins, and equipment checked out.</li>
      <li><strong>Messages and content</strong> you send in message channels or on events, and documents and photos you upload.</li>
      <li><strong>Sign-in information</strong>: your password (stored only in a protected, hashed form), or the account identifier, name, email and
        picture from Google, Microsoft, Apple or Facebook if you sign in with them.</li>
      <li><strong>Technical information</strong>: the date, time and internet (IP) address of important actions, kept in the unit's audit log.</li>
    </ul>

    <h2>How we collect information</h2>
    <p>We collect information when you or your parent or guardian register, update a profile, RSVP, answer questions, upload documents, send messages
      or otherwise use the site, and when unit leaders who manage membership enter it for you. We do not use advertising or analytics cookies or
      tracking technologies, and we do not follow you across other websites. Signing in with Google, Microsoft, Apple or Facebook uses a short-lived
      cookie only to complete the sign-in, and your sign-in is kept in your browser until you sign out. We do not respond to "Do Not Track" signals
      because we do not track.</p>

    <h2>How we use information</h2>
    <ul>
      <li>To run the unit's program: events, RSVPs, positions, advancement and awards, equipment and communications.</li>
      <li>To communicate with you about your membership, events, posts and your account.</li>
      <li>To care for participants' health and safety, including health forms for those responsible at an event, emergency contacts, and
        allergies.</li>
      <li>To support youth protection, such as requiring two registered adult leaders or a youth member's guardian in every message
        channel with youth, allowing the unit's Youth Protection Officer to review channels, and showing a youth member's email, phone
        and date of birth only to User Managers and Youth Protection Officers (never in downloads).</li>
      <li>To keep the site secure and to detect and investigate misuse.</li>
    </ul>

    <h2>Sharing your information</h2>
    <p>We do not sell, rent or trade personal information, and we do not use it for marketing. Information is shared only:</p>
    <ul>
      <li><strong>Within the unit, by role.</strong> Members see what their role needs. For example, leaders see the member roster, and guardians see and
        update their youth members' profiles. Health forms can be opened only by the member, their guardians, the unit's Health Officer, and the
        Health Officer assigned to an event they attend (until a week after it). Each time a health form is opened, it is recorded.</li>
      <li><strong>Publicly, only when marked public.</strong> Events, posts, pages and documents that the unit marks as public can be seen without signing
        in. Everything else requires an approved account.</li>
      <li><strong>With service providers</strong> that host the site, store files or send email for us, only to provide those services.</li>
      @if (units.multi) {
        <li><strong>With the site's administrators</strong>, who may sign in as a unit's System Manager to help the unit. Each time, it is recorded in
          the unit's audit log and the System Manager is emailed.</li>
      }
      <li><strong>When required by law</strong>, or when needed to protect the safety of members or others.</li>
    </ul>

    <h2>Your controls and choices</h2>
    <p>You can view and update your profile at any time. A parent or guardian can view and update their youth member's profile. You may choose not to
      provide some information, but some of it (such as emergency contacts or health forms for an outing) may be needed to take part in certain
      activities. Some messages, such as RSVP confirmations or messages about health and safety, are part of membership. You can remove your
      profile photo at any time.</p>
    <p><strong>Deleting your account.</strong> You can delete your own account at any time from your profile (Security tab), after confirming
      it's you by signing in again. Your account is then deactivated and signed out everywhere, and we remove your other profile details (such as
      phone, address, birth date, gender, member ID, allergies and swim test), your password, two-step verification and linked sign-ins, your
      positions, awards and roles, and your guardian and emergency contact links. Your profile photo and every health form are deleted from
      storage. We keep only your email address and display name, so the unit's past records, such as event sign-ups, messages and the activity
      log, still show who they were from. Messages and posts you wrote stay under your name; to have those removed, or to deactivate or remove
      information from someone else's account, ask the unit's leaders.</p>

    <h2>Children's privacy</h2>
    <p>Protecting youth, including their privacy online, is central to this platform. Youth members under 13 should be registered by, and linked to, a
      parent or legal guardian. Consistent with the U.S. Children's Online Privacy Protection Act (COPPA), a parent or guardian may review their
      child's information, correct it, have it removed, and stop its further collection or use, by updating the child's profile or asking the unit's
      leaders, who can deactivate the child's account and remove its information. A unit can turn messaging off for youth members (packs start with it off). If we learn that we collected information from a child under
      13 without a parent's involvement, we will remove it or promptly ask for the parent's consent.</p>

    <h2>Data security, integrity and retention</h2>
    <p>We use technical and administrative safeguards to protect your information: sign-in for anything that isn't public, role-based access, hashed
      passwords, encrypted storage of documents (including health forms) when the site is set up for it, and audit records of sensitive actions.
      No security is perfect, so please keep your password private and sign out on shared devices. We keep information only as long as the unit needs
      it for the purposes above, or longer when the law or safety requires it. A deleted account keeps only its email address and display name,
      as described above; a removed account is deactivated and taken out of use. Some records, such as audit logs and past event sign-ups, are
      kept.</p>

    <h2>Changes</h2>
    <p>We may update this policy as the site, practices or laws change. When a change is significant, we will post a notice on the site, and where
      the law requires it, we will ask for your consent.</p>

    <h2>Comments and questions</h2>
    <p>For questions about your information, or a request about your child's information, contact your unit's leaders. Questions about this site or the
      ScoutPages software can go to <a [href]="'mailto:' + email">{{ email }}</a>. This site may link to other sites; their own privacy policies
      apply there.</p>

    <h2>Region-specific notice</h2>
    <p>California residents: we do not sell or share personal information for direct marketing. You may ask what personal information we have about
      you, and ask for it to be deleted, by contacting your unit's leaders; you can also delete your own account from your profile. Minors may ask for content they have posted publicly to be removed. This
      site is meant for units in the United States.</p>

    <p style="margin-top:1.5rem"><a routerLink="/">← Home</a></p>
  </article>`,
  styles: [`.policy { max-width: 860px; margin: 0 auto; line-height: 1.55; } .policy h2 { margin-top: 1.4rem; } .policy li { margin: .3rem 0; }`],
})
export class PrivacyPage {
  units = inject(UnitService);
  email = CONTACT_EMAIL;
}
