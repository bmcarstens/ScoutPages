import { Component, computed, inject, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { Api, errorText } from '../core/api';
import { AdminTabs } from '../shared/admin-tabs';
import { BrandingService } from '../core/branding';
import { MarkdownEditor } from '../shared/markdown';
import { Auth } from '../core/auth';
import { UnitService } from '../core/unit';
import { LookupService } from '../core/lookups';
import { userTypeLabels, userTypeOptions } from '../core/enums';
import { TimeZoneSelect } from '../shared/time-zone-select';
import { ReauthForm } from '../shared/reauth-form';
import { ReauthTicket } from '../shared/reauth-ticket';
import { offeredUnitTypes, unitTypeInfo } from '../core/unit-types';

/**
 * System Manager only, three Admin tabs: Unit (name, address, type, sign-in and features), Email (welcome emails,
 * notifications and a test email) and Tools (test accounts, sample content and site reset).
 */
@Component({
  imports: [TimeZoneSelect, RouterLink, FormsModule, AdminTabs, MarkdownEditor, ReauthForm],
  template: `
  <app-admin-tabs [active]="section()" />
  @if (err()) { <div class="error">{{ err() }}</div> }
  @if (msg()) { <div class="ok">{{ msg() }}</div> }
  @if (section() === 'unit') {
  @if (info(); as i) {
    <div class="card">
      <h2 style="margin-top:0">Unit</h2>
      <p class="small muted">This unit's own settings. {{ i.multiUnit ? 'Its address is ' + i.unitUrl + (i.unit.customDomain ? ' (also ' + i.slugUrl + ')' : ' (or the slug as a subdomain, if the site is set up for it)') + '.' : '' }}</p>
      <div class="row">
        <label>Name <input [(ngModel)]="unitForm.name" maxlength="200"></label>
        @if (i.multiUnit) { <label>Address (slug) <input [(ngModel)]="unitForm.slug" maxlength="40" pattern="[a-z0-9-]+"></label> }
        @if (i.multiUnit && !i.unit.isSystemAdmin) { <label>City <input [(ngModel)]="unitForm.city" maxlength="100"></label> }
        @if (i.multiUnit && !i.unit.isSystemAdmin) { <label>State <input [(ngModel)]="unitForm.state" maxlength="50"></label> }
        @if (i.multiUnit && !i.unit.isSystemAdmin) {
          <label class="check" style="align-self:flex-end"><input type="checkbox" [(ngModel)]="unitForm.unlisted">Unlisted (not on the All units page)</label>
        }
        @if (i.multiUnit) { <label>Custom domain <input [(ngModel)]="unitForm.customDomain" maxlength="253" placeholder="troop4.com"></label> }
        @if (i.unit.isSystemAdmin) { <label>Type <input value="Custom" disabled title="The System Admin unit is always a custom unit"></label> }
        @else {
          <label>Type <select [(ngModel)]="unitForm.unitType">
            @for (t of typeChoices(i.unit.unitType); track t.id) { <option [ngValue]="t.id">{{ t.name }}</option> }
          </select></label>
        }
      </div>
      @if (i.multiUnit) {
        <p class="small muted">Optional: the unit's own domain, such as troop4.com. The www form (www.troop4.com) works too, and "www." is
          dropped when saving. Point the domain's DNS at this site and add it to the site's certificate first. A new domain starts
          working once you prove it's yours with a DNS TXT record (shown after saving); blank removes the domain.</p>
        @if (i.unit.customDomain) { <p class="small">Verified domain: <b>{{ i.unit.customDomain }}</b></p> }
        @if (pendingDomain(); as pd) {
          <div class="warn small">
            <b>{{ pd.domain }}</b> is waiting to be verified. At your DNS provider, add a TXT record:
            <div>Name: <code>{{ pd.recordName }}</code> <button class="small secondary" style="padding:.05rem .4rem" (click)="copy(pd.recordName, 'Record name')">Copy</button></div>
            <div>Value: <code>{{ pd.recordValue }}</code> <button class="small secondary" style="padding:.05rem .4rem" (click)="copy(pd.recordValue, 'Record value')">Copy</button></div>
            <div style="margin-top:.4rem">
              <button class="small" (click)="verifyDomain(i)">Verify</button>
              <button class="small secondary" style="margin-left:.4rem" (click)="cancelPendingDomain()">Cancel</button>
              <span class="muted"> New DNS records can take a while to show up.</span>
            </div>
          </div>
        }
      }
      @if (unitForm.unitType !== i.unit.unitType) {
        <div class="warn small">Changing the type shows the other program's ranks, dens/patrols/groups and positions. Add its ranks and positions
          on the Groups &amp; positions and Ranks &amp; awards tabs afterwards{{ !typeInfo(unitForm.unitType).ranks && !typeInfo(unitForm.unitType).positions ? ' (a ' + typeInfo(unitForm.unitType).name.toLowerCase() + ' unit makes its own)' : '' }}.</div>
      }
      <button class="small" (click)="saveUnit(i)">Save unit</button>
      @if (i.unit.isSystemAdmin) { <span class="badge" style="margin-left:.5rem">System Admin unit</span> }
    </div>
  }

  @if (signIn(); as si) {
  <div class="card">
    <h2 style="margin-top:0">Sign-in</h2>
    <label class="check"><input type="checkbox" [(ngModel)]="localLoginChoice" [disabled]="!si.serverAllows">
      Allow email + password sign-in (besides Google, Microsoft, Apple and Facebook)</label>
    @if (!si.serverAllows) {
      <p class="small muted">Off for every unit on this server (AUTH_ALLOW_LOCAL_LOGIN=false).</p>
    } @else if (si.noSocial) {
      <div class="warn small">No social sign-in (Google, Microsoft, Apple or Facebook) is set up on this server, so email + password stays on
        whatever is chosen here: it's the only way to sign in.</div>
    } @else {
      <p class="small muted">Off by default. When it's off, members sign in with Google, Microsoft, Apple or Facebook, and new members register with one.
        Members with a social login can switch between their units from their name's menu.</p>
    }
    @if (si.serverAllows && !si.noSocial && !localLoginChoice && si.passwordOnlyMembers) {
      <div class="warn small">{{ si.passwordOnlyMembers }} member{{ si.passwordOnlyMembers === 1 ? ' signs' : 's sign' }} in only with a password. After
        turning this off they can continue with a social login that uses the same email (they'll link it with their password first, so
        turn it off only once they have), or a manager can invite them again.</div>
    }
    <button class="small" (click)="saveSignIn()" [disabled]="busy() || localLoginChoice === si.localLogin">Save sign-in</button>

    <h3 style="margin:1.2rem 0 .4rem">New members</h3>
    <label class="check"><input type="checkbox" [(ngModel)]="autoApproveChoice">Approve new youth, Unit Adults and External Adults automatically when they register</label>
    @if (autoApproveChoice) {
      <div class="warn small">Youth, Unit Adults and External Adults who register can see members-only pages right away (events, posts,
        documents and the member directory), without a User Manager checking who they are first. Registered leaders (of the unit or external)
        always wait for a User Manager. User Managers are emailed about each new member, and can deactivate anyone who shouldn't be here on
        Members.</div>
    } @else {
      <p class="small muted">Off by default: a User Manager approves each new member before they see more than public content. Invitations
        from User Managers and System Managers are always approved on sign-up. Even when on, registered leaders (of the unit or external)
        always wait for a User Manager.</p>
    }
    <button class="small" (click)="saveRegistration()" [disabled]="busy() || autoApproveChoice === si.autoApprove">Save</button>
  </div>
  }

  <div class="card">
    <h2 style="margin-top:0">Features</h2>
    <label class="check"><input type="checkbox" [(ngModel)]="features.messaging">Messaging (chat channels)</label>
    @if (features.messaging) {
      <div style="margin:0 0 .5rem 1.6rem">
        <span class="small muted">For</span>
        @for (t of memberTypes; track t.value) {
          <label class="check"><input type="checkbox" [checked]="messagingFor(t.value)" (change)="toggleMessaging(t.value)">{{ t.plural }}</label>
        }
        <p class="small muted" style="margin:.2rem 0 0">Members of an unchecked type don't see Messages and can't use it. Packs start with it off for Youth.</p>
      </div>
    }
    <label class="check"><input type="checkbox" [(ngModel)]="features.equipment">Equipment (gear and check-out)</label>
    <label class="check"><input type="checkbox" [(ngModel)]="features.healthUploads">Health form uploads</label>
    @if (!features.healthUploads) {
      <p class="small muted" style="margin:0 0 .5rem 1.6rem">Members still record which health form they completed and when, but don't upload the
        file. Forms already uploaded stay until they're removed. The health forms themselves are on the Health forms tab.</p>
    }
    <p class="small muted">Turning one off hides it from the menu and event pages and stops it on the server. Nothing is deleted;
      turning it back on brings everything back.</p>
    <button class="small" (click)="saveFeatures()" [disabled]="busy()">Save features</button>
  </div>

  <div class="card">
    <h2 style="margin-top:0">Member ID</h2>
    <p class="small muted">What the unit calls a member's ID in its national organization's system. It's an optional field on profiles and
      registration, and a column on the member list.</p>
    <label>Name for the ID <input [(ngModel)]="memberIdLabel" maxlength="40" [placeholder]="brand.branding().defaultMemberIdLabel || 'Member ID'"></label>
    <p class="small muted" style="margin-top:-.3rem">Leave it blank for the default for {{ unitTypeName() }}: <strong>{{ brand.branding().defaultMemberIdLabel }}</strong>.</p>
    <button class="small" (click)="saveMemberIdLabel()" [disabled]="busy() || memberIdLabel.trim() === (brand.branding().customMemberIdLabel ?? '')">Save</button>
  </div>

  <div class="card">
    <h2 style="margin-top:0">Link in the user menu</h2>
    <p class="small muted">A link to another site in each member's menu, opened in a new tab: for example the unit's records in Scoutbook.</p>
    <label class="check"><input type="radio" name="xl" value="default" [(ngModel)]="link.mode">
      Default for {{ unitTypeName() }}: @if (brand.branding().defaultExternalLink; as d) { <strong>{{ d.label }}</strong> <span class="muted small">({{ d.url }})</span> } @else { no link }</label>
    <label class="check"><input type="radio" name="xl" value="custom" [(ngModel)]="link.mode">Our own link</label>
    @if (link.mode === 'custom') {
      <div class="row" style="margin-left:1.6rem">
        <label>Name <input [(ngModel)]="link.label" maxlength="40" placeholder="e.g. Scoutbook"></label>
        <label>Address <input type="url" [(ngModel)]="link.url" maxlength="500" placeholder="https://"></label>
      </div>
    }
    <label class="check"><input type="radio" name="xl" value="none" [(ngModel)]="link.mode">No link</label>
    <button class="small" (click)="saveExternalLink()" [disabled]="busy() || (link.mode === 'custom' && (!link.label.trim() || !link.url.trim()))">Save link</button>
  </div>

  <div class="card">
    <h2 style="margin-top:0">Other links</h2>
    <p class="small muted">More links in the <strong>Links</strong> section of each member's menu, after the one above, in this order. Each opens in
      a new tab: for example the council's site, the unit's photo album or a shared calendar.</p>
    @for (l of menuLinks; track $index; let i = $index) {
      <div class="row" style="align-items:flex-end">
        <label>Name <input [(ngModel)]="l.label" maxlength="40" placeholder="e.g. Council"></label>
        <label>Address <input type="url" [(ngModel)]="l.url" maxlength="500" placeholder="https://"></label>
        <span class="actions" style="flex:0 0 auto">
          <button class="small secondary" (click)="moveMenuLink(i, -1)" [disabled]="i === 0" [attr.aria-label]="'Move ' + (l.label || 'link') + ' up'">↑</button>
          <button class="small secondary" (click)="moveMenuLink(i, 1)" [disabled]="i === menuLinks.length - 1" [attr.aria-label]="'Move ' + (l.label || 'link') + ' down'">↓</button>
          <button class="small danger" (click)="menuLinks.splice(i, 1)" [attr.aria-label]="'Remove ' + (l.label || 'link')">Remove</button>
        </span>
      </div>
    } @empty { <p class="small muted">No other links.</p> }
    <div class="actions" style="margin-top:.5rem">
      <button class="small secondary" (click)="menuLinks.push({ label: '', url: '' })" [disabled]="menuLinks.length >= 20">Add a link</button>
      <button class="small" (click)="saveMenuLinks()" [disabled]="busy() || menuLinksIncomplete()">Save links</button>
    </div>
  </div>
  }

  @if (section() === 'email') {

  @if (welcome().length) {
  <div class="card">
    <h2 style="margin-top:0">Welcome emails</h2>
    <p class="small">Sent in the unit's email template as soon as someone finishes registering, one message for each member type. Until you
      change one, members get a default written for your unit's type that explains how they use the site. Save a message blank to send none. Use <code>{{ '{{name}}' }}</code> for the new member's name and <code>{{ '{{unit}}' }}</code> for the unit's.
      A Youth member's welcome also goes to their parents and guardians (in a pack, only to them).</p>
    <div class="tabs">
      @for (w of welcome(); track w.userType) {
        <button [class.active]="welcomeType() === w.userType" (click)="welcomeType.set(w.userType)">
          {{ w.label }}@if (w.body?.trim()) { <span title="Has a message"> ✓</span> }</button>
      }
    </div>
    @if (currentWelcome(); as w) {
      <label>Subject <input [(ngModel)]="w.subject" maxlength="200" placeholder="Welcome to {{ info()?.siteName ?? 'the unit' }}"></label>
      <label>Message for {{ w.label }} members @if (w.isDefault) { <span class="badge">Default</span> }</label>
      <app-markdown-editor [name]="'welcome' + w.userType" [(value)]="w.body" minHeight="180px"
        placeholder="Hi {{ '{{name}}' }}, welcome to {{ '{{unit}}' }}! …" />
      <div class="actions" style="margin-top:.6rem">
        <button class="small" (click)="saveWelcome(w)" [disabled]="busy()">Save {{ w.label }} welcome</button>
        <button class="small secondary" (click)="testWelcome(w)" [disabled]="busy() || !w.body?.trim()">Send me a test</button>
        @if (!w.isDefault) { <button class="small secondary" (click)="resetWelcome(w)" [disabled]="busy()">Reset to default</button> }
      </div>
    }
  </div>
  }

  @if (notify(); as n) {
  <div class="card">
    <h2 style="margin-top:0">Email notifications</h2>
    <p class="small">Automatic email to members, in the unit's email template. Scouts' parents and guardians are always copied, and in a pack
      Cub Scouts' email goes to their parents instead.</p>
    <h3>When something goes live</h3>
    <label class="check"><input type="checkbox" [(ngModel)]="n.announceEvents">Email all members about a new event when it's published (or on its "show on" date)</label>
    <label class="check"><input type="checkbox" [(ngModel)]="n.announcePosts">Email a new post's audience when it's published (or on its "show on" date)</label>
    <p class="small muted" style="margin:.2rem 0 0 1.6rem">Pages are only emailed when their author ticks "Email the audience". Posts that must be read are always emailed.</p>
    <label class="check"><input type="checkbox" [(ngModel)]="n.equipmentReceipts">Email a receipt when equipment is checked out and checked in</label>

    <h3>Reminders</h3>
    <div class="row" style="align-items:flex-end">
      <label style="flex:0 0 12rem">Send every (days, 0 = off)
        <input type="number" min="0" [max]="notifyMax()" [(ngModel)]="n.reminderDays"></label>
      <label>Unit time zone
        <app-time-zone-select [(value)]="n.timeZone" blankLabel="UTC (not set)" /></label>
    </div>
    <div [style.opacity]="n.reminderDays > 0 ? 1 : .5">
      <label class="check"><input type="checkbox" [(ngModel)]="n.remindMessages" [disabled]="!(n.reminderDays > 0)">Messages they haven't seen yet (the latest few from each conversation, when Messaging is on)</label>
      <label class="check"><input type="checkbox" [(ngModel)]="n.remindEvents" [disabled]="!(n.reminderDays > 0)">Upcoming events the member hasn't RSVP'd to</label>
      <label class="check"><input type="checkbox" [(ngModel)]="n.remindPosts" [disabled]="!(n.reminderDays > 0)">Posts they must read and haven't confirmed (for 60 days after the post goes live)</label>
      <label class="check"><input type="checkbox" [(ngModel)]="n.remindEquipment" [disabled]="!(n.reminderDays > 0)">Equipment to return (event gear after the event ends; other gear after it's been out a reminder period)</label>
    </div>
    <p class="small muted">Each person gets one email listing everything waiting for them and their Scouts, sent after 8 AM in the unit's time zone.
      A youth member's reminder goes to them with their guardians copied.
      Event times in all email use this time zone.
      @if (notifyInfo()?.lastReminderRun; as last) { Last sent {{ fmt(last) }}. }
      @if (notifyInfo()?.nextReminderRun; as next) { Next: about {{ fmt(next) }}. }</p>
    <div class="actions">
      <button (click)="saveNotify()" [disabled]="busy()">Save notifications</button>
      <button class="secondary" (click)="sendRemindersNow()" [disabled]="busy()" title="Send the reminder email now; the next one follows after the interval">Send reminders now</button>
    </div>
  </div>
  }

  @if (mailProvider(); as mp) {
  <div class="card">
    <h2 style="margin-top:0">Email provider</h2>
    @if (!mailEditing()) {
      @if (mp.own; as o) {
        <p class="small">This unit sends its email through its own <strong>{{ providerNames[o.provider] }}</strong>
          @if (o.provider === 'smtp') { server {{ o.smtpHost }}:{{ o.smtpPort }} }@else if (o.provider === 'mailgun') { domain {{ o.apiDomain }} },
          from <strong>{{ o.fromName ? o.fromName + ' <' + o.fromAddress + '>' : o.fromAddress }}</strong>.
          @if (o.backups.length) { If it fails, {{ o.backups.length }} backup SMTP server{{ o.backups.length === 1 ? ' is' : 's are' }} tried ({{ backupList(o.backups) }}). }
          If none of them can send, the site's email is used.</p>
        <div class="actions">
          <button class="secondary" (click)="editMailProvider()">Change…</button>
          <button class="secondary" (click)="clearMailProvider()" [disabled]="busy()">Use the site's email instead</button>
        </div>
      } @else {
        <p class="small">This unit's email goes through the site's email ({{ mp.site === 'none' ? 'not set up: emails are only logged' : providerNames[mp.site] ?? mp.site }}).
          You can send it through your own SMTP server, SendGrid or Mailgun account instead, from your own address.</p>
        <button class="secondary" (click)="editMailProvider()">Use our own email provider…</button>
      }
    } @else {
      <div>
        <div class="row">
          <label>Provider <select name="mp-provider" [(ngModel)]="mailForm2.provider">
            <option value="smtp">SMTP server</option><option value="sendgrid">SendGrid</option><option value="mailgun">Mailgun</option></select></label>
          <label style="flex:2">From address <input type="email" name="mp-from" [(ngModel)]="mailForm2.fromAddress" required placeholder="troop12@example.org"
            title="An address this provider is allowed to send from"></label>
          <label style="flex:2">Sender name <input name="mp-name" [(ngModel)]="mailForm2.fromName" maxlength="100" [placeholder]="info()?.siteName ?? ''"></label>
        </div>
        @if (mailForm2.provider === 'smtp') {
          <div class="row">
            <label style="flex:2">Server <input name="mp-host" [(ngModel)]="mailForm2.smtpHost" placeholder="smtp.example.org" required></label>
            <label>Port <input type="number" name="mp-port" [(ngModel)]="mailForm2.smtpPort" min="1" max="65535"></label>
            <label>Security <select name="mp-sec" [(ngModel)]="mailForm2.smtpSecurity">
              @for (s of securities; track s) { <option [value]="s">{{ s }}</option> }</select></label>
          </div>
          <div class="row">
            <label>User name <input name="mp-user" [(ngModel)]="mailForm2.smtpUsername" autocomplete="off" placeholder="Blank: no sign-in"></label>
            <label>Password <input type="password" name="mp-pass" [(ngModel)]="mailForm2.smtpPassword" autocomplete="new-password"
              [placeholder]="mp.own?.hasSmtpPassword ? 'Saved (blank keeps it)' : ''"></label>
          </div>
        } @else {
          <div class="row">
            <label style="flex:2">API key <input type="password" name="mp-key" [(ngModel)]="mailForm2.apiKey" autocomplete="new-password"
              [placeholder]="mp.own?.hasApiKey && mp.own?.provider === mailForm2.provider ? 'Saved (blank keeps it)' : ''"></label>
            @if (mailForm2.provider === 'mailgun') {
              <label>Sending domain <input name="mp-domain" [(ngModel)]="mailForm2.apiDomain" placeholder="mg.example.org"></label>
              <label>Region <select name="mp-region" [(ngModel)]="mailForm2.apiBaseUrl">
                <option value="">US</option><option value="https://api.eu.mailgun.net">EU</option></select></label>
            }
          </div>
        }
        <h3 style="margin:.8rem 0 .2rem">Backup SMTP servers</h3>
        <p class="small muted" style="margin:0">Tried in order when the provider above can't send (at most 5). A blank password keeps the saved one for the same server and user name.</p>
        @for (b of mailForm2.backups; track $index; let i = $index) {
          <div class="row">
            <label style="flex:2">Server <input [name]="'bk-host' + i" [(ngModel)]="b.host" placeholder="smtp2.example.org"></label>
            <label>Port <input type="number" [name]="'bk-port' + i" [(ngModel)]="b.port" min="1" max="65535"></label>
            <label>Security <select [name]="'bk-sec' + i" [(ngModel)]="b.security">@for (s of securities; track s) { <option [value]="s">{{ s }}</option> }</select></label>
            <label>User name <input [name]="'bk-user' + i" [(ngModel)]="b.username" autocomplete="off"></label>
            <label>Password <input type="password" [name]="'bk-pass' + i" [(ngModel)]="b.password" autocomplete="new-password" [placeholder]="b.hasPassword ? 'Saved' : ''"></label>
            <button type="button" class="small secondary" style="align-self:flex-end" (click)="mailForm2.backups.splice(i, 1)">Remove</button>
          </div>
        }
        @if (mailForm2.backups.length < 5) { <button type="button" class="small secondary" (click)="addBackup()">Add a backup SMTP server</button> }
        <p class="small muted">All of this unit's email, including password resets and sign-in codes, will go through these. Confirm it's you to save.</p>
        @if (reauth.notice()) { <div class="warn small">{{ reauth.notice() }}</div> }
        @if (!reauth.confirmed()) {
          <app-reauth-form emulatingText="The email provider can't be changed while emulating someone." (leaving)="rememberMailProvider()" />
        } @else { <p class="small ok" style="margin:.4rem 0">✔ Identity confirmed.</p> }
        <div class="actions" style="margin-top:.6rem">
          <button type="button" (click)="saveMailProvider()" [disabled]="busy() || !reauth.confirmed()">{{ busy() ? 'Saving…' : 'Save' }}</button>
          <button type="button" class="secondary" (click)="mailEditing.set(false)">Cancel</button>
        </div>
      </div>
    }
  </div>
  }

  <div class="card">
    <h2 style="margin-top:0">Email test</h2>
    <p class="small">Sends one email right away from this unit's sender, so you can check that mail is set up and arrives (look in
      spam too). {{ canSendAnywhere() ? '' : 'It can only go to your own address.' }}</p>
    <form (ngSubmit)="sendTestEmail()">
      <div class="row">
        <label style="flex:2">From <input name="from" [value]="info()?.emailFrom ?? ''" readonly disabled
          title="Every email from this unit uses this sender. It comes from the unit's name and address and EMAIL_FROM."></label>
      </div>
      <div class="row">
        <label>To <input type="email" name="to" [(ngModel)]="mailForm.to" [disabled]="!canSendAnywhere()" required></label>
        <label style="flex:2">Subject <input name="subject" [(ngModel)]="mailForm.subject" maxlength="200"></label>
      </div>
      <label>Message <textarea name="body" [(ngModel)]="mailForm.body" rows="6" maxlength="5000"></textarea></label>
      <div class="actions">
        <button type="submit" [disabled]="busy() || !mailForm.to">{{ busy() ? 'Sending…' : 'Send test email' }}</button>
        <button type="button" class="secondary" (click)="resetMailForm()" [disabled]="busy()">Restore defaults</button>
      </div>
    </form>
  </div>
  }

  @if (section() === 'tools') {
  <div class="card">
    <h2 style="margin-top:0">Test accounts</h2>
    <p class="small">Sample members that use your email address with a tag, e.g. <code>{{ example() }}</code>, so their mail reaches your inbox:
      one for each role (except System Manager), 10 youth with 1 to 3 guardians each, spread over three sample patrols (dens for a pack),
      2 External Registered Leaders and 3 External Adults (emergency contacts for youth), with primary contacts,
      positions and awards.
      They all share one password. Use Emulate on the Members page to try them without signing out.</p>
    @if (tests(); as t) {
      @if (t.password) {
        <div class="ok">Password for every test account: <strong><code>{{ t.password }}</code></strong>
          <button class="small secondary" style="margin-left:.5rem" (click)="copy(t.password, 'Password')">Copy</button></div>
        @if (!t.localLogin) { <div class="warn">Email + password sign-in is off for this unit (see Sign-in on the Unit tab), so test accounts can't sign in with it; use Emulate instead.</div> }
      }
      <div class="actions">
        <button (click)="generate()" [disabled]="busy()">{{ t.accounts.length ? 'Recreate missing test accounts' : 'Generate test accounts' }}</button>
        @if (t.accounts.length) { <button class="danger" (click)="removeTests()" [disabled]="busy()">Remove all test accounts</button> }
      </div>
      @if (skipped().length) { <p class="small warn">Skipped (a real member already uses the address): {{ skipped().join(', ') }}</p> }
      @if (t.accounts.length) {
        <div class="table-wrap" style="margin-top:.6rem"><table>
          <tr><th>Name</th><th>Email</th><th>Type</th><th>Roles</th></tr>
          @for (c of t.accounts; track c.id) {
            <tr><td><a [routerLink]="['/members', c.id]">{{ c.displayName }}</a></td><td>{{ c.email }} <button class="small secondary" style="padding:.05rem .4rem" title="Copy email" (click)="copy(c.email, 'Email')">Copy</button></td><td>{{ types[c.userType] }}</td><td>{{ c.roles.join(', ') }}</td></tr>
          }
        </table></div>
      } @else { <p class="muted small">No test accounts.</p> }
    }
  </div>

  <div class="card">
    <h2 style="margin-top:0">Sample content</h2>
    <p class="small"><strong>Events & posts:</strong> three upcoming events (a campout with prices and questions, a service project and a
      Court of Honor) and three posts (public, for guardians and for leaders), all with lorem ipsum text.</p>
    <p class="small"><strong>Equipment:</strong> twelve items with asset tags (tents, dining fly, stove, Dutch oven, chuck box, water jugs,
      first aid kit, lantern, canoe) in a mix of conditions. If the sample campout exists, its tents, stove and chuck box are made available for it.</p>
    <p class="small"><strong>Channels:</strong> three message channels (Patrol Leaders' Council, Spring Campout Planning, Merit Badge Q&A), each with
      members (test accounts when they exist, plus you) and a conversation of formatted messages. Generate test accounts first for the best mix.</p>
    <p class="small muted">Items that already exist are skipped. The Remove buttons take away only the sample items.</p>
    <div class="actions">
      <button (click)="sampleContent()" [disabled]="busy()">Add sample events & posts</button>
      <button (click)="sampleEquipment()" [disabled]="busy()">Add sample equipment</button>
      <button (click)="sampleChannels()" [disabled]="busy()">Add sample channels</button>
    </div>
    <div class="actions" style="margin-top:.5rem">
      <button class="danger" (click)="removeSampleContent()" [disabled]="busy()">Remove sample events & posts</button>
      <button class="danger" (click)="removeSampleEquipment()" [disabled]="busy()">Remove sample equipment</button>
      <button class="danger" (click)="removeSampleChannels()" [disabled]="busy()">Remove sample channels</button>
    </div>
  </div>

  <div class="card" style="border-color:var(--red)">
    <h2 style="margin-top:0">Reset site</h2>
    <p class="small">Permanently deletes all events, posts, documents and stored files (including photos and health forms), equipment and
      message channels. Your account, roles, ranks, {{ unitWord() }}s, positions and the audit log are kept. This can't be undone.</p>
    @if (!resetOpen()) {
      <button class="danger" (click)="resetOpen.set(true)">Reset site…</button>
    } @else {
      <div class="card" style="background:#fdecea;margin:0">
        <strong>Are you sure? Confirm it's you by signing in again.</strong>
        @if (reauth.notice()) { <div class="warn small">{{ reauth.notice() }}</div> }
        <label class="check"><input type="checkbox" name="rm" [(ngModel)]="removeMembers">Also remove every other member (only your account is kept)</label>
        @if (!reauth.confirmed()) {
          <app-reauth-form emulatingText="The site can't be reset while emulating someone." (leaving)="rememberReset()" />
        } @else {
          <p class="small ok" style="margin:.4rem 0">✔ Identity confirmed.</p>
        }
        <div class="actions" style="margin-top:.6rem">
          @if (reauth.confirmed()) { <button type="button" class="danger" (click)="reset()" [disabled]="busy()">{{ busy() ? 'Resetting…' : 'Delete everything' }}</button> }
          <button type="button" class="secondary" (click)="cancelReset()">Cancel</button>
        </div>
      </div>
    }
  </div>

  @if (info()?.multiUnit && !info()?.unit?.isSystemAdmin) {
  <div class="card" style="border-color:var(--red)">
    <h2 style="margin-top:0">Delete site</h2>
    <p class="small">Permanently deletes this {{ unitName() }}: every member (your account too), events, posts, documents and stored files
      (including photos and health forms), equipment, message channels, settings and the audit log. Its address becomes free for another unit.
      This can't be undone.</p>
    @if (!deleteOpen()) {
      <button class="danger" (click)="deleteOpen.set(true)">Delete site…</button>
    } @else {
      <div class="card" style="background:#fdecea;margin:0">
        <strong>Are you sure? Confirm it's you by signing in again.</strong>
        @if (reauth.notice()) { <div class="warn small">{{ reauth.notice() }}</div> }
        <label>Type the unit's address, <strong>{{ info().unit.slug }}</strong>, to confirm
          <input name="deleteConfirm" [(ngModel)]="deleteConfirm" autocomplete="off" spellcheck="false"></label>
        @if (!reauth.confirmed()) {
          <app-reauth-form emulatingText="The site can't be deleted while emulating someone." (leaving)="rememberDelete()" />
        } @else {
          <p class="small ok" style="margin:.4rem 0">✔ Identity confirmed.</p>
        }
        <div class="actions" style="margin-top:.6rem">
          @if (reauth.confirmed()) {
            <button type="button" class="danger" (click)="deleteSite()" [disabled]="busy() || deleteConfirm.trim().toLowerCase() !== info().unit.slug.toLowerCase()">
              {{ busy() ? 'Deleting…' : 'Delete this site' }}</button>
          }
          <button type="button" class="secondary" (click)="cancelDelete()">Cancel</button>
        </div>
      </div>
    }
  </div>
  }

  @if (canSendAnywhere()) {
  <div class="card">
    <h2 style="margin-top:0">Unit type files</h2>
    <p class="small">The unit types (troop, pack, district, custom) with their event positions, emblems and default lists are files in storage, in
      <code>config/unit-types/</code>. Refresh puts back the ones that come with this version of ScoutPages, replacing any changes made to them:
      each file it replaces is saved first in <code>config/unit-types/backup/</code>. Unit types, images and lists you added yourself are left alone,
      and units keep the ranks, positions, event positions and icons they already have.</p>
    <button (click)="refreshTypes()" [disabled]="busy()">Refresh from the built-in files</button>
  </div>
  }
  }`,
})
export class SystemPage {
  /** Which Admin tab (from the route): unit, email or tools. */
  section = input<'unit' | 'email' | 'tools'>('unit');
  private api = inject(Api);
  private brand = inject(BrandingService);
  memberTypes = userTypeOptions;
  /** Messaging, Equipment and health form uploads (saved on their own; see PUT /api/branding/features). */
  features = { messaging: true, equipment: true, messagingUserTypes: 31, healthUploads: true };
  private auth = inject(Auth);
  private lookups = inject(LookupService);
  info = signal<any>(null);
  unitForm: any = { name: '', slug: '', unitType: 1 };
  tests = signal<any>(null);
  skipped = signal<string[]>([]);
  err = signal(''); msg = signal('');
  /** Multi-unit: a custom domain waiting for its DNS TXT record (name and value to add). */
  pendingDomain = signal<{ domain: string; recordName: string; recordValue: string } | null>(null);
  busy = signal(false);
  resetOpen = signal(false);
  removeMembers = false;
  deleteOpen = signal(false);
  deleteConfirm = '';
  unitName = () => this.lookups.data().unitTypeInfo?.name?.toLowerCase() ?? 'unit';
  reauth = inject(ReauthTicket);
  types = userTypeLabels;
  mailForm = { to: '', subject: '', body: '' };
  /** Welcome email per member type (see /api/system/welcome). */
  welcome = signal<Welcome[]>([]);
  welcomeType = signal(1);
  currentWelcome = computed(() => this.welcome().find(w => w.userType === this.welcomeType()));
  /** Email + password sign-in for this unit (see /api/system/sign-in). */
  signIn = signal<any>(null);
  localLoginChoice = false;
  autoApproveChoice = false;
  /** Email notifications (announcements, receipts, reminders). */
  notify = signal<any>(null);
  notifyInfo = signal<any>(null);
  notifyMax = computed(() => this.notifyInfo()?.maxReminderDays ?? 60);
  /** The site operator can test any address; other units' System Managers only their own. */
  canSendAnywhere = computed(() => { const i = this.info(); return !!i && (!i.multiUnit || i.unit.isSystemAdmin); });
  unitWord = () => this.lookups.groupWord().toLowerCase();
  example = computed(() => {
    const email = this.auth.me()?.email ?? 'you@example.org', at = email.lastIndexOf('@');
    return `${email.slice(0, at).split('+')[0]}+Youth1${email.slice(at)}`;
  });

  /** Loads only what the tab shows. */
  async ngOnInit() {
    if (sessionStorage.getItem('sp.siteDelete.pending')) { sessionStorage.removeItem('sp.siteDelete.pending'); this.deleteOpen.set(true); }
    const pending = sessionStorage.getItem('sp.siteReset.pending');
    if (pending) {
      sessionStorage.removeItem('sp.siteReset.pending');
      this.removeMembers = !!JSON.parse(pending).removeMembers;
      this.resetOpen.set(true);
    }
    this.lookups.load();
    try {
      const info = await this.api.get<any>('/api/system');
      this.info.set(info);
      this.unitForm = { name: info.unit.name, slug: info.unit.slug, unitType: info.unit.unitType, customDomain: info.unit.customDomain ?? '',
        city: info.unit.city ?? '', state: info.unit.state ?? '', unlisted: !!info.unit.unlisted };
      if (this.section() === 'unit') {
        await this.loadSignIn();
        await this.brand.load();
        const f = this.brand.branding().features;
        this.features = { messaging: f?.messaging !== false, equipment: f?.equipment !== false,
          messagingUserTypes: f?.messagingUserTypes ?? 31, healthUploads: f?.healthUploads !== false };
        this.memberIdLabel = this.brand.branding().customMemberIdLabel ?? '';
        this.loadLink();
        if (info.multiUnit) this.pendingDomain.set((await this.api.get<any>('/api/units/current/domain')).pendingDomain ?? null);
      }
      if (this.section() === 'email') {
        this.resetMailForm();
        await this.loadMailProvider();
        await this.loadNotify();
        this.welcome.set((await this.api.get<any[]>('/api/system/welcome')).map(welcomeForm));
      }
      if (this.section() === 'tools') this.tests.set(await this.api.get('/api/system/test-accounts'));
    } catch (e) { this.err.set(errorText(e)); }
  }

  messagingFor(t: number) { return (this.features.messagingUserTypes & t) !== 0; }
  toggleMessaging(t: number) { this.features.messagingUserTypes ^= t; }

  /** The unit's own name for a member's ID; blank = the default for its type. */
  memberIdLabel = '';
  /** The user menu's link to another site: the default for the unit's type, the unit's own, or none. */
  link = { mode: 'default' as 'default' | 'none' | 'custom', label: '', url: '' };
  /** The unit's other links in the user menu's Links section (being edited). */
  menuLinks: { label: string; url: string }[] = [];
  menuLinksIncomplete = () => this.menuLinks.some(l => !l.label.trim() || !l.url.trim());
  moveMenuLink(i: number, by: number) {
    const [l] = this.menuLinks.splice(i, 1);
    this.menuLinks.splice(i + by, 0, l);
  }
  saveMenuLinks() {
    this.run(async () => {
      await this.api.put('/api/branding/menu-links', { links: this.menuLinks.map(l => ({ label: l.label.trim(), url: l.url.trim() })) });
      await this.brand.load();
      this.loadLink();
      const n = this.brand.branding().menuLinks?.length ?? 0;
      return n ? `Saved ${n} link${n === 1 ? '' : 's'}.` : 'Removed the other links.';
    });
  }
  private loadLink() {
    const b = this.brand.branding();
    this.menuLinks = (b.menuLinks ?? []).map(l => ({ ...l }));
    this.link = { mode: b.externalLinkSetting ?? 'default', label: b.externalLinkSetting === 'custom' ? b.externalLink?.label ?? '' : '',
      url: b.externalLinkSetting === 'custom' ? b.externalLink?.url ?? '' : '' };
  }
  saveExternalLink() {
    this.run(async () => {
      await this.api.put('/api/branding/external-link', { mode: this.link.mode, label: this.link.label.trim() || null, url: this.link.url.trim() || null });
      await this.brand.load();
      this.loadLink();
      const x = this.brand.externalLink();
      return x ? `The user menu links to ${x.label}.` : 'The user menu has no outside link.';
    });
  }
  unitTypeName = () => this.info()?.unit ? `a ${unitTypeInfo(this.info().unit.unitType).name.toLowerCase()}` : 'this unit';
  typeInfo = unitTypeInfo;
  /** The types offered, plus the unit's own when it's no longer offered (it can keep it). */
  typeChoices = (current: number) => {
    const offered = offeredUnitTypes();
    return offered.some(t => t.id === current) ? offered : [unitTypeInfo(current), ...offered];
  };
  saveMemberIdLabel() {
    this.run(async () => {
      const r = await this.api.put<{ memberIdLabel: string }>('/api/branding/member-id-label', { label: this.memberIdLabel.trim() || null });
      await this.brand.load();
      this.memberIdLabel = this.brand.branding().customMemberIdLabel ?? '';
      return `Members' ID is now called "${r.memberIdLabel}".`;
    });
  }

  saveFeatures() {
    this.run(async () => {
      await this.api.put('/api/branding/features', this.features);
      await this.brand.load();
      return 'Features saved.';
    });
  }

  saveWelcome(w: Welcome, reset = false) {
    this.run(async () => {
      const saved = welcomeForm(await this.api.put('/api/system/welcome', { userType: w.userType, subject: w.subject, body: w.body, reset }));
      this.welcome.set(this.welcome().map(x => x.userType === saved.userType ? saved : x));
      return reset ? `${w.label} members get the default welcome email again.`
        : w.body?.trim() ? `${w.label} welcome email saved.` : `${w.label} members get no welcome email now.`;
    });
  }

  resetWelcome(w: Welcome) {
    if (confirm(`Replace the ${w.label} welcome email with the default?`)) this.saveWelcome(w, true);
  }

  testWelcome(w: { userType: number; subject: string; body: string }) {
    this.run(async () => {
      const r = await this.api.post<{ sentTo: string }>('/api/system/welcome/test', { userType: w.userType, subject: w.subject, body: w.body });
      return `Test sent to ${r.sentTo}.`;
    });
  }

  async loadSignIn() {
    const r = await this.api.get<any>('/api/system/sign-in');
    this.signIn.set(r); this.localLoginChoice = r.localLogin; this.autoApproveChoice = !!r.autoApprove;
  }

  saveRegistration() {
    this.run(async () => {
      await this.api.put('/api/system/registration', { autoApprove: this.autoApproveChoice });
      await this.loadSignIn();
      return this.autoApproveChoice ? 'New youth, Unit Adults and External Adults are now approved automatically when they register.'
        : 'New members now wait for a User Manager to approve them.';
    });
  }

  saveSignIn() {
    this.run(async () => {
      await this.api.put('/api/system/sign-in', { localLogin: this.localLoginChoice });
      await this.loadSignIn();
      return `Email + password sign-in is ${this.localLoginChoice ? 'on' : 'off'} for this unit.`;
    });
  }

  async loadNotify() {
    const r = await this.api.get<any>('/api/system/notifications');
    this.notifyInfo.set(r);
    // Not set yet: suggest this browser's time zone (saved with the next "Save notifications").
    this.notify.set({ ...r.settings, timeZone: r.settings.timeZone ?? Intl.DateTimeFormat().resolvedOptions().timeZone });
  }

  fmt(iso: string) { return new Date(iso).toLocaleString(undefined, { weekday: 'short', month: 'short', day: 'numeric', hour: 'numeric', minute: '2-digit' }); }

  saveNotify() {
    this.run(async () => {
      const n = this.notify();
      await this.api.put('/api/system/notifications', { ...n, reminderDays: Math.max(0, Math.floor(+n.reminderDays || 0)) });
      await this.loadNotify();
      return 'Email notifications saved.';
    });
  }

  sendRemindersNow() {
    if (!confirm('Send the reminder email to everyone with something waiting, now?')) return;
    this.run(async () => {
      const r = await this.api.post<{ sent: number }>('/api/system/notifications/send-reminders');
      await this.loadNotify();
      return r.sent ? `Sent ${r.sent} reminder email${r.sent === 1 ? '' : 's'}.` : 'Nothing is waiting, so no reminders were needed.';
    });
  }

  resetMailForm() {
    const site = this.info()?.siteName ?? 'ScoutPages';
    const now = new Date().toLocaleString();
    this.mailForm = {
      to: this.auth.me()?.email ?? '',
      subject: `Test email from ${site}`,
      body: `Hello,\n\nThis is a test email from ${site}, sent ${now} with the Email test tool on the Admin page.\n\n`
        + `If you're reading this, email from the site is working. No reply is needed.`,
    };
  }

  sendTestEmail() {
    this.run(async () => {
      const r = await this.api.post<{ sent: boolean; from: string; to: string; provider: string }>('/api/system/test-email', this.mailForm);
      return r.sent ? `Sent to ${r.to} from ${r.from}.`
        : `Not sent: email is turned off (EMAIL_PROVIDER=${r.provider || 'none'}), so it was only written to the server log.`;
    });
  }

  async run(f: () => Promise<string>) {
    this.busy.set(true); this.err.set(''); this.msg.set('');
    try { this.msg.set(await f()); } catch (e) { this.err.set(errorText(e)); }
    finally { this.busy.set(false); }
  }

  generate() {
    this.run(async () => {
      const r = await this.api.post('/api/system/test-accounts');
      this.tests.set(r); this.skipped.set(r.skipped);
      return `Created ${r.created} and updated ${r.updated} test account(s).`;
    });
  }

  sampleContent() {
    this.run(async () => {
      const r = await this.api.post<{ events: number; posts: number }>('/api/system/sample-content');
      return r.events || r.posts ? `Added ${r.events} event(s) and ${r.posts} post(s).` : 'The sample events and posts are already there.';
    });
  }

  removeSampleContent() {
    if (!confirm('Remove the sample events and posts? They are hidden along with any RSVPs to them.')) return;
    this.run(async () => {
      const r = await this.api.delete<{ events: number; posts: number }>('/api/system/sample-content');
      return `Removed ${r.events} sample event(s) and ${r.posts} sample post(s).`;
    });
  }

  sampleChannels() {
    this.run(async () => {
      const r = await this.api.post<{ channels: number; messages: number; skipped: string[] }>('/api/system/sample-channels');
      const parts = [r.channels ? `Added ${r.channels} channel(s) with ${r.messages} message(s).` : 'The sample channels are already there.'];
      if (r.skipped.length) parts.push(`Skipped (not enough adult leaders): ${r.skipped.join(', ')}.`);
      return parts.join(' ');
    });
  }

  removeSampleChannels() {
    if (!confirm('Remove the sample channels and their messages?')) return;
    this.run(async () => {
      const r = await this.api.delete<{ channels: number }>('/api/system/sample-channels');
      return `Removed ${r.channels} sample channel(s).`;
    });
  }

  removeSampleEquipment() {
    if (!confirm('Remove the sample equipment?')) return;
    this.run(async () => {
      const r = await this.api.delete<{ items: number }>('/api/system/sample-equipment');
      return `Removed ${r.items} sample equipment item(s).`;
    });
  }

  async copy(text: string, what: string) {
    try { await navigator.clipboard.writeText(text); this.msg.set(`${what} copied.`); }
    catch { this.err.set('Copying isn\'t available here; select the text and copy it instead.'); }
  }

  sampleEquipment() {
    this.run(async () => {
      const r = await this.api.post<{ items: number; attachedToCampout: number }>('/api/system/sample-equipment');
      const parts = [r.items ? `Added ${r.items} equipment item(s).` : 'The sample equipment is already there.'];
      if (r.attachedToCampout) parts.push(`${r.attachedToCampout} made available for the sample campout.`);
      return parts.join(' ');
    });
  }

  removeTests() {
    if (!confirm('Remove all test accounts? They are deactivated and hidden; anything they posted stays.')) return;
    this.run(async () => {
      const r = await this.api.delete<{ removed: number; units: number }>('/api/system/test-accounts');
      this.tests.set(await this.api.get('/api/system/test-accounts')); this.skipped.set([]);
      return `Removed ${r.removed} test account(s)` + (r.units ? ` and ${r.units} sample patrol(s)/den(s).` : '.');
    });
  }

  /** The unit's own email provider (Admin > Email), or the site's. */
  mailProvider = signal<any>(null);
  mailEditing = signal(false);
  providerNames: Record<string, string> = { smtp: 'SMTP server', sendgrid: 'SendGrid', mailgun: 'Mailgun' };
  securities = ['auto', 'starttls', 'ssl', 'none'];
  mailForm2: any = { backups: [] };
  async loadMailProvider() {
    this.mailProvider.set(await this.api.get('/api/system/email-provider'));
    if (sessionStorage.getItem('sp.mailProvider.pending')) { sessionStorage.removeItem('sp.mailProvider.pending'); this.editMailProvider(); }
  }
  backupList(b: { host: string; port: number }[]) { return b.map(x => `${x.host}:${x.port}`).join(', '); }
  editMailProvider() {
    const o = this.mailProvider()?.own;
    this.mailForm2 = {
      provider: o?.provider ?? 'smtp', fromAddress: o?.fromAddress ?? '', fromName: o?.fromName ?? '',
      smtpHost: o?.smtpHost ?? '', smtpPort: o?.smtpPort ?? 587, smtpSecurity: o?.smtpSecurity ?? 'auto', smtpUsername: o?.smtpUsername ?? '', smtpPassword: '',
      apiKey: '', apiDomain: o?.apiDomain ?? '', apiBaseUrl: o?.apiBaseUrl ?? '',
      backups: (o?.backups ?? []).map((b: any) => ({ ...b, password: '' })),
    };
    this.mailEditing.set(true);
  }
  addBackup() { this.mailForm2.backups.push({ host: '', port: 587, security: 'auto', username: '', password: '' }); }
  /** Confirming with a social account leaves the page: reopen the form when it comes back (passwords aren't kept). */
  rememberMailProvider() { sessionStorage.setItem('sp.mailProvider.pending', '1'); }
  saveMailProvider() {
    this.run(async () => {
      let r: any;
      try { r = await this.api.put('/api/system/email-provider', this.mailForm2, this.reauth.headers()); }
      catch (e) { if ((e as any)?.error?.reauthRequired) this.reauth.ticket.set(null); throw e; }
      this.mailProvider.set(r); this.mailEditing.set(false);
      this.info.set({ ...this.info(), emailFrom: r.from });
      return 'Email provider saved. Send a test email to check it.';
    });
  }
  clearMailProvider() {
    if (!confirm('Stop using this unit\'s own email provider? Its settings are deleted and its email goes through the site\'s email again.')) return;
    this.run(async () => {
      await this.api.delete('/api/system/email-provider');
      await this.loadMailProvider();
      this.info.set({ ...this.info(), emailFrom: this.mailProvider().from });
      return 'This unit uses the site\'s email again.';
    });
  }

  cancelReset() { this.resetOpen.set(false); this.removeMembers = false; this.reauth.notice.set(''); }
  /** Confirming with a social account leaves the page: reopen the reset form when it comes back. */
  rememberReset() { sessionStorage.setItem('sp.siteReset.pending', JSON.stringify({ removeMembers: this.removeMembers })); }

  reset() {
    this.run(async () => {
      let r: any;
      try { r = await this.api.post('/api/system/reset', { removeMembers: this.removeMembers }, this.reauth.headers()); }
      catch (e) { if ((e as any)?.error?.reauthRequired) this.reauth.ticket.set(null); throw e; }
      this.reauth.ticket.set(null);
      this.cancelReset();
      this.tests.set(await this.api.get('/api/system/test-accounts')); this.skipped.set([]);
      await this.auth.load();
      const c = r.counts;
      return `Site reset: removed ${c.events} event(s), ${c.posts} post(s), ${c.documents} document(s), ${c.equipment} equipment item(s), `
        + `${c.channels} channel(s)${c.members !== undefined ? `, ${c.members} member(s)` : ''}.`
        + (r.filesFailed ? ` ${r.filesFailed} stored file(s) couldn't be deleted (see the server log).` : '');
    });
  }

  cancelDelete() { this.deleteOpen.set(false); this.deleteConfirm = ''; this.reauth.notice.set(''); }
  /** Confirming with a social account leaves the page: reopen the delete form when it comes back. */
  rememberDelete() { sessionStorage.setItem('sp.siteDelete.pending', '1'); }
  /** Deletes this unit, then leaves for the list of units (the account is gone too). */
  deleteSite() {
    this.run(async () => {
      const leaveTo = this.units.allUnitsUrl();
      try { await this.api.post('/api/system/delete-site', { confirm: this.deleteConfirm }, this.reauth.headers()); }
      catch (e) { if ((e as any)?.error?.reauthRequired) this.reauth.ticket.set(null); throw e; }
      this.reauth.ticket.set(null);
      this.auth.logout(false);
      location.assign(leaveTo);
      return 'The site was deleted.';
    });
  }

  refreshTypes() {
    if (!confirm('Put back the unit type files, emblems and lists that come with ScoutPages? Changes made to them are replaced (each replaced file is backed up first).')) return;
    this.run(async () => {
      const r = await this.api.post<any>('/api/system/unit-types/refresh');
      await this.lookups.load();
      const changed = r.types + r.icons + r.lists;
      return changed === 0 ? 'The unit type files already match the ones that come with ScoutPages.'
        : `Refreshed ${r.types} unit type file(s), ${r.icons} image(s) and ${r.lists} list file(s).` + (r.backup ? ` The files replaced were saved in ${r.backup}.` : '');
    });
  }

  private units = inject(UnitService);
  /** The unit's name, address and type. A new address reopens the unit there. */
  async saveUnit(i: any) {
    this.err.set(''); this.msg.set('');
    if (this.unitForm.slug !== i.unit.slug && !confirm(`Change the unit's address to /${this.unitForm.slug}? Links to the old address stop working.`)) return;
    try {
      const u = await this.api.put<any>('/api/units/current', this.unitForm);
      if (this.units.multi && u.slug !== i.unit.slug && this.units.pathSlug) { this.units.goTo(u.slug, '/admin/unit'); return; }
      if (u.unitType !== i.unit.unitType || u.name !== i.unit.name) { location.reload(); return; }
      this.unitForm.customDomain = u.customDomain ?? '';
      this.info.set({ ...i, unit: { ...i.unit, customDomain: u.customDomain } });
      this.pendingDomain.set(u.pendingDomain ?? null);
      this.msg.set('Unit saved.' + (u.pendingDomain ? ` Add the TXT record below, then Verify, to start using ${u.pendingDomain.domain}.`
        : u.customDomain ? ` It also opens at ${u.customDomain} and www.${u.customDomain}.` : ''));
    } catch (e) { this.err.set(errorText(e)); }
  }

  /** Checks DNS for the pending domain's TXT record; found, the domain reaches the unit. */
  async verifyDomain(i: any) {
    this.err.set(''); this.msg.set('');
    try {
      const r = await this.api.post<any>('/api/units/current/verify-domain', {});
      this.pendingDomain.set(null);
      this.unitForm.customDomain = r.customDomain;
      this.info.set({ ...i, unit: { ...i.unit, customDomain: r.customDomain } });
      this.msg.set(`${r.customDomain} is verified. The unit opens at ${r.customDomain} and www.${r.customDomain}.`);
    } catch (e) { this.err.set(errorText(e)); }
  }

  async cancelPendingDomain() {
    this.err.set(''); this.msg.set('');
    try { await this.api.delete('/api/units/current/pending-domain'); this.pendingDomain.set(null); }
    catch (e) { this.err.set(errorText(e)); }
  }
}

/** A member type's welcome email on the form. isDefault: the unit hasn't written its own. */
interface Welcome { userType: number; label: string; subject: string; body: string; isDefault: boolean }
const welcomeForm = (w: any): Welcome => ({ ...w, subject: w.subject ?? '', body: w.body ?? '', isDefault: !!w.isDefault });
