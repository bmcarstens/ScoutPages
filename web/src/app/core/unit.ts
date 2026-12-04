import { Injectable, InjectionToken, computed, inject, signal } from '@angular/core';

export interface UnitInfo {
  id: number; slug: string; name: string; unitType: number; isSystemAdmin: boolean; customDomain?: string | null;
  city?: string | null; state?: string | null; unlisted?: boolean;
}

/** Which unit this page is for, worked out once before the app starts (see resolveUnit). On a unit's custom domain the API
 * picks the unit from the host, so the address needs no slug. */
export interface UnitContextData {
  /** single: the site is one unit. multi: it hosts many, each at /slug/... or slug.example.org. */
  mode: 'single' | 'multi';
  unit: UnitInfo | null;
  /** The unit's slug when it's the first part of the address (/troop-12/...): the router works under it. */
  pathSlug: string | null;
  hasSystemAdmin: boolean;
  /** Multi-unit: the address named no unit, so this is the System Admin unit as the site's front page. */
  isDefault?: boolean;
  /** The site's own address (PUBLIC_URL), for leaving a unit's custom domain. */
  siteUrl?: string;
}

export const UNIT_CONTEXT = new InjectionToken<UnitContextData>('UNIT_CONTEXT');

const TOKEN_KEY = 'sp.token';
const ORIGINAL_KEY = 'sp.token.original';

/** The unit slug a sign-in token belongs to (read from the token itself; the server checks it on every request). */
export function tokenSlug(token: string | null): string | null {
  if (!token) return null;
  try {
    const part = token.split('.')[1].replace(/-/g, '+').replace(/_/g, '/');
    return JSON.parse(atob(part.padEnd(part.length + (4 - part.length % 4) % 4, '=')))['org_slug'] ?? null;
  } catch { return null; }
}

async function context(query: string, token?: string | null) {
  const r = await fetch('/api/units/context' + query, { headers: token ? { Authorization: `Bearer ${token}` } : {} });
  if (!r.ok) throw r.status;
  return r.json() as Promise<{ mode: 'single' | 'multi'; unit: UnitInfo | null; hasSystemAdmin: boolean; siteUrl?: string; isDefault?: boolean }>;
}

/**
 * Before the app starts: the unit named by the address (/troop-12/... or troop-12.example.org), else the signed-in
 * account's unit, else (multi-unit) the System Admin unit as the site's front page. Signing in belongs to a unit, so a
 * token for another unit than the address names is dropped (the visitor signs in to this one). Once signed in, the
 * address doesn't need the slug.
 */
export async function resolveUnit(): Promise<UnitContextData> {
  const first = location.pathname.split('/')[1]?.toLowerCase() ?? '';
  let token = localStorage.getItem(TOKEN_KEY);
  try {
    const byAddress = await context(first ? `?org=${encodeURIComponent(first)}` : '');
    const pathSlug = byAddress.mode === 'multi' && byAddress.unit && byAddress.unit.slug === first ? first : null;
    // No unit in the address but signed in: the account's own unit, not the front page's.
    if (byAddress.isDefault && token) {
      try { return { ...(await context('', token)), pathSlug: null }; }
      catch { localStorage.removeItem(TOKEN_KEY); localStorage.removeItem(ORIGINAL_KEY); return { ...byAddress, pathSlug: null }; }
    }
    if (byAddress.unit && token && tokenSlug(token) && tokenSlug(token) !== byAddress.unit.slug && byAddress.mode === 'multi') {
      localStorage.removeItem(TOKEN_KEY); localStorage.removeItem(ORIGINAL_KEY); token = null;
    }
    if (byAddress.unit || !token) return { ...byAddress, pathSlug };
    try { return { ...(await context('', token)), pathSlug: null }; }
    catch { localStorage.removeItem(TOKEN_KEY); localStorage.removeItem(ORIGINAL_KEY); return { ...byAddress, pathSlug: null }; }
  } catch {
    return { mode: 'single', unit: null, pathSlug: null, hasSystemAdmin: false };
  }
}

/** The current unit and deployment mode, for pages and the API client. */
@Injectable({ providedIn: 'root' })
export class UnitService {
  private ctx = inject(UNIT_CONTEXT, { optional: true }) ?? { mode: 'single', unit: null, pathSlug: null, hasSystemAdmin: false } as UnitContextData;
  readonly mode = this.ctx.mode;
  readonly multi = this.ctx.mode === 'multi';
  readonly pathSlug = this.ctx.pathSlug;
  readonly unit = signal<UnitInfo | null>(this.ctx.unit);
  readonly hasSystemAdmin = this.ctx.hasSystemAdmin;
  /** The site's front page: the System Admin unit, reached by an address that names no unit. */
  readonly isDefault = !!this.ctx.isDefault;
  private readonly siteUrl = this.ctx.siteUrl?.replace(/\/+$/, '');
  /** Multi-unit deployments with no unit chosen: the units page is shown instead. */
  readonly needsUnit = computed(() => this.multi && !this.unit());

  /** Address of a page in a unit's web app: /slug/path in multi-unit deployments. */
  unitUrl(slug: string, path = '/') { return this.multi ? `/${slug}${path}` : path; }

  /**
   * The list of units, at the site's own address: a unit's subdomain is dropped (troop-12.example.org → example.org)
   * and a custom domain leads back to the site (PUBLIC_URL).
   */
  allUnitsUrl() {
    const u = this.unit(), host = location.host.toLowerCase();
    if (u && host.startsWith(u.slug + '.')) return `${location.protocol}//${host.slice(u.slug.length + 1)}/units`;
    if (u?.customDomain && this.siteUrl && host.replace(/^www\./, '').split(':')[0] === u.customDomain) return `${this.siteUrl}/units`;
    return '/units';
  }

  /**
   * Multi-unit: this page's address names no unit (no /slug/, subdomain or custom domain), so the site's own
   * navigation (All units) belongs in the menu.
   */
  readonly noSlug = this.multi && !this.pathSlug && this.allUnitsUrl() === '/units';

  /** A unit's public address for links: its custom domain when it has one, else /slug on this site. */
  homeUrl(u: { slug: string; customDomain?: string | null }, path = '/') {
    return this.multi && u.customDomain ? `${location.protocol}//${u.customDomain}${path}` : this.unitUrl(u.slug, path);
  }

  /** Social sign-in starts on the server, which needs to know the unit (?org=). */
  externalLoginUrl(provider: string) {
    const u = this.unit();
    return `/api/auth/external/${provider}` + (this.multi && u ? `?org=${encodeURIComponent(u.slug)}` : '');
  }

  /** Opens another unit (or this one at another address): a full page load, so the app starts in that unit. */
  goTo(slug: string, path = '/') { location.assign(this.unitUrl(slug, path)); }
}
