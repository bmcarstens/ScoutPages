import { Component, inject, input, signal } from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { Api, errorText } from '../core/api';
import { UnitService } from '../core/unit';
import { Auth } from '../core/auth';
import { ProviderLogo } from '../shared/provider-logo';
import { DELETED_KEY } from '../shared/delete-account';

@Component({
  imports: [ProviderLogo, FormsModule, RouterLink, NgTemplateOutlet],
  template: `
  <div class="card" style="max-width:420px;margin:2rem auto">
    <h1>Sign in</h1>
    @if (deleted) { <div class="ok">Your account has been deleted and you've been signed out.</div> }
    @if (errorMsg()) { <div class="error">{{ errorMsg() }}</div> }
    <!-- Two-step verification (email-and-password sign-in): the code from the authenticator app or email, or a recovery code. -->
    @if (mfa(); as m) {
      <h2 style="margin-top:0">Two-step verification</h2>
      @if (useRecovery) { <p class="small">Enter one of your recovery codes. Each one works once.</p> }
      @else if (m.method === 'email') { <p class="small">We emailed a 6-digit code to <strong>{{ m.sentTo }}</strong>. It works for about 10 minutes.</p> }
      @else { <p class="small">Enter the 6-digit code from your authenticator app.</p> }
      @if (mfaNotice()) { <div class="ok small">{{ mfaNotice() }}</div> }
      <form (ngSubmit)="verifyMfa()">
        <label>{{ useRecovery ? 'Recovery code' : 'Code' }}
          <input name="mfacode" [(ngModel)]="mfaCode" required autocomplete="one-time-code" [attr.inputmode]="useRecovery ? 'text' : 'numeric'"></label>
        <button type="submit" [disabled]="busy() || !mfaCode.trim()">Verify and sign in</button>
      </form>
      <p class="small">
        @if (m.method === 'email' && !useRecovery) { <a href="" (click)="$event.preventDefault(); resendMfa()">Email me a new code</a> · }
        <a href="" (click)="$event.preventDefault(); useRecovery = !useRecovery; mfaCode = ''">{{ useRecovery ? 'Use a code instead' : 'Use a recovery code' }}</a> ·
        <a href="" (click)="$event.preventDefault(); mfa.set(null); errorMsg.set('')">Start over</a>
      </p>
    } @else {
    <!-- A social sign-in whose email already has an account here: confirm with its password to link the provider. -->
    @if (linking(); as l) {
      <div class="card" style="background:var(--bg);margin-bottom:1rem">
        <strong>You already have an account</strong>
        @if (l.accountHasPassword) {
          <p class="small">An account for <strong>{{ l.email }}</strong> already exists here. Enter its password to link {{ l.provider }} to it. After that
            you can sign in with either.</p>
          <form (ngSubmit)="linkExisting()">
            <label>Email <input name="lemail" [value]="l.email" readonly autocomplete="username"></label>
            <label>Password <input name="lpassword" type="password" [(ngModel)]="linkPassword" required autocomplete="current-password"></label>
            <button type="submit" [disabled]="busy() || !linkPassword">Link {{ l.provider }} and sign in</button>
          </form>
        } @else {
          <p class="small">An account for <strong>{{ l.email }}</strong> already exists here, without a password. Sign in the way you did before, then
            link {{ l.provider }} on your profile under <strong>Sign-in methods</strong>.</p>
        }
        <p class="small" style="margin-bottom:0"><a href="" (click)="$event.preventDefault(); linking.set(null)">Not you? Sign in another way</a></p>
      </div>
    }
    @for (p of providers().external; track p) {
      <a class="btn secondary" style="width:100%;justify-content:center;margin-bottom:.5rem" [href]="units.externalLoginUrl(p)"><app-provider-logo [provider]="p" /> Continue with {{ p }}</a>
    }
    @if (providers().local) {
      <ng-template #localForm>
        <form (ngSubmit)="login()">
          <label>Username or email <input name="username" [(ngModel)]="email" required autocomplete="username" autocapitalize="none" spellcheck="false"></label>
          <label>Password <input name="password" type="password" [(ngModel)]="password" required autocomplete="current-password"></label>
          <button type="submit" [disabled]="busy()">Sign in</button>
        </form>
        <p class="small" style="margin-bottom:0"><a routerLink="/forgot-password">Forgot password?</a></p>
      </ng-template>
      <!-- With Google, Microsoft, Apple or Facebook available, email and password is folded away (most members use those). -->
      @if (providers().external.length) {
        <details class="local-login" style="margin-top:.75rem">
          <summary class="small">Sign in with a username and password</summary>
          <div style="margin-top:.5rem"><ng-container *ngTemplateOutlet="localForm" /></div>
        </details>
      } @else {
        <ng-container *ngTemplateOutlet="localForm" />
      }
      <p class="small">New here? <a routerLink="/register">Create an account</a></p>
    }
    @if (unreachable()) {
      <div class="error">Can't reach the server. Make sure the API is running, then <a href="" (click)="$event.preventDefault(); loadProviders()">try again</a>.</div>
    } @else if (loaded() && !providers().local && !providers().external.length) {
      <p class="muted">No sign-in methods are configured. Set AUTH_* environment variables.</p>
    }
    }
  </div>`,
})
export class LoginPage {
  units = inject(UnitService);
  private api = inject(Api);
  private auth = inject(Auth);
  private router = inject(Router);
  error = input<string>();
  returnUrl = input<string>();
  /** A social sign-in (ticket) whose email already has an account: link it with the account's password. */
  link = input<string>();
  linking = signal<{ provider: string; email: string; accountHasPassword: boolean } | null>(null);
  linkPassword = '';
  /** The code step after a right password (two-step verification is on), or from the password reset page (?mfa=…). */
  mfa = signal<{ token: string; method: string; sentTo: string } | null>(null);
  mfaToken = input<string>(undefined, { alias: 'mfa' });
  mfaMethod = input<string>(undefined, { alias: 'method' });
  mfaSentTo = input<string>(undefined, { alias: 'sentTo' });
  mfaCode = ''; useRecovery = false;
  mfaNotice = signal('');
  providers = signal<{ local: boolean; external: string[] }>({ local: false, external: [] });
  errorMsg = signal('');
  busy = signal(false);
  loaded = signal(false); unreachable = signal(false);
  email = ''; password = '';

  /** Just deleted their account (see DeleteAccount). */
  deleted = !!sessionStorage.getItem(DELETED_KEY);

  async ngOnInit() {
    sessionStorage.removeItem(DELETED_KEY);
    const e = this.error();
    if (e) this.errorMsg.set(e === 'inactive' ? 'Your account is inactive. Contact a User Manager.' : 'Social sign-in failed. Please try again.');
    await this.loadProviders();
    if (this.mfaToken()) this.mfa.set({ token: this.mfaToken()!, method: this.mfaMethod() ?? 'authenticator', sentTo: this.mfaSentTo() ?? '' });
    const ticket = this.link();
    if (ticket) {
      try {
        const t = await this.api.get<any>(`/api/auth/ticket?ticket=${encodeURIComponent(ticket)}`);
        if (t.accountExists) this.linking.set({ provider: t.provider, email: t.email, accountHasPassword: t.accountHasPassword });
      } catch (e) { this.errorMsg.set(errorText(e)); }
    }
  }

  /** Confirms the existing account with its password, links the social login and signs in. */
  async linkExisting() {
    this.busy.set(true); this.errorMsg.set('');
    try {
      const r = await this.api.post('/api/auth/link-existing', { ticket: this.link(), password: this.linkPassword });
      await this.signedIn(r, '/profile?linked=' + encodeURIComponent(this.linking()!.provider));
    } catch (e) { this.errorMsg.set(errorText(e)); }
    finally { this.busy.set(false); }
  }

  /** A sign-in answer: the token (signed in), or the code step when two-step verification is on. */
  private async signedIn(r: any, next: string) {
    if (r.mfaRequired) {
      this.afterMfa = next;
      this.mfaCode = ''; this.useRecovery = false; this.mfaNotice.set('');
      this.mfa.set({ token: r.mfaToken, method: r.method, sentTo: r.sentTo });
      return;
    }
    this.auth.setToken(r.token);
    await this.auth.load();
    this.router.navigateByUrl(next);
  }
  private afterMfa = '/';

  async verifyMfa() {
    this.busy.set(true); this.errorMsg.set('');
    try {
      const r = await this.api.post('/api/auth/login/mfa', { mfaToken: this.mfa()!.token, code: this.mfaCode, recovery: this.useRecovery });
      this.mfa.set(null);
      await this.signedIn(r, this.afterMfa === '/' ? this.returnUrl() || '/' : this.afterMfa);
    } catch (e: any) {
      this.errorMsg.set(errorText(e));
      if (e?.error?.expired) this.mfa.set(null);
    }
    finally { this.busy.set(false); }
  }

  async resendMfa() {
    this.errorMsg.set(''); this.mfaNotice.set('');
    try { const r = await this.api.post<{ sentTo: string }>('/api/auth/login/mfa/email', { mfaToken: this.mfa()!.token }); this.mfaNotice.set(`A new code is on its way to ${r.sentTo}.`); }
    catch (e) { this.errorMsg.set(errorText(e)); }
  }

  /** A failed request means the API is down or unreachable, which is different from having no sign-in methods. */
  async loadProviders() {
    this.unreachable.set(false);
    try { this.providers.set(await this.api.get('/api/auth/providers')); this.loaded.set(true); }
    catch { this.unreachable.set(true); }
  }

  async login() {
    this.busy.set(true); this.errorMsg.set('');
    try {
      const r = await this.api.post('/api/auth/login', { userName: this.email.trim(), password: this.password });
      await this.signedIn(r, this.returnUrl() || '/');
    } catch (e) { this.errorMsg.set(errorText(e)); }
    finally { this.busy.set(false); }
  }
}

/** Social login lands here with a one-time code, which is exchanged for a session token. */
@Component({ template: `<p class="muted">Signing you in…</p>@if (err()) { <div class="error">{{ err() }}</div> }` })
export class AuthCallbackPage {
  private api = inject(Api);
  private auth = inject(Auth);
  private router = inject(Router);
  code = input<string>();
  err = signal('');
  async ngOnInit() {
    try {
      const r = await this.api.post('/api/auth/exchange', { code: this.code() });
      this.auth.setToken(r.token);
      await this.auth.load();
      this.router.navigateByUrl('/');
    } catch (e) { this.err.set('Sign-in link expired. Please sign in again.'); }
  }
}
