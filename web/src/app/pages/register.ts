import { Component, computed, inject, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { Api, errorText } from '../core/api';
import { UnitService } from '../core/unit';
import { Auth } from '../core/auth';
import { LookupService } from '../core/lookups';
import { IconSelect, iconOptions } from '../shared/icon-select';
import { UserType, genderOptions, needsGender, userTypeOptions } from '../core/enums';
import { ProviderLogo } from '../shared/provider-logo';

@Component({
  imports: [ProviderLogo, FormsModule, RouterLink, IconSelect],
  template: `
  <div class="card" style="max-width:620px;margin:1.5rem auto">
    <h1>Create your account</h1>
    @if (isFirst()) { <div class="ok">You're the first member, so you'll get every role (System Manager, User Manager, Event Manager, Content Writer, Health Officer, Quartermaster, Youth Protection Officer).</div> }
    @if (inviteInfo(); as i) {
      <div class="ok">{{ i.invitedBy }} invited you. {{ i.autoApprove ? 'Your account will be ready to use as soon as you sign up.' : 'After you sign up, a User Manager will approve your account.' }}
        Sign up with <strong>{{ i.email }}</strong>.</div>
    }
    @if (!ticket() && providers().length && local()) {
      <!-- Social sign-up is always offered when a provider is set up, including for a new unit's first member. -->
      <div class="actions" style="margin-bottom:.4rem">
        @for (p of providers(); track p) { <a class="btn secondary" [href]="units.externalLoginUrl(p)"><app-provider-logo [provider]="p" /> Sign up with {{ p }}</a> }
      </div>
      <p class="muted small" style="margin-top:0">or create an account with an email address and password:</p>
    }
    @if (ticketInfo(); as t) { <p class="muted">Signing up with {{ t.provider }}{{ t.email ? ' as ' + t.email : '' }}.</p> }
    @if (err()) { <div class="error">{{ err() }}</div> }
    @if (!ticket() && !local()) {
      <!-- This unit has email + password sign-in off: sign up with a social account (the form follows from there). -->
      <p>Sign up with your Google, Microsoft or Facebook account:</p>
      <div class="actions">
        @for (p of providers(); track p) { <a class="btn" [href]="units.externalLoginUrl(p)"><app-provider-logo [provider]="p" /> Sign up with {{ p }}</a> }
      </div>
    } @else {
    <form (ngSubmit)="submit()">
      @if (!ticket()) {
        <div class="row">
          <label>Email * <input name="email" type="email" [(ngModel)]="m.email" required></label>
          <label>Password * (10+ characters) <input name="pw" type="password" [(ngModel)]="m.password" required minlength="10"></label>
        </div>
      } @else if (!ticketInfo()?.email) {
        <label>Email * <input name="email" type="email" [(ngModel)]="m.email" required></label>
      }
      <div class="row">
        <label>Display name * <input name="dn" [(ngModel)]="m.displayName" required></label>
        <label>I am a… * (can't be changed later)
          <select name="ut" [(ngModel)]="m.userType" required>
            <option [ngValue]="0" disabled>Choose</option>
            @for (o of types; track o.value) { <option [ngValue]="o.value">{{ o.label }}</option> }
          </select>
        </label>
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
      <div class="row">
        <label>Phone (optional) <input name="ph" [(ngModel)]="m.phone"></label>
        <label>Time zone <input name="tz" [(ngModel)]="m.timeZone"></label>
      </div>
      <label>Address (optional) <textarea name="addr" [(ngModel)]="m.address" style="min-height:60px"></textarea></label>
      <label>Scout Account ID (optional) <input name="said" [(ngModel)]="m.scoutAccountId" maxlength="50" placeholder="From my.scouting.org, if you have one"></label>
      <label>Allergies (optional) <textarea name="allergies" [(ngModel)]="m.allergies" maxlength="1000" style="min-height:60px" placeholder="Food, medication, insect stings… and the reaction"></textarea></label>
      <label>Photo (optional) <input type="file" accept=".jpg,.jpeg,.png,.gif,.webp" (change)="photo = $any($event.target).files[0]"></label>
      <button type="submit" [disabled]="busy()">Create account</button>
      <a routerLink="/login" style="margin-left:1rem">Back to sign in</a>
    </form>
    }
  </div>`,
})
export class RegisterPage {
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
  inviteInfo = signal<{ email: string; displayName?: string; autoApprove: boolean; invitedBy: string } | null>(null);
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
    email: '', password: '', displayName: '', userType: 0, dateOfBirth: '', gender: '', rankId: null, unitId: null,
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
  dobRequired = () => this.m.userType === UserType.Scout || this.m.userType === UserType.RegisteredLeader;
  genderRequired = () => needsGender(this.m.userType);

  async ngOnInit() {
    this.lookups.load();
    this.api.get('/api/auth/providers').then(p => { this.isFirst.set(p.isFirstUser); this.providers.set(p.external); this.local.set(p.local); });
    this.inviteToken = this.invite() ?? sessionStorage.getItem('sp.invite') ?? '';
    if (this.inviteToken) {
      sessionStorage.setItem('sp.invite', this.inviteToken);
      try {
        const i = await this.api.get('/api/invitations/lookup', { token: this.inviteToken });
        this.inviteInfo.set(i);
        if (!this.m.email) this.m.email = i.email;
        if (!this.m.displayName && i.displayName) this.m.displayName = i.displayName;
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
      const body = { ...this.m, ticket: this.ticket(), invite: this.inviteToken || null, dateOfBirth: this.m.dateOfBirth || null };
      const r = await this.api.post('/api/auth/register', body);
      sessionStorage.removeItem('sp.invite');
      this.auth.setToken(r.token);
      const me = await this.auth.load();
      if (this.photo && me) await this.api.upload(`/api/users/${me.id}/photo`, this.photo).catch(() => {});
      this.router.navigateByUrl('/');
    } catch (e) { this.err.set(errorText(e)); }
    finally { this.busy.set(false); }
  }
}
