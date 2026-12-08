import { HttpInterceptorFn, HttpErrorResponse } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { catchError, throwError } from 'rxjs';
import { Api } from './api';
import { Roles, UserType } from './enums';
import { UnitService, tokenSlug } from './unit';

export interface Me {
  /** userType: the type they have access as (a registered leader whose Youth Protection Training lapsed is a Unit Adult). */
  id: number; email: string | null; displayName: string; userType: number; actualUserType?: number; photoDocumentId?: number;
  /** Youth Protection Training (adults). */
  ypt?: { expiresOn: string | null; status: 'current' | 'expiring' | 'expired' | 'unknown'; lapsed: boolean } | null;
  /** What they sign in with (with their password); separate from the email. */
  userName: string;
  /** False until they open the link emailed to their address: no email notifications until then. */
  emailConfirmed: boolean;
  /** No photo: the icon of their highest position, shown in its place. */
  positionIconUrl?: string | null; timeZone?: string;
  rank?: string; unit?: string; roles: string[]; scouts: { id: number; displayName: string }[]; logins: string[]; hasPassword?: boolean;
  /** Email + password sign-in is on for this unit. */
  passwordSignIn?: boolean;
  /** Set while a System Manager is emulating this member. */
  emulatedBy?: { id: number; displayName: string } | null;
  /** False until a User Manager approves the account: public-level access only. */
  isApproved: boolean;
}

/** Another unit where you have an account with the same social sign-in (see /api/auth/my-units). */
/** A unit's look for its icon in the menu: its logo, else (logoUrl null) the default logo in its header colors. */
export interface UnitLook { logoUrl: string | null; headerBackground: string | null; headerText: string | null }
export interface OtherUnit { id: number; slug: string; name: string; unitType: number; customDomain?: string | null; displayName: string; look?: UnitLook }
export interface CurrentUnit { id: number; slug: string; name: string; unitType: number; customDomain?: string | null; look?: UnitLook }

const KEY = 'sp.token';
/** The System Manager's own token, kept while they emulate someone. */
const ORIGINAL_KEY = 'sp.token.original';

@Injectable({ providedIn: 'root' })
export class Auth {
  private api = inject(Api);
  private router = inject(Router);
  private units = inject(UnitService);
  readonly token = signal<string | null>(localStorage.getItem(KEY));
  readonly me = signal<Me | null>(null);
  /** Your accounts in other units (same Google, Microsoft, Apple or Facebook sign-in), for the user menu. */
  readonly otherUnits = signal<OtherUnit[]>([]);
  /** This account's unit, as my-units gives it (with its icon), for the Switch unit menu. */
  readonly currentUnit = signal<CurrentUnit | null>(null);
  readonly loggedIn = computed(() => !!this.token());
  readonly isLeader = computed(() => this.me()?.userType === UserType.RegisteredLeader);
  readonly approved = computed(() => this.me()?.isApproved ?? false);
  /** Can email members (the Email members page): User Managers, Content Writers and Event Managers. The server checks too. */
  readonly canEmail = computed(() => this.approved()
    && (this.has(Roles.UserManager) || this.has(Roles.ContentWriter) || this.has(Roles.EventManager)));
  /** Youth Protection Officer: reads every member's sent email (and all channels). */
  readonly isYpo = computed(() => this.approved() && this.has(Roles.YouthProtectionOfficer));

  has(role: string) { return this.me()?.roles.includes(role) ?? false; }
  readonly roles = Roles;

  setToken(t: string) { localStorage.setItem(KEY, t); this.token.set(t); }

  /** System Manager: sign in as another member until stopEmulating(). */
  async emulate(userId: number) {
    const r = await this.api.post<{ token: string }>(`/api/system/emulate/${userId}`);
    localStorage.setItem(ORIGINAL_KEY, this.token()!);
    this.setToken(r.token);
    await this.load();
    this.router.navigateByUrl('/');
  }

  /** System Admin unit: sign in as another unit's System Manager (opens that unit). */
  async emulateAcrossUnits(userId: number) {
    const r = await this.api.post<{ token: string; unit: { slug: string } }>(`/api/units/admin/emulate/${userId}`);
    localStorage.setItem(ORIGINAL_KEY, this.token()!);
    this.setToken(r.token);
    this.units.goTo(r.unit.slug, '/');
  }

  async stopEmulating() {
    const original = localStorage.getItem(ORIGINAL_KEY);
    localStorage.removeItem(ORIGINAL_KEY);
    if (!original) return this.logout();
    // The emulation token stops working on the server, not just here.
    this.revoke(this.token());
    this.setToken(original);
    // Emulating another unit's System Manager: back to your own unit.
    const home = tokenSlug(original);
    if (this.units.multi && home && home !== this.units.unit()?.slug) return this.units.goTo(home, '/manage-units');
    await this.load();
    this.router.navigateByUrl('/members');
  }

  async load() {
    if (!this.token()) return null;
    try { this.me.set(await this.api.get<Me>('/api/auth/me')); }
    catch { this.logout(false); }
    this.loadOtherUnits();
    return this.me();
  }

  /** Fills otherUnits (in the background: the menu shows them when they arrive). */
  async loadOtherUnits() {
    if (!this.me() || this.me()?.emulatedBy) { this.otherUnits.set([]); this.currentUnit.set(null); return; }
    try {
      const r = await this.api.get<{ current: CurrentUnit; others: OtherUnit[] }>('/api/auth/my-units');
      this.currentUnit.set(r.current); this.otherUnits.set(r.others);
    }
    catch { this.otherUnits.set([]); this.currentUnit.set(null); }
  }

  /**
   * Opens your account in another unit: the server gives a one-time code for it, and that unit's sign-in callback
   * swaps it for a token (a full page load, so the app starts in that unit).
   */
  async switchUnit(u: OtherUnit) {
    const r = await this.api.post<{ code: string }>(`/api/auth/switch/${u.id}`);
    location.assign(this.units.homeUrl(u, `/auth/callback?code=${encodeURIComponent(r.code)}`));
  }

  /**
   * Revokes a token on the server (POST /api/auth/logout with that token), so a copy of it can't be used after signing
   * out. Sent straight (not through the interceptor, which would attach the current token) and kept alive if the page leaves.
   */
  private revoke(token: string | null) {
    if (!token) return;
    const headers: Record<string, string> = { Authorization: `Bearer ${token}` };
    const unit = this.units.unit();
    if (unit) headers['X-Org'] = unit.slug;
    fetch('/api/auth/logout', { method: 'POST', headers, keepalive: true }).catch(() => {});
  }

  /** Signs out on every device (every token for the account stops working), then here. */
  async logoutEverywhere() {
    await this.api.post('/api/auth/logout-everywhere');
    this.logout();
  }

  /** Signs out: the token (and, while emulating, your own one too) is revoked on the server, then forgotten here. */
  logout(navigate = true) {
    // navigate=false: the token was already refused (expired or revoked), so there's nothing to revoke.
    if (navigate) { this.revoke(this.token()); this.revoke(localStorage.getItem(ORIGINAL_KEY)); }
    localStorage.removeItem(KEY);
    localStorage.removeItem(ORIGINAL_KEY);
    this.token.set(null);
    this.me.set(null);
    this.otherUnits.set([]); this.currentUnit.set(null);
    if (!navigate) return;
    // Multi-unit: an address without the unit (signed in from /) would lose it, so go to the unit's own sign-in page.
    const unit = this.units.unit();
    if (this.units.multi && unit && !this.units.pathSlug) this.units.goTo(unit.slug, '/login');
    else this.router.navigateByUrl('/login');
  }
}

export const authInterceptor: HttpInterceptorFn = (req, next) => {
  const auth = inject(Auth);
  const unit = inject(UnitService).unit();
  const t = auth.token();
  if (t && req.url.startsWith('/')) req = req.clone({ setHeaders: { Authorization: `Bearer ${t}` } });
  // Before sign-in the server needs the unit; afterwards the token's unit wins.
  if (unit && req.url.startsWith('/api')) req = req.clone({ setHeaders: { 'X-Org': unit.slug } });
  return next(req).pipe(catchError((e: HttpErrorResponse) => {
    if (e.status === 401 && t && !req.url.includes('/api/auth/')) auth.logout();
    return throwError(() => e);
  }));
};

/** Multi-unit deployments: pages of a unit need one; without it, the list of units is shown. */
export const unitGuard: CanActivateFn = () => inject(UnitService).needsUnit() ? inject(Router).createUrlTree(['/units']) : true;

export const authGuard: CanActivateFn = async (_r, state) => {
  const auth = inject(Auth);
  const router = inject(Router);
  if (!auth.token()) return router.createUrlTree(['/login'], { queryParams: { returnUrl: state.url } });
  if (!auth.me()) await auth.load();
  if (!auth.me()) return router.createUrlTree(['/login']);
  // Waiting for approval: only the profile is open; the server enforces the same.
  if (!auth.approved() && !state.url.startsWith('/profile')) return router.createUrlTree(['/']);
  return true;
};
