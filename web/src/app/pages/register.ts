import { Component, computed, inject, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { Api, errorText } from '../core/api';
import { UnitService } from '../core/unit';
import { Auth } from '../core/auth';
import { LookupService } from '../core/lookups';
import { IconSelect, iconOptions } from '../shared/icon-select';
import { UserType, genderOptions, needsGender, userTypeLabels, userTypeOptions } from '../core/enums';
import { ProviderLogo } from '../shared/provider-logo';
import { TimeZoneSelect } from '../shared/time-zone-select';
import { BrandingService } from '../core/branding';

@Component({
  imports: [TimeZoneSelect, ProviderLogo, FormsModule, RouterLink, IconSelect],
  template: `
  <div class="card" style="max-width:620px;margin:1.5rem auto">
    <h1>{{ inviteInfo()?.claim ? 'Claim your account' : 'Create your account' }}</h1>
    @if (isFirst()) { <div class="ok">You're the first member, so you'll get every role (System Manager, User Manager, Event Manager, Content Writer, Health Officer, Quartermaster, Youth Protection Officer).</div> }
    @if (inviteInfo(); as i) {
      @if (i.claim) {
        <div class="ok">{{ i.invitedBy }} listed you as an emergency contact{{ i.contactFor?.length ? ' for ' + i.contactFor.join(' and ') : '' }}.
          Finish the form to claim the account made for you; opening the link confirmed <strong>{{ i.email }}</strong> is yours.
          {{ i.autoApprove ? 'Your account is ready to use as soon as you finish.' : 'A User Manager approves it before you see members-only pages.' }}</div>
      } @else {
        <div class="ok">{{ i.invitedBy }} invited you. {{ i.autoApprove ? 'Your account will be ready to use as soon as you sign up.' : 'After you sign up, a User Manager will approve your account.' }}
          Sign up with <strong>{{ i.email }}</strong>.</div>
      }
    }
    @if (!ticket() && providers().length && local()) {
      <!-- Social sign-up is always offered when a provider is set up, including for a new unit's first member. -->
      <div class="actions" style="margin-bottom:.4rem">
        @for (p of providers(); track p) { <a class="btn secondary" [href]="units.externalLoginUrl(p)"><app-provider-logo [provider]="p" /> Sign up with {{ p }}</a> }
      </div>
      <p class="muted small" style="margin-top:0">or create an account with a username and password:</p>
    }
    @if (ticketInfo(); as t) { <p class="muted">Signing up with {{ t.provider }}{{ t.email ? ' as ' + t.email : '' }}.</p> }
    @if (err()) { <div class="error">{{ err() }}</div> }
    @if (!ticket() && !local()) {
      <!-- This unit has email + password sign-in off: sign up with a social account (the form follows from there). -->
      <p>Sign up with your Google, Microsoft, Apple or Facebook account:</p>
      <div class="actions">
        @for (p of providers(); track p) { <a class="btn" [href]="units.externalLoginUrl(p)"><app-provider-logo [provider]="p" /> Sign up with {{ p }}</a> }
      </div>
    } @else {
    <form (ngSubmit)="submit()">
      @if (!ticket()) {
        <div class="row">
          <label>Username * <input name="un" [(ngModel)]="m.userName" (ngModelChange)="userNameChanged($event)" required minlength="3" maxlength="256"
            autocomplete="username" autocapitalize="none" spellcheck="false" placeholder="e.g. jane.doe or your email"></label>
          <label>Password * (10+ characters) <input name="pw" type="password" [(ngModel)]="m.password" required minlength="10" autocomplete="new-password"></label>
        </div>
        <p class="small muted" style="margin-top:0">You sign in with your username: letters, numbers, dots, dashes and underscores, or an email address
          (which then fills in your email below).</p>
      } @else {
        <label>Username (optional) <input name="un" [(ngModel)]="m.userName" (ngModelChange)="userNameChanged($event)" maxlength="256"
          autocapitalize="none" spellcheck="false" placeholder="Leave blank to make one from your email"></label>
      }
      <div class="row">
        <label>Display name * <input name="dn" [(ngModel)]="m.displayName" required></label>
        @if (inviteInfo()?.userType; as fixed) {
          <!-- The invitation was sent for this member type: it can't be changed here. -->
          <label>I am a…
            <input name="ut" [value]="typeLabels[fixed]" readonly title="Your invitation is for this member type">
            <span class="small muted">From your invitation. A User Manager can change it later.</span>
          </label>
        } @else {
          <label>I am a… * (can't be changed later)
            <select name="ut" [(ngModel)]="m.userType" required>
              <option [ngValue]="0" disabled>Choose</option>
              @for (o of types; track o.value) { <option [ngValue]="o.value">{{ o.label }}</option> }
            </select>
          </label>
        }
      </div>
      <div class="row">
        <label>Date of birth {{ dobRequired() ? '*' : '(optional)' }}
          <input name="dob" type="date" [(ngModel)]="m.dateOfBirth" [required]="dobRequired()" [max]="today"
            (focus)="startDob($any($event.target))" (mousedown)="startDob($any($event.target))">
          @if (dobPrefilled && m.dateOfBirth === dobPrefilled) { <span class="small muted">The calendar starts 12 years ago. Change it to the real date of birth.</span> }
        </label>
        <label>Gender {{ genderRequired() ? '*' : '(optional)' }}
          <select name="g" [(ngModel)]="m.gender" [required]="genderRequired()">
            <option value="">{{ genderRequired() ? 'Choose' : 'Prefer not to say' }}</option>
            @for (g of genders; track g) { <option [value]="g">{{ g }}</option> }
          </select>
        </label>
      </div>
      @if (m.userType === UT.Scout) {
        <div class="row">
          <label>Rank *
            <app-icon-select name="rank" [(ngModel)]="m.rankId" [options]="rankOptions()" [placeholder]="null" ariaLabel="Rank" />
          </label>
          <label>{{ lookups.groupWord() }}
            <app-icon-select name="unit" [(ngModel)]="m.unitId" [options]="unitOptions()" [ariaLabel]="lookups.groupWord()" />
          </label>
        </div>
      }
      @if (!ticketInfo()?.email) {
        <label>Email {{ emailRequired() ? '*' : '(optional for youth)' }}
          <input name="email" type="email" [(ngModel)]="m.email" [required]="emailRequired()" [readonly]="!!inviteInfo()" autocomplete="email"></label>
        <p class="small muted" style="margin-top:0">For the unit's email. We'll send a link to confirm it; you get no email notifications until you open it.</p>
      }
      <div class="row">
        <label>Phone (optional) <input name="ph" [(ngModel)]="m.phone"></label>
        <label>Time zone <app-time-zone-select name="tz" [(value)]="m.timeZone" /></label>
      </div>
      @if (m.userType === UT.Scout) { <p class="small muted" style="margin-top:0">A youth member's email and phone are only used for system notifications; other members don't have access to them. All communication with youth happens through two-deep leadership chats.</p> }
      <p class="small muted" style="margin-top:0">Gender and a youth member's phone are only used for youth safety protocols, and only the Youth Protection Officer (and User Managers, who keep member records) can see them, to ensure proper leadership coverage and youth grouping during events.</p>
      <label>Address (optional) <textarea name="addr" [(ngModel)]="m.address" style="min-height:60px"></textarea></label>
      <label>{{ brand.memberIdLabel() }} (optional) <input name="said" [(ngModel)]="m.scoutAccountId" maxlength="50" placeholder="If you have one"></label>
      <label>Allergies (optional) <textarea name="allergies" [(ngModel)]="m.allergies" maxlength="1000" style="min-height:60px" placeholder="Food, medication, insect stings… and the reaction"></textarea></label>
      <label>Photo (optional) <input type="file" accept=".jpg,.jpeg,.png,.gif,.webp" (change)="photo = $any($event.target).files[0]"></label>
      <button type="submit" [disabled]="busy()">Create account</button>
      <a routerLink="/login" style="margin-left:1rem">Back to sign in</a>
    </form>
    }
  </div>`,
})
export class RegisterPage {
  brand = inject(BrandingService);
  units = inject(UnitService);
  private api = inject(Api);
  private auth = inject(Auth);
  private router = inject(Router);
  lookups = inject(LookupService);
  rankOptions = computed(() => iconOptions(this.lookups.data().ranks));
  unitOptions = computed(() => iconOptions(this.lookups.data().units));
  ticket = input<string>();
  /** Invitation token from the emailed link; kept for the round trip through a social sign-in. */
  invite = input<string>();
  inviteToken = '';
  /**
   * A new unit's claim, from the link its creator was sent to after creating it: only that registration becomes the
   * unit's first account (every role). Kept for the round trip through a social sign-in.
   */
  claim = input<string>();
  claimToken = '';
  inviteInfo = signal<{ email: string; displayName?: string; autoApprove: boolean; invitedBy: string;
    /** An emergency contact's invitation: finishing the form claims the account made for them. */
    claim?: boolean; phone?: string; userName?: string; contactFor?: string[];
    /** The member type the invitation is for: fixed, the form can't change it. */
    userType?: number | null } | null>(null);
  typeLabels = userTypeLabels;
  providers = signal<string[]>([]);
  /** Email + password sign-up allowed in this unit (off: social sign-up only). */
  local = signal(true);
  ticketInfo = signal<{ provider: string; email?: string; name?: string } | null>(null);
  isFirst = signal(false);
  err = signal('');
  busy = signal(false);
  types = userTypeOptions;
  genders = genderOptions;
  UT = UserType;
  photo?: File;
  m: any = {
    email: '', userName: '', password: '', displayName: '', userType: 0, dateOfBirth: '', gender: '', rankId: null, unitId: null,
    phone: '', address: '', allergies: '', scoutAccountId: '', timeZone: Intl.DateTimeFormat().resolvedOptions().timeZone
  };
  /** yyyy-mm-dd, local time. */
  private static iso = (d: Date) => `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
  today = RegisterPage.iso(new Date());
  /** The date we filled in, while it hasn't been changed. */
  dobPrefilled = '';
  /**
   * Browsers open an empty date picker on today's date. When the field is empty, start it 12 years back
   * (a typical scout's age) so the calendar opens near the right year. The value is set on the element as well,
   * so the picker sees it before it opens.
   */
  startDob(el: HTMLInputElement) {
    if (this.m.dateOfBirth) return;
    const d = new Date();
    d.setFullYear(d.getFullYear() - 12);
    this.m.dateOfBirth = el.value = RegisterPage.iso(d);
    this.dobPrefilled = this.m.dateOfBirth;
  }
  /** The email we filled in from the username, while it hasn't been changed by hand. */
  private emailFromUserName = '';
  /** A valid email typed as the username becomes the email too (unless one was typed, or comes with the invitation or sign-in). */
  userNameChanged(value: string) {
    const v = (value ?? '').trim();
    if (this.inviteInfo() || this.ticketInfo()?.email) return;
    if (this.m.email && this.m.email !== this.emailFromUserName) return;
    const isEmail = /^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(v);
    this.m.email = this.emailFromUserName = isEmail ? v : '';
  }
  /** Youth members may sign up without an email (a guardian gets the unit's email for them). */
  emailRequired = () => this.m.userType !== UserType.Scout;
  dobRequired = () => this.m.userType === UserType.Scout || this.m.userType === UserType.RegisteredLeader;
  genderRequired = () => needsGender(this.m.userType);

  async ngOnInit() {
    this.lookups.load();
    this.api.get('/api/auth/providers').then(p => {
      this.isFirst.set(p.isFirstUser); this.providers.set(p.external); this.local.set(p.local);
      // A new unit's first account sets the unit up (every role), so it's almost always a leader's.
      if (p.isFirstUser && !this.m.userType) this.m.userType = UserType.RegisteredLeader;
    });
    this.claimToken = this.claim() ?? sessionStorage.getItem('sp.claim') ?? '';
    if (this.claimToken) sessionStorage.setItem('sp.claim', this.claimToken);
    this.inviteToken = this.invite() ?? sessionStorage.getItem('sp.invite') ?? '';
    if (this.inviteToken) {
      sessionStorage.setItem('sp.invite', this.inviteToken);
      try {
        const i = await this.api.get('/api/invitations/lookup', { token: this.inviteToken });
        this.inviteInfo.set(i);
        if (i.userType) this.m.userType = i.userType;
        if (!this.m.email) this.m.email = i.email;
        if (!this.m.displayName && i.displayName) this.m.displayName = i.displayName;
        if (i.claim) { if (!this.m.phone && i.phone) this.m.phone = i.phone; if (!this.m.userName && i.userName) this.m.userName = i.userName; }
      } catch (e) { this.err.set(errorText(e)); sessionStorage.removeItem('sp.invite'); this.inviteToken = ''; }
    }
    if (this.ticket()) {
      try {
        const t = await this.api.get('/api/auth/ticket', { ticket: this.ticket() });
        this.ticketInfo.set(t);
        this.m.displayName = t.name ?? ''; this.m.email = t.email ?? '';
      } catch (e) { this.err.set(errorText(e)); }
    }
  }

  async submit() {
    this.busy.set(true); this.err.set('');
    try {
      const body = { ...this.m, ticket: this.ticket(), invite: this.inviteToken || null, claim: this.claimToken || null, dateOfBirth: this.m.dateOfBirth || null,
        email: this.m.email?.trim() || null, userName: this.m.userName?.trim() || null };
      const r = await this.api.post('/api/auth/register', body);
      sessionStorage.removeItem('sp.invite');
      sessionStorage.removeItem('sp.claim');
      this.auth.setToken(r.token);
      const me = await this.auth.load();
      if (this.photo && me) await this.api.upload(`/api/users/${me.id}/photo`, this.photo).catch(() => {});
      this.router.navigateByUrl('/');
    } catch (e) { this.err.set(errorText(e)); }
    finally { this.busy.set(false); }
  }
}
