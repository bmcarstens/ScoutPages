import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Api, errorText } from '../core/api';
import { Auth } from '../core/auth';
import { ReauthForm } from './reauth-form';
import { ReauthTicket } from './reauth-ticket';

const PENDING_KEY = 'sp.addPassword.pending';

/**
 * The profile's Security tab, for an account that signs in only with Google, Microsoft, Apple or Facebook: add a password,
 * so it can also sign in with its email. You confirm it's you first (signing in again with the linked account), then
 * choose the password. Shown only when email + password sign-in is on for the unit.
 */
@Component({
  selector: 'app-add-password',
  imports: [FormsModule, ReauthForm],
  template: `
  @if (!auth.me()?.hasPassword || done()) {
  <div class="card">
    <h2 style="margin-top:0">Add a password</h2>
    <p class="small muted">You sign in with {{ providers() }}. Add a password to also sign in with your email address
      (<strong>{{ auth.me()?.email }}</strong>) and a password.</p>
    @if (done()) { <div class="ok small">{{ done() }}</div> }
    @if (done()) {} @else if (!open()) {
      <button (click)="start()" [disabled]="!!auth.me()?.emulatedBy || !auth.me()?.email">Add a password…</button>
      @if (!auth.me()?.email) { <p class="small muted">Your account needs an email address first.</p> }
    } @else {
      @if (ticket.notice()) { <div class="warn small">{{ ticket.notice() }}</div> }
      @if (err()) { <div class="error small">{{ err() }}</div> }
      @if (!ticket.confirmed()) {
        <p style="margin-bottom:.3rem"><strong>Confirm it's you</strong> by signing in again.</p>
        <app-reauth-form emulatingText="A password can't be added while emulating someone." (leaving)="remember()" />
      } @else {
        <p class="small ok" style="margin:.2rem 0 .5rem">✔ Identity confirmed. Now choose your password.</p>
        <label>New password (10+ characters) <input type="password" [(ngModel)]="password" autocomplete="new-password" minlength="10"></label>
        <label>Type it again <input type="password" [(ngModel)]="again" autocomplete="new-password" (keydown.enter)="save()"></label>
        @if (again && password !== again) { <div class="small error">The passwords don't match.</div> }
        <div class="actions" style="margin-top:.5rem">
          <button (click)="save()" [disabled]="busy() || password.length < 10 || password !== again">{{ busy() ? 'Saving…' : 'Set password' }}</button>
        </div>
      }
      <div class="actions" style="margin-top:.5rem"><button class="secondary" (click)="cancel()" [disabled]="busy()">Cancel</button></div>
    }
  </div>
  }`,
})
export class AddPassword {
  private api = inject(Api);
  auth = inject(Auth);
  ticket = inject(ReauthTicket);
  open = signal(false);
  err = signal(''); done = signal(''); busy = signal(false);
  password = ''; again = '';

  providers = () => (this.auth.me()?.logins ?? []).join(' or ') || 'a linked account';

  constructor() {
    // Back from confirming with Google, Microsoft, Apple or Facebook: carry on (the app finishes the confirmation).
    if (sessionStorage.getItem(PENDING_KEY)) { sessionStorage.removeItem(PENDING_KEY); this.open.set(true); }
  }

  start() { this.err.set(''); this.done.set(''); this.ticket.notice.set(''); this.open.set(true); }
  cancel() { this.open.set(false); this.password = ''; this.again = ''; this.err.set(''); }
  /** The social confirmation leaves the page: reopen this when it comes back. */
  remember() { sessionStorage.setItem(PENDING_KEY, '1'); }

  async save() {
    if (this.password.length < 10 || this.password !== this.again) return;
    this.err.set(''); this.busy.set(true);
    try {
      await this.api.post('/api/auth/password', { password: this.password }, this.ticket.headers());
      this.ticket.ticket.set(null);
      this.cancel();
      this.done.set('Password added. You can now sign in with your email and this password.');
      await this.auth.load();
    } catch (e) {
      this.err.set(errorText(e));
      if ((e as any)?.error?.reauthRequired) this.ticket.ticket.set(null);
    } finally { this.busy.set(false); }
  }
}
