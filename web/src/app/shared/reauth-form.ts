import { Component, inject, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { Api, errorText } from '../core/api';
import { ReauthTicket } from './reauth-ticket';
import { ProviderLogo } from './provider-logo';

/**
 * Confirming who you are by signing in again: your password (and two-step code when it's on), or your linked Google,
 * Microsoft, Apple or Facebook account. A success is a short-lived ticket (kept by ReauthTicket, sent as the X-Reauth header)
 * for health form downloads and deleting your account. A social confirmation leaves the page: `leaving` fires first, so
 * the host can remember what it was doing; the app finishes the confirmation when it comes back.
 */
@Component({
  selector: 'app-reauth-form',
  imports: [ProviderLogo, FormsModule],
  template: `
  @if (err()) { <div class="error small">{{ err() }}</div> }
  @if (options(); as o) {
    @if (o.emulating) {
      <p class="warn small">{{ emulatingText() }}</p>
    } @else {
      @if (o.password) {
        @if (!mfa()) {
          <label>Your password <input type="password" [(ngModel)]="password" autocomplete="current-password" (keydown.enter)="confirm()"></label>
        } @else {
          <p class="small">{{ mfa() === 'email' ? 'Enter the code we emailed to ' + sentTo() + '.' : 'Enter the code from your authenticator app.' }}</p>
          <label>{{ recovery ? 'Recovery code' : 'Code' }} <input [(ngModel)]="code" autocomplete="one-time-code" (keydown.enter)="confirm()"></label>
          <div class="actions small">
            <a href="" (click)="$event.preventDefault(); recovery = !recovery">{{ recovery ? 'Use a code instead' : 'Use a recovery code' }}</a>
            @if (mfa() === 'email') { <a href="" (click)="$event.preventDefault(); resend()">Send a new code</a> }
          </div>
        }
        <div class="actions" style="margin-top:.6rem">
          <button (click)="confirm()" [disabled]="busy() || (!mfa() ? !password : !code.trim())">Confirm</button>
        </div>
      }
      @if (o.providers.length) {
        <p class="small muted" style="margin:.8rem 0 .3rem">{{ o.password ? 'Or confirm with the account you sign in with:' : 'Sign in again with the account you use here:' }}</p>
        <div class="actions">
          @for (p of o.providers; track p) { <button class="secondary" (click)="social(p)" [disabled]="busy()"><app-provider-logo [provider]="p" /> Confirm with {{ p }}</button> }
        </div>
      }
      @if (!o.password && !o.providers.length) {
        <p class="warn small">Your account has no password or linked sign-in to confirm with. Set one up on your profile (Security tab).</p>
      }
    }
  } @else { <p class="muted small">Loading…</p> }`,
})
export class ReauthForm {
  private api = inject(Api);
  private router = inject(Router);
  private ticket = inject(ReauthTicket);
  /** Shown instead of the form while emulating someone (confirmations are never given then). */
  emulatingText = input("This can't be done while emulating someone.");
  /** About to leave for a social confirmation: remember what you were doing. */
  leaving = output<void>();
  /** Confirmed: the ticket is set on ReauthTicket. */
  confirmed = output<void>();

  options = signal<{ password: boolean; mfaMethod: string | null; providers: string[]; emulating: boolean } | null>(null);
  err = signal(''); busy = signal(false);
  mfa = signal<string | null>(null); sentTo = signal('');
  password = ''; code = ''; recovery = false;

  ngOnInit() { this.load(); }

  /** Starts over (after a confirmation expired, say), with an optional message. */
  async load(message = '') {
    this.err.set(message); this.mfa.set(null); this.password = ''; this.code = ''; this.recovery = false;
    this.options.set(null);
    try { this.options.set(await this.api.get('/api/auth/reauth/options')); } catch (e) { this.err.set(errorText(e)); }
  }

  async confirm() {
    this.err.set(''); this.busy.set(true);
    try {
      const r = await this.api.post('/api/auth/reauth', { password: this.password, code: this.mfa() ? this.code.trim() : null, recovery: this.recovery });
      if (r.mfaRequired) { this.mfa.set(r.method); this.sentTo.set(r.sentTo ?? ''); this.code = ''; }
      else { this.ticket.set(r); this.password = ''; this.code = ''; this.confirmed.emit(); }
    } catch (e) { this.err.set(errorText(e)); }
    finally { this.busy.set(false); }
  }

  async resend() {
    this.err.set('');
    try { const r = await this.api.post('/api/auth/reauth/email-code'); this.sentTo.set(r.sentTo ?? this.sentTo()); }
    catch (e) { this.err.set(errorText(e)); }
  }

  async social(provider: string) {
    this.err.set(''); this.busy.set(true);
    try {
      const { url } = await this.api.post<{ url: string }>('/api/auth/reauth/social', { provider, returnPath: this.router.url });
      this.leaving.emit();
      location.assign(url);
    } catch (e) { this.err.set(errorText(e)); this.busy.set(false); }
  }
}
