import { Component, inject, input, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Api, errorText } from '../core/api';
import { Auth } from '../core/auth';

/**
 * The link from the confirmation email (/confirm-email?user=…&token=…): confirms the member's address, which turns
 * their email notifications on. Works signed in or not.
 */
@Component({
  imports: [RouterLink],
  template: `
  <div class="card" style="max-width:480px;margin:2rem auto">
    <h1>Confirm your email</h1>
    @if (busy()) { <p class="muted">Confirming…</p> }
    @if (done(); as email) {
      <div class="ok">{{ email }} is confirmed. You'll now get the unit's email notifications there.</div>
      <p><a [routerLink]="auth.me() ? '/' : '/login'">{{ auth.me() ? 'Go to the home page' : 'Sign in' }}</a></p>
    }
    @if (err()) {
      <div class="error">{{ err() }}</div>
      <p class="small"><a [routerLink]="auth.me() ? '/profile' : '/login'">{{ auth.me() ? 'Open your profile' : 'Sign in' }}</a> to send a new link.</p>
    }
  </div>`,
})
export class ConfirmEmailPage {
  private api = inject(Api);
  auth = inject(Auth);
  user = input<string>();
  token = input<string>();
  busy = signal(true);
  done = signal('');
  err = signal('');

  async ngOnInit() {
    if (!this.user() || !this.token()) { this.busy.set(false); this.err.set('This page needs the link from the confirmation email.'); return; }
    try {
      const r = await this.api.post<{ email: string }>('/api/auth/confirm-email', { userId: +this.user()!, token: this.token() });
      this.done.set(r.email);
      if (this.auth.me()) await this.auth.load();
    } catch (e) { this.err.set(errorText(e)); }
    finally { this.busy.set(false); }
  }
}
