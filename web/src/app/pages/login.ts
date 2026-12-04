import { Component, inject, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { Api, errorText } from '../core/api';
import { UnitService } from '../core/unit';
import { Auth } from '../core/auth';

const icons: Record<string, string> = { Microsoft: '🟦', Google: '🟥', Facebook: '🔵' };

@Component({
  imports: [FormsModule, RouterLink],
  template: `
  <div class="card" style="max-width:420px;margin:2rem auto">
    <h1>Sign in</h1>
    @if (errorMsg()) { <div class="error">{{ errorMsg() }}</div> }
    @for (p of providers().external; track p) {
      <a class="btn secondary" style="width:100%;justify-content:center;margin-bottom:.5rem" [href]="units.externalLoginUrl(p)">{{ icon(p) }} Continue with {{ p }}</a>
    }
    @if (providers().local) {
      @if (providers().external.length) { <p class="muted small" style="text-align:center">or</p> }
      <form (ngSubmit)="login()">
        <label>Email <input name="email" type="email" [(ngModel)]="email" required autocomplete="username"></label>
        <label>Password <input name="password" type="password" [(ngModel)]="password" required autocomplete="current-password"></label>
        <button type="submit" [disabled]="busy()">Sign in</button>
      </form>
      <p class="small">New here? <a routerLink="/register">Create an account</a></p>
    }
    @if (unreachable()) {
      <div class="error">Can't reach the server. Make sure the API is running, then <a href="" (click)="$event.preventDefault(); loadProviders()">try again</a>.</div>
    } @else if (loaded() && !providers().local && !providers().external.length) {
      <p class="muted">No sign-in methods are configured. Set AUTH_* environment variables.</p>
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
  providers = signal<{ local: boolean; external: string[] }>({ local: false, external: [] });
  errorMsg = signal('');
  busy = signal(false);
  loaded = signal(false); unreachable = signal(false);
  email = ''; password = '';
  icon = (p: string) => icons[p] ?? '';

  async ngOnInit() {
    const e = this.error();
    if (e) this.errorMsg.set(e === 'inactive' ? 'Your account is inactive. Contact a User Manager.' : 'Social sign-in failed. Please try again.');
    await this.loadProviders();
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
      const r = await this.api.post('/api/auth/login', { email: this.email, password: this.password });
      this.auth.setToken(r.token);
      await this.auth.load();
      this.router.navigateByUrl(this.returnUrl() || '/');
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
