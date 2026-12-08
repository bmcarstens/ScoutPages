import { Component, inject, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { Api, errorText } from '../core/api';
import { Auth } from '../core/auth';

/** "Forgot password?": emails a link to reset it to the account's email (the answer doesn't say whether there's an account). */
@Component({
  imports: [FormsModule, RouterLink],
  template: `
  <div class="card" style="max-width:420px;margin:2rem auto">
    <h1>Forgot your password?</h1>
    @if (err()) { <div class="error">{{ err() }}</div> }
    @if (sent(); as message) {
      <div class="ok">{{ message }}</div>
      <p class="small muted">No email? Check your spam folder, make sure it's your username or the address on your account, and try again in a few
        minutes. An account without an email address can't reset its password this way: ask a guardian or a User Manager for help.</p>
    } @else {
      <p class="small">Enter your username or email. We'll email a link to choose a new password to the address on your account.</p>
      <form (ngSubmit)="send()">
        <label>Username or email <input name="email" [(ngModel)]="email" required autocomplete="username" autocapitalize="none" spellcheck="false"></label>
        <button type="submit" [disabled]="busy() || !email.trim()">Email me a reset link</button>
      </form>
    }
    <p class="small"><a routerLink="/login">← Back to sign in</a></p>
  </div>`,
})
export class ForgotPasswordPage {
  private api = inject(Api);
  email = '';
  sent = signal('');
  err = signal('');
  busy = signal(false);

  async send() {
    this.busy.set(true); this.err.set('');
    try { this.sent.set((await this.api.post<{ message: string }>('/api/auth/forgot-password', { email: this.email.trim() })).message); }
    catch (e) { this.err.set(errorText(e)); }
    this.busy.set(false);
  }
}

/** The link from the reset email (/reset-password?email=…&token=…): choose a new password, then you're signed in. */
@Component({
  imports: [FormsModule, RouterLink],
  template: `
  <div class="card" style="max-width:420px;margin:2rem auto">
    <h1>Choose a new password</h1>
    @if (err()) { <div class="error">{{ err() }}</div> }
    @if (!email() || !token()) {
      <p>This page needs the link from the reset email. <a routerLink="/forgot-password">Ask for a new one</a>.</p>
    } @else {
      <form (ngSubmit)="reset()">
        <label>Email <input name="email" [value]="email()" readonly autocomplete="username"></label>
        <label>New password <input name="password" type="password" [(ngModel)]="password" required minlength="10" autocomplete="new-password"></label>
        <label>Confirm new password <input name="confirm" type="password" [(ngModel)]="confirm" required autocomplete="new-password"></label>
        <p class="small muted">At least 10 characters, with an upper-case letter, a lower-case letter and a digit.</p>
        <button type="submit" [disabled]="busy() || !password || password !== confirm">Save new password</button>
        @if (confirm && password !== confirm) { <p class="small" style="color:var(--red)">The passwords don't match.</p> }
      </form>
      @if (expired()) { <p class="small"><a routerLink="/forgot-password">Ask for a new reset link</a></p> }
    }
  </div>`,
})
export class ResetPasswordPage {
  private api = inject(Api);
  private auth = inject(Auth);
  private router = inject(Router);
  email = input<string>();
  token = input<string>();
  password = ''; confirm = '';
  err = signal('');
  busy = signal(false);
  expired = signal(false);

  async reset() {
    this.busy.set(true); this.err.set(''); this.expired.set(false);
    try {
      await this.api.post('/api/auth/reset-password', { email: this.email(), token: this.token(), password: this.password });
      // Signed in with the new password (other sessions were signed out by the change).
      const r = await this.api.post<any>('/api/auth/login', { email: this.email(), password: this.password });
      // Two-step verification on: the sign-in page asks for the code.
      if (r.mfaRequired) { this.router.navigate(['/login'], { queryParams: { mfa: r.mfaToken, method: r.method, sentTo: r.sentTo } }); return; }
      this.auth.setToken(r.token);
      await this.auth.load();
      this.router.navigateByUrl('/');
    } catch (e) {
      const text = errorText(e);
      this.err.set(text);
      this.expired.set(/expired|already used/i.test(text));
    }
    this.busy.set(false);
  }
}
