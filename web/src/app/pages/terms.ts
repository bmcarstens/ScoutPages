import { Component, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { UnitService } from '../core/unit';
import { CONTACT_EMAIL } from '../core/site-info';
import { LICENSE_NAME } from './license';

/**
 * The terms of service, linked from the footer on every page: who runs the site, accounts, acceptable use (Youth
 * Protection), content, health information, ending an account, the software, disclaimers, changes, contact. Like the
 * privacy policy, it speaks for the platform and the unit using it, not for any organization a unit belongs to.
 */
@Component({
  imports: [RouterLink],
  template: `
  <article class="card policy">
    <h1 style="margin-top:0">Terms of Service</h1>
    <p class="muted small">Effective December 7, 2026</p>
    <p>These terms apply to anyone who uses this website. By using it or creating an account, you agree to them and to the
      <a routerLink="/privacy">Privacy Policy</a>. If you don't agree, please don't use the site.</p>

    <h2>Who runs this site</h2>
    <p>This site runs on ScoutPages, software that units and groups use to manage their members, events and communications. Each unit's leaders
      run their unit's part of the site: they approve members, give out roles and decide what is shared.
      @if (units.multi) { This site hosts several units, and each unit's information is kept separate. }
      These terms cover the site and its software only. Organizations a unit belongs to, and services you sign in with (Google, Microsoft, Apple or
      Facebook), have their own terms.</p>

    <h2>Your account</h2>
    <ul>
      <li>Give accurate information, and keep it up to date on your profile.</li>
      <li>Keep your password private, and sign out on shared devices. You're responsible for what's done with your account. Tell a leader straight
        away if you think someone else has used it.</li>
      <li>One person per account. Youth members under 13 must be registered by, and linked to, a parent or legal guardian, who is responsible for
        their use of the site.</li>
      <li>A unit's leaders approve new accounts and may decline, limit or deactivate an account, for example when someone leaves the unit or
        breaks these terms.</li>
    </ul>

    <h2>Using the site</h2>
    <p>Use the site for the unit's activities, and treat everyone with the courtesy and respect expected at any meeting or outing. In particular:</p>
    <ul>
      <li><strong>Follow Youth Protection rules online as you would in person.</strong> Adults don't contact youth members one-on-one; message
        channels with youth include at least two registered leaders, and email to youth goes to their parents and guardians too.</li>
      <li>Don't post anything that is harassing, bullying, hateful, threatening, sexual, violent or otherwise inappropriate for a youth program.</li>
      <li>Don't share another person's private information (contact details, health information, photos of youth) outside the unit, or for any
        purpose other than the unit's activities.</li>
      <li>Don't use the site to advertise, sell or solicit, or to send spam.</li>
      <li>Don't try to get into accounts, information or parts of the site you haven't been given access to, or interfere with how it works.</li>
    </ul>
    <p>Leaders and Youth Protection Officers may review messages and content, and remove content or restrict accounts, to keep members safe. If
      anything makes you uncomfortable, tell a leader you trust. Concerns about the safety of a youth member can also go to the
      <strong>Scouts First Helpline at 1-844-726-8871</strong>.</p>

    <h2>Your content</h2>
    <p>You keep ownership of what you post: messages, photos, documents and answers. You allow the unit and the site to store and show it to the
      members it's shared with, for the unit's activities. Only post what you have the right to share, and get permission before posting a photo of
      someone else's child. Leaders may edit or remove content that breaks these terms.</p>

    <h2>Health and safety information</h2>
    <p>Health forms and allergies are shared only with the people who need them to keep members safe, as described in the
      <a routerLink="/privacy">Privacy Policy</a>. Opening a health form needs you to confirm who you are. If you download or print one, you're
      responsible for every copy: delete the digital copies and shred the printed ones (or turn them in to a leader) when you're done. The site
      helps a unit keep track of information; it doesn't give medical advice or replace a leader's judgment or emergency services.</p>

    <h2>Ending your account</h2>
    <p>You can delete your own account at any time from your profile (Security tab). What's removed and what's kept is described in the
      <a routerLink="/privacy">Privacy Policy</a>. A unit's leaders may also deactivate an account. These terms keep applying to anything you did
      while you had an account.</p>

    <h2>The software</h2>
    <p>ScoutPages is free to use and modify for noncommercial purposes under the
      <a routerLink="/license">{{ licenseName }}</a>. Whoever runs this site is responsible for hosting it, keeping it up to date and backing it up.</p>

    <h2>Disclaimers and limits</h2>
    <p>The site is provided <strong>as is</strong> and <strong>as available</strong>. It may sometimes be unavailable, and information on it
      (such as event times or rosters) may be out of date, so check with a leader when it matters. As far as the law allows, the site's operators
      and the software's authors aren't liable for any indirect or consequential loss, or for loss of data, from using or being unable to use the
      site. Nothing in these terms limits a right you have under the law that can't be limited.</p>

    <h2>Changes</h2>
    <p>We may update these terms as the site, practices or laws change. When a change is significant, we will post a notice on the site.
      Continuing to use the site after a change means you accept the updated terms.</p>

    <h2>Questions</h2>
    <p>For questions about your unit or your account, contact your unit's leaders. Questions about this site or the ScoutPages software can go to
      <a [href]="'mailto:' + email">{{ email }}</a>.</p>

    <p style="margin-top:1.5rem"><a routerLink="/">← Home</a></p>
  </article>`,
  styles: [`.policy { max-width: 860px; margin: 0 auto; line-height: 1.55; } .policy h2 { margin-top: 1.4rem; } .policy li { margin: .3rem 0; }`],
})
export class TermsPage {
  units = inject(UnitService);
  email = CONTACT_EMAIL;
  licenseName = LICENSE_NAME;
}
